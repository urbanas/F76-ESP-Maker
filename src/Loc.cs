using System.Text;

namespace ItemFinder;

/// <summary>The app's language: the 13 the game ships (strings\seventysix_&lt;code&gt;.strings in SeventySix - Localization.ba2).
/// English names stay the internal keys everywhere (entry ids, saved setups, curated lists, prefix matching);
/// <see cref="Name"/> turns one into the chosen language for display, search and in-game labels.</summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages =
    {
        ("en", "English"), ("de", "Deutsch"), ("fr", "Français"), ("it", "Italiano"), ("es", "Español (España)"),
        ("esmx", "Español (Latinoamérica)"), ("pl", "Polski"), ("ptbr", "Português (Brasil)"), ("ru", "Русский"),
        ("ja", "日本語"), ("ko", "한국어"), ("zhhans", "简体中文"), ("zhhant", "繁體中文"),
    };

    /// <summary>The language in use ("en" until <see cref="LoadNames"/> picks another).</summary>
    public static string Lang { get; private set; } = "en";
    public static bool English => Lang == "en";
    /// <summary>Chinese, Japanese, Korean: need fonts with those characters (labels, the window).</summary>
    public static bool Cjk => Code is "ja" or "ko" or "zhhans" or "zhhant";
    /// <summary>The language for fonts: the names' language once read, else the window's.</summary>
    static string Code => Lang != "en" ? Lang : UiLang;

    static readonly Dictionary<string, bool> installed = new();

    /// <summary>The window's font: Segoe UI, or the language's own UI font for Chinese, Japanese and Korean.</summary>
    public static string UiFont => FontName;

    /// <summary>A font with the language's characters (Segoe UI has none for Chinese, Japanese, Korean); every one of
    /// these comes with Windows 10/11, Segoe UI if one is missing.</summary>
    public static string FontName
    {
        get
        {
            string want = Code switch
            {
                "ja" => "Yu Gothic UI", "ko" => "Malgun Gothic", "zhhans" => "Microsoft YaHei UI", "zhhant" => "Microsoft JhengHei UI",
                _ => "Segoe UI",
            };
            lock (installed)
                if (!installed.TryGetValue(want, out var ok))
                    installed[want] = ok = want == "Segoe UI" || System.Drawing.FontFamily.Families.Any(f => f.Name == want);
                else if (ok) return want;
            return installed[want] ? want : "Segoe UI";
        }
    }

    /// <summary>The window's own text: English -> the language picked at start (src\Lang\&lt;code&gt;.json, embedded).
    /// Read once at start (Program.Main) - a language change restarts the app.</summary>
    static Dictionary<string, string> ui = new();
    /// <summary>The language of the window's text (fixed for the session).</summary>
    public static string UiLang { get; private set; } = "en";

    /// <summary>Picks the window's language: <paramref name="lang"/>, or for "auto" the game's (from its ini files).</summary>
    public static void StartUi(string? lang, string? gameFolder)
    {
        if (string.IsNullOrEmpty(lang) || lang == "auto")
            lang = gameFolder != null && Directory.Exists(gameFolder) ? GameLanguage(gameFolder) : "en";
        ui = Table(lang) ?? new();
        UiLang = ui.Count > 0 ? lang : "en";
    }

    /// <summary>A language's table from the exe (null = none).</summary>
    public static Dictionary<string, string>? Table(string lang)
    {
        if (lang == "en") return null;
        using var s = typeof(Loc).Assembly.GetManifestResourceStream($"ItemFinder.Lang.{lang}.json");
        if (s == null) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(s); } catch { return null; }
    }

    /// <summary>Translations the item rules bring (names of events added after this version): language -> English -> text.</summary>
    public static void AddUi(Dictionary<string, Dictionary<string, string>>? tables)
    {
        if (tables == null || UiLang == "en" || !tables.TryGetValue(UiLang, out var t)) return;
        foreach (var (english, text) in t) if (text.Length > 0) ui.TryAdd(english, text);
    }

    /// <summary>The window's text in its language (English when the table has no entry).</summary>
    public static string Tr(string english)
    {
        if (ui.TryGetValue(english, out var t) && t.Length > 0) return t;
        if (UiLang != "en") MissingUi?.TryAdd(english, 0);
        return english;
    }
    /// <summary>Dev (--untranslated): collects the texts <see cref="Tr"/> found no translation for.</summary>
    public static System.Collections.Concurrent.ConcurrentDictionary<string, byte>? MissingUi;

    /// <summary>Tr with string.Format arguments; a broken translation falls back to the English pattern.</summary>
    public static string Tf(string english, params object?[] args)
    {
        var f = Tr(english);
        try { return string.Format(f, args); }
        catch (FormatException) { return string.Format(english, args); }
    }

    /// <summary>English game text -> the same text in <see cref="Lang"/> (empty for English).</summary>
    static Dictionary<string, string> names = new();

    /// <summary>The language the game runs in: sLanguage from the custom ini, then the My Games and game-folder
    /// Fallout76.ini (Steam writes its language setting there); English if none names one of the 13.</summary>
    public static string GameLanguage(GameData game) => GameLanguage(game.GameFolder);

    public static string GameLanguage(string gameFolder)
    {
        var docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Fallout 76");
        bool ms = !File.Exists(Path.Combine(gameFolder, "Fallout76.exe")) && File.Exists(Path.Combine(gameFolder, "Project76_GamePass.exe"));
        string baseIni = ms ? "Project76.ini" : "Fallout76.ini", custom = ms ? "Project76Custom.ini" : "Fallout76Custom.ini";
        foreach (var ini in new[] { Path.Combine(docs, custom), Path.Combine(docs, baseIni), Path.Combine(gameFolder, baseIni) })
            try
            {
                if (!File.Exists(ini)) continue;
                foreach (var line in File.ReadLines(ini))
                {
                    var t = line.Trim();
                    if (!t.StartsWith("sLanguage", StringComparison.OrdinalIgnoreCase)) continue;
                    int eq = t.IndexOf('=');
                    if (eq < 0 || t[..eq].Trim().Length != "sLanguage".Length) continue;
                    var code = t[(eq + 1)..].Trim().ToLowerInvariant();
                    if (Languages.Any(l => l.Code == code)) return code;
                }
            }
            catch { }
        return "en";
    }

    /// <summary>Reads the game's names in <paramref name="lang"/> ("auto" = the game's language) and pairs them with the
    /// English ones by string id. Unknown codes or a missing file leave English.</summary>
    public static void LoadNames(GameData game, GameIndex idx, string? lang)
    {
        if (string.IsNullOrEmpty(lang) || lang == "auto") lang = GameLanguage(game);
        names = new();
        Lang = "en";
        if (lang == "en" || !Languages.Any(l => l.Code == lang)) return;
        var en = ReadStrings(game, "en");
        var other = ReadStrings(game, lang);
        if (other.Count == 0) return;
        // one English text can have several translations (grammar, context): the most common one wins, counting
        // record names far above other text ("Lost" the enemy over "lost" in a sentence)
        var votes = new Dictionary<string, Dictionary<string, int>>();
        foreach (var (id, e) in en)
        {
            if (!other.TryGetValue(id, out var t) || t.Length == 0) continue;
            if (!votes.TryGetValue(e, out var v)) votes[e] = v = new();
            v[t] = v.GetValueOrDefault(t) + (idx.NameIds.Contains(id) ? 1000 : 1);
        }
        foreach (var (e, v) in votes) names[e] = v.MaxBy(kv => kv.Value).Key;
        Lang = lang;
    }

    /// <summary>The display text for English game text: the whole text if the game has it, else "Prefix: rest" and
    /// "rest (extra)" translated piece by piece; English where the game has no translation.</summary>
    public static string Name(string english)
    {
        if (string.IsNullOrEmpty(english) || English && ui.Count == 0) return english;
        // the app's own wording first (category names, "Caps stashes", fixes like "Lost"), then the game's
        if (ui.TryGetValue(english, out var t) && t.Length > 0) return t;
        if (names.TryGetValue(english, out t)) return t;
        // "Notes (paper, small)": the bracket first, so its commas stay inside it
        if (english.EndsWith(')') && english.LastIndexOf(" (", StringComparison.Ordinal) is int q and > 0 && english.IndexOf(')') == english.Length - 1)
            return Name(english[..q]) + " (" + Name(english[(q + 2)..^1]) + ")";
        // "57 magazines": by its pattern "{0} magazines"; "Live & Love ×4": the count apart
        int sp = english.IndexOf(' ');
        if (sp > 0 && char.IsDigit(english[0]) && english[..sp].All(ch => char.IsDigit(ch) || ch == ',') && ui.ContainsKey("{0}" + english[sp..]))
            return Tf("{0}" + english[sp..], english[..sp]);
        int times = english.LastIndexOf(" ×", StringComparison.Ordinal);
        if (times > 0 && english[(times + 2)..].All(char.IsDigit)) return Name(english[..times]) + english[times..];
        // ("： ": a detail that starts with an already translated "harvest gives: " in Chinese)
        foreach (var sep in new[] { " · ", "： ", ": ", " - ", " / ", ", ", " & " })
        {
            int c = english.IndexOf(sep, StringComparison.Ordinal);
            if (c > 0 && c + sep.Length < english.Length)
            {
                string a = Name(english[..c]), b = Name(english[(c + sep.Length)..]);
                if (sep == ": " && Cjk) return a + "：" + b;
                return a + sep + b;
            }
        }
        if (english.EndsWith(')') && english.LastIndexOf(" (", StringComparison.Ordinal) is int p and > 0)
            return Name(english[..p]) + " (" + Name(english[(p + 2)..^1]) + ")";
        // a numbered part ("leg left 2")
        int nr = english.LastIndexOf(' ');
        if (nr > 0 && nr < english.Length - 1 && english[(nr + 1)..].All(char.IsDigit) && (ui.TryGetValue(english[..nr], out t) && t.Length > 0 || names.TryGetValue(english[..nr], out t)))
            return t + english[nr..];
        if (PartWords(english) is string part) return part;
        Missing?.Add(english);
        return english;
    }

    static readonly Dictionary<string, string> PartKinds = new()
    {
        ["lite"] = "light", ["light"] = "light", ["mid"] = "medium", ["med"] = "medium", ["medium"] = "medium", ["heavy"] = "heavy", ["pocketed"] = "pocketed",
        ["brawling"] = "brawling", ["upper"] = "upper", ["low"] = "lower", ["lower"] = "lower", ["armor"] = "armor", ["armour"] = "armor", ["rusty"] = "rusty",
        ["prewar"] = "prewar", ["postwar"] = "postwar",
    };

    /// <summary>A part named after its file ("arm heavy pocketed left", "Leg Left Armor Protectron Upper 1") in the window's language:
    /// "left arm (heavy, pocketed)". Null when a word isn't known - then the name stays as the file has it.</summary>
    static string? PartWords(string english)
    {
        if (UiLang == "en") return null;
        var words = english.ToLowerInvariant().Replace("armleft", "arm left ").Replace("armright", "arm right ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        string nr = words.Count > 1 && words[^1].All(char.IsDigit) ? " " + words[^1] : "";
        if (nr != "") words.RemoveAt(words.Count - 1);
        string? limb = null, side = null, robot = null;
        var kinds = new List<string>();
        foreach (var w in words)
        {
            if (w is ("left" or "right") && side == null) side = w;
            else if (w is ("arm" or "arms" or "leg" or "legs" or "hand" or "torso" or "chest" or "head" or "helmet" or "gloves") && limb == null) limb = w;
            else if (w is ("protectron" or "assaultron") && robot == null) robot = char.ToUpperInvariant(w[0]) + w[1..];
            else if (PartKinds.TryGetValue(w, out var k)) { if (!kinds.Contains(k)) kinds.Add(k); }
            else return null;
        }
        if (limb == null) return null;
        if (side != null && limb is ("arms" or "legs")) limb = limb[..^1];
        if (side != null ? limb is not ("arm" or "leg" or "hand") : limb is "arm" or "leg" or "hand") return null; // "arm" alone: which one isn't said
        var key = side == null ? limb : side + " " + limb;
        if (!ui.TryGetValue(key, out var text)) return null;
        var more = kinds.Select(k => Tr("(part) " + k)).ToList();
        return (robot != null ? Name(robot) + " · " : "") + text + (more.Count > 0 ? " (" + string.Join(", ", more) + ")" : "") + nr;
    }

    /// <summary>Dev (--uikeys): collects the pieces <see cref="Name"/> found no translation for.</summary>
    public static HashSet<string>? Missing;

    /// <summary>The game's own translation of this exact English text (null = none).</summary>
    public static string? GameName(string english) => names.TryGetValue(english, out var t) ? t : null;

    /// <summary>Whether the game has this exact English text translated.</summary>
    public static bool Has(string english) => English || names.ContainsKey(english);

    /// <summary>The game's texts (id -> text). English names are the app's keys (entry ids, rules, the cached index), so
    /// they come from the game's own file only: a translation mod's older one lacks newer names, and things without a
    /// name are left out of the lists. Some mods replace the game's own file (SeventySix - Localization.ba2), so the
    /// names the app brings (<see cref="Bundled"/>) fill what is missing there - only that: the game's names always win.
    /// In other languages a mod's texts win, the game's fill what it lacks.</summary>
    /// <param name="bundled">False = only what the files say (to make the app's own list).</param>
    public static Dictionary<uint, string> ReadStrings(GameData game, string lang, bool bundled = true)
    {
        var path = $@"strings\seventysix_{lang}.strings";
        var own = game.FindOriginal(path);
        var map = new Dictionary<uint, string>();
        bundled &= lang == "en" && Bundled.Names.Count > 0;
        if (own != null)
            try { ReadStrings(own, lang, map); } catch when (bundled) { } // a broken replaced file: the app's names
        if ((lang != "en" || own == null) && game.Find(path) is { } mod && mod != own)
            try { ReadStrings(mod, lang, map); } catch when (own != null || bundled) { } // a broken mod file: the game's texts
        if (bundled) // (ids keep their text between game versions)
            foreach (var (id, text) in Bundled.Names)
                if (!map.TryGetValue(id, out var t) || t.Trim().Length == 0) map[id] = text;
        return map;
    }

    /// <summary>The English names of everything named in SeventySix.esm (string id -> name) and the size of the esm they
    /// were made from. Made by --makenames (src\Names\names-en.gz); remake it after a game update.</summary>
    public static (long EsmSize, Dictionary<uint, string> Names) Bundled
    {
        get => bundledNames ??= ReadBundled();
#if DEVTOOLS
        set => bundledNames = value; // --stringstest: no list, or one from another game version
#endif
    }
    static (long, Dictionary<uint, string>)? bundledNames;

    static (long, Dictionary<uint, string>) ReadBundled()
    {
        var map = new Dictionary<uint, string>();
        try
        {
            using var s = typeof(Loc).Assembly.GetManifestResourceStream("ItemFinder.names-en.gz");
            if (s == null) return (0, map);
            using var r = new BinaryReader(new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress));
            long size = r.ReadInt64();
            for (int n = r.ReadInt32(); n > 0; n--) { uint id = r.ReadUInt32(); map[id] = r.ReadString(); }
            return (size, map);
        }
        catch { return (0, new()); }
    }

    public static void WriteBundled(string file, long esmSize, Dictionary<uint, string> names)
    {
        using var w = new BinaryWriter(new System.IO.Compression.GZipStream(File.Create(file), System.IO.Compression.CompressionLevel.SmallestSize));
        w.Write(esmSize); w.Write(names.Count);
        foreach (var (id, text) in names.OrderBy(kv => kv.Key)) { w.Write(id); w.Write(text); }
    }

    /// <summary>What the English names were read from: caches holding names are remade when it changes (a mod replaced the
    /// game's Localization file, or the game's own came back) or the app brings another list.</summary>
    public static string NamesStamp(GameData game)
    {
        string list = $"{Bundled.EsmSize}:{Bundled.Names.Count}";
        const string path = @"strings\seventysix_en.strings";
        if ((game.FindOriginal(path) ?? game.Find(path)) is not { } e) return list;
        var f = new FileInfo(e.Archive.FilePath);
        return $"{list}|{f.Name}|{f.Length}|{f.LastWriteTimeUtc.Ticks}";
    }

    /// <summary>Adds a strings file's texts. The files are UTF-8; one that isn't is read in its language's old code page.</summary>
    static void ReadStrings(Ba2Entry e, string lang, Dictionary<uint, string> map)
    {
        var d = e.Archive.ReadFile(e);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var utf8 = new UTF8Encoding(false, true);
        Encoding legacy = Encoding.GetEncoding(lang switch
        {
            "pl" => 1250, "ru" => 1251, "ja" => 932, "ko" => 949, "zhhans" => 936, "zhhant" => 950, _ => 1252,
        });
        int count = BitConverter.ToInt32(d, 0), baseOff = 8 + 8 * count;
        for (int k = 0; k < count; k++)
        {
            uint id = BitConverter.ToUInt32(d, 8 + 8 * k);
            int off = baseOff + BitConverter.ToInt32(d, 12 + 8 * k);
            int end = Array.IndexOf(d, (byte)0, off);
            if (end <= off) continue;
            string s;
            try { s = utf8.GetString(d, off, end - off); }
            catch (DecoderFallbackException) { s = legacy.GetString(d, off, end - off); }
            map[id] = s;
        }
    }
}
