using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Redacted_Client;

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
}
