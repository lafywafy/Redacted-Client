using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Redacted_Client;

internal sealed class LocalFriends
{
    private readonly string? _file;
    private readonly string _owner;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    public IReadOnlyList<string> Players { get; private set; }

    private LocalFriends()
    {
        _owner = "Tester";
        Players = ["AshQuartz", "BirchByte", "BlockBard", "CaveFinch", "CopperFox_7",
            "EnderEcho", "FrostMint", "GlowSquid42", "LavaLoop", "MossyPebble",
            "NightOwl_17", "PixelPine", "QuartzKnight", "RedstoneRook", "Sky", "TorchTrail"];
    }

    public static LocalFriends CreateSample() => new();

    public LocalFriends(Guid id, string owner, string? directory = null)
    {
        if (id == Guid.Empty) throw new ArgumentException("Missing player ID.");
        directory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Redacted Client", "Friends");
        _file = Path.Combine(directory, $"{id:N}.json");
        _owner = owner;
        if (!File.Exists(_file))
        {
            Players = [];
            return;
        }
        var saved = JsonSerializer.Deserialize<string[]>(File.ReadAllText(_file));
        if (saved == null || saved.Any(name => !Valid(name))) throw new JsonException();
        Players = saved.Distinct(Names).Order(Names).ToArray();
    }

    private static bool Valid(string? name) =>
        name != null && Regex.IsMatch(name, @"\A[A-Za-z0-9_]{1,16}\z");

    public string? Add(string input)
    {
        string name = input.Trim();
        if (!Valid(name)) return "Use 1–16 letters, numbers or underscores.";
        if (Names.Equals(name, _owner)) return "That’s your username.";
        if (Players.Contains(name, Names)) return "Already on your list.";
        Save(Players.Append(name).Order(Names).ToArray());
        return null;
    }

    public void Remove(string name) => Save(Players.Where(p => !Names.Equals(p, name)).ToArray());

    private void Save(string[] players)
    {
        if (_file == null)
        {
            Players = players;
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(players));
            File.Move(temp, _file, overwrite: true);
            Players = players;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
