using System.Net;
using System.Text.Json;
using Redacted_Client;

Environment.SetEnvironmentVariable("REDACTED_CLIENT_ID", null);
if (MinecraftAuth.ClientId != "1990cb9a-0d6b-4eaa-b60b-e322d10bcf7c")
    throw new Exception("Incorrect default client ID");
var customId = Guid.NewGuid().ToString();
Environment.SetEnvironmentVariable("REDACTED_CLIENT_ID", customId);
if (MinecraftAuth.ClientId != customId) throw new Exception("Client ID override ignored");
Environment.SetEnvironmentVariable("REDACTED_CLIENT_ID", "invalid");
try
{
    _ = MinecraftAuth.ClientId;
    throw new Exception("Invalid registration accepted");
}
catch (LoginException e) when (e.Message.Contains("REDACTED_CLIENT_ID")) { }
finally { Environment.SetEnvironmentVariable("REDACTED_CLIENT_ID", null); }

foreach (var failure in new[] { "", "Xbox profile", "license", "Java Edition profile", "approval" })
{
    using var client = new HttpClient(new FakeServices(failure));
    try
    {
        var session = await MinecraftAuth.ExchangeAsync(client, "test", default);
        if (failure != "" || session.Name != "Player" || session.AccessToken != "game"
            || session.Id == Guid.Empty || session.Expires <= DateTimeOffset.UtcNow)
            throw new Exception("Unexpected session");
    }
    catch (LoginException e) when (failure != "" && e.Message.Contains(failure)) { }
}
Console.WriteLine("Client ID configuration and offline authentication checks passed.");

var folder = Directory.CreateTempSubdirectory("RedactedFriendCheck-");
try
{
    await ServerChecks.Run(folder.FullName);
    var first = Guid.NewGuid();
    var second = Guid.NewGuid();
    var a = new LocalFriends(first, "PlayerOne", folder.FullName);
    if (a.Add(" Sky_2 ") != null || a.Add("sky_2") == null || a.Add("playerone") == null ||
        a.Add("bad/name") == null || a.Add("Birch") != null)
        throw new Exception("Invalid local friend validation");
    var b = new LocalFriends(second, "PlayerTwo", folder.FullName);
    if (b.Players.Count != 0 || b.Add("Sky_2") != null) throw new Exception("Shared friend data");
    var reopened = new LocalFriends(first, "Renamed", folder.FullName);
    if (!reopened.Players.SequenceEqual(["Birch", "Sky_2"])) throw new Exception("Persistence failed");
    reopened.Remove("Sky_2");
    if (!new LocalFriends(first, "Renamed", folder.FullName).Players.SequenceEqual(["Birch"]) ||
        !new LocalFriends(second, "PlayerTwo", folder.FullName).Players.SequenceEqual(["Sky_2"]))
        throw new Exception("Account-specific removal failed");
    Console.WriteLine("Local friend validation, account isolation, persistence and removal passed.");
}
finally
{
    foreach (var file in folder.GetFiles("*.json")) file.Delete();
    folder.Delete();
}

using var profile = JsonDocument.Parse("""
    {"skins":[{"state":"ACTIVE","variant":"SLIM","url":"http://textures.minecraft.net/texture/abcd"}],
     "capes":[{"state":"INACTIVE","url":"https://textures.minecraft.net/texture/abc"},
              {"state":"ACTIVE","url":"https://textures.minecraft.net/texture/def"}]}
    """);
var look = Appearance.Read(profile.RootElement);
if (MinecraftAuth.ReadCapes(profile.RootElement).Length != 2)
    throw new Exception("Wardrobe should list active and inactive capes.");
using (var png = typeof(SkinTexture).Assembly.GetManifestResourceStream("fallback.png")!)
using (var stream = new MemoryStream())
{
    png.CopyTo(stream);
    var bytes = stream.ToArray();
    if (SkinTexture.Decode(bytes)?.Length != 4096 || SkinTexture.Decode(bytes, true) != null ||
        SkinTexture.Decode([1, 2, 3]) != null) throw new Exception("Wardrobe skin format validation failed.");
    bytes[19] = 63;
    if (SkinTexture.Decode(bytes) != null) throw new Exception("Invalid skin width accepted.");
}
if (!look.Slim || look.Skin?.Scheme != "https" || look.Cape?.AbsolutePath != "/texture/def")
    throw new Exception("Incorrect active textures");

