using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Zeroconf;

namespace Subnetly;

public record Device(Entry Entry, string Source, string Service = "")
{
    public Entry Merge(Entry? prior)
    {
        if (prior == null) return Entry;
        return prior with
        {
            Host = prior.Host == "" ? Entry.Host : prior.Host,
            Mac = Entry.Mac != "" && (Source == "Active" || prior.Mac == "") ? Entry.Mac : prior.Mac,
            Status = prior.Status == State.Available ? State.Assigned : prior.Status
        };
    }
}

public record LocalNetwork(NetworkInterface Adapter, IPAddress Address, Network Net, string Gateway, string DnsServers)
{
    public static IEnumerable<LocalNetwork> Connected()
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var settings = nic.GetIPProperties();
            foreach (var addr in settings.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                var net = new Network($"{addr.Address}/{addr.PrefixLength}");
                string gateway = "";
                try
                {
                    gateway = settings.GatewayAddresses.Select(g => g.Address).FirstOrDefault(ip =>
                        ip.AddressFamily == AddressFamily.InterNetwork && net.Contains(Network.Parse(ip.ToString())))?.ToString() ?? "";
                }
                catch (PlatformNotSupportedException) { }
                yield return new(nic, addr.Address, net, gateway, string.Join(", ", settings.DnsAddresses));
            }
        }
    }

    // Read only the selected interface's IPv4 neighbor cache.
    public static IEnumerable<Entry> Neighbors(string text, Network net)
    {
        foreach (string line in text.Split('\n'))
        {
            var match = Regex.Match(line, @"(?<ip>\d{1,3}(?:\.\d{1,3}){3})\)?\s+(?:at\s+)?(?<mac>[a-fA-F0-9]{1,2}(?:[:-][a-fA-F0-9]{1,2}){5})(?:\s|$)");
            if (!match.Success) continue;
            long ip;
            try { ip = Network.Parse(match.Groups["ip"].Value); } catch (FormatException) { continue; }
            if (!net.Contains(ip)) continue;
            var mac = string.Join(":", match.Groups["mac"].Value.Split(':', '-').Select(b => b.PadLeft(2, '0').ToUpperInvariant()));
            if (mac is "FF:FF:FF:FF:FF:FF" or "00:00:00:00:00:00") continue;
            yield return new(ip, State.Assigned, Mac: mac);
        }
    }

    async Task<string> Cache(CancellationToken token)
    {
        if (OperatingSystem.IsLinux())
        {
            var lines = await File.ReadAllLinesAsync("/proc/net/arp", token);
            return string.Join("\n", lines.Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(c => c.Length >= 6 && c[5] == Adapter.Name).Select(c => $"{c[0]} {c[3]}"));
        }
        var info = new ProcessStartInfo { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        if (OperatingSystem.IsMacOS())
        {
            info.FileName = "/usr/sbin/arp";
            foreach (var arg in new[] { "-an", "-i", Adapter.Name }) info.ArgumentList.Add(arg);
        }
        else if (OperatingSystem.IsWindows())
        {
            info.FileName = Path.Combine(Environment.SystemDirectory, "arp.exe");
            foreach (var arg in new[] { "-a", "-N", Address.ToString() }) info.ArgumentList.Add(arg);
        }
        else return "";
        using var process = Process.Start(info)!;
        return await process.StandardOutput.ReadToEndAsync(token);
    }

    public async Task<(List<Device> Devices, bool Bonjour)> Discover(CancellationToken token)
    {
        var devices = new Dictionary<long, Device>();
        long own = Network.Parse(Address.ToString());
        devices[own] = new(new(own, State.Assigned, Dns.GetHostName(), MacAddress.Normalize(Adapter.GetPhysicalAddress().ToString())), "Local");
        bool bonjour = true;
        try
        {
            var domains = await ZeroconfResolver.BrowseDomainsAsync(TimeSpan.FromSeconds(2), 1, 100, null, token, [Adapter]);
            var services = domains.Select(g => g.Key).Where(k => k.EndsWith(".local.", StringComparison.OrdinalIgnoreCase))
                .Concat(["_workstation._tcp.local.", "_ipp._tcp.local.", "_airplay._tcp.local.", "_smb._tcp.local."]).Distinct().Take(64);
            var hosts = await ZeroconfResolver.ResolveAsync(services, TimeSpan.FromSeconds(2), 1, 100, null, token, [Adapter]);
            foreach (var host in hosts)
                foreach (var value in host.IPAddresses)
                {
                    if (!IPAddress.TryParse(value, out var addr) || addr.AddressFamily != AddressFamily.InterNetwork) continue;
                    long ip = Network.Parse(addr.ToString());
                    if (ip == own || !Net.Contains(ip)) continue;
                    var description = string.Join(", ", host.Services.Keys);
                    devices[ip] = new(new(ip, State.Assigned, host.DisplayName ?? "", Description: description), "Bonjour", description);
                }
        }
        catch (Exception) when (!token.IsCancellationRequested) { bonjour = false; }
        try
        {
            foreach (var row in Neighbors(await Cache(token), Net))
            {
                if (devices.TryGetValue(row.Address, out var found))
                    devices[row.Address] = found with { Entry = found.Entry with { Mac = row.Mac } };
                else devices[row.Address] = new(row, "Neighbors");
            }
        }
        catch (Exception) when (!token.IsCancellationRequested) { }
        var result = await CheckKnown(devices, Gateway, Net, Responds, Cache, token);
        return (result.ToList(), bonjour);
    }

    internal static async Task<bool> Responds(IPAddress address, CancellationToken token)
    {
        using var ping = new Ping();
        return (await ping.SendPingAsync(address, 750).WaitAsync(token)).Status == IPStatus.Success;
    }

    internal static async Task<Device[]> CheckKnown(Dictionary<long, Device> devices, string gateway, Network network,
        Func<IPAddress, CancellationToken, Task<bool>> responds, Func<CancellationToken, Task<string>> readCache,
        CancellationToken token, bool lookupNames = true, bool onlyResponders = false)
    {
        if (gateway.Length > 0 && network.Contains(Network.Parse(gateway)))
        {
            var router = Network.Parse(gateway);
            devices.TryAdd(router, new Device(new Entry(router, State.Assigned), "Gateway"));
        }
        var result = devices.Values.OrderBy(d => d.Entry.Address).ToArray();
        await Parallel.ForEachAsync(Enumerable.Range(0, result.Length), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token }, async (i, ct) =>
        {
            var device = result[i];
            if (device.Source == "Local") return;
            var ip = IPAddress.Parse(device.Entry.IP);
            try
            {
                if (await responds(ip, ct)) device = device with { Source = "Active" };
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            result[i] = device;
            if (onlyResponders && device.Source != "Active") return;
            if (!lookupNames || device.Entry.Host.Length > 0) return;
            try
            {
                var name = (await Dns.GetHostEntryAsync(ip).WaitAsync(TimeSpan.FromSeconds(1), ct)).HostName;
                if (name != device.Entry.IP) device = device with { Entry = device.Entry with { Host = name } };
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            result[i] = device;
        });
        // ICMP may have populated a previously missing ARP entry.
        try
        {
            var cache = Neighbors(await readCache(token), network).ToLookup(e => e.Address);
            for (int i = 0; i < result.Length; i++)
            {
                var device = result[i];
                var entry = cache[device.Entry.Address].LastOrDefault();
                if (entry == null || device.Source == "Local") continue;
                result[i] = device with { Entry = device.Entry with { Mac = entry.Mac } };
            }
        }
        catch (Exception) when (!token.IsCancellationRequested) { }
        return result;
    }
}

public sealed partial class Store
{
    // Read saved devices and gateways only. Close each reader before waiting for the network.
    internal async IAsyncEnumerable<(Entry Item, bool Responded)[]> CheckRegistered(IEnumerable<Subnet> subnets,
        Network[] ranges, Func<IPAddress, CancellationToken, Task<bool>> echo,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token, string gateway = "")
    {
        IEnumerable<Entry> Registered()
        {
            if (gateway.Length > 0 && Network.Parse(gateway) is var router && ranges.Any(n => n.Contains(router)))
                yield return new Entry(router);
            foreach (var subnet in subnets)
            {
                if (!ranges.Any(n => n.Start <= subnet.Net.End && n.End >= subnet.Net.Start)) continue;
                for (long offset = 0; ; offset += 256)
                {
                    token.ThrowIfCancellationRequested();
                    var page = Occupied(subnet, offset, 256).ToArray();
                    foreach (var entry in page)
                        if (ranges.Any(n => n.Contains(entry.Address))) yield return entry;
                    if (page.Length < 256) break;
                }
            }
        }
        foreach (var batch in Registered().DistinctBy(e => e.Address).Chunk(8))
        {
            var results = await Task.WhenAll(batch.Select(async e =>
            {
                try { return (e, await echo(IPAddress.Parse(e.IP), token)); }
                catch (Exception) when (!token.IsCancellationRequested) { return (e, false); }
            }));
            token.ThrowIfCancellationRequested();
            yield return results;
        }
    }
}
