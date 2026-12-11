using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Nova.Services;

namespace Nova.Discord;

public sealed record DiscordAppInfo(string Id, string Name, string? Icon)
{
    public string? IconUrl => Icon == null ? null : $"https://cdn.discordapp.com/app-icons/{Id}/{Icon}.png?size=128";
}

public sealed record DiscordAsset(string Id, string Name)
{
    public string Url(string appId) => $"https://cdn.discordapp.com/app-assets/{appId}/{Id}.png?size=256";
}

/// <summary>
/// Discord'un herkese açık uç noktalarından uygulama adını ve yüklenmiş görsel
/// varlıklarını okur (önizleme için). Kimlik doğrulama gerektirmez.
/// </summary>
public static class DiscordApi
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Task<DiscordAppInfo?>> AppCache = new();
    private static readonly ConcurrentDictionary<string, Task<IReadOnlyList<DiscordAsset>>> AssetCache = new();

    public static HttpClient SharedHttp => Http;

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Nova-RPC/1.0");
        return client;
    }

    public static Task<DiscordAppInfo?> GetApplicationAsync(string appId) =>
        AppCache.GetOrAdd(appId, id => FetchAppAsync(id));

    public static Task<IReadOnlyList<DiscordAsset>> GetAssetsAsync(string appId) =>
        AssetCache.GetOrAdd(appId, id => FetchAssetsAsync(id));

    /// <summary>Kullanıcı Developer Portal'da yeni görsel yüklediğinde önbelleği temizler.</summary>
    public static void Forget(string appId)
    {
        AppCache.TryRemove(appId, out _);
        AssetCache.TryRemove(appId, out _);
    }

    private static async Task<DiscordAppInfo?> FetchAppAsync(string id)
    {
        try
        {
            using var response = await Http.GetAsync($"https://discord.com/api/v10/applications/{id}/rpc");
            if (!response.IsSuccessStatusCode)
            {
                if ((int)response.StatusCode >= 500 || (int)response.StatusCode == 429) AppCache.TryRemove(id, out _);
                return null;
            }

            var node = JsonNode.Parse(await response.Content.ReadAsStringAsync());
            var name = node?["name"]?.GetValue<string>();
            if (name == null) return null;
            var icon = node?["icon"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            return new DiscordAppInfo(id, name, icon);
        }
        catch (Exception ex)
        {
            Log.Write($"Uygulama bilgisi alınamadı ({id}): {ex.Message}");
            AppCache.TryRemove(id, out _);
            return null;
        }
    }

    private static async Task<IReadOnlyList<DiscordAsset>> FetchAssetsAsync(string id)
    {
        try
        {
            using var response = await Http.GetAsync($"https://discord.com/api/v10/oauth2/applications/{id}/assets");
            if (!response.IsSuccessStatusCode)
            {
                AssetCache.TryRemove(id, out _);
                return Array.Empty<DiscordAsset>();
            }

            var list = new List<DiscordAsset>();
            if (JsonNode.Parse(await response.Content.ReadAsStringAsync()) is JsonArray array)
            {
                foreach (var item in array)
                {
                    var assetId = item?["id"]?.ToString();
                    var name = item?["name"]?.ToString();
                    if (assetId != null && name != null) list.Add(new DiscordAsset(assetId, name));
                }
            }

            return list;
        }
        catch (Exception ex)
        {
            Log.Write($"Görsel varlıklar alınamadı ({id}): {ex.Message}");
            AssetCache.TryRemove(id, out _);
            return Array.Empty<DiscordAsset>();
        }
    }
}
