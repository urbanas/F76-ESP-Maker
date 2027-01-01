using static ItemFinder.Loc;
using System.Diagnostics;

namespace ItemFinder;

public sealed partial class MainForm : Form
{
    const int MaxShown = 3000;

    readonly Settings settings = Settings.Load();
    Project project = new();
    GameData? game;
    GameIndex? index;
    List<Category> cats = new();
    bool filling;
    /// <summary>Entries in other categories that share a model with an entry (e.g. Carrot in XP plants and in
    /// Plants) - they light up together in game, so they are ticked and unticked together.</summary>
    Dictionary<string, List<Entry>> twins = new();
    Dictionary<string, List<Entry>> entriesByModel = new();
    bool clearingSearch;
    /// <summary>Recipes opened in the list (their ingredients shown under them).</summary>
    readonly HashSet<string> expanded = new();
    /// <summary>Entries listed with their members under them in the item list (recipes with their ingredients).</summary>
    static bool HasRows(Entry e) => e.Group != null && e.Group.Any(g => g.Group != null); // a recipe (its rows are ingredients)

    /// <summary>The real entries under a group (a recipe's ingredients' plants and items).</summary>
    static IEnumerable<Entry> Leaves(Entry e) => e.Group == null ? new[] { e } : e.Group.SelectMany(Leaves);

    bool Full(Entry e) => e.Group != null ? e.Group.All(g => OnlyIn(e, g) is { } only ? only.All(m => PartLit(g, m)) : Full(g)) : project.Selected.Contains(e.Id);

    /// <summary>An ingredient that is only some parts of entry g (the dirty Sugar Bombs, not the clean box): those parts;
    /// null = all of g.</summary>
    static List<string>? OnlyIn(Entry ing, Entry g) =>
        ing.Only != null && g.Group == null && g.Models.Any(m => !ing.Only.Contains(m)) ? g.Models.Where(ing.Only.Contains).ToList() : null;

    /// <summary>Partly ticked: a recipe with only some ingredients ticked, an entry with some parts left out.</summary>
    bool IsPartial(Entry e) => e.Group != null
        ? IsTicked(e) && !Full(e)
        : project.Selected.Contains(e.Id) && project.OffParts.TryGetValue(e.Id, out var off) && e.Models.Any(m => !off.Contains(m))
          && off.Any(m => e.Gear?.Contains(m) != true); // the body without its armour is a whole tick (a click unticks it)

    /// <summary>Drawn with the mixed box: partly ticked, or a creature without (some of) its armour.</summary>
    bool MixedBox(Entry e) => IsPartial(e) || e.Gear != null && IsTicked(e) && project.OffParts.GetValueOrDefault(e.Id) is { Count: > 0 };

    /// <summary>Ticked: a group (recipe) counts as ticked while any of its members is.</summary>
    /// <summary>Rows unchecked while looking at Your picks or "Checked only": they stay listed (and open in the look
    /// panel) until another category or filter is picked - to compare with and without the look, or check again.</summary>
    readonly HashSet<string> keepShown = new();

    bool IsTicked(Entry e) => e.Group != null ? e.Group.Any(g => OnlyIn(e, g) is { } only ? only.Any(m => PartLit(g, m)) : IsTicked(g)) : project.Selected.Contains(e.Id);

    readonly TreeView catTree = new() { Dock = DockStyle.Fill, Font = new Font(Loc.UiFont, 10f), HideSelection = false, ShowLines = false, FullRowSelect = true, ItemHeight = 22 };
    static readonly Font SectionFont = new(Loc.UiFont, 10f, FontStyle.Bold);
    readonly Label catTitle = new() { UseMnemonic = false, Dock = DockStyle.Top, Height = 28, Font = new Font(Loc.UiFont, 11f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
    readonly Label catDesc = new() { UseMnemonic = false, Dock = DockStyle.Top, Height = 66, ForeColor = Color.DimGray };
    // the look of what is picked (category, items or a part), on the right; changes apply at once
    readonly LookPanel inspector = new() { Dock = DockStyle.Fill };
    readonly Panel logPanel = new() { Dock = DockStyle.Bottom, Height = 130, Visible = false, Padding = new Padding(8, 0, 8, 4) };
    Button? buildButton;
    readonly ToolStripMenuItem keepItem = new(Tr("Keep other mods' changes"));
    /// <summary>Which game install is used (Steam or Microsoft Store / Game Pass) - click to pick another.</summary>
    readonly ToolStripMenuItem gameItem = new(Tr("Game folder..."));
    /// <summary>Options: item list updates (Rules.cs) - check online at start, check now, load a file, and which ones are in use.</summary>
    /// <summary>The rail's Mods button: opens the mod manager; a red badge counts the mods with an update on Nexus.</summary>
    readonly RailButton modsButton = new() { Icon = "mods", Dock = DockStyle.Fill, AccessibleName = "Mod manager", Alert = true };
    /// <summary>The Map page (rail button above Mods): the Pip-Boy map with the picked items' spots; it covers the
    /// item list until a category is picked again.</summary>
    readonly RailButton mapButton = new() { Icon = "map", Dock = DockStyle.Fill, AccessibleName = "Map" };
    readonly RailButton raidsButton = new() { Icon = "raids", Dock = DockStyle.Fill, AccessibleName = "Raid helpers" };
    readonly Panel mapPage = new() { Dock = DockStyle.Fill, Visible = false };
    readonly MapView mapView = new() { Dock = DockStyle.Fill };
    /// <summary>The Map page's list: categories with their items (a tick shows it on the map and marks it on the built
    /// Pip-Boy map - Project.MapShown).</summary>
    readonly TreeView mapTree = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, ShowLines = false, ShowNodeToolTips = true, HideSelection = false };
    readonly TextBox mapSearch = new() { Dock = DockStyle.Top };
    /// <summary>The rows on the map now (items with identical spots merged - MapItem) and their drawn layers.</summary>
    List<MapItem> mapItems = new();
    readonly Dictionary<MapItem, MapView.Layer> mapLayers = new();
    /// <summary>Each entry's spots, worked out once (the map is filled again on every visit).</summary>
    readonly Dictionary<string, List<WorldSpots.Spot>> mapPins = new();
    /// <summary>The entries the list shows (MapScopeEntries); the map can hold more (everything that is on).</summary>
    HashSet<string> mapScopeIds = new();
    /// <summary>Rows the search added from outside the list (dropped again by the next search unless switched on).</summary>
    readonly List<MapItem> mapSearchExtra = new();
    /// <summary>What is on the map (the saved ticks).</summary>
    HashSet<string> MapOn => project.MapShown;
    bool mapShown, mapLoading;
    Panel listArea = null!;
    WorldSpots? worldSpots;
    /// <summary>The rail's Settings button (the very bottom): the Settings window.</summary>
    readonly RailButton settingsButton = new() { Icon = "settings", Dock = DockStyle.Fill, AccessibleName = "Settings" };
    readonly ToolStripMenuItem onlineItem = new(Tr("Check online at start (item list updates, mod updates on Nexus)")) { CheckOnClick = true };
    readonly ToolStripMenuItem rulesInfo = new() { Enabled = false };
    /// <summary>The link at the right of the status bar: "Restart to use them" after new item list updates, "Nexus page" for a
    /// new version.</summary>
    readonly LinkLabel notice = new() { Dock = DockStyle.Right, AutoSize = true, Visible = false, Padding = new Padding(0, 0, 8, 0) };
    Action noticeClick = () => { };
    readonly TextBox search = new() { PlaceholderText = Tr("Search all items..."), Width = 190, Margin = new Padding(3, 6, 3, 3) };
    /// <summary>The list filter (what is shown, with how many): All / Selected / Own look / Has parts - a funnel button
    /// at the end of the search box that opens them as a menu.</summary>
    readonly FilterButton filterChips = new(Tr("All"), Tr("Selected"), Tr("Own look"), Tr("Has parts")) { Selected = 0, Dock = DockStyle.Right };
    int ListFilter => Math.Max(0, filterChips.Selected);
    /// <summary>"In: ..." next to the search box: narrows a search to a section or a category (only shown while searching).</summary>
    readonly ScopeButton scopeButton = new() { Dock = DockStyle.Right, Visible = false };
    /// <summary>The categories (English names) a list that mixes categories is narrowed to - from the "In:" button or the
    /// Category column's menu; empty = all. Cleared when a category or view is picked in the tree.</summary>
    readonly HashSet<string> catFilter = new(StringComparer.Ordinal);
    /// <summary>The categories in the list before <see cref="catFilter"/> (search hits, Your picks, a section), with how
    /// many rows each: for the "In:" button and the Category column's menu. In the tree's order.</summary>
    List<(Category Cat, int Count)> catHits = new();
    /// <summary>The list mixes categories (a search, Your picks, a whole section): the Category column shows and filters.</summary>
    bool MixedList => search.Text.Trim().Length > 0 || IsPicks || CurrentSection != null;
    /// <summary>Under the list when several rows are picked: what to do with all of them.</summary>
    readonly FlowLayoutPanel bulkBar = new() { Dock = DockStyle.Bottom, Height = 36, Visible = false, WrapContents = false, Padding = new Padding(2, 3, 0, 0) };
    readonly Label bulkCount = new() { AutoSize = true, Font = new Font(Loc.UiFont, 9.5f, FontStyle.Bold), Margin = new Padding(4, 7, 10, 0), UseMnemonic = false };
    /// <summary>Undo / redo: the setup (as JSON) before each stored change.</summary>
    readonly List<string> undo = new(), redo = new();
    string? lastSaved;
    DateTime lastUndoPoint;
    bool restoring;
    /// <summary>Ctrl+K: where it jumped lately (newest first).</summary>
    readonly List<(string Name, string Where, TreeNode Node, Entry? Item)> recentJumps = new();
    readonly FlatList list = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, ShowItemToolTips = true, HideSelection = false };
    readonly Label listInfo = new() { Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.DimGray };
    readonly TextBox logBox = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f), BackColor = SystemColors.Window };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 22, Padding = new Padding(4, 3, 0, 0), UseMnemonic = false };
    readonly Label installState = new() { Dock = DockStyle.Top, Height = 24, Padding = new Padding(4, 2, 0, 0), Font = new Font(Loc.UiFont, 9.5f, FontStyle.Bold), UseMnemonic = false };
    readonly List<Button> actionButtons = new();

    /// <summary>The picked category; null when a section (ITEMS / EVENTS / ENEMIES) is picked.</summary>
    Category? Current => catTree.SelectedNode?.Tag as Category;
    string? NodeTag => catTree.SelectedNode?.Tag as string;
    /// <summary>The picked section (ITEMS / EVENTS / ENEMIES), when a section node is picked.</summary>
    string? CurrentSection => NodeTag is string t && !t.StartsWith(Picks) ? t : null;
    /// <summary>The overview or one of its parts is picked.</summary>
    bool IsPicks => NodeTag?.StartsWith(Picks) == true;
    /// <summary>The overview part picked ("Enemies" under Your picks), null for the whole overview.</summary>
    string? PicksSection => NodeTag is string t && t.StartsWith(Picks + ":") ? t[(Picks.Length + 1)..] : null;

    readonly Panel infoBox = new() { Dock = DockStyle.Bottom, Height = 120 };
    /// <summary>Tag of the overview node at the top of the tree: everything ticked, from all categories.</summary>
    const string Picks = "\u0001picks";

    /// <summary>Every top node (Your picks, ITEMS, JUNK...); the tree shows one of them at a time, picked on the rail.</summary>
    readonly List<TreeNode> roots = new();
    /// <summary>The category tree's column: hidden on the Map page (its "Show" list picks what is listed), the map
    /// takes its room; <see cref="mainSplit"/> narrows to the rail meanwhile.</summary>
    Panel? catBox;
    SplitContainer? mainSplit;
    int splitBeforeMap;
    TreeNode? shownRoot;
    /// <summary>The node last picked under each top node: the rail goes back there.</summary>
    readonly Dictionary<TreeNode, TreeNode> lastIn = new();
    readonly FlowLayoutPanel rail = new() { Dock = DockStyle.Left, Width = 80, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(4, 8, 4, 0), BackColor = Ui.Panel };
    /// <summary>Bottom bar: "★ N selected".</summary>
    readonly FlowLayoutPanel tray = new() { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, Padding = new Padding(0, 0, 16, 0) };
    readonly LinkLabel picksLink = new() { AutoSize = true, Margin = new Padding(0, 10, 10, 0), Font = new Font(Loc.UiFont, 9.5f, FontStyle.Bold), LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Ui.Fg, ActiveLinkColor = Ui.Accent };
    /// <summary>The tree's contents are being swapped: its select events are not the user's.</summary>
    bool switchingRoot;
    readonly ToolStripMenuItem darkItem = new(Tr("Dark mode")) { CheckOnClick = true };
    readonly ToolStripMenuItem compactItem = new(Tr("Compact rows")) { CheckOnClick = true };
    /// <summary>View > Language: item names (and, later, the window's text) in one of the game's languages.</summary>
    readonly ToolStripMenuItem languageMenu = new(Tr("Language"));
    /// <summary>The list's sort: a column (-1 = the catalogue's own order) and the direction; a header click cycles
    /// up / down / off. Parts and ingredients stay under their row.</summary>
    MenuStrip? menu;
    int sortCol = -1;
    bool sortDesc;
    static readonly string[] ColumnNames = { Tr("Item"), Tr("Category"), Tr("Look (click to edit)"), Tr("Details") };
    /// <summary>The pop-up look editor (made the first time it opens).</summary>
    Form? lookPopup;
    Panel? lookPopupInside;
    /// <summary>The look editor docked on the window's right (settings.LookDocked), its splitter and the edge tab that
    /// opens / closes it (or, while the editor floats, docks it again).</summary>
    readonly Panel dockPanel = new() { Dock = DockStyle.Right, Visible = false, Padding = new Padding(4, 2, 2, 4) };
    readonly Panel dockInside = new() { Dock = DockStyle.Fill };
    readonly Splitter dockSplit = new() { Dock = DockStyle.Right, Width = 5, Visible = false, MinSize = 380, MinExtra = 300 };
    readonly SideTab dockTab = new() { Dock = DockStyle.Right, Width = 24 };
    /// <summary>The Look cell's words while the mouse is on it (the cell itself shows icons).</summary>
    readonly ToolTip lookTip = new();
    /// <summary>The Map page's "Random spawns" tick (<see cref="Project.MapNoRandom"/>).</summary>
    CheckBox? mapRandomBox;
    readonly ToolTip mapTip = new() { AutoPopDelay = 20000 };
    Action categoryPicked = () => { };

    /// <summary>"1.0", "1.0.1"... (the project's Version).</summary>
    public static string AppVersion
    {
        get
        {
            var v = typeof(MainForm).Assembly.GetName().Version ?? new Version(1, 0);
            return v.Build > 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }
    }

    /// <summary>The list row under a point, or null. While the list is being refilled ListView.HitTest can point at a
    /// row that isn't there yet and throws - nothing is under the mouse then.</summary>
    ListViewItem? RowAt(Point p)
    {
        if (filling) return null;
        try { return list.HitTest(p).Item; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>Messages from before the window was there (e.g. files moved to the data folder), shown in the log.</summary>
    public static readonly List<string> StartNotes = new();


    /// <summary>File name for the mod: no characters Windows forbids, no commas (the ini's archive list is
    /// comma-separated) and not starting like the game's own archives.</summary>
    public static string ArchiveName(string mod)
    {
        var n = string.Concat(mod.Trim().Split(Path.GetInvalidFileNameChars().Append(',').ToArray())).Trim().TrimEnd('.');
        if (n.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        if (n.Length == 0 || n.StartsWith("SeventySix", StringComparison.OrdinalIgnoreCase)) n = "ESPMaker" + n;
        return n + ".ba2";
    }

    public MainForm()
    {
        Text = Tr("ESP Maker ") + AppVersion;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { } // the exe's own icon
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 930);
        Width = Math.Min(Ui.S(1560), area.Width);
        Height = Math.Min(Ui.S(930), area.Height); // tall enough to list every category without scrolling
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font(Loc.UiFont, 9.5f);

        // left: categories, and what the picked one is
        // the rail picks the section (Your picks / Items / Junk / Events / Enemies); the tree lists only its categories
        var left = new Panel { Dock = DockStyle.Fill };
        catTree.ShowRootLines = false;
        catTree.ShowPlusMinus = false;
        catTree.BorderStyle = BorderStyle.None;
        catTree.ItemHeight = Ui.S(26);
        catTree.Indent = 4;
        catTree.DrawMode = TreeViewDrawMode.OwnerDrawAll;
        // every row is drawn by hand: without the tree's own double buffer a click repaints in visible steps (flicker)
        void TreeBuffer() => SendMessage(catTree.Handle, 0x112C, (IntPtr)0x0004, (IntPtr)0x0004); // TVM_SETEXTENDEDSTYLE, TVS_EX_DOUBLEBUFFER
        if (catTree.IsHandleCreated) TreeBuffer();
        catTree.HandleCreated += (_, _) => TreeBuffer();
        catTree.DrawNode += DrawCatNode;
        catTree.BeforeCollapse += (_, e) => { if (e.Node?.Parent == null) e.Cancel = true; }; // the shown section stays open
        catTree.AfterCollapse += (_, e) => GroupFolded(e.Node, true);
        catTree.AfterExpand += (_, e) => GroupFolded(e.Node, false);
        catTree.BeforeSelect += (_, e) =>
        {
            if (e.Node?.Tag is not CatGroup) return;
            // a sub-heading isn't picked: a click folds it, the arrow keys step over it to the next category
            e.Cancel = true;
            if (e.Action != TreeViewAction.ByKeyboard) return;
            bool down = catTree.SelectedNode == null || catTree.SelectedNode.Bounds.Top < e.Node.Bounds.Top;
            var next = down ? e.Node.NextVisibleNode : e.Node.PrevVisibleNode;
            while (next?.Tag is CatGroup) next = down ? next.NextVisibleNode : next.PrevVisibleNode;
            if (next != null) BeginInvoke(() => catTree.SelectedNode = next);
        };
        catDesc.ForeColor = Ui.Muted;
        infoBox.Controls.Add(catDesc);
        var catBox = this.catBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 8, 8, 8), BackColor = SystemColors.Window };
        catBox.Controls.Add(catTree);
        catBox.Controls.Add(infoBox);
        left.Controls.Add(catBox);
        left.Controls.Add(new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Ui.Line });
        // the rail's bottom: the mod manager, then Settings at the very bottom (not sections, so never shown as picked)
        var railBox = new Panel { Dock = DockStyle.Left, Width = rail.Width, BackColor = Ui.Panel };
        rail.Dock = DockStyle.Fill;
        modsButton.Set(Tr("Mod Manager"), 0, false);
        modsButton.ShortText = Tr("Mods");
        modsButton.Click += (_, _) => OpenModManager();
        new ToolTip().SetToolTip(modsButton, Tr("Mod manager: turn the game's mods on / off and set their load order"));
        settingsButton.Set(Tr("Settings"), 0, false);
        settingsButton.Click += (_, _) => OpenSettings();
        new ToolTip().SetToolTip(settingsButton, Tr("Settings") + " (" + Tr("Ctrl+,") + ")");
        railBox.Controls.Add(rail);
        mapButton.Set(Tr("Map"), 0, false);
        // a toggle: also the way back; from a "Show on map" preview: to the real map
        mapButton.Click += (_, _) => ToggleMap();
        new ToolTip().SetToolTip(mapButton, Tr("Where your picks are: the Pip-Boy map with their spots"));
        // raid helpers (user 2026-12-09): above Map, always visible (bottom-docked: added before Map = above it)
        raidsButton.Set(Tr("Raid helpers"), 0, false);
        raidsButton.Click += (_, _) => OpenRaidHelpers();
        new ToolTip().SetToolTip(raidsButton, Tr("Raid helpers: the Gleaming Depths objectives easier to hit and to pick up"));
        var raidsHolder = new Panel { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(4, 0, 4, 0), BackColor = Ui.Panel };
        raidsHolder.Controls.Add(raidsButton);
        railBox.Controls.Add(raidsHolder);
        var mapHolder = new Panel { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(4, 0, 4, 0), BackColor = Ui.Panel };
        mapHolder.Controls.Add(mapButton);
        railBox.Controls.Add(mapHolder);
        // "Mod Manager" takes two lines in the narrow rail: a taller holder
        var modsHolder = new Panel { Dock = DockStyle.Bottom, Height = 82, Padding = new Padding(4, 0, 4, 4), BackColor = Ui.Panel };
        modsHolder.Controls.Add(modsButton);
        railBox.Controls.Add(modsHolder);
        var settingsHolder = new Panel { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(4, 0, 4, 8), BackColor = Ui.Panel };
        settingsHolder.Controls.Add(settingsButton);
        railBox.Controls.Add(settingsHolder); // added last: docks at the very bottom
        railTools = new[] { raidsHolder, mapHolder, modsHolder, settingsHolder };
        raidsHolder.Paint += (_, e) =>
        {
            if (!railShort) return; // squeezed together: a line keeps the sections and the tools apart
            using var pen = new Pen(Ui.Line);
            e.Graphics.DrawLine(pen, Ui.S(8), 0, raidsHolder.Width - Ui.S(8), 0);
        };
        railBox.Resize += (_, _) => FitRail();
        left.Controls.Add(railBox);
        left.Resize += (_, _) => FitInfo();

        // middle: search + item list (click a row: its look on the right)
        var middle = listArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8) };
        // one row: the search box takes the room, the filter funnel at its end (Select all / Deselect all are the tick box
        // in the list's header; no Category look button - a click on the category opens its look - user, 2026-11-24: the old row wrapped to three)
        var top = new Panel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(0, 2, 0, 6) };
        search.Dock = DockStyle.Fill;
        // a ListView with checkboxes also flips the box on double-click; only a click on the box itself should
        bool doubleClick = false;
        list.DoubleClick += (_, _) =>
        {
            doubleClick = false;
            if (list.FocusedItem?.Tag is Entry en && Expandable(en)) ToggleRows(en); // open / close its parts or ingredients
            else if (list.FocusedItem?.Tag is GroupRow gr) ToggleGroup(gr);
        };
        list.MouseDown += (_, e) => doubleClick = e.Clicks > 1;
        list.ItemCheck += (_, e) => { if (doubleClick && !filling || list.Items[e.Index].Tag is Category) e.NewValue = e.CurrentValue; };
        list.MouseUp += (_, _) => doubleClick = false;
        // partly ticked rows get a mixed box (Windows list boxes only know ticked / unticked)
        list.OwnerDraw = true;
        list.DrawColumnHeader += (_, e) =>
        {
            // the first column: a tick box for every shown row (was Select all / Deselect all - user, 2026-11-24)
            bool first = e.ColumnIndex == 0;
            if (!Ui.Dark && !first) { e.DrawDefault = true; return; }
            if (Ui.Dark)
            {
                using (var bg = new SolidBrush(Ui.Panel)) e.Graphics.FillRectangle(bg, e.Bounds);
                using var line = new Pen(Ui.Line);
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + Ui.S(4), e.Bounds.Right - 1, e.Bounds.Bottom - Ui.S(5));
            }
            else e.DrawBackground();
            var text = Rectangle.Inflate(e.Bounds, -Ui.S(6), 0);
            if (first)
            {
                var state = HeaderTick() switch
                {
                    CheckState.Checked => System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal,
                    CheckState.Indeterminate => System.Windows.Forms.VisualStyles.CheckBoxState.MixedNormal,
                    _ => System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal,
                };
                var box = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
                int inset = RowTextInset();
                int bx = e.Bounds.Left + Math.Max(2, (inset - box.Width) / 2);
                CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(bx, e.Bounds.Top + (e.Bounds.Height - box.Height) / 2), state);
                text = Rectangle.FromLTRB(e.Bounds.Left + inset, e.Bounds.Top, e.Bounds.Right - Ui.S(6), e.Bounds.Bottom);
            }
            // the first column's name says how many shown rows are ticked: "Item · 12 / 13" (was the line above the title)
            var label = e.Header?.Text;
            if (first && ShownCount() is (int on, int all) && all > 0) label += $"  ·  {on} / {all}";
            TextRenderer.DrawText(e.Graphics, label, list.Font, text, Ui.Dark ? Ui.Muted : SystemColors.ControlText, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        list.DrawItem += (_, e) => { };
        list.DrawSubItem += (_, e) =>
        {
            // every cell drawn here (none by Windows), so each column ends in the same thin line on every row
            if (e.Item == null) { e.DrawDefault = true; return; }
            var en = e.Item.Tag as Entry;
            bool selected = e.Item.Selected, lit = selected && list.Focused;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var colRect = e.ColumnIndex == 0 ? new Rectangle(e.Item.Bounds.Left, e.Bounds.Top, list.Columns[0].Width, e.Bounds.Height) : e.Bounds;
            void Separator()
            {
                using var pen = new Pen(Ui.ToTheme(Ui.Line));
                e.Graphics.DrawLine(pen, colRect.Right - 1, colRect.Top, colRect.Right - 1, colRect.Bottom);
            }
            // the look cell is a button: a "›" on every row, "Edit ›" and a lit cell under the mouse
            bool lookHot = e.ColumnIndex == 2 && hoverLink == (e.ItemIndex, 2);
            string hint = e.Item.Tag is Category ? "" : lookHot ? Tr("Edit ›") : "›";
            int hintW = e.ColumnIndex == 2 ? TextRenderer.MeasureText(e.Graphics, hint, list.Font, Size.Empty, flags).Width + Ui.S(8) : 0;
            var cellBg = selected ? (list.Focused ? SystemColors.Highlight : Ui.Sel) : lookHot ? Ui.Hover : list.BackColor;
            void EditHint()
            {
                if (e.ColumnIndex != 2) return;
                TextRenderer.DrawText(e.Graphics, hint, list.Font, Rectangle.FromLTRB(e.Bounds.Right - hintW, e.Bounds.Top, e.Bounds.Right - Ui.S(6), e.Bounds.Bottom),
                                      lit ? SystemColors.HighlightText : lookHot ? Ui.Accent : Ui.Muted, flags | TextFormatFlags.Right);
            }
            if (e.ColumnIndex != 0 && e.ColumnIndex != 2 || e.ColumnIndex == 2 && e.SubItem?.Tag is not LookIcons.Cell)
            {
                // plain text (category, details; a part row's look)
                using (var bg = new SolidBrush(cellBg)) e.Graphics.FillRectangle(bg, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.SubItem?.Text, list.Font, Rectangle.FromLTRB(e.Bounds.Left + Ui.S(6), e.Bounds.Top, e.Bounds.Right - Ui.S(4) - hintW, e.Bounds.Bottom),
                                      lit ? SystemColors.HighlightText : e.SubItem?.ForeColor ?? list.ForeColor, flags | TextFormatFlags.EndEllipsis);
                EditHint();
                Separator();
                return;
            }
            if (e.ColumnIndex == 2)
            {
                // the look (an ingredient's: each of its looks in its own colour)
                using (var bg = new SolidBrush(cellBg)) e.Graphics.FillRectangle(bg, e.Bounds);
                int x = e.Bounds.Left + Ui.S(4), right = e.Bounds.Right - Ui.S(4) - hintW;
                // a little picture of the look (as the look tiles draw it), the "OWN" badge, then one icon per feature
                // (user, 2026-11-20: the words got too long); all faded when it just follows the category
                var lc = (LookIcons.Cell)e.SubItem!.Tag!;
                int side = e.Bounds.Height - 4, start = x;
                var pic = new Rectangle(x, e.Bounds.Top + 2, side, side);
                ItemFinder.PresetTiles.DrawStyle(e.Graphics, lc.Looks[0].Style, pic);
                x = LookIcons.Draw(e.Graphics, lc, pic.Right + Ui.S(6), right, e.Bounds, list.Font, lit, SystemColors.HighlightText);
                if (!lc.Looks.Any(l => l.Own))
                    using (var fade = new SolidBrush(Color.FromArgb(Ui.Dark ? 110 : 75, cellBg))) // lighter on the white list: pale looks vanished e.Graphics.FillRectangle(fade, Rectangle.FromLTRB(start, e.Bounds.Top, Math.Min(x, right), e.Bounds.Bottom));
                EditHint();
                Separator();
                return;
            }
            if (e.Item.Tag is Category cat)
            {
                // a category found by the search: its icon where the tick box would be, its name in bold
                var cr = e.Item.Bounds;
                var ccell = new Rectangle(cr.Left, cr.Top, list.Columns[0].Width, cr.Height);
                using (var bg = new SolidBrush(selected ? (list.Focused ? SystemColors.Highlight : Ui.Sel) : list.BackColor)) e.Graphics.FillRectangle(bg, ccell);
                var lab = e.Item.GetBounds(ItemBoundsPortion.Label);
                int side = Math.Min(Ui.S(16), cr.Height - 2);
                var fg = lit ? SystemColors.HighlightText : list.ForeColor;
                CatIcons.Draw(e.Graphics, cat, new RectangleF(ccell.Left + Math.Max(1, (lab.Left - ccell.Left - side) / 2), cr.Top + (cr.Height - side) / 2f, side, side), fg);
                using var bold = new Font(list.Font, FontStyle.Bold);
                TextRenderer.DrawText(e.Graphics, e.Item.Text, bold, new Rectangle(lab.Left, cr.Top, ccell.Right - 4 - lab.Left, cr.Height), fg,
                                      TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                Separator();
                return;
            }
            var badge = en != null ? PartsBadge(en) : null;
            var row = e.Item.Bounds;
            var cell = new Rectangle(row.Left, row.Top, list.Columns[0].Width, row.Height);
            using (var bg = new SolidBrush(selected ? (list.Focused ? SystemColors.Highlight : Ui.Sel) : list.BackColor)) e.Graphics.FillRectangle(bg, cell);
            // the box drawn by hand: partly ticked rows get a mixed one (Windows list boxes only know ticked / unticked)
            var state = en != null && MixedBox(en) || e.Item.Tag is GroupRow gr0 && GroupState(gr0) == CheckState.Indeterminate ? System.Windows.Forms.VisualStyles.CheckBoxState.MixedNormal
                      : e.Item.Checked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal;
            var box = CheckBoxRenderer.GetGlyphSize(e.Graphics, state);
            var label = e.Item.GetBounds(ItemBoundsPortion.Label);
            int bx = cell.Left + Math.Max(2, (label.Left - cell.Left - box.Width) / 2);
            CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(bx, row.Top + (row.Height - box.Height) / 2), state);
            var badgeRect = badge != null ? LinkRect(cell, badge) : new Rectangle(cell.Right, row.Top, 0, row.Height);
            // shares its 3D model with other things: they light up with it (the tooltip says which)
            int shared = en != null && en.Group == null ? twins.GetValueOrDefault(en.Id)?.Count ?? 0 : 0;
            int nameEnd = badgeRect.Left;
            if (shared > 0)
            {
                var mark = Tf("+{0} shared", shared);
                int mw = TextRenderer.MeasureText(e.Graphics, mark, SharedFont).Width;
                var markRect = new Rectangle(badgeRect.Left - mw - 2, row.Top, mw, row.Height);
                TextRenderer.DrawText(e.Graphics, mark, SharedFont, markRect, lit ? SystemColors.HighlightText : Ui.Muted, flags);
                nameEnd = markRect.Left; // the name stops before it
            }
            var text = new Rectangle(label.Left, row.Top, nameEnd - 4 - label.Left, row.Height);
            TextRenderer.DrawText(e.Graphics, e.Item.Text, e.Item.Font ?? list.Font, text, lit ? SystemColors.HighlightText : e.Item.ForeColor,
                                  TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (badge != null) DrawLink(e.Graphics, badge, badgeRect, hoverLink == (e.ItemIndex, 0), lit);
            Separator();
        };
        // the links: a hand over them, underlined
        list.MouseMove += (_, e) =>
        {
            var hitItem = RowAt(e.Location);
            (int, int)? now = null;
            if (hitItem != null)
                if (LinkAt(hitItem, 0) is Rectangle r && r.Contains(e.Location)) now = (hitItem.Index, 0);
                else if (hitItem.Tag is not Category && hitItem.SubItems.Count > 2 && list.Columns[2].Width > 0 && hitItem.SubItems[2].Bounds.Contains(e.Location)) now = (hitItem.Index, 2);
            if (now == hoverLink) return;
            var old = hoverLink;
            hoverLink = now;
            list.Cursor = now != null ? Cursors.Hand : Cursors.Default;
            // the look cell shows icons: its words come up under the mouse
            if (now is (int ti, 2) && list.Items[ti].SubItems[2].Text is { Length: > 0 } words)
                lookTip.Show(words.Replace("■ ", ""), list, e.X + 14, e.Y + 20, 10000);
            else lookTip.Hide(list);
            foreach (var h in new[] { old, now })
                if (h is (int i, _) && i < list.Items.Count) list.Invalidate(list.Items[i].Bounds);
        };
        list.MouseLeave += (_, _) =>
        {
            if (hoverLink is (int i, _) && i < list.Items.Count) list.Invalidate(list.Items[i].Bounds);
            hoverLink = null;
            lookTip.Hide(list);
            list.Cursor = Cursors.Default;
        };
        // a click on a row: Wine / Proton (Steam Deck) doesn't reliably send the list's click notice, so the press is
        // remembered here and handled on whichever comes first, the click or the release (user, 2026-11-16)
        MouseEventArgs? press = null;
        list.MouseDown += (_, e) =>
        {
            press = e.Clicks == 1 ? e : null;
            // right-click on a row that isn't picked yet: pick it (Windows does, Wine may not), so the menu has something
            if (e.Button == MouseButtons.Right && RowAt(e.Location) is ListViewItem rli && !rli.Selected)
            {
                if (Control.ModifierKeys == Keys.None) list.SelectedItems.Clear();
                rli.Selected = rli.Focused = true;
            }
        };
        void RowClicked()
        {
            if (press is not MouseEventArgs e) return;
            press = null;
            if (e.Button == MouseButtons.Left && Control.ModifierKeys == Keys.None && RowAt(e.Location) is ListViewItem pick && !pick.Selected)
            {
                list.SelectedItems.Clear();
                pick.Selected = pick.Focused = true;
            }
            RowClick(e);
        }
        list.MouseClick += (_, _) => RowClicked();
        list.MouseUp += (_, _) => BeginInvoke(RowClicked);
        void RowClick(MouseEventArgs e)
        {
            var hitItem = RowAt(e.Location);
            // a category found by the search: open it
            if (e.Button == MouseButtons.Left && hitItem?.Tag is Category hc) { BeginInvoke(() => OpenCategory(hc)); return; }
            // a click on the look: edit it in the pop-up next to it
            if (e.Button == MouseButtons.Left && hitItem != null && hitItem.SubItems.Count > 2 && hitItem.SubItems[2].Bounds.Contains(e.Location)
                && list.Columns[2].Width > 0 && Control.ModifierKeys == Keys.None)
            {
                BeginInvoke(EditLookOfSelection);
                return;
            }
            // (a plain click on a row or part row only picks it now - user, 2026-11-20: the editor kept popping up while
            //  arrowing through the list; the docked panel / open pop-up follows the picked row)
            if (e.Button == MouseButtons.Left && hitItem?.Tag is GroupRow gr)
            {
                // the arrow in front of "Body" / "Armour & clothing" (indented like the part rows)
                var gl = hitItem.GetBounds(ItemBoundsPortion.Label);
                int arrow = gl.Left + TextRenderer.MeasureText(GroupIndent, list.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                if (e.X >= arrow - Ui.S(4) && e.X < arrow + Ui.S(20)) ToggleGroup(gr);
                return;
            }
            if (e.Button != MouseButtons.Left || hitItem?.Tag is not Entry en) return;
            // "8 parts ›": open / close the parts under the row
            if (LinkAt(hitItem, 0) is Rectangle badge && badge.Contains(e.Location)) { ToggleRows(en); return; }
            var label = hitItem.GetBounds(ItemBoundsPortion.Label);
            if (Expandable(en) && e.X >= label.Left && e.X < label.Left + Ui.S(20)) { ToggleRows(en); return; } // the ► / ▼ in front of the name (the box is left of it)
        }
        list.KeyDown += (_, e) =>
        {
            if (list.FocusedItem?.Tag is Category kc && e.KeyCode == Keys.Enter) { e.Handled = true; BeginInvoke(() => OpenCategory(kc)); return; }
            if (list.FocusedItem?.Tag is GroupRow gr)
            {
                if (e.KeyCode == Keys.Right && !GroupOpen(gr) || e.KeyCode == Keys.Left && GroupOpen(gr) || e.KeyCode == Keys.Enter) { ToggleGroup(gr); e.Handled = true; }
                return;
            }
            if (list.FocusedItem?.Tag is not Entry en || !Expandable(en)) return;
            bool open = expanded.Contains(en.Id);
            if (e.KeyCode == Keys.Right && !open || e.KeyCode == Keys.Left && open || e.KeyCode == Keys.Enter) { ToggleRows(en); e.Handled = true; }
        };
        // right-click: copy / paste looks, tick / untick, back to the category's look
        var rowMenu = new ContextMenuStrip();
        var copyItem = new ToolStripMenuItem(Tr("Copy look"), null, (_, _) => CopyLook()) { ShortcutKeyDisplayString = Tr("Ctrl+C") };
        var pasteItem = new ToolStripMenuItem(Tr("Paste look"), null, (_, _) => PasteLook()) { ShortcutKeyDisplayString = Tr("Ctrl+V") };
        var tickItem = new ToolStripMenuItem(Tr("Select"), null, (_, _) => TickSelected(true));
        var untickItem = new ToolStripMenuItem(Tr("Deselect"), null, (_, _) => TickSelected(false));
        var sameItem = new ToolStripMenuItem(Tr("Use the category's look"), null, (_, _) =>
        {
            if (SelectedPartRows() is { Count: > 0 } parts) { PartsBackToItem(parts); return; }
            ResetColours(); ShowInspector();
        });
        var editItem = new ToolStripMenuItem(Tr("Edit look..."), null, (_, _) => EditLookOfSelection()) { Font = new Font(Font, FontStyle.Bold) };
        // the look panel on its Map view (user 2026-12-06: no preview mode on the Map page; that page is your map)
        var mapItem = new ToolStripMenuItem(Tr("Show on map"), null, (_, _) => { inspector.ShowMapView(true); EditLookOfSelection(); });
        rowMenu.Items.AddRange(new ToolStripItem[] { editItem, mapItem, new ToolStripSeparator(), copyItem, pasteItem, sameItem, new ToolStripSeparator(), tickItem, untickItem });
        list.ContextMenuStrip = rowMenu;
        rowMenu.Opening += (_, e) =>
        {
            var sel = SelectedEntries();
            bool partRow = sel.Count == 0 && list.SelectedItems.Cast<ListViewItem>().Any(li => li.Tag is PartRow);
            foreach (var mi in new[] { copyItem, pasteItem, tickItem, untickItem }) mi.Visible = !partRow;
            mapItem.Enabled = index != null;
            rowMenu.Items.OfType<ToolStripSeparator>().Last().Visible = !partRow;
            if (partRow)
            {
                // a part row (one brahmin type): its own look, or back to the item's (was missing: a part look on the
                // field carrot kept glowing through walls while the item said Bright, X-ray off - user 2026-11-19)
                editItem.Text = Tr("Edit look...");
                sameItem.Text = Tr("Use the item's look");
                sameItem.Enabled = SelectedPartRows().Any(p => project.PartLooks.GetValueOrDefault(p.Entry.Id)?.ContainsKey(p.Model) == true);
                return;
            }
            if (sel.Count == 0) { e.Cancel = true; return; }
            string n = sel.Count > 1 ? Tf(" {0} items", sel.Count) : "";
            editItem.Text = sel.Count > 1 ? Tf("Edit look of {0} items...", sel.Count) : Tr("Edit look...");
            copyItem.Enabled = sel.Count == 1 && Leaves(sel[0]).Any();
            copyItem.Text = copyItem.Enabled ? Tf("Copy look of {0}", sel[0].Name) : Tr("Copy look (click one item)");
            pasteItem.Enabled = copiedLook != null;
            pasteItem.Text = copiedLook != null ? Tf("Paste look of {0}{1}", copiedFrom, (sel.Count > 1 ? Tr(" onto") + n : "")) : Tr("Paste look (copy one first)");
            bool recipeRows = sel.All(x => x.Id.StartsWith("recipe:"));
            sameItem.Text = recipeRows ? Tf("Use the {0} look", Loc.Name(Catalog.XpRecipes)) : Tr("Use the category's look");
            sameItem.Enabled = recipeRows ? sel.SelectMany(Leaves).Any(x => !project.RecipeLooks.Contains(x.Id))
                                          : sel.SelectMany(Leaves).Any(x => project.Overrides.ContainsKey(x.Id));
            tickItem.Text = Tr("Select") + n; untickItem.Text = Tr("Deselect") + n;
            tickItem.Enabled = sel.Any(x => !IsTicked(x) || IsPartial(x));
            untickItem.Enabled = sel.Any(IsTicked);
        };
        list.KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.C) { CopyLook(); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.V) { PasteLook(); e.Handled = true; }
        };
        // the picked rows' look in the panel (after the selection settles: a click sends several events)
        var pickTimer = new System.Windows.Forms.Timer { Interval = 80 };
        pickTimer.Tick += (_, _) =>
        {
            pickTimer.Stop();
            ShowInspector();
            int n = list.SelectedItems.Cast<ListViewItem>().Count(li => li.Tag is Entry);
            bulkCount.Text = Tf("{0} picked:", n);
            bulkBar.Visible = n > 1;
        };
        list.SelectedIndexChanged += (_, _) => { if (!filling) { pickTimer.Stop(); pickTimer.Start(); } };
        new ToolTip().SetToolTip(filterChips, Tr("Show: all, only selected, only own looks, or only items with parts"));
        new ToolTip().SetToolTip(scopeButton, Tr("Search only in a section or category (e.g. berry in Plants)"));
        // docked from the last added: the funnel at the right, a gap, "In: ..." (while searching), a gap, the search box fills the rest
        top.Controls.Add(search);
        top.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        top.Controls.Add(scopeButton);
        top.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 6 });
        top.Controls.Add(filterChips);
        scopeButton.Picked += scope =>
        {
            catFilter.Clear();
            if (scope.StartsWith("cat:")) catFilter.Add(scope[4..]);
            else if (scope.StartsWith("sec:")) catFilter.UnionWith(cats.Where(c => c.Section == scope[4..]).Select(c => c.Name));
            keepShown.Clear(); FillList();
        };
        // several rows picked: one bar for all of them
        Button BulkButton(string text, Action act)
        {
            var b = new Button { Text = text, AutoSize = true, Height = 28, Margin = new Padding(0, 1, 6, 0) };
            b.Click += (_, _) => act();
            return b;
        }
        bulkBar.Controls.AddRange(new Control[]
        {
            bulkCount,
            BulkButton(Tr("Edit look..."), EditLookOfSelection),
            BulkButton(Tr("Use the category's look"), () => { ResetColours(); ShowInspector(); }),
            BulkButton(Tr("Select"), () => TickSelected(true)),
            BulkButton(Tr("Deselect"), () => TickSelected(false)),
        });
        bulkBar.BackColor = Ui.Panel;
        list.Columns.Add(ColumnNames[0], Ui.S(300));
        list.Columns.Add(ColumnNames[1], Ui.S(150));
        list.Columns.Add(ColumnNames[2], Ui.S(230));
        list.Columns.Add(ColumnNames[3], Ui.S(360));
        list.ColumnClick += (_, e) =>
        {
            // the header's tick box: tick every shown row, or untick them all when they all are
            if (e.Column == 0 && OnHeaderTick(list.PointToClient(Cursor.Position)))
            {
                if (!actionButtons.All(b => b.Enabled)) return; // busy (building)
                TickShown(HeaderTick() != CheckState.Checked);
                return;
            }
            // the Category column (shown when the list mixes categories): a menu to sort or to show only some categories
            if (e.Column == 1 && MixedList) { CategoryColumnMenu(); return; }
            if (sortCol != e.Column) (sortCol, sortDesc) = (e.Column, false);
            else if (!sortDesc) sortDesc = true;
            else sortCol = -1;
            ColumnTexts();
            FillList();
        };
        list.Resize += (_, _) => { if (list.Columns.Count > 3) list.Columns[3].Width = -2; };
        middle.Controls.Add(list);
        middle.Controls.Add(bulkBar);
        middle.Controls.Add(listInfo);
        // a narrow list (the look panel docked wide): the line wraps, as tall as its text
        void FitInfo() => listInfo.Height = Math.Max(22, TextRenderer.MeasureText(listInfo.Text, listInfo.Font, new Size(Math.Max(50, listInfo.Width), 1000), TextFormatFlags.WordBreak).Height + 4);
        listInfo.TextChanged += (_, _) => FitInfo();
        listInfo.Resize += (_, _) => FitInfo();
        middle.Controls.Add(top);
        // above the list: the category's name (no "Section · 12 of 13 selected" line above it - the tree shows both; user 2026-11-24)
        catTitle.Font = new Font(Loc.UiFont, 13f, FontStyle.Bold);
        catTitle.Dock = DockStyle.Fill;
        catTitle.ForeColor = Ui.Fg;
        var titleRow = new Panel { Dock = DockStyle.Top, Height = 30 };
        titleRow.Controls.Add(catTitle);
        middle.Controls.Add(titleRow);

        // right: the look of whatever is picked
        inspector.LookEdited += LookEdited;
        inspector.OwnSwitched += OwnSwitched;
        inspector.TickSwitched += TickSwitched;
        inspector.ResetClicked += ResetLook;
        inspector.MapClicked += () => ShowOnMap(inspPart is PartRow mp ? new List<Entry> { mp.Entry } : inspItems);
        inspector.MapAddClicked += LookMapAdd;
        inspector.MapMenuClicked += (b, at) =>
        {
            var items = inspPart is PartRow dp ? new List<Entry> { dp.Entry } : inspItems;
            if (items.Count > 0) DotColourMenu(items, mapActions: true).Show(b, at);
        };
        inspector.MapMode = settings.LookMap;
        inspector.MapModeChanged += on => { settings.LookMap = on; settings.Save(); };
        inspector.RandomSpawnsChanged += on => SetMapRandom(on);
        inspector.PreviewPicked += e => { if (game != null) inspector.View.Show(game, e, inspector.Editor.Value, project.KeepOtherMods); };
        // the 3D view: other selected items to compare, plain junk to scatter, the last build's look (A/B)
        ModelView.TickedItems = () => cats.SelectMany(c => c.Entries.Where(e => e.Group == null && !e.JunkCopy && e.Models.Count > 0 && IsTicked(e)).Select(e => (c, e)))
            .GroupBy(t => t.e.Id).Select(g => g.First())
            .Select(t => new ModelView.CompareItem(t.e, t.c.Name, project.StyleOf(t.e, t.c),
                                                  (IReadOnlySet<string>?)project.OffParts.GetValueOrDefault(t.e.Id) ?? new HashSet<string>())).ToList();
        ModelView.JunkItems = () => cats.Where(c => c.Section == "JUNK").SelectMany(c => c.Entries).Where(e => !e.JunkCopy && e.Group == null && e.Models.Count == 1);

        // the look editor: a pop-up next to the clicked look
        var centre = new Panel { Dock = DockStyle.Fill };
        centre.Controls.Add(middle);
        BuildMapPage();
        centre.Controls.Add(mapPage);
        BuildLookDock(centre);
        // the pop-up stays open while rows are clicked in the window: it shows the picked row's look (✕ / Esc close it)
        var split = mainSplit = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(left);
        split.Panel2.Controls.Add(centre);

        // bottom: whether the game shows the current choices, and the one button that makes it so
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(10, 6, 10, 6) };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.RightToLeft };
        var install = buildButton = new Button { Text = Tr("Build && save"), AutoSize = true, Height = 32, Padding = new Padding(14, 0, 14, 0), Font = new Font(Font, FontStyle.Bold) };
        install.Click += (_, _) => BuildSave();
        var import = new Button { Text = Tr("Import .ba2..."), AutoSize = true, Height = 32 };
        import.Click += (_, _) => ImportBa2();
        gameItem.Click += (_, _) => PickGameFolder();
        keepItem.CheckOnClick = true;
        keepItem.CheckedChanged += (_, _) => { if (!filling) { project.KeepOtherMods = keepItem.Checked; Save(); } };
        keepItem.ToolTipText = Tr("On: if another mod (e.g. another ESP mod) already changed an item's model, keep its changes and add the glow/beam on top.\nOff: start from the game's original model - for those items this mod's look replaces the other mod's.");
        // the menu bar (was the "More" button); shortcuts are only shown - the window's KeyDown handles them,
        // so Ctrl+Z / Ctrl+C still work normally while typing in a box
        static ToolStripMenuItem Menu(string text, params ToolStripItem[] items) { var m = new ToolStripMenuItem(text); m.DropDownItems.AddRange(items); return m; }
        static ToolStripMenuItem Item(string text, Action act, string? keys = null) => new(text, null, (_, _) => act()) { ShortcutKeyDisplayString = keys };
        var logItem = Item(Tr("Show log"), () => logPanel.Visible = !logPanel.Visible);
        logPanel.VisibleChanged += (_, _) => logItem.Checked = logPanel.Visible;
        var menuBar = new MenuStrip { Dock = DockStyle.Top, Padding = new Padding(4, 2, 0, 2), Font = new Font(Loc.UiFont, 9.5f) };
        menuBar.Items.AddRange(new ToolStripItem[]
        {
            // (user 2026-12-06: four menus as in most Windows apps - File = the project and the app, Settings at its foot;
            // View = where you are; the Options menu is gone, Compact rows / Language are in Settings only)
            Menu(Tr("&File"),
                Item(Tr("New project..."), StartEmpty),
                Item(Tr("Open project..."), LoadSetup, Tr("Ctrl+O")),
                Item(Tr("Save project..."), SaveSetup, Tr("Ctrl+S")),
                new ToolStripSeparator(),
                Item(Tr("Copy the selected item list"), CopyItemList),
                Item(Tr("Save the selected item list..."), SaveItemList),
                new ToolStripSeparator(),
                Item(Tr("Import .ba2..."), ImportBa2),
                Item(Tr("Build && save"), () => BuildSave(), Tr("Ctrl+B")),
                new ToolStripSeparator(),
                Item(Tr("Open the output folder"), () => { Directory.CreateDirectory(OutputDir); Process.Start("explorer.exe", OutputDir); }),
                Item(Tr("Uninstall from the game..."), Uninstall),
                new ToolStripSeparator(),
                Item(Tr("Settings..."), OpenSettings, Tr("Ctrl+,")),
                new ToolStripSeparator(),
                Item(Tr("Exit"), Close, "Alt+F4")),
            Menu(Tr("&Edit"),
                Item(Tr("Undo"), () => UndoRedo(true), Tr("Ctrl+Z")),
                Item(Tr("Redo"), () => UndoRedo(false), Tr("Ctrl+Y")),
                new ToolStripSeparator(),
                Item(Tr("Copy look"), CopyLook, Tr("Ctrl+C")),
                Item(Tr("Paste look"), PasteLook, Tr("Ctrl+V")),
                new ToolStripSeparator(),
                Item(Tr("Search"), () => search.Focus(), Tr("Ctrl+F")),
                Item(Tr("Jump to..."), () => QuickJump(), Tr("Ctrl+K")),
                new ToolStripSeparator(),
                Item(Tr("Add presets..."), RunPresets),
                Item(Tr("Colour by priority..."), PriorityColours)),
            Menu(Tr("&View"),
                Item(Tr("Map"), ToggleMap, Tr("Ctrl+M")),
                Item(Tr("Mod manager..."), OpenModManager),
                Item(Tr("Look editor"), ToggleLook, Tr("Ctrl+L")),
                new ToolStripSeparator(), logItem, darkItem),
            // the other options live in the Settings window (2026-12-05); keepItem, gameItem, onlineItem, rulesInfo,
            // compactItem and languageMenu stay as objects - the Settings window drives them, so their handlers stay the
            // one place that applies a change
            Menu(Tr("&Help"), Item(Tr("Show the tour..."), () => { using var t = new Tutorial(Font); t.ShowDialog(this); }),
                new ToolStripSeparator(), Item(Tr("Check for item list updates"), () => _ = CheckRules(true))),
        });
        MainMenuStrip = menuBar;
        menu = menuBar;
        darkItem.Checked = settings.Dark;
        darkItem.CheckedChanged += (_, _) => { settings.Dark = darkItem.Checked; settings.Save(); ApplyTheme(); };
        compactItem.Checked = settings.Compact;
        compactItem.CheckedChanged += (_, _) => { settings.Compact = compactItem.Checked; settings.Save(); ApplyDensity(); };
        foreach (var (code, name) in Loc.Languages.Prepend(("auto", Tr("Same as the game"))))
        {
            var li = new ToolStripMenuItem(name) { Tag = code };
            li.Click += (_, _) => SetLanguage(code);
            languageMenu.DropDownItems.Add(li);
            if (code == "auto") languageMenu.DropDownItems.Add(new ToolStripSeparator());
        }
        languageMenu.DropDownOpening += (_, _) =>
        {
            foreach (var li in languageMenu.DropDownItems.OfType<ToolStripMenuItem>()) li.Checked = (string)li.Tag! == settings.Language;
        };
        var logLink = new LinkLabel { Text = Tr("Show log"), AutoSize = true, Padding = new Padding(0, 8, 12, 0) };
        logLink.LinkClicked += (_, _) => { logPanel.Visible = !logPanel.Visible; logLink.Text = logPanel.Visible ? Tr("Hide log") : Tr("Show log"); };
        logPanel.VisibleChanged += (_, _) => logLink.Text = logPanel.Visible ? Tr("Hide log") : Tr("Show log");
        actions.Controls.AddRange(new Control[] { install, import, logLink });
        installState.Dock = DockStyle.Fill;
        installState.TextAlign = ContentAlignment.MiddleLeft;
        picksLink.LinkClicked += (_, _) => { if (roots.Count > 0) SelectNode(roots[0]); };
        tray.Controls.Add(picksLink);
        bottom.Controls.Add(installState);
        bottom.Controls.Add(tray);
        bottom.Controls.Add(actions);
        logPanel.Controls.Add(logBox);
        actionButtons.AddRange(new[] { install, import });

        Controls.Add(split);
        Controls.Add(logPanel);
        Controls.Add(bottom);
        Controls.Add(status);
        status.Controls.Add(notice);
        notice.LinkClicked += (_, _) => noticeClick();
        onlineItem.Checked = settings.OnlineRules == true;
        onlineItem.CheckedChanged += (_, _) => { settings.OnlineRules = onlineItem.Checked; settings.Save(); };
        onlineItem.ToolTipText = Tr("When ESP Maker starts, it downloads one text file with item list updates from GitHub and asks Nexus Mods for the newest versions of your mods that come from Nexus (it sends only their Nexus mod numbers).");
        ShowRulesInfo();
        Controls.Add(menuBar); // added last: docks above everything
        Ui.ScaleTree(this); // built in 100 % pixels: to the screen's display scale
        Ui.Scaled(inspector); // (not in the window yet: it goes into the docked panel or the pop-up when opened)
        Load += (_, _) => { RestoreWindow(split); ApplyTheme(); ApplyDensity(); _ = LoadGameAsync(); };
        FormClosing += (_, _) => RememberWindow(split);

        // Ctrl+F: the search, which looks through everything; Ctrl+K: jump to a category or item by name
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode == Keys.F) { search.Focus(); search.SelectAll(); e.Handled = e.SuppressKeyPress = true; }
            if (e.Control && e.KeyCode == Keys.K) { e.Handled = e.SuppressKeyPress = true; QuickJump(); }
            if (e.Control && e.KeyCode == Keys.L) { e.Handled = e.SuppressKeyPress = true; ToggleLook(); }
            if (e.Control && e.KeyCode == Keys.Oemcomma) { e.Handled = e.SuppressKeyPress = true; OpenSettings(); }
            // the File / View menus' shortcuts (2026-12-06)
            if (e.Control && !e.Shift && !e.Alt && e.KeyCode is Keys.O or Keys.S or Keys.B or Keys.M)
            {
                e.Handled = e.SuppressKeyPress = true;
                switch (e.KeyCode)
                {
                    case Keys.O: LoadSetup(); break;
                    case Keys.S: SaveSetup(); break;
                    case Keys.B: BuildSave(); break;
                    case Keys.M: ToggleMap(); break;
                }
            }
            if (e.Control && e.KeyCode is Keys.Z or Keys.Y && !Typing(this))
            {
                e.Handled = e.SuppressKeyPress = true;
                UndoRedo(e.KeyCode == Keys.Z && !e.Shift);
            }
        };
        search.PlaceholderText = Tr("Search everything (Ctrl+F)");
        search.Width = Ui.S(230);
        var searchTimer = new System.Windows.Forms.Timer { Interval = 250 };
        searchTimer.Tick += (_, _) => { searchTimer.Stop(); FillList(); ShowInspector(); };
        search.TextChanged += (_, _) =>
        {
            searchTimer.Stop();
            if (clearingSearch) return;
            if (search.Text.Trim().Length == 0) catFilter.Clear(); // the search emptied: its narrowing goes with it
            searchTimer.Start();
        };
        // picking a category ends a search: back to that category's list (also when clicking the one already picked)
        void ClearSearch() { clearingSearch = true; search.Text = ""; clearingSearch = false; searchTimer.Stop(); catFilter.Clear(); }
        categoryPicked = () => { keepShown.Clear(); catFilter.Clear(); ClearSearch(); filterChips.Selected = 0; ShowCategory(); FillList(); ShowInspector(); };
        catTree.AfterSelect += (_, e) =>
        {
            if (switchingRoot) return;
            if (e.Node != null && shownRoot != null) lastIn[shownRoot] = e.Node;
            categoryPicked();
        };
        catTree.NodeMouseClick += (_, e) =>
        {
            if (e.Node.Tag is CatGroup) { e.Node.Toggle(); return; }
            if (e.Button == MouseButtons.Left && e.Node.Tag is Category)
            {
                // a plain click on a category opens its look in the pop-up (after AfterSelect has shown it)
                var node = e.Node;
                BeginInvoke(() =>
                {
                    if (catTree.SelectedNode != node) return;
                    // the category was just shown (AfterSelect): only redo the panel when a row is still picked - twice flickers
                    if (list.SelectedItems.Count > 0) { list.SelectedItems.Clear(); ShowInspector(); }
                    if (!settings.LookDocked) OpenLookPopup(catTree.RectangleToScreen(node.Bounds)); // docked: the open panel shows it, a closed one stays closed
                });
            }
            if (e.Node != catTree.SelectedNode) return; // another node: AfterSelect does it
            // the category already picked: back to its own look (and its list, if a search was on)
            if (search.Text.Length > 0) { ClearSearch(); FillList(); }
            list.SelectedItems.Clear();
            ShowInspector();
        };
        filterChips.Picked += _ => { keepShown.Clear(); FillList(); };
        list.ItemChecked += (_, e) =>
        {
            if (filling) return;
            if (e.Item.Tag is PartRow pr)
            {
                // a part's box: that part in or out (the item follows: ticked while any part is)
                SetPartOn(pr, e.Item.Checked);
                Save();
                RefreshCategoryCounts();
                BeginInvoke(() => { FillList(keepScroll: true); ShowInspector(); });
                return;
            }
            if (e.Item.Tag is GroupRow gr)
            {
                SetGroupOn(gr, e.Item.Checked);
                Save();
                RefreshCategoryCounts();
                BeginInvoke(() => { FillList(keepScroll: true); ShowInspector(); });
                return;
            }
            if (e.Item.Tag is not Entry en) return;
            var shownBefore = ShownTicks();
            TickWithTwins(en, e.Item.Checked);
            // ticking a partly ticked thing (after an untick) ticks all of it: all ingredients, all parts
            if (e.Item.Checked && (AllParts(en) || en.Gear != null)) BeginInvoke(() => FillList(keepScroll: true));
            else if (!e.Item.Checked && project.OffParts.ContainsKey(en.Id)) BeginInvoke(() => FillList(keepScroll: true)); // its "k/N parts" goes
            SyncParts(en);
            // recipes on screen show whether any ingredient is ticked, parts rows follow their item: refresh them
            if (!IsPicks && list.Items.Cast<ListViewItem>().Any(li => li.Tag is PartRow or GroupRow || li.Tag is Entry x && x.Group != null)) BeginInvoke(() => FillList(keepScroll: true)); // (Your picks refills below)
            Save();
            RefreshCategoryCounts();
            // other rows on screen (search results) may show a linked twin: update their boxes after this event
            BeginInvoke(SyncChecks);
            // what the panel shows may be ticked through another row: a recipe's ingredient, the same item in another category
            // (user, 2026-12-26: Brain Fungus ticked under Brain Fungus Soup - the 3D preview stayed as it was)
            if (ShownTicks() != shownBefore) BeginInvoke(ShowInspector);
            // the overview drops what was unticked and updates its breakdown
            if (IsPicks) BeginInvoke(() => { ShowCategory(); FillList(keepScroll: true); });
        };
        SetBusy(true);
    }

    /// <summary>The header tick box's state: every shown row ticked (the ones a click can tick: a fallen log is ticked only
    /// on purpose), none, or some.</summary>
    CheckState HeaderTick()
    {
        int rows = 0, on = 0;
        bool part = false;
        foreach (ListViewItem li in list.Items)
            if (li.Tag is Entry e)
            {
                bool t = IsTicked(e);
                if (!t && e.Scenery) continue; // Select all skips it: not counted against "all"
                rows++;
                if (t) { on++; part |= IsPartial(e); }
            }
        return on == 0 ? CheckState.Unchecked : on == rows && !part ? CheckState.Checked : CheckState.Indeterminate;
    }

    /// <summary>Ticked rows and all rows in the list as shown (for the Item column's header).</summary>
    (int On, int All) ShownCount()
    {
        int on = 0, all = 0;
        foreach (ListViewItem li in list.Items)
            if (li.Tag is Entry e) { all++; if (IsTicked(e)) on++; }
        return (on, all);
    }

    /// <summary>Where a row's name starts in the first column (right of its tick box).</summary>
    int RowTextInset() => list.Items.Count > 0 ? list.Items[0].GetBounds(ItemBoundsPortion.Label).Left - list.Items[0].Bounds.Left : Ui.S(22);

    /// <summary>A point (list coordinates) is on the header's tick box part of the first column.</summary>
    bool OnHeaderTick(Point p)
    {
        int left = list.Items.Count > 0 ? list.Items[0].Bounds.Left : 0; // scrolled sideways: the column moved
        return p.X >= left && p.X < left + RowTextInset() + Ui.S(2);
    }

    /// <summary>Built archives and saved projects: the folder picked in Options > Output folder, else "output" in the data folder.</summary>
    string OutputDir => settings.OutputFolder is string f && Directory.Exists(f) ? f : AppPaths.File("output");

    /// <summary>A file dialog's start: the folder last used for it if it's still there, else the output folder.</summary>
    string StartIn(string? last) => last != null && Directory.Exists(last) ? last : Directory.CreateDirectory(OutputDir).FullName;

    void RememberFolder(string file, Action<string> set) { set(Path.GetDirectoryName(Path.GetFullPath(file))!); settings.Save(); }

    void PickOutputFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = Tr("Where built mods and saved projects go"), UseDescriptionForTitle = true, SelectedPath = OutputDir };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var def = Path.GetFullPath(AppPaths.File("output")).TrimEnd('\\');
        settings.OutputFolder = string.Equals(Path.GetFullPath(dlg.SelectedPath).TrimEnd('\\'), def, StringComparison.OrdinalIgnoreCase) ? null : dlg.SelectedPath;
        settings.ProjectFolder = settings.BuildFolder = null; // the dialogs start in the new folder
        settings.Save();
        Log(Tf("Output folder: {0}", OutputDir));
    }

    void Log(string s)
    {
        if (InvokeRequired) { BeginInvoke(() => Log(s)); return; }
        logBox.AppendText(s + Environment.NewLine);
        if (!logPanel.Visible) status.Text = s.Length > 200 ? s[..200] + "..." : s;
    }

    void Status(string s)
    {
        if (InvokeRequired) { BeginInvoke(() => Status(s)); return; }
        status.Text = s;
    }

    void SetBusy(bool busy)
    {
        foreach (var b in actionButtons) b.Enabled = !busy;
        if (menu != null) menu.Enabled = !busy;
        UseWaitCursor = busy;
    }

    void Save()
    {
        var now = System.Text.Json.JsonSerializer.Serialize(project, Json.Options);
        if (lastSaved != null && now != lastSaved && !restoring)
        {
            // an undo point: the setup before this change (quick changes in a row - a slider, a number box - are one step)
            if ((DateTime.Now - lastUndoPoint).TotalMilliseconds > 700 || undo.Count == 0)
            {
                undo.Add(lastSaved);
                if (undo.Count > 100) undo.RemoveAt(0);
            }
            lastUndoPoint = DateTime.Now;
            redo.Clear();
        }
        lastSaved = now;
        try { File.WriteAllText(Project.AutosavePath, now); } catch { }
        if (cats.Count > 0) mapButton.Set(Tr("Map"), MapCount(), mapShown); // the Map button's badge (map ticks, "+ Add to map", undo)
        ShowRaidsBadge(); // helpers on (undo / an opened setup too)
    }

    /// <summary>Ctrl+Z (back) / Ctrl+Y (forward): the setup as it was before / after a change.</summary>
    void UndoRedo(bool back)
    {
        var from = back ? undo : redo;
        if (from.Count == 0 || lastSaved == null) { Status(back ? Tr("Nothing to undo.") : Tr("Nothing to redo.")); return; }
        var to = from[^1];
        from.RemoveAt(from.Count - 1);
        (back ? redo : undo).Add(lastSaved);
        restoring = true;
        try { UseProject(System.Text.Json.JsonSerializer.Deserialize<Project>(to, Json.Options)!); ShowInspector(); }
        finally { restoring = false; }
        lastUndoPoint = DateTime.MinValue;
        Status(back ? Tf("Undone ({0} more to undo).", undo.Count) : Tr("Redone."));
    }

    /// <summary>The key goes to a box being typed in (its own undo / copy), not to the window.</summary>
    static bool Typing(Form f)
    {
        Control? c = f.ActiveControl;
        while (c is ContainerControl { ActiveControl: not null } cc) c = cc.ActiveControl;
        return c is TextBoxBase or UpDownBase || c?.Parent is UpDownBase;
    }

    /// <summary>The ESP Maker mods in the game's load order (main .ba2 names), found by what's in them.</summary>
    List<string> OwnMods() => (game?.OwnInstalled ?? new()).Where(n => !n.EndsWith(" - Textures.ba2", StringComparison.OrdinalIgnoreCase) && !IsMapFile(n)).OrderBy(n => n).ToList();

    /// <summary>ESP Maker's Pip-Boy maps in the game ("&lt;map name&gt; - Map.ba2"): mods of their own, apart from the ESP mods.</summary>
    List<string> OwnMaps() => (game?.OwnInstalled ?? new()).Where(IsMapFile).OrderBy(n => n).ToList();

    static bool IsMapFile(string name) => name.EndsWith(Builder.MapSuffix, StringComparison.OrdinalIgnoreCase);

    /// <summary>An ESP mod's files in Data: the .ba2 and its texture archive (its map is a mod of its own, with its own name).</summary>
    static List<string> ModFiles(string modName) => new() { ArchiveName(modName), Path.GetFileName(Builder.TextureArchive(ArchiveName(modName))) };

    void ShowInstallState()
    {
        var mods = OwnMods().Concat(OwnMaps()).ToList();
        installState.Text = mods.Count == 0 ? Tr("Select what you want to find, then click \"Build & save\".") : Tr("In the game: ") + string.Join(", ", mods);
        installState.ForeColor = mods.Count == 0 ? Color.DimGray : Color.SeaGreen;
        ShowModUpdateBadge();
    }

    /// <summary>The Mods button's badge: mods in Data with an update on Nexus, as the last check found (kept between starts).</summary>
    void ShowModUpdateBadge()
    {
        int n = 0;
        if (game != null)
            try { n = ModUpdates.Updates(game.ModArchivesInData().Concat(Xscal.UpdateKeys(game))).Count; } catch { }
        modsButton.Set(Tr("Mod Manager"), n, false);
        modsButton.AccessibleDescription = n > 0 ? Tf("{0} mod update(s) on Nexus - open the mod manager", n) : null;
    }

    /// <summary>Another game install (e.g. the Microsoft Store version next to Steam's): remembered, then the app
    /// restarts to read it.</summary>
    void PickGameFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = Tr("Pick the Fallout 76 folder"), UseDescriptionForTitle = true,
            InitialDirectory = game?.GameFolder ?? "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (GameData.GameFolderIn(dlg.SelectedPath) is not string picked)
        {
            Box(Tr("That folder has no Fallout76.exe or Project76_GamePass.exe."), Text);
            return;
        }
        if (game != null && string.Equals(picked, game.GameFolder, StringComparison.OrdinalIgnoreCase)) return;
        Save();
        settings.GameFolder = picked;
        settings.Save();
        Box(Tr("ESP Maker restarts now to read that game."), Text);
        Application.Restart();
        Environment.Exit(0);
    }

    /// <summary>Setups from when the app kept a list of mods (before 1.2): they go with the saved projects.</summary>
    static void MoveOldMods()
    {
        var old = AppPaths.File("mods");
        if (!Directory.Exists(old)) return;
        try
        {
            var to = Path.Combine(Directory.CreateDirectory(AppPaths.File("output")).FullName, "my mods");
            Directory.Move(old, to);
            StartNotes.Add(Tf("Your mods' setups moved to {0}: open them with File > Open project, or import the .ba2.", to));
        }
        catch (Exception ex) { StartNotes.Add($"Couldn't move {old}: {ex.Message}"); }
    }
    /// <summary>A setup becomes the current one: checked against the game data, the window refreshed.</summary>
    void UseProject(Project p)
    {
        project = p;
        keepShown.Clear();
        var all = cats.SelectMany(c => c.Entries).ToList();
        MigrateSetup(all);
        TickTwins(all);
        MatchLinkedParts();
        UpdateMoreMenu();
        Save();
        RefreshCategoryCounts();
        ShowCategory();
        FillList();
        ShowInspector();
    }


    /// <summary>Older setups: show twins of ticked entries as ticked too (they light up anyway - same model). Not for
    /// entries with parts left out: an imported mod ticks those part by part, and a shared model must not pull in a whole
    /// outfit list.</summary>
    void TickTwins(List<Entry> all)
    {
        foreach (var e in all.Where(e => project.Selected.Contains(e.Id) && !project.OffParts.ContainsKey(e.Id)).ToList()) SetTicked(e, true);
    }

    async Task LoadGameAsync()
    {
        try
        {
            if (File.Exists(Project.AutosavePath)) project = Json.Read<Project>(Project.AutosavePath) ?? new();
        }
        catch { project = new(); }
        MoveOldMods();
        UpdateMoreMenu();
        var folder = GameData.FindGameFolder(settings.GameFolder);
        if (folder == null)
        {
            using var dlg = new FolderBrowserDialog { Description = Tr("Where is Fallout 76 installed?"), UseDescriptionForTitle = true };
            if (dlg.ShowDialog(this) == DialogResult.OK && GameData.GameFolderIn(dlg.SelectedPath) is string picked)
            {
                settings.GameFolder = folder = picked;
                settings.Save();
            }
            else { Status(Tr("Fallout 76 not found.")); return; }
        }
        try
        {
            var exclude = project.ImportedFrom.ToList();
            randomCats = null;
            (game, cats) = await Task.Run(() =>
            {
                var g = GameData.Load(folder, exclude, Status);
                var idx = GameIndex.Load(g, Status);
                index = idx;
                Status(Tr("Reading names in the chosen language..."));
                try { Loc.LoadNames(g, idx, Loc.UiLang); } catch { } // a broken strings file: English names
                Status(Tr("Sorting items into categories..."));
                bool Exists(string m) => g.Find(@"meshes\" + m) != null;
                return (g, EventCatalog.BuildAll(idx, Exists, g.AllPaths));
            });
            // things the game never places in the world (only crafted or looted, like Fish Bits) never show their
            // model there - a dropped item becomes a loot bag - so they can't be highlighted: leave them out.
            // Not event things: the event scripts spawn those (Slasher radio, gravestones) so they show 0 placed spots
            // Not plants built in a CAMP either (Pot o' Crystalcup...): no world spots, but players place them - a
            // harvestable (FLOR) that a workshop recipe makes
            var floraIds = index.Records.Where(r => r.Type == "FLOR" && r.Model.Length > 0).ToDictionary(r => r.FormId, r => r.Model);
            var builtPlants = index.Records.Where(r => r.Type == "COBJ" && floraIds.ContainsKey(r.Product))
                                   .Select(r => Catalog.NormalizeModel(floraIds[r.Product])).ToHashSet(StringComparer.OrdinalIgnoreCase);
            int dropped = 0;
            foreach (var c in cats.Where(c => c.Section is "ITEMS" or "JUNK"))
                dropped += c.Entries.RemoveAll(e => e.Spots == 0 && !e.Models.Any(builtPlants.Contains));
            cats.RemoveAll(c => c.Entries.Count == 0);
            if (dropped > 0) Log(Tf("{0:N0} things the game never places in the world (only crafted or looted) are left out - they can't be highlighted.", dropped));
            var kept = cats.SelectMany(c => c.Entries).ToHashSet();
            foreach (var c in cats.Where(c => c.Groups))
            {
                foreach (var r in c.Entries)
                {
                    foreach (var ing in r.Group ?? new()) ing.Group?.RemoveAll(g => !kept.Contains(g));
                    r.Group?.RemoveAll(ing => ing.Group is { Count: 0 });
                }
                c.Entries.RemoveAll(r => r.Group is not { Count: > 0 });
            }
            var all = cats.SelectMany(c => c.Entries).ToList();
            var byModel = all.SelectMany(e => e.Models.Select(m => (m, e))).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.Select(x => x.e).ToList());
            // recipes share ingredients (carrots) with each other and with Plants: they don't tick each other
            // junk under several components (Duct Tape: adhesive, cloth) ticks together, each copy keeps its own look (user 2026-11-24)
            // the All outfits lists: only the very same item elsewhere (exactly its models) - many look-alikes share one model
            static bool Outfit(Entry x) => x.Id.StartsWith("outfit:") || x.Id.StartsWith("outfitworn:");
            static bool Same(Entry a, Entry b) => a.Models.Count == b.Models.Count && a.Models.All(b.Models.Contains);
            bool Twin(Entry e, Entry o) => o != e && o.Group == null && (!e.NoLink && !o.NoLink ? !(e.LinkParts && o.LinkParts)
                : (Outfit(e) || !e.NoLink) && (Outfit(o) || !o.NoLink) && Same(e, o));
            twins = all.ToDictionary(e => e.Id, e => e.NoLink && !Outfit(e) ? new List<Entry>()
                : e.Models.SelectMany(m => byModel[m]).Where(o => Twin(e, o)).Distinct().ToList());
            entriesByModel = byModel;
            MigrateSetup(all);
            TickTwins(all);
            MatchLinkedParts();
            Save();
            var picksNode = new TreeNode { Tag = Picks, NodeFont = SectionFont };
            foreach (var sec in ShownCats.Select(c => c.Section).Distinct()) picksNode.Nodes.Add(new TreeNode { Tag = Picks + ":" + sec });
            roots.Add(picksNode);
            foreach (var g in cats.GroupBy(c => c.Section).Where(g => g.Key != Catalog.AllSection)) AddSectionNode(g.Key, g);
            AddSectionNode(Catalog.AllSection, cats.Where(c => c.Section == Catalog.AllSection));
            BuildRail();
            RefreshCategoryCounts();
            // start on Your picks; with nothing ticked yet (a new user) on the first category instead
            SelectNode(project.Selected.Count > 0 ? picksNode : FirstCat(roots[1]));
            if (settings.LookDocked && settings.LookOpen) OpenDock(true); // the docked look panel, open when the app was closed
            int ticked = cats.Sum(TickedIn);
            Status(Tf("Ready - {0:N0} things to choose from ({1}: {2}).", ShownCats.Sum(c => c.Entries.Count), game.Edition, game.GameFolder));
            Log(Tf("Fallout 76 ({0}) in {1}; mods are listed in {2}.", game.Edition, game.GameFolder, game.IniPath));
            if (ticked > 0) Log(Tf("Your last setup was loaded: {0} item(s) selected.", ticked));
            Log(Tf("ESP Maker {0}", AppVersion));
            Log(Tf("Item list updates: version {0} ({1}, {2}).", Rules.Current.Version, RulesSource(), Rules.Current.Updated));
            foreach (var note in StartNotes) Log(note);
            gameItem.Text = Tf("Game: {0} - change...", game.Edition);
            ShowInstallState();
            if (game.OwnInstalled.Count > 0) Log(Tf("Installed now: {0} (not used as a starting point - rebuilds start from the original models).", string.Join(", ", game.OwnInstalled)));
            SetBusy(false);
            // the map's world spots and picture in the background now: on the first click the look panel's Map tab
            // took 5-10 s to come (user 2026-12-07)
            EnsureWorld(() => { });
            // a new user: the tour, once
            if (!settings.TourSeen && project.Selected.Count == 0 && !NoTour)
            {
                settings.TourSeen = true;
                settings.Save();
                BeginInvoke(() => { using (var t = new Tutorial(Font)) t.ShowDialog(this); RunPresets(); }); // then the presets to start from
            }
            // not for a new user (the tour and presets are enough): they get it at a later start, once something is ticked
            if (!settings.XrayAnglesSeen && project.Selected.Count > 0 && Environment.GetCommandLineArgs().Length == 1) BeginInvoke(ShowXrayIntro);
            BeginInvoke(StartRulesCheck); // after the tour: the online question (once), then the check if allowed
        }
        catch (Exception ex) { Status(Tr("Error: ") + ex.Message); Log(ex.ToString()); }
    }

    // ---- item list updates (Rules.cs): online only with the user's consent, asked once

    static string RulesSource() => Rules.Source switch { "downloaded" => Tr("downloaded"), "file" => Tr("from a file"), _ => Tr("built in") };

    void ShowRulesInfo() => rulesInfo.Text = Tf("Item list updates in use: version {0} ({1})", Rules.Current.Version, RulesSource());

    void StartRulesCheck()
    {
        if (Environment.GetCommandLineArgs().Length > 1) return; // dev and test commands never go online or ask
        if (settings.OnlineRules == null)
        {
            bool yes = Box(Tr("Check online for updates when ESP Maker starts?\n\nItem lists: it downloads one small text file from GitHub - the lists of which models belong to which enemy, event and item. Updates then arrive without a new version.\n\nMod updates: it asks Nexus Mods for the newest versions of your mods that come from Nexus, sending only their Nexus mod numbers.\n\nNothing else is sent. You can change this any time in Options."),
                           Text, MessageBoxButtons.YesNo) == DialogResult.Yes;
            onlineItem.Checked = yes; // saves the setting
            settings.OnlineRules = yes;
            settings.Save();
        }
        if (settings.OnlineRules == true) { _ = CheckRules(false); _ = CheckModUpdates(); }
    }

    /// <summary>Updates on Nexus for the mods the game loads (ModUpdates: at most every few hours); a status bar link
    /// opens the mod manager, where they are marked.</summary>
    async Task CheckModUpdates()
    {
        if (game == null) return;
        List<string> loaded;
        try { loaded = game.ReadArchiveList(); } catch { return; }
        loaded.AddRange(Xscal.UpdateKeys(game)); // xScal and its plugins aren't .ba2: not in the ini's list
        var ids = ModUpdates.Linked(loaded);
        if (ids.Count == 0) return;
        var error = await ModUpdates.Check(ids, false);
        if (error != null) { Log(Tf("Couldn't check Nexus for updates: {0}", error)); return; }
        var ups = ModUpdates.Updates(loaded);
        ShowModUpdateBadge();
        if (ups.Count == 0) return;
        Log(Tf("Mod updates on Nexus: {0}", string.Join(", ", ups.Select(u => $"{u.Status.Mod?.Name ?? u.Ba2} {u.Status.NewVersion}"))));
        if (!notice.Visible) ShowNotice(Tf("{0} mod update(s) on Nexus - open the mod manager", ups.Count), OpenModManager);
    }

    /// <summary>One download of the item list updates; newer ones are saved and apply after a restart (status bar link).</summary>
    async Task CheckRules(bool manual)
    {
        if (manual) Status(Tr("Checking for item list updates..."));
        var (newer, fetched, note) = await Rules.CheckOnline();
        if (newer != null && newer.SameFixesAs(Rules.Current))
        {
            // only a release note: no item fix to restart for - the new rules apply quietly at the next start
            Log(Tf("Item list updates version {0} ({1}) downloaded - no item changes, only news.", newer.Version, newer.Updated));
            var app = newer.LatestApp;
            if (app != null && Rules.NewerThanApp(app) && (manual || settings.LatestAppSeen != app))
            {
                settings.LatestAppSeen = app;
                settings.Save();
                ShowNotice(Tf("ESP Maker {0} is out - open the Nexus page", app), () => OpenUrl(Rules.NexusUrl));
                BeginInvoke(() => { if (!UseWaitCursor) OfferNewApp(app, newer); });
            }
            return;
        }
        if (newer != null)
        {
            Log(Tf("Item list updates version {0} ({1}) downloaded - they apply after a restart.", newer.Version, newer.Updated));
            ShowNotice(Tf("New item list updates (version {0}) - restart to use them", newer.Version), () => OfferRestart(newer));
            // ask right away too - the status bar line was easy to miss (user, 2026-11-20); not while a build runs
            BeginInvoke(() => { if (!UseWaitCursor) OfferRestart(newer); });
        }
        else if (note.Length > 0) Log(Tf("Couldn't check for item list updates: {0}", note));
        else if (manual) Log(Tf("No newer item list updates - version {0} is in use.", Rules.Current.Version));
        var latest = (fetched ?? Rules.Current).LatestApp;
        if (latest != null && Rules.NewerThanApp(latest) && (manual || settings.LatestAppSeen != latest))
        {
            settings.LatestAppSeen = latest;
            settings.Save();
            Log(Tf("ESP Maker {0} is out: {1}", latest, Rules.NexusUrl));
            if (newer == null) ShowNotice(Tf("ESP Maker {0} is out - open the Nexus page", latest), () => OpenUrl(Rules.NexusUrl));
        }
    }

    void LoadRulesFile()
    {
        using var dlg = new OpenFileDialog { Title = Tr("Load item list updates file"), Filter = Tr("Item list updates") + " (*.json)|*.json" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (Rules.Import(dlg.FileName, out var r) is string error) { Box(Tf("That file can't be used: {0}", error), Text); return; }
        if (r!.Version <= Rules.Current.Version)
        {
            Box(Tf("That file has item list updates version {0} - version {1} is already in use.", r.Version, Rules.Current.Version), Text);
            return;
        }
        if (!OfferRestart(r)) ShowNotice(Tf("New item list updates (version {0}) - restart to use them", r.Version), () => OfferRestart(r));
    }

    /// <summary>What the new item list updates change, then restart to use them (false = later).</summary>
    bool OfferRestart(Rules r)
    {
        var changes = r.ChangesSince(Rules.Current.Version);
        var text = Tf("Item list updates version {0}", r.Version) + (changes.Length > 0 ? " - " + Tr("what changed:") + "\n\n" + changes : "")
                 + "\n\n" + Tr("Restart ESP Maker now to use them?");
        if (Box(text, Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return false;
        RestartForRules();
        return true;
    }

    /// <summary>A new ESP Maker version (rules with no item changes): what's new, then the Nexus page.</summary>
    void OfferNewApp(string app, Rules r)
    {
        var changes = r.ChangesSince(Rules.Current.Version);
        var text = Tf("ESP Maker {0} is available", app) + (changes.Length > 0 ? " - " + Tr("what's new:") + "\n\n" + changes : "")
                 + "\n\n" + Tr("Open the Nexus page to download it?");
        if (Box(text, Text, MessageBoxButtons.YesNo) == DialogResult.Yes) OpenUrl(Rules.NexusUrl);
    }

    void ShowNotice(string text, Action click)
    {
        if (InvokeRequired) { BeginInvoke(() => ShowNotice(text, click)); return; }
        notice.Text = text;
        noticeClick = click;
        notice.Visible = true;
    }

    void RestartForRules()
    {
        if (UseWaitCursor) { Box(Tr("Wait until the build is done, then restart."), Text); return; } // busy
        Save();
        Application.Restart();
        Environment.Exit(0);
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    void AddSectionNode(string section, IEnumerable<Category> sectionCats)
    {
        var sec = new TreeNode { Tag = section, NodeFont = SectionFont };
        // categories with a sub-heading go under it (Events: Seasonal / Public events...), in Catalog.GroupRank order
        foreach (var g in sectionCats.GroupBy(c => c.Group).OrderBy(g => g.Key == "" ? -1 : Catalog.GroupRank(g.Key)))
        {
            var parent = sec;
            if (g.Key != "") sec.Nodes.Add(parent = new TreeNode { Tag = new CatGroup(section, g.Key) });
            // Events, Enemies and Other: A-Z by the shown (translated) name (user, 2026-11-20); Items and Junk keep their order
            var list = section is "EVENTS" or "ENEMIES" or Catalog.AllSection
                ? g.OrderBy(c => c.Shown, StringComparer.CurrentCultureIgnoreCase) : (IEnumerable<Category>)g;
            foreach (var c in list) parent.Nodes.Add(new TreeNode { Tag = c });
        }
        roots.Add(sec);
    }

    /// <summary>A sub-heading node in the category tree: folds, can't be picked.</summary>
    sealed record CatGroup(string Section, string Name);
    /// <summary>Sub-headings folded by the user ("SECTION/Group").</summary>
    readonly HashSet<string> foldedGroups = new();

    /// <summary>A section's category nodes, also those under sub-headings.</summary>
    static IEnumerable<TreeNode> CatNodes(TreeNode sec) =>
        sec.Nodes.Cast<TreeNode>().SelectMany(n => n.Tag is CatGroup ? n.Nodes.Cast<TreeNode>() : new[] { n });
    static TreeNode FirstCat(TreeNode sec) => CatNodes(sec).FirstOrDefault() ?? sec;

    /// <summary>Folding a sub-heading is remembered while the app runs (also when picking a category unfolds it).</summary>
    void GroupFolded(TreeNode? n, bool folded)
    {
        if (switchingRoot || n?.Tag is not CatGroup cg) return;
        if (folded) foldedGroups.Add(cg.Section + "/" + cg.Name); else foldedGroups.Remove(cg.Section + "/" + cg.Name);
    }

    /// <summary>The tree shows this top node and its categories (the rail's pick).</summary>
    void ShowRoot(TreeNode root)
    {
        if (shownRoot == root) return;
        switchingRoot = true;
        catTree.BeginUpdate();
        catTree.Nodes.Clear();
        catTree.Nodes.Add(root);
        root.Expand();
        foreach (TreeNode n in root.Nodes)
            if (n.Tag is CatGroup cg)
            {
                if (foldedGroups.Contains(cg.Section + "/" + cg.Name)) n.Collapse(); else n.Expand();
            }
        catTree.EndUpdate();
        switchingRoot = false;
        shownRoot = root;
        UpdateRail();
    }

    /// <summary>Picks a node in any section: the rail and the tree switch to its section first.</summary>
    /// <summary>A category row in the search results clicked: the search ends and that category shows.</summary>
    void OpenCategory(Category c)
    {
        var node = roots.SelectMany(CatNodes).FirstOrDefault(n => n.Tag == c);
        if (node != null) SelectNode(node);
    }

    void SelectNode(TreeNode n, bool keepMap = false)
    {
        if (!keepMap) HideMap();
        var root = n;
        while (root.Parent != null) root = root.Parent;
        ShowRoot(root);
        lastIn[root] = n;
        // the tree may already have picked it on its own while switching (no select event then)
        if (catTree.SelectedNode == n) categoryPicked();
        else catTree.SelectedNode = n;
        catTree.SelectedNode?.EnsureVisible();
    }

    /// <summary>One button per top node, with how much is ticked in it.</summary>
    void BuildRail()
    {
        rail.SuspendLayout();
        rail.Controls.Clear();
        foreach (var root in roots)
        {
            var b = Ui.Scaled(new RailButton { Tag = root, Width = 72, Height = 64, Margin = new Padding(0, 0, 0, 2), Icon = root.Tag is Picks ? "picks" : (string)root.Tag! });
            b.Click += (_, _) =>
            {
                var r = (TreeNode)b.Tag!;
                // back to what was picked there last; a section first time: its first category. On the Map page too: a
                // section click always goes back to making the mod (user 2026-12-24: the map stayed, and Map had to be
                // clicked again; the Map page's own "Show" list picks what its list shows)
                SelectNode(lastIn.GetValueOrDefault(r) ?? (r.Tag is Picks || r.Nodes.Count == 0 ? r : FirstCat(r)));
            };
            rail.Controls.Add(b);
        }
        rail.ResumeLayout();
        FitRail();
        UpdateRail();
    }

    /// <summary>The rail's bottom buttons (Raid helpers, Map, Mod Manager, Settings), each in its docked holder.</summary>
    Panel[] railTools = Array.Empty<Panel>();
    /// <summary>The window is too low for full-size rail buttons: they are all shrunk to fit.</summary>
    bool railShort;
    readonly ToolTip railTip = new();

    /// <summary>Every rail button stays in sight at any window height: too low for the full sizes, all of them share the
    /// height evenly (user 2026-12-27, option A of tools/mockups/rail-short-window - the bottom buttons used to cover
    /// Enemies and Other on small screens).</summary>
    void FitRail()
    {
        int n = rail.Controls.Count;
        if (n == 0 || railTools.Length == 0 || rail.Parent is not { ClientSize.Height: > 0 } box) return; // (minimized: 0)
        int height = box.ClientSize.Height, gap = Ui.S(2);
        int[] full = { 68, 68, 82, 68 };
        bool low = height < Ui.S(8) + n * (Ui.S(64) + gap) + full.Sum(Ui.S);
        if (!low && !railShort) return;
        int each = Math.Max(Ui.S(16), (height - Ui.S(8)) / (n + railTools.Length));
        railShort = low;
        box.SuspendLayout();
        rail.SuspendLayout();
        rail.Padding = new Padding(Ui.S(4), Ui.S(low ? 2 : 8), Ui.S(4), 0);
        foreach (RailButton b in rail.Controls)
        {
            b.Height = low ? each - gap : Ui.S(64);
            railTip.SetToolTip(b, b.NamesFit ? null : b.Text); // the name, when the button only has room for its icon
        }
        for (int i = 0; i < railTools.Length; i++)
        {
            railTools[i].Height = low ? each : Ui.S(full[i]);
            railTools[i].Padding = new Padding(Ui.S(4), low ? gap : 0, Ui.S(4), low ? 0 : Ui.S(i == 2 ? 4 : i == 3 ? 8 : 0));
        }
        rail.ResumeLayout();
        box.ResumeLayout();
        railTools[0].Invalidate();
    }

    void UpdateRail()
    {
        if (cats.Count == 0) return;
        var ticked = Ticked();
        foreach (RailButton b in rail.Controls)
        {
            var root = (TreeNode)b.Tag!;
            string name = root.Tag is Picks ? Tr("Picks") : root.Tag as string == Catalog.AllSection ? Tr("Other") : Title((string)root.Tag!);
            // the same counts as Your picks' parts (shared models count in each section they're in): they add up to Picks
            int n = root.Tag is Picks ? ticked.Count : TickedInSection((string)root.Tag!).Count;
            // on the Map page only Map is lit (a section click leaves the map; its "Show" list says what is listed)
            b.Set(name, n, root == shownRoot && !mapShown);
            railTip.SetToolTip(b, b.NamesFit ? null : name);
        }
        mapButton.Set(Tr("Map"), MapCount(), mapShown); // a badge: how many items are on your map
        UpdateTray(ticked);
    }

    void BuildMapPage()
    {
        mapTree.ImageList = new ImageList { ImageSize = new Size(Ui.S(16), Ui.S(16)), ColorDepth = ColorDepth.Depth32Bit };
        // own tick boxes (state images): bigger than the tree's, and a third "some ticked" look for a category
        int box = Ui.S(16);
        mapTree.StateImageList = new ImageList { ImageSize = new Size(box + Ui.S(4), box), ColorDepth = ColorDepth.Depth32Bit };
        foreach (var st in new[] { System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal, System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal,
                                   System.Windows.Forms.VisualStyles.CheckBoxState.MixedNormal })
        {
            var b = new Bitmap(box + Ui.S(4), box);
            using (var gr = Graphics.FromImage(b))
            {
                var glyph = CheckBoxRenderer.GetGlyphSize(gr, st);
                // drawn at the system size, scaled up to the row's box
                using var small = new Bitmap(glyph.Width, glyph.Height);
                using (var gs = Graphics.FromImage(small)) CheckBoxRenderer.DrawCheckBox(gs, Point.Empty, st);
                gr.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                gr.DrawImage(small, new Rectangle(0, 0, box, box));
            }
            mapTree.StateImageList.Images.Add(b);
        }
        mapTree.ItemHeight = Ui.S(24);
        mapTree.FullRowSelect = true;
        // only the box ticks (as in the item list); a click on a name selects the row and its spots stand out on the
        // map (user 2026-12-05: "behave the same as in not map mode"); a double click opens a category
        mapTree.NodeMouseClick += (_, e) =>
        {
            // right-click an item: its dot colour (apart from the glow)
            if (e.Button == MouseButtons.Right && e.Node?.Tag is MapItem mi && mi.Entries.Count > 0)
            {
                mapTree.SelectedNode = e.Node;
                DotColourMenu(mi.Entries.ToList()).Show(mapTree, e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left || e.Node == null) return;
            if (mapTree.HitTest(e.Location).Location == TreeViewHitTestLocations.StateImage) MapToggle(e.Node);
        };
        mapTree.AfterSelect += (_, e) =>
        {
            mapView.Highlight = e.Node?.Tag is MapItem it && mapLayers.TryGetValue(it, out var l) && l.Visible ? l : null;
            mapView.Invalidate();
        };
        mapTree.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space && mapTree.SelectedNode is TreeNode n) { MapToggle(n); e.Handled = true; } };
        mapTree.AfterExpand += (_, e) => { if (!filling && e.Node?.Tag is string k) mapOpen.Add(k); };
        mapTree.AfterCollapse += (_, e) => { if (!filling && e.Node?.Tag is string k) mapOpen.Remove(k); };
        mapSearch.PlaceholderText = Tr("Search (also items you didn't pick)");
        mapSearch.TextChanged += (_, _) => FillMapTree();
        // what the list shows: a list of its own (user 2026-12-24, option A of tools/mockups/map-page-leave - the rail's
        // sections chose it before, so a click there kept you on the map)
        mapScope.Click += (_, _) => MapScopeMenu().Show(mapScope, new Point(0, mapScope.Height));
        mapTip.SetToolTip(mapScope, Tr("What the list shows: your picks, or any section or category - to put items you didn't pick on the map"));
        // the names are only here: the game's own map has its own (user 2026-12-07: say they won't be in the game)
        var names = new CheckBox { Text = Tr("Place names (not on the game map)"), Checked = true, AutoSize = true, Margin = new Padding(0, Ui.S(4), Ui.S(12), 0) };
        mapTip.SetToolTip(names, Tr("Only here, to find your way: the Pip-Boy map in your mod has no place names written on it."));
        names.CheckedChanged += (_, _) => { mapView.ShowNames = names.Checked; mapView.Invalidate(); };
        var legend = new CheckBox { Text = Tr("Legend"), Checked = true, AutoSize = true, Margin = new Padding(0, Ui.S(4), 0, 0) };
        legend.CheckedChanged += (_, _) => { mapView.ShowLegend = legend.Checked; mapView.Invalidate(); };
        mapTip.SetToolTip(legend, Tr("Only hides it here: the Pip-Boy map in your mod always has the legend."));
        // random spawn spots (rings) on / off - for the built Pip-Boy map too, saved with the setup (user 2026-12-07)
        var random = new CheckBox { Text = Tr("Random spawns"), Checked = !project.MapNoRandom, AutoSize = true, Margin = new Padding(0, Ui.S(4), Ui.S(12), 0) };
        mapTip.SetToolTip(random, Tr("Ring = random spawn: often something else there") + ". " + Tr("Untick to show only the spots where the item always is - on the built Pip-Boy map too."));
        random.CheckedChanged += (_, _) => SetMapRandom(random.Checked);
        mapRandomBox = random;
        var toggles = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true };
        toggles.Controls.Add(names);
        toggles.Controls.Add(random);
        toggles.Controls.Add(legend);
        // the map built on its own, under its own name (user 2026-12-24: the map is a mod of its own, not a part of the ESP mod)
        var buildMap = new Button { Text = Tr("Build map..."), AutoSize = true, Margin = new Padding(0, Ui.S(8), 0, Ui.S(2)) };
        mapTip.SetToolTip(buildMap, Tr("Builds only the Pip-Boy map, under its own name - the ESP mod stays as it is."));
        buildMap.Click += (_, _) => BuildSave(mapOnly: true);
        toggles.SetFlowBreak(legend, true);
        toggles.Controls.Add(buildMap);
        var hint = new Label { Dock = DockStyle.Bottom, Height = Ui.S(84), ForeColor = Ui.Muted,
                               Text = Tr("Tick what to show - the Pip-Boy map in your mod marks the same. To add items you didn't pick (they go on the map without glowing), search for them or pick their category under Show. Wheel: zoom · drag: move · point at a mark to see what it is. Square = inside a building (marked at its entrance).") + " " + Tr("Ring = random spawn: often something else there") + "." };
        var side = new Panel { Dock = DockStyle.Left, Width = Ui.S(settings.MapListWidth > 0 ? settings.MapListWidth : 300), Padding = new Padding(Ui.S(8)), BackColor = SystemColors.Window };
        side.Controls.Add(mapTree);
        // a search left in the box: the list is cut down but the map still shows everything ticked (user 2026-12-06:
        // two minutes wondering why the map had more dots than the list) - an amber bar says so, with "Clear"
        mapFilterText.LinkClicked += (_, e) => { if (e.Link?.LinkData as string == "clear") mapSearch.Text = ""; };
        mapFilterBar.Controls.Add(mapFilterText);
        side.Controls.Add(mapFilterBar);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Ui.S(6) });
        side.Controls.Add(mapSearch);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = Ui.S(4) });
        side.Controls.Add(mapScope);
        side.Controls.Add(new Label { Text = Tr("Show"), Dock = DockStyle.Top, AutoSize = true, ForeColor = Ui.Muted, Padding = new Padding(0, 0, 0, Ui.S(2)) });
        side.Controls.Add(toggles);
        side.Controls.Add(hint);
        // the hint's height from its text (longer in German, Russian...)
        side.Resize += (_, _) =>
        {
            int w = side.ClientSize.Width - side.Padding.Horizontal;
            hint.Height = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(w, 1000), TextFormatFlags.WordBreak).Height + Ui.S(6);
            mapFilterText.MaximumSize = new Size(Math.Max(100, w - 12), 0);
        };
        // the list is as wide as dragged (it was fixed and too narrow - user 2026-12-05)
        var split = new Splitter { Dock = DockStyle.Left, Width = Ui.S(5), MinSize = Ui.S(180), MinExtra = Ui.S(300), BackColor = Ui.Line };
        split.SplitterMoved += (_, _) => { settings.MapListWidth = Ui.U(side.Width); settings.Save(); };
        // which mode you are in and the way back (there was none: every click on the left kept the map - user 2026-12-05)
        var back = new Button { Text = "← " + Tr("Back to making the mod"), AutoSize = true, Dock = DockStyle.Right,
                                FlatStyle = FlatStyle.Flat, BackColor = Ui.LitBack, ForeColor = Ui.LitText, Cursor = Cursors.Hand,
                                Font = new Font(Font, FontStyle.Bold), AccessibleName = "Back to making the mod" };
        back.FlatAppearance.BorderSize = 0;
        back.Click += (_, _) => HideMap();
        var mode = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.Fg, AutoEllipsis = true,
                               Text = Tr("Map mode - ticks here only choose what the map shows. What glows in your mod is not changed.") };
        var banner = new Panel { Dock = DockStyle.Top, Height = Ui.S(38), Padding = new Padding(Ui.S(10), Ui.S(5), Ui.S(8), Ui.S(5)), BackColor = Ui.AccentSoft };
        banner.Controls.Add(mode);
        banner.Controls.Add(back);
        (mapBanner, mapBannerText, mapBack) = (banner, mode, back);
        ThemeMapBanner();
        mapPage.Controls.Add(mapView);
        mapPage.Controls.Add(split);
        mapPage.Controls.Add(side);
        mapPage.Controls.Add(banner);
    }

    Panel? mapBanner; Label? mapBannerText; Button? mapBack;

    /// <summary>The map-mode banner's own colours: Ui.Apply only swaps colours it knows, so in dark mode the text
    /// turned light on the still-light banner (user 2026-12-05).</summary>
    void ThemeMapBanner()
    {
        if (mapBanner == null) return;
        mapBanner.BackColor = Ui.AccentSoft;
        mapBannerText!.ForeColor = Ui.Fg;
        mapBannerText.BackColor = Ui.AccentSoft;
        mapBack!.BackColor = Ui.LitBack;
        mapBack.ForeColor = Ui.LitText;
    }

    readonly Panel mapFilterBar = new() { Dock = DockStyle.Top, AutoSize = true, Visible = false, Padding = new Padding(6, 4, 6, 4), Margin = Padding.Empty };
    readonly LinkLabel mapFilterText = new() { Dock = DockStyle.Top, AutoSize = true, LinkBehavior = LinkBehavior.HoverUnderline };

    /// <summary>The search's bar (and the box tinted) while text is in it.</summary>
    void ShowMapFilter(string q, int shownOn, int allOn)
    {
        bool on = q.Length > 0;
        mapFilterBar.Visible = on;
        mapSearch.BackColor = on ? Ui.AccentSoft : Ui.Window;
        mapSearch.ForeColor = Ui.Fg;
        if (!on) return;
        mapFilterBar.BackColor = Ui.AccentSoft;
        mapFilterText.ForeColor = Ui.Fg;
        mapFilterText.LinkColor = mapFilterText.ActiveLinkColor = Ui.Accent;
        string clear = "✕ " + Tr("Clear search");
        mapFilterText.Text = Tf("Only rows with \"{0}\" are listed ({1:N0} of the {2:N0} on your map) - the map still shows all of them.", q, shownOn, allOn) + "  " + clear;
        mapFilterText.Links.Clear();
        mapFilterText.Links.Add(mapFilterText.Text.Length - clear.Length, clear.Length, "clear");
    }

    /// <summary>Over the map list: what it holds ("Your picks", or the category picked on the left - a link back).</summary>
    /// <summary>"Show: Your picks and what else is on the map ▾": what the Map page's list holds.</summary>
    readonly Button mapScope = new() { Dock = DockStyle.Top, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Height = 30 };

    /// <summary>The "Show" list's menu: your picks (all, or one section's), or all of a section or one category.</summary>
    ContextMenuStrip MapScopeMenu()
    {
        var menu = new ContextMenuStrip();
        ToolStripMenuItem Pick(string text, TreeNode? node) =>
            new(text, null, (_, _) => { mapScopeNode = node; FillMap(); }) { Checked = mapScopeNode == node || node == null && mapScopeNode?.Tag as string == Picks };
        menu.Items.Add(Pick(Tr("Your picks and what else is on the map"), null));
        var picks = roots.FirstOrDefault(r => r.Tag as string == Picks);
        if (picks != null && picks.Nodes.Count > 0)
        {
            var mine = new ToolStripMenuItem(Tr("Your picks"));
            foreach (TreeNode n in picks.Nodes) mine.DropDownItems.Add(Pick(MapScopeName(n), n));
            menu.Items.Add(mine);
        }
        menu.Items.Add(new ToolStripSeparator());
        foreach (var root in roots.Where(r => r.Tag as string != Picks))
        {
            var sec = new ToolStripMenuItem(MapScopeName(root));
            sec.DropDownItems.Add(Pick(Tf("All of {0}", MapScopeName(root)), root));
            sec.DropDownItems.Add(new ToolStripSeparator());
            foreach (var n in CatNodes(root)) sec.DropDownItems.Add(Pick(MapScopeName(n), n));
            if (sec.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Checked)) sec.Checked = true;
            menu.Items.Add(sec);
        }
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        return menu;
    }
    /// <summary>The category / section picked on the left while the map is open: the list shows all its items
    /// (picked or not). null = your picks (and what else is on the map).</summary>
    TreeNode? mapScopeNode;
    /// <summary>Categories opened in the map list (kept while the app runs).</summary>
    readonly HashSet<string> mapOpen = new();

    /// <summary>Ticks / unticks an item, or everything under a category (a mixed one gets ticked).</summary>
    void MapToggle(TreeNode n)
    {
        var on = MapOn;
        var items = n.Tag is MapItem one ? new List<MapItem> { one } : n.Nodes.Cast<TreeNode>().Select(c => c.Tag).OfType<MapItem>().Where(i => i.Pins.Count > 0).ToList();
        if (items.Count == 0 || n.StateImageIndex < 0) return;
        bool turnOn = n.StateImageIndex != 1;
        foreach (var it in items) foreach (var e in it.Entries) if (turnOn) on.Add(e.Id); else on.Remove(e.Id);
        Save();
        // the look panel's map says "On your map" / "+ Add to map" from the same ticks (user 2026-12-24: taken off
        // here, it still said "On your map")
        UpdateLookMap(inspPart is PartRow lp ? new List<Entry> { lp.Entry } : inspItems);
        foreach (var (it, layer) in mapLayers) layer.Visible = it.Shown(on);
        MapTreeStates();
        mapView.Invalidate();
    }

    /// <summary>The tick boxes from what is on: items on / off, categories on / off / some.</summary>
    void MapTreeStates()
    {
        var on = MapOn;
        foreach (TreeNode cn in mapTree.Nodes)
        {
            int n = 0, of = 0;
            foreach (TreeNode c in cn.Nodes)
                if (c.Tag is MapItem it && it.Pins.Count > 0)
                {
                    bool s = it.Shown(on);
                    c.StateImageIndex = s ? 1 : 0;
                    of++; if (s) n++;
                }
            cn.StateImageIndex = of == 0 ? -1 : n == 0 ? 0 : n == of ? 1 : 2;
        }
    }

    /// <summary>The entries the map list holds now: your picks plus what else is on the map (and "Show on map"
    /// extras), or every item of the category / section picked on the left.</summary>
    List<Entry> MapScopeEntries()
    {
        static IEnumerable<Category> CatsIn(TreeNode node) =>
            node.Tag is Category c ? new[] { c } : node.Nodes.Cast<TreeNode>().SelectMany(CatsIn);
        bool picks = mapScopeNode == null || mapScopeNode.Tag is string ts && ts.StartsWith(Picks);
        if (!picks) return CatsIn(mapScopeNode!).SelectMany(c => c.Entries).SelectMany(Leaves).ToList();
        var on = project.MapShown;
        var mine = Ticked().SelectMany(Leaves).Concat(cats.SelectMany(c => c.Entries).Where(e => on.Contains(e.Id))).Concat(mapExtra);
        // "Your picks" of one section (Junk, Enemies...)
        if (mapScopeNode?.Tag is string ps && ps.StartsWith(Picks + ":"))
        {
            var sec = ps[(Picks.Length + 1)..];
            mine = mine.Where(e => CatOf(e).Section == sec);
            if (sec != "ENEMIES") return mine.ToList();
        }
        // always listed (nothing to pick for glow): the spots where the server picks the enemies (Helvetia's Scorched...)
        return mine.Where(e => e.Id != WorldSpots.GenericId).Append(genericEntry).ToList();
    }

    /// <summary>"Open the Map page" (the look panel's map menu, a click on its map): your map, zoomed to these items,
    /// their row picked. (The Map page is always your map: the preview mode that showed unticked items there, with
    /// "+ Add to map" once more, was dropped - user 2026-12-06; the look panel's Map view shows any item's spots.)</summary>
    void ShowOnMap(List<Entry> items)
    {
        items = items.SelectMany(Leaves).GroupBy(e => e.Id).Select(g => g.First()).ToList();
        if (items.Count == 0) return;
        mapExtra.Clear();
        mapScopeNode = null;
        mapZoomIds = items.Select(e => e.Id).ToHashSet();
        mapFocus = true;
        if (mapShown) FillMap(); else ShowMap();
    }
    /// <summary>Not ticked, but asked for with "Show on map" (until the page is left).</summary>
    List<Entry> mapExtra = new();
    /// <summary>The next fill zooms to the shown pins (of <see cref="mapZoomIds"/> only, when set).</summary>
    bool mapFocus;
    HashSet<string>? mapZoomIds;

    /// <summary>The Map rail button, View - Map, Ctrl+M: opens the map, and back; from a "Show on map" preview: the real map.</summary>
    void ToggleMap() { if (mapShown) HideMap(); else ShowMap(); }

    void ShowMap()
    {
        if (game == null || index == null) return;
        if (!mapFocus && mapExtra.Count == 0 && !mapShown) mapView.FitTo(null); // the rail button: the whole map
        if (!mapShown) mapScopeNode = null; // opened: your picks first
        if (!mapShown && mainSplit != null && catBox != null)
        {
            splitBeforeMap = mainSplit.SplitterDistance;
            catBox.Visible = false;
            mainSplit.IsSplitterFixed = true;
            SetSplit(mainSplit, Math.Max(mainSplit.Panel1MinSize, catBox.Parent!.Width - catBox.Width));
        }
        mapShown = true;
        listArea.Visible = false;
        // no look editor beside the map (nothing on the Map page has a look to edit - user 2026-12-05)
        dockPanel.Visible = dockSplit.Visible = dockTab.Visible = false;
        lookPopup?.Hide();
        mapPage.Visible = true;
        mapPage.BringToFront();
        UpdateRail();
        FillMap();
    }

    void HideMap()
    {
        if (!mapShown) return;
        mapShown = false;
        mapExtra.Clear();
        if (mainSplit != null && catBox != null)
        {
            catBox.Visible = true;
            mainSplit.IsSplitterFixed = false;
            SetSplit(mainSplit, splitBeforeMap);
            // the tree was filled while hidden: from its top again, the picked row in view (it came back scrolled, its
            // section's heading out of sight)
            BeginInvoke(() => { if (catTree.Nodes.Count > 0) catTree.TopNode = catTree.Nodes[0]; catTree.SelectedNode?.EnsureVisible(); });
        }
        mapPage.Visible = false;
        listArea.Visible = true;
        dockTab.Visible = true;
        if (settings.LookDocked && settings.LookOpen) dockPanel.Visible = dockSplit.Visible = true;
        UpdateRail();
    }

    /// <summary>The Map page's "Generic enemy spots" item (one object: MapItem rows compare entries).</summary>
    readonly Entry genericEntry = WorldSpots.GenericEntry();

    /// <summary>An entry's dot colour on the maps: its own map colour if picked, else its glow colour.</summary>
    Color MapColour(Entry e) => project.MapDot(e, GlowColour(e));
    /// <summary>An entry's icon in its map pins: its category's (the generic enemy spots: a target).</summary>
    string MapIcon(Entry e) => project.MapIcon(e, CategoryIcon(e));
    bool IconPicked(Entry e) => project.MapIcons.ContainsKey(e.Id);
    string CategoryIcon(Entry e) => cats.FirstOrDefault(c => c.Name == e.Category) is Category c ? CatIcons.KindOf(c) : "target";
    Color GlowColour(Entry e) => e.Id == WorldSpots.GenericId ? WorldSpots.GenericColour :
        Materials.Parse(cats.FirstOrDefault(c => c.Name == e.Category) is Category cat ? project.StyleOf(e, cat).GlowColor : "#00E5FF");

    List<WorldSpots.Spot> MapPinsOf(Entry e) =>
        mapPins.TryGetValue(e.Id, out var p) ? p : mapPins[e.Id] = worldSpots!.For(e, index!);
    /// <summary>A map row of several entries (MapItem): its pins, random spawns judged against the whole row.</summary>
    List<WorldSpots.Spot> MapRowPins(List<Entry> es) => worldSpots!.For(es, index!);

    readonly List<Action> worldWaiting = new();
    /// <summary>A small copy of the paper map (1024 px) for the look panel's preview.</summary>
    Bitmap? paperSmall;

    /// <summary>World positions and the map picture, loaded once in the background (the Map page, the look panel's
    /// small map); then <paramref name="ready"/> runs.</summary>
    void EnsureWorld(Action ready)
    {
        if (worldSpots != null) { ready(); return; }
        if (game == null || index == null) return;
        worldWaiting.Add(ready);
        if (mapLoading) return;
        mapLoading = true;
        mapView.Message = Tr("Loading the map...");
        mapView.Invalidate();
        var (g, idx) = (game, index);
        bool said = false; // (loaded at start-up: the "Ready" line stays unless the world had to be read anew)
        Task.Run(() =>
        {
            var ws = WorldSpots.Load(g, idx, s => BeginInvoke(() => { said = true; Status(s); }));
            ws.Warm(idx);
            Bitmap? bmp = null, small = null;
            try { bmp = MapView.LoadPaperMap(g); } catch { }
            if (bmp != null) small = new Bitmap(bmp, 1024, 1024);
            return (ws, bmp, small);
        }).ContinueWith(t => BeginInvoke(() =>
        {
            mapLoading = false;
            if (t.IsFaulted) { worldWaiting.Clear(); mapView.Message = Tf("The map could not be loaded: {0}", t.Exception?.InnerException?.Message ?? ""); mapView.Invalidate(); return; }
            worldSpots = t.Result.ws;
            paperSmall = t.Result.small;
            mapPins.Clear();
            mapView.Message = t.Result.bmp == null ? Tr("The game's map picture was not found.") : "";
            mapView.SetMap(t.Result.bmp);
            mapView.Places.Clear();
            foreach (var m in worldSpots.Markers)
            {
                var (u, v) = WorldSpots.ToMap(m.X, m.Y);
                mapView.Places.Add((new PointF(u * 4096, v * 4096), m.Name, m.Region));
            }
            if (said) Status("");
            if (cats.Count > 0) mapButton.Set(Tr("Map"), MapCount(), mapShown); // the badge counts the map's rows now
            var run = worldWaiting.ToList();
            worldWaiting.Clear();
            foreach (var a in run) a();
        }));
    }

    /// <summary>Random spawns on / off, from the Map page or the look panel's map (both show it): saved with the setup,
    /// for the built Pip-Boy map too.</summary>
    void SetMapRandom(bool on)
    {
        if (project.MapNoRandom == !on) return;
        project.MapNoRandom = !on;
        Save();
        if (mapRandomBox != null && mapRandomBox.Checked != on) mapRandomBox.Checked = on;
        if (worldSpots == null) return;
        if (mapShown) FillMap();
        if (inspItems.Count > 0) UpdateLookMap(inspItems);
    }

    /// <summary>The look panel's map (its card, or big in place of the 3D view): the shown items' spots, zoomed to them (at least a third
    /// of the map across), in their glow colours, drawn at the preview's size. Loads the world in the background the
    /// first time.</summary>
    void UpdateLookMap(List<Entry> items)
    {
        // (no map, or not yet: cleared here only - clearing first and then filling again refit the map, so Random spawns
        // on / off lost the user's zoom, user 2026-12-24)
        if (index == null || items.Count == 0) { inspector.SetMap(0, false, null); return; }
        if (worldSpots == null || paperSmall == null)
        {
            inspector.SetMap(0, false, null);
            if (worldSpots == null) EnsureWorld(() => { if (inspItems.SequenceEqual(items) || inspPart?.Entry == items[0]) UpdateLookMap(items); });
            return;
        }
        // the same pins as the Map page (shapes, icons when zoomed in, hover names), on a zoomable copy of its map
        var layers = MapItem.Make(items.Take(20).SelectMany(Leaves), MapColour, MapPinsOf, MapIcon, IconPicked, MapRowPins, project.MapNoRandom).Where(i => i.Pins.Count > 0).Select(MapLayerOf).ToList();
        int count = layers.Sum(l => l.Pins.Count);
        bool on = items.All(e => project.MapShown.Contains(e.Id));
        // only random spawns while "Random spawns" is off (bobbleheads...): the map stays, with a note and the switch on it
        bool randomOnly = count == 0 && project.MapNoRandom && MapItem.Make(items.Take(20).SelectMany(Leaves), MapColour, MapPinsOf).Any(i => i.Pins.Count > 0);
        if (count == 0 && !randomOnly) { inspector.NoMap(); return; } // placed nowhere: 3D only
        inspector.MapBox.Source = mapView;
        inspector.RandomSpawns = !project.MapNoRandom;
        inspector.SetMap(count, on, layers, MapColour(items[0]), MapIcon(items[0]),
                         randomOnly ? Tr("Only random spawns - tick Random spawns to see them.") : "",
                         on ? Tr("Wheel: zoom · drag: move · double-click: the Map page") : Tr("Wheel: zoom · drag: move"),
                         string.Join("|", items.Take(20).Select(e => e.Id)));
    }

    /// <summary>The items' pins on a piece of the paper map that holds them all, drawn at any size (the look panel's
    /// preview, the Build & save dialog's thumbnail). Null when the map or the world isn't loaded or nothing is placed.</summary>
    (int Count, Func<Size, Bitmap>? Draw) MapPicture(IEnumerable<Entry> items)
    {
        if (index == null || worldSpots == null || paperSmall == null) return (0, null);
        var layers = items.Select(e => (Colour: MapColour(e), Pins: WorldSpots.Sure(MapPinsOf(e), project.MapNoRandom))).Where(l => l.Pins.Count > 0).ToList();
        int count = layers.Sum(l => l.Pins.Count);
        if (count == 0) return (0, null);
        var pts = layers.SelectMany(l => l.Pins.Select(p => { var (u, v) = WorldSpots.ToMap(p.X, p.Y); return new PointF(u * 1024, v * 1024); })).ToList();
        float x0 = pts.Min(p => p.X), x1 = pts.Max(p => p.X), y0 = pts.Min(p => p.Y), y1 = pts.Max(p => p.Y);
        return (count, size =>
        {
            // the area: the pins' bounds (map pixels of the 1024 copy), at least 340 px, the preview's shape, inside the map
            float a = (float)size.Width / size.Height;
            // all the spots in view, never cropped: a tall preview of the whole map gets dark bands above and below
            float w = Math.Max(340, Math.Max((x1 - x0) * 1.2f + 40, ((y1 - y0) * 1.2f + 40) * a)), h = w / a;
            if (w > 1024 && h > 1024) { float f = Math.Max(1024 / w, 1024 / h); w *= f; h *= f; }
            float cx = Math.Clamp((x0 + x1) / 2, Math.Min(w / 2, 512), Math.Max(1024 - w / 2, 512)), cy = Math.Clamp((y0 + y1) / 2, Math.Min(h / 2, 512), Math.Max(1024 - h / 2, 512));
            var src = new RectangleF(cx - w / 2, cy - h / 2, w, h);
            var pic = new Bitmap(size.Width, size.Height);
            using var g = Graphics.FromImage(pic);
            g.Clear(Color.FromArgb(24, 26, 28)); // beyond the map's edge (a tall or wide preview of the whole map)
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            float k = size.Width / w;
            var inMap = RectangleF.Intersect(src, new RectangleF(0, 0, 1024, 1024));
            g.DrawImage(paperSmall, new RectangleF((inMap.X - src.X) * k, (inMap.Y - src.Y) * k, inMap.Width * k, inMap.Height * k), inMap, GraphicsUnit.Pixel);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float r = Math.Clamp(k * 3f, Math.Min(Ui.S(3.5f), size.Width / 60f), Ui.S(6f)); // smaller on a thumbnail (Build & save)
            using var dark = new Pen(Color.FromArgb(20, 20, 20), size.Width < 200 ? 0.5f : Ui.S(1f)); // a thin ring on a thumbnail (else the dots are all ring)
            foreach (var (colour, pins) in layers)
            {
                using var fill = new SolidBrush(colour);
                foreach (var p in pins)
                {
                    var (u, v) = WorldSpots.ToMap(p.X, p.Y);
                    MapView.Pin(g, fill, dark, (u * 1024 - src.X) * k, (v * 1024 - src.Y) * k, r, WorldSpots.Shape(p));
                }
            }
            return pic;
        });
    }

    /// <summary>"+ Add to map" / its menu's "Take off" in the look panel: the shown items go on (or off) the map built into the mod.</summary>
    void LookMapAdd(bool add)
    {
        var items = (inspPart is PartRow mp ? new List<Entry> { mp.Entry } : inspItems).SelectMany(Leaves).Select(e => e.Id).Distinct().ToList();
        if (items.Count == 0) return;
        if (add) project.MapShown.UnionWith(items); else project.MapShown.ExceptWith(items);
        Save();
        UpdateLookMap(inspPart is PartRow p2 ? new List<Entry> { p2.Entry } : inspItems);
        Status(add ? Tf("On your map: {0:N0} item(s) on it now.", MapCount()) : Tf("Taken off your map: {0:N0} item(s) on it now.", MapCount()));
    }

    /// <summary>The dot colour menu (look panel's "On your map ▾", a right-click on the Map page's list): the items' dots on
    /// the maps in a colour of their own, or the glow colour again (user 2026-12-05).</summary>
    /// <param name="mapActions">The look panel's menu: also "Open the Map page" and "Take off the Pip-Boy map".</param>
    ToolStripDropDown DotColourMenu(List<Entry> items, bool mapActions = false)
    {
        var ids = items.Select(e => e.Id).Distinct().ToList();
        bool own = ids.Any(project.MapColours.ContainsKey);
        var drop = new ToolStripDropDown { Padding = Padding.Empty, BackColor = Ui.Line };
        void Use(string? hex)
        {
            drop.Close();
            foreach (var id in ids) if (hex == null) project.MapColours.Remove(id); else project.MapColours[id] = hex;
            Save();
            if (mapShown) FillMap(); // the rows and pins in the new colour
            UpdateLookMap(inspPart is PartRow p ? new List<Entry> { p.Entry } : inspItems);
        }
        // "Dot colour on the map", the colour dots (the last, "+", any colour), "Same as the glow"
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Ui.Window, Padding = new Padding(Ui.S(8)), Font = Font };
        panel.Controls.Add(new Label { Text = Tr("Dot colour on the map"), AutoSize = true, Font = new Font(Font, FontStyle.Bold), ForeColor = Ui.Fg, Margin = new Padding(3, 0, 3, 4) });
        var swatches = new SwatchRow { Current = MapColour(items[0]) }; // the dots' colour now is ringed
        swatches.Picked += c =>
        {
            if (c is Color colour) { Use(Materials.Hex(colour)); return; }
            drop.Close();
            using var dlg = new ColorDialog { FullOpen = true, Color = MapColour(items[0]) };
            if (dlg.ShowDialog(this) == DialogResult.OK) Use(Materials.Hex(dlg.Color));
        };
        panel.Controls.Add(swatches);
        // own colour: a link back to the glow's; the glow's: says so (a disabled link was grey on grey in dark mode)
        if (own)
        {
            var same = new LinkLabel { Text = Tr("Same as the glow"), AutoSize = true, Margin = new Padding(3, 6, 3, 0), LinkColor = Ui.Accent, ActiveLinkColor = Ui.Accent };
            same.LinkClicked += (_, _) => Use(null);
            panel.Controls.Add(same);
        }
        else panel.Controls.Add(new Label { Text = "✓ " + Tr("Same as the glow"), AutoSize = true, ForeColor = Ui.Fg, Margin = new Padding(3, 6, 3, 0) });
        // the pins' icon, apart from the category's (user 2026-12-06: "as we do with colours")
        void UseIcon(string? kind)
        {
            drop.Close();
            foreach (var id in ids) if (kind == null) project.MapIcons.Remove(id); else project.MapIcons[id] = kind;
            Save();
            if (mapShown) FillMap();
            UpdateLookMap(inspPart is PartRow p ? new List<Entry> { p.Entry } : inspItems);
        }
        panel.Controls.Add(new Label { Text = Tr("Icon on the map"), AutoSize = true, Font = new Font(Font, FontStyle.Bold), ForeColor = Ui.Fg, Margin = new Padding(3, Ui.S(12), 3, 4) });
        var iconGrid = new IconGrid { Colour = MapColour(items[0]), Current = MapIcon(items[0]) };
        iconGrid.Picked += k => UseIcon(k == CategoryIcon(items[0]) ? null : k);
        panel.Controls.Add(iconGrid);
        if (ids.Any(project.MapIcons.ContainsKey))
        {
            var sameIcon = new LinkLabel { Text = Tr("Same as the category"), AutoSize = true, Margin = new Padding(3, 6, 3, 0), LinkColor = Ui.Accent, ActiveLinkColor = Ui.Accent };
            sameIcon.LinkClicked += (_, _) => UseIcon(null);
            panel.Controls.Add(sameIcon);
        }
        else panel.Controls.Add(new Label { Text = "✓ " + Tr("Same as the category"), AutoSize = true, ForeColor = Ui.Fg, Margin = new Padding(3, 6, 3, 0) });
        panel.Controls.Add(new Label { Text = Tr("Icons show when zoomed in; items with very many spots keep plain dots."), AutoSize = true, MaximumSize = new Size(iconGrid.Width, 0), ForeColor = Ui.Muted, Margin = new Padding(3, 4, 3, 0) });
        // the look panel's "On your map ▾": everything about the map in one menu (user 2026-12-06)
        if (mapActions)
        {
            panel.Controls.Add(new Label { AutoSize = false, Height = Math.Max(1, Ui.S(1)), Width = iconGrid.Width, BackColor = Ui.Line, Margin = new Padding(3, 8, 3, 4) });
            LinkLabel Action(string text, Action act)
            {
                var l = new LinkLabel { Text = text, AutoSize = true, UseMnemonic = false, LinkBehavior = LinkBehavior.HoverUnderline, LinkColor = Ui.Fg, ActiveLinkColor = Ui.Accent, Margin = new Padding(3, 3, 3, 3) };
                l.LinkClicked += (_, _) => { drop.Close(); act(); };
                panel.Controls.Add(l);
                return l;
            }
            Action(Tr("Open the Map page"), () => ShowOnMap(items));
            Action(Tr("Remove from map"), () => LookMapAdd(false));
        }
        panel.Size = panel.PreferredSize;
        drop.Items.Add(new ToolStripControlHost(panel) { Padding = Padding.Empty, Margin = new Padding(1), AutoSize = false, Size = panel.Size });
        drop.Closed += (_, _) => BeginInvoke(() => drop.Dispose());
        return drop;
    }

    /// <summary>How many items are on your map (the Map page's ticks): the Map button's badge, the Build &amp; save note.</summary>
    /// <summary>How many rows are ticked on the Map page: the same item in several categories (Brain Fungus in Plants (all)
    /// and Plants (Common)) and items with the same spots are one row there, so one here (user 2026-12-24: one row ticked,
    /// the badge said 4). Before the world is loaded: by name.</summary>
    int MapCount(HashSet<string>? shown = null)
    {
        shown ??= project.MapShown;
        var on = cats.SelectMany(c => c.Entries).SelectMany(Leaves).Where(e => e.Group == null && shown.Contains(e.Id)).DistinctBy(e => e.Id).ToList();
        int generic = shown.Contains(WorldSpots.GenericId) ? 1 : 0;
        if (worldSpots == null || index == null) return on.Select(e => e.Shown).Distinct(StringComparer.OrdinalIgnoreCase).Count() + generic;
        // as MapItem.Make groups the rows: the same spots = one row; placed nowhere: one per name
        return on.Select(e => MapPinsOf(e) is { Count: > 0 } p ? string.Join(";", p.Select(s => $"{s.X:0},{s.Y:0}").Order()) : "none:" + e.Shown.ToLowerInvariant())
                 .Distinct().Count() + generic;
    }

    /// <summary>The map's rows and pins from what is ticked now (each item in its glow colour; items with the same spots
    /// as one row). The first time the game's map picture and the world positions load in the background.</summary>
    void FillMap()
    {
        if (game == null || index == null) return;
        if (mapRandomBox != null) mapRandomBox.Checked = !project.MapNoRandom; // (another setup loaded since)
        if (worldSpots == null) { EnsureWorld(() => { if (mapShown) FillMap(); }); return; }
        // the list holds the scope (picks / a category); the map also keeps everything that is on, wherever it is listed
        var scope = MapScopeEntries();
        mapScopeIds = scope.Select(e => e.Id).ToHashSet();
        var on = MapOn;
        var onEntries = cats.SelectMany(c => c.Entries).SelectMany(Leaves).Append(genericEntry).Where(e => on.Contains(e.Id));
        mapItems = MapItem.Make(scope.Concat(onEntries).Concat(mapExtra), MapColour, MapPinsOf, MapIcon, IconPicked, MapRowPins, project.MapNoRandom);
        mapLayers.Clear();
        mapView.Layers.Clear();
        mapSearchExtra.Clear();
        foreach (var it in mapItems) AddMapLayer(it);
        FillMapTree();
        if (mapFocus)
        {
            mapFocus = false;
            var zoom = mapZoomIds;
            mapZoomIds = null;
            mapView.FitTo(zoom == null ? mapView.Layers.Where(l => l.Visible).SelectMany(l => l.Pins).Select(p => p.At)
                                       : mapLayers.Where(kv => kv.Value.Visible && kv.Key.Entries.Any(e => zoom.Contains(e.Id))).SelectMany(kv => kv.Value.Pins).Select(p => p.At));
            // opened for an item (look panel): its row picked, so its pins stand out (user 2026-12-06)
            if (zoom != null && mapTree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>().Prepend(n))
                    .FirstOrDefault(n => n.Tag is MapItem mi && mi.Entries.Any(e => zoom.Contains(e.Id))) is TreeNode row)
            {
                row.Parent?.Expand();
                mapTree.SelectedNode = row;
                row.EnsureVisible();
            }
        }
        mapView.Invalidate();
    }

    /// <summary>The Map page's list: a category per group (sorted by name), its items with their colour and spot count;
    /// the search keeps the items whose name (or a merged item's names) has the text.</summary>
    void FillMapTree()
    {
        if (worldSpots == null) return; // (typed while the map still loads: filled once it has)
        filling = true;
        mapTree.BeginUpdate();
        mapTree.Nodes.Clear();
        var images = mapTree.ImageList!.Images;
        images.Clear();
        images.Add(new Bitmap(Ui.S(16), Ui.S(16))); // categories: no dot
        // each row's pin as on the map: its colour and its icon (user 2026-12-06: a picked icon showed nowhere in the list)
        var byPin = new Dictionary<(int, string), int>();
        int Dot(Color c, string icon)
        {
            if (byPin.TryGetValue((c.ToArgb(), icon), out int i)) return i;
            int n = Ui.S(16);
            var dot = new Bitmap(n, n);
            using (var gr = Graphics.FromImage(dot))
            {
                gr.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using var b = new SolidBrush(c);
                using var ring = new Pen(Color.FromArgb(20, 20, 20), Math.Max(1f, Ui.S(1f)));
                MapView.Pin(gr, b, ring, n / 2f, n / 2f, icon.Length > 0 ? n / 2f - 1 : n * 0.3f, 0, icon);
            }
            images.Add(dot);
            return byPin[(c.ToArgb(), icon)] = images.Count - 1;
        }
        bool allPicks = mapScopeNode == null || mapScopeNode.Tag as string == Picks;
        mapScope.Text = (allPicks ? Tr("Your picks and what else is on the map")
                      : mapScopeNode!.Tag is string ps && ps.StartsWith(Picks + ":") ? Tf("Your picks: {0}", MapScopeName(mapScopeNode))
                      : mapScopeNode.Tag is Category ? MapScopeName(mapScopeNode)
                      : Tf("All of {0}", MapScopeName(mapScopeNode))) + "  ▾";
        string q = mapSearch.Text.Trim();
        // the last search's extra rows go again (those switched on stay: they are on the map now)
        foreach (var old in mapSearchExtra.Where(i => !i.Shown(MapOn)).ToList())
        {
            if (mapLayers.Remove(old, out var l)) mapView.Layers.Remove(l);
            mapItems.Remove(old);
        }
        mapSearchExtra.Clear();
        bool Match(MapItem i) => q.Length == 0 || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                 || i.Entries.Any(e => e.Shown.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        var list = mapItems.Where(i => i.Entries.Any(e => mapScopeIds.Contains(e.Id)) && Match(i)).ToList();
        ShowMapFilter(q, list.Count(i => i.Shown(MapOn)), mapItems.Count(i => i.Shown(MapOn) && i.Pins.Count > 0));
        TreeNode Node(MapItem it)
        {
            int img = it.Pins.Count > 0 ? Dot(it.Colour, it.Icon) : 0;
            bool mapOnly = it.Entries.All(e => !project.Selected.Contains(e.Id));
            string tip = string.Join("\n", new[]
            {
                it.Note,
                mapOnly ? Tr("Not selected for glowing - ticked here it is still on the map (no glow in the game)") : "",
                it.Pins.Count == 0 ? Tr("Not placed in the world (only in inventories, vendors or events)") : "",
                it.RandomPins > 0 ? Tr("Ring = random spawn: often something else there") + "." : "",
            }.Where(s => s.Length > 0));
            return new TreeNode(it.Pins.Count > 0 ? $"{it.Name}  · {MapItem.CountText(it.Pins.Count, it.RandomPins)}" : it.Name)
            {
                Tag = it, ImageIndex = img, SelectedImageIndex = img, ToolTipText = tip, StateImageIndex = it.Pins.Count > 0 ? 0 : -1,
                ForeColor = mapOnly || it.Pins.Count == 0 ? Ui.Muted : Color.Empty, // (empty: follows the tree's, also after a theme switch)
            };
        }
        TreeNode Group(string key, string text, IEnumerable<MapItem> items, bool muted = false)
        {
            var cn = new TreeNode(text) { Tag = key, ImageIndex = 0, SelectedImageIndex = 0 };
            if (muted) cn.ForeColor = Ui.Muted;
            foreach (var it in items) cn.Nodes.Add(Node(it));
            mapTree.Nodes.Add(cn);
            return cn;
        }
        var groups = list.Where(i => i.Pins.Count > 0).GroupBy(i => i.Category).OrderBy(g => Loc.Name(g.Key), StringComparer.CurrentCultureIgnoreCase).ToList();
        foreach (var g in groups) Group(g.Key, Tf("{0}  ({1:N0})", Loc.Name(g.Key), g.Count()), g);
        // searching: also items that aren't in this list (to put anything on the map)
        if (q.Length >= 2)
        {
            var here = list.SelectMany(i => i.Entries).Select(e => e.Id).ToHashSet();
            var more = cats.SelectMany(c => c.Entries).SelectMany(Leaves).Where(e => !here.Contains(e.Id) && e.Shown.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                           .GroupBy(e => e.Id).Select(g => g.First()).Take(150).ToList();
            // (one already on the map, from another category, is reused: no second layer)
            var known = mapItems.Where(i => !list.Contains(i)).ToDictionary(i => i.Entries[0].Id, i => i);
            var extra = MapItem.Make(more, MapColour, MapPinsOf, MapIcon, IconPicked, MapRowPins, project.MapNoRandom).Where(i => i.Pins.Count > 0)
                               .Select(i => known.GetValueOrDefault(i.Entries[0].Id) ?? i).Distinct().ToList();
            if (extra.Count > 0)
            {
                foreach (var it in extra.Where(i => !mapLayers.ContainsKey(i))) { mapItems.Add(it); AddMapLayer(it); mapSearchExtra.Add(it); }
                Group("\u0001more", Tf("Other items ({0:N0})", extra.Count), extra);
            }
        }
        var nowhere = list.Where(i => i.Pins.Count == 0).ToList();
        if (nowhere.Count > 0)
            Group("\u0001nowhere", Tf("Not placed in the world ({0:N0})", nowhere.Count), nowhere, true).ToolTipText = Tr("Not placed in the world (only in inventories, vendors or events)");
        MapTreeStates();
        // open: while searching, what the user opened, one category, or what has something on
        foreach (TreeNode cn in mapTree.Nodes)
            if (q.Length > 0 && cn.Tag as string != "\u0001nowhere" || mapOpen.Contains((string)cn.Tag) || groups.Count == 1 && cn.Tag as string == groups[0].Key
                || cn.StateImageIndex is 1 or 2)
                cn.Expand();
        if (mapTree.Nodes.Count == 0)
            mapTree.Nodes.Add(new TreeNode(mapItems.Count == 0 ? Tr("Nothing picked yet - pick a category on the left to put its items on the map") : Tr("Nothing found"))
                              { ForeColor = Ui.Muted, ImageIndex = 0, SelectedImageIndex = 0, StateImageIndex = -1 });
        if (mapTree.Nodes.Count > 0) mapTree.Nodes[0].EnsureVisible();
        mapTree.EndUpdate();
        filling = false;
        mapView.Invalidate();
    }

    /// <summary>The left column's name for a node (its nodes are drawn, they carry no text).</summary>
    string MapScopeName(TreeNode n) => n.Tag switch
    {
        Category c => c.Shown,
        CatGroup g => Loc.Name(g.Name),
        string s when s == Picks => Tr("Your picks"),
        string s when s.StartsWith(Picks + ":") => Title(s[(Picks.Length + 1)..]),
        string s when s == Catalog.AllSection => Tr("Everything else"),
        string s => Title(s),
        _ => "",
    };

    /// <summary>A row's pins as a map layer (shown when it is on).</summary>
    void AddMapLayer(MapItem it)
    {
        var layer = MapLayerOf(it);
        layer.Visible = it.Shown(MapOn);
        mapLayers[it] = layer;
        mapView.Layers.Add(layer);
    }

    /// <summary>Per item form id: the categories it is listed in (for <see cref="RandomNote"/>).</summary>
    Dictionary<uint, HashSet<string>>? randomCats;

    /// <summary>The hover text of a row's ring pins when its random spawns only ever give other things of its own
    /// category (every bobblehead spot gives a bobblehead, 2026-12-07: "often something else" was wrong there);
    /// "" = the general text.</summary>
    string RandomNote(MapItem it)
    {
        if (it.RandomPins == 0 || worldSpots == null || index == null) return "";
        if (randomCats == null)
        {
            randomCats = new();
            foreach (var e in cats.SelectMany(c => c.Entries).Where(e => e.Group == null))
                foreach (var f in worldSpots.FormIds(e, index))
                    (randomCats.TryGetValue(f, out var s) ? s : randomCats[f] = new()).Add(e.Category);
        }
        var others = worldSpots.RandomOthers(it.Entries, index);
        return others.Count > 0 && others.All(f => randomCats.TryGetValue(f, out var s) && s.Contains(it.Category))
            ? Tf("random spawn: can be another item from \"{0}\"", Loc.Name(it.Category)) : "";
    }

    MapView.Layer MapLayerOf(MapItem it)
    {
        var layer = new MapView.Layer { Name = it.Name, Colour = it.Colour, Category = it.Category, Icon = it.Icon, IconPicked = it.IconPicked, RandomNote = RandomNote(it) };
        foreach (var p in it.Pins.OrderBy(s => s.Maybe)) // sure pins first: MapView skips a pin whose cell is taken
        {
            var (u, v) = WorldSpots.ToMap(p.X, p.Y);
            layer.Pins.Add((new PointF(u * 4096, v * 4096), worldSpots!.Note(p), WorldSpots.Shape(p)));
        }
        return layer;
    }

    /// <summary>The bottom bar's "★ N selected".</summary>
    void UpdateTray(List<Entry> ticked) => picksLink.Text = Tf("★ {0:N0} selected", ticked.Count);

    /// <summary>The category list (layout A): the section as a heading, then one row per category with its
    /// counts on the right - amber when something in it is selected.</summary>
    void DrawCatNode(object? sender, DrawTreeNodeEventArgs e)
    {
        if (e.Node == null || e.Bounds.Height <= 0) return;
        var g = e.Graphics;
        var row = new Rectangle(0, e.Bounds.Top, catTree.ClientSize.Width, e.Bounds.Height);
        using (var bg = new SolidBrush(catTree.BackColor)) g.FillRectangle(bg, row);
        bool sel = (e.State & TreeNodeStates.Selected) != 0;
        var n = e.Node;
        string name, count;
        bool lit;
        if (n.Tag is CatGroup grp)
        {
            // a sub-heading: small muted caps with a fold arrow, what's selected under it on the right
            int t = CatNodes(n.Parent!).Select(x => (Category)x.Tag).Where(x => x.Group == grp.Name).Sum(TickedIn);
            var arrow = new Rectangle(row.Left + Ui.S(8), row.Top, Ui.S(12), row.Height);
            TextRenderer.DrawText(g, n.IsExpanded ? "▾" : "▸", GroupFont, arrow, Ui.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            var label = new Rectangle(arrow.Right + Ui.S(2), row.Top + Ui.S(3), row.Width - arrow.Right - Ui.S(50), row.Height - Ui.S(3));
            TextRenderer.DrawText(g, Loc.Name(grp.Name).ToUpper(), GroupFont, label, Ui.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (t > 0)
                TextRenderer.DrawText(g, t.ToString("N0"), GroupFont, new Rectangle(row.Right - Ui.S(60), row.Top + Ui.S(3), Ui.S(50), row.Height - Ui.S(3)), Ui.Accent,
                                      TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
            return;
        }
        if (n.Parent == null)
        {
            // the heading: section name, then how much of it is selected
            int total, all;
            if (n.Tag is Picks) { total = Ticked().Count; all = 0; name = Tr("Your picks"); }
            else
            {
                var sc = cats.Where(c => c.Section == (string)n.Tag!).ToList();
                total = sc.Sum(TickedIn); all = sc.Sum(c => c.Entries.Count);
                name = n.Tag as string == Catalog.AllSection ? Tr("Everything else") : Title((string)n.Tag!);
            }
            count = all > 0 ? Tf("{0:N0} of {1:N0} selected", total, all) : Tf("{0:N0} selected", total);
            lit = sel;
        }
        else if (n.Tag is Category c)
        {
            int t = TickedIn(c);
            name = c.Shown;
            count = t > 0 ? $"{t} / {c.Entries.Count}" : $"{c.Entries.Count}";
            lit = t > 0;
        }
        else
        {
            // a part of Your picks ("Enemies  12")
            var s = ((string)n.Tag!)[(Picks.Length + 1)..];
            int t = TickedInSection(s).Count; // as the rail badge: shared models count in each section (user, 2026-11-25)
            name = Title(s); count = t.ToString(); lit = t > 0;
        }
        var g2 = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (sel)
        {
            using var b = new SolidBrush(Ui.Sel);
            using var p = Ui.Round(new RectangleF(row.Left + 1, row.Top + 1, row.Width - 3, row.Height - 2), Ui.S(5f));
            g.FillPath(b, p);
        }
        g.SmoothingMode = g2;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        using var countFont = new Font(Loc.UiFont, 8.5f, lit && n.Parent != null ? FontStyle.Bold : FontStyle.Regular);
        var countFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.Right;
        var cw = TextRenderer.MeasureText(g, count, countFont, Size.Empty, countFlags).Width;
        var countBox = new Rectangle(row.Right - cw - Ui.S(10), row.Top, cw + Ui.S(4), row.Height);
        TextRenderer.DrawText(g, count, countFont, countBox, lit && n.Parent != null ? Ui.Accent : Ui.Muted, countFlags);
        var nameFont = n.Parent == null ? SectionFont : sel ? SelectedNameFont : catTree.Font;
        int nameLeft = row.Left + Ui.S(n.Parent == null ? 6 : 12);
        if (n.Tag is Category ic)
        {
            // its icon in front of the name, so the categories don't blend into one block of text
            int side = Math.Min(Ui.S(16), row.Height - 4);
            CatIcons.Draw(g, ic, new RectangleF(nameLeft, row.Top + (row.Height - side) / 2f, side, side), sel || lit ? Ui.Fg : Ui.Muted);
            nameLeft += side + Ui.S(7);
        }
        var nameBox = new Rectangle(nameLeft, row.Top, countBox.Left - nameLeft - Ui.S(4), row.Height);
        TextRenderer.DrawText(g, name, nameFont, nameBox, Ui.Fg, flags);
    }
    static readonly Font SelectedNameFont = new(Loc.UiFont, 10f, FontStyle.Bold);
    static readonly Font GroupFont = new(Loc.UiFont, 8f, FontStyle.Bold);
    static readonly Font SharedFont = new(Loc.UiFont, 8f);

    /// <summary>Categories the tree and the search show: all of them (the "everything else" section is always on).</summary>
    IEnumerable<Category> ShownCats => cats;

    int TickedIn(Category c) => c.Entries.Count(IsTicked);

    /// <summary>Node texts with tick counts. Changing a node's text doesn't change the selection, so this is
    /// safe while a tick event is running.</summary>
    void RefreshCategoryCounts()
    {
        UpdateRail();
        catTree.Invalidate();
        list.RefreshHeader(); // its tick box follows the ticks
        foreach (TreeNode sec in roots)
        {
            if (sec.Tag is Picks)
            {
                var ticked = Ticked();
                var picksText = Tf("★ Your picks  ({0})      ", ticked.Count);
                if (sec.Text != picksText) sec.Text = picksText;
                foreach (TreeNode part in sec.Nodes)
                {
                    var s = ((string)part.Tag)[(Picks.Length + 1)..];
                    var partText = $"{Title(s)}  ({TickedInSection(s).Count})";
                    if (part.Text != partText) part.Text = partText;
                }
                continue;
            }
            int total = 0, all = 0;
            foreach (TreeNode n in CatNodes(sec))
            {
                if (n.Tag is not Category c) continue;
                int t = TickedIn(c);
                total += t;
                all += c.Entries.Count;
                // categories with something selected stand out (bold green, a dot) in the long list
                var text = t > 0 ? $"● {c.Name}  ({t} / {c.Entries.Count})      " : $"{c.Name}  ({t} / {c.Entries.Count})"; // ticked / everything in it
                if (n.Text != text) n.Text = text;
                MarkSelected(n, t > 0, null);
            }
            var name = sec.Tag as string ?? "";
            // trailing spaces: a bold node font is wider than the tree font and would be clipped
            var secText = Tf("{0}  ({1} of {2:N0} selected)      ", Title(name), total, all);
            if (sec.Text != secText) sec.Text = secText;
            MarkSelected(sec, total > 0, SectionFont);
        }
    }

    static readonly Color SelectedCatColor = Color.FromArgb(20, 125, 60);

    static void MarkSelected(TreeNode n, bool on, Font? baseFont)
    {
        var colour = on ? SelectedCatColor : Color.Empty;
        var font = on ? SectionFont : baseFont;
        if (n.ForeColor != colour) n.ForeColor = colour;
        if (n.NodeFont != font) n.NodeFont = font;
    }

    /// <summary>Your picks, plus the rows unchecked there since it was opened (in list order).</summary>
    List<Entry> PicksWithKept()
    {
        var ids = Ticked().Select(e => e.Id).ToHashSet();
        return cats.SelectMany(c => c.Entries).Where(e => ids.Contains(e.Id) || keepShown.Contains(e.Id) && !IsTicked(e)).ToList();
    }

    /// <summary>Everything ticked in a section, shared models included (Fuel Canister is in Junk AND Events - raid): a
    /// part of Your picks lists and counts what the section itself has ticked, the same as its rail badge (user,
    /// 2026-11-25: picked in Events but only listed under Junk; the counts didn't match).</summary>
    List<Entry> TickedInSection(string section) => cats.Where(c => c.Section == section).SelectMany(c => c.Entries).Where(e => project.Selected.Contains(e.Id)).ToList();

    /// <summary>A part of Your picks, plus the rows unchecked there since it was opened.</summary>
    List<Entry> SectionPicksWithKept(string section) =>
        cats.Where(c => c.Section == section).SelectMany(c => c.Entries).Where(e => project.Selected.Contains(e.Id) || keepShown.Contains(e.Id) && !IsTicked(e)).ToList();

    /// <summary>Everything ticked, shared models included: each category's own entry by its own name (user, 2026-11-25:
    /// Fuel Canister picked in Events - raid was hidden behind its Junk twin, and the sections didn't add up).</summary>
    List<Entry> Ticked() => cats.SelectMany(c => c.Entries).Where(e => project.Selected.Contains(e.Id)).ToList();

    static string Title(string section) => section == Catalog.AllSection ? Tr("Everything else")
        : section.Length == 0 ? "" : Loc.Name(section[..1] + section[1..].ToLowerInvariant());


    void ShowCategory()
    {
        catDesc.Height = Ui.S(66);
        if (IsPicks)
        {
            var part = PicksSection;
            var ticked = part == null ? Ticked() : TickedInSection(part);
            catTitle.Text = part == null ? Tf("Your picks ({0})", ticked.Count) : Tf("Your picks: {0} ({1})", Title(part), ticked.Count);
            catDesc.Text = ticked.Count == 0
                ? Tr("Nothing selected yet. Pick a category above and select what you want to highlight.")
                : Tr("Everything you selected is listed on the right - deselect there to remove it. The look panel changes the look of all of it at once.");
            FitInfo();
            return;
        }
        if (CurrentSection is string s)
        {
            catTitle.Text = Title(s);
            catDesc.Text = Tf("Everything in {0}. The look panel changes all its categories at once; pick one of them to set just that one.", Title(s));
            FitInfo();
            return;
        }
        if (Current is not Category c) return;
        catTitle.Text = c.Shown;
        catDesc.Text = Tr(c.Description);
        FitInfo();
    }

    Style LookOf(Category c) => project.CategoryStyles.GetValueOrDefault(c.Name) ?? c.DefaultStyle;

    /// <summary>Priority tiers (one colour each) by category name / section; null = left alone (enemies, foliage).</summary>
    static (string Colour, string Tier)? PriorityOf(Category c)
    {
        if (c.Section == "ENEMIES" || c.Name.StartsWith("Foliage")) return null;
        bool Has(string pattern) => System.Text.RegularExpressions.Regex.IsMatch(c.Name, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (Has("bobble|magazine|plan|recipe|treasure|legendary|cap stash|mod box")) return ("#FFFFFF", Tr("white - rare"));
        if (Has("xp|loot|event|expedition|raid|vending|workbench|storage")) return ("#FFC830", Tr("gold - worth a detour"));
        if (c.Section == "JUNK" || Has("junk|misc|clothes|outfit|apparel|weapon|camp items|everything")) return ("#FF4A3A", Tr("red - junk"));
        return ("#50FF70", Tr("green - useful (aid, food, plants, ammo...)"));
    }

    /// <summary>Edit > Colour by priority: every category's glow + marker colour by how much it's worth (own item looks stay).</summary>
    void PriorityColours()
    {
        var tiers = cats.Select(c => PriorityOf(c)?.Tier).Where(t => t != null).Distinct();
        if (MessageBox.Show(this, Tr("Give every category a colour by how much it's worth:\n\n  ") + string.Join("\n  ", tiers) +
                            Tr("\n\nEnemies and foliage keep theirs, and items with their own look too. Undo with Ctrl+Z."),
                            Tr("Colour by priority"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        foreach (var c in cats)
            if (PriorityOf(c) is { } p)
            {
                var st = LookOf(c).Clone();
                st.GlowColor = st.BeamColor = p.Colour;
                project.CategoryStyles[c.Name] = st;
            }
        Save();
        RefreshColours();
        ShowInspector();
        Status(Tr("Categories coloured by priority."));
    }
    /// <summary>The info box under the tree only takes the room its text needs.</summary>
    void FitInfo()
    {
        int w = Math.Max(100, infoBox.ClientSize.Width);
        catDesc.Height = Math.Max(catDesc.Height, TextRenderer.MeasureText(catDesc.Text, catDesc.Font, new Size(w, 0), TextFormatFlags.WordBreak).Height + 6);
        infoBox.Height = catDesc.Height + 8;
    }

    /// <summary>Back where the window was last time (if that place is still on a screen), same size and column width.</summary>
    void RestoreWindow(SplitContainer split)
    {
        if (settings.Layout < 2)
        {
            // the window was sized for the old two-pane layout: once, open wider for the look panel
            var area = Screen.FromControl(this).WorkingArea;
            if (settings.Window is { Length: 4 } old) settings.Window = new[] { old[0], old[1], Math.Max(old[2], Math.Min(1560, area.Width)), old[3] };
            if (settings.Window is { Length: 4 } wv && wv[0] + wv[2] > area.Right) wv[0] = Math.Max(area.Left, area.Right - wv[2]);
            settings.LeftWidth = Math.Min(settings.LeftWidth, 300);
            settings.Layout = 2;
        }
        if (settings.Layout < 3)
        {
            // the section rail now sits left of the categories: once, that much wider
            settings.LeftWidth += rail.Width;
            settings.Layout = 3;
        }
        if (settings.Window is { Length: 4 } w)
        {
            var r = new Rectangle(w[0], w[1], Math.Max(900, w[2]), Math.Max(600, w[3]));
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(r))) { StartPosition = FormStartPosition.Manual; Bounds = r; }
        }
        if (settings.Maximized) WindowState = FormWindowState.Maximized;
        // started minimized: the split has next to no width yet, so its distance waits for the first real size
        void Apply() => SetSplit(split, Math.Clamp(Ui.S(settings.LeftWidth), Ui.S(300), Math.Max(Ui.S(300), split.Width - Ui.S(300))));
        if (split.Width >= Ui.S(600)) { Apply(); return; }
        EventHandler? later = null;
        later = (_, _) => { if (split.Width < Ui.S(600)) return; split.SizeChanged -= later; Apply(); };
        split.SizeChanged += later;
    }

    /// <summary>Sets a splitter's distance clamped to what it allows now; skipped while it is too narrow (minimized),
    /// where SplitterDistance would throw.</summary>
    static void SetSplit(SplitContainer split, int value)
    {
        int max = split.Width - split.Panel2MinSize - split.SplitterWidth;
        if (max < split.Panel1MinSize) return;
        split.SplitterDistance = Math.Clamp(value, split.Panel1MinSize, max);
    }

    void RememberWindow(SplitContainer split)
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        settings.Window = new[] { b.X, b.Y, b.Width, b.Height };
        settings.Maximized = WindowState == FormWindowState.Maximized;
        settings.LeftWidth = Ui.U(mapShown ? splitBeforeMap : split.SplitterDistance); // kept in 100 % pixels (not the Map page's narrow one)
        settings.Save();
    }

    /// <summary>Opens the pop-up look editor next to <paramref name="anchor"/> (screen coordinates): to its right
    /// when there is room, else to its left; kept on the screen.</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);

    /// <summary>The docked look panel, made once: [⧉ Detach] over the editor, a splitter to drag its width, and the edge
    /// tab (open / close; while the editor floats it docks it again).</summary>
    void BuildLookDock(Panel centre)
    {
        inspector.Detach.Click += (_, _) => SetLookDocked(false);
        var tip = new ToolTip();
        tip.SetToolTip(inspector.Detach, Tr("Float the look editor in its own window (drag it to this window's right edge to dock it again)."));
        dockPanel.Controls.Add(dockInside);
        // docked from the last added: the tab at the edge, the panel left of it, the splitter, the list fills the rest
        centre.Controls.Add(dockSplit);
        centre.Controls.Add(dockPanel);
        centre.Controls.Add(dockTab);
        dockSplit.SplitterMoved += (_, _) => { settings.DockWidth = Ui.U(dockPanel.Width); settings.Save(); };
        // opened at start-up the window wasn't maximised yet: its width came from the small window and stayed squeezed until
        // closed and opened again (user, 2026-11-25) - follow the room (the saved width, as far as it fits)
        centre.Resize += (_, _) =>
        {
            if (!dockPanel.Visible || centre.ClientSize.Width <= 0) return;
            int w = DockWidthIn(centre.ClientSize.Width);
            if (dockPanel.Width != w) dockPanel.Width = w;
        };
        dockTab.Click += (_, _) => { if (settings.LookDocked) OpenDock(!dockPanel.Visible); else SetLookDocked(true); };
        tip.SetToolTip(dockTab, Tr("Open / close the look editor (Ctrl+L)"));
        UpdateDockTab();
        // (it opens again once the game is read - LoadGame; while loading it showed an empty, broken-looking editor - user, 2026-11-20)
    }

    void UpdateDockTab() => dockTab.Text = !settings.LookDocked ? "◀  " + Tr("Dock the look editor here")
                                         : dockPanel.Visible ? "▶  " + Tr("Look") : "◀  " + Tr("Look");

    /// <summary>Opens / closes the docked look panel (it keeps showing the picked row's or category's look).</summary>
    void OpenDock(bool open)
    {
        if (open)
        {
            if (inspector.Parent != dockInside) dockInside.Controls.Add(inspector);
            inspector.Docked = true;
            dockPanel.Width = DockWidthIn(dockPanel.Parent!.ClientSize.Width);
            Ui.Apply(dockPanel);
        }
        dockPanel.Visible = dockSplit.Visible = open;
        UpdateDockTab();
        if (settings.LookOpen != open) { settings.LookOpen = open; settings.Save(); }
        if (!open) list.Focus();
    }

    /// <summary>The ⧉ Detach button (false) / the edge tab while it floats (true).</summary>
    void SetLookDocked(bool docked)
    {
        settings.LookDocked = docked;
        settings.Save();
        if (docked) { lookPopup?.Hide(); OpenDock(true); }
        else { dockPanel.Visible = dockSplit.Visible = false; UpdateDockTab(); EditLookOfSelection(); }
    }

    bool popupDragging;
    DockHint? dockHint;

    /// <summary>The docked panel's width in a centre area <paramref name="room"/> wide.</summary>
    int DockWidthIn(int room) => Math.Clamp(Ui.S(settings.DockWidth > 0 ? settings.DockWidth : 760), Ui.S(380), Math.Max(Ui.S(380), room - dockTab.Width - Ui.S(300)));

    /// <summary>The mouse (dragging the pop-up) is at the main window's right edge: inside its last strip or just past it.</summary>
    bool InDockZone(Point mouse)
    {
        if (WindowState == FormWindowState.Minimized) return false;
        int zone = Ui.S(110);
        return mouse.Y >= Top && mouse.Y <= Bottom && mouse.X >= Right - zone && mouse.X <= Right + zone / 3;
    }

    /// <summary>The tinted "Let go to dock" area where the docked panel would be (under the dragged pop-up).</summary>
    void ShowDockHint(bool show)
    {
        // the dragged pop-up goes see-through over the area, so the hint shows under it
        if (lookPopup != null) { double o = show ? 0.7 : 1.0; if (lookPopup.Opacity != o) lookPopup.Opacity = o; }
        if (!show) { if (dockHint is { Visible: true }) dockHint.Hide(); return; }
        var centre = dockPanel.Parent!;
        var area = centre.RectangleToScreen(centre.ClientRectangle);
        int w = DockWidthIn(area.Width);
        dockHint ??= new DockHint { Owner = this, Text = Tr("Let go to dock the look editor here") };
        dockHint.Bounds = new Rectangle(area.Right - w, area.Top, w, area.Height);
        if (!dockHint.Visible) dockHint.Show();
        dockHint.Below(lookPopup!);
    }

    /// <summary>Ctrl+L: the look editor open / closed (docked or floating).</summary>
    void ToggleLook()
    {
        if (settings.LookDocked) OpenDock(!dockPanel.Visible);
        else if (lookPopup is { Visible: true }) lookPopup.Hide();
        else EditLookOfSelection();
    }

    void OpenLookPopup(Rectangle anchor)
    {
        if (settings.LookDocked) { OpenDock(true); return; }
        if (lookPopup == null)
        {
            lookPopup = new SizablePopup
            {
                FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                KeyPreview = true, Padding = new Padding(1), Size = new Size(420, 700), Font = Font, Text = Tr("Look"),
            };
            lookPopupInside = new EdgePanel { Dock = DockStyle.Fill, Padding = new Padding(6) };
            var close = new Button { Text = "✕", Width = 30, Height = 26, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Top | AnchorStyles.Right, TabStop = false };
            close.FlatAppearance.BorderSize = 0;
            close.Location = new Point(lookPopup.Width - close.Width - 6, 4);
            close.Click += (_, _) => lookPopup.Hide();
            lookPopup.Controls.Add(close);
            lookPopup.Controls.Add(lookPopupInside);
            close.BringToFront();
            Ui.Scaled(lookPopup); // (the look editor that goes in it is part of the main window: scaled with it)
            lookPopup.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape) { lookPopup.Hide(); e.Handled = true; }
                else if (e.Control && e.KeyCode is Keys.Z or Keys.Y && !Typing(lookPopup)) { e.Handled = e.SuppressKeyPress = true; UndoRedo(e.KeyCode == Keys.Z && !e.Shift); }
            };
            lookPopup.FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; lookPopup.Hide(); } };
            lookPopup.VisibleChanged += (_, _) => { if (!lookPopup.Visible && !IsDisposed) list.Focus(); };
            lookPopup.Owner = this;
            // no title bar: its edges, padding and the look's title move it like one
            foreach (var c in new Control[] { lookPopup, lookPopupInside }.Concat(inspector.DragHandles))
                c.MouseDown += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    var before = settings.PopupAt;
                    ReleaseCapture();
                    popupDragging = true;
                    SendMessage(lookPopup.Handle, 0xA1, 2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION - returns when the mouse is let go
                    popupDragging = false;
                    bool dock = InDockZone(Cursor.Position);
                    ShowDockHint(false);
                    // let go at the main window's right edge: it docks there (and floats from where it was, next time)
                    if (dock) { settings.PopupAt = before; SetLookDocked(true); }
                };
            // dragged near the main window's right edge: a tinted area shows where it will dock
            lookPopup.Move += (_, _) => { if (popupDragging) ShowDockHint(InDockZone(Cursor.Position)); };
            // dragged somewhere: it opens there from now on (also after a restart)
            lookPopup.ResizeEnd += (_, _) => { settings.PopupAt = new[] { lookPopup.Left, lookPopup.Top }; settings.PopupSize = new[] { lookPopup.Width, lookPopup.Height }; settings.Save(); };
            // (no growing / shrinking with the settings any more - user, 2026-11-09: it jumped; drag its edges instead)
        }
        if (inspector.Parent != lookPopupInside) lookPopupInside!.Controls.Add(inspector);
        inspector.Docked = false;
        ApplyTheme();
        var at = settings.PopupAt is { Length: 2 } p ? new Point(p[0], p[1]) : (Point?)null;
        var area = PopupArea(at is { } a0 && Screen.AllScreens.Any(s => s.WorkingArea.Contains(a0)) ? Screen.FromPoint(a0).WorkingArea : Screen.FromRectangle(anchor).WorkingArea);
        var size = settings.PopupSize is { Length: 2 } ps ? new Size(Math.Clamp(ps[0], Math.Min(500, area.Width), area.Width), Math.Clamp(ps[1], Math.Min(400, area.Height), area.Height))
                                                           : new Size(Math.Min(LookPopupWidth, area.Width - 20), Math.Min(area.Height - 20, (int)(900 * DeviceDpi / 96f)));
        int x = anchor.Right + 6 + size.Width <= area.Right ? anchor.Right + 6 : Math.Max(area.Left, anchor.Left - size.Width - 6);
        int y = Math.Clamp(anchor.Top - 40, area.Top + 10, Math.Max(area.Top + 10, area.Bottom - size.Height - 10)); // a full-height pop-up made max < min
        if (at is { } a) // where it was dragged to, kept on the screen
        {
            x = Math.Clamp(a.X, area.Left, Math.Max(area.Left, area.Right - size.Width));
            y = Math.Clamp(a.Y, area.Top, Math.Max(area.Top, area.Bottom - size.Height));
        }
        lookPopup.Bounds = new Rectangle(x, y, size.Width, size.Height);
        lookPopup.Show();
        lookPopup.Activate();
    }

    /// <summary>Where the pop-up may go: the whole screen (it may reach past the main window's edges).</summary>
    static Rectangle PopupArea(Rectangle screen) => screen;

    /// <summary>The look pop-up's width: room for the three sections side by side (2026-11-09; was 420, one column).</summary>
    int LookPopupWidth => (int)(1090 * DeviceDpi / 96f);

    /// <summary>Tall enough to show everything without scrolling, as far as the window allows (then it scrolls).</summary>
    int LookPopupHeight(Rectangle area) => Math.Min(area.Height - 20, inspector.WantedHeight + lookPopup!.Padding.Vertical + lookPopupInside!.Padding.Vertical + 4);

    /// <summary>A card opened / closed or another look is shown: the open pop-up grows or shrinks to fit (its top stays
    /// unless the bottom would leave the screen).</summary>
    void FitLookPopup()
    {
        if (lookPopup is not { Visible: true }) return;
        var area = PopupArea(Screen.FromControl(lookPopup).WorkingArea);
        int h = LookPopupHeight(area);
        if (h == lookPopup.Height) return;
        int y = Math.Clamp(lookPopup.Top, area.Top + 10, Math.Max(area.Top + 10, area.Bottom - h - 10));
        lookPopup.Bounds = new Rectangle(lookPopup.Left, y, lookPopup.Width, h);
    }

    /// <summary>View > Language: the window's text and the game's names in that language (English stays the saved key).
    /// The window is built in its language, so the app restarts (the setup is saved first).</summary>
    void SetLanguage(string code)
    {
        if (code == settings.Language) return;
        settings.Language = code;
        settings.Save();
        string now = code == "auto" ? (game != null ? Loc.GameLanguage(game) : "en") : code;
        if (now == Loc.UiLang && now == Loc.Lang) return;
        Save();
        Box(Tr("ESP Maker restarts now to change the language."), Text);
        Application.Restart();
        Environment.Exit(0);
    }

    /// <summary>More > Compact rows: lower rows in both lists (more fit on the screen).</summary>
    void ApplyDensity()
    {
        catTree.ItemHeight = Ui.S(settings.Compact ? 21 : 26);
        list.Font = new Font(Loc.UiFont, settings.Compact ? 8.5f : 9.5f);
        list.Invalidate();
    }

    /// <summary>Light or dark (More > Dark mode) for the window, the look editor and the menus.</summary>
    void ApplyTheme()
    {
        Ui.Dark = settings.Dark;
        Ui.Menus();
        SuspendLayout();
        Ui.Apply(this);
        ThemeMapBanner();
        if (worldSpots != null) FillMapTree(); // the rows' own colours (muted ones) in the new theme
        if (inspector.Parent == null) Ui.Apply(inspector);
        dockTab.Invalidate();
        if (lookPopup != null)
        {
            Ui.Apply(lookPopup);
            lookPopup.BackColor = Ui.Line; // the 1-pixel frame
            Ui.TitleBar(lookPopup);
        }
        // other open windows (the 3D view with the borrowed look settings, dialogs) switch too
        foreach (var other in Application.OpenForms.Cast<Form>().Where(f => f != this && f != lookPopup).ToList())
        {
            Ui.Apply(other);
            Ui.TitleBar(other);
            other.Invalidate(true);
        }
        ThemeRows();
        ResumeLayout();
        Ui.TitleBar(this);
        Invalidate(true);
    }

    /// <summary>The list rows' own colours (greyed parts, "as the item") in the current theme.</summary>
    void ThemeRows()
    {
        foreach (ListViewItem li in list.Items)
        {
            li.ForeColor = Ui.ToTheme(li.ForeColor);
            li.BackColor = Ui.ToTheme(li.BackColor);
            foreach (ListViewItem.ListViewSubItem s in li.SubItems) { s.ForeColor = Ui.ToTheme(s.ForeColor); s.BackColor = Ui.ToTheme(s.BackColor); }
        }
    }

    /// <summary>The look of the picked rows (or the category when none is) in the editor: the pop-up opens next
    /// to the first picked row's look cell.</summary>
    void EditLookOfSelection()
    {
        ShowInspector();
        var li = list.SelectedItems.Cast<ListViewItem>().FirstOrDefault();
        var cell = li != null ? list.RectangleToScreen(li.SubItems[2].Bounds) : CategoryAnchor();
        OpenLookPopup(cell);
    }

    /// <summary>The category's own look (nothing picked in the list), the pop-up next to the category in the tree.</summary>
    void OpenCategoryLook()
    {
        list.SelectedItems.Clear();
        ShowInspector();
        OpenLookPopup(CategoryAnchor());
    }

    /// <summary>Where the category's look pop-up opens: by the picked category in the tree, else by the list's title.</summary>
    Rectangle CategoryAnchor() => catTree.SelectedNode is { } n && n.IsVisible
        ? catTree.RectangleToScreen(n.Bounds) : catTitle.RectangleToScreen(catTitle.ClientRectangle);

    Category CatOf(Entry e) => cats.First(c => c.Name == e.Category);

    /// <summary>Ctrl+K: a box over the window - type part of a name, Enter jumps to that category or item.</summary>
    void QuickJump(string? typed = null)
    {
        if (cats.Count == 0) return;
        var catNodes = roots.SelectMany(CatNodes).Where(n => n.Tag is Category).ToList();
        using var dlg = Ui.Dialog(new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
                                             Size = new Size(560, 380), BackColor = Ui.Line, Padding = new Padding(1), KeyPreview = true, Font = Font });
        dlg.Location = new Point(Left + (Width - Ui.S(dlg.Width)) / 2, Top + Ui.S(90));
        var box = new TextBox { Dock = DockStyle.Top, Font = new Font(Loc.UiFont, 12f), BorderStyle = BorderStyle.None, PlaceholderText = Tr("Jump to a category or item, or type an action...") };
        var boxPad = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(12, 9, 12, 0), BackColor = Ui.Window };
        boxPad.Controls.Add(box);
        var hits = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Ui.S(28), IntegralHeight = false, BackColor = Ui.Window };
        dlg.Controls.Add(hits);
        dlg.Controls.Add(boxPad);
        var found = new List<(string Name, string Where, TreeNode? Node, Entry? Item, Action? Do)>();
        // what the app can do from here, with its shortcut
        (string, string, TreeNode?, Entry?, Action?) Act(string name, string keys, Action a) => (name, Tr("Action") + (keys != "" ? " · " + keys : ""), null, null, a);
        var actions = new[]
        {
            Act(Tr("Build & save"), "", () => buildButton!.PerformClick()),
            Act(Tr("Category look..."), "", OpenCategoryLook),
            Act(Tr("Undo"), Tr("Ctrl+Z"), () => UndoRedo(true)),
            Act(Tr("Redo"), Tr("Ctrl+Y"), () => UndoRedo(false)),
            Act(Tr("Search everything"), Tr("Ctrl+F"), () => { search.Focus(); search.SelectAll(); }),
            Act(Tr("Add presets..."), "", RunPresets),
            Act(Tr("Import a .ba2..."), "", ImportBa2),
            Act(Tr("Save project..."), "", SaveSetup),
            Act(Tr("Open project..."), "", LoadSetup),
            Act(settings.Dark ? Tr("Light mode") : Tr("Dark mode"), "", () => darkItem.Checked = !darkItem.Checked),
            Act(settings.Compact ? Tr("Normal rows") : Tr("Compact rows"), "", () => compactItem.Checked = !compactItem.Checked),
            Act(Tr("Show the tour..."), "", () => { using var t = new Tutorial(Font); t.ShowDialog(this); }),
        };
        void Find()
        {
            var words = box.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool Has(string s) => words.All(w => s.Contains(w, StringComparison.OrdinalIgnoreCase));
            found.Clear();
            if (words.Length == 0)
            {
                // nothing typed: where it jumped lately, then the actions
                found.AddRange(recentJumps.Select(r => (r.Name, Tr("Recent · ") + r.Where, r.Node, r.Item, (Action?)null)));
                found.AddRange(actions);
            }
            else
            {
                foreach (var n in catNodes.Where(n => Has(((Category)n.Tag).Name)).Take(8))
                    found.Add((((Category)n.Tag).Name, Tr("Category · ") + Title(((Category)n.Tag).Section), n, null, null));
                found.AddRange(actions.Where(a => Has(a.Item1)));
                foreach (var n in catNodes)
                    foreach (var en in ((Category)n.Tag).Entries.Where(x => Has(x.Name) || x.InGame != null && (Has(x.InGame) || Has(x.Shown))))
                        if (found.Count < 60) found.Add((en.InGame ?? en.Name, en.Category, n, en, null));
                // names that start with what was typed first
                found = found.OrderBy(f => f.Item != null).ThenBy(f => !f.Name.StartsWith(words[0], StringComparison.OrdinalIgnoreCase)).ToList();
            }
            hits.BeginUpdate();
            hits.Items.Clear();
            foreach (var f in found) hits.Items.Add(f.Name);
            if (hits.Items.Count > 0) hits.SelectedIndex = 0;
            hits.EndUpdate();
        }
        hits.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= found.Count) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Ui.Sel : Ui.Window)) e.Graphics.FillRectangle(bg, e.Bounds);
            var f = found[e.Index];
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            int whereW = Math.Min(Ui.S(220), TextRenderer.MeasureText(f.Where, hits.Font).Width + 4);
            TextRenderer.DrawText(e.Graphics, f.Where, hits.Font, new Rectangle(e.Bounds.Right - whereW - Ui.S(12), e.Bounds.Top, whereW, e.Bounds.Height), Ui.Muted, flags | TextFormatFlags.Right);
            TextRenderer.DrawText(e.Graphics, f.Name, f.Item == null && f.Do == null ? SelectedNameFont : hits.Font,
                                  new Rectangle(e.Bounds.Left + Ui.S(12), e.Bounds.Top, e.Bounds.Width - whereW - Ui.S(36), e.Bounds.Height), Ui.Fg, flags);
        };
        void Go()
        {
            if (hits.SelectedIndex < 0 || hits.SelectedIndex >= found.Count) return;
            var f = found[hits.SelectedIndex];
            dlg.Close();
            if (f.Do != null) { BeginInvoke(f.Do); return; } // after the box is gone (an action may open a window)
            var where = f.Where.StartsWith("Recent · ") ? f.Where["Recent · ".Length..] : f.Where;
            recentJumps.RemoveAll(r => r.Name == f.Name && r.Where == where);
            recentJumps.Insert(0, (f.Name, where, f.Node!, f.Item));
            if (recentJumps.Count > 6) recentJumps.RemoveAt(recentJumps.Count - 1);
            SelectNode(f.Node!);
            if (f.Item == null) return;
            // the item in the list (an ingredient's bush or item: its row)
            foreach (ListViewItem li in list.Items)
                if (li.Tag is Entry x && (x == f.Item || x.Group?.Contains(f.Item) == true))
                {
                    list.SelectedItems.Clear();
                    li.Selected = li.Focused = true;
                    li.EnsureVisible();
                    list.Focus();
                    break;
                }
        }
        box.TextChanged += (_, _) => Find();
        hits.MouseClick += (_, _) => Go();
        dlg.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) dlg.Close();
            else if (e.KeyCode == Keys.Enter) Go();
            else if (e.KeyCode is Keys.Down or Keys.Up && hits.Items.Count > 0)
                hits.SelectedIndex = Math.Clamp(hits.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, hits.Items.Count - 1);
            else return;
            e.Handled = e.SuppressKeyPress = true;
        };
        dlg.Deactivate += (_, _) => dlg.Close();
        dlg.Shown += (_, _) => { boxPad.BackColor = box.BackColor; box.Text = typed ?? ""; Find(); }; // dark mode greys the box
        dlg.ShowDialog(this);
    }

    /// <param name="keepScroll">Stay at the same place in the list (refresh after a tick change).</param>
    void FillList(bool keepScroll = false)
    {
        if (cats.Count == 0) return;
        int top = keepScroll ? list.TopItem?.Index ?? 0 : 0;
        var q = search.Text.Trim();
        // a search looks through everything, also the hidden "everything else" section (CAMP objects like the
        // Pumpkin Pie Stand are only there)
        IEnumerable<Entry> src = q.Length > 0 ? cats.SelectMany(c => c.Entries)
            : IsPicks ? PicksSection is string part ? SectionPicksWithKept(part) : PicksWithKept()
            : CurrentSection is string sec ? cats.Where(c => c.Section == sec).SelectMany(c => c.Entries)
            : Current?.Entries ?? new();
        if (q.Length > 0)
        {
            var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // every word in the same name ("pumpkin pie stand" must not match "Pumpkin" + "Pie" + "Stand" from three different plans)
            bool In(string n) => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase));
            src = src.Where(e => e.SearchNames.Any(In) || e.EditorIds?.Any(In) == true);
        }
        // narrowed to some categories ("In:" button / Category column): count each category's rows first, for their menus
        bool mixed = MixedList;
        var hits = src.ToList();
        if (mixed)
        {
            var counts = hits.GroupBy(e => e.Category).ToDictionary(g => g.Key, g => g.Count());
            catHits = cats.Where(c => counts.ContainsKey(c.Name)).Select(c => (c, counts[c.Name])).ToList();
        }
        else catHits = new();
        src = mixed && catFilter.Count > 0 ? hits.Where(e => catFilter.Contains(e.Category)) : hits;
        UpdateScopeButton(q.Length > 0);
        ColumnTexts();
        // the filter chips: each with how many of what's shown it keeps
        var scope = src.ToList();
        bool Sel(Entry e) => Leaves(e).Any(x => project.Selected.Contains(x.Id)) || keepShown.Contains(e.Id);
        bool Own(Entry e) => Leaves(e).Any(x => project.Overrides.ContainsKey(x.Id) || project.PartLooks.ContainsKey(x.Id));
        static bool Parts(Entry e) => e.Group == null && e.Models.Count > 1 || HasRows(e);
        filterChips.SetText(0, Tf("All {0:N0}", scope.Count));
        filterChips.SetText(1, Tf("Selected {0:N0}", scope.Count(Sel)));
        filterChips.SetText(2, Tf("Own look {0:N0}", scope.Count(Own)));
        filterChips.SetText(3, Tf("Has parts {0:N0}", scope.Count(Parts)));
        var all = ListFilter switch { 1 => scope.Where(Sel).ToList(), 2 => scope.Where(Own).ToList(), 3 => scope.Where(Parts).ToList(), _ => scope };
        all = Sorted(all);
        var picked = list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).ToList();
        filling = true;
        list.BeginUpdate();
        list.Items.Clear();
        ListViewItem AddRow(Entry e, string indent)
        {
            var li = new ListViewItem(indent + e.Shown) { Tag = e, Checked = IsTicked(e), UseItemStyleForSubItems = false };
            li.SubItems.Add(Loc.Name(e.Category));
            li.SubItems.Add("");
            var tw = twins.GetValueOrDefault(e.Id, new());
            var also = string.Join(", ", tw.Select(t => Loc.Name(t.Category)).Distinct());
            var where = e.Spots switch { <= 0 => "", 1 => Tr("1 spot in the world"), _ => Tf("{0:N0} spots in the world", e.Spots) };
            var offParts = IsTicked(e) ? project.OffParts.GetValueOrDefault(e.Id)?.Count ?? 0 : 0; // unticked: nothing lights up
            var ownParts = project.PartLooks.GetValueOrDefault(e.Id)?.Count ?? 0;
            var partsNote = string.Join(" · ", new[] { offParts > 0 ? Tf("{0} of {1} parts light up", e.Models.Count - offParts, e.Models.Count) : "",
                                                       ownParts > 0 ? Tf("{0} part{1} with own look", ownParts, (ownParts > 1 ? "s" : "")) : "" }.Where(x => x.Length > 0));
            // found through a thing sharing its model (Live & Love 8 is on the same cover as 40 other magazines): say which
            var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool HasWords(string n) => words.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase));
            var via = words.Length == 0 || HasWords(e.Name) || HasWords(e.Shown) ? null
                : e.ItemNames.FirstOrDefault(HasWords) is string hit ? Loc.Name(hit)
                : e.ItemNames.Select(Loc.Name).FirstOrDefault(HasWords);
            var matchNote = via != null && e.Group == null ? Tf("matches: {0} (same model)", via) : "";
            // found through what harvesting it gives (Kaleidopore Flower -> the Kaleidopore plant): the details already name it
            var detail = string.Join(" · ", new[] { matchNote, where, Loc.Name(e.Detail), partsNote, tw.Count > 0 ? Tr("also in: ") + also : "" }.Where(x => x.Length > 0));
            li.SubItems.Add(detail);
            li.ToolTipText = e.Group != null ? e.Shown + Tr(" - ingredients:\n") + string.Join("\n", e.Group.Select(g => $"{g.Shown} ({Loc.Name(g.Category)})"))
                : (e.ItemNames.Count > 1
                    ? Tr("Lights up together (same model):\n") + string.Join("\n", e.ItemNames.Take(25).Select(Loc.Name)) + (e.ItemNames.Count > 25 ? Tf("\n... and {0} more", e.ItemNames.Count - 25) : "")
                    : e.Shown)
                  + (tw.Count > 0 ? Tr("\n\nChecked together with (same model):\n") + string.Join("\n", tw.Select(t => $"{t.Shown} ({Loc.Name(t.Category)})")) : "");
            SetColourCell(li);
            list.Items.Add(li);
            return li;
        }
        // a search: the categories whose name matches come first (a click opens one), then the items
        if (q.Length > 0 && ListFilter == 0 && catFilter.Count == 0)
        {
            var qw = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var c in ShownCats.Where(c => qw.All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase)) || qw.All(w => c.Shown.Contains(w, StringComparison.OrdinalIgnoreCase))))
            {
                var cli = new ListViewItem(c.Shown) { Tag = c, UseItemStyleForSubItems = false, ToolTipText = Tr(c.Description) };
                cli.SubItems.Add(c.Section == Catalog.AllSection ? Tr("Other") : Title(c.Section));
                cli.SubItems.Add("");
                int t = TickedIn(c);
                cli.SubItems.Add($"Category · {c.Entries.Count:N0} items" + (t > 0 ? Tf(" · {0:N0} selected", t) : "") + Tr(" · click to open it"));
                list.Items.Add(cli);
            }
        }
        foreach (var e in all.Take(MaxShown))
        {
            var li = AddRow(e, "");
            if (!Expandable(e)) continue;
            // a recipe (its ingredients, the same entries as in their own categories) or a thing made of parts: ► opens it
            bool open = expanded.Contains(e.Id);
            li.Text = (open ? "▼ " : "► ") + e.Shown;
            if (!open) continue;
            if (HasRows(e)) { foreach (var g in e.Group!) AddRow(g, "          "); continue; }
            // parts with their own look first, then the beam-carrying main part, then by name
            // (people: by name only, so an outfit's pieces - both eyes - stay together)
            var main = Enemies.IsHuman(e.Category) ? null : e.BeamModels?.FirstOrDefault(e.Models.Contains);
            var looks = project.PartLooks.GetValueOrDefault(e.Id);
            var order = e.Models.OrderByDescending(m => looks?.ContainsKey(m) == true).ThenByDescending(m => m == main)
                                .ThenBy(m => e.PartNames?.GetValueOrDefault(m) ?? m, StringComparer.OrdinalIgnoreCase).ToList();
            if (e.Gear == null) { AddParts(order, "          "); continue; }
            // a creature with armour over its body: two groups, each with its own box
            foreach (var gr in new[] { new GroupRow(e, false), new GroupRow(e, true) })
            {
                var state = GroupState(gr);
                var gli = new ListViewItem(GroupIndent + (GroupOpen(gr) ? "▼ " : "► ") + $"{(gr.Gear ? Tr("Armour & clothing") : Tr("Body"))} ({GroupParts(gr).Count})")
                    { Tag = gr, Checked = state != CheckState.Unchecked, UseItemStyleForSubItems = false };
                gli.SubItems.Add("");
                gli.SubItems.Add("");
                gli.SubItems.Add(string.Join(" · ", new[] { GroupSize(gr), gr.Gear ? Tr("worn over the body, which glows without it") : "" }.Where(x => x.Length > 0)));
                SetColourCell(gli);
                list.Items.Add(gli);
                if (GroupOpen(gr)) AddParts(order.Where(m => e.Gear.Contains(m) == gr.Gear), GroupIndent + "          ");
            }
            void AddParts(IEnumerable<string> models, string indent)
            {
            foreach (var m in models)
            {
                var pr = new PartRow(e, m);
                var pli = new ListViewItem(indent + (looks?.ContainsKey(m) == true ? "◆ " : "") + PartLabel(pr)) { Tag = pr, Checked = PartOn(pr), UseItemStyleForSubItems = false };
                pli.SubItems.Add("");
                pli.SubItems.Add("");
                var others = SharedWith(e)(m);
                pli.SubItems.Add(m + (others.Count > 0 ? Tr(" · also part of: ") + string.Join(", ", others) : ""));
                pli.ToolTipText = PartLabel(pr) + "\n" + m;
                SetColourCell(pli);
                list.Items.Add(pli);
            }
            }
        }
        foreach (ListViewItem li in list.Items) if (picked.Contains(li.Tag)) li.Selected = true;
        // the category column only says something when the list mixes categories (search, Your picks, a whole section)
        int catW = q.Length > 0 || IsPicks || CurrentSection != null ? 150 : 0;
        if (list.Columns[1].Width != catW) list.Columns[1].Width = catW;
        list.EndUpdate();
        // the last column fills the rest (no blank header end) - only when it doesn't already: resizing it repaints
        // the whole column, which flickered on every tick in Your picks
        if (list.Columns.Cast<ColumnHeader>().Sum(c => c.Width) != list.ClientSize.Width) list.Columns[3].Width = -2;
        if (keepScroll && list.Items.Count > 0) list.TopItem = list.Items[Math.Min(top, list.Items.Count - 1)];
        filling = false;
        list.RefreshHeader(); // its tick box is for the rows shown now
        if (Ui.Dark) ThemeRows();
        listInfo.Text = (all.Count > MaxShown ? Tf("Showing the first {0:N0} of {1:N0} - type in the search box to narrow it down.", MaxShown, all.Count)
                      : Tf("{0:N0} shown. Hover an item to see what else shares its model.", all.Count))
                      + (mixed && catFilter.Count > 0 ? Tf(" Only in: {0} (click the Category column to change).", ScopeName()) : "");
    }

    /// <summary>The narrowing in words: a section's title when it is a whole section, a category's name, or "3 categories".</summary>
    string ScopeName()
    {
        if (catFilter.Count == 1) return Loc.Name(catFilter.First());
        var sec = cats.Select(c => c.Section).Distinct().FirstOrDefault(s => catFilter.SetEquals(cats.Where(c => c.Section == s).Select(c => c.Name)));
        return sec != null ? Title(sec) : Tf("{0} categories", catFilter.Count);
    }

    /// <summary>"In: ..." beside the search box: shown while searching; its menu has All, then each section with hits and its
    /// categories (with how many hits).</summary>
    void UpdateScopeButton(bool searching)
    {
        scopeButton.Visible = searching;
        if (!searching) return;
        var opts = new List<ScopeButton.Option> { new(Tf("All  ({0:N0})", catHits.Sum(h => h.Count)), "", false, catFilter.Count == 0) };
        foreach (var sec in catHits.GroupBy(h => h.Cat.Section))
        {
            var secCats = cats.Where(c => c.Section == sec.Key).Select(c => c.Name);
            opts.Add(new(Tf("{0}  ({1:N0})", Title(sec.Key), sec.Sum(h => h.Count)), "sec:" + sec.Key, false, catFilter.Count > 1 && catFilter.SetEquals(secCats)));
            foreach (var (c, n) in sec)
                opts.Add(new(Tf("{0}  ({1:N0})", c.Shown, n), "cat:" + c.Name, true, catFilter.Count == 1 && catFilter.Contains(c.Name)));
        }
        scopeButton.Set(opts, catFilter.Count == 0 ? Tr("In: all") : Tr("In: ") + ScopeName(), catFilter.Count > 0);
    }

    /// <summary>The column headers: the sort arrow, and the Category column's "▾" (a menu) and "(filtered)" while narrowed.</summary>
    void ColumnTexts()
    {
        if (list.Columns.Count < 4) return;
        for (int i = 0; i < list.Columns.Count; i++)
        {
            var t = ColumnNames[i];
            if (i == 1 && MixedList) t += (catFilter.Count > 0 ? Tr(" (filtered)") : "") + " ▾";
            t += i == sortCol ? (sortDesc ? "  ▼" : "  ▲") : "";
            if (list.Columns[i].Text != t) list.Columns[i].Text = t;
        }
    }

    /// <summary>The Category column clicked: sort by it, or tick the categories to show (with how many rows each). The menu
    /// stays open while ticking; the list follows each tick.</summary>
    void CategoryColumnMenu()
    {
        var menu = new ContextMenuStrip { Font = list.Font };
        void Sort(bool desc) { (sortCol, sortDesc) = (1, desc); ColumnTexts(); FillList(); }
        menu.Items.Add(new ToolStripMenuItem(Tr("Sort A to Z"), null, (_, _) => Sort(false)) { Checked = sortCol == 1 && !sortDesc });
        menu.Items.Add(new ToolStripMenuItem(Tr("Sort Z to A"), null, (_, _) => Sort(true)) { Checked = sortCol == 1 && sortDesc });
        menu.Items.Add(new ToolStripSeparator());
        var allItem = new ToolStripMenuItem(Tf("All categories  ({0:N0})", catHits.Sum(h => h.Count))) { Checked = catFilter.Count == 0 };
        menu.Items.Add(allItem);
        var catItems = new List<ToolStripMenuItem>();
        foreach (var (c, n) in catHits)
        {
            var it = new ToolStripMenuItem(Tf("{0}  ({1:N0})", c.Shown, n)) { Tag = c.Name, Checked = catFilter.Contains(c.Name) };
            catItems.Add(it);
            menu.Items.Add(it);
        }
        void Apply()
        {
            allItem.Checked = catFilter.Count == 0;
            foreach (var it in catItems) it.Checked = catFilter.Contains((string)it.Tag!);
            keepShown.Clear(); FillList();
        }
        allItem.Click += (_, _) => { catFilter.Clear(); Apply(); };
        foreach (var it in catItems)
            it.Click += (_, _) => { var n = (string)it.Tag!; if (!catFilter.Remove(n)) catFilter.Add(n); Apply(); };
        // ticking a category keeps the menu open (to tick several); a sort or a click outside closes it
        menu.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked && menu.Items.Cast<ToolStripItem>().Any(i => i.Selected && (i == allItem || catItems.Contains(i)))) e.Cancel = true; };
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        // under the Category header
        int x = list.Columns.Cast<ColumnHeader>().Where(c => c.DisplayIndex < list.Columns[1].DisplayIndex).Sum(c => c.Width);
        menu.Show(list, new Point(x, Ui.S(24)));
    }

    /// <summary>The rows in the header-click order: name; category; own looks first, then by the look's text;
    /// how many spots in the world. Ties (and the second key) go by name.</summary>
    List<Entry> Sorted(List<Entry> rows)
    {
        if (sortCol < 0) return rows;
        var cmp = StringComparer.OrdinalIgnoreCase;
        IOrderedEnumerable<Entry> o = sortCol switch
        {
            1 => sortDesc ? rows.OrderByDescending(e => e.Category, cmp) : rows.OrderBy(e => e.Category, cmp),
            2 => (sortDesc ? rows.OrderBy(e => project.Overrides.ContainsKey(e.Id)) : rows.OrderByDescending(e => project.Overrides.ContainsKey(e.Id)))
                 .ThenBy(e => e.Group == null ? LookCell(e).Text : Leaves(e).FirstOrDefault() is Entry g ? LookCell(g).Text : "", cmp),
            3 => sortDesc ? rows.OrderByDescending(e => e.Spots) : rows.OrderBy(e => e.Spots),
            _ => sortDesc ? rows.OrderByDescending(e => e.Shown, cmp) : rows.OrderBy(e => e.Shown, cmp),
        };
        return (sortCol == 0 ? o : o.ThenBy(e => e.Shown, cmp)).ToList();
    }

    void SetColourCell(ListViewItem li)
    {
        if (li.Tag is PartRow pr)
        {
            // a part: its own look, or the item's (greyed: it just follows)
            var own = project.PartLooks.GetValueOrDefault(pr.Entry.Id)?.GetValueOrDefault(pr.Model);
            var pc = li.SubItems[2];
            if (own != null) { (pc.Text, pc.ForeColor) = LookText(own, pr.Entry, true); pc.Tag = new LookIcons.Cell(new() { new(own, pr.Entry, true) }); }
            else { pc.Text = Tr("as the item"); pc.ForeColor = SystemColors.GrayText; pc.Tag = null; }
            li.ForeColor = PartOn(pr) ? list.ForeColor : SystemColors.GrayText;
            return;
        }
        if (li.Tag is GroupRow gr)
        {
            li.ForeColor = GroupState(gr) != CheckState.Unchecked ? list.ForeColor : SystemColors.GrayText;
            return;
        }
        if (li.Tag is not Entry e) return;
        var cell = li.SubItems[2];
        if (e.Group != null)
        {
            // an ingredient (bush + item): the looks of its entries; a recipe: its ingredients' - one if they agree, else each
            var parts = (HasRows(e) ? Leaves(e) : e.Group).Select(g => (Entry: g, Cell: LookCell(g))).GroupBy(t => t.Cell).Select(t => t.First()).ToList();
            var looks = parts.Select(t => t.Cell).ToList();
            cell.Text = looks.Count == 1 ? looks[0].Text : string.Join(" / ", looks.Select(l => l.Text));
            cell.ForeColor = looks.Count > 0 ? looks[0].Colour : SystemColors.GrayText;
            // drawn as icons, each look in its own colours
            cell.Tag = new LookIcons.Cell(parts.Select(t => new LookIcons.Look(project.StyleOf(t.Entry, CatOf(t.Entry)), t.Entry, project.Overrides.ContainsKey(t.Entry.Id))).ToList());
            return;
        }
        (cell.Text, cell.ForeColor) = LookCell(e);
        cell.Tag = new LookIcons.Cell(new() { new(project.StyleOf(e, CatOf(e)), e, project.Overrides.ContainsKey(e.Id)) });
    }

    /// <summary>An entry's look in the Look column: "■ glow + beam 14 m" in its colour ("own: " for its own look).</summary>
    (string Text, Color Colour) LookCell(Entry e) => LookText(project.StyleOf(e, CatOf(e)), e, project.Overrides.ContainsKey(e.Id));

    (string Text, Color Colour) LookText(Style st, Entry e, bool own)
    {
        var parts = new List<string>();
        if (st.Glow) parts.Add(Tr("glow"));
        if (st.Beam) parts.Add(Tf("beam {0} m", Math.Round(st.BeamLength / StyleEditor.UnitsPerMetre)));
        if (st.Arrow) parts.Add(Tr("arrow"));
        if (st.Copy) parts.Add(Tr("item copy"));
        if (Icons.Get(st.Icon) is Icons.Icon ic) parts.Add((e.NoIcon || st.Icon3D ? "3D " : "") + Tr(ic.Name).ToLower() + Tr(" icon"));
        else if (Models3D.Get(st.Icon) is Model3D m3) parts.Add(Tr(m3.Name).ToLower() + Tr(" model"));
        if (st.Brighten) parts.Add(Tr("bright colours"));
        if (st.ShowsOwnXray && !st.Brighten) parts.Add(Tr("X-ray"));
        if (st.Invisible && e.CanHide) parts.Add(Tr("item hidden"));
        if (st.Label) parts.Add(st.LabelText.Trim().Length > 0 ? Tf("name \"{0}\"", st.LabelText.Trim()) : Tr("name"));
        if (st.Timed && parts.Count > 0) parts.Add(st.AllFx.Any(x => x.HideAfter > 0 && x.BlinkOff > 0) ? Tr("blinks") : Tr("hides after a while"));
        if (st.Moves && parts.Count > 0) parts.Add(Tr("moving"));
        return ((own ? Tr("own: ") : "") + (parts.Count > 0 ? "■ " + string.Join(" + ", parts) : Tr("nothing")), Readable(Materials.Parse(st.Glow ? st.GlowColor : st.BeamColor)));
    }

    /// <summary>The look colour as text on the white list: very light colours (pale pink, light cyan...) are
    /// darkened in the same hue until they stand out.</summary>
    static Color Readable(Color c)
    {
        static double Lum(Color x) => (0.299 * x.R + 0.587 * x.G + 0.114 * x.B) / 255;
        for (int i = 0; i < 6 && Lum(c) > 0.62; i++)
            c = Color.FromArgb((int)(c.R * 0.85), (int)(c.G * 0.85), (int)(c.B * 0.85));
        return c;
    }

    void RefreshColours()
    {
        list.BeginUpdate();
        foreach (ListViewItem li in list.Items) SetColourCell(li);
        if (Ui.Dark) ThemeRows();
        list.EndUpdate();
    }

    /// <summary>Setups saved by older versions: "Notes, plans &amp; books" became "Plans" (its "All plans" = both plan
    /// kinds, its look moves over); ticks of things no longer offered (removed categories) are dropped.</summary>
    /// <summary>The 3D shapes (extruded icons) that have a 3D model counterpart; the others keep working as they were.</summary>
    static readonly Dictionary<string, string> ShapeModels = new()
    {
        ["star"] = "model:star", ["skull"] = "model:skull", ["heart"] = "model:heart", ["crown"] = "model:crown", ["ghost"] = "model:ghost",
        ["pumpkin"] = "model:pumpkin", ["mushroom"] = "model:mushroom", ["cross"] = "model:cross", ["question"] = "model:question",
        ["bobblehead"] = "model:bobblehead", ["diamond"] = "model:gem", ["exclaim"] = "model:exclamation", ["warning"] = "model:exclamation",
        ["herb"] = "model:leaf", ["leaf"] = "model:leaf", ["seedling"] = "model:leaf", ["flower"] = "model:sakura", ["dollar"] = "model:cap",
        ["moneybag"] = "model:cap", ["radiation"] = "model:radiation", ["gear"] = "model:vaultdoor",
    };

    void MigrateSetup(List<Entry> all)
    {
        project.Upgrade();
        // the 3D shapes tab is gone: a 3D shape (chosen as one, or any icon on creatures / worn outfits, which only showed
        // 3D shapes) becomes the matching 3D model
        void ToModel(Style st, bool creature)
        {
            if ((st.Icon3D || creature) && ShapeModels.TryGetValue(st.Icon, out var model)) { st.Icon = model; st.Icon3D = false; }
        }
        var byId = all.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        const string oldPlans = "Notes, plans & books";
        if (project.Selected.Remove($"name:{oldPlans}:all plans"))
            foreach (var e in all.Where(e => e.Category == Catalog.Plans && e.Models.Count == 1 &&
                                             e.Models[0] is @"props\instr03blueprint.nif" or @"props\bostechdocs.nif"))
                project.Selected.Add(e.Id);
        if (project.CategoryStyles.Remove(oldPlans, out var look)) project.CategoryStyles.TryAdd(Catalog.Plans, look);
        // "All game objects" became "Everything else": "All: Activators" -> "Other: Activators"
        foreach (var key in project.CategoryStyles.Keys.Where(k => k.StartsWith(Catalog.OldOtherPrefix)).ToList())
            if (project.CategoryStyles.Remove(key, out var old)) project.CategoryStyles.TryAdd(Catalog.OtherPrefix + key[Catalog.OldOtherPrefix.Length..], old);
        // an event category shown under another name now (Community -> Pipe is life): its look follows
        foreach (var ev in Rules.Current.Events.All.Where(e => !string.IsNullOrWhiteSpace(e.Title)))
            if (project.CategoryStyles.Remove(ev.Name, out var evLook)) project.CategoryStyles.TryAdd(ev.Title!.Trim(), evLook);
        // graves and pyres moved from Loot spots to their events
        if (project.Selected.Remove("spot:disturbed graves (halloween)")) project.Selected.Add("event:the slasher (halloween):disturbed graves");
        if (project.Selected.Remove("spot:mischief night pyres")) project.Selected.Add("event:mischief night:pyres & bonfires");
        // Spooky Scorched (costumes) split into heads and bodies: its tick, look, parts and part looks go to both
        foreach (var prefix in new[] { "event:", "eventenemy:" })
        {
            string old = prefix + "the slasher (halloween):" + EventCatalog.SpookyCostumes.ToLowerInvariant();
            var split = all.Where(e => e.Id == prefix + "the slasher (halloween):" + EventCatalog.SpookyHeads.ToLowerInvariant() ||
                                       e.Id == prefix + "the slasher (halloween):" + EventCatalog.SpookyBodies.ToLowerInvariant()).ToList();
            if (split.Count == 0) continue;
            project.OffParts.Remove(old, out var oldOff);
            if (project.Selected.Remove(old))
                foreach (var e in split.Where(e => oldOff == null || !e.Models.All(oldOff.Contains))) project.Selected.Add(e.Id); // a half left all out stays unticked
            if (project.Overrides.Remove(old, out var oldLook)) foreach (var e in split) project.Overrides.TryAdd(e.Id, oldLook.Clone());
            if (oldOff != null)
                foreach (var e in split.Where(e => !e.Models.All(oldOff.Contains)))
                    if (oldOff.Where(e.Models.Contains).ToHashSet() is { Count: > 0 } mine) project.OffParts[e.Id] = mine;
            if (project.PartLooks.Remove(old, out var oldParts))
                foreach (var e in split)
                    if (oldParts.Where(kv => e.Models.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value) is { Count: > 0 } mine) project.PartLooks[e.Id] = mine;
        }
        // (after the split: its heads and bodies are NoIcon entries that keep the old look)
        foreach (var (cat, st) in project.CategoryStyles)
            ToModel(st, cats.FirstOrDefault(c => c.Name == cat)?.Entries is { Count: > 0 } es && es.All(e => e.NoIcon));
        foreach (var (id, st) in project.Overrides) ToModel(st, byId.GetValueOrDefault(id)?.NoIcon == true);
        foreach (var (id, looks) in project.PartLooks)
            foreach (var st in looks.Values) ToModel(st, byId.GetValueOrDefault(id)?.NoIcon == true);
        // the Sneak bobblehead model's consumable entry was named after the Sheepsquatch Horn (which reuses that model)
        const string oldHorn = "name:Aid & food:sheepsquatch horn", sneak = "name:Aid & food:bobblehead: sneak";
        if (project.Selected.Remove(oldHorn)) project.Selected.Add(sneak);
        if (project.Overrides.Remove(oldHorn, out var hornLook)) project.Overrides.TryAdd(sneak, hornLook);
        // Magazines: one entry per cover instead of "all magazines"
        if (project.Selected.Remove("magazines:all"))
            foreach (var e in all.Where(e => e.Category == Catalog.Magazines)) project.Selected.Add(e.Id);
        if (project.Overrides.Remove("magazines:all", out var magLook))
            foreach (var e in all.Where(e => e.Category == Catalog.Magazines)) project.Overrides.TryAdd(e.Id, magLook.Clone());
        // XP food ingredients (plants) became XP recipes: a ticked plant stays ticked as the same plant under Plants (all)
        foreach (var id in project.Selected.Where(i => i.StartsWith("xpplant:")).ToList())
        {
            project.Selected.Remove(id);
            if (!Catalog.OldXpPlantModels.TryGetValue(id, out var ms)) continue;
            foreach (var plant in all.Where(e => e.Id.StartsWith("name:Plants (all):") && ms.Overlaps(e.Models))) project.Selected.Add(plant.Id);
        }
        if (project.CategoryStyles.Remove(Catalog.XpPlants, out var xpLook)) project.CategoryStyles.TryAdd(Catalog.XpRecipes, xpLook);
        // recipes are groups now: an old recipe tick ticks its ingredients; recipes keep no tick or parts of their own
        foreach (var r in all.Where(e => e.Group != null))
        {
            if (project.Selected.Remove(r.Id)) foreach (var g in Leaves(r)) project.Selected.Add(g.Id);
            project.OffParts.Remove(r.Id);
            project.Overrides.Remove(r.Id);
        }
        // the recipe book got its own name
        const string oldRecipes = "name:Junk & misc:scanning module recipe", recipes = "name:Junk & misc:recipes (recipe book)";
        if (project.Selected.Remove(oldRecipes)) project.Selected.Add(recipes);
        if (project.Overrides.Remove(oldRecipes, out var recipeLook)) project.Overrides.TryAdd(recipes, recipeLook);
        var known = all.Select(e => e.Id).ToHashSet();
        // the default colours changed to the creature families: saved looks still on an old default follow
        var oldDefaults = new Dictionary<string, string>
        {
            [Catalog.Bobbleheads] = "#FFC800", [Catalog.Magazines] = "#00E5FF", [Catalog.Plans] = "#C080FF", ["Robots"] = "#40C0FF",
            ["Scorched"] = "#FF7020", ["Super Mutants"] = "#80FF40", ["Feral Ghouls"] = "#FFE040", ["Cryptids"] = "#C060FF",
            ["Insects & bugs"] = "#FF4040", ["Mirelurks & crabs"] = "#40FFC0", ["Hostile animals"] = "#FF8040", ["Harmless animals"] = "#FFA0C0",
        };
        foreach (var (cat, old) in oldDefaults)
            if (project.CategoryStyles.GetValueOrDefault(cat) is Style st && cats.FirstOrDefault(c => c.Name == cat) is Category c)
            {
                if (string.Equals(st.GlowColor, old, StringComparison.OrdinalIgnoreCase)) st.GlowColor = c.DefaultStyle.GlowColor;
                if (string.Equals(st.BeamColor, old, StringComparison.OrdinalIgnoreCase)) st.BeamColor = c.DefaultStyle.BeamColor;
            }
        // Animals was split into hostile and harmless
        foreach (var id in project.Selected.Where(i => i.StartsWith("enemy:animals:")).ToList())
        {
            project.Selected.Remove(id);
            var rest = id["enemy:animals:".Length..];
            project.Selected.Add(known.Contains("enemy:harmless animals:" + rest) ? "enemy:harmless animals:" + rest : "enemy:hostile animals:" + rest);
        }
        if (project.CategoryStyles.Remove("Animals", out var animals))
        {
            project.CategoryStyles.TryAdd("Hostile animals", animals);
            project.CategoryStyles.TryAdd("Harmless animals", animals.Clone());
        }
        // entries named after a model's things can get a new name (now: what lies in the world wins over what is never
        // placed): an old "name:<category>:<name>" moves to the entry of that category that still lists the name
        string? Renamed(string id)
        {
            if (known.Contains(id)) return null;
            // an "Other" entry (all:<model>) goes away when a category of its own lists that model (the Pitt's Poison Gas
            // Tank, item list 43): its tick and look move there
            if (id.StartsWith("all:"))
                return all.Where(e => e.Group == null && e.Models.Contains(id[4..])).OrderBy(e => e.Models.Count).FirstOrDefault()?.Id;
            if (!id.StartsWith("name:")) return null;
            int at = id.IndexOf(':', 5);
            if (at < 0) return null;
            string cat = id[5..at], name = id[(at + 1)..];
            // (junk moved to JUNK: its ids still start with "name:Junk & misc:")
            return all.FirstOrDefault(e => (e.Category.Equals(cat, StringComparison.OrdinalIgnoreCase) ||
                                            e.Id.StartsWith($"name:{cat}:", StringComparison.OrdinalIgnoreCase)) &&
                                           e.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase))?.Id;
        }
        foreach (var id in project.Selected.ToList())
            if (Renamed(id) is string now) { project.Selected.Remove(id); project.Selected.Add(now); }
        foreach (var id in project.Overrides.Keys.ToList())
            if (Renamed(id) is string now && project.Overrides.Remove(id, out var ownLook)) project.Overrides.TryAdd(now, ownLook);
        foreach (var id in project.OffParts.Keys.ToList())
            if (Renamed(id) is string now && project.OffParts.Remove(id, out var off)) project.OffParts.TryAdd(now, off);
        project.Selected.RemoveWhere(id => !known.Contains(id));
        if (project.Version < 5)
        {
            // the colour scheme: enemies take the fill, items on an old default colour move to the new one
            foreach (var c in cats.Where(c => c.Section == "ENEMIES"))
                if (project.CategoryStyles.GetValueOrDefault(c.Name) is Style es) es.GlowFill = true;
            foreach (var (cat, (old, now)) in Catalog.OldItemColours)
                if (project.CategoryStyles.GetValueOrDefault(cat) is Style ist)
                {
                    if (string.Equals(ist.GlowColor, old, StringComparison.OrdinalIgnoreCase)) ist.GlowColor = now;
                    if (string.Equals(ist.BeamColor, old, StringComparison.OrdinalIgnoreCase)) ist.BeamColor = now;
                }
            // looks given by recipes follow the XP recipes look
            if (cats.FirstOrDefault(c => c.Groups) is Category xpc)
                foreach (var id in project.RecipeLooks) project.Overrides[id] = LookOf(xpc).Clone();
        }
        if (project.Version < 4)
        {
            // recipes ticked before their look existed: fully ticked ones give their ingredients the XP recipes look
            foreach (var r in all.Where(e => HasRows(e) && Full(e)))
                foreach (var leaf in Leaves(r)) SetRecipeLook(leaf, true);
        }
        if (project.Version < 6)
        {
            // ESP Maker's own enemy colours: looks still on an old category default move to the new one
            string Moved(Category c, string colour) =>
                Palette.OldCategoryColours.TryGetValue(c.Name, out var oc) && string.Equals(colour, oc.Old, StringComparison.OrdinalIgnoreCase) ? oc.Now : colour;
            foreach (var c in cats.Where(c => Palette.OldCategoryColours.ContainsKey(c.Name)))
            {
                var looks = c.Entries.Select(e => project.Overrides.GetValueOrDefault(e.Id)).Append(project.CategoryStyles.GetValueOrDefault(c.Name));
                foreach (var st in looks.OfType<Style>()) { st.GlowColor = Moved(c, st.GlowColor); st.BeamColor = Moved(c, st.BeamColor); }
            }
        }
        if (project.Version < 7 && project.CategoryStyles.GetValueOrDefault("Junk & misc") is Style junkLook)
        {
            // junk split by component (JUNK): each part starts with the Junk & misc look
            foreach (var c in cats.Where(c => c.Section == "JUNK")) project.CategoryStyles.TryAdd(c.Name, junkLook.Clone());
        }
        if (project.Version < 9) // the big look pop-up: Bright is a glow shape, icon or name (one at a time); no blink (9)
            foreach (var st in project.CategoryStyles.Values.Concat(project.Overrides.Values).Concat(project.PartLooks.Values.SelectMany(p => p.Values)))
                st.OneAtATime();
        // the Lost moved out of Human enemies into The Lost (10): a Human enemies look the user set goes with them
        if (project.Version < 10 && project.CategoryStyles.GetValueOrDefault(Enemies.Humans) is Style humanLook)
            project.CategoryStyles.TryAdd(Enemies.Lost, humanLook.Clone());
        // Plants (Common) is a twin of Plants (all) and wins over it on a shared model (like Nuked flora): a Plants (all)
        // look the user set goes there too, so ticked plants keep looking the same (11)
        if (project.Version < 11 && project.CategoryStyles.GetValueOrDefault(Catalog.PlantsAll) is Style plantsLook)
            project.CategoryStyles.TryAdd(Catalog.PlantsCommon, plantsLook.Clone());
        // the raid Stalker's body was in the Mole Miner entry too: the Stalkers helper ticked and painted every mole miner.
        // What it did there is taken back: the look they had, and the tick if the helper made it (12)
        if (project.Version < 12)
        {
            const string miner = RaidHelpers.MoleMiner;
            bool made = project.RaidAdded.Remove("look:" + miner), kept = project.RaidLooks.Remove(miner, out var minerLook);
            if (made) project.Overrides.Remove(miner);
            else if (kept) project.Overrides[miner] = minerLook!;
            if ((made || kept) && RaidHelpers.LookEntries[RaidHelpers.Stalkers].Any(id => project.RaidAdded.Contains("tick:" + id))) project.Selected.Remove(miner);
        }
        project.Version =Math.Max(project.Version, Project.CurrentVersion);
        project.RecipeLooks.RemoveWhere(id => !project.Overrides.ContainsKey(id) || !known.Contains(id));
        // parts lists: only entries and models that still exist
        var modelsOf = all.ToDictionary(e => e.Id, e => e.Models.ToHashSet());
        foreach (var id in project.OffParts.Keys.ToList())
        {
            if (modelsOf.TryGetValue(id, out var ms)) project.OffParts[id].RemoveWhere(m => !ms.Contains(m));
            if (ms == null || project.OffParts[id].Count == 0) project.OffParts.Remove(id);
        }
        foreach (var id in project.Overrides.Keys.Where(id => !known.Contains(id)).ToList()) project.Overrides.Remove(id);
    }

    /// <summary>A project file holds ticks, looks and options - to keep them or share them.</summary>
    void SaveSetup()
    {
        using var dlg = new SaveFileDialog { Filter = "ESP Maker project|*.itemfinder.json", FileName = ArchiveName(project.ModName)[..^4] + ".itemfinder.json", InitialDirectory = StartIn(settings.ProjectFolder) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RememberFolder(dlg.FileName, f => settings.ProjectFolder = f);
        Json.Write(dlg.FileName, project);
        Log(Tf("Project saved: {0}", dlg.FileName));
    }

    /// <summary>What is selected as plain text, by category: each entry, and under it every game item that lights up with it
    /// (the names of all records using its models - several items often share one model). For people's own lists and
    /// notes (Nexus request 2026-12-14: names for an item-sorting strings setup).</summary>
    string ItemListText()
    {
        var sb = new System.Text.StringBuilder();
        int entries = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // the same thing listed in two categories (Plants (all) and Plants (Common), junk under each component): once is enough
        var listed = new HashSet<string>();
        string Key(Entry e) => e.Name + "|" + string.Join("|", e.Models.OrderBy(m => m, StringComparer.OrdinalIgnoreCase));
        foreach (var c in cats.Where(c => !c.Groups))
        {
            var ticked = c.Entries.Where(e => e.Group == null && !e.JunkCopy && project.Selected.Contains(e.Id) && listed.Add(Key(e)))
                .OrderBy(e => e.Shown, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (ticked.Count == 0) continue;
            sb.AppendLine().AppendLine("== " + c.Shown + " ==");
            foreach (var e in ticked)
            {
                entries++;
                bool part = project.OffParts.TryGetValue(e.Id, out var off) && off.Count > 0;
                sb.AppendLine(e.Shown + (part ? "  " + Tr("(some parts off)") : ""));
                var items = e.ItemNames.Select(Loc.Name).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                names.UnionWith(items.Count > 0 ? items : new() { e.Shown });
                // the entry's own name is on its line already ("Aster (plant)" is the item Aster)
                foreach (var n in items.Where(n => !n.Equals(e.Shown, StringComparison.OrdinalIgnoreCase) && !n.Equals(Loc.Name(e.Name), StringComparison.OrdinalIgnoreCase)).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
                    sb.AppendLine("    " + n);
            }
        }
        return Tf("ESP Maker - {0}: {1} selected, {2} item names", project.ModName, entries, names.Count) + Environment.NewLine + sb;
    }

    void CopyItemList()
    {
        if (project.Selected.Count == 0) { Box(Tr("Nothing is selected yet."), Text); return; }
        Clipboard.SetText(ItemListText());
        Log(Tr("The selected item list is copied - paste it anywhere."));
    }

    void SaveItemList()
    {
        if (project.Selected.Count == 0) { Box(Tr("Nothing is selected yet."), Text); return; }
        using var dlg = new SaveFileDialog { Filter = "Text|*.txt", FileName = ArchiveName(project.ModName)[..^4] + " items.txt", InitialDirectory = StartIn(settings.ProjectFolder) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RememberFolder(dlg.FileName, f => settings.ProjectFolder = f);
        File.WriteAllText(dlg.FileName, ItemListText(), new System.Text.UTF8Encoding(true)); // with a BOM: Notepad shows CJK names right
        Log(Tf("Item list saved: {0}", dlg.FileName));
    }

    void LoadSetup()
    {
        using var dlg = new OpenFileDialog { Filter = "ESP Maker project|*.itemfinder.json;*.json", InitialDirectory = StartIn(settings.ProjectFolder) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RememberFolder(dlg.FileName, f => settings.ProjectFolder = f);
        Project? p;
        try { p = Json.Read<Project>(dlg.FileName); }
        catch (Exception ex) { Box(Tr("Can't read that file: ") + ex.Message, Text); return; }
        if (p == null) return;
        UseProject(p);
        Log(Tf("Project opened: {0} - {1} item(s) selected. Click \"Build & save\" to use it in the game.", Path.GetFileName(dlg.FileName), project.Selected.Count));
    }

    void StartEmpty()
    {
        if (project.Selected.Count > 0 && Box(Tr("Clear everything selected now? Mods already in the game stay there."), Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        UseProject(Project.Fresh());
        Log(Tr("Started empty."));
    }

    /// <summary>Opens a .ba2 as a project: an ESP Maker mod comes back as it was built; for other mods the items they
    /// change get selected and their colours are read as far as possible.</summary>
    async void ImportBa2()
    {
        if (game == null) return;
        using var dlg = new OpenFileDialog { Title = Tr("Import a mod"), Filter = "BA2 archive|*.ba2", InitialDirectory = game.DataFolder };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        await ImportBa2From(dlg.FileName);
    }

    internal async Task ImportBa2From(string file)
    {
        ImportResult r;
        SetBusy(true);
        Status(Tf("Reading {0}...", Path.GetFileName(file)));
        try
        {
            var c = cats;
            r = await Task.Run(() => Importer.Read(file, c));
        }
        catch (Exception ex) { Status(""); Box(Tf("Can't import {0}: {1}", Path.GetFileName(file), ex.Message), Text); return; }
        finally { SetBusy(false); }
        if (r.Project.Selected.Count == 0 && !(r.Kind == Importer.Exact && r.Project.MapShown.Count > 0)) // (a map built on its own: only map items)
        {
            Status("");
            foreach (var m in r.Unknown) Log(Tr("  not in the lists: ") + m);
            Box(Tf("Nothing to import: none of the {0} model(s) {1} changes are in ESP Maker's lists. Your selection stays as it is.", r.Models, Path.GetFileName(r.Source)), Text);
            return;
        }
        bool add = false;
        if (r.Source.EndsWith(Builder.MapSuffix, StringComparison.OrdinalIgnoreCase) && r.Kind == Importer.Exact)
        {
            // a Pip-Boy map: only what is on it joins your map - your glow selection stays (user 2026-12-24: importing
            // a map asked about the 334 items the mod selects)
            r.Project.Selected.Clear();
            bool mine = project.Selected.Count > 0 || project.MapShown.Count > 0; // else (a fresh setup): the map's setup, names and all
            if (mine && project.MapShown.Count > 0)
            {
                int pick = Choose(Tf("{0} puts {1} item(s) on the Pip-Boy map. You have {2} on your map now.", Path.GetFileName(r.Source), MapCount(r.Project.MapShown), MapCount()),
                                  Tr("Replace my map"), Tr("Add to my map"));
                if (pick < 0) return;
                if (pick == 0) { project.MapShown.Clear(); project.MapName = r.Project.MapName; }
            }
            await UseImport(r, add: mine);
            if (mapShown) FillMap();
            Box(Tf("{0}: {1} item(s) on the map.", Path.GetFileName(r.Source), MapCount(r.Project.MapShown)), Text);
            return;
        }
        if (project.Selected.Count > 0 || project.MapShown.Count > 0)
        {
            int answer = Choose(Tf("{0} selects {1} item(s). You have {2} selected now.", Path.GetFileName(r.Source), r.Project.Selected.Count, project.Selected.Count),
                                Tr("Replace my selection"), Tr("Add to my selection"));
            if (answer < 0) return;
            add = answer == 1;
        }
        await UseImport(r, add);
        SelectNode(roots[0]);
        Box(ImportReport(r), Text);
    }

    string ImportReport(ImportResult r)
    {
        var name = Path.GetFileName(r.Source);
        if (r.Kind == Importer.Exact)
            return Tf("{0} is back as it was built: {1} item(s) selected.", name, r.Project.Selected.Count)
                   + (r.Project.MapShown.Count > 0 ? "\n" + Tf("{0} item(s) on the map.", r.Project.MapShown.Count) : "");
        var text = Tf("{0} changes {1} model(s): {2} found, {3} item(s) selected.", name, r.Models, r.Models - r.Unknown.Count, r.Project.Selected.Count);
        text += r.Kind == Importer.OlderBuild
            ? Tr("\n\nThis build is from an older ESP Maker. Beam length and width start at the category's.")
            : Tr("\n\nColours are read from the mod where possible, so check the looks.");
        if (r.Unknown.Count > 0)
        {
            text += Tf("\n\n{0} model(s) aren't in ESP Maker's lists and are not included - the log lists them.", r.Unknown.Count);
            logPanel.Visible = true;
        }
        if (r.Kind == Importer.OtherMod) text += Tr("\n\nThe original mod stays installed until you turn it off. Name yours when you click \"Build & save\".");
        return text;
    }

    /// <summary>The import becomes the project (or joins it); a mod it came from stops being a starting point.</summary>
    internal async Task UseImport(ImportResult r, bool add)
    {
        var before = project.ImportedFrom.ToList();
        if (add) AddProject(r.Project); else UseProject(r.Project);
        if (r.Project.Selected.Count == 0 && r.Project.MapShown.Count > 0) Log(Tf("{0}: {1} item(s) on the map.", Path.GetFileName(r.Source), MapCount(r.Project.MapShown))); // a Pip-Boy map
        else Log(Tf("Imported {0} ({1}): {2} model(s), {3} item(s) selected.", Path.GetFileName(r.Source), Tr(r.Kind), r.Models, r.Project.Selected.Count));
        foreach (var m in r.Unknown) Log(Tr("  not in the lists: ") + m);
        if (project.ImportedFrom.SequenceEqual(before) || game == null) return;
        var folder = game.GameFolder;
        var exclude = project.ImportedFrom.ToList();
        game = await Task.Run(() => GameData.Load(folder, exclude, _ => { }));
    }

    /// <summary>Adds a project to the current one: its items keep the look they had there, parts stay on if either has them on.</summary>
    void AddProject(Project p)
    {
        foreach (var c in cats)
            foreach (var e in c.Entries.Where(e => p.Selected.Contains(e.Id)))
            {
                project.Overrides[e.Id] = p.StyleOf(e, c).Clone();
                project.RecipeLooks.Remove(e.Id);
                var off = p.OffParts.GetValueOrDefault(e.Id);
                if (project.Selected.Add(e.Id))
                {
                    if (off != null) project.OffParts[e.Id] = new(off);
                }
                else if (project.OffParts.TryGetValue(e.Id, out var mine))
                {
                    if (off != null) mine.IntersectWith(off);
                    if (off == null || mine.Count == 0) project.OffParts.Remove(e.Id);
                }
                if (p.PartLooks.GetValueOrDefault(e.Id) is { } parts) project.PartLooks[e.Id] = parts;
            }
        // what it has on the map (a map built on its own has only that), with its dot colours and icons
        foreach (var id in p.MapShown)
        {
            project.MapShown.Add(id);
            if (p.MapColours.TryGetValue(id, out var colour)) project.MapColours[id] = colour;
            if (p.MapIcons.TryGetValue(id, out var icon)) project.MapIcons[id] = icon;
            if (!p.Selected.Contains(id) && p.Overrides.TryGetValue(id, out var look)) project.Overrides.TryAdd(id, look); // its dot's glow colour
        }
        if (p.MapShown.Count > 0) project.PipBoyMap |= p.PipBoyMap;
        project.ImportedFrom = project.ImportedFrom.Union(p.ImportedFrom, StringComparer.OrdinalIgnoreCase).ToList();
        UseProject(project);
    }

    /// <summary>The section's look goes to every category in it (and, if wanted, replaces single items' own colours).</summary>
    /// <summary>Dev (window pictures): pick a category in the tree and open an entry's rows.</summary>
    /// <summary>Dev (--mainshot): no tour on a fresh setup.</summary>
    internal static bool NoTour;

    internal void DevShow(string category, string? open)
    {
        if (category == "raids") { BeginInvoke(OpenRaidHelpers); return; } // the Raids window (its own picture: -popup)
        // "map" (open = item names split by |, ticked first; "+name" also on in the map's list, "cat:Name" / "+cat:Name"
        // every item of a category): the Map page
        if (category == "map")
        {
            string? scopeCat = null, find = null, zoomTo = null;
            foreach (var raw in (open ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw.StartsWith('@')) { scopeCat = raw[1..]; continue; } // "@Category": picked on the left with the map open
                if (raw.StartsWith('?')) { find = raw[1..]; continue; } // "?text": typed into the map list's search
                if (raw.StartsWith('~')) { zoomTo = raw[1..]; continue; } // "~x,y,w": the map shows that square (map px)
                bool show = raw.StartsWith('+');
                string name = show ? raw[1..] : raw;
                var found = name.StartsWith("cat:") ? cats.Where(c => c.Name == name[4..]).SelectMany(c => c.Entries).SelectMany(Leaves)
                                                    : cats.SelectMany(c => c.Entries).Where(e => e.Name == name).Take(1);
                foreach (var e in found.ToList()) { project.Selected.Add(e.Id); if (show) project.MapShown.Add(e.Id); }
            }
            if (open?.Contains("!norandom") == true) project.MapNoRandom = true; // "!norandom": "Random spawns" unticked
            ShowMap();
            if (scopeCat != null)
                foreach (TreeNode sec in roots.ToList())
                    foreach (TreeNode n in CatNodes(sec))
                        if (n.Tag is Category sc && sc.Name == scopeCat) { SelectNode(n, keepMap: true); mapScopeNode = n; FillMap(); }
            if (find != null) mapSearch.Text = find;
            if (open?.Contains("!show") == true) BeginInvoke(() => mapScope.PerformClick()); // "!show": the "Show" list open
            if (zoomTo?.Split(',').Select(float.Parse).ToArray() is [var zx, var zy, var zw])
                mapView.FitTo(new[] { new PointF(zx, zy), new PointF(zx + zw, zy + zw * 0.7f) });
            // "!theme": then switched to the other theme (the rows must follow; not saved)
            if (open?.Contains("!theme") == true) { settings.Dark = !settings.Dark; ApplyTheme(); }
            return;
        }
        // "mapof" (open = item names split by |, not ticked): "Show on map" on them
        if (category == "mapof")
        {
            var names = (open ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
            ShowOnMap(names.SelectMany(n => cats.SelectMany(c => c.Entries).Where(e => e.Name == n).Take(1)).ToList());
            return;
        }
        // "lookmap" (open = an item's name, "|menu" = also its map menu, "|3d" = the 3D view big, the map as the card):
        // the item in the look panel, its map big
        if (category == "lookmap")
        {
            var parts = (open ?? "").Split('|');
            if (cats.SelectMany(c => c.Entries).FirstOrDefault(e => e.Name == parts[0]) is not Entry le) return;
            foreach (TreeNode sec in roots.ToList())
                foreach (TreeNode n in CatNodes(sec))
                    if (n.Tag is Category c && c.Name == le.Category) SelectNode(n);
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (li.Tag == le) { li.Selected = li.Focused = true; li.EnsureVisible(); }
            inspector.ShowMapView(!parts.Contains("3d"));
            ShowInspector();
            if (parts.Skip(1).Any(p => p != "3d")) EnsureWorld(() => BeginInvoke(() => DotColourMenu(new List<Entry> { le }, mapActions: true).Show(inspector, new Point(inspector.Width / 2, Ui.S(120)))));
            return;
        }
        // "save": the Build & save dialog (--mainshot saves it as the pop-up picture; nothing is built)
        if (category == "save") { BeginInvoke(() => AskSave()); return; }
        if (category == "savemap") { BeginInvoke(() => AskSave(mapOnly: true)); return; } // the Map page's "Build map..."
        // "mods": the Mod manager (--mainshot saves it as the pop-up picture)
        if (category == "mods") { BeginInvoke(OpenModManager); return; }
        // "settings": the Settings window (--mainshot saves it as <name>-popup.png); open = text for its search box
        if (category == "settings") { BeginInvoke(() => OpenSettings(open)); return; }
        if (category == "xrayintro") { BeginInvoke(ShowXrayIntro); return; }
        foreach (TreeNode sec in roots.ToList())
            foreach (TreeNode n in CatNodes(sec))
                if (n.Tag is Category c && c.Name == category) SelectNode(n);
        // "find:text": typed into the list's search
        if (open?.StartsWith("find:") == true) { search.Text = open[5..]; return; }
        // "jump:text": the Ctrl+K pop-up with that typed
        if (open?.StartsWith("jump:") == true) { QuickJump(open[5..]); return; }
        // "popup": the first item's look in the pop-up (--mainshot saves it next to the picture)
        if (open == "popup")
        {
            if (list.Items.Count > 0) list.Items[0].Selected = list.Items[0].Focused = true;
            EditLookOfSelection();
            return;
        }
        // "tick:entry id": ticked (as its box does) and opened
        if (open?.StartsWith("tick:") == true)
        {
            open = open[5..];
            if (cats.SelectMany(c => c.Entries).FirstOrDefault(e => e.Id == open) is Entry te) { TickWithTwins(te, true); SyncParts(te); RefreshCategoryCounts(); }
        }
        // "entry id|model": that part picked (its item opened)
        string? part = open?.Contains('|') == true ? open[(open.IndexOf('|') + 1)..] : null;
        if (part != null) open = open![..open.IndexOf('|')];
        if (open != null && cats.SelectMany(c => c.Entries).FirstOrDefault(e => e.Id == open) is Entry pe && part != null)
        {
            if (!expanded.Contains(pe.Id)) ToggleRows(pe);
            if (pe.Gear != null && new GroupRow(pe, pe.Gear.Contains(part)) is var pg && !GroupOpen(pg)) ToggleGroup(pg);
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (li.Tag is PartRow pr && pr.Entry == pe && pr.Model == part) { li.Selected = li.Focused = true; li.EnsureVisible(); }
            ShowInspector();
            return;
        }
        if (open != null && cats.SelectMany(c => c.Entries).FirstOrDefault(e => e.Id == open) is Entry en)
        {
            ToggleRows(en); // picked (and opened, if it has parts): its look shows in the panel
            ShowInspector();
        }
    }

    /// <summary>Opens / closes a recipe in the list.</summary>
    void ToggleRows(Entry e)
    {
        if (!expanded.Add(e.Id)) expanded.Remove(e.Id);
        FillList(keepScroll: true);
        foreach (ListViewItem li in list.Items)
            if (li.Tag == e) { li.Selected = true; li.Focused = true; break; }
    }

    /// <summary>One of the two groups in the parts list of a creature with <see cref="Entry.Gear"/>.</summary>
    sealed record GroupRow(Entry Entry, bool Gear);

    const string GroupIndent = "          ";

    static List<string> GroupParts(GroupRow g) => g.Entry.Models.Where(m => g.Entry.Gear!.Contains(m) == g.Gear).ToList();

    /// <summary>The body starts open, the (long) armour list closed; <see cref="expanded"/> holds the ones switched since.</summary>
    static string GroupKey(GroupRow g) => g.Entry.Id + (g.Gear ? "|gear" : "|body");
    bool GroupOpen(GroupRow g) => expanded.Contains(GroupKey(g)) == g.Gear;

    void ToggleGroup(GroupRow g)
    {
        if (!expanded.Add(GroupKey(g))) expanded.Remove(GroupKey(g));
        FillList(keepScroll: true);
    }

    CheckState GroupState(GroupRow g)
    {
        var parts = GroupParts(g);
        int on = parts.Count(m => PartOn(new PartRow(g.Entry, m)));
        return on == 0 ? CheckState.Unchecked : on == parts.Count ? CheckState.Checked : CheckState.Indeterminate;
    }

    /// <summary>A group's box: all its parts in or out (the item follows, as with single parts).</summary>
    void SetGroupOn(GroupRow g, bool on)
    {
        foreach (var m in GroupParts(g)) SetPart(g.Entry, m, on, TickWithTwins);
        SyncParts(g.Entry);
    }

    /// <summary>"about 5.0 MB": what the group adds to the .ba2, by the same estimate as the build's.</summary>
    string GroupSize(GroupRow g)
    {
        if (game == null) return "";
        var one = new Project { KeepOtherMods = project.KeepOtherMods };
        one.Selected.Add(g.Entry.Id);
        one.Overrides[g.Entry.Id] = project.StyleOf(g.Entry, CatOf(g.Entry));
        one.OffParts[g.Entry.Id] = g.Entry.Models.Except(GroupParts(g)).ToHashSet();
        long bytes = Builder.Estimate(one, new() { CatOf(g.Entry) }, game).Bytes;
        return bytes == 0 ? "" : Tf("about {0:0.0} MB", bytes / 1e6);
    }

    /// <summary>Ticking a partly ticked thing ticks all of it - but armour over a body stays as it was (left out, unless
    /// it was put in by hand). True when something changed.</summary>
    bool AllParts(Entry e)
    {
        if (!project.OffParts.TryGetValue(e.Id, out var off)) return false;
        int before = off.Count;
        off.RemoveWhere(m => e.Gear?.Contains(m) != true);
        if (off.Count == 0) project.OffParts.Remove(e.Id);
        return off.Count != before;
    }

    /// <summary>Ticks one entry (no twins). Newly ticked, its armour is left out; an entry that is ticked already keeps its
    /// parts, so setups from before the split build as they did.</summary>
    void AddTick(Entry e)
    {
        if (!project.Selected.Add(e.Id) || e.Gear == null) return;
        if (!project.OffParts.TryGetValue(e.Id, out var off)) project.OffParts[e.Id] = off = new(e.Gear);
        // a piece that is on in another list already (the Lost wear the ghouls' burnt vault suit) glows anyway: on here too,
        // or keeping the lists in step would switch it off there
        off.RemoveWhere(m => e.Gear.Contains(m) && twins.GetValueOrDefault(e.Id, new()).Any(t => t.Models.Contains(m) && PartLit(t, m)));
        if (off.Count == 0) project.OffParts.Remove(e.Id);
    }

    /// <summary>The entries ticked / unticked together with e: all that share a model - for a creature with armour left out,
    /// only those sharing a part that is on (the ghoul's body alone doesn't bring in the Lost).</summary>
    List<Entry> TwinsNow(Entry e) =>
        twins.GetValueOrDefault(e.Id, new()).Where(t => e.Gear == null || e.Models.Any(m => t.Models.Contains(m) && PartLit(e, m))).ToList();

    /// <summary>Ticks / unticks an entry and the entries sharing its models, and says so in the log.</summary>
    void TickWithTwins(Entry en, bool on)
    {
        if (!on) keepShown.Add(en.Id); // Your picks / Checked only: the row stays until the view changes
        if (en.Group != null)
        {
            // a recipe (or one ingredient of it): its ingredients - with the XP recipes look as their own while ticked
            foreach (var g in en.Group) if (!TickOnlyParts(en, g, on, TickWithTwins)) TickWithTwins(g, on);
            foreach (var leaf in Leaves(en)) SetRecipeLook(leaf, on);
            return;
        }
        if (!on) SetRecipeLook(en, false); // unticked anywhere: the recipe look goes with it
        var tw = TwinsNow(en);
        SetTicked(en, on);
        if (on) tw = TwinsNow(en);
        if (tw.Count > 0)
        {
            Status(Tf("{0}: also {1} {2}{3} (same 3D model).", en.Name, (on ? Tr("selected") : Tr("unselected")), string.Join(", ", tw.Take(3).Select(t => t.Name)), (tw.Count > 3 ? Tf(" and {0} more", tw.Count - 3) : "")));
            Log(Tf("{0}: also {1} {2} - ", en.Name, (on ? Tr("selected") : Tr("unselected")), string.Join(", ", tw.Select(t => $"{t.Name} ({t.Category})"))) +
                Tr("the game uses the same 3D model for them, so they always light up together."));
        }
    }

    /// <summary>Gives an entry the XP recipes look as its own (on), or takes back a look it got that way (off) - a look set
    /// by hand stays.</summary>
    void SetRecipeLook(Entry e, bool on)
    {
        if (on)
        {
            if (project.Overrides.ContainsKey(e.Id) && !project.RecipeLooks.Contains(e.Id)) return; // its own look, set by hand
            if (cats.FirstOrDefault(c => c.Groups) is not Category recipes) return;
            project.Overrides[e.Id] = LookOf(recipes).Clone();
            project.RecipeLooks.Add(e.Id);
        }
        else if (project.RecipeLooks.Remove(e.Id)) project.Overrides.Remove(e.Id);
    }

    void SetTicked(Entry e, bool on)
    {
        if (e.Group != null) { foreach (var g in e.Group) if (!TickOnlyParts(e, g, on, SetTicked)) SetTicked(g, on); return; } // never saved itself
        if (on) AddTick(e); // first: which of its parts are on decides its twins
        foreach (var x in TwinsNow(e).Prepend(e))
            if (on) AddTick(x); else project.Selected.Remove(x.Id);
    }

    void SyncChecks()
    {
        filling = true;
        foreach (ListViewItem li in list.Items)
            if (li.Tag is Entry e && li.Checked != IsTicked(e) || li.Tag is PartRow p && li.Checked != PartOn(p)
                || li.Tag is GroupRow g && li.Checked != (GroupState(g) != CheckState.Unchecked)) li.Checked = !li.Checked;
        filling = false;
    }

    /// <summary>The ticks (and recipe looks) of what the look panel shows: changed = the panel and its preview need a refresh.</summary>
    string ShownTicks() => string.Join("|", (inspPart is PartRow p ? new List<Entry> { p.Entry } : inspItems)
        .Select(e => $"{IsTicked(e)} {project.RecipeLooks.Contains(e.Id)} {string.Join(",", (project.OffParts.GetValueOrDefault(e.Id) ?? new()).OrderBy(m => m))}"));

    void TickShown(bool on)
    {
        var shownBefore = ShownTicks();
        filling = true;
        foreach (ListViewItem li in list.Items)
            if (li.Tag is Entry e)
            {
                if (on && e.Scenery && !IsTicked(e)) continue; // every fallen log in the world: tick it on purpose only
                SetTicked(e, on);
                SyncParts(e);
                // recipes: their ingredients get / lose the XP recipes look, as when ticked one by one (Check all skipped
                // it - the XP recipes look then reached nothing, user 2026-11-16)
                if (e.Group != null) foreach (var leaf in Leaves(e)) SetRecipeLook(leaf, on);
                else if (!on) SetRecipeLook(e, false);
            }
        foreach (ListViewItem li in list.Items) if (li.Tag is Entry e) li.Checked = IsTicked(e);
        filling = false;
        if (expanded.Count > 0) BeginInvoke(() => FillList(keepScroll: true)); // ingredient rows follow their recipes
        Save();
        RefreshCategoryCounts();
        if (ShownTicks() != shownBefore) BeginInvoke(ShowInspector);
    }

    List<Entry> Picked()
    {
        var picked = list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().SelectMany(Leaves).Distinct().ToList();
        if (picked.Count == 0) Box(Tr("Click one or more items in the list first (Ctrl/Shift for several)."), Text);
        return picked;
    }

    void OwnColours()
    {
        var picked = Picked();
        if (picked.Count == 0) return;
        var first = picked[0];
        int tickedNow = picked.Count(e => project.Selected.Contains(e.Id));
        var tickState = tickedNow == picked.Count ? CheckState.Checked : tickedNow == 0 ? CheckState.Unchecked : CheckState.Indeterminate;
        if (picked.Count == 1 && tickState == CheckState.Checked && IsPartial(first)) tickState = CheckState.Indeterminate; // some parts left out
        var lookBefore = project.StyleOf(first, CatOf(first)).Clone();
        using var dlg = LookDialog(game, picked, lookBefore.Clone(), project.KeepOtherMods, Font, out var ed, out var view,
                                   project.OffParts.GetValueOrDefault(first.Id), m => (entriesByModel.GetValueOrDefault(m) ?? new())
                                       .Where(o => o != first).Select(o => $"{o.Name} ({o.Category})").Distinct().ToList(), tickState, out var tick,
                                   partLooks: picked.Count == 1 ? project.PartLooks.GetValueOrDefault(first.Id) : null);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        bool nowOn = tick.CheckState != CheckState.Unchecked;
        if (picked.Count == 1 ? nowOn != (tickedNow == 1) : tick.CheckState != tickState && tick.CheckState != CheckState.Indeterminate)
        {
            foreach (var e in picked) TickWithTwins(e, nowOn);
            RefreshCategoryCounts();
            SyncChecks();
            if (IsPicks) ShowCategory();
            FillList(keepScroll: true);
        }
        // several: only what was changed goes to each, their other settings (colours...) stay (Nexus report 2026-12-03)
        foreach (var e in picked)
        {
            project.Overrides[e.Id] = picked.Count == 1 ? ed.Value : project.StyleOf(e, CatOf(e)).WithChanges(lookBefore, ed.Value);
            project.RecipeLooks.Remove(e.Id); // now their own
        }
        if (picked.Count == 1 && first.Models.Count > 1)
        {
            // parts with their own look (kept while unticked, like the look itself)
            var before = project.PartLooks.GetValueOrDefault(first.Id)?.Keys.ToList() ?? new();
            var pl = view.PartLooks.Where(kv => first.Models.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            if (pl.Count > 0) project.PartLooks[first.Id] = pl; else project.PartLooks.Remove(first.Id);
            foreach (var m in before.Union(pl.Keys)) SharePartLook(first, m);
        }
        if (first.Models.Count > 1 && nowOn) // unticked: the part choice stays for next time
        {
            var off = view.OffParts;
            if (off.Count > 0) project.OffParts[first.Id] = off; else project.OffParts.Remove(first.Id);
            if (off.Count > 0) Log(Tf("{0}: {1} of {2} parts light up.", first.Name, first.Models.Count - off.Count, first.Models.Count));
        }
        foreach (var e in picked) SyncParts(e);
        MirrorLooks(picked);
        Save();
        RefreshColours();
        if (first.Models.Count > 1) FillList(keepScroll: true); // the parts note in Details
    }

    /// <summary>Category / section look: the look settings, and a preview of one of its items (picked from a list).</summary>
    internal static Form CategoryLookDialog(GameData? game, string title, List<Entry> entries, Style look, bool icons3D, bool keepOtherMods, Font font,
                                            out StyleEditor ed)
    {
        var dlg = Ui.Dialog(new Form { Text = title, FormBorderStyle = FormBorderStyle.Sizable, MaximizeBox = true, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = font, ShowIcon = false });
        ed = new StyleEditor { Dock = DockStyle.Top, Value = look, Icons3D = icons3D, PickOk = entries.Any(e => e.CanPick), HitOk = entries.Any(e => e.CanHit), Sketch = false, Compact = true };
        var side = new Panel { Dock = DockStyle.Left, Width = 340 };
        side.Controls.Add(ed);
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90, Height = 30 };
        var cancel = new Button { Text = Tr("Cancel"), DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 0, 0) };
        var view = new ModelView { Dock = DockStyle.Fill, ShowParts = false, Settings = side };
        var pick = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        pick.FormattingEnabled = true; // (Entry.ToString is the English key)
        pick.Format += (_, e) => { if (e.ListItem is Entry x) e.Value = x.Shown; };
        foreach (var e in entries) pick.Items.Add(e);
        right.Controls.Add(view);
        right.Controls.Add(pick);
        right.Controls.Add(new Label { Text = Tr("Preview:"), Dock = DockStyle.Top, Height = 20 });
        dlg.Controls.Add(right);
        dlg.Controls.Add(side);
        dlg.Controls.Add(buttons);
        dlg.AcceptButton = ok; dlg.CancelButton = cancel;
        dlg.ClientSize = new Size(side.Width + 560, Math.Max(ed.Height, 520) + buttons.Height + 8);
        dlg.MinimumSize = dlg.Size;
        var editor = ed;
        dlg.Load += (_, _) => { if (editor.FitHeight() > 0) dlg.Height += Math.Max(0, editor.Bottom + 8 - side.ClientSize.Height); };
        pick.SelectedIndexChanged += (_, _) => { if (game != null && pick.SelectedItem is Entry e) view.Show(game, e, editor.Value, keepOtherMods); };
        editor.Changed += (_, _) => view.Look = editor.Value;
        view.CutoutKnown += c => editor.Cutout = c;
        if (pick.Items.Count > 0) pick.SelectedIndex = 0;
        return dlg;
    }

    /// <summary>Item look: the look settings, and the first item as the mod will show it.</summary>
    internal static Form LookDialog(GameData? game, List<Entry> picked, Style look, bool keepOtherMods, Font font, out StyleEditor ed, out ModelView view,
                                    IReadOnlySet<string>? offParts, Func<string, List<string>>? shared, CheckState ticked, out CheckBox tick,
                                    string? focusPart = null, IReadOnlyDictionary<string, Style>? partLooks = null)
    {
        var dlg = Ui.Dialog(new Form { Text = picked.Count == 1 ? Tr("Look for: ") + picked[0].Name : Tf("Look for {0} items", picked.Count), FormBorderStyle = FormBorderStyle.Sizable, MaximizeBox = true, MinimizeBox = false, StartPosition = FormStartPosition.CenterParent, Font = font, ShowIcon = false });
        ed = new StyleEditor { Dock = DockStyle.Top, Value = look, Icons3D = picked.All(e => e.NoIcon), PickOk = picked.Any(e => e.CanPick), HitOk = picked.Any(e => e.CanHit), Sketch = false, Compact = true };
        var side = new Panel { Dock = DockStyle.Left, Width = 340 }; // the settings keep their own height
        // the same tick as in the list: the parts and the look below only matter while it is ticked
        tick = new CheckBox
        {
            Text = picked.Count == 1 ? Tr("Selected - lights up in the game") : Tf("Selected - all {0} light up in the game", picked.Count),
            Dock = DockStyle.Top, Height = 30, Font = new Font(font, FontStyle.Bold), CheckState = ticked,
            Padding = new Padding(4, 0, 0, 0),
        };
        side.Controls.Add(ed);
        side.Controls.Add(tick);
        tick.SendToBack(); // docked first: on top
        var fit = ed;
        dlg.Load += (_, _) => { int g = fit.FitHeight(); if (g > 0) dlg.Height += Math.Max(0, fit.Bottom + 8 - side.ClientSize.Height); };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90, Height = 30 };
        var cancel = new Button { Text = Tr("Cancel"), DialogResult = DialogResult.Cancel, Width = 90, Height = 30 };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        // the item as the mod will show it, redrawn as the look changes
        view = new ModelView { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 0, 0), Settings = side };
        var v2 = view;
        if (picked.Count > 1) buttons.Controls.Add(new Label { Text = Tf("Preview: {0}", picked[0].Name), AutoSize = true, UseMnemonic = false, Padding = new Padding(0, 9, 12, 0), ForeColor = SystemColors.GrayText });
        dlg.Controls.Add(view);
        dlg.Controls.Add(side);
        dlg.Controls.Add(buttons);
        dlg.AcceptButton = ok; dlg.CancelButton = cancel;
        dlg.ClientSize = new Size(side.Width + 560 + (picked[0].Models.Count > 1 ? 336 : 0), Math.Max(ed.Height, 520) + buttons.Height + 8);
        dlg.MinimumSize = dlg.Size;
        if (game != null) view.Show(game, picked[0], ed.Value, keepOtherMods, offParts, shared, ticked != CheckState.Unchecked, focusPart, partLooks);
        var t = tick;
        t.CheckedChanged += (_, _) => v2.Ticked = t.CheckState != CheckState.Unchecked;
        v2.ParentTick += state => t.CheckState = state;
        var editor = ed;
        var v = view;
        editor.Changed += (_, _) => v.Look = editor.Value;
        v.CutoutKnown += c => editor.Cutout = c;
        return dlg;
    }

    // ---------------------------------------------------------------- the look panel

    /// <summary>A part of a multi-model entry, listed under it when it is opened (► / "8 parts ›").</summary>
    sealed record PartRow(Entry Entry, string Model);

    /// <summary>What the look panel shows: a category (nothing picked in the list), items, or one part.</summary>
    Category? inspCat;
    List<Entry> inspItems = new();
    /// <summary>The panel's look before the latest change (several items get only what changed).</summary>
    Style? inspBase;
    /// <summary>inspItems were picked from XP recipes rows: their "Same as" is the XP recipes look.</summary>
    bool inspFromRecipe;
    /// <summary>Several rows picked (one recipe ingredient row counts as several): a look change also reaches the
    /// picked items' parts that have their own look.</summary>
    bool inspSeveral;
    PartRow? inspPart;
    /// <summary>A section or Your picks is picked (no row): the panel's look goes to all these categories at once, and to
    /// these items with their own look - only the setting just changed (Nexus request 2026-12-12: X-ray off everywhere,
    /// one overlay and colour for all of Junk, without opening each category).</summary>
    List<Category> inspCats = new();
    List<Entry> inspCatItems = new();

    /// <summary>What a section or Your picks (or a part of it) edits: its categories (not hidden ones - foliage set to
    /// Invisible would light up), the items in it with their own look, and the items the preview offers.</summary>
    (string Heading, List<Category> Cats, List<Entry> Own, List<Entry> Preview, bool Hidden)? ScopeLook()
    {
        string heading;
        List<Entry> entries;
        List<Category> scope;
        if (IsPicks)
        {
            var part = PicksSection;
            entries = (part == null ? Ticked() : TickedInSection(part)).SelectMany(Leaves).Distinct().ToList();
            scope = entries.Select(CatOf).Distinct().ToList();
            heading = part == null ? Tr("All your picks") : Tf("All your picks in {0}", Title(part));
        }
        else if (CurrentSection is string s)
        {
            scope = cats.Where(c => c.Section == s).ToList();
            entries = scope.SelectMany(c => c.Entries).SelectMany(Leaves).Distinct().ToList();
            heading = Tf("All of {0}", Title(s));
        }
        else return null;
        int all = scope.Count;
        scope = scope.Where(c => !LookOf(c).Invisible).ToList();
        var own = entries.Where(e => project.Overrides.TryGetValue(e.Id, out var o) && !o.Invisible || project.PartLooks.ContainsKey(e.Id)).ToList();
        var preview = entries.OrderByDescending(e => project.Selected.Contains(e.Id)).Take(500).ToList();
        return (heading, scope, own, preview, scope.Count < all);
    }

    /// <summary>Can be opened in the list: a recipe (its ingredients) or a thing made of several models (its parts).</summary>
    static bool Expandable(Entry e) => HasRows(e) || e.Group == null && e.Models.Count > 1;

    string PartLabel(PartRow p) => p.Entry.PartNames?.GetValueOrDefault(p.Model) is string n ? Loc.Name(n) : Path.GetFileNameWithoutExtension(p.Model);

    bool PartOn(PartRow p) => IsTicked(p.Entry) && project.OffParts.GetValueOrDefault(p.Entry.Id)?.Contains(p.Model) != true;

    Func<string, List<string>> SharedWith(Entry first) => m => (entriesByModel.GetValueOrDefault(m) ?? new())
        .Where(o => o != first).Select(o => $"{o.Shown} ({Loc.Name(o.Category)})").Distinct().ToList();

    /// <summary>Shows the picked rows (or the picked category when no row is) in the look panel.</summary>
    void ShowInspector()
    {
        if (game == null) return;
        inspCat = null; inspItems = new(); inspPart = null; inspSeveral = false; inspCats = new(); inspCatItems = new();
        var tags = list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).ToList();
        if (tags.Count == 1 && tags[0] is PartRow pr)
        {
            inspPart = pr;
            var e = pr.Entry;
            var looks = project.PartLooks.GetValueOrDefault(e.Id);
            bool own = looks?.ContainsKey(pr.Model) == true;
            // a part other robots are built with too: its look is theirs as well (SharePartLook)
            var alsoOn = e.LinkParts ? LinkedWith(pr.Model).Where(o => o != e).Select(o => o.Shown).Distinct().ToList() : new();
            string partText = Tf("Part of {0} ({1})", e.Shown, Loc.Name(e.Category))
                            + (alsoOn.Count > 0 ? "\n" + Tf("Also on {0} - its look changes there too (one part in the game).", string.Join(", ", alsoOn)) : "");
            inspector.ShowLook(PartLabel(pr), partText, PartOn(pr) ? CheckState.Checked : CheckState.Unchecked,
                               Tf("Same as {0}", e.Shown), own, own ? looks![pr.Model] : project.StyleOf(e, CatOf(e)), e.NoIcon, null, mapOk: index != null);
            inspector.View.Show(game, e, project.StyleOf(e, CatOf(e)), project.KeepOtherMods, project.OffParts.GetValueOrDefault(e.Id), SharedWith(e),
                                IsTicked(e), pr.Model, looks);
            UpdateLookMap(new() { e });
            return;
        }
        // a part row picked with other rows: its item joins (part rows were left out, so a part with its own look -
        // the irradiated Sugar Bombs box - kept its look through a several-items change; user 2026-12-07)
        var items = tags.OfType<Entry>().SelectMany(Leaves).Concat(tags.OfType<PartRow>().Select(p => p.Entry)).Concat(tags.OfType<GroupRow>().Select(g => g.Entry)).Distinct().ToList();
        if (items.Count > 0)
        {
            inspItems = items;
            inspSeveral = tags.Count > 1 || items.Count > 1;
            var first = items[0];
            inspBase = project.StyleOf(first, CatOf(first)).Clone();
            int tickedNow = items.Count(e => project.Selected.Contains(e.Id));
            var tickState = tickedNow == items.Count ? CheckState.Checked : tickedNow == 0 ? CheckState.Unchecked : CheckState.Indeterminate;
            if (items.Count == 1 && tickState == CheckState.Checked && IsPartial(first)) tickState = CheckState.Indeterminate; // some parts left out
            var catNames = items.Select(e => Loc.Name(e.Category)).Distinct().ToList();
            string heading = items.Count == 1 ? first.Shown : Tf("{0} items", items.Count);
            string text = items.Count == 1
                ? Tf("In {0}", Loc.Name(first.Category)) + (first.Models.Count > 1 ? Tf(" · {0} parts (► in the list opens them)", first.Models.Count) : "")
                : string.Join(", ", items.Take(4).Select(e => e.Shown)) + (items.Count > 4 ? "..." : "") + Tr(" - changes go to all of them");
            // picked from XP recipes (a recipe or its ingredient rows): "Same as" means the XP recipes look (user 2026-11-16)
            inspFromRecipe = tags.OfType<Entry>().All(t => t.Id.StartsWith("recipe:"));
            string same = inspFromRecipe ? Tf("Same as {0}", Loc.Name(Catalog.XpRecipes))
                        : catNames.Count == 1 ? Tf("Same as {0}", catNames[0]) : Tr("Same as their categories");
            bool own = inspFromRecipe ? items.Any(e => project.Overrides.ContainsKey(e.Id) && !project.RecipeLooks.Contains(e.Id))
                                      : project.Overrides.ContainsKey(first.Id);
            inspector.ShowLook(heading, text, tickState, same, own, project.StyleOf(first, CatOf(first)), items.All(e => e.NoIcon), null,
                               items.Any(e => e.CanPick), items.Any(e => e.CanHit), index != null);
            inspector.View.Show(game, first, project.StyleOf(first, CatOf(first)), project.KeepOtherMods, project.OffParts.GetValueOrDefault(first.Id),
                                SharedWith(first), IsTicked(first), IngredientPart(tags.OfType<Entry>(), first), project.PartLooks.GetValueOrDefault(first.Id));
            UpdateLookMap(items);
            return;
        }
        inspector.SetMap(0, false, null);
        if (Current is Category c)
        {
            inspCat = c;
            // preview on: ticked things first, then the rest (recipes: their ingredients' entries)
            var entries = c.Entries.SelectMany(Leaves).Distinct().OrderByDescending(e => project.Selected.Contains(e.Id)).Take(500).ToList();
            inspector.ShowLook(c.Shown, Tr("The look of everything in this category. Click an item's look in the list to give it its own."),
                               null, null, true, LookOf(c), c.Entries.Count > 0 && c.Entries.All(e => e.NoIcon), entries,
                               entries.Any(e => e.CanPick), entries.Any(e => e.CanHit));
            return;
        }
        if (ScopeLook() is { Cats.Count: > 0 } sc)
        {
            inspCats = sc.Cats;
            inspCatItems = sc.Own;
            // the editor starts from the first category with something ticked (else the first one)
            var start = sc.Cats.FirstOrDefault(k => k.Entries.SelectMany(Leaves).Any(e => project.Selected.Contains(e.Id))) ?? sc.Cats[0];
            inspBase = LookOf(start).Clone();
            string text = Tf("Changes go to all {0} categories here at once, and to {1} items with their own look. Only the setting you change goes to each; the rest of each look stays.",
                             sc.Cats.Count, sc.Own.Count) + (sc.Hidden ? " " + Tr("Hidden looks (foliage) stay hidden.") : "");
            inspector.ShowLook(sc.Heading, text, null, null, true, LookOf(start), sc.Cats.All(k => k.Entries.All(e => e.NoIcon)), sc.Preview,
                               sc.Preview.Any(e => e.CanPick), sc.Preview.Any(e => e.CanHit));
            return;
        }
        inspector.ShowEmpty(IsPicks ? Tr("Everything you selected, from all categories.\n\nClick an item to see and change its look.")
                                    : Tr("Pick a category on the left, or click an item, to see and change its look."));
    }

    /// <summary>The look settings in the panel changed: store them for what is shown.</summary>
    void LookEdited()
    {
        var look = inspector.Editor.Value;
        if (inspPart is PartRow pr)
        {
            if (!project.PartLooks.TryGetValue(pr.Entry.Id, out var looks)) return; // "same as the item": not editable
            looks[pr.Model] = look;
            SharePartLook(pr.Entry, pr.Model);
            MirrorLooks(new[] { pr.Entry });
            Save();
            RefreshColours();
            inspector.View.Show(game!, pr.Entry, project.StyleOf(pr.Entry, CatOf(pr.Entry)), project.KeepOtherMods, project.OffParts.GetValueOrDefault(pr.Entry.Id),
                                SharedWith(pr.Entry), IsTicked(pr.Entry), pr.Model, looks);
            return;
        }
        if (inspItems.Count > 0)
        {
            // several: only what was just changed goes to each, their other settings (colours...) stay
            var before = inspBase ?? look;
            foreach (var e in inspItems)
            {
                project.Overrides[e.Id] = inspItems.Count == 1 ? look.Clone() : project.StyleOf(e, CatOf(e)).WithChanges(before, look);
                project.RecipeLooks.Remove(e.Id); // their own now
                // their parts with an own look get the change too (else only editing the part alone changed it)
                if (inspSeveral && project.PartLooks.TryGetValue(e.Id, out var parts))
                    foreach (var m in parts.Keys.ToList()) { parts[m] = parts[m].WithChanges(before, look); SharePartLook(e, m); }
            }
            inspBase = look.Clone();
            MirrorLooks(inspItems);
            if (inspItems.Any(e => !IsTicked(e))) { Save(); TickSwitched(true); return; } // changing the look selects it (the pop-up has no tick)
        }
        else if (inspCats.Count > 0)
        {
            // a section / Your picks: only what was just changed goes to each category and own look
            var before = inspBase ?? look;
            foreach (var k in inspCats) project.CategoryStyles[k.Name] = LookOf(k).WithChanges(before, look);
            foreach (var e in inspCatItems)
            {
                if (project.Overrides.TryGetValue(e.Id, out var o)) project.Overrides[e.Id] = o.WithChanges(before, look);
                if (project.PartLooks.TryGetValue(e.Id, out var parts))
                    foreach (var m in parts.Keys.ToList()) { parts[m] = parts[m].WithChanges(before, look); SharePartLook(e, m); }
            }
            inspBase = look.Clone();
            MirrorLooks(inspCatItems);
        }
        else if (inspCat is Category c)
        {
            project.CategoryStyles[c.Name] = look;
            if (c.Groups)
            {
                // ingredients of fully ticked recipes join (setups made with the old Check all have none), then all follow
                foreach (var r in c.Entries.Where(r => HasRows(r) && Full(r)))
                    foreach (var leaf in Leaves(r)) SetRecipeLook(leaf, true);
                foreach (var id in project.RecipeLooks) project.Overrides[id] = look.Clone(); // recipe ingredients follow
            }
        }
        else return;
        Save();
        RefreshColours();
        inspector.View.Look = look;
    }

    /// <summary>The pop-up's Reset: an item or part back to the look it follows, a category back to its starting look.</summary>
    void ResetLook()
    {
        if (inspPart != null || inspItems.Count > 0) { OwnSwitched(false); return; }
        // a section / Your picks: its categories back to their starting looks (own item looks stay; Ctrl+Z undoes it)
        if (inspCats.Count > 0)
        {
            if (inspCats.Count(k => project.CategoryStyles.Remove(k.Name)) == 0) return;
            Save();
            RefreshColours();
            ShowInspector();
            return;
        }
        if (inspCat is Category c && project.CategoryStyles.Remove(c.Name))
        {
            Save();
            RefreshColours();
            ShowInspector();
        }
    }

    List<PartRow> SelectedPartRows() => list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).OfType<PartRow>().ToList();

    /// <summary>A part several robots are built with (Entry.LinkParts: a Sentry arm on the Sentry Bot, the Robobrain and
    /// EN06) is one model in the game, so it can have only one look: its own look - or going back to the robot's - is
    /// copied to every robot that uses it (user 2026-12-01). The part's look panel names them.</summary>
    void SharePartLook(Entry e, string model)
    {
        if (!e.LinkParts) return;
        var mine = project.PartLooks.GetValueOrDefault(e.Id)?.GetValueOrDefault(model);
        foreach (var o in LinkedWith(model).Where(o => o != e).ToList())
        {
            if (mine != null)
            {
                if (!project.PartLooks.TryGetValue(o.Id, out var l)) project.PartLooks[o.Id] = l = new();
                l[model] = mine.Clone();
            }
            else if (project.PartLooks.TryGetValue(o.Id, out var l2) && l2.Remove(model) && l2.Count == 0) project.PartLooks.Remove(o.Id);
        }
    }

    /// <summary>Right-click "Use the item's look" on part rows: their own looks go.</summary>
    void PartsBackToItem(List<PartRow> parts)
    {
        foreach (var pr in parts)
        {
            if (project.PartLooks.TryGetValue(pr.Entry.Id, out var looks) && looks.Remove(pr.Model) && looks.Count == 0) project.PartLooks.Remove(pr.Entry.Id);
            SharePartLook(pr.Entry, pr.Model);
        }
        MirrorLooks(parts.Select(p => p.Entry).Distinct());
        Save();
        FillList(keepScroll: true);
        ShowInspector();
    }

    /// <summary>"Own look" / "Same as ...": an own look starts as a copy of the one it followed.</summary>
    void OwnSwitched(bool own)
    {
        if (inspPart is PartRow pr)
        {
            var e = pr.Entry;
            if (own)
            {
                if (!project.PartLooks.TryGetValue(e.Id, out var looks)) project.PartLooks[e.Id] = looks = new();
                looks[pr.Model] = project.StyleOf(e, CatOf(e)).Clone();
            }
            else if (project.PartLooks.TryGetValue(e.Id, out var looks) && looks.Remove(pr.Model) && looks.Count == 0) project.PartLooks.Remove(e.Id);
            SharePartLook(e, pr.Model);
            MirrorLooks(new[] { e });
            Save();
            FillList(keepScroll: true); // the part's row and the item's "◆" badge
        }
        else if (inspItems.Count > 0)
        {
            foreach (var e in inspItems)
                if (own) project.Overrides.TryAdd(e.Id, project.StyleOf(e, CatOf(e)).Clone());
                else { project.Overrides.Remove(e.Id); }
            foreach (var e in inspItems) project.RecipeLooks.Remove(e.Id);
            if (!own && inspFromRecipe) foreach (var e in inspItems) SetRecipeLook(e, true); // back to the XP recipes look
            MirrorLooks(inspItems);
            Save();
            RefreshColours();
        }
        ShowInspector();
    }

    /// <summary>The panel's tick: items or a part in or out.</summary>
    void TickSwitched(bool on)
    {
        if (inspPart is PartRow pr) SetPartOn(pr, on);
        else if (inspFromRecipe && inspItems.Count > 0) // recipe rows: as their boxes do (an ingredient ticks only its parts)
            foreach (var t in list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().ToList()) TickWithTwins(t, on);
        else if (inspItems.Count > 0)
            foreach (var e in inspItems)
            {
                TickWithTwins(e, on);
                if (on) AllParts(e); // ticking a partly ticked thing ticks all of it
                SyncParts(e);
            }
        else return;
        Save();
        RefreshCategoryCounts();
        FillList(keepScroll: true);
        if (IsPicks) ShowCategory();
        ShowInspector();
    }

    /// <summary>A part in or out. The item follows its parts: ticking a part of an unticked item ticks the item with just
    /// that part; leaving out its last part unticks it (and ticking it again then brings all parts back).</summary>
    void SetPartOn(PartRow p, bool on)
    {
        SetPart(p.Entry, p.Model, on, TickWithTwins);
        SyncParts(p.Entry);
    }

    void SetPart(Entry e, string model, bool on, Action<Entry, bool> tick)
    {
        var off = project.OffParts.GetValueOrDefault(e.Id) ?? new HashSet<string>();
        if (on)
        {
            if (!IsTicked(e)) { off = e.Models.Where(m => m != model).ToHashSet(); tick(e, true); }
            else off.Remove(model);
        }
        else
        {
            if (!IsTicked(e)) return;
            off.Add(model);
            if (e.Models.All(off.Contains)) { tick(e, false); off.Clear(); }
        }
        if (off.Count > 0) project.OffParts[e.Id] = off; else project.OffParts.Remove(e.Id);
    }

    bool PartLit(Entry e, string model) => project.Selected.Contains(e.Id) && project.OffParts.GetValueOrDefault(e.Id)?.Contains(model) != true;

    IEnumerable<Entry> LinkedWith(string model) => (entriesByModel.GetValueOrDefault(model) ?? new()).Where(o => o.LinkParts);

    /// <summary>After a change to e: its shared parts get the same state in the other entries that list them.
    /// Linked parts (robots) and twins alike: the same model in another category (Sugar Bombs in Pre-war food and Aid &amp;
    /// food) is the same thing in the game - a part left out in one is left out in the other.</summary>
    void SyncParts(Entry e)
    {
        if (e.Group != null) return; // (NoLink entries have no twins - but an outfit has its very same item elsewhere)
        foreach (var m in e.Models)
        {
            bool lit = PartLit(e, m);
            if (e.LinkParts) foreach (var o in LinkedWith(m).Where(o => o != e).ToList()) SetPart(o, m, lit, SetTicked);
            // twins: the same model elsewhere - for a robot too, its non-robot twins (World Pets update 2026-12-01: the
            // junk "Robobrain Interpolator" is the Robobrain's broken head; a part left out of the robot stayed lit there)
            foreach (var o in twins.GetValueOrDefault(e.Id, new()).Where(o => o.Models.Contains(m) && !(e.LinkParts && o.LinkParts)).ToList())
                SetPart(o, m, lit, TickOnly);
        }
    }

    /// <summary>Ticks / unticks just this entry (its twins are kept in step part by part).</summary>
    void TickOnly(Entry x, bool on) { if (on) project.Selected.Add(x.Id); else project.Selected.Remove(x.Id); }

    /// <summary>Picked from recipe rows: the part of <paramref name="first"/> that is the ingredient (the preview opens on
    /// the dirty Sugar Bombs box, not the clean one); null = no such part.</summary>
    static string? IngredientPart(IEnumerable<Entry> rows, Entry first) =>
        rows.SelectMany(r => r.Group != null && r.Only == null ? r.Group : new List<Entry> { r })
            .Select(ing => ing.Group?.Contains(first) == true ? OnlyIn(ing, first)?.FirstOrDefault() : null).FirstOrDefault(m => m != null);

    /// <summary>A recipe ingredient that is only some parts of g: those parts in or out (false = not such a case).</summary>
    bool TickOnlyParts(Entry ing, Entry g, bool on, Action<Entry, bool> tick)
    {
        if (OnlyIn(ing, g) is not { } only) return false;
        foreach (var m in only) SetPart(g, m, on, tick);
        SyncParts(g);
        return true;
    }

    /// <summary>Twins with exactly the same models are one thing in the game: an own look (item or part) set on one goes
    /// to the others too. Not junk under its several components: each component keeps its own colour.</summary>
    void MirrorLooks(IEnumerable<Entry> edited)
    {
        static bool Junk(Entry x) => x.Category.StartsWith("Junk: ");
        foreach (var e in edited.Where(e => e.Group == null).ToList())
            foreach (var o in twins.GetValueOrDefault(e.Id, new()).Where(o => o.Models.Count == e.Models.Count && o.Models.All(e.Models.Contains) && !(Junk(e) && Junk(o))))
            {
                if (project.Overrides.TryGetValue(e.Id, out var st)) project.Overrides[o.Id] = st.Clone(); else project.Overrides.Remove(o.Id);
                if (project.RecipeLooks.Contains(e.Id)) project.RecipeLooks.Add(o.Id); else project.RecipeLooks.Remove(o.Id);
                if (project.PartLooks.TryGetValue(e.Id, out var pl)) project.PartLooks[o.Id] = pl.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
                else project.PartLooks.Remove(o.Id);
            }
    }

    /// <summary>A setup just opened: a shared part that is on anywhere lights up in the game, so it is shown on everywhere.</summary>
    void MatchLinkedParts()
    {
        foreach (var m in entriesByModel.Keys.Where(m => LinkedWith(m).Skip(1).Any()).ToList())
            if (LinkedWith(m).Any(e => PartLit(e, m)))
                foreach (var e in LinkedWith(m).ToList()) SetPart(e, m, true, SetTicked);
    }

    // ---------------------------------------------------------------- recommended presets

    // the Slasher event preset was removed (user, 2026-11-15: the event is over); the event category stays

    /// <summary>The presets offered: tiles with a picture.</summary>
    List<PresetPicker.Tile> PresetTiles()
    {
        Image M(string model, string colour) => Models3D.Get(model) is Model3D m ? Models3D.Tile(m, Materials.Parse(colour), 64) : new Bitmap(64, 64);
        Image I(string icon, string colour) => Icons.Get(icon) is Icons.Icon ic ? IconPicker.Tile(ic, Materials.Parse(colour), 64) : new Bitmap(64, 64);
        var tiles = new List<PresetPicker.Tile>
        {
            new("enemies", Tr("Enemies"), Tr("each kind its own colour, glow, through walls"), M("model:skull", "#FF642F")),
            new("legendary", Tr("Legendary enemies"), Tr("glow, beam and a 3D crown"), M("model:crown", "#FFD700")),
            new("bobbleheads", Tr("Bobbleheads"), Tr("glow, beam and a 3D bobblehead"), M("model:bobblehead", "#FFFFFF")),
            new("magazines", Tr("Magazines"), Tr("glow, beam and a magazine icon"), I("magazine", "#FFFFFF")),
            new("plans", Tr("Plans"), Tr("glow, beam and a plan icon"), I("scroll", "#FFFFFF")),
            new("xp", Tr("XP buffs"), Tr("every XP recipe's ingredients: glow and a 3D ramen"), M("model:ramen", Catalog.PlantGreen)),
            new("vending", Tr("Player vendors"), Tr("every CAMP vending machine: glow, a tall beam and a $ icon"), I("dollar", "#FFB347")),
            new("plants", Tr("Bright plants"), Tr("harvestable plants in their own colours, brighter - nothing added, not through walls"), I("herb", Catalog.PlantGreen)),
        };
        // the item list updates can add presets (an event that's on) and take built-in ones away
        tiles.RemoveAll(t => Rules.Current.RetirePresets.Contains(t.Key));
        foreach (var p in Rules.Current.Presets.Where(p => tiles.All(t => t.Key != p.Key)))
            tiles.Add(new(p.Key, Tr(p.Title), Tr(p.Note), p.Icon.StartsWith("model:") ? M(p.Icon, p.Color) : I(p.Icon, p.Color)));
        return tiles.Where(t => PresetEntries(t.Key).Count > 0).ToList();
    }

    static PresetRule? RulePreset(string key) => Rules.Current.Presets.FirstOrDefault(p => p.Key == key);

    /// <summary>What a preset ticks.</summary>
    List<Entry> PresetEntries(string key)
    {
        IEnumerable<Entry> In(Func<Category, bool> which) => cats.Where(which).SelectMany(c => c.Entries);
        return (key switch
        {
            // not the opt-in "everyday clothes" (players would glow) and not the auras (their own preset)
            "enemies" => In(c => c.Section == "ENEMIES" && c.Name != Enemies.Marked).Where(e => !e.Name.Contains("everyday clothes")),
            "legendary" => In(c => c.Name == Enemies.Marked).Where(e => e.Id == "marked:legendary enemies"),
            "bobbleheads" => In(c => c.Name == Catalog.Bobbleheads),
            "magazines" => In(c => c.Name == Catalog.Magazines),
            "plans" => In(c => c.Name == Catalog.Plans),
            "vending" => In(c => c.Name == Catalog.Vending).Where(e => e.Id.Contains("legendaryscrappingstation") == false),
            "plants" => In(c => c.Name == "Plants (all)"),
            "xp" => In(c => c.Groups),
            _ when RulePreset(key) is PresetRule p => In(c => p.Categories.Contains(c.Name))
                                                      .Concat(cats.SelectMany(c => c.Entries).Where(e => p.Entries.Contains(e.Id))).Distinct(),
            _ => Enumerable.Empty<Entry>(),
        }).ToList();
    }

    void RunPresets()
    {
        if (game == null) return;
        using var dlg = Ui.Dialog(new PresetPicker(PresetTiles(), Font));
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        ApplyPresets(dlg.Picked);
        if (dlg.Install) BuildSave();
    }

    /// <summary>Ticks each preset's things and gives them its category's look.</summary>
    void ApplyPresets(List<string> picked)
    {
        Style Look(Category c, Action<Style> set) { var st = LookOf(c).Clone(); set(st); project.CategoryStyles[c.Name] = st; return st; }
        static void Glowing(Style st) { st.Glow = true; st.GlowFill = false; st.GlowOpacity = 30; st.ThroughWalls = true; }
        static void Beam(Style st, string colour, int metres = 20)
        { st.Set("beam", true); st.BeamColor = colour; st.BeamLength = (int)(metres * StyleEditor.UnitsPerMetre); st.BeamWidth = 3.5f; st.BeamStrength = 30; }
        static void Icon(Style st, string icon, float size) { st.Icon = icon; st.IconSize = size; st.Icon3D = false; }
        foreach (var key in picked)
        {
            var entries = PresetEntries(key);
            foreach (var e in entries) { TickWithTwins(e, true); SyncParts(e); }
            foreach (var c in entries.Select(CatOf).Distinct())
                switch (key)
                {
                    case "enemies":
                        // the category's own colour, outlined, through walls, nothing above them
                        var look = c.DefaultStyle.Clone();
                        Glowing(look);
                        look.Beam = false; look.Icon = "";
                        project.CategoryStyles[c.Name] = look;
                        break;
                    case "legendary": Look(c, st => { Glowing(st); Beam(st, st.BeamColor, 30); Icon(st, "model:crown", 30); }); break;
                    case "bobbleheads": Look(c, st => { Glowing(st); Beam(st, st.GlowColor); Icon(st, "model:bobblehead", 20); }); break;
                    case "magazines": Look(c, st => { Glowing(st); Beam(st, st.GlowColor); Icon(st, "magazine", 25); }); break;
                    case "plans": Look(c, st => { Glowing(st); Beam(st, st.GlowColor); Icon(st, "scroll", 25); }); break;
                    case "vending": Look(c, st => { Glowing(st); Beam(st, st.GlowColor, 40); Icon(st, "dollar", 40); }); break;
                    case "plants":
                        var bright = Look(c, st => { st.Glow = st.Beam = false; st.Icon = ""; st.Brighten = true; st.BrightenStrength = 100; });
                        // the same models ticked in other lists (Aid & food...) mustn't glow in those lists' look
                        foreach (var t in entries.SelectMany(e => twins.GetValueOrDefault(e.Id) ?? new()))
                            project.Overrides.TryAdd(t.Id, bright.Clone());
                        break;
                    case "xp":
                        var xp = Look(c, st => { Glowing(st); st.Beam = false; Icon(st, "model:ramen", 15); });
                        foreach (var id in project.RecipeLooks) project.Overrides[id] = xp.Clone(); // the ingredients follow
                        break;
                    default:
                        if (RulePreset(key) is not PresetRule p) break;
                        Look(c, st =>
                        {
                            Glowing(st);
                            st.GlowColor = p.Color;
                            if (p.Beam > 0) Beam(st, p.Color, p.Beam); else st.Beam = false;
                            if (p.Icon.Length > 0) Icon(st, p.Icon, p.IconSize);
                        });
                        break;
                }
        }
        Save();
        RefreshCategoryCounts();
        ShowCategory();
        FillList();
        ShowInspector();
        Log(Tf("Presets added: {0} - {1} things selected now.", string.Join(", ", picked), Ticked().Count));
    }


    /// <summary>Tells when another installed ESP Maker mod changes the same models: only one of them shows (the one
    /// listed later in the ini).</summary>
    void WarnOverlaps(string builtFile)
    {
        if (game == null) return;
        try
        {
            var ours = Ba2Archive.Open(builtFile).Entries.Select(e => e.Name).Where(n => n.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var other in OwnMods().Where(n => !n.Equals(Path.GetFileName(builtFile), StringComparison.OrdinalIgnoreCase)))
            {
                var path = Path.Combine(game.DataFolder, other);
                if (!File.Exists(path)) continue;
                int shared = Ba2Archive.Open(path).Entries.Count(e => ours.Contains(e.Name));
                if (shared > 0)
                    Log(Tf("Note: {0} changes {1} of the same models - for those only one mod shows (the one listed later in {2}, now {3}).", other, shared, game.IniName, ArchiveName(project.ModName)));
            }
        }
        catch (Exception ex) { Log(Tr("Couldn't compare with the other mods: ") + ex.Message); }
    }

    /// <summary>The "More" menu items that show a setting.</summary>
    void UpdateMoreMenu()
    {
        filling = true;
        keepItem.Checked = project.KeepOtherMods;
        filling = false;
    }

    (int Row, int Col)? hoverLink;
    Style? copiedLook;
    string copiedFrom = "";

    List<Entry> SelectedEntries() => list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().ToList();

    /// <summary>"8 parts ›" (or "5/8 parts ›" with some left out) for things made of several models: a hint that the
    /// Item look window lets you pick them.</summary>
    string? PartsBadge(Entry e)
    {
        if (e.Group != null || e.Models.Count < 2) return null;
        // unticked: nothing lights up, so just how many there are (the part choice is kept for when it's ticked again)
        int off = IsTicked(e) ? project.OffParts.GetValueOrDefault(e.Id)?.Count ?? 0 : 0;
        int own = project.PartLooks.GetValueOrDefault(e.Id)?.Count ?? 0; // parts with their own look
        return (off > 0 ? Tf("{0}/{1} parts", e.Models.Count - off, e.Models.Count) : Tf("{0} parts", e.Models.Count)) + (own > 0 ? $" ◆{own}" : "") + " ›";
    }

    Rectangle LinkRect(Rectangle cell, string text)
    {
        int w = TextRenderer.MeasureText(text, list.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 10;
        return new Rectangle(cell.Right - w, cell.Top, w, cell.Height);
    }

    Rectangle? LinkAt(ListViewItem li, int col)
    {
        if (li.Tag is not Entry e) return null;
        var row = li.Bounds;
        return col == 0 && PartsBadge(e) is string b ? LinkRect(new Rectangle(row.Left, row.Top, list.Columns[0].Width, row.Height), b) : null;
    }

    void DrawLink(Graphics g, string text, Rectangle r, bool hover, bool onHighlight)
    {
        var colour = onHighlight ? SystemColors.HighlightText : hover ? Color.FromArgb(0, 92, 197) : Color.FromArgb(96, 128, 170);
        using var f = hover ? new Font(list.Font, FontStyle.Underline) : null;
        TextRenderer.DrawText(g, text, f ?? list.Font, r, colour, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
    }

    void CopyLook()
    {
        var sel = SelectedEntries();
        if (sel.Count != 1 || Leaves(sel[0]).FirstOrDefault() is not Entry from) return;
        // a recipe or ingredient row (a group): its first item's look (user 2026-11-16: copy was greyed on them)
        copiedLook = project.StyleOf(from, CatOf(from)).Clone();
        copiedFrom = sel[0].Name;
        Log(Tf("Copied the look of {0} - right-click other items and Paste look (or Ctrl+V).", copiedFrom));
    }

    void PasteLook()
    {
        if (copiedLook == null) return;
        var picked = Picked();
        if (picked.Count == 0) return;
        foreach (var e in picked) { project.Overrides[e.Id] = copiedLook.Clone(); project.RecipeLooks.Remove(e.Id); } // now their own
        MirrorLooks(picked);
        Save();
        RefreshColours();
        ShowInspector(); // the panel and its 3D view still had the old look (user, 2026-12-26)
        Log(Tf("Pasted the look of {0} onto {1}.", copiedFrom, (picked.Count == 1 ? picked[0].Name : Tf("{0} items", picked.Count))));
    }

    /// <summary>Ticks / unticks the selected rows (as clicking their boxes would).</summary>
    void TickSelected(bool on)
    {
        foreach (var li in list.SelectedItems.Cast<ListViewItem>().ToList())
        {
            if (li.Tag is not Entry e) continue;
            if (on && li.Checked && IsPartial(e)) { li.Checked = false; li.Checked = true; } // partly ticked: all of it
            else li.Checked = on;
        }
    }

    void ResetColours()
    {
        var picked = Picked();
        foreach (var e in picked) { project.Overrides.Remove(e.Id); project.RecipeLooks.Remove(e.Id); }
        // picked from XP recipes rows: back to the XP recipes look instead of their own categories'
        if (list.SelectedItems.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().All(x => x.Id.StartsWith("recipe:")))
            foreach (var e in picked) SetRecipeLook(e, true);
        MirrorLooks(picked);
        Save();
        RefreshColours();
    }

    /// <summary>"That's 1,505 models (roughly 250 MB)..." for a very big mod (over 500 models), else null; with the question when <paramref name="ask"/>.</summary>
    string? SizeWarning(bool ask)
    {
        if (game == null) return null;
        var (models, bytes) = Builder.Estimate(project, cats, game);
        if (models <= 500) return null;
        var text = Tf("That's {0:N0} models (roughly {1:N0} MB). A very big mod makes the game load longer and fills the world with beams.\n\nBuild it anyway?", models, bytes / 1_000_000);
        return ask ? text : text.Split("\n\n")[0]; // in the Build & save dialog: the warning without the question (its Build button answers it)
    }

    /// <param name="sizeShown">The Build & save dialog already showed the size warning: don't ask again.</param>
    /// <param name="mod">False: only the Pip-Boy map, the mod's own archives are not touched.</param>
    /// <param name="mapFile">The Pip-Boy map's file ("&lt;map name&gt; - Map.ba2"); null = next to outFile, with the setup's map name.</param>
    async Task<BuildResult?> Build(string outFile, bool sizeShown = false, bool mod = true, string? mapFile = null)
    {
        mapFile ??= Builder.MapArchiveFor(outFile, project);
        if (game == null) return null;
        if (mod && !HasModWork) { Box(Tr("Select at least one item first."), Text); return null; }
        if (!mod && MapCount() == 0) { Box(Tr("Tick what to mark in the Map page's list first (Map, on the left)."), Text); return null; }
        if (mod && !sizeShown && SizeWarning(true) is string big && Box(big, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return null;
        SetBusy(true);
        logBox.Clear();
        Log(Tf("Building {0}...", Path.GetFileName(mod ? outFile : mapFile)));
        try
        {
            var p = project;
            // mods may have been added/removed since the app started: read the load order again
            var folder = game.GameFolder;
            var exclude = project.ImportedFrom.ToList();
            game = await Task.Run(() => GameData.Load(folder, exclude, _ => { }));
            var g = game;
            if (!mod)
            {
                var m = await Task.Run(() => Builder.BuildMap(p, cats, g, mapFile, Log));
                if (m.MapArchive != null) Log(Tf("Done: the Pip-Boy map. File: {0}", m.MapArchive));
                return m;
            }
            var r = await Task.Run(() => Builder.Build(p, cats, g, outFile, Log, mapFile, settings.XrayAngles, settings.XrayEnemies ?? settings.XrayAngles));
            foreach (var c in r.Conflicts) Log(Tr("Note: ") + c);
            Log(Tf("Done: {0} model(s) changed{1}{2}. File: {3}", r.Models, (r.Brightened > 0 ? Tf(", {0} material(s) brightened", r.Brightened) : ""), (r.Failed > 0 ? Tf(", {0} could not be changed", r.Failed) : ""), outFile));
            if (r.Failed > 0)
                Box(Tf("{0} model(s) could not be changed and are not in the mod - see the log for which and why.", r.Failed), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return r;
        }
        catch (Exception ex) { Log(Tr("Failed: ") + ex.Message); Box(ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); return null; }
        finally { SetBusy(false); }
    }

    /// <summary>A small dialog: <paramref name="fill"/> adds the controls and returns what checks OK (null closes it).</summary>
    /// <summary>A question whose buttons say what they do. Returns the button's index, -1 = Cancel / closed.</summary>
    int Choose(string text, params string[] choices) => Choose(text, true, choices);

    /// <summary>MessageBox.Show in the app's theme (Windows' own message box can't be dark).</summary>
    DialogResult Box(string text, string caption, MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None)
    {
        if (icon == MessageBoxIcon.Error) System.Media.SystemSounds.Hand.Play();
        else if (icon == MessageBoxIcon.Warning) System.Media.SystemSounds.Exclamation.Play();
        return buttons switch
        {
            MessageBoxButtons.YesNo => Choose(text, false, Tr("Yes"), Tr("No")) == 0 ? DialogResult.Yes : DialogResult.No,
            MessageBoxButtons.YesNoCancel => Choose(text, true, Tr("Yes"), Tr("No")) switch { 0 => DialogResult.Yes, 1 => DialogResult.No, _ => DialogResult.Cancel },
            MessageBoxButtons.OKCancel => Choose(text, true, "OK") == 0 ? DialogResult.OK : DialogResult.Cancel,
            _ => Ok(),
        };
        DialogResult Ok() { Choose(text, false, "OK"); return DialogResult.OK; }
    }

    int Choose(string text, bool withCancel, params string[] choices)
    {
#if DEVTOOLS
        if (TestChoose != null) return TestChoose(text, choices);
#endif
        using var dlg = Ui.Dialog(new Form { Text = Text, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false,
                                   StartPosition = FormStartPosition.CenterParent, Font = Font, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12) });
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Location = new Point(12, 12), Margin = Padding.Empty }; // placed, not docked: a docked panel in a self-sizing window cut the bottom row (Cancel)
        flow.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(420, 0), UseMnemonic = false, Margin = new Padding(3, 3, 3, 14) });
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, MinimumSize = new Size(420, 0) };
        int picked = -1;
        var cancel = new Button { Text = Tr("Cancel"), DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(80, 0) };
        if (withCancel) buttons.Controls.Add(cancel);
        for (int i = choices.Length - 1; i >= 0; i--)
        {
            int k = i;
            var b = new Button { Text = choices[i], AutoSize = true, MinimumSize = new Size(100, 0) };
            b.Click += (_, _) => { picked = k; dlg.DialogResult = DialogResult.OK; };
            buttons.Controls.Add(b);
            if (!withCancel && k == choices.Length - 1) dlg.CancelButton = b; // Esc = the last choice ("No", "OK")
        }
        flow.Controls.Add(buttons);
        dlg.Controls.Add(flow);
        if (withCancel) dlg.CancelButton = cancel;
        dlg.Shown += (_, _) => buttons.Controls[^1].Focus(); // the first choice
        return dlg.ShowDialog(this) == DialogResult.OK ? picked : -1;
    }

    /// <param name="width">The width of the error line and the button row (the dialog's content width).</param>
    /// <param name="primary">The main button in the accent colour (Build & save: what the dialog is for).</param>
    bool AskDialog(string title, string okText, Func<FlowLayoutPanel, Func<string?>> fill, int width = 360, bool primary = false)
    {
        using var dlg = Ui.Dialog(new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowIcon = false,
                                   StartPosition = FormStartPosition.CenterParent, Font = Font, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12) });
        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Location = new Point(12, 12), Margin = Padding.Empty }; // placed, not docked: a docked panel in a self-sizing window cut the bottom row (Cancel)
        var check = fill(flow);
        var error = new Label { AutoSize = true, ForeColor = Color.Firebrick, MaximumSize = new Size(width, 0), UseMnemonic = false };
        flow.Controls.Add(error);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Width = width, MinimumSize = new Size(width, 0) };
        var ok = new Button { Text = okText, Width = 100, Height = 28 };
        if (primary)
        {
            // after the theme (which would make it a plain framed button): filled in the accent colour, bold
            ok.Font = new Font(Font, FontStyle.Bold);
            dlg.Shown += (_, _) =>
            {
                ok.FlatStyle = FlatStyle.Flat;
                ok.FlatAppearance.BorderSize = 0;
                ok.BackColor = Ui.Accent;
                ok.ForeColor = Ui.Dark ? Ui.Window : Color.White;
                ok.FlatAppearance.MouseOverBackColor = ControlPaint.Light(Ui.Accent, 0.2f);
            };
        }
        var cancel = new Button { Text = Tr("Cancel"), DialogResult = DialogResult.Cancel, Width = 100, Height = 28 }; // 23 high clipped its text in dark (flat) mode
        buttons.Controls.AddRange(new Control[] { cancel, ok });
        flow.Controls.Add(buttons);
        dlg.Controls.Add(flow);
        ok.Click += (_, _) =>
        {
            error.Text = check() ?? "";
            if (error.Text == "") dlg.DialogResult = DialogResult.OK;
        };
        dlg.AcceptButton = ok; dlg.CancelButton = cancel;
        return dlg.ShowDialog(this) == DialogResult.OK;
    }

    /// <summary>The names of the ESP mod and of the Pip-Boy map - two mods, each with its own name (a mod of this app with
    /// that name is replaced, another mod's file never) - which of them to build, and whether to install them.</summary>
    /// <param name="mapOnly">The Map page's "Build map...": only the map's card.</param>
    (string Name, string MapName, bool Install, bool Vortex, bool Mod, bool Map)? AskSave(bool mapOnly = false)
    {
        using var tips = new ToolTip { AutoPopDelay = 20000 };
        // the two mods as cards that line up, each with its own switch and name (user 2026-12-24: the old cards' name boxes
        // sat at different places, their switches looked like decoration); installing is an option of the Build button,
        // so a plain check box under them
        var install = new CheckBox { Text = Tr("Install in the game"), AutoSize = true, Checked = settings.InstallOnBuild, Margin = new Padding(0, 4, 0, 0) };
        tips.SetToolTip(install, Tr("Copied to the game's Data folder"));
        // Vortex drops hand-copied mods from the ini when it deploys: let Vortex install it instead
        var vortex = new CheckBox { Text = Tr("Through Vortex (Vortex keeps it in the game's mod list)"), AutoSize = true, Checked = settings.UseVortex, Margin = new Padding(20, 4, 0, 0) };
        vortex.Enabled = install.Checked;
        install.CheckedChanged += (_, _) => vortex.Enabled = install.Checked;
        // the ESP mod itself: off = only the map is built and installed, the mod in the game stays as it is (user 2026-12-08)
        var esp = new ModCard(Tr("ESP mod"), "✨") { Checked = project.BuildMod && HasModWork };
        // the map: what is ticked on the Map page (all picks were too many - user 2026-12-05)
        int onMap = MapCount();
        bool openMap = false;
        var pipMap = new ModCard(Tr("Pip-Boy map"), "🗺", onMap) { Checked = (project.PipBoyMap || mapOnly) && onMap > 0 };
        // the drop-downs list your own mods of that kind, to replace one
        var box = esp.NameBox;
        var mapBox = pipMap.NameBox;
        box.Text = project.ModName;
        box.Items.AddRange(OwnMods().Select(Path.GetFileNameWithoutExtension).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Select(n => (object)n).ToArray());
        mapBox.Text = project.MapNameOrMod;
        mapBox.Items.AddRange(OwnMaps().Select(Builder.MapStem).Distinct(StringComparer.OrdinalIgnoreCase).Select(n => (object)n).ToArray());
        tips.SetToolTip(box, Tr("Mod name (its .ba2 file) - pick one of your mods to replace it:"));
        tips.SetToolTip(mapBox, Tr("Map name (its \"- Map.ba2\" file) - pick one of your maps to replace it:"));
        string EspNow() => box.Text.Trim().Length > 0 ? box.Text.Trim() : project.ModName;
        string MapNow() => mapBox.Text.Trim().Length > 0 ? mapBox.Text.Trim() : project.MapNameOrMod;
        long espBytes = 0;
        // the file lines follow the name boxes; off: the one in the game stays as it is
        void EspFile() { var f = ArchiveName(EspNow()); esp.SetFile(Tf("{0} · ~{1:N0} MB", f, Math.Max(1, espBytes / 1_000_000)), Tf("Not built - {0} in the game stays as it is.", f)); }
        void MapFile() { var f = Builder.MapFileName(MapNow()); pipMap.SetFile(f + " · ~6 MB", Tf("Not built - {0} in the game stays as it is.", f)); }
        if (HasModWork)
        {
            if (project.Selected.Count > 0) esp.AddLine(Tf("Glow and beams on the {0:N0} item(s) you picked", project.Selected.Count));
            if (RaidHelpers.Models(project).Any()) esp.AddLine(Tf("Raid helpers: {0} on", RaidHelpers.Shown.Count(h => project.RaidHelpers.Contains(h.Id))));
            espBytes = game != null ? Builder.Estimate(project, cats, game).Bytes : 0;
            EspFile();
        }
        else
        {
            esp.Usable = false;
            esp.NameShown = false;
            esp.AddLine(Tr("Pick items in the list first."));
        }
        tips.SetToolTip(esp.Switch, Tr("Off: only the Pip-Boy map is built and installed - the ESP mod in the game stays as it is."));
        if (onMap > 0)
        {
            pipMap.AddLine(Tf("Marks the {0:N0} item(s) you ticked on the Map page", onMap));
            if (game != null && UniMap.Installed(game.DataFolder)) pipMap.AddLine(Tr("UniMap found: a page in its \"ESP Maker\" map book"));
            MapFile();
            // the dots themselves: a thumbnail of the map with everything that goes on it
            var onIt = cats.SelectMany(c => c.Entries).SelectMany(Leaves).Where(e => project.MapShown.Contains(e.Id)).DistinctBy(e => e.Id);
            var size = Ui.S(pipMap.PictureSize); // the card is scaled when the dialog loads
            void Thumb() { if (!pipMap.IsDisposed && MapPicture(onIt).Draw is { } draw) pipMap.SetImage(draw(size)); }
            if (worldSpots != null) Thumb(); else EnsureWorld(Thumb); // loads while the dialog is open (a few seconds the first time)
        }
        else
        {
            pipMap.Usable = false;
            pipMap.NameShown = false;
            pipMap.AddLine(Tr("Tick what to mark in the Map page's list first (Map, on the left)."));
            var go = new LinkLabel { Text = Tr("Open the Map page"), AutoSize = true, BackColor = Color.Transparent, Margin = new Padding(0, 3, 0, 0) };
            go.LinkClicked += (_, _) => { openMap = true; if (go.FindForm() is Form f) f.DialogResult = DialogResult.Cancel; };
            pipMap.Lines.Controls.Add(go);
        }
        tips.SetToolTip(pipMap.Switch, Tf("The {0:N0} item(s) ticked on the Map page, in their glow colours, with a colour legend. A small mod of its own ({1}, about 6 MB): turn it off in the Mod Manager when you no longer need it.", onMap, Builder.MapFileName(MapNow())));
        bool EspOn() => !mapOnly && esp.On;
        bool MapOn() => pipMap.On;
        // a setup from before maps had their own name: the map's name follows the mod's while that is typed - until
        // the map's own box is changed
        bool mapFollows = project.MapName == null && !mapOnly, following = false;
        box.TextChanged += (_, _) =>
        {
            if (HasModWork) EspFile();
            if (mapFollows) { following = true; mapBox.Text = box.Text; following = false; }
        };
        mapBox.TextChanged += (_, _) =>
        {
            if (!following) mapFollows = false;
            if (onMap > 0) MapFile();
        };
        // a name that is a file in the game: another mod's is never replaced, one of your own after asking
        string? Taken(string file, string current, bool map)
        {
            var inData = Path.Combine(game!.DataFolder, file);
            if (!File.Exists(inData)) return null;
            if (!IsOwnFile(inData)) return Tf("The game already has a {0} from another mod - pick another name.", file);
            if (string.Equals(file, current, StringComparison.OrdinalIgnoreCase)) return null;
            var ask = map ? Tf("Replace your map {0}?", file) : Tf("Replace your mod {0}?", file);
            return Box(ask, Text, MessageBoxButtons.YesNo) == DialogResult.Yes ? null : Tr("Pick another name.");
        }
        const int width = 12 + ModCard.IconWidth + ModCard.TextWidth + ModCard.SideWidth + 12;
        bool done = AskDialog(mapOnly ? Tr("Build map") : Tr("Build & save"), Tr("Build"), flow =>
        {
            if (!mapOnly) flow.Controls.Add(esp);
            flow.Controls.Add(pipMap);
            // the cards' colours after the dialog was themed (Ui.Dialog themes every control when it loads)
            flow.ParentChanged += (_, _) => { if (flow.FindForm() is Form f) f.Shown += (_, _) => { esp.Restyle(); pipMap.Restyle(); }; };
            // a very big mod: the warning sits in this dialog (user, 2026-11-20: one window instead of two); only while the mod is built
            if (!mapOnly && HasModWork && SizeWarning(false) is string big)
            {
                var warn = new Label { Text = "⚠ " + big, AutoSize = true, MaximumSize = new Size(width, 0), MinimumSize = new Size(width, 0), UseMnemonic = false, ForeColor = Ui.Accent, BackColor = Ui.AccentSoft, Padding = new Padding(8, 6, 8, 6), Margin = new Padding(0, 0, 0, 10), Visible = esp.On };
                esp.Toggled += () => warn.Visible = esp.On;
                flow.Controls.Add(warn);
            }
            flow.Controls.Add(install);
            if (ItemFinder.Vortex.ManagesGame) flow.Controls.Add(vortex);
            flow.Controls.Add(new Panel { Height = 6, Width = 1, Margin = Padding.Empty });
            return () =>
            {
                if (!EspOn() && !MapOn()) return mapOnly ? Tr("Turn on the Pip-Boy map.") : Tr("Turn on the ESP mod or the Pip-Boy map.");
                if (EspOn() && box.Text.Trim().Length == 0 || MapOn() && mapBox.Text.Trim().Length == 0) return Tr("Type a name.");
                if (!install.Checked) return null;
                if (EspOn() && Taken(ArchiveName(box.Text.Trim()), ArchiveName(project.ModName), false) is string inUse) return inUse;
                if (MapOn() && Taken(Builder.MapFileName(mapBox.Text.Trim()), Builder.MapFileName(project.MapNameOrMod), true) is string mapInUse) return mapInUse;
                return null;
            };
        }, width, primary: true);
        if (done && ItemFinder.Vortex.ManagesGame && install.Checked && settings.UseVortex != vortex.Checked) { settings.UseVortex = vortex.Checked; settings.Save(); }
        // remember the box (user request on Nexus, 2026-11-30: they install the .ba2 themselves)
        if (done && settings.InstallOnBuild != install.Checked) { settings.InstallOnBuild = install.Checked; settings.Save(); }
        if (done && pipMap.Usable) project.PipBoyMap = pipMap.Checked; // saved with the project (BuildSave saves right after)
        if (done && esp.Usable && !mapOnly) project.BuildMod = esp.Checked;
        if (openMap && !mapShown) ShowMap();
        return done ? (EspNow(), MapNow(), install.Checked, install.Checked && vortex.Checked && ItemFinder.Vortex.ManagesGame, EspOn(), MapOn()) : null;
    }

    static bool IsOwnFile(string path)
    {
        try { return GameData.IsOwn(Ba2Archive.Open(path)); }
        catch { return false; }
    }

    /// <summary>The ESP mod has something in it: picked items, or raid helpers.</summary>
    bool HasModWork => project.Selected.Count > 0 || RaidHelpers.Models(project).Any();

    /// <param name="mapOnly">The Map page's "Build map...": only the map (the ESP mod is not in the dialog).</param>
    async void BuildSave(bool mapOnly = false) => await BuildSaveAsync(mapOnly);

    internal async Task BuildSaveAsync(bool mapOnly = false)
    {
        if (game == null) return;
        if (mapOnly && MapCount() == 0) { Box(Tr("Tick what to mark in the Map page's list first (Map, on the left)."), Text); return; }
        if (!HasModWork && MapCount() == 0) { Box(Tr("Select at least one item first."), Text); return; }
        if (AskSave(mapOnly) is not var (name, mapName, install, viaVortex, mod, withMap)) return;
        project.ModName = name;
        if (withMap) project.MapName = mapName; // its own from now on: no longer follows the mod's name
        Save();
        if (!install) { BuildFile(true, mod); return; }
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first - the game locks its archives while it runs."), Text); return; }
        var outFile = Path.Combine(OutputDir, ArchiveName(name));
        if (await Build(outFile, sizeShown: true, mod) is not BuildResult built) return;
        if (!mod && built.MapArchive == null) { Box(Tr("Nothing ticked on the Map page is placed in the world - nothing was installed."), Text); return; }
        try
        {
            // the mod, and its texture archive when it replaces game textures (map only: the mod in the game stays as it is)
            var files = new List<string>();
            if (mod) files.Add(outFile);
            if (built.TextureArchive != null) files.Add(built.TextureArchive);
            // the Pip-Boy map: a mod of its own (the mod manager / Vortex turns it off without the glow)
            if (built.MapArchive != null) files.Add(built.MapArchive);
            var names = files.Select(Path.GetFileName).OfType<string>().ToList();
            // only this mod's files are replaced (e.g. a texture archive it no longer needs); other mods stay
            var stale = mod ? ModFiles(name).Where(n => !names.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList() : new List<string>();
            if (viaVortex)
            {
                UseWaitCursor = true;
                bool ready = ItemFinder.Vortex.ReadyForInstall(this, Log); // Vortex on Fallout 76, not another game
                UseWaitCursor = false;
                if (!ready) return;
                // a copy put in by hand earlier would clash with Vortex's link: take it out (Data + ini)
                var manual = names.Concat(stale).Where(n => File.Exists(Path.Combine(game.DataFolder, n)) && !ItemFinder.Vortex.IsLink(Path.Combine(game.DataFolder, n))).ToList();
                if (manual.Count > 0) game.Uninstall(manual, Log);
                if (mod) ItemFinder.Vortex.Install(ItemFinder.Vortex.Pack(files.Where(f => f != built.MapArchive), name), Log);
                if (built.MapArchive != null) ItemFinder.Vortex.Install(ItemFinder.Vortex.Pack(new[] { built.MapArchive }, Path.GetFileNameWithoutExtension(built.MapArchive)), Log);
                // a UniMap page: in the book now (Vortex deploys it in a moment); the next start checks it is really there
                UniMap.Sync(game, Log, built.MapArchive != null && UniMap.Installed(game.DataFolder) ? new[] { Path.GetFileName(built.MapArchive) } : null);
                game.OwnInstalled.RemoveAll(n => stale.Contains(n, StringComparer.OrdinalIgnoreCase) || names.Contains(n, StringComparer.OrdinalIgnoreCase));
                game.OwnInstalled.AddRange(names);
                ShowInstallState();
                Box(Tf("{0} was handed to Vortex. Confirm the install in Vortex (if it asks: Replace the old version).\n\nVortex then puts it in the game and keeps it in the mod list.", mod ? ArchiveName(name) : names[0]), Text);
                return;
            }
            game.Install(files, stale, Log);
            game.OwnInstalled.RemoveAll(n => stale.Contains(n, StringComparer.OrdinalIgnoreCase) || names.Contains(n, StringComparer.OrdinalIgnoreCase));
            game.OwnInstalled.AddRange(names);
            ShowInstallState();
            Log(Tr("Installed. Start the game to see it (changes need a game restart)."));
            if (!mod) return;
            WarnOverlaps(outFile);
            var originals = project.ImportedFrom.Where(n => game.ReadArchiveList().Contains(n, StringComparer.OrdinalIgnoreCase) && File.Exists(Path.Combine(game.DataFolder, n))).ToList();
            if (originals.Count > 0)
                Box(Tf("{0} is installed and wins over the mod you imported.\n\n{1} is still installed - turn it off in your mod manager if you only want yours.", ArchiveName(name), string.Join(", ", originals)), Text);
        }
        catch (UnauthorizedAccessException ex) when (game.Microsoft)
        {
            Log(Tr("Install failed: ") + ex.Message);
            Box(Tr("Windows didn't allow writing to the game's Data folder.\n\nIn the Xbox app open Fallout 76, click \"...\" next to Play and turn on \"Enable mods\" (if it's not there, the game may need to be reinstalled to a normal folder such as C:\\XboxGames), then try again."), Text);
        }
        catch (Exception ex) { Log(Tr("Install failed: ") + ex.Message); Box(Tr("Install failed: ") + ex.Message, Text); }
    }

    /// <summary>"Install in the game" off: only the file, wherever the user wants it.</summary>
    /// <param name="mod">False: only the map - the file picked is the map's (its name becomes the map's name).</param>
    async void BuildFile(bool sizeShown = false, bool mod = true)
    {
        using var dlg = new SaveFileDialog { Filter = "BA2 archive|*.ba2", FileName = mod ? ArchiveName(project.ModName) : Builder.MapFileName(project.MapNameOrMod), InitialDirectory = StartIn(settings.BuildFolder) };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        RememberFolder(dlg.FileName, f => settings.BuildFolder = f);
        string? mapFile = null; // with the mod: next to it, under the map's own name
        if (!mod)
        {
            // always "<name> - Map.ba2" (how the app, the mod manager and UniMap know a map)
            mapFile = Path.Combine(Path.GetDirectoryName(dlg.FileName)!, Builder.MapFileName(Path.GetFileNameWithoutExtension(dlg.FileName)));
            project.MapName = Builder.MapStem(mapFile);
            Save();
        }
        if (await Build(dlg.FileName, sizeShown, mod, mapFile) is BuildResult r)
        {
            if (r.MapArchive != null)
            {
                Log(Tf("The Pip-Boy map is a mod of its own: {0} - install it like the mod (its name after the mod's in sResourceArchive2List), take it out when you no longer want the map.", Path.GetFileName(r.MapArchive)));
                if (game != null && UniMap.Installed(game.DataFolder))
                    Log(Tr("It is a UniMap page: ESP Maker adds it to UniMap's \"ESP Maker\" map book when it starts and finds the map in the game."));
            }
            if (r.ModBuilt) Log(r.TextureArchive != null
                ? Tf("Two files: {0} and {1}. To use them: put both in the game's Data folder and add both names to the END of sResourceArchive2List in {2} (or install them with your mod manager).", Path.GetFileName(dlg.FileName), Path.GetFileName(r.TextureArchive), game?.IniName ?? "Fallout76Custom.ini")
                : Tf("To use it: put the file in the game's Data folder and add its name to the END of sResourceArchive2List in {0} (or install it with your mod manager).", game?.IniName ?? "Fallout76Custom.ini"));
        }
    }

    void OpenModManager()
    {
        if (game == null) { Box(Tr("Pick the game folder first (File - Settings - Game folder)."), Text); return; }
        using var f = Ui.Dialog(new ModManager(game, Font, Log, settings));
        f.ShowDialog(this);
        ShowModUpdateBadge(); // updates checked or installed there
        if (!f.Saved) return;
        game.OwnInstalled.RemoveAll(n => !File.Exists(Path.Combine(game.DataFolder, n))); // deleted there
        ShowInstallState();
    }

    void Uninstall()
    {
        if (game == null) return;
        if (GameData.GameRunning) { Box(Tr("Close Fallout 76 first."), Text); return; }
        // the ESP mods, then the maps: each removed on its own (an ESP mod no longer takes a map with it)
        var mods = OwnMods().Concat(OwnMaps()).ToList();
        if (mods.Count == 0) { Box(Tr("There are no ESP Maker mods in the game."), Text); return; }
        var boxes = new CheckedListBox { Width = 360, Height = 24 + 20 * Math.Min(mods.Count, 8), CheckOnClick = true, IntegralHeight = false };
        foreach (var m in mods) boxes.Items.Add(m, m.Equals(ArchiveName(project.ModName), StringComparison.OrdinalIgnoreCase) || mods.Count == 1);
        bool done = AskDialog(Tr("Uninstall"), Tr("Remove"), flow =>
        {
            flow.Controls.Add(new Label { Text = Tr("Remove from the game:"), AutoSize = true });
            flow.Controls.Add(boxes);
            return () => boxes.CheckedItems.Count == 0 ? Tr("Select a mod.") : null;
        });
        if (!done) return;
        var names = boxes.CheckedItems.Cast<string>().SelectMany(n => IsMapFile(n) ? new List<string> { n } : ModFiles(Path.GetFileNameWithoutExtension(n))).ToList();
        try
        {
            game.Uninstall(names, Log);
            game.OwnInstalled.RemoveAll(n => names.Contains(n, StringComparer.OrdinalIgnoreCase));
            ShowInstallState();
            Log(Tr("Uninstalled."));
        }
        catch (Exception ex) { Log(Tr("Uninstall failed: ") + ex.Message); Box(Tr("Uninstall failed: ") + ex.Message, Text); }
    }

    // ---------------------------------------------------------------- dev: import test

    /// <summary>Dev (--importtest): each .ba2 through Import and a real build of the result (to a temp file): what the
    /// build changes must be the models found, no more and no fewer. Then a build through Import again.</summary>
    internal async Task RunImportTest(string logPath, string[] files)
    {
        var log = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { log.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        var temp = Path.Combine(Path.GetTempPath(), "espmaker-importtest.ba2");
        foreach (var file in files)
            try
            {
                log.Add(Path.GetFileName(file));
                var r = Importer.Read(file, cats);
                project = Project.Fresh();
                await UseImport(r, false);
                var lit = Ticked0().SelectMany(e => project.ModelsOf(e)).Select(Ba2Path.Normalize).ToHashSet();
                log.Add($"     {r.Kind}: {r.Models} models, {r.Unknown.Count} unknown, {project.Selected.Count} selected, {project.OffParts.Count} with parts off, {project.CategoryStyles.Count} category looks, {project.Overrides.Count} own looks");
                foreach (var g in project.CategoryStyles.Take(6)) log.Add($"     {g.Key}: glow {g.Value.Glow} {g.Value.GlowColor} fill {g.Value.GlowFill} walls {g.Value.AllWalls} beam {g.Value.Beam} arrow {g.Value.Arrow}");
                foreach (var m in r.Unknown.Take(6)) log.Add("     unknown: " + m);
                var models = Ba2Archive.Open(r.Source).Entries.Where(e => e.Name.StartsWith(@"meshes\") && e.Name.EndsWith(".nif")).Select(e => e.Name[7..]).ToHashSet();
                Check(lit.SetEquals(models.Except(r.Unknown)), $"selection lights the mod's models exactly ({lit.Count})");
                if (project.Selected.Count == 0) continue; // nothing listed: Import says so and stops
                var built = Builder.Build(project, cats, game!, temp, _ => { });
                var again = Importer.Read(temp, cats);
                Check(built.Failed == 0, $"builds: {built.Models} models, {built.Failed} failed");
                Check(again.Kind == Importer.Exact && again.Project.Selected.SetEquals(project.Selected) && again.Project.OffParts.Count == project.OffParts.Count, "the build imports back exactly");
                Check(!File.Exists(file) || !project.ImportedFrom.Any() || r.Kind == Importer.OtherMod, "only other mods are remembered as originals");
            }
            catch (Exception ex) { log.Add("ERROR " + ex); failed++; }
        try { File.Delete(temp); } catch { }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, log);
    }

    void TickSwitchedFor(Entry e) => SetTicked(e, true);

    /// <summary>Selected entries (dev: tests).</summary>
    List<Entry> Ticked0() => cats.SelectMany(c => c.Entries).Where(e => e.Group == null && project.Selected.Contains(e.Id)).DistinctBy(e => e.Id).ToList();

    // ---------------------------------------------------------------- dev: UI test

    /// <summary>Dev (--uitest): drives the window like a user would - category, items, parts, own looks, ticks, copy /
    /// paste, search - on a fresh setup and checks what gets stored. Writes the results to <paramref name="logPath"/>.</summary>
    /// <summary>--untranslated: with the app in another language, every text still in English: the lists (names, details, parts,
    /// descriptions), then what each window shows, then the Tr texts without a translation. Reads and opens only, saves nothing.
    /// Names the game itself leaves in English show up too (marked "game: same").</summary>
#if DEVTOOLS
    internal void RunUntranslated(string logPath)
    {
        var latin = new System.Text.RegularExpressions.Regex("[A-Za-z]{3}");
        bool Left(string s) => Loc.Cjk ? latin.IsMatch(s) : false;
        var o = new List<string> { $"window {Loc.UiLang}, names {Loc.Lang}" };
        void Part(string title, IEnumerable<(string Where, string English, string Shown)> texts)
        {
            var bad = texts.Where(t => t.English.Length > 0 && (Left(t.Shown) || t.Shown == t.English && latin.IsMatch(t.English))).GroupBy(t => t.English).ToList();
            o.Add($"== {title}: {bad.Count} with English left");
            foreach (var g in bad) o.Add($"  [{g.First().Where}{(g.Count() > 1 ? $" +{g.Count() - 1}" : "")}] {g.Key.Replace("\n", "\\n")}  =>  {(g.First().Shown == g.Key ? (Loc.GameName(g.Key) != null ? "(game: same)" : "(same)") : g.First().Shown.Replace("\n", "\\n"))}");
        }
        var real = cats.Where(c => c.Section != Catalog.AllSection).ToList();
        var entries = real.SelectMany(c => c.Entries.Select(e => (Cat: c, E: e))).ToList();
        Part("sections and groups", real.SelectMany(c => new[] { ("section", c.Section, Title(c.Section)), ("group", c.Group ?? "", Loc.Name(c.Group ?? "")) }));
        Part("category names", cats.Select(c => ("category", c.Name, c.Shown)));
        Part("category descriptions", cats.Select(c => (c.Name, c.Description, Tr(c.Description))));
        Part("item names", entries.Select(x => (x.Cat.Name, x.E.InGame ?? x.E.Name, x.E.Shown)));
        Part("item details", entries.Select(x => (x.Cat.Name, x.E.Detail, Loc.Name(x.E.Detail))));
        Part("part names", entries.SelectMany(x => (x.E.PartNames ?? new()).Values.Select(n => (x.Cat.Name, n, Loc.Name(n)))));

        // the pieces the names, details and parts are made of that nothing translates, the most used first
        var pieces = new Dictionary<string, (int N, string Where)>();
        foreach (var (kind, text) in entries.SelectMany(x => new[] { ("name " + x.Cat.Name, x.E.InGame ?? x.E.Name), ("detail " + x.Cat.Name, x.E.Detail) }.Concat((x.E.PartNames ?? new()).Values.Select(n => ("part " + x.Cat.Name, n)))))
        {
            Loc.Missing = new();
            Loc.Name(text);
            foreach (var m in Loc.Missing.Where(m => latin.IsMatch(m))) pieces[m] = pieces.TryGetValue(m, out var was) ? (was.N + 1, was.Where) : (1, kind);
        }
        Loc.Missing = null;
        o.Add($"== pieces: {pieces.Count}");
        foreach (var (k, v) in pieces.OrderByDescending(p => p.Value.N).ThenBy(p => p.Key)) o.Add($"  {v.N}\t{v.Where}\t{k}");

        var seen = new HashSet<string>();
        void Say(string where, string text) { if (Left(text) && seen.Add(text)) o.Add($"  [{where}] {text.Replace("\r", "").Replace("\n", "\\n")}"); }
        void Items(string where, ToolStripItemCollection items)
        {
            foreach (ToolStripItem i in items)
            {
                Say(where + " menu", i.Text ?? ""); Say(where + " menu tip", i.ToolTipText ?? "");
                if (i is ToolStripDropDownItem d) Items(where, d.DropDownItems);
            }
        }
        void Look(string where, Control c)
        {
            if (c is not (TextBox or ListView or TreeView)) Say(where, c.Text);
            if (c is TextBox t) Say(where + " hint", t.PlaceholderText);
            Say(where + " name", c.AccessibleName ?? "");
            if (c is ListView l) foreach (ColumnHeader h in l.Columns) Say(where + " column", h.Text);
            if (c is ComboBox b) foreach (var i in b.Items) Say(where + " choice", b.GetItemText(i) ?? "");
            if (c is ToolStrip s) Items(where, s.Items);
            if (c.ContextMenuStrip is { } m) Items(where + " right-click", m.Items);
            foreach (Control k in c.Controls) Look(where, k);
        }
        void Settle(int ms) { var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(15); } }
        // a window may be modal: looked at and closed from a timer
        void Window(string name, Action open)
        {
            o.Add($"-- {name}");
            using var t = new System.Windows.Forms.Timer { Interval = 1200 };
            int forms = 0;
            t.Tick += (_, _) =>
            {
                foreach (var f in Application.OpenForms.Cast<Form>().Where(f => f != this && f.Visible).Reverse().ToList()) { forms++; Look(name, f); f.Close(); }
            };
            t.Start();
            try { open(); Settle(1500); } catch (Exception ex) { o.Add("  ERROR " + ex.Message); }
            t.Stop();
            Look("main: " + name, this);
            o.Add($"  ({forms} windows looked at)");
        }
        o.Add("== windows");
        Vortex.TestManages = false;
        if (settings.LookDocked && !dockPanel.Visible) OpenDock(true);
        void Pick(string id)
        {
            var e = cats.SelectMany(c => c.Entries).First(x => x.Id == id);
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag is Category c && c.Name == e.Category) SelectNode(n);
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (li.Tag == e) li.Selected = true;
            ShowInspector();
        }
        Window("a category", () => DevShow("Bosses", null));
        Window("an enemy (hit area)", () => Pick("boss:guardian (en06)"));
        Window("a plant", () => Pick(cats.First(c => c.Name == Catalog.PlantsAll).Entries[0].Id));
        foreach (var w in new[] { "map", "settings", "raids", "mods", "save", "savemap", "xrayintro" }) Window(w, () => DevShow(w, null));
        Window("quick jump", () => DevShow("Bosses", "jump:"));
        Window("tour", () => { using var tour = new Tutorial(Font) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false }; tour.Show(); Settle(1400); });
        o.Add($"== Tr texts without a translation met while running: {Loc.MissingUi?.Count}");
        foreach (var k in (Loc.MissingUi?.Keys ?? new List<string>()).Where(k => latin.IsMatch(k)).Order()) o.Add("  " + k.Replace("\n", "\\n"));
        File.WriteAllLines(logPath, o);
    }
#endif

    /// <summary>Dev (--uicheck): the main window with a category, then with an item (look editor), a search, then the mod
    /// manager and the tour - each through UiCheck. Changes nothing (no picks, no save). Last line "ALL PASSED" or the count.</summary>
#if DEVTOOLS
    internal void RunUiCheck(string logPath, bool dark)
    {
        var found = new List<string>();
        int shot = 0;
        void Look(Control root, string where)
        {
            // let the layout settle (the docked look editor sizes itself a moment after a pick)
            for (int i = 0; i < 25; i++) { Application.DoEvents(); Thread.Sleep(20); }
            var now = UiCheck.Inspect(root, where);
            found.AddRange(now);
            if (now.Count == 0) return;
            // a picture of a window with findings, next to the log (to tell a real fault from a false alarm)
            using var bmp = new Bitmap(root.Width, root.Height);
            root.DrawToBitmap(bmp, new Rectangle(Point.Empty, root.Size));
            bmp.Save(Path.ChangeExtension(logPath, null) + $"-{++shot}.png");
        }
        try
        {
            if (settings.Dark != dark) { settings.Dark = dark; ApplyTheme(); } // in memory only: the check exits without saving settings
            if (!UiCheck.SelfCheck()) found.Add("the checker missed a planted fault (self-check)");
            // the look panel is checked too, also when the user (whose settings QA copies) has it closed
            if (settings.LookDocked && !dockPanel.Visible) OpenDock(true);
            var bosses = cats.First(c => c.Name == "Bosses");
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == bosses) SelectNode(n);
            Look(this, "main, a category");
            var guardian = cats.SelectMany(c => c.Entries).First(e => e.Id == "boss:guardian (en06)");
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (li.Tag == guardian) li.Selected = true;
            ShowInspector();
            Look(this, "main, an item");
            search.Text = "berry";
            Look(this, "main, a search");
            search.Text = "";
            Vortex.TestManages = false; // the real Vortex isn't read
            using (var mm = Ui.Dialog(new ModManager(game!, Font, _ => { }, new Settings())))
            {
                mm.StartPosition = FormStartPosition.Manual; mm.Location = new Point(-4000, -4000); mm.ShowInTaskbar = false;
                mm.Show();
                for (int i = 0; i < 50; i++) { Application.DoEvents(); Thread.Sleep(20); }
                Look(mm, "mod manager");
                mm.Close();
            }
            using (var tour = new Tutorial(Font) { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, -4000), ShowInTaskbar = false })
            {
                tour.Show();
                Look(tour, "tour");
                tour.Close();
            }
        }
        catch (Exception ex) { found.Add("ERROR " + ex.Message); }
        var lines = new List<string> { $"display scale {Ui.F * 100:F0} %, {(Ui.Dark ? "dark" : "light")} mode, {UiCheck.Seen} controls checked" };
        lines.AddRange(found.Distinct().Select(f => "  " + f));
        lines.Add(found.Count == 0 ? "ALL PASSED" : $"{found.Distinct().Count()} FOUND");
        File.WriteAllLines(logPath, lines);
    }
#endif

#if DEVTOOLS
    /// <summary>The 3D preview shows a look change by itself: the picture after the change = the one after picking the item
    /// anew (user, 2026-12-26: a glow only showed after switching to another item and back).</summary>
    void PreviewFollowsTest(Action<bool, string> check)
    {
        void Pick(object tag)
        {
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (li.Tag == tag || tag is PartRow a && li.Tag is PartRow b && a == b) li.Selected = true;
            ShowInspector();
        }
        string Settled()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            do { Application.DoEvents(); Thread.Sleep(15); } while (inspector.View.DevBusy && clock.ElapsedMilliseconds < 20000);
            return inspector.View.DevBusy ? "still loading" : inspector.View.DevState;
        }
        string Pixels() { using var b = inspector.View.DevShot(); using var ms = new MemoryStream(); b.Save(ms, System.Drawing.Imaging.ImageFormat.Bmp); return Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(ms.ToArray())); }
        string[] names = { "Outline", "Fill", "Scanlines", "Bright", "Off" };
        void Run(string cat, string item, bool ticked, int from, int to, bool part = false)
        {
            string what = $"{item}{(part ? " (a part)" : "")}{(ticked ? "" : ", not selected")}: {names[from]} -> {names[to]}";
            project = Project.Fresh();
            var c = cats.First(k => k.Name == cat);
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == c) SelectNode(n);
            var e = c.Entries.FirstOrDefault(x => x.Name.StartsWith(item));
            if (e == null) { check(false, what + ": item not found"); return; }
            var st = project.StyleOf(e, c).Clone();
            (st.Glow, st.GlowFill, st.GlowScan, st.Brighten) = (from < 3, from == 1, from == 2, from == 3);
            project.Overrides[e.Id] = st;
            if (ticked) TickWithTwins(e, true);
            object row = e;
            expanded.Clear();
            if (part) { expanded.Add(e.Id); row = new PartRow(e, e.Models[0]); }
            FillList();
            var other = c.Entries.First(x => x != e && x.Group == null);
            Pick(row);
            string start = Settled(), startPix = Pixels();
            inspector.Editor.DevItemLook(to);
            string after = Settled(), afterPix = Pixels();
            Pick(other); Settled();
            Pick(row);
            string again = Settled(), againPix = Pixels();
            check(after == again && afterPix == againPix && afterPix != startPix, what + (after == again && afterPix == againPix && afterPix != startPix ? "" : $"\n         before: {start}\n         after:  {after}{(afterPix == startPix ? " (same picture as before)" : "")}\n         anew:   {again}{(afterPix == againPix ? "" : " (other picture)")}"));
        }
        var saved = project;
        try
        {
            foreach (var (cat, item) in new[] { ("Plants (all)", "Brain Fungus"), ("Bosses", "Guardian") })
                foreach (bool ticked in new[] { true, false })
                    foreach (var (from, to) in new[] { (4, 0), (0, 3) })
                        Run(cat, item, ticked, from, to);
            Run("Bosses", "Guardian", true, 4, 0, part: true);
            Run("Plants (all)", "Brain Fungus", true, 4, 0, part: true);
            // the other ways to give a look: pasted, to several, to the category, and a look that moves (its own redraws)
            void Same(string what, Action pick, Action change)
            {
                pick(); string start = Settled(), startPix = Pixels();
                change(); string after = Settled(), afterPix = Pixels();
                list.SelectedItems.Clear(); ShowInspector(); Settled();
                pick(); string again = Settled(), againPix = Pixels();
                bool moves = inspector.Editor.Value.Moves;
                bool ok = after == again && after != start && (moves || afterPix == againPix && afterPix != startPix);
                check(ok, what + (ok ? "" : $"\n         before: {start}\n         after:  {after}\n         anew:   {again}"));
            }
            var plants = cats.First(k => k.Name == "Plants (all)");
            var fungus = plants.Entries.First(x => x.Name.StartsWith("Brain Fungus"));
            var second = plants.Entries.First(x => x != fungus && x.Group == null && x.Models.Count > 0);
            void Fresh(bool glow, Action<Style>? set = null)
            {
                project = Project.Fresh();
                foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == plants) SelectNode(n);
                foreach (var x in new[] { fungus, second })
                {
                    var st = new Style { Glow = glow, Beam = false, Brighten = false, Icon = "" };
                    set?.Invoke(st);
                    project.Overrides[x.Id] = st;
                    TickWithTwins(x, true);
                }
                FillList();
            }
            Fresh(false);
            Same("a pasted glow", () => Pick(fungus), () =>
            {
                copiedLook = new Style { Glow = true, Beam = false, Icon = "" }; copiedFrom = "test";
                PasteLook();
                check(inspector.Editor.Value.Glow, "a pasted glow: the settings show it too");
            });
            Fresh(true, st => st.GlowFill = true);
            Same("back to the category's look", () => Pick(fungus), () => { ResetColours(); ShowInspector(); });
            void PickBoth() { list.SelectedItems.Clear(); foreach (ListViewItem li in list.Items) if (li.Tag == fungus || li.Tag == second) li.Selected = true; ShowInspector(); }
            Fresh(false);
            Same("several items", PickBoth, () => inspector.Editor.DevItemLook(0));
            Fresh(false, st => { st.Beam = true; st.BeamFx.Rainbow = true; });
            Same("a look that moves", () => Pick(fungus), () => inspector.Editor.DevItemLook(0));
            // user, 2026-12-26: search "fungus", open Brain Fungus Soup, tick its Brain Fungus - the preview stayed. The row
            // is the recipe's ingredient, not the item the panel shows
            project = Project.Fresh();
            search.Text = "fungus"; FillList();
            var soup = list.Items.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().First(x => x.Id.StartsWith("recipe:") && x.Name.Contains("Brain Fungus Soup"));
            expanded.Clear();
            ToggleRows(soup); // opens it and picks its row, as the click does
            ListViewItem Row(object tag) => list.Items.Cast<ListViewItem>().First(li => li.Tag == tag);
            var ing = soup.Group!.First(g => g.Name.Contains("Brain Fungus"));
            var twin = Leaves(ing).First();
            foreach (var (picked, what) in new[] { (soup, "the soup picked"), (ing, "its Brain Fungus picked"), (twin, "the plain Brain Fungus row picked") })
                foreach (bool on in new[] { true, false })
                {
                    Pick(picked); string start = Settled();
                    Row(ing).Checked = on;
                    string after = Settled(), afterPix = Pixels();
                    list.SelectedItems.Clear(); ShowInspector(); Settled();
                    Pick(picked); string again = Settled(), againPix = Pixels();
                    bool ok = Leaves(ing).All(x => IsTicked(x) == on) && after == again && after != start && afterPix == againPix;
                    check(ok, $"recipe opened, {what}: ingredient {(on ? "ticked" : "unticked")}" + (ok ? "" : $"\n         before: {start}\n         after:  {after}\n         anew:   {again}"));
                }
            // the other way round, and every shown row at once (the header's box)
            Pick(ing); Settled();
            Row(twin).Checked = true;
            check(Settled().Contains("ticked True"), "an ingredient shown: its plain row ticked");
            TickShown(false);
            check(Settled().Contains("ticked False"), "header box: all shown rows unticked");
            search.Text = ""; expanded.Clear();
            project = Project.Fresh(); FillList();
            Same("the category", () => { list.SelectedItems.Clear(); ShowInspector(); }, () => inspector.Editor.DevItemLook(inspector.Editor.Value.Glow && !inspector.Editor.Value.GlowFill ? 1 : 0));
        }
        finally { project = saved; expanded.Clear(); FillList(); }
    }
#endif

    internal void RunUiTest(string logPath)
    {
        var log = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { log.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        Entry E(string id) => cats.SelectMany(c => c.Entries).First(e => e.Id == id);
        void Pick(params object[] tags)
        {
            list.SelectedItems.Clear();
            foreach (ListViewItem li in list.Items) if (tags.Contains(li.Tag)) li.Selected = true;
            ShowInspector();
        }
        Style Edited(string colour) { var st = inspector.Editor.Value; st.GlowColor = colour; inspector.Editor.Value = st; return st; }
        try
        {
            project = Project.Fresh();
            Save();
#if DEVTOOLS
            log.Add("3D preview follows a look change");
            PreviewFollowsTest(Check);
#endif
            project = Project.Fresh(); Save();
            {
                // several rows picked: a part with its own look gets the change too, and a picked part row counts
                // (the irradiated Sugar Bombs box kept its look through a several-items change - user 2026-12-07)
                log.Add("several items, a part with its own look");
                var food = cats.First(c => c.Name == "Aid & food");
                foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == food) SelectNode(n);
                var sbBox = food.Entries.First(e => e.Name == "Sugar Bombs");
                var other = food.Entries.First(e => e != sbBox && e.Group == null && e.Models.Count == 1);
                string dirty = sbBox.Models.First(m => m.EndsWith("sugarbombcereal.nif"));
                var dirtyLook = project.StyleOf(sbBox, food).Clone(); dirtyLook.GlowColor = "#0000FF"; dirtyLook.BeamLength = 123;
                project.PartLooks[sbBox.Id] = new() { [dirty] = dirtyLook };
                Pick(sbBox, other);
                Edited("#111111"); LookEdited();
                var sbPart = project.PartLooks[sbBox.Id][dirty];
                Check(sbPart.GlowColor == "#111111" && sbPart.BeamLength == 123, "the change reaches the part's own look, its other settings stay");
                Check(project.PartLooks.Values.Count(l => l.GetValueOrDefault(dirty)?.GlowColor == "#111111") == 2, "and the same item in Pre-war food");
                expanded.Add(sbBox.Id); FillList();
                Pick(new PartRow(sbBox, dirty), other);
                Check(inspItems.Contains(sbBox) && inspItems.Contains(other), "a part row picked with another row: its item joins");
                Edited("#222222"); LookEdited();
                Check(project.PartLooks[sbBox.Id][dirty].GlowColor == "#222222" && project.Overrides[other.Id].GlowColor == "#222222", "the change reaches the picked part");
                Pick(sbBox); Edited("#333333"); LookEdited();
                Check(project.PartLooks[sbBox.Id][dirty].GlowColor == "#222222", "one item edited alone: its part keeps its own look");
                expanded.Clear();
                project = Project.Fresh(); Save();
            }
            log.Add("raid helpers: red looks");
            RaidLookHelpersTest(Check);
            var bosses = cats.First(c => c.Name == "Bosses");
            var guardian = E("boss:guardian (en06)");
            string baseModel = guardian.Models.First(m => m.EndsWith("guardianbotbase.nif"));
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == bosses) SelectNode(n);

            log.Add("category");
            Check(inspCat == bosses, "nothing picked: the panel shows the category");
            Edited("#123456"); LookEdited();
            Check(project.CategoryStyles.GetValueOrDefault("Bosses")?.GlowColor == "#123456", "category look stored");

            log.Add("undo / filters");
            lastUndoPoint = DateTime.MinValue;
            TickWithTwins(guardian, true); Save(); RefreshCategoryCounts(); FillList();
            Check(IsTicked(guardian), "ticked");
            filterChips.Selected = 1; FillList();
            Check(list.Items.Cast<ListViewItem>().Count(li => li.Tag is Entry) == 1, "Selected chip: only the ticked one shown");
            filterChips.Selected = 0;
            UndoRedo(true);
            Check(!IsTicked(guardian) && project.CategoryStyles.GetValueOrDefault("Bosses")?.GlowColor == "#123456", "undo: tick gone, look kept");
            UndoRedo(false);
            Check(IsTicked(guardian), "redo: ticked again");
            TickWithTwins(guardian, false); Save(); FillList();

            log.Add("one item");
            Pick(guardian);
            Check(inspItems.SequenceEqual(new[] { guardian }) && inspCat == null, "item picked: the panel shows it");
            TickSwitched(true);
            Check(project.Selected.Contains(guardian.Id) && !project.OffParts.ContainsKey(guardian.Id), "panel box checks it (all parts)");
            OwnSwitched(true);
            Check(project.Overrides.GetValueOrDefault(guardian.Id)?.GlowColor == "#123456", "own look starts as the category's");
            Edited("#654321"); LookEdited();
            Check(project.Overrides[guardian.Id].GlowColor == "#654321" && project.CategoryStyles["Bosses"].GlowColor == "#123456", "own look edited, category untouched");
            OwnSwitched(false);
            Check(!project.Overrides.ContainsKey(guardian.Id), "same as the category: own look removed");

            log.Add("parts");
            ToggleRows(guardian);
            var partRows = list.Items.Cast<ListViewItem>().Where(li => li.Tag is PartRow pr && pr.Entry == guardian).ToList();
            Check(partRows.Count == guardian.Models.Count, $"opened: {partRows.Count} part rows");
            var basePart = new PartRow(guardian, baseModel);
            Pick(basePart);
            Check(inspPart == basePart, "part picked: the panel shows it");
            TickSwitched(false);
            Check(project.OffParts.GetValueOrDefault(guardian.Id)?.Contains(baseModel) == true && IsTicked(guardian) && IsPartial(guardian), "part left out: item partly checked");
            OwnSwitched(true);
            Edited("#00FF00"); LookEdited();
            Check(project.PartLooks.GetValueOrDefault(guardian.Id)?.GetValueOrDefault(baseModel)?.GlowColor == "#00FF00", "part's own look stored");
            Check(PartsBadge(guardian)?.Contains("◆1") == true, $"badge shows the own look: {PartsBadge(guardian)}");
            foreach (var m in guardian.Models) SetPartOn(new PartRow(guardian, m), false);
            Check(!IsTicked(guardian) && !project.OffParts.ContainsKey(guardian.Id), "every part out: item unchecked, part choice cleared");
            SetPartOn(basePart, true);
            Check(IsTicked(guardian) && project.OffParts.GetValueOrDefault(guardian.Id)?.Count == guardian.Models.Count - 1, "one part in on an unchecked item: item checked with just that part");
            FillList(keepScroll: true);
            Check(list.SelectedItems.Count == 1 && Equals(list.SelectedItems[0].Tag, basePart), "the picked row stays picked through a refresh");
            Check(list.Items.Cast<ListViewItem>().Any(li => Equals(li.Tag, basePart) && li.Checked) &&
                  list.Items.Cast<ListViewItem>().Count(li => li.Tag is PartRow p && p.Entry == guardian && li.Checked) == 1, "part boxes match");
            OwnSwitched(false);
            Check(!project.PartLooks.ContainsKey(guardian.Id), "part back to the item's look");

            log.Add("body / armour groups");
            var split = cats.SelectMany(c => c.Entries).Where(e => e.Gear != null).ToList();
            Check(split.Select(e => e.Name).Order().SequenceEqual(new[] { "Attack Dog", "Deathclaw", "Feral Ghoul", "Super Mutant" }), $"split: {string.Join(", ", split.Select(e => $"{e.Name} {e.Models.Count - e.Gear!.Count}+{e.Gear.Count}"))}");
            if (split.FirstOrDefault(e => e.Name == "Super Mutant") is Entry mutant)
            {
                var (body, gear) = (new GroupRow(mutant, false), new GroupRow(mutant, true));
                bool BodyOnly() => IsTicked(mutant) && GroupState(body) == CheckState.Checked && GroupState(gear) == CheckState.Unchecked;
                SelectNode(roots.SelectMany(CatNodes).First(n => n.Tag is Category mc && mc.Name == mutant.Category));
                project.Selected.Remove(mutant.Id); project.OffParts.Remove(mutant.Id);
                FillList();
                ListViewItem Row(object tag) => list.Items.Cast<ListViewItem>().First(li => Equals(li.Tag, tag));
                Row(mutant).Checked = true;
                Check(BodyOnly() && !IsPartial(mutant) && MixedBox(mutant), "box: only the body, counted as a whole tick, mixed box");
                if (!expanded.Contains(mutant.Id)) ToggleRows(mutant);
                Check(GroupOpen(body) && !GroupOpen(gear) && list.Items.Cast<ListViewItem>().Count(li => li.Tag is PartRow) == GroupParts(body).Count, "opened: body parts shown, armour closed");
                Pick(mutant); TickSwitched(false);
                Check(!IsTicked(mutant), "panel box unticks it");
                TickSwitched(true);
                Check(BodyOnly(), "panel box ticks the body only");
                FillList(); Row(gear).Checked = true;
                Check(IsTicked(mutant) && !project.OffParts.ContainsKey(mutant.Id) && !MixedBox(mutant), "armour box: everything on");
                Row(body).Checked = false;
                Check(IsPartial(mutant) && GroupState(gear) == CheckState.Checked, "body box off: armour only, partly ticked");
                Row(gear).Checked = false;
                Check(!IsTicked(mutant) && !project.OffParts.ContainsKey(mutant.Id), "both boxes off: unticked");
                Row(gear).Checked = true;
                Check(IsTicked(mutant) && GroupState(body) == CheckState.Unchecked, "armour box on an unticked item: armour only");
                SetTicked(mutant, false); project.OffParts.Remove(mutant.Id);
                TickShown(true);
                Check(BodyOnly() && HeaderTick() == CheckState.Checked, "header box: body only, and it reads as all ticked");
                project.OffParts.Remove(mutant.Id); // a setup from before the split: everything on
                TickTwins(cats.SelectMany(c => c.Entries).ToList()); TickWithTwins(mutant, true);
                Check(!project.OffParts.ContainsKey(mutant.Id), "an older setup keeps its armour");
                TickShown(false);
                expanded.Clear();
                // the Lost wear a ghoul outfit
                var ghoul = split.First(e => e.Name == "Feral Ghoul");
                if (twins.GetValueOrDefault(ghoul.Id, new()).FirstOrDefault(e => e.Category == Enemies.Lost) is Entry lost)
                {
                    var suit = lost.Models.First(ghoul.Models.Contains);
                    foreach (var x in new[] { ghoul, lost }) { project.Selected.Remove(x.Id); project.OffParts.Remove(x.Id); }
                    TickWithTwins(ghoul, true); SyncParts(ghoul);
                    Check(IsTicked(ghoul) && !IsTicked(lost), "ghoul body: the Lost stay unticked");
                    TickWithTwins(ghoul, false); SyncParts(ghoul); project.OffParts.Remove(ghoul.Id);
                    project.Selected.Add(lost.Id);
                    TickWithTwins(ghoul, true); SyncParts(ghoul);
                    Check(PartLit(lost, suit) && PartLit(ghoul, suit) && lost.Models.All(m => PartLit(lost, m)) && ghoul.Gear!.Count(m => PartLit(ghoul, m)) == 1, "Lost ticked first: they keep the shared suit");
                    foreach (var x in new[] { ghoul, lost }) { project.Selected.Remove(x.Id); project.OffParts.Remove(x.Id); }
                }
                SelectNode(roots.SelectMany(CatNodes).First(n => n.Tag is Category bc && bc.Name == "Bosses"));
                FillList();
            }

            log.Add("shared parts");
            var sentry = E("enemy:robots:sentry bot");
            var robobrain = E("enemy:robots:robobrain");
            string arm = guardian.Models.First(m => m.EndsWith("armleftsentrybot.nif"));
            Check(!twins[guardian.Id].Contains(sentry), "EN06 and Sentry Bot don't tick each other as a whole");
            SetPartOn(new PartRow(guardian, arm), true);
            Check(PartLit(sentry, arm) && PartLit(robobrain, arm) && IsPartial(sentry) && IsPartial(robobrain), "shared part selected under EN06: selected in the other robots, only that part");
            SetPartOn(new PartRow(sentry, arm), false);
            Check(!PartLit(guardian, arm) && !IsTicked(sentry) && !IsTicked(robobrain) && IsTicked(guardian), "shared part unselected under Sentry Bot: gone everywhere, EN06 keeps its other part");
            TickWithTwins(sentry, true); SyncParts(sentry);
            Check(PartLit(guardian, arm) && guardian.Models.Where(m => m.Contains(@"\robot\parts\")).All(m => PartLit(guardian, m)), "whole Sentry Bot selected: EN06's shared parts follow");
            TickWithTwins(sentry, false); SyncParts(sentry);
            Check(!PartLit(guardian, arm) && IsTicked(guardian) && !IsTicked(robobrain), "whole Sentry Bot unselected: they go again");

            log.Add("twins part by part, recipe ingredient parts");
            var bombs = cats.SelectMany(c => c.Entries).Where(e => e.Name == "Sugar Bombs" && e.Group == null && e.Models.Count == 2).ToList();
            var brain = cats.SelectMany(c => c.Entries).FirstOrDefault(e => e.Name == "Brain Bombs" && e.Group != null);
            if (bombs.Count == 2 && brain != null)
            {
                string clean = bombs[0].Models.First(m => m.Contains("clean")), dirty = bombs[0].Models.First(m => m != clean);
                var ing = brain.Group!.First(g => g.Name == "Sugar Bombs");
                Check(ing.Only!.Contains(dirty) && !ing.Only.Contains(clean), "Brain Bombs needs the dirty Sugar Bombs, not the clean box");
                TickWithTwins(brain, true);
                Check(bombs.All(b => PartLit(b, dirty) && !PartLit(b, clean)) && IsTicked(ing) && Full(ing), "recipe ticked: only the dirty box, in both categories");
                Check(IngredientPart(new[] { ing }, bombs[0]) == dirty, "ingredient preview opens on the dirty box");
                SetPartOn(new PartRow(bombs[1], clean), true);
                Check(bombs.All(b => PartLit(b, clean)), "clean part ticked in one category: ticked in the other");
                SetPartOn(new PartRow(bombs[0], clean), false);
                Check(bombs.All(b => !PartLit(b, clean) && PartLit(b, dirty)), "and unticked in both");
                project.Overrides[bombs[0].Id] = new Style { GlowColor = "#13579B" };
                MirrorLooks(new[] { bombs[0] });
                Check(project.Overrides.GetValueOrDefault(bombs[1].Id)?.GlowColor == "#13579B", "own look reaches the same item in the other category");
                TickWithTwins(brain, false);
                Check(bombs.All(b => !IsTicked(b)) && !IsTicked(ing), "recipe unticked: Sugar Bombs gone in both");
                foreach (var b in bombs) project.Overrides.Remove(b.Id);
            }
            else Check(false, $"Sugar Bombs twins / Brain Bombs not found ({bombs.Count})");

            // every shared model, every category: ticked / unticked anywhere (item box or part box) = the same everywhere.
            // Not: foliage (hide, not glow), All outfits look-alikes (one model, many outfits), robot linked parts
            log.Add("the same item in every category");
            {
                var keepSel = project.Selected.ToList(); var keepOff = project.OffParts.ToDictionary(kv => kv.Key, kv => kv.Value);
                var miss = new Dictionary<string, List<string>>();
                static bool Outfit(Entry x) => x.Id.StartsWith("outfit:") || x.Id.StartsWith("outfitworn:");
                string Why(Entry a, Entry b) =>
                    a.NoLink && !Outfit(a) || b.NoLink && !Outfit(b) ? $"not linked ({(a.NoLink ? a.Category : b.Category)})"
                    : (Outfit(a) || Outfit(b)) && !(a.Models.Count == b.Models.Count && a.Models.All(b.Models.Contains)) ? "outfit look-alikes"
                    : a.LinkParts && b.LinkParts ? "linked parts (robots)" : "OTHER";
                void Note(string how, Entry a, Entry b, string m)
                {
                    var k = how + " | " + Why(a, b);
                    if (!miss.TryGetValue(k, out var l)) miss[k] = l = new();
                    l.Add($"{a.Name} [{a.Category}] -> {b.Name} [{b.Category}] {Path.GetFileName(m)}");
                }
                void Reset() { project.Selected.Clear(); project.OffParts.Clear(); }
                void Expect(string how, Entry a, string m, bool lit)
                {
                    foreach (var o in entriesByModel.GetValueOrDefault(m) ?? new())
                        if (o != a && o.Group == null && PartLit(o, m) != lit) Note(how, a, o, m);
                }
                var shared = cats.SelectMany(c => c.Entries).Where(e => e.Group == null && e.Models.Any(m => entriesByModel[m].Count(o => o.Group == null) > 1)).Distinct().ToList();
                foreach (var e in shared)
                {
                    // the item's box
                    Reset(); SetTicked(e, true); SyncParts(e);
                    foreach (var m in e.Models) Expect("item ticked", e, m, PartLit(e, m)); // (armour over a body stays out)
                    SetTicked(e, false); SyncParts(e);
                    foreach (var m in e.Models) Expect("item unticked", e, m, false);
                    if (e.Models.Count < 2) continue;
                    foreach (var m in e.Models.Where(m => entriesByModel[m].Count(o => o.Group == null) > 1))
                    {
                        // a part's box, item unticked / ticked
                        Reset(); SetPartOn(new PartRow(e, m), true); Expect("part ticked", e, m, true);
                        SetPartOn(new PartRow(e, m), false); Expect("part unticked", e, m, false);
                        Reset(); SetTicked(e, true); SyncParts(e); SetPartOn(new PartRow(e, m), false); Expect("part left out of ticked item", e, m, false);
                    }
                }
                Reset(); foreach (var id in keepSel) project.Selected.Add(id); foreach (var kv in keepOff) project.OffParts[kv.Key] = kv.Value;
                log.Add($"  {shared.Count} entries share a model");
                foreach (var kv in miss.OrderBy(kv => kv.Key))
                {
                    log.Add($"  apart {kv.Key}: {kv.Value.Count}");
                    if (kv.Key.EndsWith("OTHER")) foreach (var s in kv.Value.Distinct().Take(12)) log.Add("       " + s);
                }
                Check(!miss.Keys.Any(k => k.EndsWith("OTHER")), "ticked / unticked in one category (item or part): the same in all");
                var toaster = cats.Where(c => c.Name.StartsWith("Junk: ")).SelectMany(c => c.Entries).Where(e => e.Name == "Toaster").ToList();
                if (toaster.Count > 1)
                {
                    project.Overrides[toaster[0].Id] = new Style { GlowColor = "#13579B" };
                    MirrorLooks(new[] { toaster[0] });
                    Check(!project.Overrides.ContainsKey(toaster[1].Id), "junk under another component keeps its own look");
                    project.Overrides.Remove(toaster[0].Id);
                }
            }

            log.Add("quick looks");
            Pick(guardian);
            OwnSwitched(true);
            var tw = inspector.Editor.Value; tw.Beam = true; tw.BeamFx.HideAfter = 30; tw.GlowFx.Walls = false; inspector.Editor.Value = tw; LookEdited();
            var ql = project.Overrides[guardian.Id];
            Check(ql.Beam && ql.BeamFx.HideAfter == 30 && ql.GlowFx.HideAfter == 0 && !ql.GlowFx.Walls && ql.BeamFx.Walls, "section settings stored apart");
            var json = System.Text.Json.JsonSerializer.Serialize(ql);
            var readBack = System.Text.Json.JsonSerializer.Deserialize<Style>(json)!;
            Check(readBack.BeamFx.HideAfter == 30 && !readBack.GlowFx.Walls && !json.Contains("\"ThroughWalls\""), "section settings saved and read back");
            var old = System.Text.Json.JsonSerializer.Deserialize<Style>("{\"ThroughWalls\":false,\"HideAfter\":60,\"Pulse\":true,\"BeamFlow\":true}")!;
            Check(!old.AllFx.Any(x => x.Walls) && old.AllFx.All(x => x.HideAfter == 60) && old.GlowFx.Pulse && old.BeamFx.Flow, "older saved look spread over the sections");
            inspector.Editor.TestPreset(2);
            var pl = inspector.Editor.Value;
            Check(pl.Glow && pl.Beam && pl.Label && pl.Icon.Length == 0, "preset Glow + beam + name");
            inspector.Editor.TestPreset(0);
            pl = inspector.Editor.Value;
            Check(pl.Glow && !pl.Beam && !pl.Label, "preset Glow only");
            OwnSwitched(false);

            log.Add("several items, copy / paste");
            var behemoth = E(bosses.Entries.First(e => e.Name.StartsWith("Behemoth")).Id);
            var bigfoot = bosses.Entries.First(e => e.Name == "Bigfoot");
            var jersey = bosses.Entries.First(e => e.Name == "Jersey Devil");
            Pick(behemoth, bigfoot);
            Check(inspItems.Count == 2, "two items picked");
            OwnSwitched(true);
            Edited("#ABCDEF"); LookEdited();
            Check(project.Overrides.GetValueOrDefault(behemoth.Id)?.GlowColor == "#ABCDEF" && project.Overrides.GetValueOrDefault(bigfoot.Id)?.GlowColor == "#ABCDEF", "edit goes to both");
            Pick(behemoth); CopyLook();
            Pick(jersey); PasteLook();
            Check(project.Overrides.GetValueOrDefault(jersey.Id)?.GlowColor == "#ABCDEF", "paste gives the copied look");
            TickSwitched(true);
            Check(project.Selected.Contains(jersey.Id), "panel box on a pasted item");

            log.Add("tour");
            using (var tour = new Tutorial(Font))
            {
                tour.Show(this);
                using var bmp = new Bitmap(tour.Width, tour.Height);
                tour.DrawToBitmap(bmp, new Rectangle(Point.Empty, tour.Size));
                bmp.Save(Path.Combine(Path.GetDirectoryName(logPath)!, "tour1.png"));
                tour.Close();
            }
            Check(Tutorial.Steps.All(st => typeof(Tutorial).Assembly.GetManifestResourceStream("ItemFinder.Tutorial." + st.Picture) != null), "every tour picture is built in");

            log.Add("presets");
            using (var pp = new PresetPicker(PresetTiles(), Font))
            {
                pp.Show(this);
                using var bmp = new Bitmap(pp.Width, pp.Height);
                pp.DrawToBitmap(bmp, new Rectangle(Point.Empty, pp.Size));
                bmp.Save(Path.Combine(Path.GetDirectoryName(logPath)!, "presets.png"));
                pp.Close();
            }
            Check(PresetTiles().Count == 8, $"8 presets offered ({PresetTiles().Count})");
            project = Project.Fresh();
            ApplyPresets(new() { "bobbleheads", "enemies", "xp", "legendary" });
            var bobbles = cats.First(c => c.Name == Catalog.Bobbleheads);
            Check(bobbles.Entries.All(IsTicked), "bobbleheads all checked");
            Check(project.CategoryStyles.GetValueOrDefault(Catalog.Bobbleheads) is { Glow: true, Beam: true, Icon: "model:bobblehead" }, "bobbleheads: glow, beam, 3D bobblehead");
            Check(project.CategoryStyles.GetValueOrDefault("Robots") is { Beam: false, Glow: true, GlowFill: false, AllWalls: true, Icon: "" }, "enemies: outline, no beams");
            var everyday = cats.SelectMany(c => c.Entries).Where(e => e.Name.Contains("everyday clothes") && IsTicked(e)).ToList();
            Check(everyday.All(e => twins.GetValueOrDefault(e.Id, new()).Any(t => IsTicked(t) && !t.Name.Contains("everyday clothes"))),
                  $"everyday clothes only checked as twins ({everyday.Count})");
            Check(project.CategoryStyles.GetValueOrDefault(Enemies.Marked) is { Beam: true, GlowFill: false, Icon: "model:crown" }, "legendary: outline, beam + crown");
            Check(project.CategoryStyles.GetValueOrDefault(Catalog.XpRecipes) is { Icon: "model:ramen" } && project.RecipeLooks.Count > 0 &&
                  project.RecipeLooks.All(id => project.Overrides[id].Icon == "model:ramen"), $"XP buffs: ingredients checked with the ramen ({project.RecipeLooks.Count})");
            // Check all on XP recipes: the ingredients follow the XP recipes look (user 2026-11-16: they didn't)
            project = Project.Fresh();
            var xpCat = cats.First(c => c.Groups);
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == xpCat) SelectNode(n);
            TickShown(true);
            Check(project.RecipeLooks.Count > 0, $"XP recipes Check all: ingredients get the XP look ({project.RecipeLooks.Count})");
            list.SelectedItems.Clear(); ShowInspector();
            Edited("#654321"); LookEdited();
            Check(project.RecipeLooks.Count > 0 && project.RecipeLooks.All(id => project.Overrides[id].GlowColor == "#654321"), "XP recipes look edit reaches the ingredients");
            var recipeRow = list.Items.Cast<ListViewItem>().FirstOrDefault(li => li.Tag is Entry { Group: not null } r && HasRows(r));
            Check(recipeRow != null && recipeRow.SubItems[2].Text.Length > 0, "recipe row shows a look");
            if (recipeRow?.Tag is Entry rr)
            {
                // a recipe's look: copy works on its row, Same as goes back to the XP recipes look
                var leaves = Leaves(rr).ToList();
                Pick(rr); Edited("#00FF00"); LookEdited(); Pick(rr);
                Check(leaves.All(x => project.Overrides[x.Id].GlowColor == "#00FF00" && !project.RecipeLooks.Contains(x.Id)), "recipe edited: all its items get it as their own");
                copiedLook = null; CopyLook();
                Check(copiedLook?.GlowColor == "#00FF00", "copy look works on a recipe row");
                OwnSwitched(false);
                Check(leaves.All(x => project.RecipeLooks.Contains(x.Id) && project.Overrides[x.Id].GlowColor == "#654321"), "recipe Same as: back to the XP recipes look");
            }
            foreach (TreeNode sec in roots.ToList()) foreach (TreeNode n in CatNodes(sec)) if (n.Tag == bosses) SelectNode(n); // back for the next checks

            log.Add("build, import");
            Check(ModFiles("a,b").SequenceEqual(new[] { "ab.ba2", "ab - Textures.ba2" }), "name cleaned for the ini (no commas)");
            Check(Builder.MapFileName("a,b") == "ab - Map.ba2" && Builder.MapFileName("Bobbleheads - Map") == "Bobbleheads - Map.ba2" && Builder.MapFileName("X - Map.ba2") == "X - Map.ba2"
                  && Builder.MapStem(@"C:\d\Bobbleheads - Map.ba2") == "Bobbleheads", "map file names: cleaned, \" - Map\" not doubled");
            var named = new Project { ModName = "Glow" };
            Check(named.MapNameOrMod == "Glow" && Path.GetFileName(Builder.MapArchiveFor(@"C:\d\Glow.ba2", named)) == "Glow - Map.ba2", "a setup without a map name: the map takes the mod's name");
            named.MapName = "Bobbleheads";
            Check(Path.GetFileName(Builder.MapArchiveFor(@"C:\d\Glow.ba2", named)) == "Bobbleheads - Map.ba2", "the map's own name");
            var kept = Json.Clone(project);
            var temp = Path.Combine(Path.GetTempPath(), "espmaker-uitest.ba2");
            project = Project.Fresh();
            TickSwitchedFor(guardian);
            project.OffParts[guardian.Id] = new() { baseModel };
            project.Overrides[guardian.Id] = new Style { GlowColor = "#123456", GlowOpacity = 55, GlowFill = true, ThroughWalls = false, Beam = true, BeamColor = "#654321", BeamStrength = 40 };
            var built = Builder.Build(project, cats, game!, temp, _ => { });
            var back = Importer.Read(temp, cats);
            Check(back.Kind == Importer.Exact && back.Project.Selected.SetEquals(project.Selected) && back.Project.OffParts[guardian.Id].SetEquals(new[] { baseModel }), "a build imports back: selection and parts");
            Check(back.Project.Overrides[guardian.Id].GlowOpacity == 55 && back.Project.ModName == "espmaker-uitest", "imports back: look, name from the file");
            // a Pip-Boy map built on its own (no main .ba2 next to it): its own setup imports back (user report 2026-12-24)
            var mapOnly = Path.Combine(Path.GetTempPath(), "espmaker-maponly - Map.ba2");
            var onMap = Json.Clone(project);
            onMap.Selected.Clear();
            onMap.MapShown.Add(guardian.Id);
            Ba2Writer.WriteTextures(mapOnly, new List<TextureOut> { Importer.SetupTexture(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(onMap, Json.Options)) });
            var mapBack = Importer.Read(mapOnly, cats);
            Check(mapBack.Kind == Importer.Exact && mapBack.Project.MapShown.SetEquals(onMap.MapShown) && mapBack.Project.Selected.Count == 0
                  && mapBack.Project.Overrides[guardian.Id].GlowColor == "#123456" && mapBack.Project.MapName == "espmaker-maponly" && mapBack.Project.ModName == onMap.ModName, "a map built on its own imports back (its name the map's, the mod's kept)");
            File.Delete(mapOnly);
            // the same mod without its stored setup: an older build
            var arch = Ba2Archive.Open(temp);
            var plain = Path.Combine(Path.GetTempPath(), "espmaker-uitest-old.ba2");
            Ba2Writer.WriteGeneral(plain, arch.Entries.Where(e => e.Name != Importer.SetupPath).Select(e => (e.Name, arch.ReadFile(e))).ToList());
            var older = Importer.Read(plain, cats);
            var look = older.Project.Overrides.GetValueOrDefault(guardian.Id) ?? older.Project.CategoryStyles.GetValueOrDefault(bosses.Name);
            Check(older.Kind == Importer.OlderBuild && older.Project.Selected.Contains(guardian.Id) && older.Project.OffParts.GetValueOrDefault(guardian.Id)?.Contains(baseModel) == true, "older build: item selected, left-out part off");
            Check(look != null && look.GlowColor == "#123456" && look.GlowOpacity == 55 && look.GlowFill && !look.AllWalls && look.Beam && look.BeamColor == "#654321" && look.BeamStrength == 40, "older build: look read from its materials");
            Check(GameData.IsOwn(arch), "our archive is recognised");
            File.Delete(temp); File.Delete(plain);
            // scanlines: own texture + material, the copy's V offset animated, read back from an older build
            // standing still: no controller
            project.Overrides[guardian.Id] = new Style { GlowColor = "#123456", GlowOpacity = 55, GlowScan = true };
            Builder.Build(project, cats, game!, temp, _ => { });
            var still = Ba2Archive.Open(temp);
            Check(still.Entries.Where(e => e.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                .Any(e => System.Text.Encoding.ASCII.GetString(still.ReadFile(e)) is var s && s.Contains("_s.bgem") && !s.Contains("BSEffectShaderPropertyFloatController")), "scanlines standing still: no animation");
            File.Delete(temp);
            project.Overrides[guardian.Id] = new Style { GlowColor = "#123456", GlowOpacity = 55, GlowScan = true, GlowFx = new PartFx { Flow = true } };
            Builder.Build(project, cats, game!, temp, _ => { });
            var sa = Ba2Archive.Open(temp);
            bool scanNif = sa.Entries.Where(e => e.Name.EndsWith(".nif", StringComparison.OrdinalIgnoreCase))
                .Any(e => System.Text.Encoding.ASCII.GetString(sa.ReadFile(e)) is var s && s.Contains("_s.bgem") && s.Contains("BSEffectShaderPropertyFloatController"));
            var scanTex = Path.Combine(Path.GetTempPath(), "espmaker-uitest - Textures.ba2");
            bool HasScanTex(Ba2Archive x) => x.Entries.Any(e => e.Name.EndsWith("scanlines.dds", StringComparison.OrdinalIgnoreCase));
            Check(scanNif && (HasScanTex(sa) || File.Exists(scanTex) && HasScanTex(Ba2Archive.Open(scanTex))), "scanlines: material, texture and moving lines built");
            Ba2Writer.WriteGeneral(plain, sa.Entries.Where(e => e.Name != Importer.SetupPath).Select(e => (e.Name, sa.ReadFile(e))).ToList());
            var scanBack = Importer.Read(plain, cats);
            Check((scanBack.Project.Overrides.GetValueOrDefault(guardian.Id) ?? scanBack.Project.CategoryStyles.GetValueOrDefault(bosses.Name)) is { GlowScan: true }, "scanlines: read back from an older build");
            File.Delete(temp); File.Delete(plain);
            if (File.Exists(scanTex)) File.Delete(scanTex);

            log.Add("build & save dialog");
            // presses the dialog's main button; if that leaves it open (refused), its Cancel next
            (string Name, string MapName, bool Install, bool Vortex, bool Mod, bool Map)? Answer(string name, string? mapName = null, bool mapOnly = false)
            {
                project.ModName = name;
                project.MapName = mapName;
                var press = new System.Windows.Forms.Timer { Interval = 150 };
                bool pressed = false;
                press.Tick += (_, _) =>
                {
                    if (Application.OpenForms.Cast<Form>().LastOrDefault() is not Form f || f == this) return;
                    if (pressed) { press.Stop(); ((Button)f.CancelButton!).PerformClick(); return; }
                    pressed = true;
                    ((Button)f.AcceptButton!).PerformClick();
                };
                press.Start();
                var answer = AskSave(mapOnly);
                press.Stop();
                return answer;
            }
            // the box starts as the user last left it (QA copies the real settings): test with it on
            bool installWas = settings.InstallOnBuild;
            settings.InstallOnBuild = true;
            var free = Answer("Espmaker Ui Test Name");
            Check(free is { Name: "Espmaker Ui Test Name", MapName: "Espmaker Ui Test Name", Install: true }, "a new name: accepted, install on, the map named like the mod (no map name yet)");
            var apart = Answer("Espmaker Ui Test Name", "Espmaker Ui Test Map");
            Check(apart is { Name: "Espmaker Ui Test Name", MapName: "Espmaker Ui Test Map" }, "the map's own name kept apart from the mod's");
            if (MapCount() > 0) Check(Answer("Espmaker Ui Test Name", "Espmaker Ui Test Map", mapOnly: true) is { Mod: false, Map: true }, "Build map: only the map");
            var taken = Directory.GetFiles(game!.DataFolder, "*.ba2").Select(Path.GetFileNameWithoutExtension).OfType<string>()
                .FirstOrDefault(n => !n.StartsWith("SeventySix") && !n.EndsWith(" - Textures") && !IsOwnFile(Path.Combine(game.DataFolder, n + ".ba2")));
            if (taken != null) Check(Answer(taken) == null, $"another mod's file ({taken}): refused");
            settings.InstallOnBuild = installWas;
            project = kept;

            log.Add("your picks: unchecking keeps the row");
            var viewBefore = catTree.SelectedNode;
            SelectNode(roots[0]);
            var firstPick = list.Items.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().First();
            Pick(firstPick);
            TickSwitched(false);
            Check(!IsTicked(firstPick) && list.Items.Cast<ListViewItem>().Any(li => li.Tag == firstPick && li.Selected && !li.Checked), "unchecked in Your picks: still listed, picked, unchecked");
            TickSwitched(true);
            Check(IsTicked(firstPick) && list.Items.Cast<ListViewItem>().Count(li => li.Tag == firstPick) == 1, "checked again: one row");
            TickSwitched(false);
            SelectNode(FirstCat(roots[1]));
            SelectNode(roots[0]);
            Check(list.Items.Cast<ListViewItem>().All(li => li.Tag != firstPick), "after another category: gone from Your picks");
            TickWithTwins(firstPick, true);
            if (viewBefore != null) SelectNode(viewBefore);

            // the selected item list (File menu): each ticked entry under its category, junk copies once
            var listText = ItemListText();
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(logPath) ?? ".", "uitest-itemlist.txt"), listText);
            var copyJunk = cats.SelectMany(x => x.Entries).FirstOrDefault(x => x.JunkCopy && project.Selected.Contains(x.Id));
            Check(listText.Contains("== " + cats.First(x => x.Name == firstPick.Category).Shown + " ==") && listText.Contains(Environment.NewLine + firstPick.Shown)
                  && (copyJunk == null || !listText.Contains("== " + cats.First(x => x.Name == copyJunk.Category).Shown + " ==" + Environment.NewLine + copyJunk.Shown + Environment.NewLine)),
                  $"item list: {listText.Split('\n').Length} lines, {firstPick.Shown} under its category");

            log.Add("search and views");
            search.Text = "deathclaw"; FillList();
            Check(list.Items.Count > 0 && list.Columns[1].Width > 0, $"search: {list.Items.Count} rows, category column shown");
            // enemies the game calls otherwise than their race: found by both names, in the app's language too, still under the old id
            foreach (var (id, name) in Rules.Current.Enemies.InGameNames)
            {
                var enemy = cats.SelectMany(x => x.Entries).FirstOrDefault(x => x.Id == id);
                var texts = enemy == null ? Array.Empty<string>() : new[] { name.Split(" (")[0], enemy.Name, Loc.Name(name.Split(" (")[0]), enemy.Shown };
                var missed = texts.Where(x => { search.Text = x; FillList(); return !list.Items.Cast<ListViewItem>().Any(li => li.Tag == enemy && li.Text.EndsWith(enemy!.Shown)); }).ToList();
                Check(enemy != null && missed.Count == 0, $"search: {id} shown as {enemy?.Shown}, found by {string.Join(" / ", texts.Distinct())}" + (missed.Count > 0 ? "; NOT by " + string.Join(" / ", missed) : ""));
            }
            search.Text = "workbench"; FillList();
            Check(list.Items.Count > 1 && list.Items[0].Tag is Category { Name: Catalog.Workbenches } && list.Items[1].Tag is Entry, "search: matching category first, then items");
            search.Text = "pumpkin pie stand"; FillList();
            var pie = list.Items.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().ToList();
            Check(pie.Any(x => x.Category == Catalog.CampItemsName) &&pie.All(x => x.ItemNames.Append(x.Name).Any(n => n.Contains("Pumpkin Pie Stand", StringComparison.OrdinalIgnoreCase))),
                  $"search: words in one name, Pumpkin Pie Stand in CAMP items ({cats.First(x => x.Name == Catalog.CampItemsName).Entries.Count} entries; {string.Join(", ", pie.Select(x => x.Category).Distinct())})");
            search.Text = "pot o' crystalcup"; FillList();
            var pot = list.Items.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().ToList();
            Check(pot.Any(x => x.Category == "Plants (Common)" && x.Name == "Pot o' Crystalcup"),
                  $"search: CAMP-built plant (no world spots) kept, Pot o' Crystalcup in {string.Join(", ", pot.Select(x => x.Category + ":" + x.Name))}");
            search.Text = "berry"; FillList();
            int berryAll = list.Items.Cast<ListViewItem>().Count(li => li.Tag is Entry);
            Check(catHits.Any(h => h.Cat.Name == "Plants (all)") && catHits.Count > 1,
                  $"search scope: berry hits in {catHits.Count} categories ({string.Join(", ", catHits.Select(h => h.Cat.Name + " " + h.Count))})");
            catFilter.Add("Plants (all)"); FillList();
            var berryPlants = list.Items.Cast<ListViewItem>().Select(li => li.Tag).ToList();
            Check(berryPlants.Count > 0 && berryPlants.Count < berryAll && berryPlants.All(t => t is Entry { Category: "Plants (all)" }),
                  $"search scope: berry in Plants (all) only: {berryPlants.Count} of {berryAll} rows, no category rows");
            Check(list.Columns[1].Text.Contains("▾") && listInfo.Text.Contains(Loc.Name("Plants (all)")), "search scope: Category header and the line under the list say it is narrowed");
            search.Text = ""; FillList();
            Check(catFilter.Count == 0, "search scope: emptying the search ends the narrowing");
            Check(list.Columns[1].Width == 0, "in a category: category column hidden");
            list.SelectedItems.Clear(); ShowInspector();
            Check(inspCat == bosses, "nothing picked again: back to the category");

            log.Add("a section's look: all its categories at once");
            var keepStyles = Json.Clone(project.CategoryStyles);
            var keepOverrides = Json.Clone(project.Overrides);
            var junkNode = roots.First(n => n.Tag as string == "JUNK");
            SelectNode(junkNode);
            list.SelectedItems.Clear(); ShowInspector();
            var junkCats = cats.Where(k => k.Section == "JUNK").ToList();
            Check(inspCats.Count == junkCats.Count && inspCat == null, $"JUNK picked: the panel edits its {inspCats.Count} categories");
            var colours = junkCats.ToDictionary(k => k.Name, k => LookOf(k).GlowColor);
            var xray = inspector.Editor.Value.Clone();
            xray.GlowFx.Walls = !xray.GlowFx.Walls;
            bool wallsNow = xray.GlowFx.Walls;
            inspector.Editor.Value = xray;
            LookEdited();
            Check(junkCats.All(k => LookOf(k).GlowFx.Walls == wallsNow), "JUNK: the X-ray change reached every category");
            Check(junkCats.All(k => LookOf(k).GlowColor == colours[k.Name]), "JUNK: each category kept its own colour");
            Check(cats.Where(k => k.Section == "ENEMIES").All(k => !project.CategoryStyles.ContainsKey(k.Name) || keepStyles.ContainsKey(k.Name)), "JUNK: other sections untouched");
            project.CategoryStyles = keepStyles; project.Overrides = keepOverrides; Save(); RefreshColours();

            log.Add("plants: Plants (Common), what a harvest gives");
            var common = cats.FirstOrDefault(k => k.Name == Catalog.PlantsCommon);
            var fluxModels = cats.Where(k => k.Name is "Nuked flora (Stable Flux)" or "Flux plants outside blast zones").SelectMany(k => k.Entries).SelectMany(x => x.Models).ToHashSet();
            Check(common != null && common.Entries.Count > 20 && common.Entries.All(x => !x.Models.Any(fluxModels.Contains) && !x.Name.Contains("Deposit")),
                  $"Plants (Common): {common?.Entries.Count} plants, no flux plants or deposits");
            Check(common != null && common.Entries.All(x => twins.GetValueOrDefault(x.Id)?.Any(t => t.Category == Catalog.PlantsAll) == true), "Plants (Common): each is linked to its Plants (all) row");
            search.Text = "kaleidopore flower"; FillList();
            var kaleido = list.Items.Cast<ListViewItem>().Select(li => li.Tag).OfType<Entry>().ToList();
            Check(kaleido.Any(x => x.Category == Catalog.PlantsAll && x.Name == "Kaleidopore") && kaleido.Any(x => x.Category == Catalog.PlantsCommon),
                  $"search 'kaleidopore flower' finds the plant ({string.Join(", ", kaleido.Select(x => x.Category))})");
            search.Text = ""; FillList();
            var (models, _) = Builder.Estimate(project, cats, game!);
            Check(models > 0, $"build estimate: {models} models");
        }
        catch (Exception ex) { log.Add("ERROR " + ex); failed++; }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, log);
    }

    /// <summary>Dev (--setuptest): each saved setup in a folder goes through what opening it does: the checks must survive,
    /// nothing may stay on an unknown id, migrating again must change nothing, and it must still estimate a build.</summary>
    internal void RunSetupTest(string folder, string logPath)
    {
        var log = new List<string>();
        int failed = 0;
        var all = cats.SelectMany(c => c.Entries).ToList();
        var known = all.Select(e => e.Id).ToHashSet();
        foreach (var file in Directory.GetFiles(folder, "*.itemfinder.json", SearchOption.AllDirectories))
        {
            string name = Path.GetRelativePath(folder, file);
            try
            {
                var p = Json.Read<Project>(file) ?? throw new InvalidDataException("empty file");
                int version = p.Version, ticks = p.Selected.Count, looks = p.Overrides.Count;
                project = p;
                MigrateSetup(all);
                string once = project.Fingerprint();
                // (10) a Human enemies look goes to The Lost too
                bool lostLook = version >= 10 || !p.CategoryStyles.ContainsKey(Enemies.Humans) || project.CategoryStyles.ContainsKey(Enemies.Lost);
                var unknown = project.Selected.Where(id => !known.Contains(id)).ToList();
                var lostLooks = project.Overrides.Keys.Where(id => !known.Contains(id)).ToList();
                var dropped = p.Selected.ToHashSet();
                var original = Json.Read<Project>(file)!;
                log.Add($"     dropped: {string.Join(" | ", original.Selected.Where(id => !dropped.Contains(id)).Take(60))}");
                project = Json.Clone(project);
                MigrateSetup(all);
                bool stable = project.Fingerprint() == once;
                var (models, _) = Builder.Estimate(project, cats, game!);
                bool ok = stable && lostLook && unknown.Count == 0 && lostLooks.Count == 0 && project.Version == Project.CurrentVersion && (ticks == 0 || models > 0);
                if (!ok) failed++;
                log.Add($"{(ok ? "  ok   " : "  FAIL ")}{name}: v{version}->v{project.Version}, ticks {ticks}->{project.Selected.Count}, looks {looks}->{project.Overrides.Count}, {models} models" +
                        (stable ? "" : ", NOT STABLE on a second migrate") + (lostLook ? "" : ", Human enemies look not copied to The Lost") +
                        (unknown.Count > 0 ? $", unknown ticks: {string.Join(" | ", unknown.Take(5))}" : "") +
                        (lostLooks.Count > 0 ? $", looks on unknown ids: {string.Join(" | ", lostLooks.Take(5))}" : ""));
            }
            catch (Exception ex) { failed++; log.Add($"  FAIL {name}: {ex.GetType().Name} {ex.Message}"); }
        }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, log);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, int flags);
    /// <summary>Dev (tour pictures): another window drawn into the shot (the mod manager).</summary>
    Form? tourExtra;

    /// <summary>Dev (--tutorial-shots): the tour's pictures from this window - each step set up, captured, and the part
    /// that matters framed. Uses (and resets) the setup next to the exe.</summary>
    internal async Task MakeTourShots(string dir)
    {
        Directory.CreateDirectory(dir);
        Rectangle On(Control c, int height = -1)
        {
            var p = c.PointToScreen(Point.Empty);
            return new Rectangle(p.X - Location.X, p.Y - Location.Y, c.Width, height < 0 ? c.Height : height);
        }
        Rectangle Rows(Func<ListViewItem, bool> which)
        {
            var rows = list.Items.Cast<ListViewItem>().Where(which).ToList();
            var l = On(list);
            int top = rows.Min(r => r.Bounds.Top), bottom = rows.Max(r => r.Bounds.Bottom);
            return new Rectangle(l.Left + 2, l.Top + top, Math.Min(list.ClientSize.Width - 4, list.Columns[0].Width + list.Columns[2].Width), bottom - top);
        }
        async Task Shot(string name, params Rectangle[] frames)
        {
            await Task.Delay(400);
            Refresh();
            // taller when the look pop-up hangs below the window
            int h = lookPopup is { Visible: true } ? Math.Max(Height, lookPopup.Bottom - Top) : Height;
            using var bmp = new Bitmap(Width, h);
            // PrintWindow (PW_RENDERFULLCONTENT): DrawToBitmap leaves the 3D view and the map black
            using (var pg = Graphics.FromImage(bmp))
            {
                var dc = pg.GetHdc();
                bool ok = PrintWindow(Handle, dc, 2);
                pg.ReleaseHdc(dc);
                if (!ok) DrawToBitmap(bmp, new Rectangle(Point.Empty, Size));
            }
            using (var g = Graphics.FromImage(bmp))
            {
                if (h > Height) using (var below = new SolidBrush(Color.FromArgb(200, 203, 199))) g.FillRectangle(below, 0, Height, Width, h - Height);
                // the look pop-up is a window of its own: drawn in where it is
                if (lookPopup is { Visible: true })
                {
                    lookPopup.Refresh();
                    using var pop = new Bitmap(lookPopup.Width, lookPopup.Height);
                    lookPopup.DrawToBitmap(pop, new Rectangle(Point.Empty, lookPopup.Size));
                    g.DrawImage(pop, lookPopup.Left - Left, lookPopup.Top - Top);
                }
                // another window of the step (the mod manager): drawn in where it is
                if (tourExtra is Form ex)
                {
                    using var pic = new Bitmap(ex.Width, ex.Height);
                    using (var eg = Graphics.FromImage(pic)) { var edc = eg.GetHdc(); PrintWindow(ex.Handle, edc, 2); eg.ReleaseHdc(edc); }
                    g.DrawImage(pic, ex.Left - Left, ex.Top - Top);
                }
                for (int i = 0; i < frames.Length; i++) Tutorial.Frame(g, frames[i], frames.Length > 1 ? i + 1 : int.Parse(name[4..5]));
            }
            bmp.Save(Path.Combine(dir, name));
        }
        project = Project.Fresh(); // the default mod name in the pictures, not the dev setup's
        Save();
        RefreshCategoryCounts();
        status.Text = "";
        logPanel.Visible = false;
        var bobbles = cats.First(c => c.Name == Catalog.Bobbleheads);
        DevShow(Catalog.Bobbleheads, null);
        list.SelectedItems.Clear(); ShowInspector();
        var railAndTree = Rectangle.Union(On(rail), On(catTree));
        await Shot("step1.png", railAndTree);
        foreach (var e in bobbles.Entries.Take(5)) TickWithTwins(e, true);
        Save(); RefreshCategoryCounts(); FillList();
        status.Text = "";
        await Shot("step2.png", Rows(li => li.Index < 7));
        async Task FitPopup()
        {
            // the pop-up as high up in the window as it goes (less of it hangs below the picture)
            if (lookPopup is { Visible: true } && lookPopup.Bottom > Bottom - 10)
                lookPopup.Top = Math.Max(Top + 8, Bottom - 10 - lookPopup.Height);
            // and inside the window's right edge (the picture is cut there)
            if (lookPopup is { Visible: true } && lookPopup.Right > Right - 10)
                lookPopup.Left = Right - 10 - lookPopup.Width;
            await Task.Delay(300);
        }
        OpenCategoryLook(); // the category's look in the pop-up
        await FitPopup();
        // framed: 1 the Add bar (was the "Start from" presets), 2 the Layers box
        var presets = inspector.Editor.PresetControls.Select(c => On(c)).Aggregate(Rectangle.Union);
        presets.Inflate(4, 3);
        await Task.Delay(2500); // the 3D preview loads
        await Shot("step3.png", presets, On(inspector.Editor.LayersBox));
        lookPopup?.Hide();
        // step 4: the list with the Guardian (its own look) and its parts, pop-up closed
        var guardian = cats.SelectMany(c => c.Entries).First(e => e.Id == "boss:guardian (en06)");
        DevShow(Enemies.Bosses, guardian.Id);
        TickSwitched(true);
        status.Text = "";
        await Shot("step4.png", Rows(li => li.Tag == guardian));
        // step 5: its look with a beam, the 3D view framed
        EditLookOfSelection();
        status.Text = "";
        await FitPopup();
        inspector.Editor.DevPreset(1); // "Glow + beam": a look worth showing
        await Task.Delay(3000); // the 3D preview loads
        await Shot("step5.png", On(inspector.View));
        lookPopup?.Hide();
        // step 6: the Map page with the ticked bobbleheads on the map (1 the Map button with its count, 2 the list)
        foreach (var e in bobbles.Entries.Take(5)) project.MapShown.Add(e.Id);
        Save();
        UpdateRail();
        ShowMap();
        for (int i = 0; i < 120 && worldSpots == null; i++) await Task.Delay(500); // the world positions load
        FillMap();
        status.Text = "";
        await Task.Delay(1500);
        await Shot("step6.png", On(mapButton), On(mapTree));
        HideMap();
        var stateText = On(installState);
        stateText.Width = TextRenderer.MeasureText(installState.Text, installState.Font).Width + installState.Padding.Horizontal + 8;
        await Shot("step7.png", On(buildButton!), stateText);
        // step 8: the mod manager over the window (1 its rail button, 2 the manager), drawn in by PrintWindow
        using (var mm = Ui.Dialog(new ModManager(game!, Font, _ => { }, new Settings())))
        {
            mm.StartPosition = FormStartPosition.Manual;
            mm.ShowInTaskbar = false;
            mm.Size = new Size(Math.Min(mm.Width, Width - Ui.S(260)), Math.Min(mm.Height, Height - Ui.S(160)));
            mm.Location = new Point(Left + (Width - mm.Width) / 2 + Ui.S(60), Top + (Height - mm.Height) / 2);
            mm.Show(this);
            for (int i = 0; i < 100; i++) { Application.DoEvents(); await Task.Delay(30); }
            tourExtra = mm;
            await Shot("step8.png", On(modsButton), new Rectangle(mm.Left - Left, mm.Top - Top, mm.Width, mm.Height));
            tourExtra = null;
            mm.Close();
        }
    }

    /// <summary>The game data is loaded (dev: the UI test waits for it).</summary>
    internal bool Ready => game != null && cats.Count > 0 && roots.Count > 0;

#if DEVTOOLS
    /// <summary>Dev (ESPM_HIDDEN=1): the window opens off the screen without taking the focus.</summary>
    internal static bool DevHidden;
    protected override bool ShowWithoutActivation => DevHidden || base.ShowWithoutActivation;

    /// <summary>Dev (--maptrial): answers the app's message boxes (text, choices -> the index picked; -1 = Cancel).</summary>
    internal static Func<string, string[], int>? TestChoose;

    /// <summary>--explore &lt;folder&gt;: the look panel's map card, the Map page's "Show" list and the map import
    /// through the real window (off the screen with ESPM_HIDDEN=1), with real mouse messages: a picture after each step
    /// and a log of what was checked. Runs on the setup next to the exe (a portable copy).</summary>
    internal async Task RunExplore(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        int failed = 0, shot = 0;
        void Check(bool ok, string what) { log.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        void Shot(string name)
        {
            Refresh();
            using var bmp = new Bitmap(Width, Height);
            Program.PrintTo(this, bmp);
            var file = $"{++shot:00}-{name}.png";
            bmp.Save(Path.Combine(dir, file));
            log.Add("       picture " + file);
        }
        static IntPtr XY(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));
        void Click(Control c, Point p)
        {
            SendMessage(c.Handle, 0x0201, (IntPtr)1, XY(p.X, p.Y)); // WM_LBUTTONDOWN
            SendMessage(c.Handle, 0x0202, IntPtr.Zero, XY(p.X, p.Y)); // WM_LBUTTONUP
            Application.DoEvents();
        }
        void DoubleClick(Control c, Point p)
        {
            Click(c, p);
            SendMessage(c.Handle, 0x0203, (IntPtr)1, XY(p.X, p.Y)); // WM_LBUTTONDBLCLK
            SendMessage(c.Handle, 0x0202, IntPtr.Zero, XY(p.X, p.Y));
            Application.DoEvents();
        }
        void Wheel(Control c, Point p, int notches)
        {
            var s = c.PointToScreen(p);
            SendMessage(c.Handle, 0x020A, (IntPtr)((notches * 120) << 16), XY(s.X, s.Y)); // WM_MOUSEWHEEL
            Application.DoEvents();
        }
        async Task Wait(int ms = 600) { await Task.Delay(ms); Application.DoEvents(); }
        var map = inspector.MapBox;
        string Chips() => string.Join(" | ", map.DevChips.Select(c => c.Text));
        bool ClickChip(string starts)
        {
            var c = map.DevChips.FirstOrDefault(x => x.Text.Contains(starts));
            if (c.Text == null) return false;
            Click(map, new Point(c.R.X + c.R.Width / 2, c.R.Y + c.R.Height / 2));
            return true;
        }
        async Task Look(string name, bool mapBig)
        {
            DevShow("lookmap", name + (mapBig ? "" : "|3d"));
            await Wait(1500);
        }
        TestChoose = null;
        var keptFile = AppPaths.File("autosave.itemfinder.json");
        var keptSetup = File.Exists(keptFile) ? File.ReadAllText(keptFile) : null;
        bool keptRandom = project.MapNoRandom;
        try
        {
            if (worldSpots == null) { EnsureWorld(() => { }); for (int i = 0; i < 60 && worldSpots == null; i++) await Wait(500); }
            log.Add($"setup: {project.Selected.Count} picked, Map badge {MapCount()}, Random spawns {(project.MapNoRandom ? "off" : "on")}");
            project.MapNoRandom = true;
            if (mapRandomBox != null) mapRandomBox.Checked = false;

            log.Add("S1. An item with fixed spots, 3D big: the map card in the corner");
            await Look("Brain Fungus", false);
            Check(inspector.DevCard.Visible && !inspector.DevMapBig, "card shown, 3D big");
            Check(map.Parent != inspector.DevStage && map.Fixed, "the map is the card (fixed: no zoom, no drag)");
            Check(inspector.DevCardTitle.Text.StartsWith(Tf("Map · {0}", "").Trim()), "card title: " + inspector.DevCardTitle.Text);
            Check(map.DevChips.Count == 2, "two buttons on the card map: " + Chips());
            Check(inspector.View.InfoLeft >= inspector.DevCard.Right && inspector.View.InfoAbove >= inspector.DevCard.Height, $"3D size line kept off the card (beside from {inspector.View.InfoLeft}, or above {inspector.View.InfoAbove}; card {inspector.DevCard.Bounds})");
            Shot("brainfungus-3d");

            log.Add("S2. Click the card title: the map big, the 3D view the card");
            Click(inspector.DevCardTitle, new Point(20, 10));
            await Wait();
            Check(inspector.DevMapBig && map.Parent == inspector.DevStage && !map.Fixed, "map big, zoomable");
            Check(inspector.View.Mini, "the 3D view is the card (no buttons on it)");
            Check(settings.LookMap, "remembered in the settings");
            Check(map.DevChips.All(c => c.R.Top < map.Height / 3) && map.DevChips.All(c => c.R.Right > map.Width / 2), "buttons top-right: " + string.Join(", ", map.DevChips.Select(c => c.R)));
            Check(inspector.DevCard.Size == new Size(Ui.S(260), Ui.S(24) + Ui.S(170) + 2), "the 3D card the same size as the map card: " + inspector.DevCard.Size);
            Shot("brainfungus-mapbig");

            log.Add("S3. Zoom in, then Random spawns on and off: the map stays where it is");
            Wheel(map, new Point(map.Width / 2, map.Height / 2), 3);
            await Wait();
            var before = map.DevView;
            Check(ClickChip(Tr("Random spawns")), "clicked Random spawns");
            await Wait(1000);
            Check(!project.MapNoRandom && mapRandomBox?.Checked == true, "on, and the Map page's box too");
            Check(map.DevView == before, $"same zoom and place ({before.Zoom:0.###} at {before.Origin}) -> ({map.DevView.Zoom:0.###} at {map.DevView.Origin})");
            Shot("brainfungus-random-on-zoomed");
            ClickChip(Tr("Random spawns"));
            await Wait(1000);
            Check(project.MapNoRandom && mapRandomBox?.Checked == false && map.DevView == before, "off again, still the same view");

            log.Add("S4. Click the 3D card: the 3D view big again");
            await Wait(700); // (not a double-click with the last click)
            Click(inspector.View.DevCanvas, new Point(60, 60));
            await Wait();
            Check(!inspector.DevMapBig && !inspector.View.Mini && !settings.LookMap, "3D big, remembered");
            Shot("brainfungus-3d-again");

            log.Add("S5. A bobblehead (only random spawns) with Random spawns off: the map stays, with a note");
            await Look("Bobblehead: Big Guns", true);
            Check(inspector.DevCard.Visible && inspector.DevMapBig, "the map is there (big)");
            Check(map.Notice.Length > 0 && map.Layers.Sum(l => l.Pins.Count) == 0, "note: " + map.Notice);
            Shot("bobble-random-off");
            ClickChip(Tr("Random spawns"));
            await Wait(1000);
            Check(map.Notice.Length == 0 && map.Layers.Sum(l => l.Pins.Count) > 0, $"Random spawns on: {map.Layers.Sum(l => l.Pins.Count)} rings, no note");
            Shot("bobble-random-on");
            ClickChip(Tr("Random spawns"));
            await Wait(1000);

            log.Add("S6. + Add to map, then take it off on the Map page: the look panel follows");
            var bobble = inspItems.FirstOrDefault();
            int badge = MapCount();
            bool wasOn = bobble != null && project.MapShown.Contains(bobble.Id);
            if (wasOn) { LookMapAdd(false); await Wait(); }
            Check(ClickChip(Tr("+ Add to map")), "clicked + Add to map: " + Chips());
            await Wait(800);
            Check(bobble != null && project.MapShown.Contains(bobble.Id), "on the map now");
            Check(Chips().Contains(Tr("On your map")), "the button says On your map: " + Chips());
            Check(MapCount() == (wasOn ? badge : badge + 1), $"Map badge {badge} -> {MapCount()}");
            Shot("bobble-added");
            ShowMap();
            await Wait(1500);
            var node = mapTree.Nodes.Cast<TreeNode>().SelectMany(n => new[] { n }.Concat(n.Nodes.Cast<TreeNode>()))
                              .FirstOrDefault(n => n.Tag is MapItem mi && mi.Entries.Any(e => e.Id == bobble?.Id));
            Check(node != null, "its row on the Map page: " + node?.Text);
            if (node != null) MapToggle(node);
            await Wait();
            Check(bobble != null && !project.MapShown.Contains(bobble.Id), "unticked there");
            HideMap();
            await Wait(800);
            Check(Chips().Contains(Tr("+ Add to map")), "back in the look panel: + Add to map again: " + Chips());
            if (wasOn) LookMapAdd(true);

            log.Add("S7. The Map page: the category column gone, the Show list picks what is listed");
            int splitWas = mainSplit!.SplitterDistance;
            ShowMap();
            await Wait(1500);
            Check(!catBox!.Visible && mainSplit.SplitterDistance < splitWas, $"category column hidden ({splitWas} -> {mainSplit.SplitterDistance})");
            Check(rail.Controls.OfType<RailButton>().All(b => b.Tag is not TreeNode || !b.On) && mapButton.On, "only Map lit on the rail");
            Check(mapScope.Text.StartsWith(Tr("Your picks and what else is on the map")), "Show: " + mapScope.Text);
            Shot("mappage-picks");
            var menu = MapScopeMenu();
            var items = menu.Items.OfType<ToolStripMenuItem>().ToList();
            log.Add("       menu: " + string.Join(" / ", items.Select(i => i.Text + (i.DropDownItems.Count > 0 ? $" ({i.DropDownItems.Count})" : ""))));
            var itemsMenu = items.FirstOrDefault(i => i.Text == Title("ITEMS") || i.Text == Tr("Items"));
            var bobbleCat = itemsMenu?.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Text.StartsWith("Bobblehead"));
            Check(bobbleCat != null, "Items > " + bobbleCat?.Text);
            bobbleCat?.PerformClick();
            menu.Dispose();
            await Wait(1200);
            var rowTexts = mapTree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Text).ToList();
            Check(mapScope.Text.StartsWith(bobbleCat?.Text ?? "?") && rowTexts.Count > 0 && rowTexts.All(t => t.StartsWith("Bobblehead")), $"Show: {mapScope.Text}, rows: {string.Join(", ", rowTexts)}");
            Shot("mappage-bobbleheads");
            mapSearch.Text = "agility";
            await Wait(1200);
            var found = mapTree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Text).ToList();
            // (bobbleheads share their spots: one row for all 20 kinds - a search finds the row with Agility in it)
            var rowsIn = mapTree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Tag).OfType<MapItem>().ToList();
            Check(rowsIn.Count >= 1 && rowsIn.All(i => i.Entries.Any(e => e.Name.Contains("Agility", StringComparison.OrdinalIgnoreCase))), "search still works: " + string.Join(", ", found));
            mapSearch.Text = "brain fungus";
            await Wait(1200);
            var other = mapTree.Nodes.Cast<TreeNode>().SelectMany(n => n.Nodes.Cast<TreeNode>()).Select(n => n.Text).ToList();
            Check(other.Any(t => t.Contains("Brain Fungus")), "search finds beyond the Show pick: " + string.Join(", ", other));
            Shot("mappage-search");
            mapSearch.Text = "";
            menu = MapScopeMenu();
            var junk = menu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i => i.Text == Title("JUNK"));
            junk?.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault()?.PerformClick();
            menu.Dispose();
            await Wait(1200);
            Check(mapScope.Text.StartsWith(Tf("All of {0}", Title("JUNK"))), "All of Junk: " + mapScope.Text);
            menu = MapScopeMenu();
            menu.Items.OfType<ToolStripMenuItem>().First().PerformClick();
            menu.Dispose();
            await Wait(1200);
            Check(mapScope.Text.StartsWith(Tr("Your picks and what else is on the map")), "back to your picks: " + mapScope.Text);

            log.Add("S8. A section on the rail while on the Map page: back to making the mod");
            var junkRail = rail.Controls.OfType<RailButton>().First(b => b.Tag is TreeNode r && r.Tag as string == "JUNK");
            Click(junkRail, new Point(10, 10));
            await Wait(1200);
            Check(!mapShown && catBox.Visible && mainSplit.SplitterDistance == splitWas, $"map closed, the column back at its width ({mainSplit.SplitterDistance})");
            Check(shownRoot?.Tag as string == "JUNK" && junkRail.On, "Junk shown and lit");
            await Wait(500);
            Check(catTree.TopNode == catTree.Nodes[0], "the tree from its top again: " + catTree.TopNode?.Text);
            Shot("rail-junk");

            log.Add("S9. Double-click the big map of an item on your map: the Map page");
            await Look("Brain Fungus", true);
            bool fungusOn = inspItems.All(e => project.MapShown.Contains(e.Id));
            await Wait(700);
            DoubleClick(map, new Point(map.Width / 2, map.Height / 2));
            await Wait(1500);
            Check(!fungusOn || mapShown, $"on your map: {fungusOn}, Map page open: {mapShown}");
            HideMap();
            await Wait();

            log.Add("S10. A category (no map): the card hides, the 3D view fills");
            var plants = roots.SelectMany(CatNodes).First(n => n.Tag is Category c && c.Name == "Plants (all)");
            SelectNode(plants);
            list.SelectedItems.Clear();
            await Wait(1500);
            Check(!inspector.DevCard.Visible && inspector.View.InfoLeft == 0, "no card");
            Shot("category-nocard");

            log.Add("S11. An item placed nowhere while the map was big: the 3D view, and it stays the big one");
            await Look("Brain Fungus", true);
            var nowhere = cats.Where(c => c.Section == "JUNK").SelectMany(c => c.Entries).FirstOrDefault(e => e.Group == null && MapPinsOf(e) is not { Count: > 0 });
            Check(nowhere != null, "an item with no spots: " + nowhere?.Name);
            if (nowhere != null)
            {
                await Look(nowhere.Name, true);
                Check(!inspector.DevCard.Visible && !settings.LookMap, "no card, 3D big remembered");
                Shot("nowhere");
            }

            log.Add("S12. Import a Pip-Boy map built on its own, with your own selection: only the map changes");
            var file = Path.Combine(Path.GetTempPath(), "ESPM Explore - Map.ba2");
            var fromMap = Json.Clone(project);
            var mapIds = cats.SelectMany(c => c.Entries).Where(e => e.Name.StartsWith("Bobblehead: ")).Take(3).Select(e => e.Id).ToHashSet();
            fromMap.MapShown = mapIds;
            fromMap.Selected = cats.SelectMany(c => c.Entries).Take(50).Select(e => e.Id).ToHashSet(); // as an older map file: the whole selection in it
            Ba2Writer.WriteTextures(file, new List<TextureOut> { Importer.SetupTexture(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(fromMap, Json.Options)) });
            var selBefore = project.Selected.ToHashSet();
            var mapBefore = project.MapShown.ToHashSet();
            string? asked = null;
            TestChoose = (t, ch) => { asked ??= t + "  [" + string.Join(" / ", ch) + "]"; return t.Contains(Path.GetFileName(file)) && ch.Length > 1 ? 1 : 0; }; // Add to my map; OK
            await ImportBa2From(file);
            Check(asked != null && asked.Contains(Tr("Add to my map")), "asked: " + asked);
            Check(project.Selected.SetEquals(selBefore), $"selection unchanged ({project.Selected.Count})");
            Check(project.MapShown.IsSupersetOf(mapBefore) && project.MapShown.IsSupersetOf(mapIds), $"added to the map ({mapBefore.Count} -> {project.MapShown.Count} ids)");
            asked = null;
            TestChoose = (t, ch) => { asked ??= t; return 0; }; // Replace my map
            await ImportBa2From(file);
            Check(project.Selected.SetEquals(selBefore) && project.MapShown.SetEquals(mapIds), $"Replace my map: the map is the file's ({project.MapShown.Count}), selection unchanged");
            File.Delete(file);
            project.MapShown = mapBefore;
            TestChoose = null;

            log.Add("S13. Light theme: the card and the Map page");
            settings.Dark = !settings.Dark; ApplyTheme();
            await Look("Brain Fungus", false);
            Shot("light-card");
            ShowMap();
            await Wait(1500);
            Shot("light-mappage");
            HideMap();
            settings.Dark = !settings.Dark; ApplyTheme();
        }
        catch (Exception ex) { log.Add("  FAIL " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); failed++; }
        finally
        {
            TestChoose = null;
            project.MapNoRandom = keptRandom;
            if (keptSetup != null) File.WriteAllText(keptFile, keptSetup);
        }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(Path.Combine(dir, "explore.log"), log);
    }

    /// <summary>--maptrial &lt;sandbox game folder&gt; &lt;sandbox ini&gt; &lt;log&gt;: the Pip-Boy map's own name through the real
    /// window, on the user's project (portable copy) and a sandbox game folder (the game's archives hard-linked, never
    /// written): Build &amp; save with both, the map under a new name, the ESP mod card off, Build map..., Uninstall of one
    /// map, Import of a map-only archive, the UniMap book. Every dialog's text goes to the log.</summary>
    internal async Task RunMapTrial(string logPath)
    {
        var log = new List<string>();
        int failed = 0;
        void Check(bool ok, string what) { log.Add((ok ? "  ok   " : "  FAIL ") + what); if (!ok) failed++; }
        var data = game!.DataFolder;
        string D(string f) => Path.Combine(data, f);
        DateTime T(string f) => File.Exists(D(f)) ? File.GetLastWriteTimeUtc(D(f)) : DateTime.MinValue;
        string IniList() => game.ReadArchiveList() is var l ? string.Join(", ", l) : "";
        string Book() => File.Exists(D(UniMap.BookPath)) ? string.Join(", ", System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(D(UniMap.BookPath)), "<MapName>(.*?)</MapName>").Select(m => m.Groups[1].Value)) : "(no book)";
        string Texts(Control c) => string.Join(" | ", Flat(c).Where(x => x is Label or CheckBox or LinkLabel && x.Visible && x.Text.Trim().Length > 0).Select(x => x.Text.Trim().Replace("\r\n", " ")));
        static IEnumerable<Control> Flat(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(Flat(x)));
        TestChoose = (t, ch) => { log.Add("       asked: " + t.Replace("\n", " ") + "  -> " + ch[0]); return 0; };
        // the next dialog: look at it, change it, then press its main button
        Action<Form>? onDialog = null;
        var seen = new HashSet<Form>();
        var press = new System.Windows.Forms.Timer { Interval = 200 };
        press.Tick += (_, _) =>
        {
            if (Application.OpenForms.Cast<Form>().LastOrDefault() is not Form f || f == this || !f.Visible || seen.Contains(f)) return;
            seen.Add(f);
            log.Add($"       dialog \"{f.Text}\": " + Texts(f));
            var act = onDialog; onDialog = null;
            try { act?.Invoke(f); } catch (Exception ex) { log.Add("  FAIL in the dialog: " + ex.Message); failed++; }
            if (f.Visible && f.DialogResult == DialogResult.None && f.AcceptButton is Button b) b.PerformClick(); // (cancelled by the step: left alone)
        };
        press.Start();
        var kept = project;
        try
        {
            log.Add($"project {project.ModName}: {project.Selected.Count} picked, {MapCount()} on the Map page; Data starts with: " + string.Join(", ", Directory.GetFiles(data, "*.ba2").Select(Path.GetFileName).Where(n => !n!.StartsWith("SeventySix"))));
            log.Add("ini: " + IniList());
            if (MapCount() == 0) throw new Exception("nothing ticked on the Map page - no map to build");
            settings.InstallOnBuild = true;
            ItemFinder.Vortex.TestManages = false;
            List<string> ComboItems(Form f) => Flat(f).OfType<ComboBox>().Select(c => c.Text + " [" + string.Join("/", c.Items.Cast<object>()) + "]").ToList();

            log.Add("1. Build & save, both cards on, the map named like the mod");
            project.ModName = "ItemFinder"; project.MapName = "ItemFinder"; project.BuildMod = true; project.PipBoyMap = true;
            onDialog = f => log.Add("       name boxes: " + string.Join(" ; ", ComboItems(f)));
            await BuildSaveAsync();
            Check(File.Exists(D("ItemFinder.ba2")) && File.Exists(D("ItemFinder - Map.ba2")), "ItemFinder.ba2 + ItemFinder - Map.ba2 installed");
            Check(IniList().Contains("ItemFinder.ba2") && IniList().Contains("ItemFinder - Map.ba2"), "both in the ini: " + IniList());
            log.Add("       UniMap book: " + Book());

            log.Add("2. Build & save, the map renamed to MapTest");
            var mod1 = T("ItemFinder.ba2"); var map1 = T("ItemFinder - Map.ba2");
            onDialog = f =>
            {
                var boxes = Flat(f).OfType<ComboBox>().ToList();
                log.Add("       name boxes before: " + string.Join(" ; ", ComboItems(f)));
                boxes[1].Text = "MapTest";
                log.Add("       after typing: " + Texts(f));
            };
            await BuildSaveAsync();
            Check(File.Exists(D("MapTest - Map.ba2")) && IniList().Contains("MapTest - Map.ba2"), "MapTest - Map.ba2 installed and listed");
            Check(File.Exists(D("ItemFinder - Map.ba2")) && T("ItemFinder - Map.ba2") == map1 && IniList().Contains("ItemFinder - Map.ba2"), "the old ItemFinder - Map.ba2 stays (file and ini), untouched");
            Check(T("ItemFinder.ba2") > mod1, "ItemFinder.ba2 rebuilt");
            Check(project.MapName == "MapTest" && project.ModName == "ItemFinder", $"the project remembers the map's own name ({project.MapName}), the mod's stays ({project.ModName})");
            Check(Book().Contains("MapTest") && Book().Contains("ItemFinder"), "UniMap book has both pages: " + Book());
            onDialog = f =>
            {
                log.Add("       name boxes when opened again: " + string.Join(" ; ", ComboItems(f)));
                var c = Flat(f).OfType<ComboBox>().ToList();
                Check(c[1].Text == "MapTest" && c[1].Items.Contains("MapTest") && c[1].Items.Contains("ItemFinder") && c[0].Items.Contains("ItemFinder") && !c[0].Items.Contains("MapTest"),
                    "opened again: the map box says MapTest, its list has both maps, the mod list only mods");
                f.DialogResult = DialogResult.Cancel;
            };
            Check(AskSave() == null, "(dialog cancelled)");

            log.Add("3. Build & save with the ESP mod card off");
            var mod2 = T("ItemFinder.ba2"); var map2 = T("MapTest - Map.ba2"); var old2 = T("ItemFinder - Map.ba2");
            project.BuildMod = false;
            await Task.Delay(1100); // file times to the second
            onDialog = f => log.Add("       the off card says: " + Texts(f));
            await BuildSaveAsync();
            Check(T("ItemFinder.ba2") == mod2, "ItemFinder.ba2 not touched");
            Check(T("MapTest - Map.ba2") > map2, "MapTest - Map.ba2 rebuilt");
            Check(T("ItemFinder - Map.ba2") == old2, "the old map not touched");

            log.Add("4. The Map page's Build map...");
            project.BuildMod = true; // the card's own state doesn't matter here: the dialog has no ESP card
            var mod3 = T("ItemFinder.ba2"); var map3 = T("MapTest - Map.ba2");
            await Task.Delay(1100);
            onDialog = f => Check(f.Text == Tr("Build map") && Flat(f).OfType<ComboBox>().Count() == 1, $"dialog \"{f.Text}\" with only the map card");
            await BuildSaveAsync(mapOnly: true);
            Check(T("ItemFinder.ba2") == mod3 && T("MapTest - Map.ba2") > map3, "only MapTest - Map.ba2 rebuilt");

            log.Add("5. Uninstall: only the old map");
            onDialog = f =>
            {
                var list = Flat(f).OfType<CheckedListBox>().First();
                var rows = list.Items.Cast<string>().ToList();
                Check(rows.Contains("ItemFinder.ba2") && rows.Contains("ItemFinder - Map.ba2") && rows.Contains("MapTest - Map.ba2") && rows.Count == 3, "rows: " + string.Join(", ", rows) + "; ticked at the start: " + string.Join(", ", list.CheckedItems.Cast<string>()));
                for (int i = 0; i < rows.Count; i++) list.SetItemChecked(i, rows[i] == "ItemFinder - Map.ba2");
            };
            Uninstall();
            Check(!File.Exists(D("ItemFinder - Map.ba2")) && !IniList().Contains("ItemFinder - Map.ba2"), "ItemFinder - Map.ba2 gone (file and ini)");
            Check(File.Exists(D("ItemFinder.ba2")) && File.Exists(D("MapTest - Map.ba2")) && IniList().Contains("ItemFinder.ba2") && IniList().Contains("MapTest - Map.ba2"), "the mod and MapTest stay: " + IniList());
            Check(Book() == "MapTest", "UniMap book: only MapTest now (" + Book() + ")");

            log.Add("6. Uninstall the mod: the map stays");
            onDialog = f =>
            {
                var list = Flat(f).OfType<CheckedListBox>().First();
                var rows = list.Items.Cast<string>().ToList();
                for (int i = 0; i < rows.Count; i++) list.SetItemChecked(i, rows[i] == "ItemFinder.ba2");
            };
            Uninstall();
            Check(!File.Exists(D("ItemFinder.ba2")) && File.Exists(D("MapTest - Map.ba2")) && IniList().Contains("MapTest - Map.ba2"), "ItemFinder.ba2 gone, MapTest - Map.ba2 stays: " + IniList());

            log.Add("7. Import the map-only MapTest - Map.ba2");
            int onMapBefore = MapCount();
            var shownBefore = project.MapShown.ToHashSet();
            project = Project.Fresh(); // as on another PC: nothing picked, so Import doesn't ask replace/add
            await ImportBa2From(D("MapTest - Map.ba2"));
            Check(project.MapName == "MapTest" && project.ModName == "ItemFinder", $"imported: map name {project.MapName}, mod name {project.ModName}");
            Check(project.MapShown.SetEquals(shownBefore), $"the map's {project.MapShown.Count} items back on the Map page (were {onMapBefore})");
        }
        catch (Exception ex) { log.Add("  FAIL " + ex.GetType().Name + ": " + ex.Message); failed++; }
        finally
        {
            press.Stop();
            TestChoose = null;
            ItemFinder.Vortex.TestManages = null;
            project = kept;
        }
        log.Add(failed == 0 ? "ALL PASSED" : $"{failed} FAILED");
        File.WriteAllLines(logPath, log);
    }
#endif
}
