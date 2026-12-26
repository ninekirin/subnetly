using ExcelDataReader;
using System.Text;
using System.Text.RegularExpressions;

namespace Subnetly;

// Parse into a preview first. The selected database is never mutated by an Excel import.
public sealed class WorkbookImport
{
    public sealed record Block(Subnet Subnet, List<Entry> Entries);
    readonly Dictionary<(string, string), Block> blocks = [];
    readonly Dictionary<string, Parameter> fields = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string, long), int> occurrences = [];
    readonly HashSet<string> nativeFields = [];
    public IEnumerable<Block> Blocks => blocks.Values;
    public IEnumerable<Parameter> Fields => fields.Values;
    public int Skipped { get; private set; }
    public int Duplicates { get; private set; }
    public bool Inferred { get; private set; }
    public int Count => Blocks.Sum(b => b.Entries.Count);

    public static WorkbookImport Read(string path, int prefix = 24)
    {
        if (prefix is < 0 or > 32) throw new FormatException();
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
                case AddressExport.Signature: plan.ReadBlock(first, Remaining()); break;
                case AddressExport.FieldSignature: plan.ReadOptions(Remaining()); break;
                default: plan.Infer(reader.Name, Remaining().Prepend(first), prefix); break;
            }
        } while (reader.NextResult());
        if (plan.blocks.Count == 0 || plan.nativeFields.Any(f => !plan.fields.ContainsKey(f))) throw new FormatException();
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
    static readonly string[] IpNames = ["绑定ip", "綁定ip", "例外设备ip", "例外設備ip", "ip地址", "ip位址", "ipv4地址", "ipaddress", "ipv4address", "ipv4", "ip", "设备ip", "設備ip", "管理ip地址", "网络设备管理ip地址"];
    static int Match(string[] cols, params string[] aliases)
    {
        foreach (var name in aliases)
        {
            int index = Array.IndexOf(cols, name);
            if (index >= 0) return index;
        }
        return -1;
    }

    void Infer(string sheet, IEnumerable<string[]> rows, int prefix)
    {
        if (sheet.EndsWith("清单") || sheet.EndsWith("清單"))
        {
            var name = sheet[..^2];
            var options = rows.Select(r => At(r, 0).Trim()).Where(v => v != "" && v != name).Distinct().ToArray();
            if (name != "" && options.Length > 0) fields[name] = new(name, options);
            return;
        }
        string[]? header = null;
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
                var net = Resolve(address, mask, prefix);
                if (mask == "") Inferred = true;
                int repeat = occurrences.GetValueOrDefault((sheet, address));
                occurrences[(sheet, address)] = repeat + 1;
                if (repeat > 0) Duplicates++;
                string group = repeat == 0 ? sheet : $"{sheet} ({repeat + 1})";
                var key = (group, net.ToString());
                if (!blocks.TryGetValue(key, out var block))
                    blocks[key] = block = new(new(0, group, "", net), []);
                var values = extras.Where(p => At(row, p.Key) != "").ToDictionary(p => p.Value, p => row[p.Key]);
                if (status >= 0 && At(row, status) != "" && !Enum.GetNames<State>().Any(k => Texts.IsTranslation(k, At(row, status))))
                {
                    var name = header[status].Trim();
                    fields.TryAdd(name, new(name, []));
                    values[name] = At(row, status);
                }
                block.Entries.Add(new(address, Status(At(row, status), false), At(row, host), MacAddress.Normalize(At(row, mac)), At(row, note), At(row, port), Entry.Pack(values)));
            }
            catch (FormatException) { Skipped++; }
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

    public void Create(string destination)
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
            File.Move(temp, destination);
        }
        finally { File.Delete(temp); }
    }
}
