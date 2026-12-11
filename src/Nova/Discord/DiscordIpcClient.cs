using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Nova.Services;

namespace Nova.Discord;

public sealed record DiscordUser(string Id, string Username, string? GlobalName, string? Avatar)
{
    public string DisplayName => string.IsNullOrWhiteSpace(GlobalName) ? Username : GlobalName!;

    public string AvatarUrl
    {
        get
        {
            if (!string.IsNullOrEmpty(Avatar))
                return $"https://cdn.discordapp.com/avatars/{Id}/{Avatar}.png?size=128";
            var index = ulong.TryParse(Id, out var snowflake) ? (snowflake >> 22) % 6 : 0;
            return $"https://cdn.discordapp.com/embed/avatars/{index}.png";
        }
    }
}

public sealed record ConnectResult(bool Success, bool DiscordNotRunning, string Message, DiscordUser? User)
{
    public static ConnectResult NotRunning() =>
        new(false, true, "Discord açık değil — açılması bekleniyor", null);

    public static ConnectResult Fail(string message) => new(false, false, message, null);
    public static ConnectResult Ok(DiscordUser user) => new(true, false, "Bağlandı", user);
}

/// <summary>
/// Discord masaüstü istemcisiyle yerel adlandırılmış kanal (discord-ipc-N) üzerinden konuşan
/// hafif bir RPC istemcisi. Dış bağımlılık yoktur.
/// </summary>
public sealed class DiscordIpcClient : IAsyncDisposable
{
    private enum OpCode
    {
        Handshake = 0,
        Frame = 1,
        Close = 2,
        Ping = 3,
        Pong = 4,
    }

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly CancellationTokenSource _lifetime = new();
    private NamedPipeClientStream? _pipe;
    private TaskCompletionSource<DiscordUser>? _ready;
    private Task? _readLoop;
    private int _closed;

    public DiscordIpcClient(string clientId) => ClientId = clientId;

    public string ClientId { get; }
    public DiscordUser? User { get; private set; }
    public bool IsReady => User != null && Volatile.Read(ref _closed) == 0 && _pipe is { IsConnected: true };

    /// <summary>Bağlantı koptuğunda (Discord kapandı vb.) tetiklenir.</summary>
    public event Action<DiscordIpcClient, string>? Closed;

