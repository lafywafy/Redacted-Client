using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace Redacted_Client;

internal sealed record EquippedSkin(string Name, bool Slim, byte[] Png, string? ProfileUrl = null)
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30) };

    internal static EquippedSkin Capture(string name, PlayerModel model)
    {
        // Encode the preview's base layer only. Never upload local cosmetics or PNG metadata.
        using var bitmap = new SKBitmap(64, 64);
        var pixels = new SKColor[4096];
        for (int i = 0; i < model.Skin.Length; i++) pixels[i] = (SKColor)(uint)model.Skin[i];
        if (model.Skin.Length == 2048)
        {
            // Legacy skins share the left and right limbs. Expand them for modern texture packs.
            foreach (var (source, target) in new[] { (0, 16), (40, 32) })
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                if (y < 4 && (x < 4 || x >= 12)) continue;
                int side = y >= 4 ? (x / 4) switch { 0 => 2, 2 => 0, var n => n } : x / 4;
                pixels[(48 + y) * 64 + target + x] = pixels[(16 + y) * 64 + source + side * 4 + 3 - x % 4];
            }
        }
        bitmap.Pixels = pixels;
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new(name, model.Slim, encoded.ToArray());
    }

    internal void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, "equipped.json");
        string temp = target + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(temp, target, true);
        }
        finally { File.Delete(temp); }
    }

    internal static EquippedSkin? Load(string folder)
    {
        string path = Path.Combine(folder, "equipped.json");
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 1024 * 1024) return null;
            var skin = JsonSerializer.Deserialize<EquippedSkin>(File.ReadAllBytes(path));
            return skin?.Png != null && !string.IsNullOrWhiteSpace(skin.Name) && SkinTexture.Decode(skin.Png) != null ? skin : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal async Task<EquippedSkin> UploadAsync(MinecraftSession session, CancellationToken ct, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.minecraftservices.com/minecraft/profile/skins");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        var form = new MultipartFormDataContent();
        request.Content = form;
        form.Add(new StringContent(Slim ? "slim" : "classic"), "variant");
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "file", "skin.png");
        using var response = await (client ?? Http).SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var profile = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var appearance = Appearance.Read(profile.RootElement);
        return this with { ProfileUrl = appearance.Skin?.AbsoluteUri };
    }
}

internal static class TesterSkinPack
{
    private const string Pack = "Redacted-Tester-Skin.zip";

    // Choose a consistent tester profile for each arm model. Java's default skin uses
    // UUID.hashCode() parity in 1.8 and floorMod(hashCode, 18) in modern versions.
    internal static string TesterId(bool slim) => slim
        ? "52454441435440008000000091110440"
        : "5245444143544000800000009111044b";

    internal static void Configure(string instance, string version, EquippedSkin? skin)
    {
        bool legacy = version == "1.8";
        string key = legacy ? Pack : "file/" + Pack;
        string options = Path.Combine(instance, "options.txt");
        var lines = File.Exists(options) ? File.ReadAllLines(options).ToList() : [];
        const string prefix = "resourcePacks:";
        int index = lines.FindIndex(l => l.StartsWith(prefix, StringComparison.Ordinal));
        if (index < 0 && skin == null) return;
        if (skin == null && !lines[index].Contains(Pack, StringComparison.Ordinal)) return;
        var packs = index < 0 ? [] : JsonSerializer.Deserialize<string[]>(lines[index][prefix.Length..])?.ToList()
            ?? throw new InvalidDataException("Invalid resource pack settings.");
        if (packs.RemoveAll(p => p == key) == 0 && skin == null) return;
        if (skin != null)
        {
            string directory = Path.Combine(instance, "resourcepacks");
            Directory.CreateDirectory(directory);
            string target = Path.Combine(directory, Pack);
            string temp = target + "." + Guid.NewGuid().ToString("N");
            try
            {
                using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    using (var meta = new StreamWriter(archive.CreateEntry("pack.mcmeta").Open()))
                        meta.Write(legacy
                            ? """{"pack":{"pack_format":1,"description":"Redacted tester skin"}}"""
                            : """{"pack":{"min_format":[104,0],"max_format":[104,99],"description":"Redacted tester skin"}}""");
                    string image = legacy ? (skin.Slim ? "alex" : "steve") : $"player/{(skin.Slim ? "slim" : "wide")}/ari";
                    using var png = archive.CreateEntry($"assets/minecraft/textures/entity/{image}.png").Open();
                    png.Write(skin.Png);
                }
                File.Move(temp, target, true);
            }
            finally { File.Delete(temp); }
            packs.Add(key);
        }
        string value = prefix + JsonSerializer.Serialize(packs);
        if (index < 0) lines.Add(value);
        else if (lines[index] == value) return;
        else lines[index] = value;
        var pending = options + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllLines(pending, lines);
            File.Move(pending, options, true);
        }
        finally { File.Delete(pending); }
    }
}
