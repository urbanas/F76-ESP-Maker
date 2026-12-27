using static ItemFinder.Loc;

namespace ItemFinder;

/// <summary>The Raids rail button's window (user 2026-12-09; 2026-12-11 grouped into Objectives / Dangers, cards with switches
/// like Build &amp; save): the raid helpers, one line each
/// on what it does, and "show the areas in game". Changes apply at once (saved with the setup) and go in with the next
/// Build &amp; save.</summary>
public sealed partial class MainForm
{
    void OpenRaidHelpers()
    {
        using var f = Ui.Dialog(new Form
        {
            Text = Tr("Raid helpers"), StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimizeBox = false, MaximizeBox = false, ShowIcon = false, ShowInTaskbar = false, Font = Font,
        });
        var bold = new Font(Font, FontStyle.Bold);
        var big = new Font(Font.FontFamily, Font.Size + 3, FontStyle.Bold);
        const int TextWidth = 440, CardText = 360; // a card: icon, text, switch - about TextWidth + 40 wide
        var col = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(22, 16, 22, 12),
        };
        col.Controls.Add(new Label { Text = Tr("Gleaming Depths (raid)"), Font = big, AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 0, 4) });
        col.Controls.Add(new Label
        {
            Text = Tr("Changes go into your mod with the next Build & save."),
            AutoSize = true, MaximumSize = new Size(TextWidth + 40, 0), ForeColor = Ui.Muted, UseMnemonic = false, Margin = new Padding(0, 0, 0, 4),
        });
        var count = new Label { AutoSize = true, ForeColor = Ui.Muted, UseMnemonic = false, Margin = new Padding(0, 8, 0, 0) };
        void Count() => count.Text = Tf("{0} of {1} on", RaidHelpersOn(), RaidHelpers.Shown.Count)
                                     + " · " + Tr("goes in with Build & save");
        var cards = new List<OptionCard>();
        // two groups (user 2026-12-11): a heading, a line on what they do, then a card per helper with a switch
        foreach (var (group, heading, sub) in new[]
        {
            (RaidHelpers.Objectives, Tr("Objectives"), Tr("Easier to hit and to pick up.")),
            (RaidHelpers.Dangers, Tr("Dangers"), Tr("Easier to spot, in red.")),
        })
        {
            col.Controls.Add(new Label { Text = heading.ToUpperInvariant(), Font = bold, ForeColor = Ui.Accent, AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 8, 0, 0) });
            col.Controls.Add(new Label { Text = sub, AutoSize = true, ForeColor = Ui.Muted, UseMnemonic = false, Margin = new Padding(0, 1, 0, 0) });
            foreach (var (id, _, stage, title, text, glyph) in RaidHelpers.Shown.Where(h => h.Group == group))
            {
                bool fuel = id == RaidHelpers.Fuel;
                bool look = RaidHelpers.LookEntries.ContainsKey(id);
                if (fuel && FuelEntry() == null) continue; // no game index yet
                if (look && !LookHelperEntries(id).Any()) continue;
                var card = new OptionCard(title, CardText, new Size(30, 30), glyph)
                {
                    Checked = fuel ? FuelHelperOn() : look ? LookHelperOn(id) : project.RaidHelpers.Contains(id),
                    Margin = new Padding(0, 6, 0, 0), AccessibleName = stage + " " + title,
                };
                card.Switch.AccessibleName = stage + " " + title;
                card.AddLine(stage, Ui.Accent);
                card.AddLine(text);
                card.Toggled += () =>
                {
                    bool on = card.Checked;
                    if (fuel) SetFuelHelper(on);
                    else if (look) SetLookHelper(id, on);
                    else if (on) project.RaidHelpers.Add(id); else project.RaidHelpers.Remove(id);
                    Save();
                    Count();
                    ShowRaidsBadge();
                };
                cards.Add(card);
                col.Controls.Add(card);
            }
            if (group != RaidHelpers.Objectives) continue;
            // the objectives' hit areas drawn in game: a switch like the cards', under them
            var showRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 8, 0, 6), Cursor = Cursors.Hand };
            var show = new Toggle { Checked = project.RaidShowAreas, Margin = new Padding(0, 1, 8, 0), AccessibleName = Tr("Show the hit areas in game (faint blue)") };
            var showText = new Label { Text = Tr("Show the hit areas in game (faint blue)"), AutoSize = true, UseMnemonic = false, Margin = Padding.Empty };
            showRow.Controls.Add(show);
            showRow.Controls.Add(showText);
            var tip = new ToolTip();
            foreach (Control c in new Control[] { showRow, show, showText })
                tip.SetToolTip(c, Tr("For checking where to aim: the bigger hit areas are drawn see-through in game. The fuel's pick-up zone shows if its look draws it (Pick up from afar)."));
            show.Toggled += () => { project.RaidShowAreas = show.Checked; Save(); };
            foreach (Control c in new Control[] { showRow, showText }) c.Click += (_, _) => { show.Checked = !show.Checked; project.RaidShowAreas = show.Checked; Save(); };
            col.Controls.Add(showRow);
        }
        col.Controls.Add(new Panel { Height = 1, Width = TextWidth + 40, BackColor = Ui.Line, Margin = new Padding(0, 10, 0, 0) });
        var foot = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 14, 0, 0), Width = TextWidth + 40 };
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var close = new Button { Text = Tr("Close"), AutoSize = true, DialogResult = DialogResult.OK, Anchor = AnchorStyles.Right };
        foot.Controls.Add(count, 0, 0);
        foot.Controls.Add(close, 1, 0);
        foot.MinimumSize = new Size(TextWidth + 40, 0);
        col.Controls.Add(foot);
        Count();
        f.Shown += (_, _) => { foreach (var c in cards) c.Restyle(); }; // the cards' colours after the dialog is themed
        f.Controls.Add(col);
        f.AcceptButton = close;
        f.CancelButton = close;
        f.ShowDialog(this);
    }

    /// <summary>The Raids button's badge: how many helpers are on.</summary>
    void ShowRaidsBadge() => raidsButton.Set(Tr("Raid helpers"), RaidHelpersOn(), false);

    int RaidHelpersOn() => project.RaidHelpers.Count(id => id != RaidHelpers.Fuel && !RaidHelpers.LookEntries.ContainsKey(id) && RaidHelpers.Shown.Any(h => h.Id == id))
                           + (FuelHelperOn() ? 1 : 0) + RaidHelpers.LookEntries.Keys.Count(LookHelperOn);

    /// <summary>A red-look helper's items (RaidHelpers.LookEntries) with their category; none before the game index is read.</summary>
    List<(Entry Entry, Category Cat)> LookHelperEntries(string id) =>
        RaidHelpers.LookEntries[id].SelectMany(eid => cats.SelectMany(c => c.Entries.Where(e => e.Id == eid).Select(e => (e, c))).Take(1)).ToList();

    /// <summary>The entry and the ones sharing its models (they light up together, so they all get the red look).</summary>
    IEnumerable<(Entry Entry, Category Cat)> WithTwinLooks(Entry e, Category c) =>
        twins.GetValueOrDefault(e.Id, new()).SelectMany(t => cats.Where(k => k.Entries.Contains(t)).Take(1).Select(k => (t, k))).Prepend((e, c));

    /// <summary>A red-look helper is on = it is ticked and its items are ticked with a red look (unticking one by hand turns it off).</summary>
    bool LookHelperOn(string id) => project.RaidHelpers.Contains(id) && LookHelperEntries(id) is { Count: > 0 } all
                                    && all.All(x => project.Selected.Contains(x.Entry.Id) && RaidHelpers.Painted(id, project.StyleOf(x.Entry, x.Cat)));

    /// <summary>Red-look helpers (user 2026-12-11): on = tick the items (TickWithTwins) and make their looks red (the rest of
    /// the look stays as it is now); off = take back only what turning it on did: the look it had before (Project.RaidLooks),
    /// or none if the helper made it ("look:&lt;id&gt;"), and the tick if the helper ticked it ("tick:&lt;id&gt;").</summary>
    void SetLookHelper(string id, bool on)
    {
        var items = LookHelperEntries(id);
        if (on)
        {
            project.RaidHelpers.Add(id);
            foreach (var (e, c) in items)
            {
                if (!project.Selected.Contains(e.Id)) { TickWithTwins(e, true); project.RaidAdded.Add("tick:" + e.Id); }
                foreach (var (t, tc) in WithTwinLooks(e, c))
                {
                    var st = project.StyleOf(t, tc).Clone();
                    if (RaidHelpers.Painted(id, st) && project.Overrides.ContainsKey(t.Id)) continue; // already red: nothing to take back
                    if (project.Overrides.TryGetValue(t.Id, out var own)) { if (!project.RaidLooks.ContainsKey(t.Id)) project.RaidLooks[t.Id] = own.Clone(); }
                    else project.RaidAdded.Add("look:" + t.Id);
                    RaidHelpers.Paint(id, st);
                    project.Overrides[t.Id] = st;
                    project.RecipeLooks.Remove(t.Id);
                }
            }
        }
        else
        {
            project.RaidHelpers.Remove(id);
            foreach (var (e, c) in items)
            {
                foreach (var (t, _) in WithTwinLooks(e, c))
                {
                    if (project.RaidAdded.Remove("look:" + t.Id)) project.Overrides.Remove(t.Id);
                    else if (project.RaidLooks.Remove(t.Id, out var old)) project.Overrides[t.Id] = old;
                }
                if (project.RaidAdded.Remove("tick:" + e.Id)) TickWithTwins(e, false);
            }
        }
        RefreshCategoryCounts();
        FillList(true);
        ShowInspector();
    }

    /// <summary>UI test (--uitest): the red-look helpers tick and paint, and unticking takes back only what they did.</summary>
    internal void RaidLookHelpersTest(Action<bool, string> check)
    {
        project = Project.Fresh();
        foreach (var (id, ids) in RaidHelpers.LookEntries) check(LookHelperEntries(id).Count == ids.Length, id + ": its items are in the index");
        var (stalker, stalkerCat) = LookHelperEntries(RaidHelpers.Stalkers)[0];
        SetLookHelper(RaidHelpers.Stalkers, true);
        check(LookHelperOn(RaidHelpers.Stalkers) && project.Selected.Contains(stalker.Id), "Stalkers on: ticked and red");
        var st = project.StyleOf(stalker, stalkerCat);
        check(st.GlowFx.Walls && st.Glow, "Stalkers: glow through walls");
        check(WithTwinLooks(stalker, stalkerCat).Count() > 1 && WithTwinLooks(stalker, stalkerCat).All(x => RaidHelpers.Painted(RaidHelpers.Stalkers, project.StyleOf(x.Entry, x.Cat))),
              "Stalkers: the Event enemies copy is red too");
        var all = cats.SelectMany(c => c.Entries).ToList();
        var miner = all.FirstOrDefault(e => e.Id == RaidHelpers.MoleMiner);
        check(miner != null && !miner.Models.Any(stalker.Models.Contains) && !project.Selected.Contains(miner.Id) && !project.Overrides.ContainsKey(miner.Id),
              "Stalkers on: regular mole miners not ticked, not painted");
        SetLookHelper(RaidHelpers.Stalkers, false);
        check(project.Selected.Count == 0 && project.Overrides.Count == 0 && project.RaidAdded.Count == 0 && project.RaidLooks.Count == 0 && project.RaidHelpers.Count == 0,
              "Stalkers off: nothing left behind");
        // setups from before 12, where the helper took the mole miners along
        var red0 = new Style(); RaidHelpers.Paint(RaidHelpers.Stalkers, red0);
        foreach (bool hadOwn in new[] { false, true })
        {
            project = new Project { Version = 11 };
            project.RaidHelpers.Add(RaidHelpers.Stalkers);
            project.Selected.UnionWith(new[] { stalker.Id, RaidHelpers.MoleMiner });
            project.Overrides[stalker.Id] = red0.Clone(); project.Overrides[RaidHelpers.MoleMiner] = red0.Clone();
            if (hadOwn) project.RaidLooks[RaidHelpers.MoleMiner] = new Style { GlowColor = "#99C514" };
            else project.RaidAdded.UnionWith(new[] { "tick:" + stalker.Id, "look:" + RaidHelpers.MoleMiner });
            MigrateSetup(all);
            check(project.Selected.Contains(RaidHelpers.MoleMiner) == hadOwn && project.Overrides.GetValueOrDefault(RaidHelpers.MoleMiner)?.GlowColor == (hadOwn ? "#99C514" : null)
                  && LookHelperOn(RaidHelpers.Stalkers), "old setup, mole miners " + (hadOwn ? "ticked before: their own look is back" : "ticked by the helper: unticked again"));
        }
        project = Project.Fresh();

        var (ml, mlCat) = LookHelperEntries(RaidHelpers.DrillWeapons)[0];
        TickWithTwins(ml, true);
        var own = project.StyleOf(ml, mlCat).Clone(); own.GlowColor = "#0000FF"; own.GlowOpacity = 77;
        project.Overrides[ml.Id] = own;
        SetLookHelper(RaidHelpers.DrillWeapons, true);
        var red = project.StyleOf(ml, mlCat);
        check(LookHelperOn(RaidHelpers.DrillWeapons) && red.GlowOpacity == 77, "drill weapons on: red, the rest of an own look kept");
        TickWithTwins(LookHelperEntries(RaidHelpers.DrillWeapons)[1].Entry, false);
        check(!LookHelperOn(RaidHelpers.DrillWeapons), "a weapon unticked by hand: the helper shows off");
        SetLookHelper(RaidHelpers.DrillWeapons, true);
        SetLookHelper(RaidHelpers.DrillWeapons, false);
        check(project.Selected.Contains(ml.Id) && project.Overrides.GetValueOrDefault(ml.Id)?.GlowColor == "#0000FF",
              "drill weapons off: the launcher ticked before keeps its tick and its own look");
        check(!project.Selected.Contains(LookHelperEntries(RaidHelpers.DrillWeapons)[1].Entry.Id) && project.RaidAdded.Count == 0 && project.RaidLooks.Count == 0,
              "drill weapons off: the gauntlet the helper ticked is unticked");
        project = Project.Fresh();
        SetFuelHelper(true);
        var fuelLook = FuelEntry() is { } fuel ? project.StyleOf(fuel.Entry, fuel.Cat) : null;
        check(FuelHelperOn() && fuelLook is { PickRange: 30, PickShow: true, PickRimOnly: true, PickStrength: 5 }, $"fuel canisters on: a 30 m ring at 5 % (now {fuelLook?.PickStrength} %)");
        SetFuelHelper(false);
        check(!FuelHelperOn() && project.Selected.Count == 0 && project.Overrides.Count == 0, "fuel canisters off: nothing left behind");
        project = Project.Fresh();
        Save();
    }

    /// <summary>The Fuel Canister item (Gleaming Depths), or null before the game index is read.</summary>
    (Entry Entry, Category Cat)? FuelEntry()
    {
        foreach (var c in cats.Where(c => c.Name == RaidHelpers.FuelCategory))
            foreach (var e in c.Entries)
                if (e.Models.Any(m => string.Equals(m, RaidHelpers.FuelModel, StringComparison.OrdinalIgnoreCase))) return (e, c);
        return null;
    }

    /// <summary>The Fuel canisters helper is on = the Fuel Canister item is ticked and its look has a pick-up zone.</summary>
    bool FuelHelperOn() => FuelEntry() is { } f && project.Selected.Contains(f.Entry.Id) && project.StyleOf(f.Entry, f.Cat).PickRange > 0;

    /// <summary>Fuel canisters helper (user 2026-12-09): on = tick the Fuel Canister item and give its look a 30 m pick-up mat
    /// in the colour it has now; off = take back only what turning it on did (RaidAdded).</summary>
    void SetFuelHelper(bool on)
    {
        if (FuelEntry() is not { } f) return;
        var (e, c) = f;
        string tick = "tick:" + e.Id, look = "look:" + e.Id;
        if (on)
        {
            if (!project.Selected.Contains(e.Id)) { TickWithTwins(e, true); project.RaidAdded.Add(tick); }
            if (!project.Overrides.ContainsKey(e.Id)) project.RaidAdded.Add(look);
            var st = project.StyleOf(e, c).Clone();
            if (st.PickRange <= 0)
            {
                st.PickRange = RaidHelpers.FuelRange;
                st.PickMat = true;
                st.PickThickness = RaidHelpers.FuelThickness;
                // a ring on the ground shows how far the zone reaches (user 2026-12-11: the window says so)
                st.PickShow = true;
                st.PickRimOnly = true;
                st.PickStrength = RaidHelpers.FuelStrength; // faint (user 2026-12-27; a zone's own default is 25)
            }
            project.Overrides[e.Id] = st;
            project.RecipeLooks.Remove(e.Id);
        }
        else
        {
            if (project.RaidAdded.Contains(look)) project.Overrides.Remove(e.Id);
            else if (project.Overrides.TryGetValue(e.Id, out var st)) st.PickRange = 0;
            if (project.RaidAdded.Contains(tick)) TickWithTwins(e, false);
            project.RaidAdded.Remove(tick);
            project.RaidAdded.Remove(look);
        }
        RefreshCategoryCounts();
        FillList(true);
        ShowInspector();
    }
}
