using System.Text;

namespace ItemFinder;

/// <summary>Dev probe (--mapspots "*bossquests"): which quests create each boss and where. Prints per boss its NPC
/// records, the quests whose aliases create them (ALCO) or name them in scripts (VMAD bytes), and those quests'
/// places: forced refs (ALFR), forced locations (ALFL -> LCTN MNAM marker), create-at aliases (ALCA).</summary>
static class BossProbe
{
    public static void Run(GameData game, GameIndex idx, List<Category> cats)
    {
        var esm = new FileInfo(Path.Combine(game.DataFolder, "SeventySix.esm"));
        var names = Loc.ReadStrings(game, "en");
        var edid = new Dictionary<uint, string>();
        var npcRace = new Dictionary<uint, uint>();
        var npcTpl = new Dictionary<uint, List<uint>>();
        var lvln = new Dictionary<uint, List<uint>>();
        var lctnMarker = new Dictionary<uint, uint>();
        var refPos = new Dictionary<uint, (uint World, float X, float Y)>();
        var quests = new List<(uint Id, string Name, List<(string Tag, byte[] Val)> Subs)>();
        var stack = new Stack<(long End, int Type, uint Label)>();
        using var fs = new FileStream(esm.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 20);
        var head = new byte[24];
        while (fs.Position + 24 <= fs.Length)
        {
            long pos = fs.Position;
            while (stack.Count > 0 && pos >= stack.Peek().End) stack.Pop();
            fs.ReadExactly(head);
            string type = Encoding.ASCII.GetString(head, 0, 4);
            uint size = BitConverter.ToUInt32(head, 4);
            if (type == "GRUP") { stack.Push((pos + size, BitConverter.ToInt32(head, 12), BitConverter.ToUInt32(head, 8))); continue; }
            uint flags = BitConverter.ToUInt32(head, 8), fid = BitConverter.ToUInt32(head, 12);
            if (type is not ("REFR" or "ACHR" or "NPC_" or "LVLN" or "QUST" or "LCTN")) { fs.Seek(size, SeekOrigin.Current); continue; }
            var body = new byte[size];
            fs.ReadExactly(body);
            try { if ((flags & 0x40000) != 0) body = Zlib.Decompress(body[4..], BitConverter.ToInt32(body, 0)); } catch { continue; }
            var subs = GameIndex.Subrecords(body).Select(s => (s.Item1, s.Item2.ToArray())).ToList();
            foreach (var (t, v) in subs) if (t == "EDID") { edid[fid] = Encoding.ASCII.GetString(v).TrimEnd('\0'); break; }
            switch (type)
            {
                case "REFR" or "ACHR":
                    uint world = 0;
                    foreach (var (_, t, label) in stack) if (t == 1) { world = label; break; }
                    foreach (var (t, v) in subs) if (t == "DATA" && v.Length >= 12) refPos[fid] = (world, BitConverter.ToSingle(v, 0), BitConverter.ToSingle(v, 4));
                    break;
                case "NPC_":
                    foreach (var (t, v) in subs)
                        if (t == "RNAM" && v.Length == 4) npcRace[fid] = BitConverter.ToUInt32(v);
                        else if (t == "TPLT" && v.Length == 4 || t == "TPTA" && v.Length % 4 == 0)
                            for (int i = 0; i + 4 <= v.Length; i += 4)
                                if (BitConverter.ToUInt32(v, i) is uint tp and not 0) (npcTpl.TryGetValue(fid, out var l) ? l : npcTpl[fid] = new()).Add(tp);
                    break;
                case "LVLN":
                    lvln[fid] = subs.Where(s => s.Item1 == "LVLO" && s.Item2.Length >= 4).Select(s => BitConverter.ToUInt32(s.Item2, 0)).ToList();
                    break;
                case "LCTN":
                    foreach (var (t, v) in subs) if (t == "MNAM" && v.Length == 4) lctnMarker[fid] = BitConverter.ToUInt32(v);
                    break;
                case "QUST":
                    string qn = "";
                    foreach (var (t, v) in subs) if (t == "FULL" && v.Length == 4) { qn = names.GetValueOrDefault(BitConverter.ToUInt32(v)) ?? ""; break; }
                    quests.Add((fid, qn, subs));
                    break;
            }
        }
        Console.WriteLine($"{quests.Count} quests, {lctnMarker.Count} locations with markers, {refPos.Count:N0} refs");
        string Ed(uint id) => edid.GetValueOrDefault(id) ?? id.ToString("X8");
        string Where(uint refId) => refPos.TryGetValue(refId, out var p)
            ? $"{Ed(refId)} world {p.World:X} ({p.X:F0},{p.Y:F0})" + (p.World == WorldSpots.Appalachia ? $" px {WorldSpots.ToMap(p.X, p.Y).U * 4096:F0},{WorldSpots.ToMap(p.X, p.Y).V * 4096:F0}" : "") : Ed(refId) + " (no pos)";

        var racesByModel = WorldSpots.BuildRacesByModel(idx);
        foreach (var e in cats.Where(c => c.Name == "Bosses").SelectMany(c => c.Entries))
        {
            var races = e.Models.SelectMany(m => racesByModel.GetValueOrDefault(Catalog.NormalizeModel(m)) ?? new()).ToHashSet();
            // the boss's NPCs: of its races, then NPCs templated on those, then lists holding any of them
            var npcs = npcRace.Where(kv => races.Contains(kv.Value)).Select(kv => kv.Key).ToHashSet();
            for (int round = 0; round < 3; round++)
                foreach (var (n, tps) in npcTpl) if (tps.Any(npcs.Contains)) npcs.Add(n);
            var targets = new HashSet<uint>(npcs);
            for (int round = 0; round < 3; round++)
                foreach (var (l, m) in lvln) if (m.Any(targets.Contains)) targets.Add(l);
            Console.WriteLine($"\n== {e.Shown}: races {string.Join(",", races.Select(Ed))}; {npcs.Count} NPCs, {targets.Count - npcs.Count} lists");
            if (targets.Count > 400) { Console.WriteLine("   (common race - skipped)"); continue; }
            foreach (var q in quests)
            {
                var hits = new List<string>();
                foreach (var (t, v) in q.Subs)
                    if (t == "ALCO" && v.Length >= 4 && targets.Contains(BitConverter.ToUInt32(v, 0))) hits.Add("ALCO " + Ed(BitConverter.ToUInt32(v, 0)));
                    else if (t == "VMAD")
                        for (int i = 0; i + 4 <= v.Length; i++)
                            if (targets.Contains(BitConverter.ToUInt32(v, i))) { hits.Add("VMAD " + Ed(BitConverter.ToUInt32(v, i))); break; }
                if (hits.Count == 0) continue;
                Console.WriteLine($"  QUST {Ed(q.Id)} \"{q.Name}\": {string.Join(", ", hits.Distinct().Take(4))}");
                var places = new List<string>();
                foreach (var (t, v) in q.Subs)
                {
                    if (v.Length < 4) continue;
                    uint id = BitConverter.ToUInt32(v, 0);
                    if (t == "ALFR") places.Add("ref " + Where(id));
                    else if (t == "ALFL") places.Add("loc " + Ed(id) + (lctnMarker.TryGetValue(id, out var mk) ? " marker " + Where(mk) : " (no marker)"));
                }
                foreach (var p in places.Distinct().Take(8)) Console.WriteLine("     " + p);
            }
        }
    }
}
