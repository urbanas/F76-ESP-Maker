using static ItemFinder.Loc;
using System.Text;

namespace ItemFinder;

/// <summary>Where things are in Appalachia, for the Map page and the Pip-Boy map in a build. Read from SeventySix.esm
/// in its own pass (only when the map is first used, ~15 s), cached in world-spots.bin until the game file changes.
/// Placed objects (REFR) in the APPALACHIA worldspace give X/Y; ones inside buildings are pinned at the building's
/// entrance outside (followed through doors, up to 6 rooms deep); other worldspaces and unlinked interiors are
/// skipped. Same rules as the F76 Spawn Map (D:\Repos\F76Map, tools/build_data.py).</summary>
public sealed class WorldSpots
{
    public const uint Appalachia = 0x25DA15;
    const int CacheVersion = 10; // 10: Loc.NamesStamp; 9: names from the game's own strings file; 2: enemy spawn spots (ByRace); 3, 4: only spawns of up to MaxKinds races;  5, 6: event bosses; 7: Generic; 8: interiors placed by name
    /// <summary>A creature spawn counts for its races only when it gives at most this many (else a generic spawn).</summary>
    const int MaxKinds = 20; // (2: Mothman 33, Super Mutant 73; 20: 460, 75; 40: Super Mutant 990, Deathclaw 939 - "random enemy" points)
    /// <summary>World units at the edges of the Pip-Boy paper map texture (papermap_city_d.dds, 4096 px). Not in the
    /// game files: measured in game 2026-12-05 against the game's own marker icons (95 icons, under 1 px off).</summary>
    public const float MapX0 = -292150, MapX1 = 290973, MapY0 = -291062, MapY1 = 291535;
    public const string MapTexture = @"textures\interface\pip-boy\papermap_city_d.dds";
    const float Cell = 4096;

    /// <summary>One pin: where on the map, the building it is inside (index into Insides; -1 = outdoors) and the
    /// event that brings it there (index into Events; -1 = always there). Maybe = a random spawn spot: its spawn list
    /// can give other items too (the server picks one), so the item is often not there (Dandy Boy Apples: 6 placed,
    /// ~1,200 random packaged-food spots - user 2026-12-07). Set by <see cref="For"/>, not cached.</summary>
    public readonly record struct Spot(float X, float Y, int Inside, int Event = -1, bool Maybe = false);
    /// <summary>An event that brings a boss: its name, and Crash = the boss is a rare "party crasher" there.</summary>
    public readonly record struct EventSpot(string Name, bool Crash);
    public readonly record struct Marker(float X, float Y, string Name, bool Region);

    public List<string> Insides { get; } = new();
    public List<Marker> Markers { get; } = new();
    /// <summary>Pins per placed base object (an item, or a spawn list that can give items).</summary>
    public Dictionary<uint, List<Spot>> ByBase { get; } = new();
    /// <summary>Enemy spawn spots per race: placed actors (ACHR) of a creature, or of a leveled creature whose
    /// template / spawn list can give that race.</summary>
    public Dictionary<uint, List<Spot>> ByRace { get; } = new();
    public List<EventSpot> Events { get; } = new();
    /// <summary>Enemy spots that can be any of many kinds: mostly the generic "LvlMain*" actors (~2,500; Helvetia's
    /// Scorched...) whose faction the server picks at run time (no location in the files says which). One map item.</summary>
    public List<Spot> Generic { get; } = new();
    /// <summary>Dev (`--mapspots "*zero"`): per race, how many generic spots could give it. Only right after a fresh
    /// read of the ESM (not cached).</summary>
    public Dictionary<uint, int> GenericByRace { get; } = new();
    /// <summary>Dev, the same: per placed base, why placements got no pin ("world X", "no way in: cell", "off the map").</summary>
    public Dictionary<uint, Dictionary<string, int>> Dropped { get; } = new();
    internal void Drop(uint b, string why)
    {
        var d = Dropped.TryGetValue(b, out var x) ? x : Dropped[b] = new();
        d[why] = d.GetValueOrDefault(why) + 1;
    }
    /// <summary>Dev, the same: interiors with no door path that got a place by their name (cell name: what it took).</summary>
    public Dictionary<string, string> ByName { get; } = new();
    public const string GenericId = "map:generic-enemies";
    public static readonly Color GenericColour = Color.FromArgb(255, 112, 67);
    /// <summary>The Map page's (and the build's) item for <see cref="Generic"/>: not in any category (nothing to glow).</summary>
    public static Entry GenericEntry() => new() { Id = GenericId, Category = "Generic enemies", Name = Tr("Generic enemy spots") };
    /// <summary>The pin's shape: 2 diamond = brought by an event, 1 square = inside a building, 0 dot;
    /// + <see cref="RandomShape"/> = drawn hollow (a random spawn, <see cref="Spot.Maybe"/>).</summary>
    public static int Shape(Spot p) => (p.Event >= 0 ? 2 : p.Inside >= 0 ? 1 : 0) | (p.Maybe ? RandomShape : 0);
    /// <summary>Shape flag: a random spawn spot (hollow pin). Shape &amp; 3 = dot / square / diamond.</summary>
    public const int RandomShape = 4;
    /// <summary>What the hover adds to the name: the event ("event: X" / "may crash the event X") or the building.</summary>
    public string Note(Spot p)
    {
        string inside = p.Inside >= 0 ? Insides[p.Inside] is { Length: > 0 } n ? n : Tr("a building") : "";
        if (p.Event < 0) return inside;
        var ev = Events[p.Event];
        string s = ev.Crash ? Tf("may crash the event {0}", ev.Name) : Tf("comes with the event {0}", ev.Name);
        return inside.Length > 0 ? s + " " + Tf("(inside {0}, marked at its entrance)", inside) : s;
    }
    /// <summary>Where events create a creature, per race: the event quest's place (its root / spawn centre ref).</summary>
    public Dictionary<uint, List<Spot>> ByRaceEvent { get; } = new();
    /// <summary>Every named event's place (for rules.json bossEvents without a map marker).</summary>
    public Dictionary<string, Spot> EventPlaces { get; } = new(StringComparer.OrdinalIgnoreCase);

