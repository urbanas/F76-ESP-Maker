using static ItemFinder.Loc;
using System.Diagnostics;

namespace ItemFinder;

/// <summary>Options - Mod manager: every mod archive in the game's Data folder and the ini's load order
/// (sResourceArchive2List). Tick = listed (the game loads it), untick = stays in Data but isn't loaded.
/// Order: top loads first, lower wins when two mods have the same file. Nothing is written until Save.</summary>
sealed class ModManager : Form
{
    sealed class Mod
    {
        public string Name = "";
        public bool On, Missing, Link, Own;
        /// <summary>A Vortex mod that is off in Vortex (so not in Data): ticking turns it on in Vortex, whose next deploy
        /// puts it in the game. Also Missing (no file to read).</summary>
        public bool VortexOff;
        /// <summary>Missing from Data but a file with this name sits in a subfolder of Data (the game doesn't load it there).</summary>
        public string? FoundAt;
        /// <summary>A link: the file it points at (Target), and whether that file is gone (the link is broken).</summary>
        public string? Target;
        public bool Broken;
        public long Size;
        public DateTime Changed;
        public HashSet<string>? Files;
        /// <summary>Has a Pip-Boy map picture (IsMap; set in Fill): a map icon before the name.</summary>
        public bool Map;
    }

    readonly GameData game;
    readonly Action<string> log;
    readonly List<Mod> mods = new();
    readonly ListView list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false,
        MultiSelect = true, AllowDrop = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, ShowItemToolTips = true,
    };
    readonly Label note = new() { Dock = DockStyle.Fill, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button save = new() { Text = Tr("Save"), AutoSize = true, Height = 34, Enabled = false };
    /// <summary>Buttons that work on the picked mods (off while none is picked).</summary>
    readonly List<Control> forPicked = new();
    Button nexusPage = null!;
    /// <summary>Over the list: mods that are links into a folder a mod manager left behind (Vortex uninstalled).</summary>
    readonly Panel banner = new() { Dock = DockStyle.Top, Height = 46, Visible = false, Padding = new Padding(12, 6, 12, 6) };
    readonly LinkLabel bannerText = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    /// <summary>Vortex is installed and manages the game: its links are Vortex mods (else they are leftovers).</summary>
    readonly bool vortexHere = Vortex.ManagesGame;
    bool loading, dirty, shown, filesRead;
    /// <summary>The Nexus update check's state for the note under the list (null = show the result).</summary>
    string? nexusNote;
    /// <summary>Vortex's mods (read while it was closed): ticks / deletes of Vortex mods are done in Vortex too,
    /// or its next deploy would undo them.</summary>
    (string Profile, List<Vortex.Mod> Mods)? vortex;
    /// <summary>The list as the ini has it (what "nothing changed" means).</summary>
    List<string> original = new();
    /// <summary>The list was saved (the main window refreshes its install state).</summary>
    public bool Saved { get; private set; }

    /// <summary>xScal (in the game folder) and its plugins (Data\XSCAL\Plugins) are rows of the same list but not of
    /// <see cref="mods"/>: they aren't .ba2, so they have no tick or place in the load order - only their version, Nexus
    /// state and Delete. A plugin that came with a .ba2 shows under that mod; xScal and the other plugins in a section
    /// at the bottom, under a header row.</summary>
    string? xVersion;
    List<Xscal.Plugin> xPlugins = new();
    /// <summary>The game folder has a dxgi.dll that isn't xScal's.</summary>
    bool xOther;
    /// <summary>The xScal section's header row (its Tag).</summary>
    static readonly object XHeader = new();
    Button deleteButton = null!;
    /// <summary>A row for xScal itself (Plugin null) or one plugin.</summary>
    sealed record XRow(Xscal.Plugin? Plugin)
    {
        /// <summary>Its ModUpdates key (a plugin that came with a .ba2: that mod's).</summary>
        public string Key => Plugin?.Source ?? Xscal.Key;
        public string Id => Plugin?.Rel ?? Xscal.Key;
    }
    /// <summary>The xScal list's ModUpdates keys (xScal, plugins without a .ba2), as ReadX found them.</summary>
    List<string> xkeys = new();

    readonly Settings settings;

    public ModManager(GameData game, Font font, Action<string> log, Settings settings)
    {
        this.game = game;
        this.settings = settings;
        this.log = log;
        Text = Tr("ESP Maker - mod manager");
        Font = font;
        ShowIcon = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(940, 600);
        MinimumSize = new Size(640, 400);

        var head = new Label
        {
            Dock = DockStyle.Top, Height = 48, ForeColor = Color.DimGray,
            Text = Tf("Mods in {0}, as listed in {1}. Ticked = the game loads it; unticked stays in Data but is off.\n", game.DataFolder, game.IniName) +
                   Tr("Top loads first - when two mods change the same file, the LOWER one wins. Drag rows, or Ctrl+Up / Ctrl+Down.") + " " +
                   Tr("Ctrl / Shift + click picks several; right-click for more."),
        };
        list.Columns.Add("#", Ui.S(54)); // the tick box and up to 3 digits
        list.Columns.Add(Tr("Mod"), Ui.S(290));
        list.Columns.Add(Tr("Size"), Ui.S(80), HorizontalAlignment.Right);
        list.Columns.Add(Tr("Changed"), Ui.S(100));
        list.Columns.Add(Tr("Version"), Ui.S(120));
        list.Columns.Add(Tr("Shares files with"), Ui.S(380));
        // rows drawn here: Windows paints a picked row's text in its own highlight colour, which hid the row's
        // meaning (orange = update on Nexus, violet = the same for a mod that is off, grey = off, red = missing); a soft highlight keeps those colours
        list.OwnerDraw = true;
        list.DrawColumnHeader += (_, e) => e.DrawDefault = true;
        list.DrawItem += (_, _) => { };
        list.DrawSubItem += (_, e) =>
        {
            if (e.Item == null || e.SubItem == null) { e.DrawDefault = true; return; }
            var g = e.Graphics;
            if (e.Item.Tag == XHeader)
            {
                // the xScal section's header: one band across the row, title + what the section is
                if (e.ColumnIndex != 0) return;
                var band = e.Item.Bounds;
                using (var bg = new SolidBrush(Ui.Dark ? Color.FromArgb(40, 45, 43) : Color.FromArgb(230, 234, 231))) g.FillRectangle(bg, band);
                using (var line = new Pen(Ui.Dark ? Color.FromArgb(62, 68, 65) : Color.FromArgb(200, 205, 201))) g.DrawLine(line, band.Left, band.Top, band.Right, band.Top);
                using var bold = new Font(list.Font, FontStyle.Bold);
                var title = Tr("xScal and its plugins");
                int x = band.Left + Ui.S(8);
                TextRenderer.DrawText(g, title, bold, new Rectangle(x, band.Top, band.Width, band.Height), list.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                x += TextRenderer.MeasureText(g, title, bold, Size.Empty, TextFormatFlags.NoPrefix).Width + Ui.S(10);
                TextRenderer.DrawText(g, Tr("xScal itself and plugins that came without a .ba2 - no tick, no load order"), list.Font,
                    Rectangle.FromLTRB(x, band.Top, band.Right - Ui.S(6), band.Bottom), Ui.ToTheme(Color.Gray), TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                return;
            }
            var back = e.Item.Selected
                ? list.Focused ? (Ui.Dark ? Color.FromArgb(38, 79, 120) : Color.FromArgb(204, 232, 255)) : Ui.Sel
                : list.BackColor;
            var fore = e.Item.ForeColor;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            var cell = e.Bounds;
            int left = cell.Left + Ui.S(6);
            if (e.ColumnIndex == 0)
            {
                // the first cell: the tick box, then the number
                var row = e.Item.Bounds;
                cell = new Rectangle(row.Left, row.Top, list.Columns[0].Width, row.Height);
                using (var bg = new SolidBrush(back)) g.FillRectangle(bg, cell);
                if (e.Item.Tag is not Mod) return; // xScal rows: no tick, no number
                var state = e.Item.Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
                var box = CheckBoxRenderer.GetGlyphSize(g, state);
                var label = e.Item.GetBounds(ItemBoundsPortion.Label);
                CheckBoxRenderer.DrawCheckBox(g, new Point(cell.Left + Math.Max(2, (label.Left - cell.Left - box.Width) / 2), row.Top + (row.Height - box.Height) / 2), state);
                left = label.Left;
                flags &= ~TextFormatFlags.EndEllipsis; // a number: never "1..."
            }
            else using (var bg = new SolidBrush(back)) g.FillRectangle(bg, cell);
            if (e.ColumnIndex == 1 && e.Item.Tag is Mod { Map: true })
            {
                int s = Math.Min(Ui.S(16), cell.Height - 4);
                MapIcon(g, new Rectangle(left, cell.Top + (cell.Height - s) / 2, s, s));
                left += s + Ui.S(6);
            }
            if (list.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right) flags |= TextFormatFlags.Right;
            TextRenderer.DrawText(g, e.SubItem.Text, list.Font, Rectangle.FromLTRB(left, cell.Top, cell.Right - Ui.S(6), cell.Bottom), fore, flags);
        };
        // the picked rows' shade follows the focus (strong while the list has it)
        list.GotFocus += (_, _) => list.Invalidate();
        list.LostFocus += (_, _) => list.Invalidate();

        // one toolbar over the list (the old column of buttons down the side didn't fit the window): the common
        // actions as buttons, the rest under More and on the list's right-click menu; Delete on its own at the right
        var tips = new ToolTip();
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty };
        Button Tool(string text, string? tip, Action act, bool picked = false, int width = 0)
        {
            var b = new Button { Text = text, Height = 32, Margin = new Padding(0, 0, 6, 6) };
            if (width > 0) b.Width = width; else { b.AutoSize = true; b.Padding = new Padding(6, 0, 6, 0); }
            b.Click += (_, _) => act();
            if (tip != null) { tips.SetToolTip(b, tip); if (text == "") b.AccessibleName = tip; }
            if (picked) forPicked.Add(b);
            tools.Controls.Add(b);
            return b;
        }
        void Gap() => tools.Controls.Add(new Label { Width = 1, Height = 24, BackColor = Color.FromArgb(192, 197, 190), Margin = new Padding(6, 4, 12, 6) });
        Tool(Tr("Install mod..."), Tr("Install a downloaded mod (.zip / .7z / .rar / .ba2) - or drag it onto the list"), InstallPicked);
        Tool(Tr("Check for updates"), null, () => _ = CheckUpdates(true));
        Gap();
        Arrow(Tool("", Tr("▲  Up") + "  (Ctrl+Up)", () => Move(-1), true, 36), true, false);
        Arrow(Tool("", Tr("▼  Down") + "  (Ctrl+Down)", () => Move(1), true, 36), false, false);
        Arrow(Tool("", Tr("To the top") + "  (Ctrl+Home)", () => Move(-mods.Count), true, 36), true, true);
        Arrow(Tool("", Tr("To the bottom") + "  (Ctrl+End)", () => Move(mods.Count), true, 36), false, true);
        Gap();
        nexusPage = Tool(Tr("Nexus page"), Tr("Opens the mod's Files page on Nexus, where the update is"), OpenNexusPage);
        var more = Tool(Tr("More") + "  ▾", null, () => { });
        var moreMenu = new ContextMenuStrip();
        more.Click += (_, _) => { Menu(moreMenu, false); moreMenu.Show(more, new Point(0, more.Height)); };
        var delete = new Button { Text = Tr("Delete mod..."), AutoSize = true, Height = 32, Padding = new Padding(6, 0, 6, 0), Margin = new Padding(12, 0, 0, 6), ForeColor = Color.Firebrick, Anchor = AnchorStyles.Top | AnchorStyles.Right };
        delete.Click += (_, _) => Delete();
        tips.SetToolTip(delete, Tr("Delete") + "  (Del)");
        forPicked.Add(delete);
        deleteButton = delete;
        var toolbar = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 0, 0, 4) };
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.Controls.Add(tools, 0, 0);
        toolbar.Controls.Add(delete, 1, 0);

        // right-click on the list: everything that works on the picked mods
        var rowMenu = new ContextMenuStrip();
        list.ContextMenuStrip = rowMenu;
        rowMenu.Opening += (_, e) =>
        {
            if (Selection().Count == 0 && XSelected() != null) XMenu(rowMenu); else Menu(rowMenu, true);
            e.Cancel = rowMenu.Items.Count == 0;
        };
        list.SelectedIndexChanged += (_, _) => { if (!loading) UpdateButtons(); };
        // xScal rows have no tick; the section's header can't be picked
        list.ItemCheck += (_, e) => { if (!loading && list.Items[e.Index].Tag is not Mod) e.NewValue = e.CurrentValue; };
        list.ItemSelectionChanged += (_, e) => { if (e.IsSelected && e.Item?.Tag == XHeader) e.Item.Selected = false; };

        banner.BackColor = Ui.AccentSoft;
        bannerText.LinkClicked += (_, _) => MakeNormalFiles();
        banner.Controls.Add(bannerText);

        var cancel = new Button { Text = Tr("Cancel"), AutoSize = true, Height = 34, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        buttons.Controls.AddRange(new Control[] { cancel, save });
        cancel.Margin = new Padding(8, 0, 0, 0);
        save.Margin = Padding.Empty;
        // one bar under the list: the notes left, Save / Cancel right
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(16, 10, 16, 14) };
        bottom.Controls.Add(note);
        bottom.Controls.Add(buttons);
        save.Click += (_, _) => Save();
        CancelButton = cancel;

        var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 0) };
        page.Controls.Add(list);
        page.Controls.Add(banner);
        page.Controls.Add(toolbar);
        page.Controls.Add(head);
        Controls.Add(page);
        // the text over the list as tall as it needs (longer languages take three lines)
        void Fit()
        {
            static int Tall(Control c, int pad) => TextRenderer.MeasureText(c.Text, c.Font, new Size(Math.Max(100, c.Width - pad), 0), TextFormatFlags.WordBreak).Height;
            var h = Tall(head, 0) + 8;
            if (head.Height != h) head.Height = h;
            var b = Tall(bannerText, 0) + banner.Padding.Vertical + 2;
            if (banner.Height != b) banner.Height = b;
        }
        page.Resize += (_, _) => Fit();
        bannerText.TextChanged += (_, _) => Fit();
        Load += (_, _) => Fit();
        Controls.Add(bottom);

        list.ItemChecked += (_, e) =>
        {
            // the list also raises this for every row while it is first created (each queued a whole refill: ~1 s at opening)
            if (loading || !shown || e.Item.Tag is not Mod m || m.On == e.Item.Checked) return;
            // a tick on one of several picked mods: all of them follow
            var all = e.Item.Selected && list.SelectedItems.Count > 1 ? Selection() : new List<Mod> { m };
            foreach (var x in all) x.On = e.Item.Checked;
            Changed();
            var keep = Selection();
            BeginInvoke(() => Fill(keep)); // not while the list is in its own event
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode is Keys.Up or Keys.Down or Keys.Home or Keys.End)
                Move(e.KeyCode switch { Keys.Up => -1, Keys.Down => 1, Keys.Home => -mods.Count, _ => mods.Count });
            else if (e.Control && e.KeyCode == Keys.A)
            {
                loading = true;
                foreach (ListViewItem it in list.Items) it.Selected = true;
                loading = false;
                UpdateButtons();
            }
            else if (e.KeyCode == Keys.Delete && e.Modifiers == Keys.None) Delete();
            else if (e.KeyCode == Keys.Space && e.Modifiers == Keys.None && list.SelectedItems.Count > 1) SetOn(Selection(), !Selection().All(x => x.On));
            else return;
            e.Handled = true;
            e.SuppressKeyPress = true;
        };
        // drag rows onto another: they take that row's place (several picked rows move together, in their order)
        list.ItemDrag += (_, e) => { if (e.Item is ListViewItem { Tag: Mod } it) list.DoDragDrop(it, DragDropEffects.Move); };
        // ...or drop downloaded mods (.zip / .7z / .rar / .ba2) from Explorer: installs them
        list.DragOver += (_, e) => e.Effect =
            e.Data?.GetDataPresent(typeof(ListViewItem)) == true ? DragDropEffects.Move
            : e.Data?.GetData(DataFormats.FileDrop) is string[] fs && fs.Any(ModInstall.Supported) ? DragDropEffects.Copy
            : DragDropEffects.None;
        list.DragDrop += (_, e) =>
        {
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] dropped)
            {
                var paths = dropped.Where(ModInstall.Supported).ToArray();
                BeginInvoke(() => InstallFiles(paths)); // not inside Explorer's drag (it would hang until the dialogs close)
                return;
            }
            if (e.Data?.GetData(typeof(ListViewItem)) is not ListViewItem it || it.Tag is not Mod m) return;
            var at = list.PointToClient(new Point(e.X, e.Y));
            // a plugin row under a mod counts as that mod; the xScal section as the end of the list
            var target = list.GetItemAt(at.X, at.Y)?.Tag switch { Mod t => t, XRow { Plugin: { } p } when OwnerRow(p) is Mod o => o, _ => mods[^1] };
            var moving = it.Selected ? Selection() : new List<Mod> { m };
            if (moving.Contains(target)) return;
            bool down = mods.IndexOf(moving[0]) < mods.IndexOf(target);
            mods.RemoveAll(moving.Contains);
            mods.InsertRange(mods.IndexOf(target) + (down ? 1 : 0), moving);
            Fill(moving);
            Changed();
        };
        FormClosing += (_, e) =>
        {
            if (!dirty || DialogResult == DialogResult.OK) return;
            var r = Box(Tr("Save the changes to the mod list?"), Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) e.Cancel = true;
            else if (r == DialogResult.Yes && !Save()) e.Cancel = true;
        };
        Shown += async (_, _) =>
        {
            shown = true;
            var vortexRead = Vortex.ManagesGame && !Vortex.Running ? Task.Run(Vortex.ReadMods) : null;
            await Task.Run(ReadFiles);
            Fill(Selection());
            filesRead = true;
            if (vortexRead != null && (vortex = await vortexRead) is { } v && !IsDisposed)
            {
                // Vortex knows which Nexus file each of its mods is - for the files it put in Data (links) or that are
                // off in Vortex; a file copied in over a Vortex mod (e.g. a newer version) keeps its own record
                ModUpdates.RecordVortex(v.Mods, a => mods.FirstOrDefault(o => o.Name.Equals(a, StringComparison.OrdinalIgnoreCase)) is not { Missing: false, Link: false });
                // Vortex mods that are off: listed at the bottom so they can be ticked on from here
                foreach (var vm in v.Mods.Where(x => !x.Enabled))
                    foreach (var a in vm.Archives)
                    {
                        var row = mods.FirstOrDefault(o => o.Name.Equals(a, StringComparison.OrdinalIgnoreCase));
                        if (row == null) mods.Add(new Mod { Name = a, Missing = true, VortexOff = true });
                        else if (row.Missing) row.VortexOff = true;
                    }
                Fill(Selection());
            }
            // updates on Nexus: only when the user allows ESP Maker online (Options), at most every few hours
            if (!IsDisposed && settings.OnlineRules == true) await CheckUpdates(false);
        };

        LoadMods();
    }

    /// <summary>Listed mods in the ini's order, then the unlisted ones in Data by name.</summary>
    void LoadMods()
    {
        var listed = game.ReadArchiveList().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var n in listed) mods.Add(Info(n, true));
        foreach (var n in game.ModArchivesInData())
            if (!listed.Contains(n, StringComparer.OrdinalIgnoreCase)) mods.Add(Info(n, false));
        original = Current();
        ReadX();
        Fill((Mod?)null);
    }

    /// <summary>The picked xScal row (xScal itself or a plugin), when one is picked.</summary>
    XRow? XSelected() => list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<XRow>().FirstOrDefault();

    /// <summary>Reads xScal and its plugins again (Fill shows them: a plugin under the mod it came with, the rest in the
    /// xScal section at the bottom).</summary>
    void ReadX()
    {
        try
        {
            Xscal.Sync(game); // xScal updates itself: its record follows the file
            xVersion = Xscal.Installed(game);
            xPlugins = Xscal.Plugins(game);
            xOther = xVersion == null && File.Exists(Xscal.DllPath(game));
        }
        catch { }
        xkeys = (xVersion != null ? new List<string> { Xscal.Key } : new()).Concat(xPlugins.Where(p => p.Owner == null && !p.Replaced).Select(p => p.Rel)).ToList();
    }

    /// <summary>A plugin's mod row, when it came with a .ba2 that is in the list (else it sits in the xScal section).</summary>
    Mod? OwnerRow(Xscal.Plugin p) => p.Owner == null ? null : mods.FirstOrDefault(m => !m.Missing && m.Name.Equals(p.Owner, StringComparison.OrdinalIgnoreCase));

    /// <summary>The Version column: the installed version, "a  →  b" for an update, "linked" before the first check.</summary>
    static string VersionText(ModUpdates.Status? up) =>
        up == null ? "" : up.State == ModUpdates.State.Update ? $"{up.InstalledVersion ?? "?"}  →  {up.NewVersion ?? "?"}" : up.InstalledVersion ?? Tr("linked");

    /// <summary>An xScal row's Nexus mod (xScal: always 4183; a plugin: its own or its mod's record), 0 = none.</summary>
    static int XNexusId(XRow? r) => r == null ? 0 : r.Plugin == null ? Xscal.NexusId : ModUpdates.SourceOf(r.Key)?.ModId ?? 0;

    /// <summary>The right-click menu for a picked xScal row.</summary>
    void XMenu(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        if (XSelected() is not XRow r) return;
        bool here = r.Plugin != null || Xscal.Installed(game) != null;
        int nexus = XNexusId(r);
        menu.Items.Add(new ToolStripMenuItem(Tr("Nexus page"), null, (_, _) => OpenNexus(new[] { nexus })) { Enabled = nexus > 0 });
        if (r.Plugin is { Owner: null } p) menu.Items.Add(new ToolStripMenuItem(Tr("Link to Nexus..."), null, (_, _) => _ = LinkKeys(p.Name, new List<string> { p.Rel })));
        menu.Items.Add(new ToolStripSeparator());
        var path = r.Plugin == null ? Xscal.DllPath(game) : Path.Combine(game.DataFolder, r.Plugin.Rel);
        menu.Items.Add(new ToolStripMenuItem(Tr("Show in folder"), null, (_, _) => { try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { } }) { Enabled = File.Exists(path) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Tr("Delete mod..."), null, (_, _) => XDelete()) { ShortcutKeyDisplayString = "Del", ForeColor = Ui.ToTheme(Color.Firebrick), Enabled = here });
    }

    /// <summary>Deletes xScal (its dxgi.dll; a dxgi.dll it replaced comes back) or one plugin (its .dll, .sig and the files
    /// its download brought), after asking.</summary>
    void XDelete()
    {
        if (XSelected() is not XRow r) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        var path = r.Plugin == null ? Xscal.DllPath(game) : Path.Combine(game.DataFolder, r.Plugin.Rel);
        if (!File.Exists(path)) return;
        if (vortexHere && Vortex.IsLink(path))
        {
            Box(Tr("\n\nThis is a Vortex mod: deleting removes only Vortex's link, and Vortex puts it back when it deploys. To get rid of it, remove it in Vortex instead.").Trim(), Tr("Delete mod"));
            return;
        }
        try
        {
            if (r.Plugin == null)
            {
                if (Xscal.Installed(game) is not string v) return;
                var ask = Tf("Delete xScal {0} ({1} in the game folder)?\n\nIts plugins don't load until xScal is installed again. Your {2} and the Data\\XSCAL folder stay.", v, Xscal.Dll, Xscal.Ini);
                if (File.Exists(Path.Combine(game.GameFolder, Xscal.Backup))) ask += "\n\n" + Tf("The {0} that was there before xScal is put back.", Xscal.Dll);
                if (Box(ask, Tr("Delete mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Xscal.RemoveCore(game, log);
            }
            else
            {
                var p = r.Plugin;
                if (p.Owner != null)
                {
                    Box(Tf("{0} came with {1}. Delete {1} in the mod list - the plugin goes with it.", p.Name, p.Owner), Tr("Delete mod"));
                    return;
                }
                var keep = mods.Select(m => m.Name).Concat(Xscal.Plugins(game).Where(o => o.Rel != p.Rel).Select(o => o.Rel)).ToList();
                var also = ModUpdates.LooseOf(p.Rel, keep).Where(f => !f.Equals(p.Rel, StringComparison.OrdinalIgnoreCase) && !f.Equals(p.Rel + ".sig", StringComparison.OrdinalIgnoreCase)).ToList();
                var ask = Tf("Delete the xScal plugin {0} from Data\\{1} for good?\n\nThis can't be undone.", p.Name, Xscal.PluginDir) + ModInstall.LooseNote(also);
                if (Box(ask, Tr("Delete mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Xscal.RemovePlugin(game, p, keep, log);
            }
            Saved = true;
        }
        catch (Exception ex)
        {
            log(Tr("Delete failed: ") + ex.Message);
            Box(Tr("Delete failed: ") + ex.Message, Text);
        }
        ReadX();
        Fill(Selection());
    }

    Mod Info(string name, bool on)
    {
        var m = new Mod { Name = name, On = on };
        var fi = new FileInfo(Path.Combine(game.DataFolder, name));
        if (!fi.Exists) { m.Missing = true; return m; }
        m.Link = fi.Attributes.HasFlag(FileAttributes.ReparsePoint); // Vortex deploys with links
        // a link: the size and date of the real file it points at
        FileInfo real = fi;
        if (m.Link)
        {
            try { real = fi.ResolveLinkTarget(true) as FileInfo ?? fi; } catch { }
            m.Target = real != fi ? real.FullName : fi.LinkTarget;
            m.Broken = real != fi && !real.Exists;
        }
        if (!real.Exists) real = fi;
        m.Size = real.Length;
        m.Changed = real.LastWriteTime;
        return m;
    }

    /// <summary>Background: each archive's file list (for "Shares files with") and whether ESP Maker built it.</summary>
    void ReadFiles()
    {
        FindInSubfolders();
        foreach (var m in mods.ToList())
        {
            if (m.Missing) continue;
            try
            {
                var a = Ba2Archive.Open(Path.Combine(game.DataFolder, m.Name));
                m.Files = a.Entries.Select(e => e.Name).ToHashSet();
                m.Own = GameData.IsOwn(a);
            }
            catch { m.Files = new(); }
        }
        // which mods share files, once, here off the window's thread (comparing every pair's lists took seconds)
        var read = mods.Where(m => m.Files != null && !m.Missing).ToList();
        var owners = new Dictionary<string, List<Mod>>();
        foreach (var m in read)
            foreach (var f in m.Files!)
                if (owners.TryGetValue(f, out var l)) l.Add(m); else owners[f] = new List<Mod> { m };
        var counts = new Dictionary<(Mod, Mod), int>();
        foreach (var l in owners.Values)
            if (l.Count > 1)
                foreach (var a in l)
                    foreach (var b in l)
                        if (a != b) counts[(a, b)] = counts.GetValueOrDefault((a, b)) + 1;
        shared = new(counts, read.ToHashSet()); // one swap: the window may be showing the list meanwhile
    }

    sealed record Overlaps(Dictionary<(Mod, Mod), int> Counts, HashSet<Mod> Indexed);
    Overlaps shared = new(new(), new());

    /// <summary>Files two mods both have (counted in ReadFiles; a mod read later is compared here, once).</summary>
    int Same(Mod a, Mod b)
    {
        var (counts, indexed) = shared;
        if (counts.TryGetValue((a, b), out var n)) return n;
        if (indexed.Contains(a) && indexed.Contains(b)) return 0;
        n = a.Files!.Count(b.Files!.Contains);
        counts[(a, b)] = n;
        return n;
    }

    /// <summary>Missing mods: look for a file with the same name anywhere under Data (e.g. a mod manager
    /// deployed it into Data\SomeMod\, where the game never loads it).</summary>
    void FindInSubfolders()
    {
        var missing = mods.Where(m => m.Missing).ToList();
        if (missing.Count == 0) return;
        try
        {
            var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
            var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.EnumerateFiles(game.DataFolder, "*.ba2", opt))
                if (!string.Equals(Path.GetDirectoryName(f), Path.TrimEndingDirectorySeparator(game.DataFolder), StringComparison.OrdinalIgnoreCase))
                    found.TryAdd(Path.GetFileName(f), f);
            foreach (var m in missing)
                if (found.TryGetValue(m.Name, out var at)) m.FoundAt = at;
        }
        catch { }
    }

    /// <summary>Moves the picked mods' files from their subfolders straight into Data, where the game loads them.</summary>
    void MoveToData()
    {
        var picked = Selection().Where(m => m.FoundAt != null).ToList();
        if (picked.Count == 0) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        var moved = new List<Mod>();
        foreach (var m in picked)
            try
            {
                var from = m.FoundAt!;
                File.Move(from, Path.Combine(game.DataFolder, m.Name)); // a Vortex link moves as a link
                log(Tf("Moved {0} to Data (was in {1}).", m.Name, Path.GetRelativePath(game.DataFolder, Path.GetDirectoryName(from)!)));
                var fresh = Info(m.Name, m.On);
                try
                {
                    var a = Ba2Archive.Open(Path.Combine(game.DataFolder, m.Name));
                    fresh.Files = a.Entries.Select(e => e.Name).ToHashSet();
                    fresh.Own = GameData.IsOwn(a);
                }
                catch { fresh.Files = new(); }
                mods[mods.IndexOf(m)] = fresh;
                moved.Add(fresh);
                Saved = true;
            }
            catch (Exception ex)
            {
                log(Tr("Move failed: ") + ex.Message);
                Box(Tr("Move failed: ") + ex.Message, Text);
                break;
            }
        if (moved.Count > 0) Fill(moved);
    }

    void InstallPicked()
    {
        using var dlg = new OpenFileDialog { Title = Tr("Install mod"), Filter = ModInstall.Filter, Multiselect = true };
        // the folder of the last pick; the first time Windows' Downloads
        var start = settings.ModDownloads is string last && Directory.Exists(last) ? last
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        settings.ModDownloads = Path.GetDirectoryName(dlg.FileNames[0]);
        settings.Save();
        InstallFiles(dlg.FileNames);
    }

    /// <summary>Installs downloaded mods into Data and ticks them at the bottom of the list (they win over the others);
    /// the ini is written on Save as usual.</summary>
    void InstallFiles(string[] paths)
    {
        if (paths.Length == 0) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        if (Vortex.ManagesGame)
        {
            var r = Box(Tr("Vortex manages your mods, and when it deploys it removes mods copied in by hand from the game's mod list.\n\nInstall through Vortex?\n\nYes = Vortex installs it (recommended)\nNo = ESP Maker copies it into Data"),
                Tr("Install mod"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, settings.UseVortex ? MessageBoxDefaultButton.Button1 : MessageBoxDefaultButton.Button2);
            if (r == DialogResult.Cancel) return;
            if ((r == DialogResult.Yes) != settings.UseVortex) { settings.UseVortex = r == DialogResult.Yes; settings.Save(); }
            if (r == DialogResult.Yes)
            {
                UseWaitCursor = true;
                bool ready = Vortex.ReadyForInstall(this, log); // Vortex on Fallout 76, not another game
                UseWaitCursor = false;
                if (!ready) return;
                foreach (var p in paths)
                    try { Vortex.Install(ModInstall.IsBa2(p) ? Vortex.Pack(new[] { p }, Path.GetFileNameWithoutExtension(p)) : p, log); }
                    catch (Exception ex) { log(Tf("Installing {0} failed: {1}", Path.GetFileName(p), ex.Message)); Box(Tf("Installing {0} failed: {1}", Path.GetFileName(p), ex.Message), Text); }
                Box(Tr("Finish the install in Vortex. Vortex puts the mod in the game and keeps it in the mod list."), Tr("Install mod"));
                return;
            }
        }
        Mod? last = null;
        foreach (var p in paths)
        {
            List<string> names;
            try
            {
                UseWaitCursor = true;
                names = ModInstall.Install(this, game, p, log);
            }
            catch (Exception ex)
            {
                log(Tf("Installing {0} failed: {1}", Path.GetFileName(p), ex.Message));
                Box(Tf("Installing {0} failed: {1}", Path.GetFileName(p), ex.Message), Text);
                continue;
            }
            finally { UseWaitCursor = false; }
            foreach (var n in names)
            {
                // a replaced mod (an update) keeps its place and tick; a new one goes to the bottom, ticked (it wins over the others)
                var old = mods.FindIndex(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
                var m = Info(n, old < 0 || mods[old].Missing || mods[old].On);
                try
                {
                    var a = Ba2Archive.Open(Path.Combine(game.DataFolder, n));
                    m.Files = a.Entries.Select(e => e.Name).ToHashSet();
                    m.Own = GameData.IsOwn(a);
                }
                catch { m.Files = new(); }
                if (old >= 0) mods[old] = m; else mods.Add(m);
                last = m;
            }
        }
        ReadX(); // xScal and its plugins aren't .ba2: not in what Install returns
        if (last == null)
        {
            Fill(Selection());
            if (settings.OnlineRules == true) _ = CheckUpdates(false);
            return;
        }
        Saved = true;
        Fill(last);
        Changed();
        if (settings.OnlineRules == true) _ = CheckUpdates(false); // a newly linked mod is read from Nexus
    }

    /// <summary>A message box over this window (the self-test answers it instead).</summary>
    DialogResult Box(string text, string caption, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1)
    {
#if DEVTOOLS
        if (TestAnswer != null) { TestTold.Add(text); return TestAnswer(text, buttons); }
#endif
        return MessageBox.Show(this, text, caption, buttons, icon, def);
    }

#if DEVTOOLS
    /// <summary>Dev (--modmanagertest): answers the message boxes; every text shown is kept in TestTold.</summary>
    internal static Func<string, MessageBoxButtons, DialogResult>? TestAnswer;
    internal static readonly List<string> TestTold = new();

    /// <summary>--modmanagertest &lt;empty sandbox folder&gt; &lt;log&gt;: opens the mod manager on a made-up game folder and ini
    /// (never the real ones, Vortex treated as absent) and drives it: list, overlaps, tick, move, menus, subfolder move,
    /// delete (one, several, No, loose files), Nexus update column, install from a download (new and update), leftover
    /// links, Save. Last line "ALL PASSED".</summary>
    internal static int RunTest(string sandbox, string logPath)
    {
        var lines = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { lines.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        var quiet = new Action<string>(_ => { });
        Func<string, bool> yes = _ => true; // the answer to the next questions (true = Yes / OK / Install)
        TestAnswer = (t, b) => b switch
        {
            MessageBoxButtons.OK => DialogResult.OK,
            MessageBoxButtons.OKCancel => yes(t) ? DialogResult.OK : DialogResult.Cancel,
            MessageBoxButtons.AbortRetryIgnore => yes(t) ? DialogResult.Ignore : DialogResult.Abort,
            _ => yes(t) ? DialogResult.Yes : DialogResult.No,
        };
        Vortex.TestManages = false;
        ModInstall.TestAnswer = t => yes(t);
        ModManager? mm = null;
        string[] testBa2 = { "A.ba2", "B.ba2", "C.ba2", "D.ba2", "E.ba2", "Mine.ba2", "Lost.ba2", "NewMod.ba2", "Linked.ba2", "VOff.ba2" };
        try
        {
            if (GameData.GameRunning) throw new Exception("Fallout 76 is running - close it (the mod manager refuses to change mods while it runs)");
            var folder = Path.Combine(sandbox, "game");
            var data = Directory.CreateDirectory(Path.Combine(folder, "Data")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "Fallout76.exe"), Array.Empty<byte>());
            var ini = GameData.TestIni = Path.Combine(sandbox, "ini", "Fallout76Custom.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
            File.WriteAllText(ini, "[Archive]\r\nsResourceArchive2List=B.ba2,A.ba2,Gone.ba2,Lost.ba2\r\n");
            byte[] Bytes(string s) => System.Text.Encoding.ASCII.GetBytes(s);
            void Ba2(string at, params string[] files) => Ba2Writer.WriteGeneral(at, files.Select(f => (f, Bytes(f))).ToList());
            Ba2(Path.Combine(data, "A.ba2"), @"meshes\a.nif", @"meshes\shared.nif");
            Ba2(Path.Combine(data, "B.ba2"), @"meshes\b.nif", @"meshes\shared.nif");
            Ba2(Path.Combine(data, "C.ba2"), @"meshes\c.nif");
            Ba2(Path.Combine(data, "D.ba2"), @"meshes\d.nif");
            Ba2(Path.Combine(data, "E.ba2"), @"meshes\e.nif");
            Ba2(Path.Combine(data, "Mine.ba2"), @"materials\itemfinder\m.bgem");
            Ba2(Path.Combine(Directory.CreateDirectory(Path.Combine(data, "Sub")).FullName, "Lost.ba2"), @"meshes\lost.nif");
            File.WriteAllText(Path.Combine(data, "e.ini"), "e settings");
            ModUpdates.RecordLoose(new[] { "E.ba2" }, new[] { "e.ini" });
            var g = GameData.Load(folder, new List<string>(), quiet);

            mm = new ModManager(g, Control.DefaultFont, quiet, new Settings()) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
            mm.Show();
            var until = DateTime.Now.AddSeconds(20);
            while (!mm.filesRead && DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(20); }
            Check(mm.filesRead, "opens and reads the mods' files");
            var list = mm.list;
            string Names() => string.Join(",", mm.mods.Select(m => m.Name));
            ListViewItem Row(string name) => list.Items.Cast<ListViewItem>().First(i => i.Tag is Mod m && m.Name == name);
            string Cell(string name, int col) => Row(name).SubItems[col].Text;
            Mod M(string name) => mm.mods.First(m => m.Name == name);
            void Pick(params string[] names)
            {
                foreach (ListViewItem i in list.Items) i.Selected = i.Tag is Mod m && names.Contains(m.Name);
                mm.UpdateButtons();
            }
            string Ini() => File.ReadAllLines(ini).First(l => l.StartsWith("sResourceArchive2List"));

            lines.Add("the list");
            Check(Names() == "B.ba2,A.ba2,Gone.ba2,Lost.ba2,C.ba2,D.ba2,E.ba2,Mine.ba2", "ini order first, then the rest of Data by name: " + Names());
            Check(Cell("B.ba2", 0) == "1" && Cell("A.ba2", 0) == "2" && Cell("C.ba2", 0) == "" && Row("B.ba2").Checked && !Row("C.ba2").Checked, "numbers and ticks follow the ini");
            Check(Cell("Gone.ba2", 5).Contains("not found"), "a listed mod missing from Data says so");
            Check(Cell("Lost.ba2", 5).Contains(@"Data\Sub"), "a missing mod found in a subfolder says where");
            Check(Cell("A.ba2", 5).Contains(Tf("wins over {0}", "B.ba2 (1)")) && Cell("B.ba2", 5).Contains(Tf("loses to {0}", "A.ba2 (1)")), "shared files: the lower mod wins");
            Check(Cell("Mine.ba2", 1).Contains("(ESP Maker)"), "a mod ESP Maker built is marked");
            Check(IsMap(new[] { WorldSpots.MapTexture }) && IsMap(new[] { UniMap.TexturePath("X") }) && !IsMap(new[] { @"meshes\a.nif" }) && !M("A.ba2").Map,
                "a map mod (Pip-Boy map texture) is marked, others not");
            Check(!mm.save.Enabled, "nothing changed: Save off");

            lines.Add("pick, tick, move");
            Pick();
            Check(mm.forPicked.All(c => !c.Enabled), "nothing picked: the buttons for picked mods are off");
            Pick("A.ba2");
            Check(mm.forPicked.All(c => c.Enabled), "a mod picked: they are on");
            var menu = mm.DevMenu();
            Check(menu.Contains("[right-click]") && menu.Split('\n').Count(l => l.StartsWith("  ") && !l.StartsWith("  (") && !l.Contains("---")) >= 3, "right-click menu has actions for the pick");
            mm.SetOn(new List<Mod> { M("C.ba2") }, true);
            Check(mm.save.Enabled && mm.Current().Last() == "C.ba2" && Cell("C.ba2", 0) != "", "tick: listed, numbered, Save on");
            mm.SetOn(new List<Mod> { M("C.ba2") }, false);
            Check(!mm.save.Enabled, "untick again: back to unchanged, Save off");
            Pick("A.ba2");
            mm.Move(-1);
            Check(Names().StartsWith("A.ba2,B.ba2") && mm.save.Enabled, "move up one");
            mm.Move(-1);
            Check(Names().StartsWith("A.ba2,B.ba2"), "already on top: stays");
            Pick("D.ba2", "E.ba2");
            mm.Move(-mm.mods.Count);
            Check(Names().StartsWith("D.ba2,E.ba2,A.ba2"), "two picked to the top: they move as a block, in order");
            mm.SetOn(mm.Selection(), true);
            Check(M("D.ba2").On && M("E.ba2").On && Cell("D.ba2", 0) == "1", "several picked: ticked together");
            Check(list.SelectedItems.Count == 2, "the pick stays after a refresh");

            lines.Add("subfolder, delete");
            Pick("Lost.ba2");
            mm.MoveToData();
            Check(File.Exists(Path.Combine(data, "Lost.ba2")) && !File.Exists(Path.Combine(data, "Sub", "Lost.ba2")) && !M("Lost.ba2").Missing, "Move to Data: the file moves, the row is no longer missing");
            Pick("Gone.ba2");
            mm.Delete();
            Check(!Names().Contains("Gone.ba2") && !Ini().Contains("Gone.ba2"), "delete a missing mod: out of the list and the ini");
            yes = _ => false;
            Pick("C.ba2");
            mm.Delete();
            Check(File.Exists(Path.Combine(data, "C.ba2")) && Names().Contains("C.ba2"), "delete answered No: nothing changes");
            yes = _ => true;
            int told = TestTold.Count;
            Pick("D.ba2", "E.ba2");
            mm.Delete();
            Check(!File.Exists(Path.Combine(data, "D.ba2")) && !File.Exists(Path.Combine(data, "E.ba2")) && !Names().Contains("D.ba2") && !Names().Contains("E.ba2"), "delete two: files and rows gone");
            Check(TestTold.Skip(told).Any(t => t.Contains("D.ba2") && t.Contains("E.ba2") && t.Contains("e.ini")), "one question names both and the loose file");
            Check(!File.Exists(Path.Combine(data, "e.ini")), "the mod's loose file deleted with it");

            lines.Add("updates on Nexus");
            const int id = 990002;
            ModUpdates.RecordDownload($"A mod {id} 1.0 2026-01-01T00-00Z abcDEF123.zip", new[] { "A.ba2" }, quiet);
            long t1 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            ModUpdates.PutForTest(new ModUpdates.NexusMod
            {
                ModId = id, Name = "A mod", Version = "2.0", Files = new()
                {
                    new() { FileId = 1, Name = "A mod", Version = "1.0", Category = "OLD_VERSION", Date = t1 + 10 },
                    new() { FileId = 2, Name = "A mod", Version = "2.0", Category = "MAIN", Date = t1 + 86400 },
                },
            });
            mm.Fill(mm.Selection());
            Check(Cell("A.ba2", 4).Contains("1.0") && Cell("A.ba2", 4).Contains("2.0") && Row("A.ba2").ToolTipText.Contains("2.0"), "Version column shows the installed and the newer version: " + Cell("A.ba2", 4));
            Check(mm.Updates().Count == 1 && Row("A.ba2").ForeColor == Ui.Accent, "counted as an update (badge), row in the update colour");
            var modA = mm.mods.First(m => m.Name == "A.ba2");
            bool wasOn = modA.On;
            modA.On = false;
            mm.Fill(mm.Selection());
            Check(mm.Updates().Count == 1 && Row("A.ba2").ForeColor == Ui.AccentOff, "turned off: still counted, row in the turned-off update colour");
            modA.On = wasOn;
            mm.Fill(mm.Selection());
            Pick("A.ba2");
            Check(mm.nexusPage.Enabled, "Nexus page on for a linked mod");
            Pick("B.ba2");
            Check(!mm.nexusPage.Enabled, "...off for one that isn't");

            lines.Add("install from a download");
            var dl = Directory.CreateDirectory(Path.Combine(sandbox, "dl")).FullName;
            string Zip(string name, string ba2Text)
            {
                var b = Path.Combine(dl, "NewMod.ba2");
                Ba2(b, @"meshes\" + ba2Text + ".nif");
                var z = Path.Combine(dl, name);
                using (var arc = System.IO.Compression.ZipFile.Open(z, System.IO.Compression.ZipArchiveMode.Create)) System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(arc, b, "NewMod.ba2");
                return z;
            }
            mm.InstallFiles(new[] { Zip("New Mod 990003 1.0 2026-01-02T00-00Z abcDEF124.zip", "v1") });
            Check(mm.mods[^1].Name == "NewMod.ba2" && mm.mods[^1].On && File.Exists(Path.Combine(data, "NewMod.ba2")), "a new mod goes in at the bottom, ticked");
            Pick("NewMod.ba2");
            mm.Move(-mm.mods.Count);
            told = TestTold.Count + ModInstall.TestTold.Count;
            mm.InstallFiles(new[] { Zip("New Mod 990003 1.1 2026-01-03T00-00Z abcDEF125.zip", "v2") });
            Check(mm.mods[0].Name == "NewMod.ba2" && mm.mods[0].On && mm.mods.Count(m => m.Name == "NewMod.ba2") == 1, "a newer version keeps its place and tick, one row");
            Check(Ba2Archive.Open(Path.Combine(data, "NewMod.ba2")).Entries.Any(e => e.Name.Contains("v2")) && TestTold.Count + ModInstall.TestTold.Count == told, "...replaced without asking");

            lines.Add("links");
            var target = Path.Combine(sandbox, "elsewhere", "Linked.ba2");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Ba2(target, @"meshes\linked.nif");
            bool linked;
            try { File.CreateSymbolicLink(Path.Combine(data, "Linked.ba2"), target); linked = true; } catch { linked = false; }
            if (!linked) lines.Add("  skip  links (Windows won't make a link here: needs Developer Mode or admin)");
            else
            {
                mm.mods.Add(mm.Info("Linked.ba2", false));
                mm.Fill(mm.Selection());
                Check(mm.banner.Visible && Cell("Linked.ba2", 1).Contains("(link)"), "a link left by an uninstalled mod manager: marked, banner shown");
            }

            lines.Add("save");
            var expect = string.Join(",", mm.Current());
            Check(mm.Save() && Ini() == "sResourceArchive2List=" + expect && File.Exists(ini + ".modmanager-backup"), "Save writes the ticked mods in order: " + Ini());
            Check(mm.IsDisposed || !mm.Visible, "Save closes the window");

            lines.Add("vortex (a stand-in for Vortex.exe)");
            // Vortex's saved state as its --get prints it; a mod id with a dot (escaped on --set); Vortex showing another game
            var state = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["settings.profiles.activeProfileId"] = "\"gk2\"",
                ["settings.profiles.lastActiveProfile.fallout76"] = "\"p76\"",
                ["persistent.mods.fallout76.VOff-1.2.attributes.ba2archives"] = "[\"VOff.ba2\"]",
                ["persistent.mods.fallout76.VOff-1.2.attributes.modId"] = "4242",
                ["persistent.mods.fallout76.VOff-1.2.attributes.fileId"] = "99",
                ["persistent.mods.fallout76.VOff-1.2.attributes.version"] = "\"1.2\"",
                ["persistent.mods.fallout76.VOff-1.2.attributes.uploadedTimestamp"] = "1700000000",
                ["persistent.profiles.p76.modState.VOff-1.2.enabled"] = "false",
            };
            var installed = new List<string>();
            static string Unesc(string k) => k.Replace("\\.", "\u0001").Replace("\\\\", "\\").Replace("\u0001", ".");
            Vortex.TestRun = args =>
            {
                lock (state)
                {
                    var outp = new List<string>();
                    for (int i = 0; i < args.Length; i++)
                        switch (args[i])
                        {
                            case "--get":
                                var pre = Unesc(args[++i]);
                                outp.AddRange(state.Where(kv => kv.Key == pre || kv.Key.StartsWith(pre + ".")).Select(kv => $"{kv.Key} = {kv.Value}"));
                                break;
                            case "--set":
                                var kvp = args[++i];
                                int eq = kvp.LastIndexOf('=');
                                state[Unesc(kvp[..eq])] = kvp[(eq + 1)..];
                                outp.Add("changed");
                                break;
                            case "--install-archive": installed.Add(args[++i]); break;
                            case "--game": i++; break;
                        }
                    return outp;
                }
            };
            Vortex.TestManages = true;
            Vortex.TestRunning = false;
            var mv = new ModManager(GameData.Load(folder, new List<string>(), quiet), Control.DefaultFont, quiet, new Settings { UseVortex = true })
                { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
            mm = mv;
            mv.Show();
            until = DateTime.Now.AddSeconds(20);
            while (!(mv.filesRead && mv.vortex != null && mv.mods.Any(m => m.Name == "VOff.ba2")) && DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(20); }
            list = mv.list; // the helpers above read the window in use
            Check(mv.mods.FirstOrDefault(m => m.Name == "VOff.ba2") is { VortexOff: true, Missing: true, On: false }, "a mod that is off in Vortex is listed at the bottom, off");
            Check(Cell("VOff.ba2", 1).Contains("(Vortex)") && Cell("VOff.ba2", 5).Contains("Vortex"), "...marked as a Vortex mod");
            Check(ModUpdates.SourceOf("VOff.ba2") is { ModId: 4242, FileId: 99, Version: "1.2", Via: "vortex" }, "Vortex's Nexus record taken over (update check)");
            told = TestTold.Count;
            Pick("VOff.ba2");
            mv.Delete();
            Check(Names().Contains("VOff.ba2") && TestTold.Skip(told).Any(t => t.Contains("already off in Vortex")), "delete a Vortex-off mod: refused, says to remove it in Vortex");

            Pick("C.ba2");
            mv.HandToVortex();
            Check(!File.Exists(Path.Combine(data, "C.ba2")) && !Names().Contains("C.ba2"), "Hand to Vortex: the mod leaves Data and the list");
            bool packed = false;
            if (installed.Count == 1 && installed[0].EndsWith("C.zip"))
                using (var z = System.IO.Compression.ZipFile.OpenRead(installed[0])) packed = z.Entries.Any(e => e.Name == "C.ba2");
            Check(packed, "...packed and handed to Vortex's install");
            Check(state["settings.profiles.activeProfileId"] == "\"p76\"", "Vortex switched from another game to Fallout 76 first");

            told = TestTold.Count;
            var before = Directory.GetFiles(data).Length;
            mv.InstallFiles(new[] { Zip("New Mod 990003 1.2 2026-01-04T00-00Z abcDEF126.zip", "v3") });
            Check(installed.Count == 2 && installed[1].EndsWith("abcDEF126.zip") && Directory.GetFiles(data).Length == before, "Install mod with Vortex: the download goes to Vortex, Data untouched");
            Check(TestTold.Skip(told).Any(t => t.Contains("Install through Vortex")) && TestTold.Skip(told).Any(t => t.Contains("Finish the install in Vortex")), "...asks first, then says to finish it in Vortex");

            mv.SetOn(new List<Mod> { M("VOff.ba2") }, true);
            Check(mv.save.Enabled && !mv.Current().Contains("VOff.ba2"), "tick a Vortex-off mod: Save on, but it stays out of the ini (Vortex adds it)");
            Vortex.TestRunning = true;
            yes = _ => false;
            told = TestTold.Count;
            Check(!mv.Save() && state["persistent.profiles.p76.modState.VOff-1.2.enabled"] == "false" && TestTold.Skip(told).Any(t => t.Contains("Vortex is open")), "Vortex open: Save warns, Abort changes nothing");
            yes = _ => true;
            Vortex.TestRunning = false;
            Check(mv.Save() && state["persistent.profiles.p76.modState.VOff-1.2.enabled"] == "true" && !Ini().Contains("VOff"), "Vortex closed: Save turns it on in Vortex (dotted id escaped), ini without it");
            try { File.Delete(installed[0]); } catch { }
        }
        catch (Exception ex) { lines.Add("  FAIL " + ex.GetType().Name + ": " + ex.Message); failed++; }
        finally
        {
            if (mm != null && !mm.IsDisposed) { mm.dirty = false; mm.Close(); }
            TestAnswer = null;
            ModInstall.TestAnswer = null;
            Vortex.TestManages = null;
            Vortex.TestRun = null;
            Vortex.TestRunning = false;
            GameData.TestIni = null;
            ModUpdates.ForgetLoose(testBa2);
            ModUpdates.Link(testBa2, 0);
        }
        lines.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, lines);
        return failed == 0 ? 0 : 1;
    }
    /// <summary>--hudinitrial &lt;empty sandbox&gt; &lt;log&gt; &lt;real Data folder&gt; &lt;real Fallout76Custom.ini&gt; &lt;Improved HUD zip&gt;
    /// &lt;HUD Mod Loader zip&gt;: the shared hudmodloader.ini fix on COPIES of the user's real files (their ini, HUD .ba2 and
    /// settings files) in a sandbox game folder, through the real window: delete Improved HUD (with the old record that
    /// listed the ini as its loose file), install its real download again, delete VATS Priority (no record), and install
    /// HUD Mod Loader where there is no ini yet. Reads the real files, never writes them.</summary>
    internal static int HudIniTrial(string sandbox, string logPath, string realData, string realIni, string ihudZip, string loaderZip)
    {
        var lines = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { lines.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        var quiet = new Action<string>(t => lines.Add("       log: " + t));
        TestAnswer = (t, b) => { lines.Add("       asked: " + t.Replace("\n", "\n              ")); return b == MessageBoxButtons.OK ? DialogResult.OK : b == MessageBoxButtons.OKCancel ? DialogResult.OK : DialogResult.Yes; };
        Vortex.TestManages = false;
        ModInstall.TestAnswer = t => { lines.Add("       asked: " + t); return true; };
        ModManager? mm = null;
        try
        {
            var folder = Path.Combine(sandbox, "game");
            var data = Directory.CreateDirectory(Path.Combine(folder, "Data")).FullName;
            File.WriteAllBytes(Path.Combine(folder, "Fallout76.exe"), Array.Empty<byte>());
            var ini = GameData.TestIni = Path.Combine(sandbox, "ini", "Fallout76Custom.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(ini)!);
            File.Copy(realIni, ini, true);
            string[] copy = { "hudmodloader.ini", "HUDModLoader.ba2", "ImprovedHBS21.ba2", "LoadoutName.ba2", "PerkLoadoutManager.ba2", "VATSPriority.ba2",
                              "perkloadoutmanager.ini", "VATSPriorityConfig.json", @"modsdata\improvedbars_lang.json" };
            foreach (var c in copy)
                if (File.Exists(Path.Combine(realData, c)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(data, c))!);
                    File.Copy(Path.Combine(realData, c), Path.Combine(data, c), true);
                    lines.Add("       copied " + c);
                }
            string hud = Path.Combine(data, HudModLoader.IniName);
            string[] Ini() => File.Exists(hud) ? File.ReadAllLines(hud) : Array.Empty<string>();
            var real = File.ReadAllBytes(hud);
            var before = Ini();
            lines.Add("hudmodloader.ini at the start (the user's): " + string.Join(", ", before));
            List<string> Swfs(string ba2) => Ba2Archive.Open(Path.Combine(data, ba2)).Entries.Select(e => e.Name)
                .Where(n => n.StartsWith(@"interface\", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".swf", StringComparison.OrdinalIgnoreCase))
                .Select(n => Path.GetFileNameWithoutExtension(n)).ToList();
            var ihudSwfs = Swfs("ImprovedHBS21.ba2");
            var vatsSwfs = Swfs("VATSPriority.ba2");
            lines.Add("swfs in ImprovedHBS21.ba2: " + string.Join(", ", ihudSwfs) + "; in VATSPriority.ba2: " + string.Join(", ", vatsSwfs));
            bool Listed(string line) => before.Any(l => l.Trim().Equals(line, StringComparison.OrdinalIgnoreCase));
            var ihudLines = before.Where(l => ihudSwfs.Any(s => s.Equals(l.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();

            // what the old Install mod recorded for the user's Improved HUD (the bug)
            ModUpdates.RecordLoose(new[] { "ImprovedHBS21.ba2" }, new[] { HudModLoader.IniName, @"modsdata\improvedbars_lang.json" });
            var g = GameData.Load(folder, new List<string>(), quiet);
            mm = new ModManager(g, Control.DefaultFont, quiet, new Settings()) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false };
            mm.Show();
            var until = DateTime.Now.AddSeconds(20);
            while (!mm.filesRead && DateTime.Now < until) { Application.DoEvents(); Thread.Sleep(20); }
            Check(mm.filesRead, "the window opens on the sandbox copy: " + string.Join(", ", mm.mods.Select(m => m.Name)));
            void Pick(string name)
            {
                foreach (ListViewItem i in mm.list.Items) i.Selected = i.Tag is Mod m && m.Name == name;
                mm.UpdateButtons();
            }

            lines.Add("1. delete Improved HUD (the old record lists hudmodloader.ini as its file)");
            Pick("ImprovedHBS21.ba2");
            int told = TestTold.Count;
            mm.Delete();
            var after = Ini();
            Check(File.Exists(hud), "hudmodloader.ini is still there");
            Check(!TestTold.Skip(told).Any(t => t.Contains("   " + HudModLoader.IniName)), "the delete question doesn't list it as a file to delete");
            Check(after.SequenceEqual(before.Where(l => !ihudLines.Contains(l))), "only Improved HUD's line(s) taken out (" + string.Join(", ", ihudLines) + "), every other line as it was: " + string.Join(", ", after));
            Check(!File.Exists(Path.Combine(data, @"modsdata\improvedbars_lang.json")) && !File.Exists(Path.Combine(data, "ImprovedHBS21.ba2")), "its .ba2 and its own loose file are gone");

            lines.Add("2. install the real Improved HUD download again (" + Path.GetFileName(ihudZip) + ")");
            told = TestTold.Count;
            mm.InstallFiles(new[] { ihudZip });
            var re = Ini();
            Check(File.Exists(Path.Combine(data, "ImprovedHBS21.ba2")), "installed");
            Check(re.Take(after.Length).SequenceEqual(after), "the user's lines kept, in order");
            Check(ihudLines.All(l => re.Contains(l)) && re.Length == after.Length + ihudLines.Count, "its line(s) back, once: " + string.Join(", ", re.Skip(after.Length)));
            Check(!ModUpdates.LooseOf("ImprovedHBS21.ba2", Array.Empty<string>()).Any(HudModLoader.IsIni), "the new record doesn't own hudmodloader.ini: " + string.Join(", ", ModUpdates.LooseOf("ImprovedHBS21.ba2", Array.Empty<string>())));
            mm.InstallFiles(new[] { ihudZip });
            Check(Ini().SequenceEqual(re), "installed a second time: nothing listed twice");

            lines.Add("3. delete VATS Priority (installed by hand / Vortex: no record)");
            var mid = Ini();
            Pick("VATSPriority.ba2");
            mm.Delete();
            var vatsLines = mid.Where(l => vatsSwfs.Any(s => s.Equals(l.Trim(), StringComparison.OrdinalIgnoreCase))).ToList();
            Check(Ini().SequenceEqual(mid.Where(l => !vatsLines.Contains(l))), "only its line(s) taken out (" + string.Join(", ", vatsLines) + ")");
            Check(File.Exists(Path.Combine(data, "VATSPriorityConfig.json")), "a settings file with no record stays");

            lines.Add("4. no hudmodloader.ini yet: install HUD Mod Loader (" + Path.GetFileName(loaderZip) + ")");
            File.Delete(hud);
            mm.InstallFiles(new[] { loaderZip });
            using (var z = System.IO.Compression.ZipFile.OpenRead(loaderZip))
            {
                var e = z.Entries.First(x => HudModLoader.IsIni(x.Name));
                using var r = new StreamReader(e.Open(), System.Text.Encoding.Latin1);
                Check(File.Exists(hud) && File.ReadAllText(hud, System.Text.Encoding.Latin1) == r.ReadToEnd(), "the download's hudmodloader.ini is copied as it is");
            }
            Check(File.ReadAllBytes(Path.Combine(realData, HudModLoader.IniName)).SequenceEqual(real), "the real hudmodloader.ini is untouched");
        }
        catch (Exception ex) { lines.Add("  FAIL " + ex.GetType().Name + ": " + ex.Message); failed++; }
        finally
        {
            if (mm != null && !mm.IsDisposed) { mm.dirty = false; mm.Close(); }
            TestAnswer = null;
            ModInstall.TestAnswer = null;
            Vortex.TestManages = null;
            GameData.TestIni = null;
        }
        lines.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, lines);
        return failed == 0 ? 0 : 1;
    }
#endif

    Mod? Selected() => list.FocusedItem is { Selected: true, Tag: Mod f } ? f : list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Mod : null;

#if DEVTOOLS
    /// <summary>Dev (--modmanagershot): picks these rows.</summary>
    internal void DevPick(params int[] rows)
    {
        foreach (var r in rows) if (r < list.Items.Count) list.Items[r].Selected = true;
        list.Focus();
        UpdateButtons();
    }

    /// <summary>Dev: the right-click and More menus' items (disabled ones in brackets).</summary>
    /// <summary>Dev (--modmanagershot with ESPM_SHOT_END=1): shows the end of the list (the xScal section).</summary>
    internal void DevScrollToEnd() { if (list.Items.Count > 0) list.Items[^1].EnsureVisible(); }

    internal string DevMenu()
    {
        var lines = new List<string>();
        foreach (var rows in new[] { true, false })
        {
            var m = new ContextMenuStrip();
            Menu(m, rows);
            lines.Add(rows ? "[right-click]" : "[More]");
            foreach (ToolStripItem i in m.Items) lines.Add(i is ToolStripSeparator ? "  ---" : i.Enabled ? "  " + i.Text : "  (" + i.Text + ")");
        }
        lines.Add("[banner] " + (banner.Visible ? bannerText.Text : "hidden"));
        return string.Join(Environment.NewLine, lines);
    }
#endif

    /// <summary>A drawn arrow on a toolbar button (the arrow characters for to the top / bottom were tiny and unclear):
    /// a triangle pointing up or down, with a bar at its tip for to the top / to the bottom.</summary>
    static void Arrow(Button b, bool up, bool bar)
    {
        b.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var c = b.Enabled ? b.ForeColor : Ui.Muted;
            float cx = b.Width / 2f, cy = b.Height / 2f + (bar ? (up ? 2f : -2f) * b.Height / 32f : 0), w = b.Height * 0.2f, h = b.Height * 0.15f;
            float s = up ? -1 : 1; // up: the tip is above
            using var br = new SolidBrush(c);
            g.FillPolygon(br, new[] { new PointF(cx, cy + s * h), new PointF(cx - w, cy - s * h), new PointF(cx + w, cy - s * h) });
            if (!bar) return;
            using var pen = new Pen(c, Math.Max(2f, b.Height / 16f));
            float y = cy + s * (h + b.Height * 0.1f);
            g.DrawLine(pen, cx - w, y, cx + w, y);
        };
    }

    /// <summary>The picked mods, in list order.</summary>
    List<Mod> Selection() => list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<Mod>().OrderBy(mods.IndexOf).ToList();

    /// <summary>Buttons that need a picked mod: on only while one is picked.</summary>
    void UpdateButtons()
    {
        var sel = Selection();
        foreach (var c in forPicked) c.Enabled = sel.Count > 0;
        var x = sel.Count == 0 ? XSelected() : null;
        if (x != null) deleteButton.Enabled = true;
        nexusPage.Enabled = sel.Any(m => ModUpdates.SourceOf(m.Name) != null) || XNexusId(x) > 0;
    }

    /// <summary>Ticks (on) or unticks the picked mods.</summary>
    void SetOn(List<Mod> sel, bool on)
    {
        foreach (var m in sel) m.On = on;
        Changed();
        Fill(sel);
    }

    /// <summary>The More menu (rows = false) or the list's right-click menu (rows = true), for what is picked now.</summary>
    void Menu(ContextMenuStrip menu, bool rows)
    {
        menu.Items.Clear();
        var sel = Selection();
        void Add(string text, Action act, bool on = true, string? keys = null)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => act()) { Enabled = on };
            if (keys != null) it.ShortcutKeyDisplayString = keys;
            menu.Items.Add(it);
        }
        void Line() { if (menu.Items.Count > 0 && menu.Items[menu.Items.Count - 1] is not ToolStripSeparator) menu.Items.Add(new ToolStripSeparator()); }
        if (rows)
        {
            if (sel.Count == 0) return;
            Add(Tr("Turn on"), () => SetOn(sel, true), sel.Any(m => !m.On), "Space");
            Add(Tr("Turn off"), () => SetOn(sel, false), sel.Any(m => m.On), "Space");
            Line();
            Add(Tr("▲  Up"), () => Move(-1), keys: "Ctrl+Up");
            Add(Tr("▼  Down"), () => Move(1), keys: "Ctrl+Down");
            Add(Tr("To the top"), () => Move(-mods.Count), keys: "Ctrl+Home");
            Add(Tr("To the bottom"), () => Move(mods.Count), keys: "Ctrl+End");
            Line();
            Add(Tr("Nexus page"), OpenNexusPage, sel.Any(m => ModUpdates.SourceOf(m.Name) != null));
        }
        Add(Tr("Link to Nexus..."), LinkToNexus, sel.Count == 1);
        Line();
        if (rows) Add(Tr("Show in folder"), ShowInFolder, sel.Count == 1 && (!sel[0].Missing || sel[0].FoundAt != null));
        else
        {
            Add(Tr("Open Data folder"), () => Process.Start("explorer.exe", game.DataFolder));
            Add(Tr("Open ini folder"), () => Process.Start("explorer.exe", Path.GetDirectoryName(game.IniPath)!));
        }
        if (!rows || sel.Any(m => m.FoundAt != null)) Add(Tr("Move to Data"), MoveToData, sel.Any(m => m.FoundAt != null));
        if (vortexHere) Add(Tr("Hand to Vortex"), HandToVortex, sel.Count == 1 && sel[0] is { Missing: false, Link: false });
        if (mods.Any(LeftLink)) Add(Tr("Make links normal files"), MakeNormalFiles);
        if (rows)
        {
            Line();
            menu.Items.Add(new ToolStripMenuItem(Tr("Delete mod..."), null, (_, _) => Delete()) { ShortcutKeyDisplayString = "Del", ForeColor = Ui.ToTheme(Color.Firebrick) });
        }
        if (menu.Items.Count > 0 && menu.Items[menu.Items.Count - 1] is ToolStripSeparator) menu.Items.RemoveAt(menu.Items.Count - 1);
    }

    void ShowInFolder()
    {
        if (Selection() is not [var m]) return;
        var path = m.FoundAt ?? Path.Combine(game.DataFolder, m.Name);
        try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    /// <summary>A link left in Data by a mod manager that is no longer installed (Vortex uninstalled): it works while the
    /// folder it points into is there.</summary>
    bool LeftLink(Mod m) => !vortexHere && m.Link && !m.Broken && m.Target != null;

    /// <summary>The note over the list about leftover links, with the link that makes them normal files.</summary>
    void UpdateBanner()
    {
        var left = mods.Where(LeftLink).ToList();
        banner.Visible = left.Count > 0;
        if (left.Count == 0) return;
        // the folder they all point into (Vortex: ...\Vortex\fallout76\mods)
        var dirs = left.Select(m => Path.GetDirectoryName(m.Target!)!.Split(Path.DirectorySeparatorChar)).ToList();
        int n = 0;
        while (dirs.All(d => d.Length > n && d[n].Equals(dirs[0][n], StringComparison.OrdinalIgnoreCase))) n++;
        var folder = n > 0 ? string.Join(Path.DirectorySeparatorChar, dirs[0].Take(n)) : "?";
        bool vortexLeft = left.All(m => m.Target!.Contains(@"\Vortex\", StringComparison.OrdinalIgnoreCase));
        var text = (vortexLeft
            ? Tf("{0} mod(s) in Data are only links into the folder Vortex left behind ({1}). Vortex is no longer installed - if that folder is deleted, these mods stop working.", left.Count, folder)
            : Tf("{0} mod(s) in Data are only links to files in another folder ({1}). If that folder is deleted, these mods stop working.", left.Count, folder)) + "  ";
        var link = Tr("Make them normal files");
        if (bannerText.Text == text + link) return;
        bannerText.Text = text + link;
        bannerText.LinkArea = new LinkArea(text.Length, link.Length);
    }

    /// <summary>Leftover links become real files in Data: a copy of the file each points at replaces the link (the mod,
    /// its place, tick and Nexus link stay).</summary>
    async void MakeNormalFiles()
    {
        var left = mods.Where(LeftLink).ToList();
        if (left.Count == 0) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        if (Box(Tf("Copy the {0} linked mod(s) into the Data folder as normal files ({1} in all)?\n\nEach link is replaced by a copy of the file it points at. The mods keep their place, tick and Nexus link.", left.Count, Kb(left.Sum(m => m.Size))),
                Tr("Make links normal files"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        UseWaitCursor = true;
        Enabled = false;
        int done = 0;
        try
        {
            foreach (var m in left)
            {
                var at = Path.Combine(game.DataFolder, m.Name);
                var target = m.Target!;
                await Task.Run(() =>
                {
                    var tmp = at + ".copying";
                    File.Copy(target, tmp, true);
                    File.Delete(at); // the link, not the file it points at
                    File.Move(tmp, at);
                });
                m.Link = false;
                m.Target = null;
                done++;
                log(Tf("{0}: now a normal file in Data (was a link to {1}).", m.Name, target));
            }
        }
        catch (Exception ex)
        {
            log(Tr("Copy failed: ") + ex.Message);
            Box(Tr("Copy failed: ") + ex.Message, Text);
        }
        finally { UseWaitCursor = false; Enabled = true; }
        if (done == 0 || IsDisposed) return;
        Saved = true;
        Fill(Selection());
    }


    /// <summary>A map mod: it has a Pip-Boy map picture - the game's paper map (any map mod replaces that file, so only
    /// the lowest ticked one shows), ESP Maker's own map, or a UniMap page ESP Maker built.</summary>
    internal static bool IsMap(IEnumerable<string> files) => files.Any(f =>
        f.StartsWith(@"textures\interface\pip-boy\papermap", StringComparison.OrdinalIgnoreCase)
        || f.Equals(@"textures\itemfinder\pipboymap.dds", StringComparison.OrdinalIgnoreCase)
        || f.StartsWith(UniMap.TextureDir, StringComparison.OrdinalIgnoreCase));

    /// <summary>The map mods' icon: a folded paper map (three panels) with a red pin.</summary>
    static void MapIcon(Graphics g, Rectangle r)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float w = r.Width / 3f, d = r.Height * 0.12f, top = r.Top + d, bottom = r.Bottom - d;
        using var outline = new Pen(Color.FromArgb(120, 90, 45), Math.Max(1f, r.Height / 16f));
        for (int i = 0; i < 3; i++)
        {
            float x0 = r.Left + i * w, x1 = x0 + w;
            float y0 = i % 2 == 0 ? top : top - d, y1 = i % 2 == 0 ? top - d : top; // the folds zigzag
            var panel = new[] { new PointF(x0, y0), new PointF(x1, y1), new PointF(x1, y1 + (bottom - top)), new PointF(x0, y0 + (bottom - top)) };
            using var fill = new SolidBrush(i == 1 ? Color.FromArgb(205, 175, 115) : Color.FromArgb(232, 208, 155));
            g.FillPolygon(fill, panel);
            g.DrawPolygon(outline, panel);
        }
        float p = r.Height * 0.32f;
        using (var pin = new SolidBrush(Color.FromArgb(215, 45, 40)))
            g.FillEllipse(pin, r.Left + r.Width / 2f - p / 2, r.Top + r.Height / 2f - p / 2, p, p);
        g.SmoothingMode = mode;
    }

    void Fill(Mod? select) => Fill(select == null ? new List<Mod>() : new List<Mod> { select });

    /// <summary>Shows the list again, with these mods picked.</summary>
    void Fill(List<Mod> select)
    {
        var first = select.Count > 0 ? select[0] : null;
        var keepX = XSelected()?.Id;
        // xScal's rows: a plugin under the mod it came with, the rest in a section at the bottom
        var under = xPlugins.Where(p => OwnerRow(p) != null).ToLookup(p => OwnerRow(p)!);
        var section = xPlugins.Where(p => OwnerRow(p) == null).ToList();
        bool hasSection = xVersion != null || section.Count > 0;
        loading = true;
        list.BeginUpdate();
        // rows are updated in place when the count is the same (tick / move): clearing the list
        // jumped it back to the top, so the view scrolled under the mouse on every click
        bool reuse = list.Items.Count == mods.Count + under.Sum(g => g.Count()) + (hasSection ? 2 + section.Count : 0);
        int top = list.TopItem?.Index ?? 0;
        if (!reuse) list.Items.Clear();
        int n = 0, row = 0;
        void Put(ListViewItem it, Color? fc, bool picked, bool focus)
        {
            if (reuse)
            {
                var old = list.Items[row];
                for (int i = 0; i < it.SubItems.Count; i++) old.SubItems[i].Text = it.SubItems[i].Text;
                old.Checked = it.Checked;
                old.Tag = it.Tag;
                old.ToolTipText = it.ToolTipText;
                old.ForeColor = fc ?? list.ForeColor;
                if (picked) { old.Selected = true; if (focus) old.Focused = true; }
                else if (old.Selected) old.Selected = false;
            }
            else
            {
                if (fc != null) it.ForeColor = fc.Value;
                list.Items.Add(it);
                if (picked) { it.Selected = true; if (focus) it.Focused = true; }
            }
            row++;
        }
        void XPut(XRow r, string name, FileInfo? fi, string version, string info, ModUpdates.Status? up, Color? fc, string? why = null)
        {
            var it = new ListViewItem(new[] { "", name, fi == null ? "" : Kb(fi.Length), fi == null ? "" : fi.LastWriteTime.ToString("yyyy-MM-dd"), version, info }) { Tag = r };
            it.ToolTipText = name.Trim() + (info.Length > 0 ? "\n" + info : "") + (why != null ? "\n" + why : "") + UpdateTip(up);
            Put(it, fc ?? (up?.State == ModUpdates.State.Update ? Ui.Accent : null), r.Id == keepX, r.Id == keepX);
        }
        FileInfo? PluginFile(Xscal.Plugin p) { try { return new FileInfo(Path.Combine(game.DataFolder, p.Rel)); } catch { return null; } }
        foreach (var m in mods)
        {
            m.Map = m.Files != null && IsMap(m.Files);
            string what = m.Name + (m.Own ? Tr("   (ESP Maker)") : "") + (m.Link && vortexHere || m.VortexOff ? Tr("   (Vortex)") : m.Link ? Tr("   (link)") : "");
            string info = m.VortexOff
                ? m.On ? Tr("Turned on in Vortex on Save - Vortex adds it to the game when it deploys") : Tr("Off in Vortex - tick to turn it on")
                : m.Broken ? Tf("Broken link: the file it points at is gone ({0})", m.Target ?? "?")
                : m.Missing
                ? m.FoundAt != null
                    ? Tf("Found in Data\\{0} - press Move to Data", Path.GetRelativePath(game.DataFolder, Path.GetDirectoryName(m.FoundAt)!))
                    : Tr("File not found in Data folder - untick to drop it from the list")
                : Shares(m);
            var up = ModUpdates.For(m.Name);
            bool update = up?.State == ModUpdates.State.Update;
            var it = new ListViewItem(new[]
            {
                m.On && !m.Missing ? (++n).ToString() : "",
                what,
                m.Missing ? "" : Kb(m.Size),
                m.Missing ? "" : m.Changed.ToString("yyyy-MM-dd"),
                VersionText(up),
                info,
            }) { Checked = m.On, Tag = m };
            // the whole row on hover: long names and notes don't fit their columns
            it.ToolTipText = (m.FoundAt != null
                ? what + "\n" + info + "\n" + Tr("The game only loads archives that sit directly in the Data folder.")
                : what + (info is "" or "..." ? "" : "\n" + info)) + (m.Map ? "\n" + Tr("Pip-Boy map mod") : "") + (m.Link && !m.Broken && m.Target != null ? "\n" + Tf("Link to {0}", m.Target) : "") + UpdateTip(up);
            Color? fc = m.VortexOff ? m.On ? Ui.ToTheme(Color.SteelBlue) : update ? Ui.AccentOff : Ui.ToTheme(Color.Gray)
                : m.Missing || m.Broken ? Ui.ToTheme(Color.Firebrick)
                : !m.On ? update ? Ui.AccentOff : Ui.ToTheme(Color.Gray)
                : update ? Ui.Accent : null;
            Put(it, fc, select.Contains(m), m == first);
            // its xScal plugin: deleted and updated with the mod
            foreach (var p in under[m])
                XPut(new XRow(p), "└  " + p.Name, PluginFile(p), p.Replaced ? "?" : Tr("xScal plugin"),
                    p.Replaced ? Tr("Replaced by hand - version unknown") : Tr("deleted and updated with its mod"), null, Ui.ToTheme(Color.Gray),
                    p.Replaced ? Tf("This file isn't the one {0} installed (its size or date changed). Install {0}'s download again to know its version.", m.Name) : null);
        }
        if (hasSection)
        {
            Put(new ListViewItem(new[] { "", "", "", "", "", "" }) { Tag = XHeader }, null, false, false);
            var dll = new FileInfo(Xscal.DllPath(game));
            var coreUp = xVersion != null ? ModUpdates.For(Xscal.Key) : null;
            XPut(new XRow(null), "xScal", xVersion != null ? dll : null, xVersion != null ? VersionText(coreUp) : "",
                xVersion != null ? Tf("Scaleform extender and plugin loader: {0} next to {1}", Xscal.Dll, game.ExeName)
                : xOther ? Tf("Not installed - the {0} in the game folder belongs to another tool. The plugins below need xScal.", Xscal.Dll)
                : Tr("Not installed - the plugins below need it. Install its download from Nexus (mod 4183)."),
                coreUp, xVersion == null ? Ui.ToTheme(Color.Firebrick) : null);
            foreach (var p in section)
            {
                var up = p.Replaced ? null : ModUpdates.For(p.Source);
                XPut(new XRow(p), "      " + p.Name, PluginFile(p), p.Replaced ? "?" : VersionText(up),
                    xVersion == null ? Tr("Doesn't load without xScal")
                    : p.Replaced ? Tr("Replaced by hand - version unknown")
                    : p.Owner != null ? Tf("Comes with {0}", p.Owner)
                    : up == null ? Tr("Not linked to Nexus (right-click)") : "", up, null,
                    !p.Replaced ? null : p.Owner != null
                    ? Tf("This file isn't the one {0} installed (its size or date changed). Install {0}'s download again to know its version.", p.Owner)
                    : Tr("This file isn't the one ESP Maker installed or linked (its size or date changed). Install its download, or right-click > Link to Nexus... if it is the newest version."));
            }
        }
        list.EndUpdate();
        if (!reuse && top > 0 && top < list.Items.Count) list.TopItem = list.Items[top];
        if (first != null && list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag == first) is { } fi) fi.EnsureVisible();
        UpdateButtons();
        UpdateBanner();
        loading = false;
        ShowNote();
    }

    /// <summary>The Nexus lines of a row's tooltip: which mod, and for an update its file, date and changelog.</summary>
    static string UpdateTip(ModUpdates.Status? up)
    {
        if (up == null) return "";
        var name = up.Mod?.Name is { Length: > 0 } nm ? nm : Tf("Nexus mod {0}", up.Source.ModId);
        if (up.State != ModUpdates.State.Update)
            return "\n" + (up.State == ModUpdates.State.Current ? Tf("{0} on Nexus: up to date", name) : Tf("{0} on Nexus: not checked yet", name));
        var tip = "\n" + Tf("{0} on Nexus: update {1}", name, up.NewVersion ?? "?");
        if (up.New is { } f)
        {
            tip += Tf(" - \"{0}\", uploaded {1:yyyy-MM-dd}", f.Name, DateTimeOffset.FromUnixTimeSeconds(f.Date).LocalDateTime);
            if (f.Changelog is { Count: > 0 } log)
                tip += "\n" + string.Join("\n", log.Distinct().Take(6).Select(l => "  • " + (l.Length > 90 ? l[..90] + "..." : l)));
        }
        return tip;
    }

    /// <summary>Reads the linked mods' files from Nexus (manual: always; else at most every few hours) and shows the result.</summary>
    async Task CheckUpdates(bool manual)
    {
        var ids = ModUpdates.Linked(mods.Select(m => m.Name).Concat(xkeys));
        if (ids.Count == 0)
        {
            if (manual)
                Box(Tr("None of these mods is linked to Nexus yet.\n\nMods installed here from a Nexus download (or by Vortex) are linked by themselves. For the others: pick one and press Link to Nexus..."),
                    Tr("Check for updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        nexusNote = Tr("Checking Nexus for updates...");
        ShowNote();
        var error = await ModUpdates.Check(ids, manual);
        if (IsDisposed) return;
        nexusNote = error == null ? null : Tf("Couldn't check Nexus for updates: {0}", error);
        if (error != null) log(nexusNote!);
        else if (manual) log(Tf("Checked {0} mod(s) on Nexus: {1} update(s).", ids.Count, Updates().Count));
        ReadX();
        Fill(Selection());
    }

    List<(string Ba2, ModUpdates.Status Status)> Updates() =>
        ModUpdates.Updates(mods.Where(m => !m.Missing || m.VortexOff).Select(m => m.Name).Concat(xkeys));

    void OpenNexusPage()
    {
        var sel = Selection();
        if (sel.Count == 0 && XSelected() is XRow r) { OpenNexus(new[] { XNexusId(r) }); return; }
        OpenNexus(sel.Select(m => ModUpdates.SourceOf(m.Name)?.ModId).OfType<int>());
    }

    static void OpenNexus(IEnumerable<int> ids)
    {
        foreach (var id in ids.Where(i => i > 0).Distinct().Take(8))
            try { Process.Start(new ProcessStartInfo(ModUpdates.FilesUrl(id)) { UseShellExecute = true }); } catch { }
    }

    /// <summary>Links the picked mod (and its sibling archives, e.g. "X - Main" + "X - Textures") to a Nexus mod by hand.</summary>
    async void LinkToNexus()
    {
        if (Selected() is not Mod m) { Box(Tr("Pick a mod in the list first."), Text); return; }
        if (list.SelectedItems.Count > 1) { Box(Tr("Link to Nexus works on one mod at a time - pick just one."), Tr("Link to Nexus")); return; }
        await LinkKeys(m.Name, Siblings(m));
    }

    /// <summary>The Link to Nexus dialog for one mod (its ModUpdates keys: the .ba2 and its siblings, or an xScal plugin).</summary>
    async Task LinkKeys(string name, List<string> names)
    {
        var now = ModUpdates.SourceOf(names[0]);
        using var f = new Form
        {
            Text = Tr("Link to Nexus"), ShowIcon = false, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(560, 170), Font = Font,
        };
        var head = new Label { Dock = DockStyle.Top, Height = 64, Padding = new Padding(12, 10, 12, 0),
            Text = Tf("{0}: paste the mod's Nexus page address (or its number). Empty = not linked.\nThe mod's newest file on Nexus counts as the one you have - newer uploads then show as updates.", name) };
        var box = new TextBox { Dock = DockStyle.Top, Text = now != null ? $"https://www.nexusmods.com/fallout76/mods/{now.ModId}" : "" };
        var mid = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 6, 12, 0) };
        mid.Controls.Add(box);
        var ok = new Button { Text = Tr("OK"), AutoSize = true, Height = 34, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = Tr("Cancel"), AutoSize = true, Height = 34, DialogResult = DialogResult.Cancel };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8) };
        bar.Controls.AddRange(new Control[] { cancel, ok });
        f.Controls.Add(mid);
        f.Controls.Add(head);
        f.Controls.Add(bar);
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (Ui.Dialog(f).ShowDialog(this) != DialogResult.OK) return;
        int id = box.Text.Trim().Length == 0 ? 0 : ModUpdates.ParseModId(box.Text);
        if (id == 0 && box.Text.Trim().Length > 0)
        {
            Box(Tr("That isn't a Fallout 76 Nexus mod address (like https://www.nexusmods.com/fallout76/mods/4445) or number."), Tr("Link to Nexus"));
            return;
        }
        bool replaced = names.Any(k => xPlugins.Any(p => p.Replaced && p.Rel.Equals(k, StringComparison.OrdinalIgnoreCase)));
        if (id > 0 && now?.ModId == id && !replaced) return; // unchanged: keep what is known about the installed file
        if (replaced) ModUpdates.Link(names, 0); // a replaced plugin linked again: the newest file counts as the one there now
        ModUpdates.Link(names, id);
        foreach (var k in names.Where(Xscal.IsPlugin)) if (id > 0) Xscal.Restamp(game, k); else ModUpdates.SetStamp(k, null);
        log(id > 0 ? Tf("Linked {0} to Nexus mod {1}.", string.Join(" + ", names), id) : Tf("{0}: no longer linked to Nexus.", string.Join(" + ", names)));
        ReadX();
        Fill(Selection());
        if (id > 0) await CheckUpdates(false); // reads the new mod (the check skips mods it already knows)
    }

    /// <summary>The mod and the archives that belong with it ("X - Main.ba2" / "X - Textures.ba2", "X.ba2" / "X - Textures.ba2").</summary>
    List<string> Siblings(Mod m)
    {
        static string Stem(string n)
        {
            var s = Path.GetFileNameWithoutExtension(n);
            foreach (var suffix in new[] { " - Main", " - Textures" })
                if (s.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return s[..^suffix.Length];
            return s;
        }
        var stem = Stem(m.Name);
        return mods.Where(o => o == m || (!o.Missing && Stem(o.Name).Equals(stem, StringComparison.OrdinalIgnoreCase))).Select(o => o.Name).ToList();
    }

    static string Kb(long b) => b >= 1 << 20 ? Tf("{0:0.0} MB", b / 1048576.0) : Tf("{0} KB", Math.Max(1, b / 1024));

    /// <summary>Other mods with some of the same files: for a ticked mod, which ones it wins over (it is lower) and loses to.</summary>
    string Shares(Mod m)
    {
        if (m.Files == null) return "...";
        var wins = new List<string>();
        var loses = new List<string>();
        var off = new List<string>();
        int me = mods.IndexOf(m);
        foreach (var o in mods)
        {
            if (o == m || o.Files == null || o.Missing) continue;
            int same = Same(m, o);
            if (same == 0) continue;
            var t = $"{o.Name} ({same})";
            if (!m.On || !o.On) off.Add(t);
            else (mods.IndexOf(o) < me ? wins : loses).Add(t);
        }
        var parts = new List<string>();
        if (loses.Count > 0) parts.Add(Tf("loses to {0}", string.Join(", ", loses)));
        if (wins.Count > 0) parts.Add(Tf("wins over {0}", string.Join(", ", wins)));
        if (off.Count > 0) parts.Add((parts.Count > 0 ? Tr("also ") : "") + string.Join(", ", off) + (m.On ? Tr(" (off)") : ""));
        return string.Join("; ", parts);
    }

    void ShowNote()
    {
        var lines = new List<string>();
        if (GameData.GameRunning) lines.Add(Tr("Fallout 76 is running: a saved list is used the next time the game starts."));
        if (vortexHere && mods.Any(m => m.Link)) lines.Add(Tr("Vortex manages some of these mods - when it deploys, it keeps only its own mods in the list. Use Hand to Vortex for the others."));
        if (nexusNote != null) lines.Add(nexusNote);
        else if (ModUpdates.LastChecked is DateTime at && ModUpdates.Linked(mods.Select(m => m.Name).Concat(xkeys)).Count > 0)
        {
            var ups = Updates().Count;
            var when = at.ToLocalTime().ToString("g");
            lines.Add(ups > 0 ? Tf("{0} mod(s) have an update on Nexus (checked {1}) - pick one and press Nexus page.", ups, when)
                              : Tf("Mods linked to Nexus are up to date (checked {0}).", when));
        }
        note.Text = string.Join("\n", lines);
        note.ForeColor = Ui.ToTheme(GameData.GameRunning ? Color.Firebrick : Color.DimGray);
    }

    /// <summary>Moves the picked mods up / down (a block moves as one; ±the list's length = to the top / bottom).</summary>
    void Move(int by)
    {
        var sel = Selection();
        if (sel.Count == 0) return;
        var before = mods.ToList();
        if (Math.Abs(by) >= mods.Count)
        {
            mods.RemoveAll(sel.Contains);
            mods.InsertRange(by < 0 ? 0 : mods.Count, sel);
        }
        else
            for (int step = 0; step < Math.Abs(by); step++)
                // a picked row swaps with the unpicked one next to it; a picked row already at the edge stays
                if (by < 0)
                {
                    for (int i = 1; i < mods.Count; i++)
                        if (sel.Contains(mods[i]) && !sel.Contains(mods[i - 1])) (mods[i], mods[i - 1]) = (mods[i - 1], mods[i]);
                }
                else
                    for (int i = mods.Count - 2; i >= 0; i--)
                        if (sel.Contains(mods[i]) && !sel.Contains(mods[i + 1])) (mods[i], mods[i + 1]) = (mods[i + 1], mods[i]);
        if (mods.SequenceEqual(before)) return;
        Fill(sel);
        Changed();
        list.Focus();
    }

    void Changed()
    {
        dirty = !Current().SequenceEqual(original, StringComparer.OrdinalIgnoreCase) || mods.Any(m => m.VortexOff && m.On);
        save.Enabled = dirty;
    }

    /// <summary>The ticked mods in order: what Save writes to the ini. Vortex mods being turned on aren't in Data yet
    /// (Vortex's deploy adds them to the list itself).</summary>
    List<string> Current() => mods.Where(m => m.On && !(m.VortexOff && !original.Contains(m.Name, StringComparer.OrdinalIgnoreCase))).Select(m => m.Name).ToList();

    /// <summary>Deletes the picked mods (one: the questions below; several: one question listing them).</summary>
    void Delete()
    {
        var sel = Selection();
        if (sel.Count == 0 && XSelected() != null) { XDelete(); return; }
        if (sel.Count == 0) { Box(Tr("Pick a mod in the list first."), Text); return; }
        if (sel.Count == 1) { Delete(sel[0]); return; }
        var off = sel.Where(m => m.VortexOff).ToList();
        var del = sel.Except(off).ToList();
        if (del.Count == 0) { Box(Tf("{0} is already off in Vortex and not in the game. To delete it for good, remove it in Vortex.", string.Join(", ", off.Select(m => m.Name))), Tr("Delete mod")); return; }
        if (del.Any(m => !m.Missing) && GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        var inVortex = vortexHere ? del.Where(m => m.Link).ToList() : new List<Mod>();
        if (inVortex.Count > 0 && Vortex.Running) { Box(Tr("This is a Vortex mod. Close Vortex first - ESP Maker then turns it off in Vortex too (otherwise Vortex puts it back when it deploys)."), Tr("Delete mod")); return; }
        var names = string.Join("\n", del.Take(12).Select(m => "   " + m.Name + (m.Missing ? "" : $"  ({Kb(m.Size)})")))
                    + (del.Count > 12 ? "\n   " + Tf("...and {0} more", del.Count - 12) : "");
        var ask = Tf("Delete these {0} mods from the Data folder for good and take them out of {1}?\n\n{2}\n\nThis can't be undone.", del.Count, game.IniName, names);
        if (inVortex.Count > 0) ask += "\n\n" + Tr("Vortex mods among them are turned off in Vortex too - they stay in its list (off); remove them there to delete them for good.");
        if (off.Count > 0) ask += "\n\n" + Tf("Left out (already off in Vortex): {0}", string.Join(", ", off.Select(m => m.Name)));
        var loose = ModInstall.LooseOf(del.Select(m => m.Name), mods.Except(del).Select(m => m.Name));
        var hudLines = HudModLoader.LinesOf(game, del.Select(m => m.Name), mods.Except(del).Select(m => m.Name), loose);
        ask += ModInstall.LooseNote(loose) + HudModLoader.Note(hudLines);
        if (Box(ask, Tr("Delete mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            if (inVortex.Count > 0 && (vortex ??= Vortex.ReadMods()) is { } v)
            {
                var changes = inVortex.Select(m => Vortex.Owner(v.Mods, m.Name)).OfType<Vortex.Mod>().Select(o => o.Id).Distinct().Select(id => (id, false)).ToList();
                if (changes.Count > 0 && !Vortex.SetEnabled(v.Profile, changes, log))
                {
                    Box(Tr("Vortex didn't take the change - nothing was deleted. Turn the mod off in Vortex instead."), Tr("Delete mod"));
                    return;
                }
            }
            game.Uninstall(del.Select(m => m.Name).ToArray(), log);
            ModInstall.RemoveLoose(game, del.Select(m => m.Name), loose, log);
            ReadX(); // a plugin that came with one of them is gone too
            HudModLoader.RemoveLines(game, hudLines, log);
            int at = mods.IndexOf(del[0]);
            mods.RemoveAll(del.Contains);
            original.RemoveAll(n => del.Any(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
            Saved = true;
            Fill(mods.Count == 0 ? null : mods[Math.Min(at, mods.Count - 1)]);
            Changed();
        }
        catch (Exception ex)
        {
            log(Tr("Delete failed: ") + ex.Message);
            Box(Tr("Delete failed: ") + ex.Message, Text);
        }
    }

    /// <summary>Deletes one mod's file from Data for good and takes it out of the ini (after asking).</summary>
    void Delete(Mod m)
    {
        if (m.VortexOff) { Box(Tf("{0} is already off in Vortex and not in the game. To delete it for good, remove it in Vortex.", m.Name), Tr("Delete mod")); return; }
        if (!m.Missing && GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        var ask = m.Missing
            ? Tf("{0} is not in Data. Take it out of {1}?", m.Name, game.IniName)
            : Tf("Delete {0} ({1}) from the Data folder for good and take it out of {2}?\n\nThis can't be undone.", m.Name, Kb(m.Size), game.IniName);
        Vortex.Mod? owner = null;
        if (m.Link && vortexHere)
        {
            if (Vortex.Running) { Box(Tr("This is a Vortex mod. Close Vortex first - ESP Maker then turns it off in Vortex too (otherwise Vortex puts it back when it deploys)."), Tr("Delete mod")); return; }
            owner = vortex is { } v ? Vortex.Owner(v.Mods, m.Name) : null;
            ask = owner != null
                ? Tf("{0} is a Vortex mod. Turn it off in Vortex and take it out of the game?\n\nIt stays in Vortex's mod list (off) - remove it there to delete it for good.", m.Name)
                : ask + Tr("\n\nThis is a Vortex mod: deleting removes only Vortex's link, and Vortex puts it back when it deploys. To get rid of it, remove it in Vortex instead.");
        }
        var loose = ModInstall.LooseOf(new[] { m.Name }, mods.Where(o => o != m).Select(o => o.Name));
        var hudLines = HudModLoader.LinesOf(game, new[] { m.Name }, mods.Where(o => o != m).Select(o => o.Name), loose);
        ask += ModInstall.LooseNote(loose) + HudModLoader.Note(hudLines);
        if (Box(ask, Tr("Delete mod"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try
        {
            if (owner != null && !Vortex.SetEnabled(vortex!.Value.Profile, new[] { (owner.Id, false) }, log))
            {
                Box(Tr("Vortex didn't take the change - nothing was deleted. Turn the mod off in Vortex instead."), Tr("Delete mod"));
                return;
            }
            game.Uninstall(new[] { m.Name }, log);
            ModInstall.RemoveLoose(game, new[] { m.Name }, loose, log);
            ReadX();
            HudModLoader.RemoveLines(game, hudLines, log);
            int at = mods.IndexOf(m);
            mods.Remove(m);
            original.RemoveAll(n => n.Equals(m.Name, StringComparison.OrdinalIgnoreCase));
            Saved = true;
            Fill(mods.Count == 0 ? null : mods[Math.Min(at, mods.Count - 1)]);
            Changed();
        }
        catch (Exception ex)
        {
            log(Tr("Delete failed: ") + ex.Message);
            Box(Tr("Delete failed: ") + ex.Message, Text);
        }
    }

    /// <summary>A mod copied in by hand becomes a Vortex mod: packed (with its " - Textures" archive), taken out of
    /// Data + ini, and installed by Vortex - so Vortex's deploy no longer drops it from the ini.</summary>
    void HandToVortex()
    {
        if (Selected() is not { Missing: false, Link: false } m) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its mods while it runs."), Text); return; }
        var names = new List<string> { m.Name };
        var tex = Path.GetFileNameWithoutExtension(m.Name) + " - Textures.ba2";
        if (mods.FirstOrDefault(o => o.Name.Equals(tex, StringComparison.OrdinalIgnoreCase)) is { Missing: false, Link: false } t) names.Add(t.Name);
        if (Box(Tf("Hand {0} to Vortex?\n\nESP Maker packs it, takes it out of Data and starts Vortex's install. Confirm it in Vortex - Vortex then puts it back in the game and keeps it in the mod list (also after deploys).", string.Join(" + ", names)),
                Tr("Hand to Vortex"), MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        UseWaitCursor = true;
        bool ready = Vortex.ReadyForInstall(this, log); // Vortex on Fallout 76, not another game
        UseWaitCursor = false;
        if (!ready) return;
        try
        {
            var zip = Vortex.Pack(names.Select(n => Path.Combine(game.DataFolder, n)), Path.GetFileNameWithoutExtension(m.Name));
            game.Uninstall(names, log);
            mods.RemoveAll(o => names.Contains(o.Name, StringComparer.OrdinalIgnoreCase));
            original.RemoveAll(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            Saved = true;
            Fill((Mod?)null);
            Changed();
            Vortex.Install(zip, log);
        }
        catch (Exception ex)
        {
            log(Tr("Hand to Vortex failed: ") + ex.Message);
            Box(Tr("Hand to Vortex failed: ") + ex.Message, Text);
        }
    }

    bool Save()
    {
        var names = Current();
        // Vortex mods ticked on / off: the same in Vortex, or its next deploy undoes it
        var flipped = mods.Where(m => (m.Link && vortexHere && m.On != original.Contains(m.Name, StringComparer.OrdinalIgnoreCase)) || (m.VortexOff && m.On)).ToList();
        if (flipped.Count > 0)
        {
            if (Vortex.Running)
            {
                var r = Box(Tr("Vortex is open. You turned Vortex mods on or off - Vortex undoes that when it deploys unless ESP Maker changes them in Vortex too.\n\nClose Vortex, then press Retry. Ignore saves anyway."),
                    Text, MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Warning);
                if (r == DialogResult.Abort) return false;
                if (r == DialogResult.Retry) return Save();
            }
            else
            {
                vortex ??= Vortex.ReadMods();
                if (vortex is { } v)
                {
                    var changes = flipped.Select(m => (Owner: Vortex.Owner(v.Mods, m.Name), m.On)).Where(c => c.Owner != null && c.Owner.Enabled != c.On)
                        .Select(c => (c.Owner!.Id, c.On)).Distinct().ToList();
                    if (changes.Count > 0) { UseWaitCursor = true; Vortex.SetEnabled(v.Profile, changes, log); UseWaitCursor = false; }
                }
            }
        }
        try
        {
            game.WriteArchiveList(names, log);
            dirty = false;
            Saved = true;
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }
        catch (Exception ex)
        {
            log(Tr("Saving the mod list failed: ") + ex.Message);
            Box(Tr("Saving failed: ") + ex.Message, Text);
            return false;
        }
    }
}
