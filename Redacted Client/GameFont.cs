using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using SkiaSharp;

namespace Redacted_Client;

internal sealed class GameFont
{
    private readonly Dictionary<char, (int Width, byte[] Rows)> _letters = new();
    private static readonly Lock CacheLock = new();
    private static readonly Dictionary<string, (DateTime Modified, long Length, GameFont Font)> Cache = new();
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
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists) return null;
            lock (CacheLock)
            {
                if (Cache.TryGetValue(path, out var cached) &&
                    cached.Modified == file.LastWriteTimeUtc && cached.Length == file.Length)
                    return cached.Font;

                var font = ReadAtlas(path);
                if (font != null) Cache[path] = (file.LastWriteTimeUtc, file.Length, font);
                return font;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static GameFont? ReadAtlas(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 32768);
        var png = ReadFontPng(file);
        if (png == null) return null;
        using var stream = new MemoryStream(png, writable: false);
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

    // ZipArchive.GetEntry builds an object and a string for every entry in the JAR.
    // Walk the ordinary ZIP directory sequentially and decompress only the font.
    private static byte[]? ReadFontPng(FileStream file)
    {
        ReadOnlySpan<byte> name = "assets/minecraft/textures/font/ascii.png"u8;
        const int maxSize = 128 * 1024;
        static ushort U16(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b[offset..]);
        static uint U32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b[offset..]);

        Span<byte> header = stackalloc byte[46];
        if (file.Length < 22) return null;
        file.Seek(-22, SeekOrigin.End);
        file.ReadExactly(header[..22]);
        long start = U32(header, 16);
        int count = U16(header, 10);
        if (U32(header, 0) != 0x06054b50 || U32(header, 4) != 0 || count == ushort.MaxValue ||
            start + U32(header, 12) != file.Length - 22 || U16(header, 20) != 0)
        {
            // Let the framework handle ZIP64, archive comments and other layouts.
            file.Position = 0;
            using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
            var entry = archive.GetEntry("assets/minecraft/textures/font/ascii.png");
            if (entry == null || entry.Length is < 24 or > maxSize) return null;
            using var input = entry.Open();
            var png = new byte[entry.Length];
            input.ReadExactly(png);
            return png;
        }

        file.Position = start;
        Span<byte> fields = stackalloc byte[512];
        for (int i = 0; i < count; i++)
        {
            file.ReadExactly(header);
            if (U32(header, 0) != 0x02014b50) return null;
            int length = U16(header, 28);
            int extra = U16(header, 30) + U16(header, 32);
            if (file.Position + length + extra > file.Length - 22) return null;
            if (length + extra <= fields.Length)
                file.ReadExactly(fields[..(length + extra)]);
            else
            {
                if (length == name.Length) file.ReadExactly(fields[..length]);
                else file.Position += length;
                file.Position += extra;
            }
            if (length != name.Length || !fields[..length].SequenceEqual(name)) continue;

            int method = U16(header, 10);
            uint compressed = U32(header, 20), size = U32(header, 24);
            long offset = U32(header, 42);
            if ((U16(header, 8) & 1) != 0 || method is not (0 or 8) || size is < 24 or > maxSize ||
                compressed > maxSize + 1024 || offset + 30 > start) return null;

            file.Position = offset;
            file.ReadExactly(header[..30]);
            if (U32(header, 0) != 0x04034b50 || U16(header, 8) != method || U16(header, 26) != length) return null;
            file.ReadExactly(fields[..length]);
            if (!fields[..length].SequenceEqual(name)) return null;
            file.Position += U16(header, 28);
            if (file.Position + compressed > start) return null;
            var data = new byte[compressed];
            file.ReadExactly(data);
            if (method == 0) return compressed == size ? data : null;
            using var source = new MemoryStream(data, writable: false);
            using var decoder = new DeflateStream(source, CompressionMode.Decompress);
            var result = new byte[size];
            decoder.ReadExactly(result);
            return decoder.ReadByte() == -1 ? result : null;
        }
        return null;
    }
}
