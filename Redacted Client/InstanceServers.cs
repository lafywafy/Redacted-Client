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
    private (string Path, DateTime Modified, long Length)[]? _lastScan;
    private IReadOnlyList<JavaServer>? _lastEntries;

    private string[] Files()
    {
        var directory = new DirectoryInfo(root);
        if (!directory.Exists) return [];
        return directory.EnumerateDirectories()
            .Where(d => versions.Length == 0 || versions.Contains(d.Name, StringComparer.OrdinalIgnoreCase))
            .Where(d => !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(d => Path.Combine(d.FullName, "servers.dat"))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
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
        var lists = Files().Select(file => new GameList(file)).ToArray();
        var seen = ReadSeen();
        var removed = new HashSet<string> { server.Address };
        foreach (var list in lists) list.Remove(removed);
        Commit(store, lists, store.Entries.Where(s => s != server).ToArray(), seen,
            seen with { Addresses = seen.Addresses.Except(removed).ToArray() });
    }

    internal bool Sync(ServerStore store, bool force = true)
    {
        var files = Files();
        if (files.Length == 0) { _lastScan = null; return true; }
        var stamps = files.Select(path =>
        {
            var file = new FileInfo(path);
            return (path, file.LastWriteTimeUtc, file.Exists ? file.Length : -1);
        }).ToArray();
        if (!force && _lastEntries == store.Entries && _lastScan != null && stamps.SequenceEqual(_lastScan)) return true;
        _lastScan = null;
        GameList[] lists;
        try { lists = files.Select(file => new GameList(file)).ToArray(); }
        catch (Exception ex) when (FileError(ex)) { return false; }

        // Respect launcher-only removals saved by older builds.
        var seen = ReadSeen();
        var known = seen.Addresses.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var installed = files.Select(f => Path.GetFileName(Path.GetDirectoryName(f)!)).ToArray();
        var removed = new HashSet<string>();
        for (int i = 0; i < lists.Length; i++)
        {
            if (!lists[i].Exists || !seen.Versions.Contains(installed[i])) continue;
            removed.UnionWith(known.Except(lists[i].Visible.Select(s => s.Address)));
        }
        // A single Minecraft save can remove many servers. Merge the whole batch in memory
        // and write each list at most once, even when the same save also added servers.
        removed.IntersectWith(store.Entries.Select(s => s.Address));
        if (removed.Count > 0)
            foreach (var list in lists) list.Remove(removed);
        var visible = lists.SelectMany(l => l.Visible).ToArray();
        var merged = store.Entries.Where(s => !removed.Contains(s.Address))
            .Concat(visible.Where(s => !known.Contains(s.Address))).DistinctBy(s => s.Address).ToArray();
        foreach (var list in lists) list.Append(merged);
        var current = visible.Concat(merged).Select(s => s.Address).Distinct().Order().ToArray();
        Commit(store, lists, merged, seen, new Snapshot(current, installed));
        _lastEntries = store.Entries;
        _lastScan = stamps;
        return true;
    }

    private void Commit(ServerStore store, GameList[] lists, JavaServer[] entries, Snapshot before, Snapshot after)
    {
        _lastScan = null;
        bool seenWritten = false;
        try
        {
            foreach (var list in lists) list.SaveChanges();
            if (!before.Addresses.SequenceEqual(after.Addresses) || !before.Versions.SequenceEqual(after.Versions))
            {
                ServerStore.WriteJson(seenFile, after);
                seenWritten = true;
            }
            if (!entries.SequenceEqual(store.Entries)) store.Save(entries);
        }
        catch
        {
            foreach (var list in lists) list.RollBack();
            if (seenWritten) ServerStore.WriteJson(seenFile, before);
            throw;
        }
    }

    internal static bool FileError(Exception ex) => ex is IOException or UnauthorizedAccessException
        or InvalidDataException or NbtFormatException or ArgumentException or JsonException or OverflowException;

    private sealed class GameList
    {
        private readonly string _file;
        private readonly byte[]? _original;
        public bool Exists => _original != null;
        private byte[]? _written;
        private bool _changed;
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
            foreach (var server in servers)
            {
                if (!addresses.Add(server.Address)) continue;
                if (_hidden.TryGetValue(server.Address, out var hidden)) hidden.Value = 0;
                else _list.Add(new NbtCompound
                {
                    new NbtString("ip", server.Address),
                    new NbtString("name", server.Name.Length == 0 ? server.Address : server.Name)
                });
                _changed = true;
            }
        }

        public void Remove(HashSet<string> addresses)
        {
            Visible.RemoveAll(server => addresses.Contains(server.Address));
            for (int i = _list.Count - 1; i >= 0; i--)
            {
                if (_list[i] is not NbtCompound entry || entry.Get("ip") is not NbtString ip ||
                    JavaServer.Parse(ip.Value, "") is not { } server || !addresses.Contains(server.Address)) continue;
                _list.RemoveAt(i);
                _changed = true;
            }
        }

        public void RollBack()
        {
            if (_written == null || !File.ReadAllBytes(_file).AsSpan().SequenceEqual(_written)) return;
            if (_original == null) File.Delete(_file);
            else File.Replace(_file + ".redacted.bak", _file, null);
        }

        public void SaveChanges()
        {
            if (!_changed) return;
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
                }
                _written = bytes;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
