using static ItemFinder.Loc;
using System.Diagnostics;

namespace ItemFinder;

/// <summary>xScal (Nexus 4183): the Scaleform extender and plugin loader. Its own files sit in the game folder, next to
/// Fallout76.exe (dxgi.dll + xscal.ini); its plugins in Data\XSCAL\Plugins (Name.dll + Name.dll.sig, sometimes a settings
/// file), the Address Library in Data\XSCAL\AddressLibrary. None of them is a .ba2, so the mod manager lists them apart.
/// xScal updates itself, so its version is read from dxgi.dll (ProductName "xScal"); plugin .dll have no version in them:
/// theirs comes from the Nexus download they were installed from (ModUpdates, keyed by the path in Data).</summary>
static class Xscal
{
    public const int NexusId = 4183;
    /// <summary>xScal's own key in ModUpdates (the .ba2 names never look like this).</summary>
    public const string Key = "xScal";
    public const string PluginDir = @"XSCAL\Plugins";
    public const string Dll = "dxgi.dll";
    public const string Ini = "xscal.ini";
    /// <summary>A dxgi.dll that wasn't xScal's (another tool's, e.g. ReShade), kept when xScal is installed over it.</summary>
    public const string Backup = "dxgi.dll.before-espmaker";

    public static string DllPath(GameData g) => Path.Combine(g.GameFolder, Dll);

    /// <summary>The version of an xScal dxgi.dll; null = no file, or another tool's dxgi.dll.</summary>
#if DEVTOOLS
    /// <summary>Dev (--installtest): made-up dxgi.dll files hold "xScal 1.2.3" as text (no version resource).</summary>
    internal static bool TestFiles;
#endif

    public static string? VersionOf(string dll)
    {
        try
        {
            if (!File.Exists(dll)) return null;
#if DEVTOOLS
            if (TestFiles) return File.ReadAllText(dll) is var t && t.StartsWith("xScal ") ? t[6..].Trim() : null;
#endif
            var v = FileVersionInfo.GetVersionInfo(dll);
            if (v.ProductName?.Contains("xScal", StringComparison.OrdinalIgnoreCase) != true) return null;
            return (v.ProductVersion ?? v.FileVersion ?? "").Trim();
        }
        catch { return null; }
    }

    public static string? Installed(GameData g) => VersionOf(DllPath(g));

    /// <summary>A file of an xScal plugin (in Data): Name.dll / Name.dll.sig under XSCAL\Plugins.</summary>
    public static bool IsPlugin(string rel) =>
        rel.StartsWith(PluginDir + "\\", StringComparison.OrdinalIgnoreCase) && rel.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);

    /// <summary>One plugin in Data\XSCAL\Plugins: its path in Data (= its ModUpdates key), and the .ba2 it came with, if any
    /// (then that mod's Nexus record is the plugin's too).</summary>
    /// <param name="Replaced">The file isn't the one installed or linked (another size / time): its version is unknown.</param>
    public sealed record Plugin(string Rel, long Size, DateTime Changed, string? Owner, bool Replaced = false)
    {
        public string Name => Path.GetFileName(Rel);
        /// <summary>The key its update state is kept under.</summary>
        public string Source => Owner ?? Rel;
    }

    public static List<Plugin> Plugins(GameData g)
    {
        var list = new List<Plugin>();
        var dir = Path.Combine(g.DataFolder, PluginDir);
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir, "*.dll").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var fi = new FileInfo(f);
                var rel = PluginDir + "\\" + fi.Name;
                var known = ModUpdates.StampOf(rel);
                var owner = ModUpdates.OwnerOfLoose(rel);
                bool versioned = owner != null || ModUpdates.SourceOf(rel) != null; // else there's no version to be wrong
                list.Add(new Plugin(rel, fi.Length, fi.LastWriteTime, owner, versioned && known != null && known != Stamp(fi)));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Keeps xScal's Nexus record in step with the dxgi.dll in the game folder (it updates itself; also when
    /// Vortex or the user put it there).</summary>
    public static void Sync(GameData g)
    {
        if (Installed(g) is string v) ModUpdates.RecordFile(Key, NexusId, v);
        // plugins with a version (installed with a .ba2 or on their own, or linked) installed before sizes were noted: the
        // file there now counts as that version
        foreach (var p in Plugins(g))
        {
            bool versioned = p.Owner != null || ModUpdates.SourceOf(p.Rel) != null;
            if (!versioned) ModUpdates.SetStamp(p.Rel, null); // its record is gone (mod deleted, unlinked): nothing to compare
            else if (ModUpdates.StampOf(p.Rel) == null) Restamp(g, p.Rel);
        }
    }

    /// <summary>A plugin file's size + last write time (UTC, to the second).</summary>
    static string Stamp(FileInfo fi) => fi.Length + " " + fi.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>Notes the plugin file as it is now (installed or linked by ESP Maker = its version is the recorded one).</summary>
    public static void Restamp(GameData g, string rel)
    {
        try
        {
            var fi = new FileInfo(Path.Combine(g.DataFolder, rel));
            ModUpdates.SetStamp(rel, fi.Exists ? Stamp(fi) : null);
        }
        catch { }
    }

    /// <summary>What the Nexus update check counts besides the .ba2 mods: xScal and the plugins that didn't come with a .ba2.</summary>
    public static List<string> UpdateKeys(GameData g)
    {
        var keys = new List<string>();
        try
        {
            Sync(g);
            if (Installed(g) != null) keys.Add(Key);
            keys.AddRange(Plugins(g).Where(p => p.Owner == null && !p.Replaced).Select(p => p.Rel)); // a replaced one: version unknown
        }
        catch { }
        return keys;
    }

    /// <summary>Takes xScal out of the game folder: dxgi.dll goes; a dxgi.dll it replaced comes back. xscal.ini (the user's
    /// settings) and Data\XSCAL stay.</summary>
    public static void RemoveCore(GameData g, Action<string> log)
    {
        var dll = DllPath(g);
        if (File.Exists(dll)) File.Delete(dll);
        log(Tf("Removed {0} from {1}", Dll, g.GameFolder));
        var backup = Path.Combine(g.GameFolder, Backup);
        if (File.Exists(backup))
        {
            File.Move(backup, dll);
            log(Tf("Put back the {0} that was there before xScal.", Dll));
        }
        ModUpdates.Forget(new[] { Key });
    }

    /// <summary>Deletes a plugin: its .dll, .dll.sig and the other files its download brought (that no other plugin has).</summary>
    public static void RemovePlugin(GameData g, Plugin p, IEnumerable<string> keep, Action<string> log)
    {
        var files = new List<string> { p.Rel, p.Rel + ".sig" };
        files.AddRange(ModUpdates.LooseOf(p.Rel, keep));
        ModInstall.RemoveLoose(g, new[] { p.Rel }, files.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), log);
        ModUpdates.Forget(new[] { p.Rel });
    }
}
