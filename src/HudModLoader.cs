using static ItemFinder.Loc;
using System.Text;

namespace ItemFinder;

/// <summary>hudmodloader.ini (HUD Mod Loader, Nexus 3144): the HUD mods it loads, one per line - the name of the mod's
/// Interface\&lt;name&gt;.swf. Every HUD mod's download ships a copy, but the file is shared: an install never replaces it
/// (it only adds the lines for the HUD swfs that download installs), and a delete takes out only the lines whose swf
/// nothing left in Data has. The file itself never counts as one mod's loose file.</summary>
static class HudModLoader
{
    public const string IniName = "hudmodloader.ini";

    public static bool IsIni(string rel) => rel.Equals(IniName, StringComparison.OrdinalIgnoreCase);

    static string IniPath(GameData game) => Path.Combine(game.DataFolder, IniName);

    /// <summary>A path's HUD swf name ("Interface\ImprovedBars.swf" -> "improvedbars"), or null.</summary>
    static string? SwfName(string path)
    {
        var n = Ba2Path.Normalize(path);
        const string dir = "interface\\";
        return n.StartsWith(dir) && n.EndsWith(".swf") && n.IndexOf('\\', dir.Length) < 0 ? Path.GetFileNameWithoutExtension(n) : null;
    }

    /// <summary>The HUD swf names in these .ba2 (in Data) and loose paths (relative to Data).</summary>
    static HashSet<string> Swfs(GameData game, IEnumerable<string> ba2Names, IEnumerable<string> loose)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in ba2Names)
        {
            var p = Path.Combine(game.DataFolder, n);
            if (!File.Exists(p)) continue;
            try { foreach (var e in Ba2Archive.Open(p).Entries) if (SwfName(e.Name) is string s) set.Add(s); }
            catch { } // unreadable: claims nothing
        }
        foreach (var l in loose) if (SwfName(l) is string s) set.Add(s);
        return set;
    }

    static bool IsEntry(string line) => line.Trim() is { Length: > 0 } t && t[0] != ';' && t[0] != '#' && t[0] != '[';

    // the file's bytes as they are: a byte order mark kept aside, the rest read and written back as Latin-1 (unchanged bytes;
    // the lines that matter are plain ASCII names)
    static readonly byte[] Bom = { 0xEF, 0xBB, 0xBF };

    static (byte[] Bom, string Text) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        bool bom = b.AsSpan().StartsWith(Bom);
        return (bom ? Bom : Array.Empty<byte>(), Encoding.Latin1.GetString(b, bom ? 3 : 0, b.Length - (bom ? 3 : 0)));
    }

    static void Write(string path, byte[] bom, string text)
    {
        if (!File.Exists(path + ".before-espmaker") && File.Exists(path)) File.Copy(path, path + ".before-espmaker");
        if (Vortex.IsLink(path)) File.Delete(path); // a link: writing would change Vortex's own copy
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bom.Concat(Encoding.Latin1.GetBytes(text)).ToArray());
        File.Move(tmp, path, true);
    }

    static List<string> Lines(string text) => text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();

    /// <summary>Install: the download's hudmodloader.ini. No file in Data yet = it is copied as it is. Else the file
    /// stays the user's (their list, order, comments) and gets only the download's lines for HUD swfs this download
    /// installed that it doesn't list yet. Returns the lines added.</summary>
    public static List<string> Merge(GameData game, string downloadIni, IEnumerable<string> ba2Done, IEnumerable<string> looseDone, string file, Action<string> log)
    {
        var path = IniPath(game);
        if (!File.Exists(path))
        {
            Write(path, Array.Empty<byte>(), downloadIni);
            log(Tf("Installed {0} from {1}", IniName, file));
            return Lines(downloadIni).Where(IsEntry).Select(l => l.Trim()).ToList();
        }
        var mine = Swfs(game, ba2Done, looseDone);
        var (bom, text) = Read(path);
        var have = Lines(text).Where(IsEntry).Select(l => l.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var add = Lines(downloadIni).Where(IsEntry).Select(l => l.Trim())
            .Where(l => mine.Contains(l) && have.Add(l)).ToList();
        if (add.Count == 0) return add;
        var nl = text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n";
        if (text.Length > 0 && !text.EndsWith('\n')) text += nl;
        Write(path, bom, text + string.Join("", add.Select(l => l + nl)));
        foreach (var l in add) log(Tf("Added {0} to {1}", l, IniName));
        return add;
    }

    /// <summary>Delete (asked before the .ba2 are gone): the lines whose HUD swf only these mods have - no kept .ba2 has
    /// it, and no loose Interface file that stays.</summary>
    public static List<string> LinesOf(GameData game, IEnumerable<string> names, IEnumerable<string> keep, IReadOnlyCollection<string> looseGone)
    {
        var path = IniPath(game);
        if (!File.Exists(path)) return new();
        List<string> listed;
        try { listed = Lines(Read(path).Text).Where(IsEntry).Select(l => l.Trim()).ToList(); }
        catch { return new(); }
        var theirs = Swfs(game, names, looseGone);
        var candidates = listed.Where(theirs.Contains).ToList();
        if (candidates.Count == 0) return candidates;
        var gone = looseGone.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool LooseStays(string swf) => File.Exists(Path.Combine(game.DataFolder, "Interface", swf + ".swf")) && !gone.Contains(Path.Combine("Interface", swf + ".swf"));
        var kept = Swfs(game, keep, Array.Empty<string>());
        return candidates.Where(l => !kept.Contains(l) && !LooseStays(l)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string Note(List<string> lines) =>
        lines.Count == 0 ? "" : "\n\n" + (lines.Count == 1
            ? Tf("Also takes {0} out of {1} (the HUD mods' list) - no other mod has it.", lines[0], IniName)
            : Tf("Also takes {0} out of {1} (the HUD mods' list) - no other mod has them.", string.Join(", ", lines), IniName));

    /// <summary>Delete: takes these lines out of hudmodloader.ini (every other line stays as it was).</summary>
    public static void RemoveLines(GameData game, List<string> lines, Action<string> log)
    {
        var path = IniPath(game);
        if (lines.Count == 0 || !File.Exists(path)) return;
        var drop = lines.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (bom, text) = Read(path);
        var parts = text.Split('\n');
        var keep = parts.Where(p => !(IsEntry(p) && drop.Contains(p.Trim()))).ToArray();
        if (keep.Length == parts.Length) return;
        Write(path, bom, string.Join("\n", keep));
        foreach (var l in lines) log(Tf("Removed {0} from {1}", l, IniName));
    }
}
