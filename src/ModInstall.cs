using static ItemFinder.Loc;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace ItemFinder;

/// <summary>Mod manager - Install from archive: a mod downloaded by hand (.zip / .7z / .rar, or a bare .ba2).
/// Fallout 76 mods are .ba2 archives: those are copied straight into Data (wherever they sit inside the download).
/// Loose files for Data (settings, Interface\*.swf...) are copied keeping their folders, after a tick list; readmes and
/// pictures are left out, and files for elsewhere (the game folder's .dll...) are named as not installed.
/// Returns the .ba2 names copied (the caller lists them).</summary>
static class ModInstall
{
    public const string Filter = "Mod downloads (*.zip;*.7z;*.rar;*.ba2)|*.zip;*.7z;*.rar;*.ba2|All files (*.*)|*.*";

#if DEVTOOLS
    /// <summary>Dev (--installtest): answers the questions and tick lists instead of the user (true = Yes / Install);
    /// every message shown is kept in TestTold.</summary>
    internal static Func<string, bool>? TestAnswer;
    internal static readonly List<string> TestTold = new();
#endif

    static DialogResult Show(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
#if DEVTOOLS
        if (TestAnswer != null)
        {
            TestTold.Add(text);
            return buttons == MessageBoxButtons.OK ? DialogResult.OK : TestAnswer(text) ? DialogResult.Yes : DialogResult.No;
        }
#endif
        return MessageBox.Show(owner, text, caption, buttons, icon);
    }

    public static bool IsBa2(string path) => Path.GetExtension(path).Equals(".ba2", StringComparison.OrdinalIgnoreCase);