    Dictionary<string, List<uint>>? byModel;
    Dictionary<string, List<uint>>? racesByModel;
    Dictionary<uint, List<uint>>? listsGiving;
    /// <summary>Placed spawn list -> every item it can give (nested lists followed; filled with listsGiving).</summary>
    readonly Dictionary<uint, HashSet<uint>> listGives = new();

    static string CachePath => AppPaths.File("world-spots.bin");
    static WorldSpots? loaded;

    /// <summary>The points the item rules name for things only random encounters bring (<see cref="PickRule.SpawnAt"/>): triggers,
    /// not in the item index.</summary>
    static HashSet<uint> RulePoints() => Rules.Current.Events.All.SelectMany(e => e.Picks).SelectMany(p => p.SpawnIds).ToHashSet();

    /// <summary>What the cache was made from besides the game file: the names, and the rules' points (new rules can name more).</summary>
    static string Stamp(GameData game) => Loc.NamesStamp(game) + "|at:" + string.Join(",", RulePoints().Order().Select(i => i.ToString("X8")));

    /// <summary>Map position (0..1 across the Pip-Boy map texture) of a world position.</summary>
    public static (float U, float V) ToMap(float x, float y) => ((x - MapX0) / (MapX1 - MapX0), (MapY1 - y) / (MapY1 - MapY0));

    /// <summary>Inside the play area: Appalachia with Burning Springs (west) and Skyline Valley (south).</summary>
    static bool InPlay(float x, float y) => x >= -67 * Cell && x <= 56 * Cell && y >= -73 * Cell && y <= 52 * Cell;

    public static WorldSpots Load(GameData game, GameIndex idx, Action<string> status)
    {
        if (loaded != null) return loaded;
        var esm = new FileInfo(Path.Combine(game.DataFolder, "SeventySix.esm"));
        if (File.Exists(CachePath))
            try
            {
                var cached = Read(CachePath, esm, Stamp(game));
                if (cached != null) return loaded = cached;
            }
            catch { }
        var built = Build(game, idx, esm, status);
        try { built.Write(CachePath, esm, Stamp(game)); } catch { }
        return loaded = built;
    }

