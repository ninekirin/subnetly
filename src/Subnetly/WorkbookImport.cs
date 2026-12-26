using ExcelDataReader;
using System.Text;
using System.Text.RegularExpressions;

namespace Subnetly;

// Parse into a preview first. Build the entire database before touching an existing destination.
public sealed class WorkbookImport
{
    public sealed record Block(Subnet Subnet, List<Entry> Entries);
    readonly Dictionary<(string, string), Block> blocks = [];
    readonly Dictionary<string, Parameter> fields = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<(string, long)> occupied = [];
    readonly List<(string Group, Entry Item)> automatic = [];
    readonly HashSet<string> nativeFields = [];
    public IEnumerable<Block> Blocks => blocks.Values;
    public IEnumerable<Parameter> Fields => fields.Values;
    public HashSet<string> NameColumns { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Entry, string> names = new(ReferenceEqualityComparer.Instance);
    public int Skipped { get; private set; }
    public int Duplicates { get; private set; }
    public bool Inferred { get; private set; }
    public int Count => Blocks.Sum(b => b.Entries.Count);

    public static WorkbookImport Read(string path, int prefix = -1, string? nameColumn = null, string? groupColumn = null)
    {
        if (prefix is < -1 or > 32) throw new FormatException();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = ExcelReaderFactory.CreateReader(input);
        var plan = new WorkbookImport();
        do
        {
            if (!reader.Read()) continue;
            string[] Row() => Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetValue(i) switch
            {
                DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss"),
                var v => v?.ToString() ?? ""
            }).ToArray();
            IEnumerable<string[]> Remaining()
            {
                while (reader.Read()) yield return Row();
            }
            var first = Row();
            switch (first.FirstOrDefault())
            {
                case string tag when tag.StartsWith(AddressExport.Compact, StringComparison.Ordinal):
                    plan.ReadBlock([AddressExport.Signature, At(first, 1), At(first, 2), tag[AddressExport.Compact.Length..], .. first.Skip(3)], Remaining());
                    break;
                case AddressExport.Signature: plan.ReadBlock(first, Remaining()); break;
                case AddressExport.FieldSignature: plan.ReadOptions(Remaining()); break;
                default: plan.Infer(reader.Name, Remaining().Prepend(first), prefix, nameColumn, groupColumn); break;
            }
        } while (reader.NextResult());
        foreach (var batch in plan.automatic.GroupBy(e => e.Group))
            foreach (var subnet in Aggregate(batch.Select(e => e.Item)))
                foreach (var entry in subnet.Entries) plan.Add(batch.Key, subnet.Net, entry);
        plan.automatic.Clear();
        plan.occupied.Clear();
        if (plan.blocks.Count == 0 || plan.nativeFields.Any(f => !plan.fields.ContainsKey(f))) throw new FormatException();
        foreach (var (key, block) in plan.blocks.ToArray())
        {
            var name = block.Entries.Select(e => plan.names.GetValueOrDefault(e))
                .Where(v => !string.IsNullOrWhiteSpace(v)).GroupBy(v => v)
                .OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
            if (name != null) plan.blocks[key] = block with { Subnet = block.Subnet with { Name = name } };
        }
        plan.names.Clear();
        return plan;
    }

    static string At(string[] row, int index) => index >= 0 && index < row.Length ? row[index] : "";

    static State Status(string text, bool strict)
    {
        foreach (var value in Enum.GetValues<State>())
            if (Texts.IsTranslation(value.ToString(), text.Trim())) return value;
        if (strict) throw new FormatException();
        return text.Trim() switch { "未使用" or "空闲中" or "空閒" => State.Available, "保留" or "预留中" => State.Reserved, _ => State.Assigned };
    }

    void ReadBlock(string[] meta, IEnumerable<string[]> rows)
    {
        var s = new Subnet(0, At(meta, 1), At(meta, 2), new(At(meta, 3)), At(meta, 4), At(meta, 5), At(meta, 6));
        var block = new Block(s, []);
        if (!blocks.TryAdd((s.Folder, s.Net.ToString()), block)) throw new FormatException();
        string[]? header = null;
        HashSet<long> addresses = [];
        foreach (var row in rows)
        {
            if (header == null)
            {
                header = row.Skip(6).TakeWhile(v => v != "").ToArray();
                if (header.Distinct().Count() != header.Length) throw new FormatException();
                nativeFields.UnionWith(header);
                continue;
            }
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            long ip = Network.Parse(row[0].Trim());
            if (!s.Net.Contains(ip) || !addresses.Add(ip)) throw new FormatException();
            var extra = new Dictionary<string, string>();
            for (int i = 0; i < header.Length; i++)
                if (At(row, i + 6) != "") extra[header[i]] = row[i + 6];
            block.Entries.Add(new(ip, Status(At(row, 3), true), At(row, 1), At(row, 2), At(row, 4), At(row, 5), Entry.Pack(extra)));
        }
    }

