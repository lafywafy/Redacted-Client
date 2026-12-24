using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Redacted_Client;

internal sealed class ServerStore(string file)
{
    public IReadOnlyList<JavaServer> Entries { get; private set; } = [];

    public void Load()
    {
        if (!File.Exists(file)) return;
        var servers = JsonSerializer.Deserialize<JavaServer[]>(File.ReadAllText(file)) ?? throw new JsonException();
        if (servers.Any(s => s?.Host == null || s.Name == null || JavaServer.Parse(s.Address, s.Name) != s)
            || servers.DistinctBy(s => s.Address).Count() != servers.Length) throw new JsonException();
        Entries = servers;
    }

    public bool Add(JavaServer server)
    {
        if (Entries.Any(s => s.Address == server.Address)) return false;
        Save([server, .. Entries]);
        return true;
    }

    public void Remove(JavaServer server) => Save(Entries.Where(s => s != server).ToArray());

    internal void Import(IEnumerable<JavaServer> incoming)
    {
        var merged = Entries.Concat(incoming).DistinctBy(s => s.Address).ToArray();
        if (merged.Length != Entries.Count) Save(merged);
    }

    private void Save(JavaServer[] servers)
    {
        WriteJson(file, servers);
        Entries = servers;
    }

    internal static void WriteJson<T>(string file, T data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(data));
            File.Move(temp, file, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
