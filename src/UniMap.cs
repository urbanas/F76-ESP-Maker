using static ItemFinder.Loc;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace ItemFinder;

/// <summary>UniMap (Nexus 1534, "Multi Map Extender") support. With UniMap in the game (Data\UniMapConfig.xml) the
/// built Pip-Boy map does not replace the game's paper map: it is a page of its own in an "ESP Maker" map book, so
/// it sits next to UniMap's other maps (user request 2026-12-07).
/// Files (format from UniMap 1.3.13's own samples):
///  - "&lt;mod&gt; - Map.ba2": the map at textures\itemfinder\unimap\&lt;name&gt;.dds (4096², BC1, like the paper map:
///    UniMap's "Default Map" page is the same 4096² picture, so the dots sit right);
///  - Data\UniMap_MapBooks\ESPMaker.xml: the book, one page per installed ESP Maker map;
///  - Data\UniMapConfig.xml: our &lt;MapBook Book="n"&gt; + &lt;MapPages Book="n"&gt; line in &lt;MapBooks&gt;.
/// Sync makes the book and the config entry match the map mods that are in Data AND on in the ini, so a mod
/// turned off / deleted (Mod Manager, Uninstall, Vortex) leaves no empty page, and a UniMap update that
/// overwrote the config gets our line back. Only our own line is touched; the other books keep their numbers
/// unless ours goes away (then the ones after it move up one, so the numbers stay 1..n).</summary>
static class UniMap
{
    public const string ConfigName = "UniMapConfig.xml";
    public const string TextureDir = @"textures\itemfinder\unimap\";
    public const string BookPath = @"UniMap_MapBooks\ESPMaker.xml";
    const string MapSuffix = " - Map.ba2";
    /// <summary>UniMap's own default PageMax (Settings/System): more pages than that are not shown.</summary>
    const int PageMax = 10;

    public static bool Installed(string dataFolder) => File.Exists(Path.Combine(dataFolder, ConfigName));

    /// <summary>The map's texture for the mod "&lt;stem&gt;.ba2": ASCII letters and digits only (the path goes
    /// through UniMap's menu), a short hash when the name had other characters so two mods don't share one.</summary>
    public static string TexturePath(string modStem) => TextureDir + TextureName(modStem);

    static string TextureName(string modStem)
    {
        var safe = Regex.Replace(modStem, "[^A-Za-z0-9]+", "_").Trim('_');
        if (safe != modStem || safe.Length == 0)
        {
            uint h = 2166136261;
            foreach (char c in modStem.ToLowerInvariant()) h = (h ^ c) * 16777619;
            safe = (safe.Length == 0 ? "map" : safe) + "_" + (h & 0xFFFFFF).ToString("x6");
        }
        return safe + ".dds";
    }

    /// <summary>The mod name of a map archive that is a UniMap page (has our texture), else null.</summary>
    static string? PageOf(string ba2Path)
    {
        var name = Path.GetFileName(ba2Path);
        if (!name.EndsWith(MapSuffix, StringComparison.OrdinalIgnoreCase) || !File.Exists(ba2Path)) return null;
        try { return Ba2Archive.Open(ba2Path).Entries.Any(e => e.Name.StartsWith(TextureDir, StringComparison.OrdinalIgnoreCase)) ? name[..^MapSuffix.Length] : null; }
        catch { return null; }
    }

    /// <summary>Brings the book and the config entry in line with the map mods in the game.</summary>
    /// <param name="pending">Map archives handed to Vortex just now (not deployed yet): counted as on.</param>
    public static void Sync(GameData game, Action<string> log, IEnumerable<string>? pending = null)
    {
        try { Sync(game.DataFolder, game.ReadArchiveList(), log, pending?.ToList() ?? new()); }
        catch (Exception ex) { log(Tf("UniMap: could not update the map book ({0})", ex.Message)); }
    }

