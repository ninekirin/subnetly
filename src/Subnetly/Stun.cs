using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Subnetly;

internal record StunServer(string Host, int Port)
{
    internal static readonly string[] Presets = LoadPresets();

    static string[] LoadPresets()
    {
        using var reader = new StreamReader(typeof(StunServer).Assembly.GetManifestResourceStream("Subnetly.Resources.stun-servers.txt")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static StunServer[] Candidates()
    {
        var shuffled = Presets.Select(line => Parse(line)!).ToArray();
        Random.Shared.Shuffle(shuffled);
        // Include an alternative port without testing the entire public directory.
        var alternate = shuffled.FirstOrDefault(s => s.Port == 443);
        var hosts = shuffled.Where(s => s.Host != alternate?.Host).DistinctBy(s => s.Host).Take(4).ToList();
        if (alternate != null) hosts.Insert(Math.Min(1, hosts.Count), alternate);
        return hosts.Take(4).ToArray();
    }

    public override string ToString() => $"{Host}:{Port}";

    internal static StunServer? Parse(string text)
    {
        var parts = text.Trim().Split(':');
        var host = parts[0];
        var port = 3478;
        if (parts.Length > 2 || parts.Length == 2 && (!parts[1].All(char.IsAsciiDigit)
            || !int.TryParse(parts[1], out port) || port is < 1 or > 65535)) return null;
        if (host.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            try { Network.Parse(host); }
            catch (FormatException) { return null; }
            if (!Unicast(IPAddress.Parse(host))) return null;
        }
        else if (host.Length > 253 || Uri.CheckHostName(host) != UriHostNameType.Dns) return null;
        return new(host, port);
    }

    internal static bool Unicast(IPAddress ip) => ip.AddressFamily == AddressFamily.InterNetwork
        && ip.GetAddressBytes()[0] is > 0 and < 224;

    internal async Task<IPEndPoint> Resolve(CancellationToken token)
    {
        var ips = await Dns.GetHostAddressesAsync(Host, AddressFamily.InterNetwork, token);
        return new(ips.FirstOrDefault(Unicast) ?? throw new SocketException((int)SocketError.HostNotFound), Port);
    }
}

internal enum NatProtocol { Rfc3489, Rfc5780 }
internal enum Change : byte { None = 0, Port = 2, Both = 6 }
internal record StunReply(IPEndPoint Mapped, IPEndPoint? Alternate = null, IPEndPoint? Origin = null);

internal static class Stun
{
    const uint Cookie = 0x2112A442;
    internal static byte[] Request(NatProtocol protocol, Change change)
    {
        var packet = new byte[change == Change.None ? 20 : 28];
        packet[1] = 1;
        RandomNumberGenerator.Fill(packet.AsSpan(4, 16));
        if (protocol == NatProtocol.Rfc5780) WriteUInt32BigEndian(packet.AsSpan(4), Cookie);
        if (change != Change.None)
        {
            packet[3] = 8;
            packet[21] = 3; // CHANGE-REQUEST
            packet[23] = 4;
            packet[27] = (byte)change;
        }
        return packet;
    }

    static IPEndPoint Address(ReadOnlySpan<byte> value, bool xor)
    {
        if (value.Length != 8 || value[1] != 1) throw new InvalidDataException();
        var mask = xor ? Cookie : 0u;
        var port = ReadUInt16BigEndian(value[2..]) ^ (int)(mask >> 16);
        Span<byte> ip = stackalloc byte[4];
        WriteUInt32BigEndian(ip, ReadUInt32BigEndian(value[4..]) ^ mask);
        if (port == 0 || !StunServer.Unicast(new(ip))) throw new InvalidDataException();
        return new(new IPAddress(ip), port);
    }

    // Ignore unrelated or delayed transactions, but fail explicitly on errors from our server.
    internal static StunReply? Read(ReadOnlySpan<byte> data, ReadOnlySpan<byte> request, NatProtocol protocol)
    {
        if (data.Length < 20 || !data.Slice(4, 16).SequenceEqual(request.Slice(4, 16))) return null;
        if (ReadUInt16BigEndian(data) != 0x0101 || ReadUInt16BigEndian(data[2..]) != data.Length - 20
            || data.Length % 4 != 0) throw new InvalidDataException();
        IPEndPoint? mapped = null, encoded = null, other = null, changed = null, origin = null, source = null;
        bool modern = protocol == NatProtocol.Rfc5780;
        for (int i = 20; i < data.Length;)
        {
            int type = ReadUInt16BigEndian(data[i..]);
            int length = ReadUInt16BigEndian(data[(i + 2)..]);
            i += 4;
            if (length > data.Length - i) throw new InvalidDataException();
            var value = data.Slice(i, length);
            switch (type)
            {
                case 0x0020 when modern: encoded ??= Address(value, true); break; // XOR-MAPPED-ADDRESS
                case 0x0001: mapped ??= Address(value, false); break; // MAPPED-ADDRESS
                case 0x802c: other ??= Address(value, false); break; // OTHER-ADDRESS
                case 0x0005: changed ??= Address(value, false); break; // CHANGED-ADDRESS
                case 0x802b: origin ??= Address(value, false); break; // RESPONSE-ORIGIN
                case 0x0004: source ??= Address(value, false); break; // SOURCE-ADDRESS
            }
            i += (length + 3) & ~3;
        }
        // Mixed deployments may advertise only the older or only the newer alternate attribute.
        return new(encoded ?? mapped ?? throw new InvalidDataException(),
            modern ? other ?? changed : changed ?? other, modern ? origin ?? source : source ?? origin);
    }

    internal static async Task<StunReply?> Exchange(UdpClient socket, NatProtocol protocol, IPEndPoint target,
        Change change, IPEndPoint expected, CancellationToken token)
    {
        var request = Request(protocol, change);
        foreach (var timeout in new[] { 500, 1000, 2000 })
        {
            await socket.SendAsync(request, target, token);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(timeout);
            try
            {
                while (true)
                {
                    var packet = await socket.ReceiveAsync(limit.Token);
                    var source = packet.RemoteEndPoint;
                    if (!source.Equals(expected) && !source.Equals(target)) continue;
                    if (Read(packet.Buffer, request, protocol) is not { } reply) continue;
                    // Validate the actual datagram source. A server behind NAT may advertise its
                    // internal RESPONSE-ORIGIN; never use that attribute as a destination.
                    if (!source.Equals(expected)) throw new InvalidDataException();
                    return reply;
                }
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        }
        token.ThrowIfCancellationRequested();
        return null;
    }
}
