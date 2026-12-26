using System.Globalization;

namespace Subnetly;

internal record SubnetIssue(string Key, params object[] Arguments)
{
    internal string Message => string.Format(Texts.T(Key), Arguments);
}

public sealed partial class Store
{
    static bool ValidVlan(string value) => value == "" ||
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id is >= 1 and <= 4094;

    long ExcludedAddresses(long id, Network net) => id == 0 ? 0 :
        Scalar("SELECT count(*) FROM entries WHERE subnet=@p0 AND ip NOT BETWEEN @p1 AND @p2", id, net.First, net.Last);

    static SubnetIssue? CheckNetwork(string cidr, out Network? net)
    {
        net = null;
        if (cidr == "") return new("CidrMissing");
        var parts = cidr.Split('/');
        if (parts[0] == "") return new("IpMissing");
        try { Network.Parse(parts[0]); }
        catch (FormatException) { return new("IpInvalid"); }
        if (parts.Length == 1 || parts.Length == 2 && parts[1] == "") return new("PrefixMissing");
        if (parts.Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix)
            || prefix is < 0 or > 32) return new("PrefixInvalid");
        net = new Network(cidr);
        return null;
    }

    internal Dictionary<string, SubnetIssue> CheckSubnet(long id, bool newGroup, string folder, string cidr,
        string gateway, string vlan)
    {
        Dictionary<string, SubnetIssue> issues = [];
        if (newGroup && folder == "") issues["Group"] = new("GroupMissing");
        if (CheckNetwork(cidr, out var net) is { } issue) issues["Cidr"] = issue;
        if (net != null)
        {
            if (!issues.ContainsKey("Group") && Scalar("SELECT count(*) FROM subnets WHERE folder=@p0 AND cidr=@p1 AND id<>@p2",
                folder, net.ToString(), id) > 0) issues["Cidr"] = new("SubnetDuplicate", net.ToString());
            else
            {
                var count = ExcludedAddresses(id, net);
                if (count > 0) issues["Cidr"] = new("SubnetExcludes", count);
            }
        }
        if (gateway != "")
        {
            try
            {
                var ip = Network.Parse(gateway);
                if (net != null && !net.Contains(ip))
                    issues["Gateway"] = new("GatewayOutside", Network.Ip(net.First), Network.Ip(net.Last));
            }
            catch (FormatException) { issues["Gateway"] = new("GatewayInvalid"); }
        }
        if (!ValidVlan(vlan)) issues["Vlan"] = new("VlanInvalid");
        return issues;
    }
}
