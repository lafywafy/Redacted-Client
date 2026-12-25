using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Redacted_Client;
using fNbt;

internal static class ServerChecks
{
    public static async Task Run(string folder)
    {
        var host = JavaServer.Parse("PLAY.Example.org:25565", "Test")!;
        if (host.Address != "play.example.org" || JavaServer.Parse("[::1]:25566", "")?.Port != 25566 ||
            new[] { "", "bad host", "https://example.org", "localhost:0", "127.0.0.1:65536", "999.1.1.1" }
                .Any(input => JavaServer.Parse(input, "") != null)) throw new Exception("Address validation failed");
        var path = Path.Combine(folder, "servers.json");
        var list = new ServerStore(path);
        if (!list.Add(host) || list.Add(host with { Name = "Duplicate" })) throw new Exception("Duplicate address");
        var copy = new ServerStore(path);
        copy.Load();
        if (copy.Entries.Single() != host) throw new Exception("Server missing after reload");
        copy.Remove(host);
        list.Load();
        if (list.Entries.Count != 0) throw new Exception("Server removal failed");
        CheckInstances(folder, list, host);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = timeout.Token;
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var query = JavaServer.Parse($"127.0.0.1:{port}", "")!.QueryAsync(ct);
        using var peer = await listener.AcceptTcpClientAsync(ct);
        using var stream = peer.GetStream();
        byte[] prefix = new byte[1];
        await stream.ReadExactlyAsync(prefix, ct);
        byte[] request = new byte[prefix[0] + 2];
        await stream.ReadExactlyAsync(request, ct);
        if (request[0] != 0 || !request.AsSpan(^3).SequenceEqual(new byte[] {1,1,0})
            || (request[^5] << 8 | request[^4]) != port) throw new Exception("Invalid handshake");
        using var png = typeof(ServerChecks).Assembly.GetManifestResourceStream("fallback.png")!;
        using var buffer = new MemoryStream();
        await png.CopyToAsync(buffer, ct);
        var json = JsonSerializer.SerializeToUtf8Bytes(new {
            description = new { text = "§aMy ", extra = new[] { new { text = "World\nWelcome" } } },
            players = new { online = 7, max = 50 },
            favicon = "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray())
        });
        static byte[] Length(int length) => [(byte)(128 | (length & 127)), (byte)(length >> 7)];
        await stream.WriteAsync(Length(json.Length + 3), ct);
        await stream.WriteAsync(new byte[] { 0 }, ct);
        await stream.WriteAsync(Length(json.Length), ct);
        await stream.WriteAsync(json, ct);
        var status = await query;
        if (status.Description != "My World" || status.Count != "7 / 50" ||
            status.Icon == null || !status.Icon.SequenceEqual(buffer.ToArray())) throw new Exception("Invalid status");
        Console.WriteLine("Server address, persistence, loopback handshake, name, icon and count checks passed.");
    }

