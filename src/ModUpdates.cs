using static ItemFinder.Loc;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ItemFinder;

/// <summary>Mod manager - updates on Nexus, like Vortex shows them. A .ba2 doesn't say which Nexus mod it came from, so
/// each mod's source is remembered (mod-updates.json): from the Nexus download's file name when ESP Maker installs it
/// ("Name 4485 0.1.5 2026-11-10T20-16Z b326pf2RF.zip", older "Name-811-1-1-1605559612.zip": mod id, version, upload
/// time), from Vortex's own records (modId / fileId / version / uploadedTimestamp), or linked by hand.
/// The check is one anonymous request to Nexus's public GraphQL API (no key, no account, nothing about the user sent).
/// "Update" = the file you installed is now under Old versions / Archived on the mod's Files tab (authors often keep the
/// version number, so the version alone isn't trusted); when the installed file can't be found there, the versions are
/// compared. Downloading stays manual: Nexus only lets Premium accounts or its own download links fetch files.</summary>
static class ModUpdates
{
    public const int GameId = 2590; // fallout76 on Nexus
    const string Api = "https://api.nexusmods.com/v2/graphql";
    /// <summary>Automatic checks at most this often (the button always checks).</summary>
    static readonly TimeSpan Fresh = TimeSpan.FromHours(6);

    public static string FilesUrl(int modId) => $"https://www.nexusmods.com/fallout76/mods/{modId}?tab=files";

    /// <summary>Where one .ba2 came from.</summary>
    public sealed class Source
    {
        public int ModId { get; set; }
        /// <summary>Nexus file id (Vortex knows it; a download is matched to it by upload time).</summary>
        public int? FileId { get; set; }
        public string? Version { get; set; }
        /// <summary>Upload time on Nexus (unix seconds; to the minute for the newer download names), 0 = unknown.</summary>
        public long Uploaded { get; set; }
        /// <summary>download / vortex / link (linked by hand: the newest main file then counts as installed).</summary>
        public string Via { get; set; } = "";
    }

    public sealed class NexusFile
    {
        public int FileId { get; set; }
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Category { get; set; } = "";
        public long Date { get; set; }
        public List<string>? Changelog { get; set; }
        [JsonIgnore] public bool Old => Category is "OLD_VERSION" or "ARCHIVED" or "REMOVED";
        [JsonIgnore] public bool Current => Category is "MAIN" or "UPDATE" or "OPTIONAL" or "MISCELLANEOUS";
    }

    public sealed class NexusMod
    {
        public int ModId { get; set; }
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public List<NexusFile> Files { get; set; } = new();
    }

    sealed class Store
    {
        public Dictionary<string, Source> Sources { get; set; } = new();
        public DateTime? Checked { get; set; }
        public Dictionary<int, NexusMod> Mods { get; set; } = new();
        /// <summary>Loose files (paths in Data) that came with a .ba2 from the same download: deleted with it.</summary>
        public Dictionary<string, List<string>> Loose { get; set; } = new();
        /// <summary>xScal plugin .dll (path in Data) -> its size and time when it was installed or linked: a different
        /// file there now was replaced outside ESP Maker, so the recorded version no longer says what it is.</summary>
        public Dictionary<string, string> Stamps { get; set; } = new();
    }

    static readonly object gate = new();
    static Store? store;
    static string FilePath => AppPaths.File("mod-updates.json");

    static Store Data
    {
        get
        {
            if (store != null) return store;
            try { if (File.Exists(FilePath)) store = Json.Read<Store>(FilePath); } catch { }
            store ??= new();
            store.Sources = new(store.Sources ?? new(), StringComparer.OrdinalIgnoreCase);
            store.Mods ??= new();
            store.Loose = new(store.Loose ?? new(), StringComparer.OrdinalIgnoreCase);
            return store;
        }
    }

