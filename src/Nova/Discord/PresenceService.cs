using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Nova.Services;

namespace Nova.Discord;

public enum PresenceState
{
    Idle,
    Standby,
    WaitingForDiscord,
    Connecting,
    Connected,
    Error,
}

/// <summary>Discord'a gönderilecek tek bir etkinlik kaynağı (profil ya da müzik).</summary>
/// <param name="Source">Durum mesajlarında kullanılan kaynak adı.</param>
/// <param name="ClientId">Bağlanılacak Discord uygulama kimliği.</param>
/// <param name="Build">Kullanıcı adını alıp SET_ACTIVITY gövdesini üretir.</param>
/// <param name="MissingIdMessage">Kimlik eksik ya da hatalıysa gösterilecek mesaj.</param>
/// <param name="RefreshMs">Dinamik içerik varsa yeniden gönderme aralığı.</param>
public sealed record PresenceTarget(
    string Source,
    string ClientId,
    Func<string?, JsonObject> Build,
    string MissingIdMessage,
    int RefreshMs = Timeout.Infinite);

/// <summary>Şu an ne gösterileceği: bir kaynak ya da (yoksa) bekleme mesajı.</summary>
public readonly record struct PresencePlan(PresenceTarget? Target, string IdleMessage);

/// <summary>
/// Yayın döngüsü: Discord'a bağlanır, koparsa yeniden bağlanır, değişiklikleri hız sınırına
/// (20 sn'de 5 güncelleme) uyarak toplu gönderir ve dinamik metinleri tazeler. Ne gösterileceğine
/// her turda <see cref="PresencePlan"/> sağlayıcısı karar verir (profil, müzik ya da hiçbiri).
/// </summary>
public sealed class PresenceService
{
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(4.2);
    private const string Cleared = "null";

    private readonly Func<PresencePlan> _plan;
    private readonly SemaphoreSlim _signal = new(0, 1);
    private DiscordIpcClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private volatile bool _dirty;
    private bool _announced;
    private DateTimeOffset _lastSend = DateTimeOffset.MinValue;
    private string? _lastPayload;

    public PresenceService(Func<PresencePlan> plan) => _plan = plan;

    public PresenceState State { get; private set; } = PresenceState.Idle;
    public string StatusMessage { get; private set; } = "Yayın kapalı";
    public string? ActiveSource { get; private set; }
    public DiscordUser? User { get; private set; }
    public DateTimeOffset? LastUpdate { get; private set; }
    public DateTimeOffset SessionStart { get; private set; } = DateTimeOffset.Now;
    public bool IsRunning => _loop != null;

    /// <summary>Durum değiştiğinde (arka plan iş parçacığından) tetiklenir.</summary>
    public event Action? Changed;

    /// <summary>Kullanıcıya kısa bildirim olarak gösterilecek mesajlar.</summary>
    public event Action<string>? Notice;

    public void Start()
    {
        if (_loop != null)
        {
            Invalidate();
            return;
        }

        SessionStart = DateTimeOffset.Now;
        _cts = new CancellationTokenSource();
        _dirty = true;
        _announced = false;
        _lastPayload = null;
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        if (_loop == null) return;
        _cts!.Cancel();
        try { await _loop; }
        catch { /* yoksay */ }

        _loop = null;
        _cts.Dispose();
        _cts = null;
        await DropClientAsync(clear: true);
        ActiveSource = null;
        SetState(PresenceState.Idle, "Yayın kapalı");
    }

