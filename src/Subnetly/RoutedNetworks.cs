using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;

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

    internal static async Task<List<Device>> Check(Network net, CancellationToken token,
        Func<IPAddress, CancellationToken, Task<bool>>? ping = null)
    {
        if (!IsPrivate(net) || net.Prefix < 24) throw new FormatException();
        var candidates = Enumerable.Range(0, (int)net.Usable).Select(i => new Entry(net.First + i, State.Assigned))
            .ToDictionary(e => e.Address, e => new Device(e, "Neighbors"));
        var results = await LocalNetwork.CheckKnown(candidates, "", net, ping ?? Responds,
            _ => Task.FromResult(""), token, lookupNames: ping == null, onlyResponders: true);
        return results.Where(d => d.Source == "Active").ToList();
    }

    static async Task<bool> Responds(IPAddress address, CancellationToken token)
    {
        using var ping = new Ping();
        return (await ping.SendPingAsync(address, 750).WaitAsync(token)).Status == IPStatus.Success;
    }
}
