using System.Net;
using System.Net.Sockets;

namespace Subnetly;

internal enum NatType { Open, Firewall, FullCone, Restricted, PortRestricted, Symmetric, UDPBlocked }
internal enum Behavior { Independent, Address, AddressPort }
internal enum NatIssue { Timeout, Unsupported, Network, Partial, NoAlternate, ChangeRejected }
internal record NatReport(IPEndPoint? Local, IPEndPoint? Mapped = null, NatType? Type = null,
    Behavior? Mapping = null, Behavior? Filtering = null, NatIssue? Issue = null);

internal static class NatTest
{
    // Select the egress interface without connecting the test socket: replies can arrive from another endpoint.
    internal static async Task<NatReport> Run(IPEndPoint server, NatProtocol protocol, CancellationToken token)
    {
        using var route = new UdpClient(AddressFamily.InterNetwork);
        route.Connect(server);
        var address = ((IPEndPoint)route.Client.LocalEndPoint!).Address;
        async Task<NatReport> Attempt(NatProtocol wire)
        {
            using var socket = new UdpClient(new IPEndPoint(address, 0));
            var local = (IPEndPoint)socket.Client.LocalEndPoint!;
            return await Classify(server, local, protocol,
                (target, change, expected) => Stun.Exchange(socket, wire, target, change, expected, token));
        }

        var report = await Attempt(protocol);
        // Some servers only implement behavior discovery for requests with the STUN magic cookie.
        // Repeat the classic decision tree with modern framing, starting with a clean binding.
        if (protocol != NatProtocol.Rfc3489 || report.Issue is not
            (NatIssue.Timeout or NatIssue.Unsupported or NatIssue.NoAlternate or NatIssue.ChangeRejected)) return report;
        token.ThrowIfCancellationRequested();
        var retry = await Attempt(NatProtocol.Rfc5780);
        // A reply to either framing rules out an initial binding timeout.
        if (retry.Issue == NatIssue.Timeout && report.Issue != NatIssue.Timeout) return report;
        return retry.Mapped == null && report.Mapped != null ? report : retry;
    }

    static int Scope(IPAddress address)
    {
        var b = address.GetAddressBytes();
        if (b[0] == 127) return 1;
        if (b[0] == 169 && b[1] == 254) return 2;
        if (b[0] == 10 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 192 && b[1] == 168
            || b[0] == 100 && b[1] is >= 64 and <= 127) return 3;
        return 4;
    }

    internal static async Task<NatReport> Classify(IPEndPoint server, IPEndPoint local, NatProtocol protocol,
        Func<IPEndPoint, Change, IPEndPoint, Task<StunReply?>> query)
    {
        var report = new NatReport(local);
        Task<StunReply?> Bind(IPEndPoint target) => query(target, Change.None, target);
        try
        {
            var first = await Bind(server);
            if (first == null) return report with { Issue = NatIssue.Timeout };
            report = report with { Mapped = first.Mapped };
            var other = first.Alternate;
            if (other == null || other.Address.Equals(server.Address) || other.Port == server.Port
                || Scope(server.Address) != Scope(other.Address))
                return report with { Issue = NatIssue.NoAlternate };

            // Filtering must precede outbound traffic to the other address on this socket.
            var direct = local.Equals(first.Mapped);
            var alternatePort = new IPEndPoint(server.Address, other.Port);
            if (protocol == NatProtocol.Rfc3489)
            {
                if (await query(server, Change.Both, other) != null)
                    return report with { Type = direct ? NatType.Open : NatType.FullCone };
                if (direct)
                    return await Bind(server) == null ? report with { Issue = NatIssue.Partial }
                        : report with { Type = NatType.Firewall };
                var second = await Bind(other);
                if (second == null) return report with { Issue = NatIssue.Partial };
                if (!first.Mapped.Equals(second.Mapped)) return report with { Type = NatType.Symmetric };
                if (await query(server, Change.Port, alternatePort) != null)
                    return report with { Type = NatType.Restricted };
                return await Bind(server) == null ? report with { Issue = NatIssue.Partial }
                    : report with { Type = NatType.PortRestricted };
            }

            // A rejected CHANGE-REQUEST rules out a filtering conclusion, not a mapping test.
            try
            {
                var filter = await query(server, Change.Both, other) != null ? Behavior.Independent :
                    await query(server, Change.Port, alternatePort) != null ? Behavior.Address : Behavior.AddressPort;
                if (filter == Behavior.AddressPort && await Bind(server) == null)
                    return report with { Issue = NatIssue.Partial };
                report = report with { Filtering = filter };
            }
            catch (InvalidDataException) { report = report with { Issue = NatIssue.ChangeRejected }; }
            if (direct) return report with { Mapping = Behavior.Independent };
            var next = await Bind(new IPEndPoint(other.Address, server.Port));
            if (next == null) return report with { Issue = NatIssue.Partial };
            if (first.Mapped.Equals(next.Mapped)) return report with { Mapping = Behavior.Independent };
            var last = await Bind(other);
            if (last == null) return report with { Issue = NatIssue.Partial };
            return report with { Mapping = next.Mapped.Equals(last.Mapped) ? Behavior.Address : Behavior.AddressPort };
        }
        catch (InvalidDataException) { return report with { Issue = NatIssue.Unsupported }; }
        catch (SocketException) { return report with { Issue = NatIssue.Network }; }
    }
}
