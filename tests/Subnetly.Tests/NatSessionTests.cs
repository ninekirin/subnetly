using System.Net;
using System.Net.Sockets;

namespace Subnetly.Tests;

public class NatSessionTests
{
    static readonly StunServer[] Servers = [new("127.0.0.1", 3401), new("127.0.0.1", 3402), new("127.0.0.1", 3403)];
    static readonly NatProtocol[] Both = [NatProtocol.Rfc3489, NatProtocol.Rfc5780];

    [Fact]
    public void BundledServersAreValidAndAutomaticTestingIsBounded()
    {
        Assert.True(StunServer.Presets.Length >= 50);
        Assert.All(StunServer.Presets, line => Assert.Equal(line, StunServer.Parse(line)?.ToString()));
        var candidates = StunServer.Candidates();
        Assert.Equal(4, candidates.Length);
        Assert.Equal(4, candidates.DistinctBy(host => host.Host).Count());
        Assert.Contains(candidates, host => host.Port == 443);
        Assert.All(candidates, host => Assert.Contains(host.ToString(), StunServer.Presets));
    }

    [Fact]
    public async Task OnlyIncompleteProtocolIsRetriedAndSuccessfulResultsKeepTheirServer()
    {
        var calls = new List<(int, NatProtocol)>();
        var results = new Dictionary<NatProtocol, (StunServer, NatReport)>();
        Task<NatReport> Test(IPEndPoint endpoint, NatProtocol standard, CancellationToken token)
        {
            calls.Add((endpoint.Port, standard));
            if (standard == NatProtocol.Rfc3489) return Task.FromResult(new NatReport(endpoint, endpoint, NatType.Open));
            return Task.FromResult(endpoint.Port == Servers[0].Port
                ? new NatReport(endpoint, endpoint, Issue: NatIssue.NoAlternate)
                : new NatReport(endpoint, endpoint, Mapping: Behavior.Independent, Filtering: Behavior.Address));
        }
        await NatSession.Run(Servers, Both, Test, (_, _) => { }, (host, protocol, result) => results[protocol] = (host, result), default);
        Assert.Equal([(3401, Both[0]), (3401, Both[1]), (3402, Both[1])], calls);
        Assert.Equal(Servers[0], results[Both[0]].Item1);
        Assert.Equal(Servers[1], results[Both[1]].Item1);
        Assert.All(results.Values, item => Assert.Null(item.Item2.Issue));
    }

    [Fact]
    public async Task ErrorsAndTimeoutsCannotOverwriteOrCombinePartialMeasurements()
    {
        var results = new List<NatReport>();
        Task<NatReport> Test(IPEndPoint endpoint, NatProtocol standard, CancellationToken token)
            => endpoint.Port switch
            {
                3401 => Task.FromResult(new NatReport(endpoint, endpoint, Mapping: Behavior.Address, Issue: NatIssue.ChangeRejected)),
                3402 => Task.FromResult(new NatReport(endpoint, endpoint, Filtering: Behavior.Independent, Issue: NatIssue.Partial)),
                _ => throw new SocketException()
            };
        await NatSession.Run(Servers, [NatProtocol.Rfc5780], Test, (_, _) => { }, (_, _, r) => results.Add(r), default);
        Assert.Empty(results);
    }

    [Fact]
    public async Task BindingOnlyAndMissingFieldsAreRetriedEvenWithoutAnErrorCode()
    {
        var calls = new List<int>();
        Task<NatReport> Test(IPEndPoint ep, NatProtocol protocol, CancellationToken token)
        {
            calls.Add(ep.Port);
            return Task.FromResult(protocol == NatProtocol.Rfc3489
                ? new NatReport(ep, ep) : new NatReport(ep, ep, Mapping: Behavior.AddressPort));
        }
        await NatSession.Run(Servers, Both, Test, (_, _) => { },
            (_, _, _) => Assert.Fail("A binding or a mapping alone is not a classification"), default);
        Assert.Equal([3401, 3401, 3402, 3402, 3403, 3403], calls);
    }

    [Fact]
    public async Task SilentFirstServerDoesNotHideALaterClassification()
    {
        var reports = new List<NatReport>();
        await NatSession.Run(Servers, [NatProtocol.Rfc3489], (ep, _, _) => Task.FromResult(
            ep.Port == 3401 ? new NatReport(ep, Issue: NatIssue.Timeout) : new NatReport(ep, ep, NatType.Open)),
            (_, _) => { }, (_, _, r) => reports.Add(r), default);
        Assert.Equal(NatType.Open, Assert.Single(reports).Type);
    }

    [Fact]
    public async Task CancellationPreventsFurtherServerContact()
    {
        using var stop = new CancellationTokenSource();
        var started = new List<StunServer>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NatSession.Run(Servers, Both,
            (_, _, _) =>
            {
                stop.Cancel();
                return Task.FromResult(new NatReport(null, Issue: NatIssue.Timeout));
            }, (server, protocol) => { if (protocol == null) started.Add(server); },
            (_, _, _) => Assert.Fail("Cancelled attempts must not publish results"), stop.Token));
        Assert.Equal(Servers[0], Assert.Single(started));
    }
}
