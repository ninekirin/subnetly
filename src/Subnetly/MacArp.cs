using System.Runtime.InteropServices;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Subnetly;

// Read inside the app so macOS checks the signed app's Network Topology Observation entitlement.
internal static class MacArp
{
    [DllImport("libSystem.B.dylib", EntryPoint = "sysctl")]
    static extern int Sysctl(int[] name, uint length, [Out] byte[]? buffer, ref nuint size, IntPtr value, nuint valueSize);

    [DllImport("libSystem.B.dylib", EntryPoint = "if_nametoindex")]
    static extern uint InterfaceIndex(string name);

    internal static string Read(string adapter)
    {
        uint index = InterfaceIndex(adapter);
        if (index == 0) return "";
        // CTL_NET, PF_ROUTE, protocol, AF_INET, NET_RT_FLAGS, RTF_LLINFO
        int[] query = [4, 17, 0, 2, 2, 0x400];
        nuint size = 0;
        if (Sysctl(query, (uint)query.Length, null, ref size, IntPtr.Zero, 0) != 0 || size is 0 or > 16 * 1024 * 1024)
            return "";
        var data = new byte[(int)size];
        if (Sysctl(query, (uint)query.Length, data, ref size, IntPtr.Zero, 0) != 0 || size > (nuint)data.Length)
            return "";
        return Parse(data.AsSpan(0, (int)size), index);
    }

    internal static string Parse(ReadOnlySpan<byte> data, uint index)
    {
        // Darwin route.h: rt_msghdr v5 followed by RTA_DST (sockaddr_in) and RTA_GATEWAY (sockaddr_dl).
        const int header = 92, ipv4 = 16, linkHeader = 8;
        var rows = new StringBuilder();
        while (data.Length >= header)
        {
            int length = ReadUInt16LittleEndian(data);
            if (length < header || length > data.Length) break;
            var message = data[..length];
            data = data[length..];
            if (message[2] != 5 || (message[12] & 3) != 3 || length < header + ipv4 + linkHeader) continue;
            var destination = message[header..];
            if (destination[0] != ipv4 || destination[1] != 2) continue;
            var link = destination[ipv4..];
            int offset = linkHeader + link[5]; // skip interface name
            if (link[1] != 18 || ReadUInt16LittleEndian(link[2..]) != index || link[6] != 6 ||
                link[0] > link.Length || offset + 6 > link[0]) continue;
            rows.Append(Network.Ip(ReadUInt32BigEndian(destination[4..]))).Append(' ')
                .AppendLine(BitConverter.ToString(link.Slice(offset, 6).ToArray()));
        }
        return rows.ToString();
    }
}
