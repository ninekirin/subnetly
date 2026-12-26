using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Zeroconf;

namespace Subnetly;

internal readonly record struct PingProgress(int Completed, int Total, int Replied);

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

    static bool UsableMac(string mac) => mac.Length == 17 && mac is not ("00:00:00:00:00:00" or "02:00:00:00:00:00")
        && (Convert.ToByte(mac[..2], 16) & 1) == 0;

    string OwnMac()
    {
        var mac = MacAddress.Normalize(Adapter.GetPhysicalAddress().ToString());
        return UsableMac(mac) ? mac : "";
    }

    public static IEnumerable<Entry> Neighbors(string text, Network net, string? adapter = null)
    {
        foreach (string line in text.Split('\n'))
        {
            var match = Regex.Match(line, @"(?:^|\s|\()(?<ip>\d{1,3}(?:\.\d{1,3}){3})\)?\s+(?:at\s+)?(?<mac>[a-fA-F0-9]{1,2}(?:[:-][a-fA-F0-9]{1,2}){5})(?=\s|$)(?:\s+on\s+(?<nic>\S+))?");
            if (!match.Success) continue;
            if (adapter != null && match.Groups["nic"].Value != adapter) continue;
            long ip;
            try { ip = Network.Parse(match.Groups["ip"].Value); } catch (FormatException) { continue; }
            if (!net.Contains(ip)) continue;
            var mac = string.Join(":", match.Groups["mac"].Value.Split(':', '-').Select(b => b.PadLeft(2, '0').ToUpperInvariant()));
            if (!UsableMac(mac)) continue;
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
            var snapshot = MacArp.Read(Adapter.Name);
            if (snapshot.Length > 0) return snapshot;
            info.FileName = "/usr/sbin/arp";
            foreach (var arg in new[] { "-n", "-i", Adapter.Name, "-a" }) info.ArgumentList.Add(arg);
        }
        else if (OperatingSystem.IsWindows())
        {
            info.FileName = Path.Combine(Environment.SystemDirectory, "arp.exe");
            foreach (var arg in new[] { "-a", "-N", Address.ToString() }) info.ArgumentList.Add(arg);
        }
        else return "";
        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        if (process.ExitCode != 0) throw new IOException();
        return output;
    }

    // Read a snapshot after Ping. A short second read handles delayed neighbor updates.
    static async Task<Entry[]> ReadNeighbors(Network net, Func<CancellationToken, Task<string>> read,
        HashSet<long> expected, CancellationToken token, Action? unavailable)
    {
        var rows = new Dictionary<long, Entry>();
        bool readOnce = false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) await Task.Delay(200, token);
            try
            {
                var text = await read(token);
                token.ThrowIfCancellationRequested();
                foreach (var row in Neighbors(text, net)) rows[row.Address] = row;
                readOnce = true;
                if (expected.IsSubsetOf(rows.Keys)) break;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
        }
        if (!readOnce || expected.Count > 0 && !expected.Overlaps(rows.Keys)) unavailable?.Invoke();
        return rows.Values.ToArray();
    }

    // Prefer the selected link for overlapping subnets. Never substitute the next hop.
    internal static LocalNetwork? InterfaceFor(LocalNetwork[] networks, LocalNetwork selected, long ip)
    {
        if (selected.Net.Contains(ip)) return selected;
        var links = networks.Where(n => n.Net.Contains(ip)).DistinctBy(n => n.Adapter.Name).Take(2).ToArray();
        return links.Length == 1 ? links[0] : null;
    }

    internal static Dictionary<long, string> MatchArp(string text, LocalNetwork[] networks,
        LocalNetwork selected, IEnumerable<long> missing)
    {
        var matches = new Dictionary<long, string>();
        foreach (var group in missing.GroupBy(ip => InterfaceFor(networks, selected, ip)))
        {
            if (group.Key is not { } link) continue;
            var ips = group.ToHashSet();
            var candidates = Neighbors(text, link.Net, link.Adapter.Name).Where(r => ips.Contains(r.Address));
            foreach (var rows in candidates.GroupBy(r => r.Address))
            {
                var mac = rows.First().Mac;
                if (rows.All(r => r.Mac == mac)) matches[rows.Key] = mac;
            }
        }
        return matches;
    }

    internal static async Task<Dictionary<long, string>> BatchMacs(LocalNetwork[] networks, LocalNetwork selected,
        IEnumerable<long> replies, CancellationToken token, Action unavailable,
        Func<LocalNetwork, CancellationToken, Task<string>>? read = null)
    {
        var found = new Dictionary<long, string>();
        foreach (var group in replies.GroupBy(ip => InterfaceFor(networks, selected, ip)))
        {
            if (group.Key is not { } link) continue;
            var ips = group.ToHashSet();
            long own = Network.Parse(link.Address.ToString());
            if (ips.Remove(own) && link.OwnMac() is { Length: > 0 } mac) found[own] = mac;
            if (ips.Count == 0) continue;
            var rows = await ReadNeighbors(link.Net, ct => read == null ? link.Cache(ct) : read(link, ct),
                ips, token, unavailable);
            foreach (var row in rows)
                if (ips.Contains(row.Address)) found[row.Address] = row.Mac;
        }
        return found;
    }

    internal async Task<(List<Device> Devices, bool Bonjour)> Discover(CancellationToken token,
        IProgress<PingProgress> progress, Network range, IEnumerable<long> registered, Action cacheUnavailable)
    {
        if (range.Start < Net.Start || range.End > Net.End) throw new ArgumentOutOfRangeException(nameof(range));
        var devices = new Dictionary<long, Device>();
        long own = Network.Parse(Address.ToString());
        if (range.Contains(own))
            devices[own] = new(new(own, State.Assigned, Dns.GetHostName(), OwnMac()), "Local");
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
                    if (ip == own || !range.Contains(ip)) continue;
                    var description = string.Join(", ", host.Services.Keys);
                    devices[ip] = new(new(ip, State.Assigned, host.DisplayName ?? "", Description: description), "Bonjour", description);
                }
        }
        catch (Exception) when (!token.IsCancellationRequested) { bonjour = false; }
        // Include cached neighbors when only known addresses will be checked.
        if (!RoutedNetworks.SupportsInventory(range))
        {
            try { MergeNeighbors(devices, Neighbors(await Cache(token), range)); }
            catch (Exception) when (!token.IsCancellationRequested) { }
        }
        var result = await CheckKnown(devices, Gateway, range, Responds, Cache, token,
            includeRange: RoutedNetworks.SupportsInventory(range), progress: progress, registered: registered, cacheUnavailable: cacheUnavailable);
        return (result.ToList(), bonjour);
    }

    internal static async Task<bool> Responds(IPAddress address, CancellationToken token)
    {
        using var ping = new Ping();
        return (await ping.SendPingAsync(address, 750).WaitAsync(token)).Status == IPStatus.Success;
    }

    static void MergeNeighbors(Dictionary<long, Device> devices, IEnumerable<Entry> neighbors)
    {
        foreach (var row in neighbors)
        {
            if (!devices.TryGetValue(row.Address, out var prior))
                devices[row.Address] = new Device(row, "Neighbors");
            else if (prior.Source != "Local")
                devices[row.Address] = prior with { Entry = prior.Entry with { Mac = row.Mac } };
        }
    }

    internal static async Task<Device[]> CheckKnown(Dictionary<long, Device> devices, string gateway, Network network,
        Func<IPAddress, CancellationToken, Task<bool>> responds, Func<CancellationToken, Task<string>>? readCache,
        CancellationToken token, bool lookupNames = true, bool includeRange = false, IProgress<PingProgress>? progress = null,
        IEnumerable<long>? registered = null, Action? cacheUnavailable = null)
    {
        token.ThrowIfCancellationRequested();
        if (gateway.Length > 0 && network.Contains(Network.Parse(gateway)))
        {
            var router = Network.Parse(gateway);
            devices.TryAdd(router, new Device(new Entry(router, State.Assigned), "Gateway"));
        }
        var addresses = includeRange ? RoutedNetworks.InventoryAddresses(network)
            : devices.Keys.Union(registered ?? []).Where(network.Contains).Order().ToArray();
        var options = new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token };
        var replied = new HashSet<long>();
        int completed = 0;
        progress?.Report(new(0, addresses.Length, 0));
        await Parallel.ForEachAsync(addresses, options, async (address, ct) =>
        {
            bool active = false;
            try { active = await responds(IPAddress.Parse(Network.Ip(address)), ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            ct.ThrowIfCancellationRequested();
            lock (replied)
            {
                if (active) replied.Add(address);
                progress?.Report(new(++completed, addresses.Length, replied.Count));
            }
        });

        // Read the interface cache after the final echo, before slower name lookups.
        foreach (var address in replied)
        {
            if (!devices.TryGetValue(address, out var existing))
                devices[address] = new Device(new Entry(address, State.Assigned), "Active");
            else if (existing.Source != "Local")
                devices[address] = existing with { Source = "Active" };
        }
        token.ThrowIfCancellationRequested();
        if (readCache != null)
        {
            var expected = replied.Where(ip => devices[ip].Source != "Local").ToHashSet();
            MergeNeighbors(devices, await ReadNeighbors(network, readCache, expected, token, cacheUnavailable));
        }
        token.ThrowIfCancellationRequested();
        var result = devices.Values.OrderBy(d => d.Entry.Address).ToArray();
        if (!lookupNames) return result;
        await Parallel.ForEachAsync(Enumerable.Range(0, result.Length), options, async (i, ct) =>
        {
            var device = result[i];
            if (device.Entry.Host.Length > 0 || device.Source == "Local") return;
            try
            {
                var ip = IPAddress.Parse(device.Entry.IP);
                var name = (await Dns.GetHostEntryAsync(ip).WaitAsync(TimeSpan.FromSeconds(1), ct)).HostName;
                if (name != device.Entry.IP) result[i] = device with { Entry = device.Entry with { Host = name } };
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
        });
        return result;
    }
}

public sealed partial class Store
{
    // Read saved devices and gateways only. Close each reader before waiting for the network.
    internal IEnumerable<Entry> Registered(IEnumerable<Subnet> subnets, Network[] ranges, CancellationToken token)
    {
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

    internal async IAsyncEnumerable<(Entry Item, bool Responded)[]> CheckRegistered(IEnumerable<Subnet> subnets,
        Network[] ranges, Func<IPAddress, CancellationToken, Task<bool>> echo,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        foreach (var batch in Registered(subnets, ranges, token).DistinctBy(e => e.Address).Chunk(8))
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
