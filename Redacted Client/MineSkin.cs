using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Redacted_Client;

internal sealed record MineSkin(string Name, Uri Texture, byte[] Png, int[] Pixels)
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        DefaultRequestHeaders = { { "User-Agent", "RedactedClient/1.0" } },
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static IEnumerable<(string Name, Uri Texture)> Results(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var seen = new HashSet<string>();
        foreach (var row in doc.RootElement.GetProperty("skins").EnumerateArray())
        {
            string? hash = row.TryGetProperty("texture", out var texture) ? texture.GetString() :
                row.TryGetProperty("url", out var url) ? url.GetString()?.Split('/').Last() : null;
            if (hash == null || hash.Length is < 40 or > 64 || !hash.All(Uri.IsHexDigit) || !seen.Add(hash)) continue;
            string? name = row.TryGetProperty("name", out var label) ? label.GetString()?.Trim() : null;
            yield return (string.IsNullOrWhiteSpace(name) ? $"Skin {hash[..6]}" : name,
                new Uri("https://textures.minecraft.net/texture/" + hash));
        }
    }

    internal static async Task<MineSkin[]> SearchAsync(string query, CancellationToken token)
    {
        // The v2 popularity feed and the name index expose different texture fields.
        string path = query.Length == 0 ? "v2/skins/popular" : "get/list/0?filter=" + Uri.EscapeDataString(query);
        var json = await Client.GetStringAsync("https://api.mineskin.org/" + path, token);
        var entries = Results(json).Take(16).ToArray();
        using var limit = new SemaphoreSlim(4);
        var skins = await Task.WhenAll(entries.Select(async entry =>
        {
            await limit.WaitAsync(token);
            try
            {
                var png = await Client.GetByteArrayAsync(entry.Texture, token);
                var pixels = SkinTexture.Decode(png);
                return pixels == null ? null : new MineSkin(entry.Name, entry.Texture, png, pixels);
            }
            catch (Exception ex) when (!token.IsCancellationRequested &&
                ex is HttpRequestException or OperationCanceledException or ArgumentException) { return null; }
            finally { limit.Release(); }
        }));
        if (entries.Length > 0 && skins.All(s => s == null)) throw new HttpRequestException();
        return skins.OfType<MineSkin>().ToArray();
    }
}
