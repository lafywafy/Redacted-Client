using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Redacted_Client;

internal sealed record ReleaseNews(
    [property: JsonPropertyName("tag_name")] string Tag,
    [property: JsonPropertyName("published_at")] DateTimeOffset? Published,
    [property: JsonPropertyName("name")] string? Title,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("prerelease")] bool Preview,
    [property: JsonPropertyName("draft")] bool Draft)
{
    internal const string Repository = "lafywafy/Redacted-Client";
    private static readonly HttpClient Client = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 1024 * 1024,
        DefaultRequestHeaders = { { "User-Agent", "Redacted-Client" }, { "Accept", "application/vnd.github+json" } }
    };

    internal static async Task<ReleaseNews[]> FetchAsync(CancellationToken token)
    {
        var json = await Client.GetStringAsync($"https://api.github.com/repos/{Repository}/releases?per_page=10", token)
            .ConfigureAwait(false);
        return Parse(json);
    }

    internal static ReleaseNews[] Parse(string json) =>
        (JsonSerializer.Deserialize<ReleaseNews[]>(json) ?? [])
            .Where(item => item is { Draft: false, Published: not null } && !string.IsNullOrWhiteSpace(item.Tag))
            .OrderByDescending(item => item.Published).Take(3).ToArray();

    internal string? Summary()
    {
        if (!string.IsNullOrWhiteSpace(Title) && !Title.Trim().Equals(Tag, StringComparison.OrdinalIgnoreCase))
            return Title.Trim();
        return Body?.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#') && !line.StartsWith("![") && !line.StartsWith("<!--"))
            .Select(line => line.TrimStart('-', '*', ' ', '+').Replace("**", "").Replace("`", ""))
            .FirstOrDefault(line => line.Length > 0 && !line.StartsWith("Full Changelog", StringComparison.OrdinalIgnoreCase));
    }
}
