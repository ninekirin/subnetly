using System.Net;
using System.Net.Sockets;

namespace Subnetly;

internal static class NatSession
{
    static bool Complete(NatProtocol protocol, NatReport report) =>
        report is { Issue: null, Local: not null, Mapped: not null } && protocol switch
        {
            NatProtocol.Rfc3489 => report.Type != null,
            NatProtocol.Rfc5780 => report.Mapping != null && report.Filtering != null,
            _ => false
        };

    internal static async Task Run(StunServer[] servers, NatProtocol[] protocols,
        Func<IPEndPoint, NatProtocol, CancellationToken, Task<NatReport>> test,
        Action<StunServer, NatProtocol?> starting, Action<StunServer, NatProtocol, NatReport> update,
        CancellationToken token)
    {
        // A protocol must finish on one server before publishing any measurements.
        var completed = new HashSet<NatProtocol>();
        (StunServer Host, NatReport Report)? timeout = null;
        int silentServers = 0;
        bool receivedReply = false;
        foreach (var host in servers)
        {
            token.ThrowIfCancellationRequested();
            var pending = protocols.Except(completed).ToArray();
            if (pending.Length == 0) break;
            starting(host, null);
            IPEndPoint endpoint;
            try
            {
                using var dns = CancellationTokenSource.CreateLinkedTokenSource(token);
                dns.CancelAfter(TimeSpan.FromSeconds(4));
                endpoint = await host.Resolve(dns.Token);
            }
            catch (Exception e) when (e is SocketException or ArgumentException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                continue;
            }
            foreach (var protocol in pending)
            {
                token.ThrowIfCancellationRequested();
                starting(host, protocol);
                NatReport report;
                try { report = await test(endpoint, protocol, token); }
                catch (Exception e) when (e is SocketException or IOException or NotSupportedException or ArgumentException)
                {
                    token.ThrowIfCancellationRequested();
                    continue;
                }
                token.ThrowIfCancellationRequested();
                if (report.Issue == NatIssue.Timeout && report.Mapped == null)
                {
                    if (protocol == NatProtocol.Rfc3489)
                    {
                        timeout = (host, report);
                        silentServers++;
                    }
                    continue;
                }
                if (report.Issue != NatIssue.Network) receivedReply = true;
                if (!Complete(protocol, report)) continue;
                completed.Add(protocol);
                update(host, protocol, report);
            }
            // Three silent dual-protocol attempts fit within the automatic session budget.
            if (!receivedReply && silentServers >= 3) break;
        }
        token.ThrowIfCancellationRequested();
        if (!receivedReply && timeout is { } silent)
            update(silent.Host, NatProtocol.Rfc3489, new(silent.Report.Local, Type: NatType.UDPBlocked));
    }
}
