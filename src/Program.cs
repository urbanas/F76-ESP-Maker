using static ItemFinder.Loc;
namespace ItemFinder;

public sealed class Settings
{
    /// <summary>Game folder override (when Steam can't find it).</summary>
    public string? GameFolder { get; set; }
    /// <summary>Category tree sections the user folded.</summary>
    public List<string> Collapsed { get; set; } = new();
    /// <summary>Main window place and size (normal state), whether it was maximised, and the category column width.</summary>
    public int[]? Window { get; set; }
    public bool Maximized { get; set; }
    public int LeftWidth { get; set; } = 390;
    /// <summary>Width of the look panel on the right.</summary>
    public int LookWidth { get; set; } = 430;
    /// <summary>2 = the three-pane window (list + look panel): older window sizes were for the narrower layout.</summary>
    public int Layout { get; set; }
    /// <summary>The tour was shown once (a new user's first start).</summary>
    public bool TourSeen { get; set; }
    /// <summary>Old option (the ALL section is always shown now); kept so older settings files still read.</summary>
    public bool ShowAll { get; set; }
    /// <summary>Where the look pop-up was dragged to (x, y on the screen); null = next to the clicked look.</summary>
    public int[]? PopupAt { get; set; }
    /// <summary>The look pop-up's size, as the user dragged it (null = the default).</summary>
    public int[]? PopupSize { get; set; }
    /// <summary>The look editor sits in a panel on the main window's right (true, 2026-11-20) or floats as the pop-up.</summary>
    public bool LookDocked { get; set; } = true;
    /// <summary>The look panel's preview shows the item's map instead of the 3D view (its "3D | Map" switch).</summary>
    public bool LookMap { get; set; }
    /// <summary>The docked look panel is open (false = only its tab on the right edge shows).</summary>
    public bool LookOpen { get; set; }
    /// <summary>The docked look panel's width as dragged (0 = the default).</summary>
    public int DockWidth { get; set; }
    /// <summary>The Map page's item list width (unscaled px; 0 = default).</summary>
    public int MapListWidth { get; set; }
    /// <summary>Dark colours for the main window.</summary>
    public bool Dark { get; set; }
    /// <summary>More > Compact rows: lower rows in the category list and the item list.</summary>
    public bool Compact { get; set; }
    /// <summary>View > Language: a game language code (Loc.Languages) or "auto" = the language the game runs in.</summary>
    public string Language { get; set; } = "auto";
    /// <summary>Options > Check online for item fixes at start: null = not asked yet (asked once at start), false = the app
    /// never connects by itself.</summary>
    public bool? OnlineRules { get; set; }
    /// <summary>The newest app version a "new version is out" notice was shown for (shown once per version).</summary>
    public string? LatestAppSeen { get; set; }
    /// <summary>Mod manager - Install mod...: the folder the last download was picked from.</summary>
    public string? ModDownloads { get; set; }
    /// <summary>Vortex manages the game: Build &amp; save / Install mod hand mods to Vortex (it drops hand-copied ones from the ini).</summary>
    public bool UseVortex { get; set; } = true;
    /// <summary>Build &amp; save's "Install in the game" box as the user last left it (some install the .ba2 by hand).</summary>
    public bool InstallOnBuild { get; set; } = true;
    /// <summary>Settings > Building: X-ray glow stays in view when the game would skip an item hidden by a wall or roof (big
    /// bounds, NifPatch.GrowBounds). Items only, enemies: XrayEnemies. On by default; the game draws more, so who loses FPS can turn it off (user 2026-12-26). Of the
    /// app, not the project: it depends on the PC.</summary>
    public bool XrayAngles { get; set; } = true;
    /// <summary>The same for enemies (every model listed under ENEMIES), apart because animated creatures cost more FPS. Null = never
    /// saved (before 2.15): starts as XrayAngles, so who turned that off for the FPS doesn't get it (Load).</summary>
    public bool? XrayEnemies { get; set; }
    /// <summary>The intro to XrayAngles / XrayEnemies was shown (once).</summary>
    public bool XrayAnglesSeen { get; set; }
    /// <summary>Options > Output folder: where built archives and saved projects go (null = "output" in the data folder).
    /// Nexus request 2026-12-05: some keep all their modding outside AppData.</summary>
    public string? OutputFolder { get; set; }
    /// <summary>The folder a project was last opened from / saved to, and a .ba2 last saved to (the file dialogs start there).</summary>
    public string? ProjectFolder { get; set; }
    public string? BuildFolder { get; set; }

    static string FilePath => AppPaths.File("settings.json");

