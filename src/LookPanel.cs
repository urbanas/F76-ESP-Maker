using static ItemFinder.Loc;
namespace ItemFinder;

/// <summary>The look panel on the right of the main window: what is picked (a category, items or one part), its tick,
/// whether it follows the look above it or has its own, the look settings and a 3D preview. Changes apply at once -
/// the main window listens to the events and stores them.</summary>
sealed class LookPanel : UserControl
{
    readonly Label title = new() { Dock = DockStyle.Top, Height = 30, Font = new Font(Loc.UiFont, 11.5f, FontStyle.Bold), AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
    readonly Label sub = new() { Dock = DockStyle.Fill, ForeColor = Color.DimGray, UseMnemonic = false, AutoEllipsis = true };
    /// <summary>The line under the title.</summary>
    readonly Panel subRow = new() { Dock = DockStyle.Top, Height = 26 };
    /// <summary>The bar over the preview (user 2026-12-05, option A of the mock-up: the small map under the 3D view was
    /// cramped): "3D | Map · 658" switches the preview to the item's map, the Pip-Boy map button puts it on your map
    /// (and once on it: dot colour, Map page, take off).</summary>
    readonly FlowLayoutPanel viewBar = new() { Dock = DockStyle.Top, Visible = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 4) };
    readonly Seg viewSeg = new("3D", "Map") { Selected = 0, Margin = new Padding(0, 0, 8, 0) };
    /// <summary>Everything about the Pip-Boy map in one button (user 2026-12-06: "Add to map", "Dot colour" and "Show on
    /// map" next to the Map tab were confusing): "+ Add to map", or once on it "● On your map ▾" (the
    /// dot in its colour) opening a menu with the dot colour, the Map page and "Take off".</summary>
    readonly Button mapButton = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, UseMnemonic = false, Margin = new Padding(0, 0, 12, 0), TextImageRelation = TextImageRelation.ImageBeforeText, ImageAlign = ContentAlignment.MiddleLeft };
    /// <summary>"On your map ▾" was clicked (the main window opens the menu under it).</summary>
    public event Action<Control>? MapMenuClicked;
    /// <summary>The map preview was double-clicked (the main window opens the Map page on what is shown).</summary>
    public event Action? MapClicked;
    /// <summary>"+ Add to map" was clicked (true; false = take it off, from the menu).</summary>
    public event Action<bool>? MapAddClicked;
    /// <summary>The map in place of the 3D view: wheel zooms, drag moves, hover names the spot (user 2026-12-06: the
    /// picture could not be zoomed). The main window sets its <see cref="MapView.Source"/> (the Map page's picture).</summary>
    public readonly MapView MapBox = new() { Dock = DockStyle.Fill, Visible = false, ShowLegend = false };
    bool hasMap, onMap;
    /// <summary>What the map was last fitted to: a colour change keeps the user's zoom, other items refit.</summary>
    string mapKey = "";

    /// <summary>The shown items' map: spot count, whether they are on your map, and how to draw it (null = no map:
    /// the bar hides and the 3D view shows).</summary>
    public void SetMap(int spots, bool isOnMap, List<MapView.Layer>? layers, Color? dot = null, string icon = "")
    {
        // on the map: the button shows the dots' colour (the colour is only offered then)
        Bitmap? pic = null;
        if (isOnMap && dot is Color d)
        {
            // its pin as on the map: the colour, and the icon in it
            int s = Ui.S(icon.Length > 0 ? 18 : 12);
            pic = new Bitmap(s, s);
            using var g = Graphics.FromImage(pic);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var b = new SolidBrush(d);
            using var ring = new Pen(Color.FromArgb(90, 0, 0, 0));
            MapView.Pin(g, b, ring, s / 2f, s / 2f, s / 2f - 1, 0, icon);
        }
        var old = mapButton.Image;
        mapButton.Image = pic;
        old?.Dispose();
        hasMap = spots > 0 && layers != null;
        onMap = isOnMap;
        viewBar.Visible = layers != null;
        MapBox.Layers.Clear();
        if (layers != null) MapBox.Layers.AddRange(layers);
        var key = string.Join("|", (layers ?? new()).Select(l => l.Name + ":" + l.Pins.Count));
        if (key != mapKey) { mapKey = key; MapBox.FitTo(MapBox.Layers.SelectMany(l => l.Pins).Select(p => p.At)); }
        MapBox.Invalidate();
        int random = (layers ?? new()).Sum(l => l.Pins.Count(p => (p.Shape & WorldSpots.RandomShape) != 0));
        viewSeg.SetText(1, spots > 0 ? Tf("Map · {0}", MapItem.CountText(spots, random)) : Tr("Map"));
        viewSeg.Off = spots > 0 ? -1 : 1;
        // on the map: an amber chip (as the Map rail badge); else a plain button in the theme
        if (isOnMap) { mapButton.FlatStyle = FlatStyle.Flat; mapButton.FlatAppearance.BorderColor = Ui.Accent; mapButton.BackColor = Ui.AccentSoft; mapButton.FlatAppearance.MouseOverBackColor = Ui.AccentSoft; }
        else if (Ui.Dark) { mapButton.FlatStyle = FlatStyle.Flat; mapButton.FlatAppearance.BorderColor = Ui.Line; mapButton.BackColor = Ui.Hover; mapButton.FlatAppearance.MouseOverBackColor = Ui.Hover; }
        else { mapButton.FlatStyle = FlatStyle.Standard; mapButton.UseVisualStyleBackColor = true; mapButton.FlatAppearance.MouseOverBackColor = Color.Empty; }
        mapButton.ForeColor = Ui.Fg;
        mapButton.Text = isOnMap ?" " + Tr("On your map") + " ▾" /* a space: room after the dot */ : Tr("+ Add to map");
        tips.SetToolTip(mapButton, isOnMap ? Tr("Its dots are on the Pip-Boy map built into the mod. Click for the dot colour, the Map page, or to remove it.")
                                           : Tr("Puts its dots on the Pip-Boy map built into the mod (ticks it on the Map page)."));
        ShowMapView();
    }
    readonly ToolTip tips = new() { AutoPopDelay = 20000 }, resetTips = new() { AutoPopDelay = 20000 };
    /// <summary>The switch is on Map (the main window keeps it in the settings).</summary>
    public bool MapMode { get; set; }
    /// <summary>The switch was clicked (true = Map).</summary>
    public event Action<bool>? MapModeChanged;

    /// <summary>What is shown has no map (a category's look, an item placed nowhere): the 3D view shows, and the
    /// switch goes to 3D too - the next item opens on what the user was looking at, not a Map choice from items ago
    /// (user 2026-12-07: glow of an item, then an Eyebot showed its map). Not for the moment the world is loading.</summary>
    public void NoMap()
    {
        SetMap(0, false, null);
        if (MapMode) { MapMode = false; MapModeChanged?.Invoke(false); }
    }

    /// <summary>The switch to Map (or 3D), as if clicked (the list's "Show on map").</summary>
    public void ShowMapView(bool map) { MapMode = map; MapModeChanged?.Invoke(map); ShowMapView(); }

    /// <summary>The 3D view or the map, as the switch says (the map only when there is one).</summary>
    void ShowMapView()
    {
        bool map = MapMode && hasMap;
        viewSeg.Selected = map ? 1 : 0;
        MapBox.Visible = map;
        View.Visible = !map;
    }
    readonly CheckBox tick = new() { Dock = DockStyle.Top, Height = 28, Text = Tr("Lights up in the game"), AutoCheck = false };
    /// <summary>Whose look it uses: "Uses the Bosses look..." or "Own look · use the Bosses look again".</summary>
    readonly FlowLayoutPanel switchRow = new() { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 2, 0, 6) };
    readonly Label followText = new() { AutoSize = true, MaximumSize = new Size(900, 0), UseMnemonic = false, ForeColor = Color.DimGray, Margin = new Padding(0, 5, 4, 0) };
    readonly LinkLabel backLink = new() { AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 5, 0, 0) };
    /// <summary>Plain text at the top: dragging it moves the pop-up.</summary>
    public Control[] DragHandles => new Control[] { title, sub, titleRow };
    /// <summary>The title with "Reset" at its right (room left for the pop-up's close button).</summary>
    readonly Panel titleRow = new() { Dock = DockStyle.Top, Height = 32, Padding = new Padding(0, 0, 40, 0) };
    readonly Button reset = new() { Text = Tr("↺ Reset look"), AutoSize = true, Dock = DockStyle.Right };
    /// <summary>"⧉ Detach" right of Reset, shown while docked in the main window (MainForm wires it).</summary>
    public readonly Button Detach = new() { Text = Tr("⧉ Detach"), AutoSize = true, Dock = DockStyle.Right, Visible = false };
    readonly Panel detachGap = new() { Width = 6, Dock = DockStyle.Right, Visible = false };
    /// <summary>Docked: Detach shows and no room is kept for the pop-up's ✕.</summary>
    public bool Docked
    {
        set { Detach.Visible = detachGap.Visible = value; titleRow.Padding = new Padding(0, 0, value ? 0 : Ui.S(40), 0); }
    }
    /// <summary>"Reset" was clicked: back to the default look (an item: its category's; a category: the starting one).</summary>
    public event Action? ResetClicked;
    readonly Panel sameHint =new() { Dock = DockStyle.Top, Height = 0, Visible = false }; // (gone: the look is always editable)
    /// <summary>It follows the look above it (category / item): the first change makes it its own.</summary>
    bool follows;
    /// <summary>The look settings (the main window reads <see cref="StyleEditor.Value"/> on <see cref="LookEdited"/>).</summary>
    public readonly StyleEditor Editor = new() { Dock = DockStyle.Top, Sketch = false, Compact = true };
    readonly Panel pickRow = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(0, 4, 0, 0) };
    readonly ComboBox pick = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    /// <summary>The 3D preview (the main window shows the item in it).</summary>
    public readonly ModelView View = new() { Dock = DockStyle.Fill, ShowParts = false };
    readonly Panel body = new() { Dock = DockStyle.Fill };
    readonly Label empty = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray, Padding = new Padding(24), UseMnemonic = false };
    bool loading;

    /// <summary>The "Same as ... / Own look" row (dev: the tour's pictures).</summary>
    internal Control SwitchRow => switchRow;

    /// <summary>The look settings were changed.</summary>
    public event Action? LookEdited;
    /// <summary>"Own look" (true) or "Same as ..." (false) was picked.</summary>
    public event Action<bool>? OwnSwitched;
    /// <summary>The tick was clicked: true = light it up.</summary>
    public event Action<bool>? TickSwitched;
    /// <summary>Another item was picked to preview a category's look on.</summary>
    public event Action<Entry>? PreviewPicked;

    public LookPanel()
    {
        tick.Font = new Font(Loc.UiFont, 9.5f, FontStyle.Bold);
        switchRow.Controls.AddRange(new Control[] { followText, backLink });
        pickRow.Controls.Add(pick);
        // as wide as its text (a fixed 80 px cut German "Vorschau an:" to "Vorschau"; found by --uicheck)
        pickRow.Controls.Add(new Label { Text = Tr("Preview on:"), Dock = DockStyle.Left, AutoSize = true, MinimumSize = new Size(80, 0), Padding = new Padding(0, 0, 6, 0), TextAlign = ContentAlignment.MiddleLeft });
        Arrange();
        View.Settings = scroll;
        // the preview is the full 3D view (no separate big window); "Hide settings" gives it the whole pop-up
        View.MakeFull();
        View.AddToolAction(() => settingsHidden ? Tr("Show settings") : Tr("Hide settings"), () =>
        {
            settingsHidden = !settingsHidden;
            scroll.Visible = !settingsHidden;
            FitPreview();
        }, Tr("Give the whole pop-up to the 3D view (and back)"));
        Controls.Add(body);
        Controls.Add(empty);
        Padding = new Padding(8, 4, 4, 4);
        Load += (_, _) => Editor.FitHeight();
        Editor.HeightChanged += (_, _) => { scroll.PerformLayout(); WantedHeightChanged?.Invoke(); FitPreview(); }; // a card opened / closed
        body.Resize += (_, _) => FitPreview();
        View.CutoutKnown += c => Editor.Cutout = c;

        Editor.Changed += (_, _) =>
        {
            if (loading) return;
            if (follows)
            {
                // the first change: it gets its own look (a copy of the one it used), then the change goes into it
                var edited = Editor.Value;
                var layer = Editor.PickedLayer; // the reload below shows the old look first, which drops a just-added layer's pick
                OwnSwitched?.Invoke(true);
                loading = true;
                Editor.Value = edited;
                Editor.PickedLayer = layer;
                loading = false;
            }
            LookEdited?.Invoke();
        };
        backLink.LinkClicked += (_, _) => OwnSwitched?.Invoke(false);
        reset.Click += (_, _) => ResetClicked?.Invoke();
        resetTips.SetToolTip(reset, Tr("Back to the default look: an item goes back to its category's look, a category to ESP Maker's starting look. Ctrl+Z undoes it."));
        tick.Click += (_, _) => TickSwitched?.Invoke(tick.CheckState != CheckState.Checked);
        pick.SelectedIndexChanged += (_, _) => { if (!loading && pick.SelectedItem is Entry e) PreviewPicked?.Invoke(e); };
    }

    readonly StayPanel scroll = new() { Dock = DockStyle.Fill, AutoScroll = true };

    /// <summary>Scrolls only when told to: a clicked control (a look picture, a button) gets the focus, and a plain
    /// panel then jumps to show it.</summary>
    sealed class StayPanel : Panel
    {
        protected override Point ScrollToControl(Control activeControl) => DisplayRectangle.Location;
    }

    bool hasTick, hasSwitch, hasPick, settingsHidden;

    /// <summary>The height that shows everything without scrolling (the pop-up grows to it when the screen has room).</summary>
    public int WantedHeight =>
        titleRow.Height + subRow.Height + (hasTick ? tick.Height : 0)
        + (hasSwitch ? switchRow.GetPreferredSize(new Size(Math.Max(Ui.S(100), header.ClientSize.Width), 0)).Height : 0)
        + Math.Max(Editor.Height, PreviewMin) + Padding.Vertical;

    /// <summary>The least height of the preview (it sits right of the settings, as tall as they are or more).</summary>
    static int PreviewMin => Ui.S(300);

    /// <summary>The settings column: as wide as the editor wants (look stack, 2026-11-15), the preview takes the rest;
    /// a narrow pop-up gives the settings all of it and the preview goes under them.</summary>
    void FitPreview()
    {
        header.Height = titleRow.Height + subRow.Height + (hasSwitch ? switchRow.GetPreferredSize(new Size(Math.Max(Ui.S(100), header.ClientSize.Width), 0)).Height : 0);
        int w = Math.Min(Editor.WantedWidthNow(), Math.Max(Ui.S(300), body.Width - Ui.S(320)));
        if (scroll.Width != w) scroll.Width = w;
        // the editor follows (it stayed at the old width when this ran inside its own layout: cut buttons in German)
        if (Editor.Width != scroll.ClientSize.Width && IsHandleCreated) BeginInvoke(() => scroll.PerformLayout());
    }

    /// <summary>Title, "Own look · use ... again" (across the top, over both columns).</summary>
    readonly Panel header = new() { Dock = DockStyle.Top };
    /// <summary>The preview and its "Preview on:" row, right of the settings.</summary>
    readonly Panel right = new() { Dock = DockStyle.Fill, Padding = new Padding(8, 0, 0, 0) };

    /// <summary><see cref="WantedHeight"/> may have changed (a card opened / closed, another look shown).</summary>
    public event Action? WantedHeightChanged;

    void Arrange()
    {
        // docked in this order: the last added sits on top (or outermost)
        title.Dock = DockStyle.Fill;
        titleRow.Controls.Add(title);
        titleRow.Controls.Add(reset);
        titleRow.Controls.Add(detachGap);
        titleRow.Controls.Add(Detach);
        subRow.Controls.Add(sub);
        // the bar over the preview: [3D | Map · n] [+ Add to map / ● On your map ▾]
        viewBar.Controls.AddRange(new Control[] { viewSeg, mapButton });
        MapBox.DoubleClick += (_, _) => { if (onMap) MapClicked?.Invoke(); }; // not on your map: nothing to open there
        mapButton.Click += (_, _) => { if (onMap) MapMenuClicked?.Invoke(mapButton); else MapAddClicked?.Invoke(true); };
        viewSeg.Picked += i => { MapMode = i == 1; MapModeChanged?.Invoke(MapMode); ShowMapView(); };
        foreach (var c in new Control[] { switchRow, tick, subRow, titleRow }) header.Controls.Add(c);
        scroll.Controls.Add(Editor);
        scroll.Controls.Add(sameHint);
        // settings on the left (they scroll), the preview fills the right (as in the look-stack mock-up)
        scroll.Dock = DockStyle.Left;
        View.Dock = DockStyle.Fill;
        pickRow.Dock = DockStyle.Top;
        right.Controls.Add(View);
        right.Controls.Add(MapBox);
        right.Controls.Add(pickRow);
        right.Controls.Add(viewBar);
        body.Controls.Add(right);
        body.Controls.Add(scroll);
        body.Controls.Add(header);
    }

    /// <summary>Nothing to edit here (a section or the overview is picked): just a hint.</summary>
    public void ShowEmpty(string text)
    {
        empty.Text = text;
        body.Visible = false;
        empty.Visible = true;
    }

    /// <param name="ticked">The tick to show; null = no tick (a category).</param>
    /// <param name="sameAs">"Same as Bosses" - the look it can follow; null = no switch (a category has its own look).</param>
    /// <param name="previewOn">Items to choose the preview from (a category); null = no choice.</param>
    /// <param name="pickOk">The pick-up ball can be set (Entry.CanPick).</param>
    public void ShowLook(string heading, string text, CheckState? ticked, string? sameAs, bool isOwn, Style look, bool icons3D, List<Entry>? previewOn,
                         bool pickOk = true, bool hitOk = false, bool mapOk = false)
    {
        loading = true;
        if (!mapOk) NoMap();
        title.Text = heading;
        sub.Text = text;
        tick.Visible = false; // gone (user, 2026-11-09): changing the look selects it - MainForm.LookEdited
        if (ticked is CheckState t) tick.CheckState = t;
        switchRow.Visible = sameAs != null;
        // sameAs comes as "Same as Bosses" / "Same as their categories"
        // (translated: strip the language's own "Same as" - the English prefix left "Wie Wackelpuppen" in German)
        // ("{0}と同じ": the name can sit anywhere in the pattern)
        string[] around = Tr("Same as {0}").Split("{0}");
        string pre = around[0], post = around.Length > 1 ? around[1] : "";
        var parent = sameAs == null ? ""
                   : sameAs.Length > pre.Length + post.Length && sameAs.StartsWith(pre) && sameAs.EndsWith(post) ? sameAs[pre.Length..^post.Length]
                   : sameAs;
        var whose = sameAs == Tr("Same as their categories") || parent == "their categories" ? Tr("their categories' looks") : Tf("the {0} look", parent);
        follows = sameAs != null && !isOwn;
        // own look: "Own look" (user 2026-12-05: the "use the ... look again" link did what Reset look does - gone; Reset's
        // tooltip names the look it goes back to)
        followText.Text = follows ? Tf("Uses {0} - change anything to give it its own.", whose) : Tr("Own look");
        backLink.Visible = false;
        // on the line under the title, not a row of its own (user 2026-12-06: a big empty gap above the settings)
        switchRow.Visible = false;
        if (sameAs != null) sub.Text = text + "  ·  " + followText.Text;
        tips.SetToolTip(sub, sub.Text); // cut short in a narrow pop-up
        resetTips.SetToolTip(reset, Tr("Back to the default look: an item goes back to its category's look, a category to ESP Maker's starting look. Ctrl+Z undoes it.")
                                    + (sameAs != null ? "\n" + Tf("use {0} again", whose) : ""));
        Editor.Icons3D = icons3D;
        Editor.PickOk = pickOk;
        Editor.HitOk = hitOk;
        Editor.Value = look;
        Editor.Enabled = true;
        pickRow.Visible = previewOn is { Count: > 0 };
        pick.Items.Clear();
        if (previewOn != null) foreach (var e in previewOn) pick.Items.Add(e);
        loading = false;
        empty.Visible = false;
        body.Visible = true;
        if (pick.Items.Count > 0) pick.SelectedIndex = 0; // shows the first in the preview
        hasTick = false; hasSwitch = false; hasPick = pick.Items.Count > 0;
        WantedHeightChanged?.Invoke();
        FitPreview();
    }
}
