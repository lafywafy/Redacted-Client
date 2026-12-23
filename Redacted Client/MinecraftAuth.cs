using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Client;

namespace Redacted_Client;

internal sealed class LoginException(string message) : Exception(message);

internal sealed record Appearance(Uri? Skin, bool Slim, Uri? Cape)
{
    internal static Uri? TextureUri(string url) =>
        Regex.IsMatch(url, @"\Ahttps?://textures\.minecraft\.net/texture/[a-fA-F0-9]{1,64}\z")
            ? new Uri(url.Replace("http://", "https://")) : null;

    public static Appearance Read(JsonElement profile)
    {
        bool slim = false;
        Uri? Active(string key)
        {
            if (!profile.TryGetProperty(key, out var items) || items.ValueKind != JsonValueKind.Array) return null;
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object ||
                    !item.TryGetProperty("state", out var state) || state.ToString() != "ACTIVE" ||
                    !item.TryGetProperty("url", out var url) ||
                    TextureUri(url.ToString()) is not { } texture)
                    continue;
                if (key == "skins") slim = item.TryGetProperty("variant", out var variant) && variant.ToString() == "SLIM";
                return texture;
            }
            return null;
        }
        var skin = Active("skins");
        return new Appearance(skin, slim, Active("capes"));
    }
}

internal sealed class MinecraftSession(string name, Guid id, string token, DateTimeOffset expires, Appearance appearance)
{
    public Appearance Appearance { get; } = appearance;
    public string? Xuid { get; init; }
    public (string Name, Uri Url)[] Capes { get; init; } = [];
    public string Name { get; } = name;
    public Guid Id { get; } = id;
    public string AccessToken { get; } = token;
    public DateTimeOffset Expires { get; } = expires;
}

internal sealed class MinecraftAuth
{
    private const string DefaultClientId = "1990cb9a-0d6b-4eaa-b60b-e322d10bcf7c";
    internal static string ClientId
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("REDACTED_CLIENT_ID");
            if (string.IsNullOrWhiteSpace(configured)) return DefaultClientId;
            if (Guid.TryParse(configured, out var id) && id != Guid.Empty) return id.ToString();
            throw new LoginException("Invalid REDACTED_CLIENT_ID. Remove the override or set a valid Microsoft application ID.");
        }
    }

    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };
    private static readonly string[] Scopes = ["XboxLive.signin"];
    private IPublicClientApplication? _app;
    private IAccount? _account;
    public MinecraftSession? Session { get; private set; }

    public async Task SignInAsync(CancellationToken ct)
    {
        _app = PublicClientApplicationBuilder.Create(ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.PersonalMicrosoftAccount)
            .WithRedirectUri("http://localhost")
            .Build();
        var result = await _app.AcquireTokenInteractive(Scopes)
            .WithUseEmbeddedWebView(false).WithPrompt(Prompt.SelectAccount).ExecuteAsync(ct);
        _account = result.Account;
        Session = await ExchangeAsync(Http, result.AccessToken, ct);
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (_app is null || _account is null || Session is null)
            throw new LoginException("Please log in again.");
        var result = await _app.AcquireTokenSilent(Scopes, _account).ExecuteAsync(ct);
        Session = await ExchangeAsync(Http, result.AccessToken, ct);
    }

    // MSAL uses an in-memory cache scoped to this application instance.
    public void SignOut()
    {
        Session = null;
        _account = null;
        _app = null;
    }

    internal static async Task<MinecraftSession> ExchangeAsync(HttpClient http, string microsoftToken, CancellationToken ct)
    {
        var user = await SendAsync("https://user.auth.xboxlive.com/user/authenticate", new
        {
            Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + microsoftToken },
            RelyingParty = "http://auth.xboxlive.com",
            TokenType = "JWT"
        });
        var xsts = await SendAsync("https://xsts.auth.xboxlive.com/xsts/authorize", new
        {
            Properties = new { SandboxId = "RETAIL", UserTokens = new[] { Required(user, "Token") } },
            RelyingParty = "rp://api.minecraftservices.com/",
            TokenType = "JWT"
        });
        var claims = xsts.GetProperty("DisplayClaims").GetProperty("xui")[0];
        var hash = Required(claims, "uhs");
        const string api = "https://api.minecraftservices.com/";
        var login = await SendAsync(api + "authentication/login_with_xbox", new
        {
            identityToken = $"XBL3.0 x={hash};{Required(xsts, "Token")}"
        });
        var token = Required(login, "access_token");
        var lifetime = login.GetProperty("expires_in").GetInt32();
        if (lifetime <= 0) throw new LoginException("Minecraft returned an expired session.");
        var expires = DateTimeOffset.UtcNow.AddSeconds(lifetime);
        var entitlements = await SendAsync(api + "entitlements/mcstore", bearer: token);
        if (!entitlements.GetProperty("items").EnumerateArray().Any(item =>
                Required(item, "name") is "game_minecraft" or "product_minecraft"))
            throw new LoginException("No Minecraft Java Edition license was found for this account.");

        var profile = await SendAsync(api + "minecraft/profile", bearer: token);
        return new MinecraftSession(Required(profile, "name"), Guid.Parse(Required(profile, "id")), token, expires, Appearance.Read(profile))
        {
            Xuid = claims.TryGetProperty("xid", out var xid) ? xid.ToString() : null,
            Capes = ReadCapes(profile)
        };

        async Task<JsonElement> SendAsync(string url, object? body = null, string? bearer = null)
        {
            using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, url);
            request.Headers.Accept.ParseAdd("application/json");
            if (body is not null)
            {
                // Xbox requires PascalCase keys and a content length.
                request.Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
            }
            if (bearer is not null) request.Headers.Authorization = new("Bearer", bearer);
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (response.StatusCode == HttpStatusCode.NotFound && url.EndsWith("/minecraft/profile"))
                throw new LoginException("Set up your Java Edition profile in the official Minecraft Launcher first.");
            if (response.StatusCode == HttpStatusCode.Forbidden && url.StartsWith(api))
                throw new LoginException("Minecraft denied access. Check this application's Minecraft API approval and account permissions.");
            if (response.StatusCode == HttpStatusCode.Unauthorized && url.Contains("xsts.auth"))
            {
                var error = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
                if (error.TryGetProperty("XErr", out var code))
                    throw new LoginException(code.GetInt64() switch
                    {
                        2148916233 => "Create an Xbox profile for this Microsoft account first.",
                        2148916235 => "Xbox services are unavailable in this region.",
                        2148916238 => "Ask your Microsoft family organizer to review Xbox account permissions.",
                        _ => "Xbox denied access. Check the account's Xbox settings."
                    });
            }
            throw new LoginException($"{request.RequestUri!.Host} returned HTTP {(int)response.StatusCode}. Try signing in again.");
        }
    }

    internal static (string Name, Uri Url)[] ReadCapes(JsonElement profile)
    {
        if (!profile.TryGetProperty("capes", out var capes) || capes.ValueKind != JsonValueKind.Array) return [];
        return capes.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object)
            .Select(c => (Name: c.TryGetProperty("alias", out var alias) ? alias.ToString() : "Minecraft cape",
                Url: c.TryGetProperty("url", out var url) ? Appearance.TextureUri(url.ToString()) : null))
            .Where(c => c.Url != null).Select(c => (c.Name, c.Url!)).ToArray();
    }

    private static string Required(JsonElement element, string key) =>
        element.GetProperty(key).GetString() is { Length: > 0 } value ? value : throw new JsonException();
}