    void ReadOptions(IEnumerable<string[]> rows)
    {
        List<string>[]? choices = null;
        string[] header = [];
        foreach (var row in rows)
        {
            if (choices == null)
            {
                header = row.TakeWhile(v => v != "").ToArray();
                choices = header.Select(_ => new List<string>()).ToArray();
                continue;
            }
            for (int i = 0; i < choices.Length; i++)
                if (!string.IsNullOrWhiteSpace(At(row, i))) choices[i].Add(row[i]);
        }
        for (int i = 0; i < header.Length; i++)
            if (!fields.TryAdd(header[i], new(header[i], choices![i].ToArray()))) throw new FormatException();
    }

    static string Key(string s) => Regex.Replace(s.ToLowerInvariant(), @"[\s_\-（）()＊*]", "");
    static readonly string[] IpNames = ["绑定ip", "綁定ip", "例外设备ip", "例外設備ip", "ip地址", "ip位址", "ipv4地址", "equipmentip", "deviceip", "hostip", "ipaddress", "ipv4address", "ipv4", "ip", "设备ip", "設備ip", "管理ip地址", "网络设备管理ip地址"];
    static int Match(string[] cols, params string[] aliases)
    {
        foreach (var name in aliases)
        {
            int index = Array.IndexOf(cols, name);
            if (index >= 0) return index;
        }
        return -1;
    }