    internal static void Sync(string data, List<string> on, Action<string> log, List<string> pending)
    {
        var config = Path.Combine(data, ConfigName);
        if (!File.Exists(config)) return;
        var stems = new List<string>();
        foreach (var n in on.Concat(pending))
            if (n.EndsWith(MapSuffix, StringComparison.OrdinalIgnoreCase) && !stems.Contains(n[..^MapSuffix.Length], StringComparer.OrdinalIgnoreCase)
                && (pending.Contains(n, StringComparer.OrdinalIgnoreCase) || PageOf(Path.Combine(data, n)) != null))
                stems.Add(n[..^MapSuffix.Length]);
        if (stems.Count > PageMax)
        {
            log(Tf("UniMap shows {0} pages per book: {1} of your maps left out ({2}).", PageMax, stems.Count - PageMax, string.Join(", ", stems.Skip(PageMax))));
            stems = stems.Take(PageMax).ToList();
        }
        var book = Path.Combine(data, BookPath);
        if (stems.Count == 0)
        {
            if (File.Exists(book)) File.Delete(book);
            if (SetEntry(config, 0)) log(Tr("UniMap: the ESP Maker map book was taken out (no ESP Maker map is on)."));
            return;
        }
        var xml = Book(stems);
        bool changed = !File.Exists(book) || File.ReadAllText(book) != xml;
        if (changed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(book)!);
            File.WriteAllText(book, xml, new UTF8Encoding(false));
        }
        if (SetEntry(config, stems.Count) || changed)
            log(Tf("UniMap: the ESP Maker map book has {0} page(s): {1}", stems.Count, string.Join(", ", stems)));
    }

    /// <summary>The map book, laid out like UniMap's MapBookSample.xml.</summary>
    internal static string Book(List<string> stems)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<UniMap>\r\n <MapBook>\r\n  <MapBookName>ESP Maker</MapBookName>\r\n")
          .Append("  <MapBookCreator>ESP Maker</MapBookCreator>\r\n  <MapResolution>4K</MapResolution>\r\n");
        for (int i = 0; i < stems.Count; i++)
            sb.Append($"  <Map Page=\"{i + 1}\">\r\n   <Directory>{TextureDir}</Directory>\r\n   <Texture>{TextureName(stems[i])}</Texture>\r\n")
              .Append($"   <MapName>{SecurityElement.Escape(stems[i])}</MapName>\r\n   <MapModName>ESP Maker</MapModName>\r\n   <Creator>ESP Maker</Creator>\r\n  </Map>\r\n");
        sb.Append(" </MapBook>\r\n</UniMap>\r\n");
        return sb.ToString();
    }

    static readonly Regex BookTag = new(@"<MapBook\s+Book\s*=\s*""(\d+)""\s*>\s*([^<]*?)\s*</MapBook>", RegexOptions.IgnoreCase);

    /// <summary>Our line in &lt;MapBooks&gt;: pages = 0 takes it out. Text edits only (the rest of the file stays byte
    /// for byte); written in place, so a Vortex hard link stays a link. Backup once: UniMapConfig.xml.before-espmaker.
    /// True = the file changed.</summary>
    internal static bool SetEntry(string config, int pages)
    {
        var bytes = File.ReadAllBytes(config);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        int open = text.IndexOf("<MapBooks>", StringComparison.OrdinalIgnoreCase), close = text.IndexOf("</MapBooks>", StringComparison.OrdinalIgnoreCase);
        if (open < 0 || close < open) return false; // not the layout we know: leave it alone
        var section = text[open..close];
        var ours = BookTag.Matches(section).FirstOrDefault(m => m.Groups[2].Value.Equals(BookPath, StringComparison.OrdinalIgnoreCase));
        string newSection;
        if (ours != null)
        {
            var n = ours.Groups[1].Value;
            var pagesTag = new Regex($@"<MapPages\s+Book\s*=\s*""{n}""\s*>\s*\d*\s*</MapPages>", RegexOptions.IgnoreCase);
            if (pages > 0)
                newSection = pagesTag.IsMatch(section)
                    ? pagesTag.Replace(section, $"<MapPages Book=\"{n}\">{pages}</MapPages>", 1)
                    : section.Insert(ours.Index + ours.Length, $"<MapPages Book=\"{n}\">{pages}</MapPages>");
            else
            {
                // the whole line (book + pages), then the books after ours move up one
                var line = new Regex($@"[ \t]*<MapBook\s+Book\s*=\s*""{n}""\s*>[^<]*</MapBook>\s*(<MapPages\s+Book\s*=\s*""{n}""\s*>\s*\d*\s*</MapPages>)?[ \t]*\r?\n?", RegexOptions.IgnoreCase);
                int gone = int.Parse(n);
                newSection = Regex.Replace(line.Replace(section, "", 1), @"(<MapBook|<MapPages)(\s+Book\s*=\s*"")(\d+)("")",
                    m => int.Parse(m.Groups[3].Value) > gone ? m.Groups[1].Value + m.Groups[2].Value + (int.Parse(m.Groups[3].Value) - 1) + m.Groups[4].Value : m.Value,
                    RegexOptions.IgnoreCase);
            }
        }
        else
        {
            if (pages == 0) return false;
            int next = BookTag.Matches(section).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max() + 1;
            // on its own line before </MapBooks>, indented like the sample
            var head = section.TrimEnd(' ', '\t');
            if (!head.EndsWith("\n")) head += "\r\n";
            newSection = head + $"  <MapBook Book=\"{next}\">{BookPath}</MapBook><MapPages Book=\"{next}\">{pages}</MapPages>\r\n ";
        }
        if (newSection == section) return false;
        var backup = config + ".before-espmaker";
        if (!File.Exists(backup)) File.Copy(config, backup);
        var outText = text[..open] + newSection + text[close..];
        var outBytes = new UTF8Encoding(false).GetBytes(outText);
        using (var fs = new FileStream(config, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            if (bom) fs.Write(new byte[] { 0xEF, 0xBB, 0xBF });
            fs.Write(outBytes);
            fs.SetLength(fs.Position);
        }
        return true;
    }
}
