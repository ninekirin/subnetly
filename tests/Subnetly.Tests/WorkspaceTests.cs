namespace Subnetly.Tests;

public class WorkspaceTests
{
    [Fact]
    public void GatewayDefaultsToReserved()
    {
        var s = new Subnet(1, "", "", new("10.0.0.0/24"), "10.0.0.1");
        Assert.Equal(State.Reserved, Workspace.Effective(s, new(Network.Parse(s.Gateway))));
    }
}
