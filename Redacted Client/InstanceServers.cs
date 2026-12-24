using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using fNbt;

namespace Redacted_Client;

// Synchronize membership across the launcher and installed Java instances. Each instance
// keeps its original order, names, icons, pack preferences and unknown tags.
internal sealed class InstanceServers(string root, string seenFile, params string[] versions)
{
    private (string Path, DateTime Modified)[]? _lastScan;

    private string[] Files()
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root)
            .Where(d => versions.Length == 0 || versions.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            .Where(d => !File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(d => Path.Combine(d, "servers.dat")).ToArray();
    }

    private sealed record Snapshot(string[] Addresses, string[] Versions);

    private Snapshot ReadSeen()
    {
        if (!File.Exists(seenFile)) return new([], []);
        using var document = JsonDocument.Parse(File.ReadAllText(seenFile));
        var rootElement = document.RootElement;
        // Older lists contain no proof that a particular version received an address.
        if (rootElement.ValueKind == JsonValueKind.Array)
            return new(rootElement.Deserialize<string[]>()!, []);
        return rootElement.Deserialize<Snapshot>() is { Addresses: not null, Versions: not null } snapshot
            ? snapshot : throw new JsonException();
    }

    internal void Remove(ServerStore store, JavaServer server)
    {
        // Validate every file before changing any of them. Commit the launcher list last.
        var lists = Files().Select(file => new GameList(file)).ToArray();
        var seen = ReadSeen();
        var changed = new Stack<GameList>();
        _lastScan = null;
        try
        {
            foreach (var list in lists)
                if (list.Remove(server.Address)) changed.Push(list);
            if (seen.Addresses.Contains(server.Address))
                ServerStore.WriteJson(seenFile, seen with { Addresses = seen.Addresses.Except([server.Address]).ToArray() });
            store.Remove(server);
        }
        catch
        {
            foreach (var list in changed) list.RollBack();
            throw;
        }
    }

    internal bool Sync(ServerStore store, bool force = true)
    {
        var files = Files();
        if (files.Length == 0) return true;
        var stamps = files.Select(f => (f, File.GetLastWriteTimeUtc(f))).ToArray();
        if (!force && _lastScan != null && stamps.SequenceEqual(_lastScan)) return true;
        GameList[] lists;
        try { lists = files.Select(file => new GameList(file)).ToArray(); }
        catch (Exception ex) when (FileError(ex)) { _lastScan = null; return false; }

        // Respect launcher-only removals saved by older builds.
        var seen = ReadSeen();
        var known = seen.Addresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installed = files.Select(f => new FileInfo(f).Directory!.Name).ToArray();
        var removed = new HashSet<string>();
        for (int i = 0; i < lists.Length; i++)
        {
            if (!lists[i].Exists || !seen.Versions.Contains(installed[i])) continue;
            removed.UnionWith(known.Except(lists[i].Visible.Select(s => s.Address)));
        }
        _lastScan = null;
        foreach (var server in store.Entries.Where(s => removed.Contains(s.Address)).ToArray())
            Remove(store, server);
        if (removed.Count > 0)
            lists = files.Select(file => new GameList(file)).ToArray();
        var visible = lists.SelectMany(l => l.Visible).ToArray();
        store.Import(visible.Where(s => !known.Contains(s.Address)));
        foreach (var list in lists) list.Append(store.Entries);
        var current = visible.Concat(store.Entries).Select(s => s.Address).Distinct().Order().ToArray();
        if (!current.SequenceEqual(seen.Addresses) || !installed.SequenceEqual(seen.Versions))
            ServerStore.WriteJson(seenFile, new Snapshot(current, installed));
        _lastScan = stamps;
        return true;
    }

    internal static bool FileError(Exception ex) => ex is IOException or UnauthorizedAccessException
        or InvalidDataException or NbtFormatException or ArgumentException or JsonException or OverflowException;

    private sealed class GameList
    {
        private readonly string _file;
        private readonly byte[]? _original;
        public bool Exists => _original != null;
        private byte[]? _written;
        private readonly NbtFile _nbt = new(new NbtOptions(NbtFlavor.Java) { MaxAllocation = 64 * 1024 * 1024 });
        private readonly NbtList _list;
        private readonly Dictionary<string, NbtByte> _hidden = new();
        public readonly List<JavaServer> Visible = [];

        public GameList(string file)
        {
            _file = file;
            if (!File.Exists(file))
            {
                _list = new NbtList("servers", NbtTagType.Compound);
                _nbt.RootTag.Add(_list);
                return;
            }
            if (new FileInfo(file).Length is < 4 or > 16 * 1024 * 1024) throw new InvalidDataException();
            _original = File.ReadAllBytes(file);
            _nbt.LoadFromBuffer(_original, 0, _original.Length, NbtCompression.AutoDetect);
            _list = _nbt.RootTag.Get("servers") as NbtList ?? throw new InvalidDataException();
            if (_list.ListType is not (NbtTagType.Compound or NbtTagType.End)) throw new InvalidDataException();
            foreach (var entry in _list.OfType<NbtCompound>())
            {
                if (entry.Get("ip") is not NbtString ip) continue;
                string name = (entry.Get("name") as NbtString)?.Value ?? "";
                if (JavaServer.Parse(ip.Value, name) is not { } server) continue;
                if (entry.Get("hidden") is NbtByte { Value: not 0 } hidden)
                    _hidden[server.Address] = hidden;
                else Visible.Add(server);
            }
        }

        public void Append(IReadOnlyList<JavaServer> servers)
        {
            var addresses = Visible.Select(s => s.Address).ToHashSet();
            bool changed = false;
            foreach (var server in servers)
            {
                if (!addresses.Add(server.Address)) continue;
                if (_hidden.TryGetValue(server.Address, out var hidden)) hidden.Value = 0;
                else _list.Add(new NbtCompound
                {
                    new NbtString("ip", server.Address),
                    new NbtString("name", server.Name.Length == 0 ? server.Address : server.Name)
                });
                changed = true;
            }
            if (changed) Save();
        }

        public bool Remove(string address)
        {
            var matches = _list.OfType<NbtCompound>().Where(entry =>
                entry.Get("ip") is NbtString ip && JavaServer.Parse(ip.Value, "")?.Address == address).ToArray();
            if (matches.Length == 0) return false;
            foreach (var entry in matches) _list.Remove(entry);
            Save();
            return true;
        }

        public void RollBack()
        {
            if (_written != null && File.ReadAllBytes(_file).AsSpan().SequenceEqual(_written))
                File.Replace(_file + ".redacted.bak", _file, null);
        }

        private void Save()
        {
            var bytes = _nbt.SaveToBuffer(_original == null ? NbtCompression.None : _nbt.FileCompression);
            string temp = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (_original == null) File.Move(temp, _file);
                else
                {
                    // Minecraft may have saved another version while we were merging.
                    if (!File.ReadAllBytes(_file).AsSpan().SequenceEqual(_original)) throw new IOException();
                    File.Replace(temp, _file, _file + ".redacted.bak");
                    _written = bytes;
                }
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