    static WorldSpots Build(GameData game, GameIndex idx, FileInfo esm, Action<string> status)
    {
        status(Tr("Reading where things are in the world (first time after a game update, ~15 s)..."));
        var names = Loc.ReadStrings(game, "en");
        var points = RulePoints();
        var refs = new List<(uint Base, uint World, uint CellId, float X, float Y)>();
        var doors = new Dictionary<uint, (uint World, uint CellId, float X, float Y, uint Tel)>();
        var cells = new Dictionary<uint, string>(); // interior cells: name
        // creatures: an NPC's race and templates (TPLT / TPTA: an NPC or a leveled creature list), the lists' members
        var npcRace = new Dictionary<uint, uint>();
        var npcTpl = new Dictionary<uint, List<uint>>();
        var lvln = new Dictionary<uint, List<uint>>();
        // event quests: name, the creatures they create (alias ALCO + script properties), their places (ALFR refs);
        // the creatures' "party crasher" versions (a rare boss that can turn up at many events)
        var quests = new List<(string Name, List<uint> Creates, byte[]? Script, List<uint> Refs)>();
        var crashers = new HashSet<uint>();
        var questRefs = new Dictionary<uint, (uint World, uint CellId, float X, float Y, string EditorId)>();
        var ws = new WorldSpots();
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
            if (type == "GRUP")
            {
                stack.Push((pos + size, BitConverter.ToInt32(head, 12), BitConverter.ToUInt32(head, 8)));
                continue;
            }
            uint flags = BitConverter.ToUInt32(head, 8), fid = BitConverter.ToUInt32(head, 12);
            if (type is not ("REFR" or "ACHR" or "CELL" or "NPC_" or "LVLN" or "QUST")) { fs.Seek(size, SeekOrigin.Current); continue; }
            var body = new byte[size];
            fs.ReadExactly(body);
            try
            {
                if ((flags & 0x40000) != 0) body = Zlib.Decompress(body[4..], BitConverter.ToInt32(body, 0));
            }
            catch { continue; }
            uint world = 0, cell = 0;
            bool persistent = false;
            foreach (var (_, t, label) in stack)
            {
                if (t == 8) persistent = true;
                if (cell == 0 && t is 6 or 8 or 9 or 10) cell = label;
                if (world == 0 && t == 1) world = label;
            }
            if (type == "CELL")
            {
                bool interior = false;
                string name = "";
                foreach (var (tag, val) in GameIndex.Subrecords(body))
                    if (tag == "DATA" && val.Length >= 1) interior = (val[0] & 1) != 0;
                    else if (tag == "FULL" && val.Length == 4) name = names.GetValueOrDefault(BitConverter.ToUInt32(val)) ?? "";
                if (interior) cells[fid] = name.Trim();
                continue;
            }
            if (type == "QUST")
            {
                string qid = "", qname = "";
                var creates = new List<uint>();
                var qrefs = new List<uint>();
                byte[]? script = null;
                foreach (var (tag, val) in GameIndex.Subrecords(body))
                    if (tag == "EDID") qid = Encoding.ASCII.GetString(val).TrimEnd('\0');
                    else if (tag == "FULL" && val.Length == 4 && qname.Length == 0) qname = names.GetValueOrDefault(BitConverter.ToUInt32(val)) ?? "";
                    else if (tag == "ALCO" && val.Length >= 4) creates.Add(BitConverter.ToUInt32(val, 0));
                    else if (tag == "ALFR" && val.Length >= 4 && BitConverter.ToUInt32(val, 0) is uint fr and not 0) qrefs.Add(fr);
                    else if (tag == "VMAD") script = val;
                // only named events; not cut / debug / example quests
                if (qname.Length == 0 || qrefs.Count == 0 || System.Text.RegularExpressions.Regex.IsMatch(qid, "CUT|Debug|Example|Test", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                quests.Add((qname, creates, script, qrefs));
                continue;
            }
            if (type is "NPC_" or "LVLN")
                foreach (var (tag, val) in GameIndex.Subrecords(body))
                {
                    if (tag != "EDID") continue;
                    if (Encoding.ASCII.GetString(val).Contains("PartyCrasher", StringComparison.OrdinalIgnoreCase)) crashers.Add(fid);
                    break;
                }
            if (type == "NPC_")
            {
                foreach (var (tag, val) in GameIndex.Subrecords(body))
                    if (tag == "RNAM" && val.Length == 4) npcRace[fid] = BitConverter.ToUInt32(val);
                    else if (tag is "TPLT" && val.Length == 4 || tag == "TPTA" && val.Length % 4 == 0)
                        for (int i = 0; i + 4 <= val.Length; i += 4)
                            if (BitConverter.ToUInt32(val, i) is uint t and not 0)
                                (npcTpl.TryGetValue(fid, out var l) ? l : npcTpl[fid] = new()).Add(t);
                continue;
            }
            if (type == "LVLN")
            {
                var members = new List<uint>();
                foreach (var (tag, val) in GameIndex.Subrecords(body))
                    if (tag == "LVLO" && val.Length >= 4) members.Add(BitConverter.ToUInt32(val, 0));
                lvln[fid] = members;
                continue;
            }
            uint baseId = 0, tel = 0;
            float x = 0, y = 0;
            bool hasPos = false, mark = false;
            string markName = "", refEdid = "";
            foreach (var (tag, val) in GameIndex.Subrecords(body))
                switch (tag)
                {
                    case "EDID": refEdid = Encoding.ASCII.GetString(val).TrimEnd('\0'); break;
                    case "NAME" when val.Length == 4: baseId = BitConverter.ToUInt32(val); break;
                    case "DATA" when val.Length >= 12: x = BitConverter.ToSingle(val, 0); y = BitConverter.ToSingle(val, 4); hasPos = true; break;
                    case "XTEL" when val.Length >= 4: tel = BitConverter.ToUInt32(val); break;
                    case "XMRK": mark = true; break;
                    case "FULL" when mark && val.Length == 4: markName = names.GetValueOrDefault(BitConverter.ToUInt32(val)) ?? ""; break;
                }
            if (!hasPos) continue;
            // persistent refs (what quests point to; the quests come after the world in the file): kept by id
            if (persistent) questRefs[fid] = (world, cell, x, y, refEdid);
            if (tel != 0) doors[fid] = (world, cell, x, y, tel);
            if (mark && world == Appalachia && markName.Length > 0 && InPlay(x, y))
            {
                // regions come as "$REGION_THE_FOREST"; other $-names are unnamed internal markers
                if (markName.StartsWith("$REGION_"))
                    ws.Markers.Add(new(x, y, System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(markName[8..].Replace('_', ' ').ToLowerInvariant()), true));
                else if (!markName.StartsWith('$')) ws.Markers.Add(new(x, y, markName, false));
            }
            if (baseId != 0 && (idx.ById.ContainsKey(baseId) || points.Contains(baseId))) refs.Add((baseId, world, cell, x, y));
        }

        // interiors: the Appalachia door that leads into each (following doors room to room)
        var doorsIn = doors.Where(d => d.Value.World == 0).GroupBy(d => d.Value.CellId).ToDictionary(g => g.Key, g => g.Select(d => d.Value).ToList());
        var entrance = new Dictionary<uint, (float X, float Y)?>();
        (float X, float Y)? Entrance(uint cell)
        {
            if (entrance.TryGetValue(cell, out var known)) return known;
            var seen = new HashSet<uint> { cell };
            var frontier = new List<uint> { cell };
            (float, float)? found = null;
            for (int depth = 0; depth < 6 && found == null && frontier.Count > 0; depth++)
            {
                var next = new List<uint>();
                foreach (var c in frontier)
                {
                    foreach (var d in doorsIn.GetValueOrDefault(c) ?? new())
                    {
                        if (!doors.TryGetValue(d.Tel, out var t)) continue;
                        if (t.World == Appalachia) { found = (t.X, t.Y); break; }
                        if (t.World == 0 && seen.Add(t.CellId)) next.Add(t.CellId);
                    }
                    if (found != null) break;
                }
                frontier = next;
            }
            return entrance[cell] = found;
        }
        // no door path (Vault 63's sectors and Vault 76 are reached by elevator / load screen): the entrance of a
        // reachable interior, or the map marker, of the same name - or of a shorter form of it ("Vault 63 Sector 2"
        // -> "Vault 63"), down to two words. Not shelters (their name is a real place they are not at), not "... OLD"
        // leftover cells.
        var reachableByName = new Dictionary<string, (float X, float Y)>(StringComparer.OrdinalIgnoreCase);
        var markerByName = new Dictionary<string, (float X, float Y)>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in ws.Markers.Where(m => !m.Region)) markerByName.TryAdd(m.Name, (m.X, m.Y));
        bool reachableDone = false;
        var wayOf = new Dictionary<uint, (float X, float Y)?>();
        (float X, float Y)? Way(uint cell)
        {
            if (Entrance(cell) is { } e) return e;
            if (wayOf.TryGetValue(cell, out var known)) return known;
            if (!reachableDone)
            {
                reachableDone = true;
                // a name used at places far apart ("Diner Basement") says nothing: left out
                var shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (c, n) in cells)
                    if (n.Length > 0 && Entrance(c) is { } ce)
                    {
                        if (!reachableByName.TryGetValue(n, out var had)) reachableByName[n] = ce;
                        else if (Math.Abs(had.X - ce.X) + Math.Abs(had.Y - ce.Y) > 20000) shared.Add(n);
                    }
                foreach (var n in shared) reachableByName.Remove(n);
            }
            (float X, float Y)? found = null;
            var name = cells.GetValueOrDefault(cell) ?? "";
            if (name.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(name, @"Shelter|\bOLD\b"))
            {
                var words = name.Split(new[] { ' ', '-', ':', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                for (int n = words.Count; n >= 2 && found == null; n--)
                {
                    var key = string.Join(" ", words.Take(n));
                    var exact = n == words.Count ? name : key;
                    if (reachableByName.TryGetValue(exact, out var r) || reachableByName.TryGetValue(key, out r)) { found = r; ws.ByName[name] = "interior " + key; }
                    else if (markerByName.TryGetValue(exact, out var m) || markerByName.TryGetValue(key, out m)) { found = m; ws.ByName[name] = "marker " + key; }
                }
            }
            return wayOf[cell] = found;
        }

        var insideIndex = new Dictionary<string, int>();
        var dedupe = new HashSet<(uint, int, int, int)>();
        foreach (var (b, world, cell, x, y) in refs)
        {
            float px = x, py = y;
            int inside = -1;
            if (world == 0)
            {
                if (Way(cell) is not { } e) { ws.Drop(b, "no way in: " + (cells.GetValueOrDefault(cell) is { Length: > 0 } cn ? cn : $"cell {cell:X8}")); continue; }
                (px, py) = e;
                var name = cells.GetValueOrDefault(cell) ?? "";
                if (!insideIndex.TryGetValue(name, out inside)) { inside = insideIndex[name] = ws.Insides.Count; ws.Insides.Add(name); }
            }
            else if (world != Appalachia) { ws.Drop(b, $"world {world:X8}"); continue; }
            if (!InPlay(px, py)) { ws.Drop(b, "off the map"); continue; }
            if (!dedupe.Add((b, (int)px, (int)py, inside))) continue;
            (ws.ByBase.TryGetValue(b, out var l) ? l : ws.ByBase[b] = new()).Add(new(px, py, inside));
        }

        // enemies: each placed creature's spots go to every race it can come as (its own, its templates', and the
        // members' of the leveled lists it is made from - a "random super mutant" spot counts for each kind)
        var racesOf = new Dictionary<uint, HashSet<uint>>();
        HashSet<uint> Races(uint id, int depth)
        {
            if (racesOf.TryGetValue(id, out var known)) return known;
            var set = new HashSet<uint>();
            if (depth > 8) return set;
            racesOf[id] = set; // (a loop finds itself empty)
            if (npcRace.TryGetValue(id, out var r)) set.Add(r);
            foreach (var t in npcTpl.GetValueOrDefault(id) ?? new()) set.UnionWith(Races(t, depth + 1));
            foreach (var m in lvln.GetValueOrDefault(id) ?? new()) set.UnionWith(Races(m, depth + 1));
            return set;
        }
        foreach (var (b, spots) in ws.ByBase)
        {
            if (!npcRace.ContainsKey(b) && !npcTpl.ContainsKey(b)) continue;
            // a spot that can give any of many creatures ("random animal / cryptid / mutant") says little about one
            // kind: a Mothman came out at ~3,000 spots. Only spots of up to MaxKinds races count.
            var races = Races(b, 0);
            if (races.Count > MaxKinds)
            {
                ws.Generic.AddRange(spots);
                foreach (var race in races) ws.GenericByRace[race] = ws.GenericByRace.GetValueOrDefault(race) + spots.Count;
                continue;
            }
            foreach (var race in races)
            {
                var l = ws.ByRace.TryGetValue(race, out var x) ? x : ws.ByRace[race] = new();
                l.AddRange(spots);
            }
        }
        foreach (var (race, l) in ws.ByRace.ToList()) ws.ByRace[race] = l.Distinct().ToList();
        var generic = ws.Generic.Distinct().ToList();
        ws.Generic.Clear();
        ws.Generic.AddRange(generic);

        // event bosses: an event quest creates them (an alias, or its script names the creature / list); they are
        // at the event's place = its root / spawn centre ref (else its first placed ref), an inside one at the entrance
        var isCreature = new HashSet<uint>(npcRace.Keys.Concat(npcTpl.Keys).Concat(lvln.Keys));
        foreach (var (qname, creates, script, qrefs) in quests)
        {
            var placed = qrefs.Where(questRefs.ContainsKey).Select(r => questRefs[r]).ToList();
            var at = placed.FirstOrDefault(r => System.Text.RegularExpressions.Regex.IsMatch(r.EditorId, "Root|Cent(er|re)|SpawnMarker|StartMarker", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            if (at.EditorId == null) at = placed.FirstOrDefault(r => r.World == Appalachia);
            if (at.EditorId == null) at = placed.FirstOrDefault(r => r.World == 0);
            if (at.EditorId == null) continue;
            float px = at.X, py = at.Y;
            int inside = -1;
            if (at.World == 0)
            {
                if (Way(at.CellId) is not { } e) continue;
                (px, py) = e;
                var name = cells.GetValueOrDefault(at.CellId) ?? "";
                if (!insideIndex.TryGetValue(name, out inside)) { inside = insideIndex[name] = ws.Insides.Count; ws.Insides.Add(name); }
            }
            else if (at.World != Appalachia) continue;
            if (!InPlay(px, py)) continue;
            string shown = qname.StartsWith("Event: ") ? qname[7..] : qname;
            ws.EventPlaces.TryAdd(shown, new(px, py, inside));
            var made = new HashSet<uint>(creates.Where(isCreature.Contains));
            if (script != null)
                for (int i = 0; i + 4 <= script.Length; i++)
                    if (BitConverter.ToUInt32(script, i) is uint id && isCreature.Contains(id)) made.Add(id);
            foreach (var crash in new[] { false, true })
            {
                // a creature that only a few kinds can come as (not "any creature")
                var races = made.Where(m => crashers.Contains(m) == crash).SelectMany(m => Races(m, 0).Count <= 3 ? Races(m, 0) : new()).ToHashSet();
                if (races.Count == 0) continue;
                int ev = ws.Events.IndexOf(new(shown, crash));
                if (ev < 0) { ev = ws.Events.Count; ws.Events.Add(new(shown, crash)); }
                foreach (var race in races)
                    (ws.ByRaceEvent.TryGetValue(race, out var l) ? l : ws.ByRaceEvent[race] = new()).Add(new(px, py, inside, ev));
            }
        }
        return ws;
    }

    /// <summary>Every pin of an entry: placements of anything using one of its models, and the spawn spots (placed
    /// leveled lists) that can give one of those. Pins at the same place count once. A spawn spot whose list can give
    /// anything else is <see cref="Spot.Maybe"/>.</summary>
    public List<Spot> For(Entry e, GameIndex idx) => For(e, idx, null);

    /// <summary>The pins of a map row of several entries (<see cref="MapItem"/>: every bobblehead): a spawn list
    /// that gives only the row's items is a sure spot for the row, though random for each of them.</summary>
    public List<Spot> For(IReadOnlyCollection<Entry> es, GameIndex idx)
    {
        if (es.Count == 1) return For(es.First(), idx);
        byModel ??= BuildByModel(idx);
        var all = es.SelectMany(e => e.Models).SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).ToHashSet();
        var pins = es.SelectMany(e => For(e, idx, all)).ToHashSet();
        pins.RemoveWhere(p => p.Maybe && pins.Contains(p with { Maybe = false }));
        return pins.ToList();
    }

    /// <summary>The pins without the random spawn spots when <paramref name="sureOnly"/> (<see cref="Project.MapNoRandom"/>).</summary>
    public static List<Spot> Sure(List<Spot> pins, bool sureOnly) => sureOnly ? pins.Where(p => !p.Maybe).ToList() : pins;

    /// <summary>Builds the model / spawn-list / race lookups now (in the background at start-up), not on the first
    /// item's pins on the UI thread.</summary>
    public void Warm(GameIndex idx)
    {
        byModel ??= BuildByModel(idx);
        listsGiving ??= BuildListsGiving(idx);
        racesByModel ??= BuildRacesByModel(idx);
    }

    /// <summary>What else the random spawns of these entries can give (form ids; not the entries' own items).</summary>
    public HashSet<uint> RandomOthers(IEnumerable<Entry> es, GameIndex idx)
    {
        byModel ??= BuildByModel(idx);
        listsGiving ??= BuildListsGiving(idx);
        var fids = es.SelectMany(e => e.Models).SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).ToHashSet();
        var others = new HashSet<uint>();
        foreach (var fid in fids)
            foreach (var list in listsGiving.GetValueOrDefault(fid) ?? new())
                if (ByBase.ContainsKey(list) && listGives.TryGetValue(list, out var gives)) others.UnionWith(gives);
        others.ExceptWith(fids);
        return others;
    }

    /// <summary>The form ids of an entry's items (its models' records).</summary>
    public HashSet<uint> FormIds(Entry e, GameIndex idx)
    {
        byModel ??= BuildByModel(idx);
        return e.Models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).ToHashSet();
    }