    /// <summary>Kaynak değişti; bir sonraki uygun anda Discord'a gönder.</summary>
    public void Invalidate(bool resetSession = false)
    {
        if (resetSession) SessionStart = DateTimeOffset.Now;
        _dirty = true;
        Signal();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var plan = _plan();
                var target = plan.Target;

                if (target == null)
                {
                    await ClearActivityAsync(ct);
                    ActiveSource = null;
                    SetState(PresenceState.Standby, plan.IdleMessage);
                    await WaitAsync(Timeout.Infinite, ct);
                    continue;
                }

                var clientId = target.ClientId.Trim();
                if (!ActivityBuilder.IsValidClientId(clientId))
                {
                    await DropClientAsync(clear: true);
                    ActiveSource = target.Source;
                    SetState(PresenceState.Error, target.MissingIdMessage);
                    await WaitAsync(Timeout.Infinite, ct);
                    continue;
                }

                if (_client is not { IsReady: true } || _client.ClientId != clientId)
                {
                    await DropClientAsync(clear: true);
                    ActiveSource = target.Source;
                    SetState(PresenceState.Connecting, "Discord'a bağlanılıyor…");

                    var client = new DiscordIpcClient(clientId);
                    var result = await client.ConnectAsync(ct);
                    if (!result.Success)
                    {
                        await client.DisposeAsync();
                        SetState(result.DiscordNotRunning ? PresenceState.WaitingForDiscord : PresenceState.Error,
                            result.Message);
                        // Geçersiz kimlikte boşuna deneme: kullanıcı kimliği değiştirene kadar bekle.
                        var invalidId = result.Message.StartsWith("Geçersiz Uygulama Kimliği", StringComparison.Ordinal);
                        await WaitAsync(result.DiscordNotRunning ? 4000 : invalidId ? Timeout.Infinite : 12000, ct);
                        continue;
                    }

                    client.Closed += OnClientClosed;
                    _client = client;
                    User = result.User;
                    _lastPayload = null;
                    _dirty = true;
                    SetState(PresenceState.Connected, "Bağlı");
                    if (!_announced)
                    {
                        _announced = true;
                        Notice?.Invoke($"Discord'a bağlanıldı — {User!.DisplayName}");
                    }
                }

                if (_dirty)
                {
                    await Task.Delay(300, ct); // hızlı değişiklikleri tek güncellemede topla
                    await WaitForRateLimitAsync(ct);

                    _dirty = false;
                    target = _plan().Target;
                    if (target == null || target.ClientId.Trim() != _client.ClientId) continue;

                    ActiveSource = target.Source;
                    var activity = target.Build(User?.DisplayName);
                    var json = activity.ToJsonString();
                    if (json != _lastPayload)
                    {
                        var error = await _client.SetActivityAsync(activity, ct);
                        _lastSend = DateTimeOffset.Now;
                        if (error == null)
                        {
                            _lastPayload = json;
                            LastUpdate = DateTimeOffset.Now;
                            SetState(PresenceState.Connected, "Yayında");
                        }
                        else
                        {
                            Log.Write("SET_ACTIVITY reddedildi: " + error);
                            SetState(PresenceState.Connected, error);
                            Notice?.Invoke(error);
                        }
                    }
                    else if (State != PresenceState.Connected)
                    {
                        SetState(PresenceState.Connected, "Yayında");
                    }
                }

                var refresh = target.RefreshMs;
                var signaled = await WaitAsync(refresh, ct);
                if (!signaled && refresh != Timeout.Infinite) _dirty = true;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Write("Yayın döngüsü hatası: " + ex);
                SetState(PresenceState.Error, "Beklenmeyen hata: " + ex.Message);
                try { await Task.Delay(5000, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    /// <summary>Gösterilecek bir şey yoksa bağlantıyı açık tutar ama etkinliği temizler.</summary>
    private async Task ClearActivityAsync(CancellationToken ct)
    {
        if (_client is not { IsReady: true } client || _lastPayload == Cleared) return;
        await WaitForRateLimitAsync(ct);
        var error = await client.SetActivityAsync(null, ct);
        _lastSend = DateTimeOffset.Now;
        if (error == null) _lastPayload = Cleared;
        LastUpdate = null;
    }

    private async Task WaitForRateLimitAsync(CancellationToken ct)
    {
        var wait = _lastSend + MinInterval - DateTimeOffset.Now;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
    }

    private void OnClientClosed(DiscordIpcClient client, string reason)
    {
        if (!ReferenceEquals(client, _client)) return;
        _announced = false;
        SetState(PresenceState.WaitingForDiscord, reason);
        Signal();
    }

    private async Task DropClientAsync(bool clear)
    {
        var client = _client;
        _client = null;
        if (client == null) return;
        client.Closed -= OnClientClosed;
        if (clear && client.IsReady && _lastPayload != Cleared)
        {
            try { await client.SetActivityAsync(null).WaitAsync(TimeSpan.FromSeconds(1.5)); }
            catch { /* yoksay */ }
        }

        await client.DisposeAsync();
        _lastPayload = null;
    }

    private void Signal()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { /* zaten sinyal bekliyor */ }
    }

    private Task<bool> WaitAsync(int milliseconds, CancellationToken ct) => _signal.WaitAsync(milliseconds, ct);

    private void SetState(PresenceState state, string message)
    {
        if (state != State || message != StatusMessage) Log.Write($"Yayın durumu: {state} — {message}");
        State = state;
        StatusMessage = message;
        if (state is PresenceState.Idle or PresenceState.Standby) LastUpdate = null;
        Changed?.Invoke();
    }
}
