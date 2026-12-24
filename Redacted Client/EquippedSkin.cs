using System;
using System.IO;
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
            // Legacy skins share the left and right limbs. Expand them for the modern skin layout.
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
