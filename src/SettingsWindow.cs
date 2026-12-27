using static ItemFinder.Loc;
using System.Diagnostics;

namespace ItemFinder;

/// <summary>Options > Settings... (Ctrl+,): every app setting in one window, by section, with a search box (2026-12-05,
/// the options had spread over the View and Options menus, the mod manager and Build &amp; save). Changes apply at once.
/// Where a menu item already applies a setting (dark mode, compact rows, keep other mods, online), the window drives
/// that item, so its handler stays the one place a change is applied.</summary>
public sealed partial class MainForm
{
    /// <summary>Once, for someone with a setup: what "Enhance item / enemy glow through walls" do, with their switches (on by default).</summary>
    void ShowXrayIntro()
    {
        const int Wide = 420;
        using var f = Ui.Dialog(new Form
        {
            Text = Tr("New setting"), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimizeBox = false, MaximizeBox = false, ShowIcon = false, ShowInTaskbar = false, Font = Font,
        });
        using var bold = new Font(Font, FontStyle.Bold);
        using var big = new Font(Font.FontFamily, Font.Size + 3, FontStyle.Bold);
        Label Text_(string text, Font font, int below, Color? colour = null) => new()
        {
            Text = text, Font = font, AutoSize = true, MaximumSize = new Size(Wide, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, below), ForeColor = colour ?? Color.Empty,
        };
        Control Pick(string title, bool value, int below, Action<bool> set)
        {
            var on = new Toggle { Checked = value, Margin = new Padding(0, 1, 10, 0), AccessibleName = title };
            on.Toggled += () => { set(on.Checked); settings.Save(); };
            var pick = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, below) };
            var name = Text_(title, bold, 0);
            name.MaximumSize = new Size(Wide - 50, 0);
            pick.Controls.AddRange(new Control[] { on, name });
            return pick;
        }
        var ok = new Button { Text = Tr("OK"), DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(100, 30), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
        var body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(22, 18, 22, 18) };
        body.Controls.AddRange(new Control[]
        {
            Text_(Tr("Glow through walls"), big, 10),
            Text_(Tr("The game skips items and enemies hidden behind a wall or roof, so their X-ray glow can vanish at some camera angles. These settings keep them visible."), Font, 10),
            Text_(Tr("Both are on by default. If your FPS drops or you notice other issues, turn off one or both."), Font, 16),
            Pick(Tr("Enhance item glow through walls"), settings.XrayAngles, 8, on => settings.XrayAngles = on),
            Pick(Tr("Enhance enemy glow through walls"), settings.XrayEnemies ?? settings.XrayAngles, 14, on => settings.XrayEnemies = on),
            Text_(Tr("Build and install your mod again after changing it. You can find it later in File > Settings > Building."), Font, 16, Ui.Muted),
            ok,
        });
        f.Controls.Add(body);
        f.AcceptButton = f.CancelButton = ok;
        f.Shown += (_, _) => ok.Focus();
        f.ShowDialog(this);
        settings.XrayAnglesSeen = true;
        settings.Save();
    }

    void OpenSettings() => OpenSettings(null);

    /// <param name="find">Dev (--mainshot): text for the search box.</param>
    void OpenSettings(string? find)
    {
        using var f = Ui.Dialog(new Form
        {
            Text = Tr("Settings"), StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(940, 640), MinimumSize = new Size(700, 400),
            MinimizeBox = false, MaximizeBox = false, ShowIcon = false, ShowInTaskbar = false, Font = Font,
        });
        var bold = new Font(Font, FontStyle.Bold);
        var big = new Font(Font.FontFamily, Font.Size + 3, FontStyle.Bold);
        const int TextWidth = 360;

        // ---- the rows: title (+ tag), description, controls on the right ----
        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(24, 12), Margin = Padding.Empty };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, TextWidth + 24));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var sections = new List<(string Name, Label Head, List<(Control[] Cells, string Words)> Rows)>();
        var refresh = new List<Action>(); // texts that change (paths, item list version)

        void Section(string name)
        {
            var head = new Label { Text = name, Font = big, AutoSize = true, Margin = new Padding(0, sections.Count == 0 ? 4 : 22, 0, 4), UseMnemonic = false };
            table.Controls.Add(head);
            table.SetColumnSpan(head, 2);
            sections.Add((name, head, new()));
        }
        // desc: null = none; a Func: refreshed after changes (paths)
        Label Row(string title, string? desc, params Control[] right) => RowOf(title, desc, null, right);
        Label RowOf(string title, string? desc, string? tag, Control[] right)
        {
            var text = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 8) };
            text.Controls.Add(new Label { Text = title, Font = bold, AutoSize = true, MaximumSize = new Size(TextWidth, 0), UseMnemonic = false, Margin = Padding.Empty });
            if (tag != null) text.Controls.Add(new Label { Text = tag, AutoSize = true, ForeColor = Ui.Accent, UseMnemonic = false, Margin = new Padding(0, 1, 0, 0) });
            var d = new Label { Text = desc ?? "", AutoSize = true, MaximumSize = new Size(TextWidth, 0), ForeColor = Ui.Muted, UseMnemonic = false, Margin = new Padding(0, 2, 0, 0), Visible = desc != null };
            text.Controls.Add(d);
            var side = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 0, 8) };
            side.Controls.AddRange(right);
            table.Controls.Add(text);
            table.Controls.Add(side);
            sections[^1].Rows.Add((new Control[] { text, side }, (title + " " + desc + " " + tag + " " + sections[^1].Name).ToLowerInvariant()));
            return d;
        }
        Toggle Switch(bool on, Action<bool> set)
        {
            var t = new Toggle { Checked = on, Margin = new Padding(3, 4, 3, 3) };
            t.Toggled += () => set(t.Checked);
            return t;
        }
        Button Btn(string text, Action act)
        {
            var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(80, 28), Margin = new Padding(0, 0, 6, 0), UseMnemonic = false };
            b.Click += (_, _) => { act(); foreach (var r in refresh) r(); };
            return b;
        }
        ComboBox Choice(string[] items, int at, Action<int> pick)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            c.Items.AddRange(items);
            c.SelectedIndex = at;
            c.SelectionChangeCommitted += (_, _) => pick(c.SelectedIndex);
            return c;
        }

        // ---- General ----
        Section(Tr("General"));
        var langs = Loc.Languages.Prepend(("auto", Tr("Same as the game"))).ToList();
        Row(Tr("Language"), Tr("Changing it restarts ESP Maker."),
            Choice(langs.Select(l => l.Item2).ToArray(), Math.Max(0, langs.FindIndex(l => l.Item1 == settings.Language)), i => SetLanguage(langs[i].Item1)));
        Row(Tr("Dark mode"), Tr("Also in the View menu, for a quick switch."), Switch(settings.Dark, on => darkItem.Checked = on));
        Row(Tr("Compact rows"), Tr("Lower rows in the category list and the item list."), Switch(settings.Compact, on => compactItem.Checked = on));
        Row(Tr("Look editor"), Tr("Docked on the right of the main window, or a floating pop-up."),
            Choice(new[] { Tr("Docked on the right"), Tr("Floating pop-up") }, settings.LookDocked ? 0 : 1, i => SetLookDocked(i == 0)));
        Row(Tr("Tour"), Tr("The walkthrough shown at the first start."), Btn(Tr("Show the tour"), () => { using var t = new Tutorial(Font); t.ShowDialog(f); }));

        // ---- Folders ----
        Section(Tr("Folders"));
        var gameDesc = Row(Tr("Game folder"), "", Btn(Tr("Change..."), PickGameFolder));
        refresh.Add(() => gameDesc.Text = (game?.GameFolder ?? Tr("Not found")) + "\n" + Tr("Changing it restarts ESP Maker."));
        var outDesc = Row(Tr("Output folder"), "",
            Btn(Tr("Change..."), PickOutputFolder),
            Btn(Tr("Default"), () => { settings.OutputFolder = settings.ProjectFolder = settings.BuildFolder = null; settings.Save(); Log(Tf("Output folder: {0}", OutputDir)); }),
            Btn(Tr("Open"), () => { Directory.CreateDirectory(OutputDir); Process.Start("explorer.exe", OutputDir); }));
        refresh.Add(() => outDesc.Text = OutputDir + "\n" + Tr("Built mods and saved projects go here."));
        var dlDesc = Row(Tr("Mod downloads folder"), "", Btn(Tr("Change..."), () =>
        {
            using var dlg = new FolderBrowserDialog { Description = Tr("Mod downloads folder"), UseDescriptionForTitle = true, SelectedPath = settings.ModDownloads ?? "" };
            if (dlg.ShowDialog(f) != DialogResult.OK) return;
            settings.ModDownloads = dlg.SelectedPath;
            settings.Save();
        }));
        refresh.Add(() => dlDesc.Text = (settings.ModDownloads ?? Tr("Not set")) + "\n" + Tr("Where the mod manager first looks for downloaded mod archives."));

        // ---- Building ----
        Section(Tr("Building"));
        Row(Tr("Install in the game when building"), Tr("Off: Build & save only writes the .ba2 file where you choose."),
            Switch(settings.InstallOnBuild, on => { settings.InstallOnBuild = on; settings.Save(); }));
        Row(Tr("Enhance item glow through walls"), Tr("The game skips items hidden behind a wall or roof, so their X-ray glow can vanish at some camera angles. On: they stay visible, but it may lower your FPS. Applies the next time you build and install."),
            Switch(settings.XrayAngles, on => { settings.XrayAngles = on; settings.Save(); }));
        Row(Tr("Enhance enemy glow through walls"), Tr("The same for enemies. It may cost more FPS than items, most of all in crowded events. Applies the next time you build and install."),
            Switch(settings.XrayEnemies ?? settings.XrayAngles, on => { settings.XrayEnemies = on; settings.Save(); }));
        if (ItemFinder.Vortex.ManagesGame)
            Row(Tr("Install through Vortex"), Tr("Vortex keeps the mod in the game's mod list."), Switch(settings.UseVortex, on => { settings.UseVortex = on; settings.Save(); }));
        RowOf(Tr("Keep other mods' changes"), Tr("On: if another mod already changed an item's model, keep its changes and add the glow on top. Off: start from the game's original model."),
            Tr("Saved with the project"), new Control[] { Switch(keepItem.Checked, on => keepItem.Checked = on) });
        // the same switch as in the Build & save dialog (that one is off while nothing is ticked on the Map page)
        RowOf(Tr("Mark items on the Pip-Boy map"), Tr("The items ticked on the Map page, in their glow colours, with a colour legend. A small mod of its own (\"<mod> - Map.ba2\"): turn it off in the Mod Manager when you no longer need it."),
            Tr("Saved with the project"), new Control[] { Switch(project.PipBoyMap, on => { project.PipBoyMap = on; Save(); }) });

        // ---- Online ----
        Section(Tr("Online"));
        Row(Tr("Check online at start"), Tr("Item list updates from GitHub and the newest versions of your Nexus mods (only their Nexus mod numbers are sent)."),
            Switch(settings.OnlineRules == true, on => onlineItem.Checked = on));
        var rulesDesc = Row(Tr("Item list updates"), "", Btn(Tr("Check now"), () => _ = CheckRules(true)), Btn(Tr("Load file..."), LoadRulesFile));
        refresh.Add(() => rulesDesc.Text = Tf("Item list updates in use: version {0} ({1})", Rules.Current.Version, RulesSource()));
        foreach (var r in refresh) r();

        // ---- the scrolling page, the section list with the search box, the bottom bar ----
        var page = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Ui.Window, Padding = new Padding(0, 0, 0, 16) };
        page.Controls.Add(table);
        var nav = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 190, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Ui.Panel, Padding = new Padding(10, 14, 10, 10) };
        var search = new TextBox { Width = 168, PlaceholderText = Tr("Search settings"), Margin = new Padding(0, 0, 0, 12) };
        nav.Controls.Add(search);
        foreach (var s in sections)
        {
            var b = new Button { Text = s.Name, Width = 168, Height = 32, FlatStyle = FlatStyle.Flat, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 0, 2), UseMnemonic = false, BackColor = Ui.Panel };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (_, _) => { if (s.Head.Visible) page.AutoScrollPosition = new Point(0, s.Head.Top + table.Top - page.AutoScrollPosition.Y - Ui.S(4)); };
            nav.Controls.Add(b);
        }
        // the search hides rows (and whole sections) whose words don't match
        search.TextChanged += (_, _) =>
        {
            var words = search.Text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            table.SuspendLayout();
            foreach (var s in sections)
            {
                bool any = false;
                foreach (var (cells, w) in s.Rows)
                {
                    bool show = words.All(w.Contains);
                    foreach (var c in cells) c.Visible = show;
                    any |= show;
                }
                s.Head.Visible = any;
            }
            table.ResumeLayout();
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Panel, Padding = new Padding(12, 10, 12, 10) };
        var close = new Button { Text = Tr("Close"), DialogResult = DialogResult.Cancel, Width = 100, Dock = DockStyle.Right };
        // the filling label first: docking goes from the last added, so the button gets its place before the label fills the rest
        bottom.Controls.Add(new Label { Text = Tr("Changes apply at once."), Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.Muted });
        bottom.Controls.Add(close);
        f.Controls.Add(page);
        f.Controls.Add(nav);
        f.Controls.Add(bottom);
        f.CancelButton = close;
        f.Shown += (_, _) => { search.Focus(); Ui.ScrollBars(page); if (find != null) search.Text = find; };
        f.ShowDialog(this);
        bold.Dispose();
        big.Dispose();
    }
}
