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

public class PagingTests
{
    [Fact]
    public void FindLastPageWithoutExpandingAddressSpace()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new Store(Path.Combine(dir.FullName, "page.subnetly"), true);
            var s = new Subnet(0, "", "", new("0.0.0.0/0"));
            s = s with { Id = db.Save(s) };
            db.Save(s, new Entry(uint.MaxValue - 1, State.DHCP, "printer"));
            using var vm = new Workspace(db);
            Assert.Equal(256, vm.Visible().Count());
            vm.Query = "PRINT";
            Assert.True(vm.FindNext());
            Assert.Equal(vm.Pages - 1, vm.Page);
            Assert.Equal("255.255.255.254", Assert.Single(vm.Visible()).IP);
            vm.Filter = State.Assigned;
            Assert.Empty(vm.Visible());
            Assert.False(vm.FindNext());
        }
        finally { dir.Delete(true); }
    }
}
