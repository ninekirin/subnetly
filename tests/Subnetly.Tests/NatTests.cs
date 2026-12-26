using System.Net;
using System.Net.Sockets;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Subnetly.Tests;

public class NatTests
{
    static readonly IPEndPoint Primary = new(IPAddress.Parse("192.0.2.1"), 3478);
    static readonly IPEndPoint Other = new(IPAddress.Parse("192.0.2.2"), 3479);
    static readonly IPEndPoint Local = new(IPAddress.Parse("10.0.0.2"), 32100);
    static readonly IPEndPoint Public = new(IPAddress.Parse("198.51.100.5"), 45000);

    [Theory]
    [InlineData("stun.example.com", 3478)]
    [InlineData(" 192.0.2.1:5000 ", 5000)]
    [InlineData("localhost:65535", 65535)]
    [InlineData("stun.example.com:", 0)]
    [InlineData("host:0", 0)]
    [InlineData("host:65536", 0)]
    [InlineData("999.0.0.1", 0)]
    [InlineData("255.255.255.255", 0)]
    [InlineData("https://example.org", 0)]
    [InlineData("[::1]:3478", 0)]
    public void ValidateServer(string input, int port) => Assert.Equal(port, StunServer.Parse(input)?.Port ?? 0);

    [Theory]
    [InlineData(true, true, false, false, "Open")]
    [InlineData(true, false, false, false, "Firewall")]
    [InlineData(false, true, false, false, "FullCone")]
    [InlineData(false, false, true, false, "Symmetric")]
    [InlineData(false, false, false, true, "Restricted")]
    [InlineData(false, false, false, false, "PortRestricted")]
    public async Task ClassicTypes(bool direct, bool both, bool remap, bool port, string expected)
    {
        StunReply? Reply(IPEndPoint target, Change change, IPEndPoint source)
        {
            if (change == Change.Both) Assert.Equal(Other, source);
            if (change == Change.Port) Assert.Equal(new IPEndPoint(Primary.Address, Other.Port), source);
            if (change == Change.Both && !both || change == Change.Port && !port) return null;
            return new(direct ? Local : remap && target.Equals(Other) ? new(Public.Address, 45001) : Public, Other);
        }
        var result = await NatTest.Classify(Primary, Local, NatProtocol.Rfc3489, (t, c, s) => Task.FromResult(Reply(t, c, s)));
        Assert.Null(result.Issue);
        Assert.Equal(expected, result.Type.ToString());
    }

    [Fact]
    public async Task AllMappingAndFilteringCombinationsAreIndependent()
    {
        foreach (var mapping in Enum.GetValues<Behavior>())
            foreach (var filtering in Enum.GetValues<Behavior>())
            {
                bool sentToOther = false;
                StunReply? Reply(IPEndPoint target, Change change)
                {
                    if (change != Change.None)
                    {
                        Assert.False(sentToOther);
                        if (filtering == Behavior.AddressPort || filtering == Behavior.Address && change == Change.Both)
                            return null;
                    }
                    if (target.Address.Equals(Other.Address)) sentToOther = true;
                    var mapped = !sentToOther || mapping == Behavior.Independent ? Public
                        : new(Public.Address, mapping == Behavior.Address ? 50123 : 50000 + target.Port);
                    return new(mapped, Other);
                }
                var result = await NatTest.Classify(Primary, Local, NatProtocol.Rfc5780,
                    (t, c, _) => Task.FromResult(Reply(t, c)));
                Assert.Equal(mapping, result.Mapping);
                Assert.Equal(filtering, result.Filtering);
                Assert.Null(result.Issue);
            }
    }

    [Fact]
    public async Task IncompleteResponsesDoNotProduceFalseClassifications()
    {
        foreach (var protocol in Enum.GetValues<NatProtocol>())
        {
            foreach (var alt in new[] { null, Primary, new IPEndPoint(IPAddress.Loopback, 3479), Other })
            {
                int calls = 0;
                var result = await NatTest.Classify(Primary, Local, protocol,
                    (_, _, _) => Task.FromResult(++calls == 1 ? new StunReply(Public, alt) : null));
                Assert.Equal(Public, result.Mapped);
                Assert.Equal(alt == Other ? NatIssue.Partial : NatIssue.Unsupported, result.Issue);
                if (alt != Other) Assert.Equal(1, calls);
                Assert.Null(result.Type);
                Assert.Null(result.Filtering);
            }
            var timeout = await NatTest.Classify(Primary, Local, protocol, (_, _, _) => Task.FromResult<StunReply?>(null));
            Assert.Equal(NatIssue.Timeout, timeout.Issue);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoopbackServerAnswersOnlyBasicBinding(bool modern)
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var protocol = modern ? NatProtocol.Rfc5780 : NatProtocol.Rfc3489;
        var task = NatTest.Run((IPEndPoint)server.Client.LocalEndPoint!, protocol, stop.Token);
        var datagram = await server.ReceiveAsync(stop.Token);
        Assert.Equal(20, datagram.Buffer.Length);
        Assert.Equal(1, ReadUInt16BigEndian(datagram.Buffer));
        if (modern) Assert.Equal(0x2112A442u, ReadUInt32BigEndian(datagram.Buffer.AsSpan(4)));
        var data = new byte[32];
        datagram.Buffer.CopyTo(data, 0);
        data[0] = 1;
        data[3] = 12;
        data[21] = modern ? (byte)0x20 : (byte)1;
        data[23] = 8;
        data[25] = 1;
        WriteUInt16BigEndian(data.AsSpan(26), (ushort)(Public.Port ^ (modern ? 0x2112 : 0)));
        WriteUInt32BigEndian(data.AsSpan(28), 0xc6336405u ^ (modern ? 0x2112a442u : 0));
        await server.SendAsync(data, datagram.RemoteEndPoint, stop.Token);
        var result = await task;
        Assert.Equal(datagram.RemoteEndPoint, result.Local);
        Assert.Equal(Public, result.Mapped);
        Assert.Equal(NatIssue.Unsupported, result.Issue);
    }

    [Fact]
    public void HandlesPaddedAttributesOtherAddressAndInvalidMessages()
    {
        var request = Stun.Request(NatProtocol.Rfc5780, Change.Both);
        Assert.Equal("0003000400000006", Convert.ToHexString(request.AsSpan(20)));
        byte[] packet = [..request[..20], ..Convert.FromHexString(
            "8022000161000000" + "802C000800010D97C0000202" + "0020000800018EDAE721C047")];
        packet[0] = 1;
        packet[3] = 32;
        Assert.Equal(Other, Stun.Read(packet, request, NatProtocol.Rfc5780)!.Alternate);
        packet[19] ^= 1;
        Assert.Null(Stun.Read(packet, request, NatProtocol.Rfc5780));
        packet[19] ^= 1;
        packet[23] = 255;
        Assert.Throws<InvalidDataException>(() => Stun.Read(packet, request, NatProtocol.Rfc5780));
        packet[0] = 1;
        packet[1] = 0x11;
        Assert.Throws<InvalidDataException>(() => Stun.Read(packet, request, NatProtocol.Rfc5780));
    }

    [Fact]
    public async Task CancellationStopsWaitingForUdp()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var task = NatTest.Run((IPEndPoint)server.Client.LocalEndPoint!, NatProtocol.Rfc5780, stop.Token);
        await server.ReceiveAsync(stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }
}
