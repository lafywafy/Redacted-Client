using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Redacted_Client;

internal sealed record JavaServer(string Host, int Port, string Name)
{
    private const int DefaultPort = 25565;
    internal string Address => (Host.Contains(':') ? $"[{Host}]" : Host)
        + (Port == DefaultPort ? "" : $":{Port}");

    internal static JavaServer? Parse(string input, string name)
    {
        string host = input.Trim();
        int port = DefaultPort;
        if (host.StartsWith('[') || host.Count(c => c == ':') == 1)
        {
            var parts = Regex.Match(host, @"\A(\[[0-9a-fA-F:.]+\]|[^:]+)(?::([0-9]{1,5}))?\z");
            if (!parts.Success) return null;
            host = parts.Groups[1].Value;
            if (parts.Groups[2].Success && (!int.TryParse(parts.Groups[2].Value, out port) || port is < 1 or > 65535))
                return null;
        }
        if (IPAddress.TryParse(host, out var ip))
        {
            if (ip.AddressFamily == AddressFamily.InterNetwork && ip.ToString() != host) return null;
            host = ip.ToString();
        }
        else
        {
            if (Uri.CheckHostName(host) != UriHostNameType.Dns || host.All(c => char.IsDigit(c) || c == '.'))
                return null;
            try { host = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host).ToLowerInvariant(); }
            catch (ArgumentException) { return null; }
        }
        return host.Length is > 0 and <= 253 ? new JavaServer(host, port, name.Trim()) : null;
    }

    internal async Task<ServerStatus> QueryAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        var ct = timeout.Token;
        using var client = new TcpClient();
        await client.ConnectAsync(Host, Port, ct).ConfigureAwait(false);
        using var stream = client.GetStream();
        using var handshake = new MemoryStream();
        handshake.WriteByte(0);
        WriteInt(handshake, 767); // Java 1.21 status handshake
        byte[] address = Encoding.UTF8.GetBytes(Host);
        WriteInt(handshake, address.Length);
        handshake.Write(address);
        handshake.WriteByte((byte)(Port >> 8));
        handshake.WriteByte((byte)Port);
        handshake.WriteByte(1);
        using var packet = new MemoryStream();
        WriteInt(packet, (int)handshake.Length);
        handshake.WriteTo(packet);
        packet.Write([1, 0]); // Status request
        await stream.WriteAsync(packet.ToArray(), ct).ConfigureAwait(false);
        int size = await ReadInt(stream, ct).ConfigureAwait(false);
        if (size is < 2 or > 131072) throw new InvalidDataException();
        byte[] payload = new byte[size];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        using var body = new MemoryStream(payload);
        if (body.ReadByte() != 0) throw new InvalidDataException();
        int length = await ReadInt(body, ct).ConfigureAwait(false);
        if (length != body.Length - body.Position) throw new InvalidDataException();
        using var json = JsonDocument.Parse(payload.AsMemory((int)body.Position, length));
        return ServerStatus.Read(json.RootElement);
    }

    private static void WriteInt(Stream stream, int n)
    {
        while (n >= 128)
        {
            stream.WriteByte((byte)((n & 127) | 128));
            n >>= 7;
        }
        stream.WriteByte((byte)n);
    }

    private static async Task<int> ReadInt(Stream stream, CancellationToken ct)
    {
        byte[] single = new byte[1];
        int n = 0;
        for (int shift = 0; shift <= 14; shift += 7)
        {
            await stream.ReadExactlyAsync(single, ct).ConfigureAwait(false);
            n |= (single[0] & 127) << shift;
            if (single[0] < 128) return n;
        }
        throw new InvalidDataException();
    }
}

internal sealed record ServerStatus(string Description, string Count, byte[]? Icon)
{
    internal static ServerStatus Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var text = new StringBuilder();
        void Append(JsonElement part)
        {
            if (part.ValueKind == JsonValueKind.String) text.Append(part.GetString());
            if (part.ValueKind == JsonValueKind.Array)
                foreach (var child in part.EnumerateArray()) Append(child);
            if (part.ValueKind != JsonValueKind.Object) return;
            if (part.TryGetProperty("text", out var value)) Append(value);
            if (part.TryGetProperty("extra", out var extra)) Append(extra);
        }
        if (root.TryGetProperty("description", out var description)) Append(description);
        var title = Regex.Replace(text.ToString(), "§.", "").Trim().Split('\n', '\r')[0].Trim();
        string count = "Online";
        if (root.TryGetProperty("players", out var players) && players.ValueKind == JsonValueKind.Object
            && players.TryGetProperty("online", out var online) && online.ValueKind == JsonValueKind.Number
            && online.TryGetInt32(out int n) && n >= 0)
        {
            count = players.TryGetProperty("max", out var max) && max.ValueKind == JsonValueKind.Number
                && max.TryGetInt32(out int capacity) && capacity > 0 ? $"{n:N0} / {capacity:N0}" : $"{n:N0} online";
        }
        byte[]? icon = null;
        const string prefix = "data:image/png;base64,";
        if (root.TryGetProperty("favicon", out var favicon) && favicon.ValueKind == JsonValueKind.String
            && favicon.GetString() is string url && url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var bytes = Convert.FromBase64String(url[prefix.Length..]);
                if (bytes.Length >= 24 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})
                    && BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) == 64
                    && BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) == 64) icon = bytes;
            }
            catch (FormatException) { /* Keep the status when the optional icon is invalid. */ }
        }
        return new ServerStatus(title.Length > 96 ? title[..96] : title, count, icon);
    }
}
