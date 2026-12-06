using System.Text;

namespace ItemFinder;

/// <summary>Dev probe (--mapspots "*lvlmain"): how the generic "LvlMain*" enemies (2,500 spots) get their faction.
/// Prints LvlMainMelee's records: its templates, the lists' entries with the subrecords after each (conditions?).</summary>
static class MainFactionProbe
{
    public static void Run(GameData game, GameIndex idx)
    {
        var esm = new FileInfo(Path.Combine(game.DataFolder, "SeventySix.esm"));
        var recs = new Dictionary<uint, (string Type, List<(string Tag, byte[] Val)> Subs)>();
        var want = new[] { "NPC_", "LVLN", "LCTN", "KYWD", "GLOB", "FLST" };
        using var fs = new FileStream(esm.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        var head = new byte[24];
        while (fs.Position + 24 <= fs.Length)
        {
            fs.ReadExactly(head);
            string type = Encoding.ASCII.GetString(head, 0, 4);
            uint size = BitConverter.ToUInt32(head, 4);
            if (type == "GRUP") continue;
            uint flags = BitConverter.ToUInt32(head, 8), fid = BitConverter.ToUInt32(head, 12);
            if (!want.Contains(type)) { fs.Seek(size, SeekOrigin.Current); continue; }
            var body = new byte[size];
            fs.ReadExactly(body);
            try { if ((flags & 0x40000) != 0) body = Zlib.Decompress(body[4..], BitConverter.ToInt32(body, 0)); } catch { continue; }
            recs[fid] = (type, GameIndex.Subrecords(body).ToList());
        }
        string Ed(uint id) => recs.TryGetValue(id, out var r) && r.Subs.FirstOrDefault(s => s.Tag == "EDID").Val is { } v
            ? r.Type + " " + Encoding.ASCII.GetString(v).TrimEnd('\0') : id.ToString("X8");
        void Dump(uint id, int depth)
        {
            if (depth > 3 || !recs.TryGetValue(id, out var r)) return;
            string ind = new(' ', depth * 2);
            Console.WriteLine($"{ind}{Ed(id)} [{id:X8}]");
            foreach (var (t, v) in r.Subs)
            {
                if (t is "EDID" or "OBND" or "MODL" or "MODT" or "FULL") continue;
                string val = v.Length == 4 ? Ed(BitConverter.ToUInt32(v)) : v.Length >= 4 && t is "LVLO" ? Ed(BitConverter.ToUInt32(v)) + $" (+{v.Length - 4} bytes)" : $"{v.Length} bytes";
                if (t == "CTDA" && v.Length >= 16) val = $"fn {BitConverter.ToUInt16(v, 8)} p1 {Ed(BitConverter.ToUInt32(v, 12))} cmp {v[0]:X2} val {BitConverter.ToSingle(v, 4)}";
                Console.WriteLine($"{ind}  {t}: {val}");
            }
            foreach (var (t, v) in r.Subs)
                if ((t is "TPLT" or "LVLO" && v.Length >= 4)) Dump(BitConverter.ToUInt32(v), depth + 1);
                else if (t == "TPTA") for (int i = 0; i + 4 <= v.Length; i += 4) if (BitConverter.ToUInt32(v, i) is uint x and not 0) Dump(x, depth + 1);
        }
        Dump(0x001D513D, 0); // LvlMainMelee
        foreach (var (id, r) in recs)
        {
            if (r.Type != "LCTN" || !Ed(id).Contains("Helvetia", StringComparison.OrdinalIgnoreCase)) continue;
            Console.WriteLine($"{Ed(id)} [{id:X8}]");
            foreach (var (t, v) in r.Subs)
                Console.WriteLine($"  {t}: {v.Length} bytes" + (t == "KWDA" ? " " + string.Join(",", Enumerable.Range(0, v.Length / 4).Select(i => Ed(BitConverter.ToUInt32(v, i * 4)))) : v.Length == 4 ? " " + Ed(BitConverter.ToUInt32(v)) : ""));
        }
    }
}