var model = new PlayerModel();
model.Draw(0);
var front = model.Pixels.ToArray();
// Front silhouette is 8x8 head + 16x12 upper body + 8x12 legs at 10 pixels per unit.
if (front.Count(p => p != 0) < 34000 || new[] {60, 160, 290}.Any(y => front[y * PlayerModel.Width + 110] == 0))
    throw new Exception("Default model missing");
model.Cape = Enumerable.Repeat(unchecked((int)0xffff0000), 64 * 32).ToArray();
model.Draw(0);
if (front.Where((pixel, i) => pixel != 0 && pixel != model.Pixels[i]).Any())
    throw new Exception("Cape visible through torso");
model.Draw(Math.PI);
if (model.Pixels.Count(p => (p & 0x00ffffff) == 0xef0000) < 14000)
    throw new Exception("Cape not visible on back");
model.Skin = Enumerable.Repeat(unchecked((int)0xff4080ff), 64 * 64).ToArray();
model.Cape = null;
model.Hat = model.Belt = model.Pack = model.Boots = Enumerable.Repeat(unchecked((int)0xff00ff00), 64 * 32).ToArray();
model.Draw(0);
if (new[] { 32, 212, 322 }.Any(y => (model.Pixels[y * PlayerModel.Width + 110] & 0xff00) < 0xc000))
    throw new Exception("Wardrobe hat, belt or boots missing.");
model.Draw(Math.PI);
if ((model.Pixels[155 * PlayerModel.Width + 110] & 0xff00) < 0xc000)
    throw new Exception("Wardrobe pack missing.");
foreach (bool slim in new[] { true, false })
{
    model.Slim = slim;
    for (int angle = 0; angle < 360; angle += 5)
    {
        model.Draw(angle * Math.PI / 180);
        if (model.Pixels.Count(p => p != 0) < 12000) throw new Exception("Missing model");
    }
}
Console.WriteLine("Profile, cape, fallback and full rotation checks passed.");

sealed class FakeServices(string failure) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(ct);
        using var json = JsonDocument.Parse(body);
        var data = json.RootElement;
        var authorized = request.Headers.Authorization?.ToString() == "Bearer game";
        return request.RequestUri!.AbsolutePath switch
        {
            "/user/authenticate" when data.GetProperty("Properties").GetProperty("RpsTicket").GetString() == "d=test"
                => Reply("""{"Token":"user"}"""),
            "/xsts/authorize" when failure == "Xbox profile" => Reply("""{"XErr":2148916233}""", 401),
            "/xsts/authorize" when data.GetProperty("Properties").GetProperty("UserTokens")[0].GetString() == "user"
                => Reply("""{"Token":"xsts","DisplayClaims":{"xui":[{"uhs":"hash"}]}}"""),
            "/authentication/login_with_xbox" when failure == "approval" => Reply("{}", 403),
            "/authentication/login_with_xbox" when data.GetProperty("identityToken").GetString() == "XBL3.0 x=hash;xsts"
                => Reply("""{"access_token":"game","expires_in":86400}"""),
            "/entitlements/mcstore" when authorized => Reply(failure == "license"
                ? """{"items":[]}""" : """{"items":[{"name":"game_minecraft"}]}"""),
            "/minecraft/profile" when failure == "Java Edition profile" => Reply("{}", 404),
            "/minecraft/profile" when authorized => Reply("""{"name":"Player","id":"1234567890abcdef1234567890abcdef"}"""),
            _ => throw new Exception("Unexpected authentication request")
        };
    }

    private static HttpResponseMessage Reply(string json, int status = 200) =>
        new((HttpStatusCode)status) { Content = new StringContent(json) };
}