    public async Task<ConnectResult> ConnectAsync(CancellationToken ct)
    {
        var pipe = await OpenPipeAsync(ct);
        if (pipe == null) return ConnectResult.NotRunning();

        _pipe = pipe;
        _ready = new TaskCompletionSource<DiscordUser>(TaskCreationOptions.RunContinuationsAsynchronously);
        _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token));

        try
        {
            await WriteAsync(OpCode.Handshake, new JsonObject { ["v"] = 1, ["client_id"] = ClientId });
            var finished = await Task.WhenAny(_ready.Task, Task.Delay(TimeSpan.FromSeconds(8), ct));
            if (finished != _ready.Task)
            {
                ct.ThrowIfCancellationRequested();
                return ConnectResult.Fail("Discord yanıt vermedi, tekrar denenecek");
            }

            User = await _ready.Task;
            return ConnectResult.Ok(User);
        }
        catch (DiscordRpcException ex)
        {
            return ConnectResult.Fail(ex.Message);
        }
        catch (IOException ex)
        {
            return ConnectResult.Fail("Discord bağlantısı kurulamadı: " + ex.Message);
        }
    }

    private static async Task<NamedPipeClientStream?> OpenPipeAsync(CancellationToken ct)
    {
        string[] existing;
        try
        {
            existing = Directory.GetFiles(@"\\.\pipe\")
                .Select(Path.GetFileName)
                .Where(n => n != null && n.StartsWith("discord-ipc-", StringComparison.OrdinalIgnoreCase))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
        }
        catch
        {
            existing = Enumerable.Range(0, 10).Select(i => $"discord-ipc-{i}").ToArray();
        }

        foreach (var name in existing)
        {
            ct.ThrowIfCancellationRequested();
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(1000, ct);
                return pipe;
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync();
                throw;
            }
            catch
            {
                await pipe.DisposeAsync();
            }
        }

        return null;
    }

    /// <summary>
    /// Etkinliği ayarlar (null = temizle). Başarılıysa null, Discord reddederse hata mesajı döner.
    /// </summary>
    public async Task<string?> SetActivityAsync(JsonObject? activity, CancellationToken ct = default)
    {
        var nonce = Guid.NewGuid().ToString();
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[nonce] = tcs;
        try
        {
            var payload = new JsonObject
            {
                ["cmd"] = "SET_ACTIVITY",
                ["args"] = new JsonObject
                {
                    ["pid"] = Environment.ProcessId,
                    ["activity"] = activity,
                },
                ["nonce"] = nonce,
            };
            await WriteAsync(OpCode.Frame, payload);

            var finished = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(6), ct));
            if (finished != tcs.Task) return ct.IsCancellationRequested ? null : "Discord yanıt vermedi";

            var response = await tcs.Task;
            if (Str(response?["evt"]) == "ERROR")
            {
                var message = Str(response?["data"]?["message"]) ?? "Bilinmeyen hata";
                return Translate(message);
            }

            return null;
        }
        catch (IOException)
        {
            return "Discord bağlantısı koptu";
        }
        finally
        {
            _pending.TryRemove(nonce, out _);
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var reason = "Discord bağlantısı kapandı";
        var header = new byte[8];
        try
        {
            var pipe = _pipe!;
            while (!ct.IsCancellationRequested)
            {
                await pipe.ReadExactlyAsync(header, ct);
                var op = (OpCode)BinaryPrimitives.ReadInt32LittleEndian(header);
                var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
                if (length < 0 || length > 4 * 1024 * 1024) throw new InvalidDataException("Geçersiz çerçeve boyutu");

                var body = new byte[length];
                if (length > 0) await pipe.ReadExactlyAsync(body, ct);

                switch (op)
                {
                    case OpCode.Frame:
                        HandleFrame(length > 0 ? JsonNode.Parse(body) : null);
                        break;
                    case OpCode.Ping:
                        await WriteRawAsync(OpCode.Pong, body);
                        break;
                    case OpCode.Close:
                        reason = DescribeClose(length > 0 ? JsonNode.Parse(body) : null);
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            reason = "Bağlantı kapatıldı";
        }
        catch (EndOfStreamException)
        {
            reason = "Discord kapatıldı";
        }
        catch (IOException)
        {
            reason = "Discord kapatıldı";
        }
        catch (Exception ex)
        {
            reason = "Discord bağlantı hatası: " + ex.Message;
            Log.Write("IPC okuma hatası: " + ex);
        }
        finally
        {
            MarkClosed(reason);
        }
    }

    private void HandleFrame(JsonNode? node)
    {
        if (node == null) return;
        var cmd = Str(node["cmd"]);
        var evt = Str(node["evt"]);
        var nonce = Str(node["nonce"]);

        if (cmd == "DISPATCH" && evt == "READY")
        {
            var u = node["data"]?["user"];
            var user = new DiscordUser(
                Str(u?["id"]) ?? "0",
                Str(u?["username"]) ?? "Discord",
                Str(u?["global_name"]),
                Str(u?["avatar"]));
            _ready?.TrySetResult(user);
            return;
        }

        if (nonce != null && _pending.TryGetValue(nonce, out var tcs))
        {
            tcs.TrySetResult(node);
            return;
        }

        if (evt == "ERROR")
        {
            var message = Str(node["data"]?["message"]) ?? "Bilinmeyen hata";
            Log.Write("Discord hatası: " + message);
            _ready?.TrySetException(new DiscordRpcException(Translate(message)));
        }
    }

    private void MarkClosed(string reason)
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0) return;

        _ready?.TrySetException(new DiscordRpcException(reason));
        foreach (var pending in _pending.Values) pending.TrySetException(new IOException(reason));
        try { _pipe?.Dispose(); } catch { /* yoksay */ }

        if (User != null) Closed?.Invoke(this, reason);
    }

    private static string DescribeClose(JsonNode? node)
    {
        var code = node?["code"] is JsonValue v && v.TryGetValue<int>(out var c) ? c : 0;
        var message = Str(node?["message"]) ?? "";
        return code switch
        {
            4000 => "Geçersiz Uygulama Kimliği — Developer Portal'dan doğru kimliği kopyalayın",
            4002 => "Discord hız sınırına takıldı, biraz bekleyin",
            _ => string.IsNullOrWhiteSpace(message) ? $"Discord bağlantıyı kapattı ({code})" : Translate(message),
        };
    }

    private static string Translate(string message)
    {
        var m = message.ToLowerInvariant();
        if (m.Contains("invalid client id")) return "Geçersiz Uygulama Kimliği — Developer Portal'dan doğru kimliği kopyalayın";
        if (m.Contains("button")) return "Buton reddedildi: " + message;
        if (m.Contains("url")) return "Geçersiz bağlantı: " + message;
        if (m.Contains("rate")) return "Discord hız sınırı: biraz bekleyin";
        return "Discord: " + message;
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private Task WriteAsync(OpCode op, JsonNode payload) =>
        WriteRawAsync(op, Encoding.UTF8.GetBytes(payload.ToJsonString()));

    private async Task WriteRawAsync(OpCode op, byte[] payload)
    {
        var pipe = _pipe;
        if (pipe == null || Volatile.Read(ref _closed) != 0) throw new IOException("Discord'a bağlı değil");

        var frame = new byte[8 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, (int)op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), payload.Length);
        payload.CopyTo(frame, 8);

        await _writeLock.WaitAsync();
        try
        {
            await pipe.WriteAsync(frame);
            await pipe.FlushAsync();
        }
        catch (ObjectDisposedException)
        {
            throw new IOException("Discord bağlantısı kapalı");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        MarkClosedSilently();
        if (_readLoop != null)
        {
            try { await _readLoop.WaitAsync(TimeSpan.FromSeconds(2)); }
            catch { /* yoksay */ }
        }

        _lifetime.Dispose();
    }

    private void MarkClosedSilently()
    {
        Closed = null;
        MarkClosed("Bağlantı kapatıldı");
    }
}

public sealed class DiscordRpcException(string message) : Exception(message);