    /// <param name="same">The items that count as this one for <see cref="Spot.Maybe"/> (null: the entry's own).</param>
    List<Spot> For(Entry e, GameIndex idx, HashSet<uint>? same)
    {
        if (e.Id == GenericId) return Generic;
        byModel ??= BuildByModel(idx);
        listsGiving ??= BuildListsGiving(idx);
        var pins = new HashSet<Spot>();
        var fids = e.Models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).ToHashSet();
        same ??= fids;
        // a random encounter brings it (the "Pipe is life" pipe): its possible places, always as random spawns
        foreach (var id in e.SpawnAt ?? new())
            if (ByBase.TryGetValue(id, out var places)) pins.UnionWith(places.Select(s => s with { Maybe = true }));
        foreach (var fid in fids)
        {
            if (ByBase.TryGetValue(fid, out var own)) pins.UnionWith(own);
            foreach (var list in listsGiving.GetValueOrDefault(fid) ?? new())
                if (ByBase.TryGetValue(list, out var spawn))
                {
                    // a list that can also give something else (another food...) is a random spawn: hollow pins
                    bool maybe = listGives.TryGetValue(list, out var gives) && gives.Any(g => !same.Contains(g));
                    pins.UnionWith(maybe ? spawn.Select(s => s with { Maybe = true }) : spawn);
                }
        }
        // a spot that is both sure and random: the sure pin
        pins.RemoveWhere(p => p.Maybe && pins.Contains(p with { Maybe = false }));
        // an enemy (a species or a boss): where its race spawns - the races whose body / outfit parts are its models
        if (e.Id.StartsWith("enemy:") || e.Id.StartsWith("boss:"))
        {
            racesByModel ??= BuildRacesByModel(idx);
            var own = e.Models.Select(Catalog.NormalizeModel).ToHashSet(StringComparer.OrdinalIgnoreCase);
            // robots are built from parts their races don't name (an Assaultron's ARMA has no model): no spots at all
            // (user 2026-12-07) - their races by name too: every 3+ letter word of it in the race's EditorId
            // (Assaultron -> AssaultronRace, Bubble Turret -> TurretBubbleRace, Mr. Handy -> HandyRace)
            var robotRaces = e.Id.StartsWith("enemy:robots:") ? RobotRaces(e.Name, idx) : new List<uint>();
            foreach (var race in own.SelectMany(m => racesByModel.GetValueOrDefault(m) ?? new()).Concat(robotRaces).Distinct())
            {
                // a boss that is a skin of a common race (Wise Mothman = Mothman race) would get every one of that
                // race's spots (460 - user 2026-12-05): skipped when another creature's body is of this race only
                // (Bigfoot's own race also lists the Behemoth body, which has races of its own: kept)
                if (e.Id.StartsWith("boss:") && racesByModel.Any(kv => !own.Contains(kv.Key) && kv.Value.Count == 1 && kv.Value[0] == race
                                                                       && kv.Key.Contains(@"\characterassets\", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (ByRace.TryGetValue(race, out var spawn)) pins.UnionWith(spawn);
                if (e.Id.StartsWith("boss:") && ByRaceEvent.TryGetValue(race, out var events)) pins.UnionWith(events);
            }
        }
        // event bosses the data does not place: rules.json bossEvents (the boss at a map marker during an event)
        foreach (var be in Rules.Current.Enemies.BossEvents.Where(b => b.Boss.Equals(e.Name, StringComparison.OrdinalIgnoreCase)))
        {
            // at a map marker, else the event quest's own place
            Spot? at = Markers.FirstOrDefault(m => !m.Region && m.Name.Equals(be.At, StringComparison.OrdinalIgnoreCase)) is { Name: not null } mk
                ? new Spot(mk.X, mk.Y, -1) : EventPlaces.TryGetValue(be.Event, out var place) ? place : null;
            if (at is not { } a) continue;
            int ev = Events.IndexOf(new(be.Event, false));
            if (ev < 0) { ev = Events.Count; Events.Add(new(be.Event, false)); }
            pins.Add(a with { Event = ev });
        }
        return pins.ToList();
    }

    /// <summary>A robot's races by its name: every word of 3+ letters in the race's EditorId; not cut / test races.</summary>
    static List<uint> RobotRaces(string name, GameIndex idx)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(name.ToLowerInvariant(), "[a-z]{3,}").Select(m => m.Value).ToList();
        if (words.Count == 0) return new();
        return idx.Records.Where(r => r.Type == "RACE" && !System.Text.RegularExpressions.Regex.IsMatch(r.EditorId, "CUT|DONOTUSE|DUPLICATE|^zzz|test", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                                      && words.All(w => r.EditorId.Contains(w, StringComparison.OrdinalIgnoreCase)))
                          .Select(r => r.FormId).ToList();
    }

    /// <summary>Model -> the races it is a body / outfit part of (ARMA records). Human races are left out: their
    /// parts are clothes everyone wears (the human enemy groups would get every person's spot).</summary>
    internal static Dictionary<string, List<uint>> BuildRacesByModel(GameIndex idx)
    {
        var d = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in idx.Records.Where(r => r.Type == "ARMA" && r.Link != 0 && r.Models != null))
        {
            if (!idx.ById.TryGetValue(a.Link, out var race) || race.EditorId.Contains("Human", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var m in a.Models!)
            {
                var l = d.TryGetValue(Catalog.NormalizeModel(m), out var x) ? x : d[Catalog.NormalizeModel(m)] = new();
                if (!l.Contains(a.Link)) l.Add(a.Link);
            }
        }
        return d;
    }

    static Dictionary<string, List<uint>> BuildByModel(GameIndex idx)
    {
        var d = new Dictionary<string, List<uint>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in idx.Records)
            foreach (var m in (r.Type == "ARMO" ? r.Models ?? new() : new List<string>()).Append(r.Model))
                if (m.Length > 0)
                {
                    var key = Catalog.NormalizeModel(m);
                    var l = d.TryGetValue(key, out var x) ? x : d[key] = new();
                    if (!l.Contains(r.FormId)) l.Add(r.FormId);
                }
        // weapons are put together from their default mods (receiver, barrel, grip...): those models are the weapon's,
        // as in Catalog.Build - else weapon entries had no pin at all (Assault Rifle: 1,205 spots, 0 pins - 2026-12-07)
        foreach (var w in idx.Records.Where(r => r.Type == "WEAP" && r.Parts != null))
            foreach (var p in w.Parts!.Distinct())
                if (idx.ById.TryGetValue(p, out var o) && o.Type == "OMOD" && o.Model.Length > 0)
                {
                    var key = Catalog.NormalizeModel(o.Model);
                    var l = d.TryGetValue(key, out var x) ? x : d[key] = new();
                    if (!l.Contains(w.FormId)) l.Add(w.FormId);
                }
        return d;
    }

    /// <summary>For each item: the placed spawn lists that can give it (following nested lists, as WorldSpots does).</summary>
    Dictionary<uint, List<uint>> BuildListsGiving(GameIndex idx)
    {
        var d = new Dictionary<uint, List<uint>>();
        foreach (var top in ByBase.Keys)
        {
            if (!idx.ById.TryGetValue(top, out var r) || r.Type != "LVLI") continue;
            var seen = new HashSet<uint>();
            void Spread(uint list, int depth)
            {
                if (depth > 6 || !seen.Add(list) || !idx.ById.TryGetValue(list, out var l) || l.Parts == null) return;
                foreach (var p in l.Parts.Distinct())
                    if (idx.ById.TryGetValue(p, out var x) && x.Type == "LVLI") Spread(p, depth + 1);
                    else
                    {
                        (d.TryGetValue(p, out var g) ? g : d[p] = new()).Add(top);
                        if (x != null) (listGives.TryGetValue(top, out var gv) ? gv : listGives[top] = new()).Add(p);
                    }
            }
            Spread(top, 0);
        }
        return d;
    }

    void Write(string path, FileInfo esm, string stamp)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write(CacheVersion); w.Write(esm.Length); w.Write(esm.LastWriteTimeUtc.Ticks); w.Write(stamp);
        w.Write(Insides.Count); foreach (var s in Insides) w.Write(s);
        w.Write(Markers.Count); foreach (var m in Markers) { w.Write(m.X); w.Write(m.Y); w.Write(m.Name); w.Write(m.Region); }
        w.Write(ByBase.Count);
        foreach (var (b, list) in ByBase)
        {
            w.Write(b); w.Write(list.Count);
            foreach (var s in list) { w.Write(s.X); w.Write(s.Y); w.Write(s.Inside); }
        }
        w.Write(ByRace.Count);
        foreach (var (b, list) in ByRace)
        {
            w.Write(b); w.Write(list.Count);
            foreach (var s in list) { w.Write(s.X); w.Write(s.Y); w.Write(s.Inside); }
        }
        w.Write(Events.Count); foreach (var e in Events) { w.Write(e.Name); w.Write(e.Crash); }
        w.Write(ByRaceEvent.Count);
        foreach (var (b, list) in ByRaceEvent)
        {
            w.Write(b); w.Write(list.Count);
            foreach (var s in list) { w.Write(s.X); w.Write(s.Y); w.Write(s.Inside); w.Write(s.Event); }
        }
        w.Write(Generic.Count); foreach (var s in Generic) { w.Write(s.X); w.Write(s.Y); w.Write(s.Inside); }
        w.Write(EventPlaces.Count);
        foreach (var (n, s) in EventPlaces) { w.Write(n); w.Write(s.X); w.Write(s.Y); w.Write(s.Inside); }
    }

