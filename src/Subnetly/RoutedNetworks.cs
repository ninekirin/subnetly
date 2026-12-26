using System.Diagnostics;
using System.Net;

namespace Subnetly;

internal static class RoutedNetworks
{
    static readonly Network[] Private = [new("10.0.0.0/8"), new("172.16.0.0/12"), new("192.168.0.0/16")];
    internal static bool IsPrivate(Network n) => Private.Any(p => n.Start >= p.Start && n.End <= p.End);

    internal static IEnumerable<string> Parse(string text, string adapter, string local)
    {
        foreach (var line in text.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || !(parts.Contains(adapter) || parts.Contains(local))) continue;
            Network net;
            try
            {
                var dest = parts[0].Split('/');
                var bytes = dest[0].Split('.');
                var prefix = dest.Length == 2 ? dest[1] : (bytes.Length * 8).ToString();
                if (parts.Length >= 5 && parts[3] == local)
                    prefix = System.Numerics.BitOperations.PopCount((uint)Network.Parse(parts[1])).ToString();
                net = new Network($"{string.Join(".", bytes.Concat(Enumerable.Repeat("0", 4 - bytes.Length)))}/{prefix}");
            }
            catch (Exception e) when (e is FormatException or ArgumentOutOfRangeException) { continue; }
            if (net.Prefix < 32 && IsPrivate(net)) yield return net.ToString();
        }
    }

    internal static async Task<string> Read(CancellationToken token)
    {
        var info = OperatingSystem.IsMacOS() ? new ProcessStartInfo("/usr/sbin/netstat", "-rn -f inet")
            : OperatingSystem.IsWindows() ? new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "route.exe"), "print -4")
            : new ProcessStartInfo("ip", "-4 route show");
        info.RedirectStandardOutput = true;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        try
        {
            using var process = Process.Start(info)!;
            return await process.StandardOutput.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or OperationCanceledException) { return ""; }
    }

    internal static bool SupportsInventory(Network net) => IsPrivate(net) && net.Prefix >= 24;

    internal static long[] InventoryAddresses(Network net)
    {
        if (!SupportsInventory(net)) throw new FormatException();
        return Enumerable.Range(0, (int)net.Usable).Select(i => net.First + i).ToArray();
    }

    internal static async Task<List<Device>> Check(Network net, CancellationToken token,
        Func<IPAddress, CancellationToken, Task<bool>>? ping = null, IProgress<PingProgress>? progress = null)
    {
        // Off-link ARP entries belong to the next hop, not to remote devices.
        var results = await LocalNetwork.CheckKnown([], "", net, ping ?? LocalNetwork.Responds,
            _ => Task.FromResult(""), token, lookupNames: ping == null, includeRange: true, progress: progress);
        return results.ToList();
    }
}
