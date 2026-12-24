using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Redacted_Client;

internal static class InstanceIcons
{
    private static readonly Bitmap Swords = CreateBitmap(true);
    private static readonly Bitmap Ice = CreateBitmap(false);

    internal static Image For(GameRelease release)
    {
        var image = new Image { Width = 24, Height = 24, Source = release.Id == "1.8" ? Swords : Ice };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
        return image;
    }

    private static Bitmap CreateBitmap(bool swords)
    {
        using var tile = new SKBitmap(16, 16);
        tile.Erase(SKColors.Transparent);
        if (swords)
        {
            using var stream = typeof(InstanceIcons).Assembly.GetManifestResourceStream("diamond-sword.png");
            using var sword = SKBitmap.Decode(stream);
            // The supplied artwork has 50px cells with 10px left and 40px top margins.
            for (int layer = 0; layer < 2; layer++)
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                var pixel = sword.GetPixel(35 + 50 * x, 65 + 50 * y);
                if (pixel.Red > 235 && pixel.Green > 235 && pixel.Blue > 235) continue;
                tile.SetPixel(layer == 0 ? 15 - x : x, y, pixel);
            }
        }
        else
        {
            string[] rows =
            [
                ".......ww.......",
                ".....wwttww.....",
                "...wwttttttww...",
                ".wwttwwttttttww.",
                "wllwwttttttwwllw",
                "wllhlwwttwwllddb",
                "wlhhlllwwldddddb",
                "whhllllwlldddldb",
                "whllllhwddddlldb",
                "wllllhhwdddllmdb",
                "wlllhhlwddllmmdb",
                "bhlhhllwdllmmddb",
                ".bbhlllwllmddbb.",
                "...bbllwdddbb...",
                ".....bbwdbb.....",
                ".......bb......."
            ];
            for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                tile.SetPixel(x, y, new SKColor(rows[y][x] switch
                {
                    'w' => 0xFFE9FCFFu, 't' => 0xFFB8EDFFu, 'l' => 0xFF80C6FFu,
                    'h' => 0xFFC1E6FFu, 'd' => 0xFF4289E4u, 'm' => 0xFF65A7F6u,
                    'b' => 0xFF305DABu, _ => 0u
                }));
        }
        using var data = tile.Encode(SKEncodedImageFormat.Png, 100);
        using var png = data.AsStream();
        return new Bitmap(png);
    }
}