    public static bool Supported(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar" or ".ba2";

    /// <summary>Installs one download; asks which .ba2 when there are several and before replacing a file in Data.</summary>
    public static List<string> Install(IWin32Window owner, GameData game, string path, Action<string> log)
    {
        var done = new List<string>();
        string file = Path.GetFileName(path);
        if (Path.GetExtension(path).Equals(".ba2", StringComparison.OrdinalIgnoreCase))
        {
            if (!MayReplace(owner, game, file, path, log)) return done;
            var dest = Path.Combine(game.DataFolder, file);
            if (Vortex.IsLink(dest)) File.Delete(dest); // a link: copying over it would write into the file it points at
            File.Copy(path, dest, true);
            log(Tf("Installed {0} to {1}", file, game.DataFolder));
            done.Add(file);
            ModUpdates.RecordDownload(path, done, log); // not from a Nexus download: an older Nexus record no longer fits
            return done;
        }

        using var archive = ArchiveFactory.Open(path);
        var all = archive.Entries.Where(e => !e.IsDirectory && e.Key != null).ToList();
        var ba2 = all.Where(e => e.Key!.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)).Select(e => e.Key!).ToList();
        // xScal itself: dxgi.dll (+ xscal.ini) go in the game folder, next to Fallout76.exe
        var core = FindXscal(all.Select(e => e.Key!).ToList(), path);
        var gameFiles = new Dictionary<string, string>(StringComparer.Ordinal); // archive key -> path in the game folder
        if (core != null)
        {
            if (MayInstallXscal(owner, game, path, log))
            {
                gameFiles[core.Value.Dll] = Xscal.DllPath(game);
                var ini = Path.Combine(game.GameFolder, Xscal.Ini);
                if (core.Value.Ini is string k)
                    if (!File.Exists(ini)) gameFiles[k] = ini;
                    else log(Tf("Kept your {0} (your xScal settings).", Xscal.Ini));
            }
            else if (all.Count <= 2) return done; // nothing else in it
        }
        var pick = ba2.Count <= 1 ? ba2 : Pick(owner, file, ba2);
        if (ba2.Count > 0 && pick.Count == 0) return done;
        var coreKeys = core == null ? new HashSet<string>() : new HashSet<string> { core.Value.Dll, core.Value.Ini ?? "" };
        var plan = Sort(all.Select(e => e.Key!).Where(k => !IsBa2(k) && !coreKeys.Contains(k)).ToList(), ba2, pick, game);
        if (ba2.Count == 0 && plan.Data.Count == 0 && gameFiles.Count == 0 && core == null)
        {
            var sample = string.Join("\n", all.Take(12).Select(e => "   " + e.Key));
            Show(owner, Tf("{0} has no .ba2 archive in it, so ESP Maker can't install it.\nIt may need a different install (see the mod's page). It holds:\n\n{1}", file, sample),
                Tr("Install mod"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return done;
        }
        // hudmodloader.ini is every HUD mod's list: never offered to copy over the user's - its lines are merged in after
        var hudIni = plan.Data.FirstOrDefault(l => HudModLoader.IsIni(l.Rel));
        if (hudIni != null) plan.Data.Remove(hudIni);
        string? hudText = null;
        // loose files for Data (configs, Interface\...): ticked = copied; a config already there keeps the user's settings unless ticked
        var loose = new Dictionary<string, string>(StringComparer.Ordinal); // archive key -> path in Data
        var skipped = new List<string>(plan.Elsewhere);
        if (plan.Data.Count > 0)
        {
            var chosen = PickLoose(owner, file, plan.Data);
            if (chosen == null) return done;
            foreach (var c in plan.Data)
                if (chosen.Contains(c)) loose[c.Key] = c.Rel; else skipped.Add(c.Rel);
        }
        // the same name twice (e.g. two option folders): only one can sit in Data
        var dupes = pick.GroupBy(k => Path.GetFileName(k), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
        {
            Show(owner, Tf("You picked more than one file named {0}. These are usually alternative versions - pick only one of them.", string.Join(", ", dupes)),
                Tr("Install mod"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return done;
        }
        var want = pick.Where(k => MayReplace(owner, game, Path.GetFileName(k), path, log)).ToHashSet(StringComparer.Ordinal);
        if (want.Count == 0 && (pick.Count > 0 || loose.Count == 0) && gameFiles.Count == 0) return done;
        // a dxgi.dll of another tool (ReShade...) is kept aside; RemoveCore puts it back
        if (gameFiles.ContainsKey(core?.Dll ?? "\0") && File.Exists(Xscal.DllPath(game)) && Xscal.Installed(game) == null)
        {
            File.Move(Xscal.DllPath(game), Path.Combine(game.GameFolder, Xscal.Backup), true);
            log(Tf("Kept the old {0} as {1}.", Xscal.Dll, Xscal.Backup));
        }

        // one pass through the archive: a solid .7z is slow to open entry by entry
        var looseDone = new List<string>();
        using (var reader = archive.ExtractAllEntries())
            while (reader.MoveToNextEntry())
            {
                var key = reader.Entry.Key;
                if (reader.Entry.IsDirectory || key == null) continue;
                string to;
                if (want.Contains(key)) to = Path.Combine(game.DataFolder, Path.GetFileName(key));
                else if (loose.TryGetValue(key, out var rel)) to = Path.Combine(game.DataFolder, rel);
                else if (gameFiles.TryGetValue(key, out var g)) to = g;
                else if (key == hudIni?.Key)
                {
                    using var s = new StreamReader(reader.OpenEntryStream(), System.Text.Encoding.Latin1);
                    hudText = s.ReadToEnd();
                    continue;
                }
                else continue;
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if (File.Exists(to) && Vortex.IsLink(to)) File.Delete(to); // a link: writing over it would change the file it points at
                var tmp = to + ".installing";
                using (var o = File.Create(tmp)) reader.WriteEntryTo(o);
                File.Move(tmp, to, true);
                if (want.Contains(key))
                {
                    done.Add(Path.GetFileName(key));
                    log(Tf("Installed {0} from {1}", Path.GetFileName(key), file));
                }
                else if (gameFiles.ContainsKey(key)) log(Tf("Installed {0} to {1}", Path.GetFileName(to), game.GameFolder));
                else
                {
                    looseDone.Add(loose[key]);
                    log(Tf("Installed {0} from {1}", loose[key], file));
                }
            }
        if (hudText != null && (done.Count > 0 || looseDone.Count > 0))
            HudModLoader.Merge(game, hudText, done, looseDone, file, log);
        // deleted with the mod - also the files kept as they were (the user's own settings file is still the mod's)
        var kept = looseDone.Concat(plan.Data.Where(l => l.Exists && !loose.ContainsKey(l.Key)).Select(l => l.Rel)).ToList();
        if (done.Count > 0)
        {
            ModUpdates.RecordDownload(path, done, log); // a Nexus download: its updates show in the mod manager
            ModUpdates.RecordLoose(done, kept);
        }
        // xScal plugins without a .ba2: each plugin .dll is the mod (its Nexus record, and the files deleted with it)
        var plugins = done.Count > 0 ? new List<string>() : looseDone.Where(Xscal.IsPlugin).ToList();
        if (plugins.Count > 0)
        {
            ModUpdates.RecordDownload(path, plugins, log);
            ModUpdates.RecordLoose(plugins, kept);
        }
        foreach (var p in looseDone.Where(Xscal.IsPlugin)) Xscal.Restamp(game, p); // this file is the recorded version now
        string? coreVersion = null;
        if (core != null && gameFiles.ContainsKey(core.Value.Dll))
        {
            ModUpdates.RecordDownload(path, new[] { Xscal.Key }, log);
            Xscal.Sync(game); // the version in the file decides
            coreVersion = Xscal.Installed(game) ?? "?";
            log(Tf("Installed xScal {0} next to {1}.", coreVersion, game.ExeName));
        }
        if (plan.Docs > 0) log(Tf("Left out {0} readme / picture file(s).", plan.Docs));
        if (coreVersion != null || (looseDone.Count > 0 && done.Count == 0))
        {
            var text = coreVersion == null ? "" : Tf("Installed xScal {0} in the game folder, next to {1}.", coreVersion, game.ExeName)
                + (looseDone.Count > 0 ? "\n\n" : "");
            if (looseDone.Count > 0) text += Tf("Installed {0} file(s) from {1} into Data:\n\n{2}", looseDone.Count, file, List(looseDone));
            Show(owner, text, Tr("Install mod"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        // loose files load only from folders the ini lists
        var folders = looseDone.Where(r => r.Contains('\\')).Select(r => r[..r.IndexOf('\\')])
            .Where(f => DataDirs.Contains(f.ToLowerInvariant())).ToList(); // only game folders (not XSCAL)
        if (game.LooseFoldersMissing(folders) is { Count: > 0 } missing
            && Show(owner, Tf("The game loads loose files from {0} only when {1} lists the folder in sResourceDataDirsFinal. Add it now?", string.Join(", ", missing), game.IniName),
                   Tr("Install mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            game.AddLooseFolders(missing, log);
        if (skipped.Count > 0)
        {
            foreach (var s in skipped) log(Tf("Not installed: {0}", s));
            var dll = plan.Elsewhere.Any(s => GameExt.Contains(Path.GetExtension(s).ToLowerInvariant()))
                ? "\n\n" + Tr("Files like .dll go in the game folder, next to Fallout76.exe - ESP Maker doesn't put files there.") : "";
            Show(owner, Tf("These files from {0} were not installed - see the mod's page for where they go:\n\n{1}", file, List(skipped)) + dll,
                Tr("Install mod"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        return done;
    }

    static string List(IReadOnlyList<string> items) =>
        string.Join("\n", items.Take(15).Select(s => "   " + s)) + (items.Count > 15 ? "\n   " + Tf("...and {0} more", items.Count - 15) : "");

    // ---- loose files

    /// <summary>A loose file for Data: its key in the download, its path in Data, already there, a settings file.</summary>
    public sealed record Loose(string Key, string Rel, bool Exists, bool Config)
    {
        public override string ToString() => Rel + (!Exists ? "" : Config ? "   " + Tr("(already in Data - tick to overwrite your settings)") : "   " + Tr("(replaces the one in Data)"));
    }

    /// <summary>Where the download's other files go: Data (paths), elsewhere (not installed), readmes / pictures (count).</summary>
    public sealed record Plan(List<Loose> Data, List<string> Elsewhere, int Docs);

    static readonly string[] DataDirs = { "interface", "strings", "textures", "meshes", "materials", "sound", "music", "video", "scripts", "misc", "programs", "shadersfx", "lodsettings", "vis" };
    static readonly HashSet<string> GameExt = new() { ".dll", ".exe", ".asi" };
    static readonly HashSet<string> ConfigExt = new() { ".ini", ".json", ".txt", ".xml", ".cfg", ".toml", ".yaml", ".yml", ".csv" };
    static readonly HashSet<string> DocExt = new() { ".md", ".pdf", ".url", ".htm", ".html", ".rtf", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".doc", ".docx" };
    static readonly string[] DocNames = { "readme", "read me", "read_me", "changelog", "change log", "changes", "license", "licence", "credits", "install", "instruction" };

    static bool IsDoc(string rel)
    {
        var name = Path.GetFileName(rel).ToLowerInvariant();
        bool top = !rel.Contains('\\');
        if (DocNames.Any(name.StartsWith) && top) return true;
        return top && DocExt.Contains(Path.GetExtension(name));
    }

    /// <summary>Sorts the download's non-.ba2 files. Data's place in the download: a "Data" folder; else the folder(s) the
    /// picked .ba2 sit in; else the folder holding a game folder like "Interface". Files outside it aren't installed
    /// (another option's folder, files for the game folder).</summary>
    internal static Plan Sort(IReadOnlyList<string> keys, IReadOnlyList<string> allBa2, IReadOnlyList<string> ba2, GameData? game)
    {
        static string[] Parts(string k) => k.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        static string Prefix(string[] p, int n) => n == 0 ? "" : string.Join("/", p.Take(n)) + "/";
        // the shallowest folder (not a file name) that isRoot picks
        (string[] P, int I)? Find(Func<string, bool> isRoot)
        {
            (string[] P, int I)? best = null;
            foreach (var k in keys.Concat(allBa2))
            {
                var p = Parts(k);
                for (int i = 0; i < p.Length - 1 && i < (best?.I ?? int.MaxValue); i++)
                    if (isRoot(p[i].ToLowerInvariant())) { best = (p, i); break; }
            }
            return best;
        }
        // the shallowest "Data" folder; else the picked .ba2's folders; else the parent of the shallowest game folder ("Interface")
        var roots = new List<string>();
        // an xScal plugin: Name.dll with its signature Name.dll.sig
        var sigs = keys.Where(k => k.EndsWith(".dll.sig", StringComparison.OrdinalIgnoreCase)).Select(k => string.Join("/", Parts(k))).ToList();
        bool plugin(string norm) => norm.EndsWith(".dll.sig", StringComparison.OrdinalIgnoreCase)
                                    || sigs.Contains(norm + ".sig", StringComparer.OrdinalIgnoreCase);
        bool flatPlugins = false; // the download is just the plugin's files (no Data or XSCAL folder): all go to XSCAL\Plugins
        if (Find(s => s == "data") is { } d) roots.Add(Prefix(d.P, d.I + 1));
        else if (ba2.Count > 0) roots.AddRange(ba2.Select(k => { var p = Parts(k); return Prefix(p, p.Length - 1); }).Distinct());
        else if (Find(s => DataDirs.Contains(s) || s == "xscal") is { } g) roots.Add(Prefix(g.P, g.I));
        else if (sigs.Count > 0)
        {
            roots.AddRange(sigs.Select(k => { var p = Parts(k); return Prefix(p, p.Length - 1); }).Distinct());
            flatPlugins = true;
        }
        // folders of .ba2 left unpicked are other options: their files stay out
        var other = allBa2.Except(ba2).Select(k => { var p = Parts(k); return Prefix(p, p.Length - 1); })
            .Where(o => !roots.Contains(o, StringComparer.OrdinalIgnoreCase)).ToList();

        var plan = new Plan(new(), new(), 0);
        int docs = 0;
        foreach (var k in keys)
        {
            var norm = string.Join("/", Parts(k));
            var root = roots.Where(r => norm.StartsWith(r, StringComparison.OrdinalIgnoreCase)).MaxBy(r => r.Length);
            if (root != null && other.Any(o => o.Length > root.Length && norm.StartsWith(o, StringComparison.OrdinalIgnoreCase))) root = null;
            var rel = (root == null ? norm : norm[root.Length..]).Replace('/', '\\');
            bool unsafePath = Parts(k).Any(p => p is ".." or ".") || Path.IsPathRooted(k);
            if (root != null && !unsafePath && IsDoc(rel)) { docs++; continue; }
            // a plugin's files at Data's top (next to its .ba2, or the whole download) belong in XSCAL\Plugins
            if (root != null && !unsafePath && !rel.Contains('\\') && (flatPlugins || plugin(norm))) rel = Xscal.PluginDir + "\\" + rel;
            if (root == null || unsafePath || rel.StartsWith("fomod\\", StringComparison.OrdinalIgnoreCase)
                || (!rel.Contains('\\') && GameExt.Contains(Path.GetExtension(rel).ToLowerInvariant())))
                // a .dll in a Data subfolder (Data\XSCAL\Plugins) is a plugin loader's: it goes to Data; one at Data's top is the game folder's
            {
                if (root == null && IsDoc(Path.GetFileName(rel))) docs++;
                else plan.Elsewhere.Add(k.Replace('/', '\\'));
                continue;
            }
            bool exists = game != null && File.Exists(Path.Combine(game.DataFolder, rel));
            plan.Data.Add(new Loose(k, rel, exists, ConfigExt.Contains(Path.GetExtension(rel).ToLowerInvariant())));
        }
        return plan with { Docs = docs };
    }

    /// <summary>Tick the loose files to copy into Data (null = cancel the install).</summary>
    static HashSet<Loose>? PickLoose(IWin32Window owner, string file, List<Loose> files)
    {
        var box = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
        foreach (var l in files.OrderBy(l => l.Rel, StringComparer.OrdinalIgnoreCase)) box.Items.Add(l, !(l.Exists && l.Config));
        var ok = ListDialog(owner, Tf("{0} also has files that go loose in the Data folder (settings, Interface files...). Tick the ones to copy:", file), box);
        return ok ? box.CheckedItems.Cast<Loose>().ToHashSet() : null;
    }

    /// <summary>Delete: the loose files these mods brought along (that no other installed mod also brought).
    /// hudmodloader.ini never (older installs recorded it): it is every HUD mod's - HudModLoader takes out only their lines.</summary>
    public static List<string> LooseOf(IEnumerable<string> names, IEnumerable<string> keep)
    {
        var k = keep.ToList();
        return names.SelectMany(n => ModUpdates.LooseOf(n, k)).Where(f => !HudModLoader.IsIni(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string LooseNote(List<string> files) =>
        files.Count == 0 ? "" : "\n\n" + Tf("Also deletes the {0} loose file(s) it brought along:\n{1}", files.Count, List(files));

    /// <summary>Deletes loose files from Data, and the folders they leave empty.</summary>
    public static void RemoveLoose(GameData game, IEnumerable<string> names, List<string> files, Action<string> log)
    {
        var data = Path.GetFullPath(game.DataFolder).TrimEnd('\\') + "\\";
        foreach (var f in files)
        {
            var at = Path.GetFullPath(Path.Combine(data, f));
            if (!at.StartsWith(data, StringComparison.OrdinalIgnoreCase) || !File.Exists(at)) continue;
            File.Delete(at);
            log(Tf("Removed {0} from {1}", f, game.DataFolder));
            for (var dir = Path.GetDirectoryName(at); dir != null && dir.Length > data.Length && !Directory.EnumerateFileSystemEntries(dir).Any(); dir = Path.GetDirectoryName(dir))
                Directory.Delete(dir);
        }
        ModUpdates.ForgetLoose(names);
    }

    /// <summary>xScal's own download (Nexus 4183): its dxgi.dll and the xscal.ini beside it. Known by the xscal.ini next to
    /// the dxgi.dll, or by the download's Nexus name. Another mod's dxgi.dll (ReShade-like tools) isn't xScal.</summary>
    internal static (string Dll, string? Ini)? FindXscal(IReadOnlyList<string> keys, string download)
    {
        static string Dir(string k) => k.Replace('\\', '/') is var n && n.LastIndexOf('/') is int i and >= 0 ? n[..(i + 1)] : "";
        bool nexus = ModUpdates.ParseDownloadName(download)?.ModId == Xscal.NexusId;
        foreach (var dll in keys.Where(k => Path.GetFileName(k.Replace('\\', '/')).Equals(Xscal.Dll, StringComparison.OrdinalIgnoreCase)).OrderBy(k => k.Length))
        {
            if (Dir(dll).Split('/').Any(p => p.Equals("data", StringComparison.OrdinalIgnoreCase))) continue; // never Data's
            var ini = keys.FirstOrDefault(k => Dir(k) == Dir(dll) && Path.GetFileName(k.Replace('\\', '/')).Equals(Xscal.Ini, StringComparison.OrdinalIgnoreCase));
            if (ini != null || nexus) return (dll, ini);
        }
        return null;
    }

    /// <summary>xScal is already in the game folder: a newer version replaces it without asking; the same or an older
    /// one is asked about. Another tool's dxgi.dll there: asked (it is kept as dxgi.dll.before-espmaker).</summary>
    static bool MayInstallXscal(IWin32Window owner, GameData game, string download, Action<string> log)
    {
        var at = Xscal.DllPath(game);
        if (!File.Exists(at)) return true;
        var have = Xscal.Installed(game);
        string question;
        if (have == null)
            question = Tf("There is already a {0} in the game folder that isn't xScal's (another tool, such as ReShade, uses the same name). Only one can be there.\n\nReplace it with xScal? The old one is kept as {1} and comes back if you delete xScal.", Xscal.Dll, Xscal.Backup);
        else
        {
            var got = ModUpdates.ParseDownloadName(download);
            switch (ModUpdates.Compare(new ModUpdates.Source { ModId = Xscal.NexusId, Version = have }, got is { } g ? new ModUpdates.Source { ModId = g.ModId, Version = g.Version } : null))
            {
                case > 0:
                    log(Tf("Updating {0}: version {1} -> {2}", "xScal", have, got!.Version ?? "?"));
                    return true;
                case 0:
                    question = Tf("{0} version {1} is already installed - the download is the same version. Install it again?", "xScal", have);
                    break;
                case < 0:
                    question = Tf("{0} version {1} is installed - the download has the OLDER version {2}. Replace it anyway?", "xScal", have, got!.Version ?? "?");
                    break;
                default:
                    question = Tf("xScal {0} is already installed. Replace it with the one from the download?", have);
                    break;
            }
        }
        return Show(owner, question, Tr("Install mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    /// <summary>The .ba2 is already in Data: a newer version of the same Nexus mod replaces it without asking (an update);
    /// the same or an older version, or a file ESP Maker knows nothing about, is asked about first.</summary>
    static bool MayReplace(IWin32Window owner, GameData game, string name, string download, Action<string> log)
    {
        var at = Path.Combine(game.DataFolder, name);
        if (!File.Exists(at)) return true;
        bool isLink = new FileInfo(at).Attributes.HasFlag(FileAttributes.ReparsePoint) && Vortex.ManagesGame; // a link Vortex left behind is just a file
        var link = isLink ? Tr("\n\nIt is a Vortex mod: Vortex may put its own version back when it deploys.") : "";
        var have = ModUpdates.SourceOf(name);
        var got = ModUpdates.ParseDownloadName(download);
        string question;
        switch (ModUpdates.Compare(have, got))
        {
            case > 0:
                log(Tf("Updating {0}: version {1} -> {2}", name, have!.Version ?? "?", got!.Version ?? "?"));
                if (isLink) log(Tr("It is a Vortex mod: Vortex may put its own version back when it deploys."));
                return true;
            case 0:
                question = Tf("{0} version {1} is already installed - the download is the same version. Install it again?", name, have!.Version ?? "?");
                break;
            case < 0:
                question = Tf("{0} version {1} is installed - the download has the OLDER version {2}. Replace it anyway?", name, have!.Version ?? "?", got!.Version ?? "?");
                break;
            default:
                question = Tf("{0} is already in Data. Replace it with the one from the download?", name);
                break;
        }
        return Show(owner, question + link, Tr("Install mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    }

    /// <summary>Several .ba2 in one download: tick the ones to install (all ticked, but only the first of a repeated name).</summary>
    static List<string> Pick(IWin32Window owner, string file, List<string> keys)
    {
        var box = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var k in keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) box.Items.Add(k, seen.Add(Path.GetFileName(k)));
        return ListDialog(owner, Tf("{0} has {1} mod archives. Tick the ones to install - folders like \"Option A\" usually mean pick one.", file, keys.Count), box)
            ? box.CheckedItems.Cast<string>().ToList() : new();
    }

    /// <summary>A tick list with a line above and Install / Cancel (true = Install).</summary>
    static bool ListDialog(IWin32Window owner, string text, CheckedListBox box)
    {
#if DEVTOOLS
        if (TestAnswer != null) { TestTold.Add(text); return TestAnswer(text); } // ticks as they start
#endif
        using var f = new Form
        {
            Text = Tr("Install mod"), ShowIcon = false, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(620, 380), MinimumSize = new Size(420, 260),
            Font = (owner as Form)?.Font ?? Control.DefaultFont,
        };
        var head = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 10, 12, 0), Text = text };
        var ok = new Button { Text = Tr("Install"), AutoSize = true, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Tr("Cancel"), AutoSize = true, Height = 34, DialogResult = DialogResult.Cancel };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        var mid = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 0) };
        mid.Controls.Add(box);
        f.Controls.Add(mid);
        f.Controls.Add(bar);
        f.Controls.Add(head);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        return Ui.Dialog(f).ShowDialog(owner) == DialogResult.OK;
    }
}