    static void Save()
    {
        try
        {
            var tmp = FilePath + ".tmp";
            Json.Write(tmp, Data);
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    public static DateTime? LastChecked { get { lock (gate) return Data.Checked; } }

    public static Source? SourceOf(string ba2) { lock (gate) return Data.Sources.TryGetValue(ba2, out var s) ? s : null; }

    /// <summary>The mods' Nexus ids (of these .ba2 names).</summary>
    public static List<int> Linked(IEnumerable<string> ba2Names)
    {
        lock (gate)
            return ba2Names.Select(n => Data.Sources.TryGetValue(n, out var s) ? s.ModId : 0).Where(id => id > 0).Distinct().ToList();
    }

    // ---- where a mod came from

    static readonly Regex NewName = new(@"^(?<name>.+?) (?<id>\d+) (?<ver>\S+) (?<ts>\d{4}-\d\d-\d\dT\d\d-\d\dZ) [A-Za-z0-9]+$", RegexOptions.CultureInvariant);
    static readonly Regex OldName = new(@"^(?<name>.+?)-(?<id>\d+)-(?<ver>.*)-(?<ts>\d{9,11})$", RegexOptions.CultureInvariant);
    static readonly Regex Copy = new(@"\s*\(\d+\)$", RegexOptions.CultureInvariant); // the browser's "name (1).zip"

    /// <summary>A Nexus download's file name -> mod id, version and upload time (null: not a Nexus download name).</summary>
    public static Source? ParseDownloadName(string path)
    {
        var stem = Copy.Replace(Path.GetFileNameWithoutExtension(path), "");
        if (NewName.Match(stem) is { Success: true } n && int.TryParse(n.Groups["id"].Value, out var id)
            && DateTime.TryParseExact(n.Groups["ts"].Value, "yyyy-MM-dd'T'HH-mm'Z'", CultureInfo.InvariantCulture,
                   DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t))
            return new Source { ModId = id, Version = n.Groups["ver"].Value, Uploaded = new DateTimeOffset(t, TimeSpan.Zero).ToUnixTimeSeconds(), Via = "download" };
        if (OldName.Match(stem) is { Success: true } o && int.TryParse(o.Groups["id"].Value, out id) && long.TryParse(o.Groups["ts"].Value, out var ts))
            return new Source { ModId = id, Version = o.Groups["ver"].Value.Replace('-', '.'), Uploaded = ts, Via = "download" };
        return null;
    }

    /// <summary>ESP Maker installed these .ba2 from a download: remembers its Nexus mod (or forgets an older record
    /// when the download isn't from Nexus - the file in Data is no longer that one).</summary>
    public static void RecordDownload(string download, IEnumerable<string> ba2Names, Action<string> log)
    {
        var src = ParseDownloadName(download);
        lock (gate)
        {
            foreach (var n in ba2Names)
                if (src != null) Data.Sources[n] = new Source { ModId = src.ModId, Version = src.Version, Uploaded = src.Uploaded, Via = src.Via };
                else Data.Sources.Remove(n);
            Save();
        }
        if (src != null) log(Tf("Nexus mod {0}, version {1}: ESP Maker shows when it has an update.", src.ModId, src.Version));
    }

    /// <summary>The loose files installed with these .ba2 (one download): replaces the older record (an update).</summary>
    public static void RecordLoose(IEnumerable<string> ba2Names, IReadOnlyList<string> files)
    {
        lock (gate)
        {
            foreach (var n in ba2Names)
                if (files.Count > 0) Data.Loose[n] = files.ToList();
                else Data.Loose.Remove(n);
            Save();
        }
    }

    /// <summary>Loose files that came with this .ba2 and no other installed one (paths in Data).</summary>
    public static List<string> LooseOf(string ba2, IEnumerable<string> keep)
    {
        lock (gate)
        {
            if (!Data.Loose.TryGetValue(ba2, out var files)) return new();
            var others = Data.Loose.Where(kv => !kv.Key.Equals(ba2, StringComparison.OrdinalIgnoreCase) && keep.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                .SelectMany(kv => kv.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return files.Where(f => !others.Contains(f)).ToList();
        }
    }

    public static void ForgetLoose(IEnumerable<string> ba2Names)
    {
        lock (gate) { foreach (var n in ba2Names) Data.Loose.Remove(n); Save(); }
    }

    /// <summary>The .ba2 whose download brought this loose file (path in Data), null = none known.</summary>
    public static string? OwnerOfLoose(string rel)
    {
        lock (gate)
            return Data.Loose.Where(kv => kv.Key.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase) && kv.Value.Contains(rel, StringComparer.OrdinalIgnoreCase))
                .Select(kv => kv.Key).FirstOrDefault();
    }

    /// <summary>A file that says its own version (xScal's dxgi.dll): the record follows it. A record of the same version
    /// (from the download, with the exact Nexus file) is kept; another version replaces it (the file was updated
    /// some other way), and the versions then decide.</summary>
    public static void RecordFile(string key, int modId, string version)
    {
        lock (gate)
        {
            if (Data.Sources.TryGetValue(key, out var s) && s.ModId == modId && s.Version != null && SameVersion(s.Version, version)) return;
            Data.Sources[key] = new Source { ModId = modId, Version = version, Via = "file" };
            Save();
        }
    }

    /// <summary>Forgets what is known about these (deleted) mods.</summary>
    public static void Forget(IEnumerable<string> keys)
    {
        lock (gate)
        {
            foreach (var k in keys) { Data.Sources.Remove(k); Data.Loose.Remove(k); Data.Stamps.Remove(k); }
            Save();
        }
    }

    /// <summary>The size + time a plugin file had when it was installed or linked (null = not noted).</summary>
    public static string? StampOf(string rel)
    {
        lock (gate) return Data.Stamps.TryGetValue(rel, out var s) ? s : null;
    }

    /// <summary>Notes a plugin file's size + time (null forgets it).</summary>
    public static void SetStamp(string rel, string? stamp)
    {
        lock (gate)
        {
            if (stamp == null ? !Data.Stamps.Remove(rel) : Data.Stamps.TryGetValue(rel, out var s) && s == stamp) return;
            if (stamp != null) Data.Stamps[rel] = stamp;
            Save();
        }
    }

    /// <summary>Is a download newer than what is installed? 1 newer, 0 the same, -1 older, null = can't tell (nothing
    /// known about the installed file, another mod, or not a Nexus download). Upload times decide; versions when one is unknown.</summary>
    public static int? Compare(Source? installed, Source? download)
    {
        if (installed == null || download == null || installed.ModId != download.ModId) return null;
        if (installed.Uploaded > 0 && download.Uploaded > 0)
            // a download name has only the minute: the same file reads up to 59 s earlier than Vortex's exact time
            return download.Uploaded > installed.Uploaded ? 1 : download.Uploaded > installed.Uploaded - 60 ? 0 : -1;
        if (installed.Version is not { Length: > 0 } a || download.Version is not { Length: > 0 } b) return null;
        if (SameVersion(a, b)) return 0;
        static Version? V(string s) => System.Version.TryParse(Regex.Match(s, @"\d+(\.\d+){0,3}").Value, out var v) ? v : null;
        return V(a) is Version va && V(b) is Version vb && va != vb ? (vb > va ? 1 : -1) : 1; // unreadable versions: a different one counts as newer
    }

    /// <summary>Vortex's records of its Nexus mods (Vortex knows the exact file), for the .ba2 files Vortex put in the game:
    /// <paramref name="fromVortex"/> says which ones are (a file copied in over a Vortex mod keeps its own record).</summary>
    public static void RecordVortex(IEnumerable<Vortex.Mod> mods, Func<string, bool> fromVortex)
    {
        lock (gate)
        {
            bool changed = false;
            foreach (var m in mods)
            {
                if (m.Nexus is not { ModId: > 0 } nx) continue;
                foreach (var a in m.Archives)
                {
                    if (!fromVortex(a)) continue;
                    if (Data.Sources.TryGetValue(a, out var old) && old.Via == "vortex" && old.ModId == nx.ModId && old.FileId == nx.FileId
                        && old.Version == nx.Version && old.Uploaded == nx.Uploaded) continue;
                    Data.Sources[a] = new Source { ModId = nx.ModId, FileId = nx.FileId, Version = nx.Version, Uploaded = nx.Uploaded, Via = "vortex" };
                    changed = true;
                }
            }
            if (changed) Save();
        }
    }

    /// <summary>A mod's page link or number -> its id (0 = not one).</summary>
    public static int ParseModId(string text)
    {
        text = text.Trim();
        if (int.TryParse(text, out var id)) return id > 0 ? id : 0;
        var m = Regex.Match(text, @"nexusmods\.com/fallout76/mods/(\d+)", RegexOptions.IgnoreCase);
        return m.Success && int.TryParse(m.Groups[1].Value, out id) ? id : 0;
    }

    /// <summary>Links .ba2 files to a Nexus mod by hand (0 = unlink). What's installed is unknown, so the mod's newest
    /// main file counts as installed (set once Nexus has been read): later uploads show as updates.</summary>
    public static void Link(IEnumerable<string> ba2Names, int modId)
    {
        lock (gate)
        {
            foreach (var n in ba2Names)
                if (modId <= 0) Data.Sources.Remove(n);
                else Data.Sources[n] = new Source { ModId = modId, Via = "link" };
            Settle();
            Save();
        }
    }

    /// <summary>Hand links: the newest main file of the mod as Nexus has it now is the installed one.</summary>
    static void Settle()
    {
        foreach (var s in Data.Sources.Values)
            if (s.Via == "link" && s.FileId == null && Data.Mods.TryGetValue(s.ModId, out var nm) && Newest(nm, null) is NexusFile f)
            {
                s.FileId = f.FileId;
                s.Version = f.Version;
                s.Uploaded = f.Date;
            }
    }

    // ---- Nexus

    /// <summary>Reads these mods' files from Nexus (skipped while the last check is fresh and knows them all, unless
    /// <paramref name="force"/>). Returns why it failed, or null.</summary>
    public static async Task<string?> Check(IEnumerable<int> modIds, bool force)
    {
        var ids = modIds.Where(i => i > 0).Distinct().ToList();
        if (ids.Count == 0) return null;
        lock (gate)
            if (!force && Data.Checked is DateTime at && DateTime.UtcNow - at < Fresh && ids.All(Data.Mods.ContainsKey)) return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ESP-Maker/" + MainForm.AppVersion);
            var got = new Dictionary<int, NexusMod>();
            foreach (var chunk in ids.Chunk(25))
                foreach (var m in await Query(http, chunk)) got[m.ModId] = m;
            lock (gate)
            {
                foreach (var m in got.Values) Data.Mods[m.ModId] = m;
                Data.Checked = DateTime.UtcNow;
                Settle();
                Save();
            }
            return null;
        }
        catch (Exception ex) { return ex is TaskCanceledException ? Tr("no answer in 10 s") : ex.Message; }
    }

    static async Task<List<NexusMod>> Query(HttpClient http, int[] ids)
    {
        var q = new StringBuilder("{ mods: legacyMods(ids:[");
        q.Append(string.Join(",", ids.Select(i => $"{{gameId:{GameId},modId:{i}}}"))).Append("]) { nodes { modId name version } }");
        foreach (var i in ids) q.Append($" m{i}: modFiles(modId:{i}, gameId:{GameId}) {{ fileId name version category date changelogText }}");
        q.Append(" }");
        var body = new StringContent(JsonSerializer.Serialize(new { query = q.ToString() }), Encoding.UTF8, "application/json");
        using var res = await http.PostAsync(Api, body);
        res.EnsureSuccessStatusCode();
        var root = JsonNode.Parse(await res.Content.ReadAsStringAsync());
        var data = root?["data"] ?? throw new Exception(root?["errors"]?[0]?["message"]?.GetValue<string>() ?? "no data");
        var list = new List<NexusMod>();
        foreach (var n in data["mods"]?["nodes"]?.AsArray() ?? new JsonArray())
        {
            if (n == null) continue;
            var m = new NexusMod { ModId = n["modId"]!.GetValue<int>(), Name = (string?)n["name"] ?? "", Version = (string?)n["version"] ?? "" };
            foreach (var f in data["m" + m.ModId]?.AsArray() ?? new JsonArray())
                if (f != null)
                    m.Files.Add(new NexusFile
                    {
                        FileId = f["fileId"]!.GetValue<int>(), Name = (string?)f["name"] ?? "", Version = (string?)f["version"] ?? "",
                        Category = (string?)f["category"] ?? "", Date = f["date"]?.GetValue<long>() ?? 0,
                        Changelog = f["changelogText"]?.AsArray().Select(c => (string?)c ?? "").Where(c => c.Length > 0).ToList(),
                    });
            list.Add(m);
        }
        return list;
    }

    /// <summary>Self-test: a mod as if read from Nexus.</summary>
    internal static void PutForTest(NexusMod m) { lock (gate) { Data.Mods[m.ModId] = m; Settle(); } }

    // ---- status

    public enum State { Unknown, Current, Update }

    /// <summary>One .ba2's update state; Mod = the Nexus mod (null before the first check), New = the file to get.</summary>
    public sealed record Status(State State, Source Source, NexusMod? Mod, NexusFile? Installed, NexusFile? New)
    {
        public string? InstalledVersion => Installed?.Version is { Length: > 0 } v ? v : Source.Version;
        public string? NewVersion => New?.Version is { Length: > 0 } v ? v : Mod?.Version;
    }

    public static Status? For(string ba2)
    {
        lock (gate)
        {
            if (!Data.Sources.TryGetValue(ba2, out var s)) return null;
            if (!Data.Mods.TryGetValue(s.ModId, out var nm)) return new Status(State.Unknown, s, null, null, null);
            var mine = Installed(nm, s);
            if (mine != null)
            {
                if (!mine.Old) return new Status(State.Current, s, nm, mine, null);
                var next = Newest(nm, mine);
                return next != null ? new Status(State.Update, s, nm, mine, next) : new Status(State.Current, s, nm, mine, null);
            }
            // the installed file isn't listed (deleted, or a hand link not settled): the versions decide
            if (s.Version is { Length: > 0 } have && nm.Version.Length > 0 && !SameVersion(have, nm.Version))
                return new Status(State.Update, s, nm, null, Newest(nm, null));
            return new Status(s.Version == null ? State.Unknown : State.Current, s, nm, null, null);
        }
    }

    /// <summary>The installed file on the mod's Files tab: by id, else by upload time (the newer download names only
    /// have the minute).</summary>
    static NexusFile? Installed(NexusMod nm, Source s)
    {
        if (s.FileId is int id && nm.Files.FirstOrDefault(f => f.FileId == id) is NexusFile byId) return byId;
        if (s.Uploaded <= 0) return null;
        var near = nm.Files.Where(f => f.Date >= s.Uploaded && f.Date < s.Uploaded + 60).ToList();
        return near.FirstOrDefault(f => s.Version != null && SameVersion(f.Version, s.Version)) ?? near.FirstOrDefault();
    }

    /// <summary>The file to update to: newer than the installed one, of the same name when there is one (mods with
    /// several main files), main / update before optional.</summary>
    static NexusFile? Newest(NexusMod nm, NexusFile? installed)
    {
        var newer = nm.Files.Where(f => f.Current && f.Category != "MISCELLANEOUS" && (installed == null || f.Date > installed.Date)).ToList();
        if (installed != null && newer.Where(f => string.Equals(f.Name, installed.Name, StringComparison.OrdinalIgnoreCase)).MaxBy(f => f.Date) is NexusFile same)
            return same;
        return newer.Where(f => f.Category is "MAIN" or "UPDATE").MaxBy(f => f.Date) ?? newer.MaxBy(f => f.Date);
    }

    static bool SameVersion(string a, string b) =>
        string.Equals(a.Trim().TrimStart('v', 'V'), b.Trim().TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Installed mods (by .ba2 name) with an update, once per Nexus mod.</summary>
    public static List<(string Ba2, Status Status)> Updates(IEnumerable<string> ba2Names) =>
        ba2Names.Select(n => (n, For(n))).Where(x => x.Item2?.State == State.Update).Select(x => (x.n, x.Item2!))
            .DistinctBy(x => x.Item2.Source.ModId).ToList();
}
