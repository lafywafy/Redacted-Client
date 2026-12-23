using System;
using System.Buffers.Binary;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace Redacted_Client;

internal static class SkinTexture
{
    internal static readonly int[] Fallback = ReadFallback();

    private static int[] ReadFallback()
    {
        using var stream = typeof(SkinTexture).Assembly.GetManifestResourceStream("fallback.png");
        using var image = SKBitmap.Decode(stream);
        return Array.ConvertAll(image.Pixels, pixel => unchecked((int)(uint)pixel));
    }
    private static readonly HttpClient Textures = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1024 * 1024 };
    internal static async Task<int[]?> LoadAsync(Uri? uri, bool cape, CancellationToken ct)
    {
        if (uri == null) return null;
        try
        {
            var data = await Textures.GetByteArrayAsync(uri, ct).ConfigureAwait(false);
            return Decode(data, cape);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or ArgumentException)
        {
            return null;
        }
    }

    internal static int[]? Decode(byte[] data, bool cape = false)
    {
        if (data.Length < 24 || !data.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}))
            return null;
        int width = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(16));
        int height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(20));
        if (width != 64 || (height != 32 && (cape || height != 64))) return null;
        using var image = SKBitmap.Decode(data);
        if (image is null || image.Width != width || image.Height != height) return null;
        return Array.ConvertAll(image.Pixels, pixel => unchecked((int)(uint)pixel));
    }
}