    void Infer(string sheet, IEnumerable<string[]> rows, int prefix, string? nameColumn, string? groupColumn)
    {
        if (sheet.EndsWith("清单") || sheet.EndsWith("清單"))
        {
            var name = sheet[..^2];
            var options = rows.Select(r => At(r, 0).Trim()).Where(v => v != "" && v != name).Distinct().ToArray();
            if (name != "" && options.Length > 0) fields[name] = new(name, options);
            return;
        }
        string[]? header = null;
        int naming = -1, grouping = -1;
        int ip = -1, mac = -1, host = -1, port = -1, note = -1, status = -1, cidr = -1;
        Dictionary<int, string> extras = [];
        foreach (var row in rows)
        {
            if (header == null)
            {
                var cols = row.Select(Key).ToArray();
                ip = Match(cols, IpNames);
                if (ip < 0) continue;
                header = row;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < row.Length; i++)
                {
                    var title = row[i].Trim();
                    if (title.Length == 0 || !seen.Add(title))
                        title = $"[{AddressExport.ColumnName(i)}] {title}".TrimEnd();
                    NameColumns.Add(title);
                    if (title.Equals(nameColumn, StringComparison.OrdinalIgnoreCase)) naming = i;
                    if (title.Equals(groupColumn, StringComparison.OrdinalIgnoreCase)) grouping = i;
                }
                host = Match(cols, "hostname", "计算机名", "主机名", "主機名稱", "设备名称", "電腦名稱", "设备名", "host", "name");
                mac = Match(cols, "绑定mac", "綁定mac", "mac地址", "mac位址", "macaddress", "mac", "物理地址");
                port = Match(cols, "交换机端口", "交換器連接埠", "端口", "switchport", "port", "接口");
                note = Match(cols, "备注信息", "备注", "備註", "描述", "description", "notes", "remark");
                status = Match(cols, "状态", "狀態", "status");
                cidr = Match(cols, "cidr", "网段", "子网", "subnet", "子网掩码", "subnetmask", "prefix");
                for (int i = 0; i < cols.Length; i++)
                {
                    if (new[] { ip, mac, host, port, note, status }.Contains(i) || cols[i] == "") continue;
                    var name = row[i].Trim();
                    if (extras.Values.Contains(name)) name += $" ({i + 1})";
                    extras[i] = name;
                    fields.TryAdd(name, new(name, []));
                }
                continue;
            }
            if (row.All(string.IsNullOrWhiteSpace)) continue;
            try
            {
                var parts = At(row, ip).Trim().Split('/');
                if (parts.Length > 2) throw new FormatException();
                long address = Network.Parse(parts[0]);
                var mask = parts.Length == 2 ? parts[1] : At(row, cidr).Trim();
                var net = Resolve(address, mask, Math.Max(0, prefix));
                if (mask == "") Inferred = true;
                var source = At(row, grouping).Trim();
                if (source.Length == 0) source = sheet;
                var group = source;
                int repeat = 1;
                while (!occupied.Add((group, address))) group = $"{source} ({++repeat})";
                if (repeat > 1) Duplicates++;
                var values = extras.Where(p => At(row, p.Key) != "").ToDictionary(p => p.Value, p => row[p.Key]);
                if (status >= 0 && At(row, status) != "" && !Enum.GetNames<State>().Any(k => Texts.IsTranslation(k, At(row, status))))
                {
                    var name = header[status].Trim();
                    fields.TryAdd(name, new(name, []));
                    values[name] = At(row, status);
                }
                var entry = new Entry(address, Status(At(row, status), false), At(row, host), MacAddress.Normalize(At(row, mac)), At(row, note), At(row, port), Entry.Pack(values));
                if (naming >= 0) names[entry] = At(row, naming).Trim();
                if (mask == "" && prefix == -1) automatic.Add((group, entry));
                else Add(group, net, entry);
            }
            catch (FormatException) { Skipped++; }
        }
    }

    void Add(string group, Network net, Entry entry)
    {
        var key = (group, net.ToString());
        if (!blocks.TryGetValue(key, out var block))
            blocks[key] = block = new(new(0, group, "", net), []);
        block.Entries.Add(entry);
    }

    // Split busy branches, but keep sparse siblings together inside a /18.
    public static IEnumerable<(Network Net, List<Entry> Entries)> Aggregate(IEnumerable<Entry> items)
    {
        foreach (var root in items.GroupBy(e => e.Address >> 14))
            foreach (var block in Divide(root.ToList(), 18)) yield return block;

        static IEnumerable<(Network, List<Entry>)> Divide(List<Entry> rows, int bits)
        {
            if (bits < 24)
            {
                var halves = rows.GroupBy(e => e.Address >> (31 - bits)).ToList();
                if (halves.Count == 1 || halves.All(g => g.Count() >= 8) || rows.Count > 128)
                {
                    foreach (var half in halves)
                        foreach (var child in Divide(half.ToList(), bits + 1)) yield return child;
                    yield break;
                }
            }
            var net = new Network($"{rows[0].IP}/{bits}");
            var usable = rows.Where(e => net.Contains(e.Address)).ToList();
            if (usable.Count > 0) yield return (net, usable);
            foreach (var edge in rows.Where(e => !net.Contains(e.Address))) yield return (new Network($"{edge.IP}/32"), [edge]);
        }
    }

    static Network Resolve(long address, string mask, int prefix)
    {
        if (mask.Contains('/')) mask = mask.Split('/').Last();
        if (mask.Contains('.'))
        {
            long bits = Network.Parse(mask);
            prefix = System.Numerics.BitOperations.PopCount((uint)bits);
            if (new Network($"0.0.0.0/{prefix}").Mask != bits) throw new FormatException();
        }
        else if (mask != "" && !int.TryParse(mask, out prefix)) throw new FormatException();
        var net = new Network($"{Network.Ip(address)}/{prefix}");
        if (net.Contains(address)) return net;
        if (mask != "") throw new FormatException();
        return new($"{Network.Ip(address)}/32");
    }

    internal static string Destination(string path)
    {
        const string extension = ".subnetly";
        while (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            path = path[..^extension.Length];
        return path + extension;
    }

    public void Create(string destination, bool replace = false, bool upgrade = false)
    {
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var db = new Store(temp, true))
            {
                foreach (var field in Fields) db.Define(field);
                foreach (var block in Blocks)
                {
                    var s = block.Subnet;
                    db.Import(s with { Id = db.Save(s) }, block.Entries);
                }
            }
            if (replace && File.Exists(destination) && new FileInfo(destination).Length > 0)
            {
                using var source = new Store(temp);
                using var target = upgrade ? Store.Upgrade(destination) : new Store(destination);
                source.CopyTo(target);
            }
            else File.Move(temp, destination, replace);
        }
        finally { File.Delete(temp); }
    }
}