    private static void CheckInstances(string folder, ServerStore store, JavaServer host)
    {
        string root = Path.Combine(folder, "instances");
        string legacy = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "1.8")).FullName, "servers.dat");
        string modern = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "26.4")).FullName, "servers.dat");
        string seen = Path.Combine(folder, "seen.json");
        var sync = new InstanceServers(root, seen);
        static NbtList Rows(string file) => (NbtList)new NbtFile(file).RootTag.Get("servers")!;
        static NbtCompound Row(string address, string name) => new()
        {
            new NbtString("ip", address), new NbtString("name", name)
        };
        try
        {
            store.Add(host);
            if (!sync.Sync(store) || Rows(legacy).Count != 1 || Rows(modern).Count != 1 ||
                File.ReadAllBytes(legacy)[0] != 10) throw new Exception("New servers.dat files missing.");
            File.Delete(modern);
            if (!sync.Sync(store) || Rows(modern).Count != 1) throw new Exception("Missing file lost servers.");
            foreach (var source in new[] { modern, legacy })
            {
                var edited = new NbtFile(source);
                ((NbtList)edited.RootTag.Get("servers")!).Clear();
                File.WriteAllBytes(source, edited.SaveToBuffer(NbtCompression.None));
                sync = new InstanceServers(root, seen);
                if (!sync.Sync(store) || store.Entries.Count != 0 || Rows(legacy).Count + Rows(modern).Count != 0)
                    throw new Exception($"Deletion from {source} did not propagate.");
                store.Add(host);
                sync.Sync(store);
            }
            var file = new NbtFile(modern);
            var rows = (NbtList)file.RootTag.Get("servers")!;
            var entry = Row("other.example.org:25566", "My World 🌍");
            entry.Add(new NbtString("icon", "saved"));
            entry.Add(new NbtByte("acceptTextures", 1));
            rows.Add(entry);
            rows.Add(Row("PLAY.EXAMPLE.ORG:25565", "Alias"));
            var hidden = Row("private.example.org", "Hidden");
            hidden.Add(new NbtByte("hidden", 1));
            rows.Add(hidden);
            File.WriteAllBytes(modern, file.SaveToBuffer(NbtCompression.None));
            if (!sync.Sync(store, false) || store.Entries.Count != 2 || Rows(legacy).Count != 2 ||
                store.Entries.Last().Name != "My World 🌍") throw new Exception("Reverse sync failed.");
            var older = new NbtFile(legacy);
            ((NbtList)older.RootTag.Get("servers")!).Add(Row("third.example.org", "Third"));
            File.WriteAllBytes(legacy, older.SaveToBuffer(NbtCompression.None));
            if (!sync.Sync(store) || store.Entries.Count != 3 || Rows(modern).Count != 5)
                throw new Exception("Cross-version addition failed.");
            var saved = (NbtCompound)Rows(modern)[1];
            if (saved.Get("icon")?.StringValue != "saved" || saved.Get("acceptTextures")?.ByteValue != 1 ||
                !File.Exists(modern + ".redacted.bak")) throw new Exception("Lost existing instance metadata.");
            var alternate = host with { Port = 25577 };
            store.Add(alternate);
            sync.Sync(store);
            if (OperatingSystem.IsWindows())
            {
                var untouched = File.ReadAllBytes(legacy);
                using var locked = File.Open(modern, FileMode.Open, FileAccess.Read, FileShare.Read);
                try { sync.Remove(store, host); throw new Exception("Removal ignored a locked server file."); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                if (!store.Entries.Contains(host) || !File.ReadAllBytes(legacy).SequenceEqual(untouched))
                    throw new Exception("Partial server removal was not rolled back.");
                Console.WriteLine("Locked instance rollback passed.");
            }
            sync.Remove(store, host);
            var reopened = new InstanceServers(root, seen);
            if (!reopened.Sync(store) || store.Entries.Count != 3 || store.Entries.Contains(host))
                throw new Exception("Removed server returned after sync.");
            foreach (var path in new[] { legacy, modern })
            {
                var addresses = Rows(path).OfType<NbtCompound>()
                    .Select(row => JavaServer.Parse(row.Get("ip")!.StringValue, "")!.Address).ToArray();
                if (addresses.Contains(host.Address) || !addresses.Contains(alternate.Address) ||
                    !addresses.Contains("other.example.org:25566"))
                    throw new Exception("Wrong instance entries removed.");
            }
            if (Rows(modern).Count != 4 || Rows(legacy).Count != 3)
                throw new Exception("Unrelated entries changed.");
            var fresh = new NbtFile(legacy);
            ((NbtList)fresh.RootTag.Get("servers")!).Add(Row(host.Address, host.Name));
            File.WriteAllBytes(legacy, fresh.SaveToBuffer(NbtCompression.None));
            if (!reopened.Sync(store) || !store.Entries.Contains(host))
                throw new Exception("Intentional re-add failed.");
            // Minecraft can delete several rows and add another in one save.
            var batch = new NbtFile(legacy);
            var changed = (NbtList)batch.RootTag.Get("servers")!;
            foreach (var row in changed.OfType<NbtCompound>().Where(r =>
                         r.Get("ip")!.StringValue == host.Address || r.Get("ip")!.StringValue == alternate.Address).ToArray())
                changed.Remove(row);
            changed.Add(Row("new.example.org", "New"));
            File.WriteAllBytes(legacy, batch.SaveToBuffer(NbtCompression.None));
            var previousModern = File.ReadAllBytes(modern);
            if (OperatingSystem.IsWindows())
            {
                var previousSeen = File.ReadAllBytes(seen);
                using var locked = File.Open(Path.Combine(folder, "servers.json"), FileMode.Open, FileAccess.Read, FileShare.Read);
                try { reopened.Sync(store); throw new Exception("Batch ignored a locked launcher list."); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                if (!store.Entries.Contains(host) || !store.Entries.Contains(alternate) ||
                    !File.ReadAllBytes(modern).SequenceEqual(previousModern) || !File.ReadAllBytes(seen).SequenceEqual(previousSeen))
                    throw new Exception("Partial batch was not rolled back.");
            }
            if (!reopened.Sync(store, false) || store.Entries.Count != 3 || store.Entries.Contains(host) ||
                store.Entries.Contains(alternate) || store.Entries.Last().Host != "new.example.org" ||
                Rows(modern).Count != 4 || !File.ReadAllBytes(modern + ".redacted.bak").SequenceEqual(previousModern))
                throw new Exception("Batch addition and removal failed.");
            store.Add(host);
            if (!reopened.Sync(store, false) || Rows(legacy).Count != 4)
                throw new Exception("Cached instance scan ignored a launcher addition.");
            Console.WriteLine("Batched additions, removals and retry passed.");
            byte[] damaged = [10,0,0,9,0,1];
            var before = File.ReadAllBytes(legacy);
            File.WriteAllBytes(modern, damaged);
            try { sync.Remove(store, host); throw new Exception("Unexpected partial removal."); }
            catch (Exception ex) when (InstanceServers.FileError(ex)) { }
            if (!store.Entries.Contains(host) || !File.ReadAllBytes(legacy).SequenceEqual(before))
                throw new Exception("Removal changed valid files despite corrupt instance.");
            if (sync.Sync(store) || !File.ReadAllBytes(modern).SequenceEqual(damaged))
                throw new Exception("Malformed instance file was overwritten.");
            Console.WriteLine("Two-way instance sync, metadata preservation, deduplication and damaged file checks passed.");
        }
        finally
        {
            foreach (string path in new[] { legacy, modern })
            {
                File.Delete(path);
                File.Delete(path + ".redacted.bak");
                Directory.Delete(Path.GetDirectoryName(path)!);
            }
            Directory.Delete(root);
        }
    }
}
