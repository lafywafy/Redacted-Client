using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using SkiaSharp;

namespace Redacted_Client;

internal sealed class GameFont
{
    private readonly Dictionary<char, (int Width, byte[] Rows)> _letters = new();
    internal string Source { get; }

    private GameFont(string source) => Source = source;

    internal (int Width, byte[] Rows)? Get(char c) =>
        _letters.TryGetValue(c, out var glyph) ? glyph : null;

    internal static GameFont? Load(string root, string preferred)
    {
        foreach (var release in GameRelease.Choices)
            if (release.Id == preferred && ReadVersion(root, preferred) is { } font) return font;
        foreach (var release in GameRelease.Choices)
            if (release.Id != preferred && ReadVersion(root, release.Id) is { } other) return other;
        return null;
    }

    private static GameFont? ReadVersion(string root, string id)
    {
        string jar = Path.Combine("versions", id, id + ".jar");
        return Read(Path.Combine(root, "instances", id, jar)) ??
               Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", jar));
    }

    internal static GameFont? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("assets/minecraft/textures/font/ascii.png");
            if (entry == null || entry.Length is < 24 or > 131072) return null;
            using var stream = entry.Open();
            using var codec = SKCodec.Create(stream);
            if (codec == null || codec.Info.Width != 128 || codec.Info.Height != 128) return null;
            using var atlas = SKBitmap.Decode(codec);
            if (atlas == null) return null;
            var font = new GameFont(path);
            // ASCII code selects an 8x8 cell. The rightmost ink sets the advance.
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_?")
            {
                var rows = new byte[8];
                int width = 0;
                for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    if (atlas.GetPixel(c % 16 * 8 + x, c / 16 * 8 + y).Alpha == 0) continue;
                    rows[y] |= (byte)(128 >> x);
                    width = Math.Max(width, x + 1);
                }
                if (width == 0) return null;
                for (int y = 0; y < 8; y++) rows[y] >>= 8 - width;
                font._letters[c] = (width, rows);
            }
            return font;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
