using System.Net;
using System.Net.Sockets;

namespace Subnetly;

internal static class NatSession
{
    // Never mix mapping and filtering observations from separate sockets or servers.
    static int Quality(NatReport report) => report switch
    {
        { Issue: null } => 5,
        { Mapping: not null } or { Filtering: not null } => 4,
        { Mapped: not null } => 3,
        { Issue: NatIssue.Unsupported } => 2,
        { Issue: NatIssue.Dns } => 0,
        _ => 1
    };

    internal static async Task Run(StunServer[] servers, NatProtocol[] protocols,
        Func<IPEndPoint, NatProtocol, CancellationToken, Task<NatReport>> test,
        Action<StunServer, NatProtocol?> starting, Action<StunServer, NatProtocol, NatReport> update,
        CancellationToken token)
    {
        var best = new Dictionary<NatProtocol, NatReport>();
        void Record(StunServer host, NatProtocol protocol, NatReport report)
        {
            if (best.TryGetValue(protocol, out var prior) && Quality(prior) >= Quality(report)) return;
            best[protocol] = report;
            update(host, protocol, report);
        }

        foreach (var host in servers)
        {
            token.ThrowIfCancellationRequested();
            var pending = protocols.Where(p => !best.TryGetValue(p, out var result) || result.Issue != null).ToArray();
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
                foreach (var protocol in pending) Record(host, protocol, new(null, Issue: NatIssue.Dns));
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
                    report = new(null, Issue: NatIssue.Network);
                }
                token.ThrowIfCancellationRequested();
                Record(host, protocol, report);
            }
        }
    }
}