    static WorldSpots? Read(string path, FileInfo esm, string stamp)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (r.ReadInt32() != CacheVersion || r.ReadInt64() != esm.Length || r.ReadInt64() != esm.LastWriteTimeUtc.Ticks || r.ReadString() != stamp) return null;
        var ws = new WorldSpots();
        for (int i = r.ReadInt32(); i > 0; i--) ws.Insides.Add(r.ReadString());
        for (int i = r.ReadInt32(); i > 0; i--) ws.Markers.Add(new(r.ReadSingle(), r.ReadSingle(), r.ReadString(), r.ReadBoolean()));
        for (int i = r.ReadInt32(); i > 0; i--)
        {
            uint b = r.ReadUInt32();
            int n = r.ReadInt32();
            var list = new List<Spot>(n);
            for (int k = 0; k < n; k++) list.Add(new(r.ReadSingle(), r.ReadSingle(), r.ReadInt32()));
            ws.ByBase[b] = list;
        }
        for (int i = r.ReadInt32(); i > 0; i--)
        {
            uint b = r.ReadUInt32();
            int n = r.ReadInt32();
            var list = new List<Spot>(n);
            for (int k = 0; k < n; k++) list.Add(new(r.ReadSingle(), r.ReadSingle(), r.ReadInt32()));
            ws.ByRace[b] = list;
        }
        for (int i = r.ReadInt32(); i > 0; i--) ws.Events.Add(new(r.ReadString(), r.ReadBoolean()));
        for (int i = r.ReadInt32(); i > 0; i--)
        {
            uint b = r.ReadUInt32();
            int n = r.ReadInt32();
            var list = new List<Spot>(n);
            for (int k = 0; k < n; k++) list.Add(new(r.ReadSingle(), r.ReadSingle(), r.ReadInt32(), r.ReadInt32()));
            ws.ByRaceEvent[b] = list;
        }
        for (int i = r.ReadInt32(); i > 0; i--) ws.Generic.Add(new(r.ReadSingle(), r.ReadSingle(), r.ReadInt32()));
        for (int i = r.ReadInt32(); i > 0; i--) ws.EventPlaces[r.ReadString()] = new(r.ReadSingle(), r.ReadSingle(), r.ReadInt32());
        return ws;
    }
}