    public static Settings Load()
    {
        Settings? s = null;
        try { if (File.Exists(FilePath)) s = Json.Read<Settings>(FilePath); } catch { }
        s ??= new();
        s.XrayEnemies ??= s.XrayAngles;
        return s;
    }

    public void Save() { try { Json.Write(FilePath, this); } catch { } }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // the window's language first: every text is read through Loc.Tr from here on
        try
        {
            var st = Settings.Load();
            Loc.StartUi(Environment.GetEnvironmentVariable("ESPMAKER_LANG") ?? st.Language, GameData.FindGameFolder(st.GameFolder));
        }
        catch { }
        // the item rules: the newest valid of bundled, downloaded and next-to-the-exe (no network here)
        var rulesNotes = new List<string>();
        Rules.Load(rulesNotes.Add);
#if DEVTOOLS // the dev and test commands (not in the release build: publish with -p:DevTools=false)
        // the test commands rewrite the setup they run on: never on a user's real data (only a portable test copy)
        if (args.Length > 0 && args[0].StartsWith("--") && !AppPaths.Portable)
        {
            Console.Error.WriteLine("Dev commands only run in a portable copy (portable.txt next to the exe) - they would change the real setup.");
            Environment.Exit(2);
            return;
        }
        if (args.Length is 3 or 4 && args[0] == "--picker")
        {
            ApplicationConfiguration.Initialize();
            IconPicker.CaptureTo = args[1];
            Ui.Dark = args.Length == 4 && args[3] == "dark";
            IconPicker.Pick(null!, args[2] == "models" ? "model:pumpkin" : "star", args[2] == "3d", Color.FromArgb(255, 216, 74), args[2] == "only3d");
            return;
        }
        if (args.Length == 2 && args[0] == "--models")
        {
            // dev: every 3D model icon, big, from two sides
            const int T = 200;
            using var sheet = new Bitmap(T * 8, T * 2 * ((Models3D.All.Length + 7) / 8));
            using (var g = Graphics.FromImage(sheet))
                for (int i = 0; i < Models3D.All.Length; i++)
                    foreach (var (side, yaw) in new[] { (0, -0.5f), (1, 2.3f) })
                    {
                        using var tile = Models3D.Tile(Models3D.All[i], Color.FromArgb(255, 216, 74), T, yaw: yaw);
                        g.DrawImage(tile, (i % 8) * T, (i / 8 * 2 + side) * T);
                    }
            sheet.Save(args[1]);
            return;
        }
        if (args.Length == 2 && args[0] == "--layertest") { Environment.Exit(SelfTest.LayerTest(args[1])); return; }
        if (args.Length == 7 && args[0] == "--hudinitrial") { ApplicationConfiguration.Initialize(); Environment.Exit(ModManager.HudIniTrial(args[1], args[2], args[3], args[4], args[5], args[6])); return; }
        if (args.Length == 3 && args[0] == "--modmanagertest") { ApplicationConfiguration.Initialize(); Environment.Exit(ModManager.RunTest(args[1], args[2])); return; }
        if (args.Length is 2 or 3 && args[0] == "--modupdatestest") { Environment.Exit(ModUpdatesTest.Run(args[1], args.Length == 3 && args[2] == "online")); return; }
        if (args.Length is 3 or 4 && args[0] == "--preview") { Environment.Exit(SelfTest.Preview(args[1], args[2], args.Length == 4 ? args[3] : null)); return; }
        if (args.Length == 3 && args[0] == "--scene") { Environment.Exit(SelfTest.Scene(args[1], args[2])); return; }
        if (args.Length == 2 && args[0] == "--enemyshapes") { Environment.Exit(SelfTest.EnemyShapes(args[1])); return; }
        if (args.Length == 2 && args[0] == "--partnames") { Environment.Exit(SelfTest.PartNamesDump(args[1])); return; }
        if (args.Length == 2 && args[0] == "--pickdonors") { Environment.Exit(SelfTest.PickDonors(args[1])); return; }
        if (args.Length == 3 && args[0] == "--findblock") { Environment.Exit(SelfTest.FindBlock(args[1], args[2])); return; }
        if (args.Length == 6 && args[0] == "--drawbox") { Environment.Exit(SelfTest.DrawBox(args[1], args[2], args[3], args[4], args[5])); return; }
        if (args.Length == 3 && args[0] == "--extract") { Environment.Exit(SelfTest.Extract(args[1], args[2])); return; }
        if (args.Length == 3 && args[0] == "--tex") { Environment.Exit(SelfTest.Tex(args[1], args[2])); return; }
        if (args.Length is 3 or 4 && args[0] == "--lookshot") { Environment.Exit(SelfTest.LookShot(args[1], args[2], args.Length == 4 ? args[3] : null)); return; }
        if (args.Length is 2 or 3 && args[0] == "--tour-pages")
        {
            // dev: the tour window, one picture per step (for the mod page)
            ApplicationConfiguration.Initialize();
            Ui.Dark = args.Length == 3 && args[2] == "dark";
            using var tour = new Tutorial(new Font(Loc.UiFont, 9f)) { StartPosition = FormStartPosition.CenterScreen };
            tour.Shown += (_, _) => { tour.SavePages(args[1]); Environment.Exit(0); };
            DevHide(tour);
            Application.Run(tour);
            return;
        }
        if (args.Length == 2 && args[0] == "--tutorial-shots")
        {
            // dev: the tour's pictures from the real window (into src\Tutorial, then rebuild)
            ApplicationConfiguration.Initialize();
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += async (_, _) => { if (!form.Ready) return; wait.Stop(); await form.MakeTourShots(args[1]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length is 2 or 3 && args[0] == "--uicheck")
        {
            // dev: text that doesn't fit, cut-off controls, low contrast, light leftovers in dark mode ("dark" = dark mode)
            ApplicationConfiguration.Initialize();
            if (args.Length == 3 && args[2] == "dark") { Ui.Dark = true; Ui.Menus(); }
            MainForm.NoTour = true;
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += (_, _) => { if (!form.Ready) return; wait.Stop(); form.RunUiCheck(args[1], args.Length == 3 && args[2] == "dark"); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 2 && args[0] == "--untranslated")
        {
            // dev: every text still in English with the app in another language (ESPMAKER_LANG=zhhans): lists, details, windows
            ApplicationConfiguration.Initialize();
            MainForm.NoTour = true;
            Loc.MissingUi = new();
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += (_, _) => { if (!form.Ready) return; wait.Stop(); form.RunUntranslated(args[1]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 2 && args[0] == "--explore")
        {
            // dev: the look panel's map card, the Map page's Show list and the map import, pictures and a log in a folder
            // (ESPM_HIDDEN=1: off the screen)
            ApplicationConfiguration.Initialize();
            MainForm.NoTour = true;
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = new Size(Ui.S(1280), Math.Min(Ui.S(960), Screen.PrimaryScreen!.WorkingArea.Height)) };
            if (Environment.GetEnvironmentVariable("ESPM_HIDDEN") == "1") { form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-30000, -30000); form.ShowInTaskbar = false; }
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += async (_, _) => { if (!form.Ready) return; wait.Stop(); await form.RunExplore(args[1]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 4 && args[0] == "--maptrial")
        {
            // dev: the Pip-Boy map's own name through the real window; the settings next to the exe point at a sandbox game
            ApplicationConfiguration.Initialize();
            GameData.TestIni = args[2];
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += async (_, _) => { if (!form.Ready) return; wait.Stop(); await form.RunMapTrial(args[3]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 2 && args[0] == "--uitest")
        {
            // dev: drive the window and check what gets stored (uses - and resets - the setup next to the exe)
            ApplicationConfiguration.Initialize();
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += (_, _) => { if (!form.Ready) return; wait.Stop(); form.RunUiTest(args[1]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length is 3 or 4 && args[0] == "--modmanagershot")
        {
            // dev: pictures of the mod manager for the game folder args[2] ("dark" = dark mode): <png> with rows 2-3
            // picked, <png>-menu.png with the right-click menu items listed in the log. Changes nothing.
            ApplicationConfiguration.Initialize();
            if (args.Length == 4 && args[3] == "dark") { Ui.Dark = true; Ui.Menus(); }
            var g = GameData.Load(args[2], new List<string>(), _ => { });
            var mm = Ui.Dialog(new ModManager(g, new Font(Loc.UiFont, 9f), _ => { }, new Settings()));
            var t = new System.Windows.Forms.Timer { Interval = 6000 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                mm.DevPick(1, 2, 9, 17);
                if (Environment.GetEnvironmentVariable("ESPM_SHOT_END") == "1") mm.DevScrollToEnd();
                Application.DoEvents();
                using var bmp = new Bitmap(mm.Width, mm.Height); mm.DrawToBitmap(bmp, new Rectangle(Point.Empty, mm.Size)); bmp.Save(args[1]);
                File.WriteAllText(Path.ChangeExtension(args[1], ".txt"), mm.DevMenu());
                Environment.Exit(0);
            };
            mm.Shown += (_, _) => t.Start();
            DevHide(mm);
            Application.Run(mm);
            return;
        }
        if (args.Length is 2 or 3 or 4 && args[0] == "--mainshot")
        {
            // dev: picture of the main window once the game data is loaded; exits without saving the window place
            ApplicationConfiguration.Initialize();
            Application.ThreadException += (_, e) => File.AppendAllText(AppPaths.File("error.log"), $"{e.Exception}{Environment.NewLine}");
            MainForm.NoTour = true;
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = new Size(Ui.S(1280), Math.Min(Ui.S(960), Screen.PrimaryScreen!.WorkingArea.Height)) };
            // ESPM_HIDDEN=1: off the screen, no taskbar button, never activated - the picture comes from PrintWindow (the
            // window's own drawing, the 3D view and the map too), so test runs don't pop up over the user's work
            bool hidden = Environment.GetEnvironmentVariable("ESPM_HIDDEN") == "1";
            if (hidden) { form.StartPosition = FormStartPosition.Manual; form.Location = new Point(-32000 + 2000, -32000 + 2000); form.ShowInTaskbar = false; }
            var t = new System.Windows.Forms.Timer { Interval = 12000 + (int.TryParse(Environment.GetEnvironmentVariable("ESPM_SHOTWAIT"), out var extra) ? extra : 0) }; // (ESPM_SHOTWAIT ms more: background loads)
            t.Tick += (_, _) =>
            {
                // the screen's pixels (DrawToBitmap leaves the 3D view and the map black); off screen: DrawToBitmap
                using var bmp = new Bitmap(form.Width, form.Height);
                if (hidden)
                {
                    form.Refresh();
                    PrintTo(form, bmp);
                    bmp.Save(args[1]);
                    foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f != form && f.Visible).Take(1))
                    {
                        using var pb = new Bitmap(f.Width, f.Height);
                        PrintTo(f, pb);
                        pb.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, Path.GetFileNameWithoutExtension(args[1]) + "-popup.png"));
                    }
                    Environment.Exit(0);
                }
                form.TopMost = true; form.Activate(); form.Refresh();
                if (Screen.FromControl(form).Bounds.Contains(form.Bounds))
                    using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(form.Location, Point.Empty, form.Size);
                else form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
                bmp.Save(args[1]);
                // an open pop-up (the look pop-up): its own picture, "<name>-popup.png"
                foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f != form && f.Visible).Take(1))
                {
                    using var pb = new Bitmap(f.Width, f.Height); f.DrawToBitmap(pb, new Rectangle(Point.Empty, f.Size));
                    pb.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, Path.GetFileNameWithoutExtension(args[1]) + "-popup.png"));
                }
                Environment.Exit(0);
            };
            if (args.Length >= 3) // a category to show (and an entry to open), shortly before the picture
            {
                var pick = new System.Windows.Forms.Timer { Interval = 9000 };
                pick.Tick += (_, _) => { pick.Stop(); form.DevShow(args[2], args.Length == 4 ? args[3] : null); };
                form.Shown += (_, _) => pick.Start();
            }
            form.Shown += (_, _) => t.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 2 && args[0] == "--mapspots") { Environment.Exit(SelfTest.MapSpots(args[1])); return; }
        if (args.Length == 2 && args[0] == "--names"){ Environment.Exit(SelfTest.Names(args[1])); return; }
        if (args.Length == 2 && args[0] == "--enemynames") { Environment.Exit(SelfTest.EnemyNames(args[1])); return; }
        if (args.Length == 3 && args[0] == "--indexdiff") { Environment.Exit(SelfTest.IndexDiff(args[1], args[2])); return; }
        if (args.Length is 2 or 3 && args[0] == "--rules-test") { Environment.Exit(SelfTest.RulesTest(args[1], args.Length == 3 ? args[2] : null)); return; }
        if (args.Length == 1 && args[0] == "--list"){ Environment.Exit(SelfTest.List()); return; }
        if (args.Length == 2 && args[0] == "--icons") { Environment.Exit(SelfTest.IconSheet(args[1])); return; }
        if (args.Length == 1 && args[0] == "--vortexmods")
        {
            // dev: Vortex's Fallout 76 mods as ESP Maker reads them (read-only; Vortex must be closed)
            var r = Vortex.ReadMods();
            Console.WriteLine(r == null ? "not read (Vortex open / missing)" : $"profile {r.Value.Profile}: {r.Value.Mods.Count} mods");
            if (r != null) foreach (var m in r.Value.Mods) Console.WriteLine($"{(m.Enabled ? "on " : "off")} {m.Id} -> {string.Join(", ", m.Archives)}");
            Environment.Exit(r == null ? 1 : 0); return;
        }
        if (args.Length == 1 && args[0] == "--links") { Environment.Exit(SelfTest.Links()); return; }
        if (args.Length == 2 && args[0] == "--brightentest") { Environment.Exit(SelfTest.BrightenTest(args[1])); return; }
        if (args.Length is 1 or 2 && args[0] == "--stress") { Environment.Exit(SelfTest.Stress(args.Length == 2 ? args[1] : null)); return; }
        if (args.Length is 1 or 2 && args[0] == "--previewall") { Environment.Exit(SelfTest.PreviewAll(args.Length == 2 ? args[1] : null)); return; }
        if (args.Length == 3 && args[0] == "--gameterms") { Environment.Exit(SelfTest.GameTerms(args[1], args[2])); return; }
        if (args.Length == 2 && args[0] == "--stringstest") { Environment.Exit(SelfTest.StringsTest(args[1])); return; }
        if (args.Length == 2 && args[0] == "--makenames") { Environment.Exit(SelfTest.MakeNames(args[1])); return; }
        if (args.Length == 2 && args[0] == "--uikeys") { Environment.Exit(SelfTest.UiKeys(args[1])); return; }
        if (args.Length == 2 && args[0] == "--installtest") { Environment.Exit(SelfTest.InstallTest(args[1])); return; }
        if (args.Length == 3 && args[0] == "--setuptest")
        {
            // dev: every saved setup in a folder through what opening it does (uses the setup next to the exe)
            ApplicationConfiguration.Initialize();
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += (_, _) => { if (!form.Ready) return; wait.Stop(); form.RunSetupTest(args[1], args[2]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length >= 3 && args[0] == "--importtest")
        {
            // dev: every .ba2 through Import and a build of the result (uses the setup next to the exe)
            ApplicationConfiguration.Initialize();
            var form = new MainForm { StartPosition = FormStartPosition.CenterScreen, Size = Ui.S(new Size(1500, 930)) };
            var wait = new System.Windows.Forms.Timer { Interval = 300 };
            wait.Tick += async (_, _) => { if (!form.Ready) return; wait.Stop(); await form.RunImportTest(args[1], args[2..]); Environment.Exit(0); };
            form.Shown += (_, _) => wait.Start();
            DevHide(form);
            Application.Run(form);
            return;
        }
        if (args.Length == 3 && args[0] == "--build") { Environment.Exit(SelfTest.Build(args[1], args[2])); return; }
        if (args.Length == 4 && args[0] == "--build" && args[3] == "map") { Environment.Exit(SelfTest.Build(args[1], args[2], mapOnly: true)); return; }
        if (args.Length == 3 && args[0] == "--selftest") { Environment.Exit(SelfTest.Run(args[1], args[2])); return; }
#endif
        ApplicationConfiguration.Initialize();
        AppPaths.MoveOldFiles(note => MainForm.StartNotes.Add(note));
        MainForm.StartNotes.AddRange(rulesNotes);
        Application.ThreadException += (_, e) =>
        {
            // the full error in the data folder, for reporting
            var log = AppPaths.File("error.log");
            try { File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e.Exception}{Environment.NewLine}{Environment.NewLine}"); } catch { }
            MessageBox.Show(Tf("Something went wrong: {0}\n\nThe details are in {1} - please attach that file when you report it.", e.Exception.Message, log),
                            Tr("ESP Maker"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        };
        // errors outside the window's thread (background work) end the app: at least log them
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try { File.AppendAllText(AppPaths.File("error.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e.ExceptionObject}{Environment.NewLine}{Environment.NewLine}"); } catch { }
        };
        Application.Run(new MainForm());
    }

#if DEVTOOLS
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    /// <summary>A window's picture as Windows composes it (PW_RENDERFULLCONTENT), also off the screen.</summary>
    /// <summary>ESPM_HIDDEN=1 (tests): the window off the screen, no taskbar button, not activated - so test runs don't
    /// pop up over the user's work. Pictures then come from <see cref="PrintTo"/>.</summary>
    static void DevHide(Form f)
    {
        if (Environment.GetEnvironmentVariable("ESPM_HIDDEN") != "1") return;
        MainForm.DevHidden = true;
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-30000, -30000);
        f.ShowInTaskbar = false;
    }

    internal static void PrintTo(Form f, Bitmap bmp)
    {
        using var g = Graphics.FromImage(bmp);
        var hdc = g.GetHdc();
        try { PrintWindow(f.Handle, hdc, 2); } finally { g.ReleaseHdc(hdc); }
    }
#endif
}
