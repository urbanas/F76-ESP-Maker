using static ItemFinder.Loc;
using System.Globalization;

namespace ItemFinder;

/// <param name="TextureArchive">The second archive with the game textures this mod replaces (null: none) - the game
/// only takes replacements of its own textures from a texture archive.</param>
/// <param name="Brightened">Game materials this mod replaces with brighter ones.</param>
/// <param name="MapArchive">The Pip-Boy map as a mod of its own ("X - Map.ba2"; null: none) - turned off / deleted on its own.</param>
/// <param name="ModBuilt">False: only the map was built (Archive was not written).</param>
public sealed record BuildResult(string Archive, int Models, int Failed, List<string> Conflicts, string? TextureArchive = null, int Brightened = 0, string? MapArchive = null, bool ModBuilt = true);

/// <summary>Turns the ticked entries into one general BA2: patched models + the colour materials they use.</summary>
public static class Builder
{
    /// <param name="mapFile">Where the Pip-Boy map goes (its own name, MapArchiveFor); null = next to the mod with the setup's map name.</param>
    /// <param name="everyAngle">Settings.XrayAngles: X-ray glow stays when the game would skip the item as hidden.</param>
    /// <param name="everyAngleEnemies">Settings.XrayEnemies: the same for the models listed under ENEMIES, wherever they were ticked.</param>
    public static BuildResult Build(Project project, List<Category> cats, GameData game, string outFile, Action<string> log, string? mapFile = null, bool everyAngle = false, bool everyAngleEnemies = false)
    {
        mapFile ??= MapArchiveFor(outFile, project);
        project = Json.Clone(project); // the UI stays usable while building; never read a set that is being changed
        var tplEntry = game.Find(Materials.Template) ?? throw new FileNotFoundException("The game's AmbDefaultFX.bgem was not found");
        var template = tplEntry.Archive.ReadFile(tplEntry);

        var enemyModels = cats.Where(c => c.Section == "ENEMIES").SelectMany(c => c.Entries).SelectMany(e => e.Models).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string Path, byte[] Data)>();
        var replaced = new List<TextureOut>(); // the game's own textures, replaced
        var materials = new Dictionary<string, byte[]>();
        var done = new Dictionary<string, string>(); // model -> entry name that claimed it
        // hidden outfits all become the same bare body: read and patch it once per look (a body mod's body can be
        // 11 MB - 330 copies made the build take very long, user 2026-11-21)
        var bareCache = new Dictionary<(string Src, string Archive, PatchOptions Opts), (PatchResult R, bool FellBack, bool RawBody)>();
        var conflicts = new List<string>();
        var cutouts = new Dictionary<string, Cut>(); // game material -> how its glow must be made
        var masks = new Dictionary<string, bool[,]>(); // 3D icon shapes
        var brightened = new Dictionary<string, byte[]>(); // game material -> its brighter copy
        var labels = new Dictionary<string, float>(); // label texture -> its width / height
        int failed = 0;

        // when the same model is ticked twice, an entry with its own colours wins (then one with its own default colour), then junk under its main component and
        // shared robot parts under their robot, not the boss; otherwise category order
        var work = cats.SelectMany(c => c.Entries.Where(e => project.Selected.Contains(e.Id)).Select(e => (Cat: c, Entry: e)))
                       .OrderBy(x => project.Overrides.ContainsKey(x.Entry.Id) || project.PartLooks.ContainsKey(x.Entry.Id) ? 0
                                     // then a row with its own default colour (a Nuked flora plant in its flux colour) over its
                                     // twin in Plants (all), which is ticked with it
                                     : x.Entry.Colour != null ? 1 : 2)
                       // dedicated categories before the catch-all lists that happen to share a model (Clean Surgical Tools is
                       // the paper bag: its white junk look won and the loot bags never showed their own - user, 2026-11-10)
                       .ThenBy(x => CatchAll(x.Cat) ? 1 : 0)
                       .ThenBy(x => x.Entry.JunkCopy || x.Entry.LinkParts && x.Cat.Name == Enemies.Bosses ? 1 : 0).ToList();
        // models a Bright look keeps without X-ray: another Bright look on the same model drops its X-ray too. The Plants
        // preset gives the twins (Nuked flora, Aid & food) their own copy of Bright; those go first (own look), so turning
        // X-ray off in Plants did nothing (Nexus report "bright always comes with xray", 2026-11-19)
        var brightNoXray = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (cat, e) in work)
        {
            var st = project.StyleOf(e, cat);
            var partLooks = project.PartLooks.GetValueOrDefault(e.Id);
            foreach (var model in project.ModelsOf(e))
                if ((partLooks?.GetValueOrDefault(model) ?? st) is { Brighten: true, Glow: false } lk && !lk.GlowFx.Walls)
                    brightNoXray.Add(@"meshes\" + model);
        }
        // raid helpers (Raids window): bigger hit areas / pick-up zone on their models, on top of any look the model gets
        PatchOptions WithHelpers(PatchOptions o, string model)
        {
            foreach (var h in RaidHelpers.For(project, model))
                switch (h.Kind)
                {
                    case "pole" when o.HitPole == null:
                        o = o with { HitPole = new Hitbox.Pole(h.Bone, h.Height, h.Lean, h.Radius),
                                     HitShowMaterial = project.RaidShowAreas ? Icon3DMaterial(RaidHelpers.ShowColour, true, 30, template, materials) : null };
                        break;
                    case "box":
                        o = o with { HitBox = new Hitbox.Box(h.Body, h.Margin, h.Front, h.Back, h.Top, h.Bottom, h.Layer), HitBoxNode = h.DrawNode,
                                     HitShowMaterial = project.RaidShowAreas ? Icon3DMaterial(RaidHelpers.ShowColour, false, 100, template, materials) : null };
                        break;
                    case "pickup" when o.PickRange <= 0 || o.PickDonor == null: // (rules only) a look's own pick-up zone wins
                        o = o with { PickRange = h.Range, PickDonor = PickDonor(game), PickMat = true, PickRimOnly = true, PickHeight = h.Thickness,
                                     PickCycle = Reveal(model), Reveal = Reveal(model) };
                        break;
                }
            return o;
        }
        foreach (var (cat, e) in work)
            {
                var st = project.StyleOf(e, cat);
                var partLooks = project.PartLooks.GetValueOrDefault(e.Id);
                bool pickOk = !e.NoIcon && Pickup.Allowed(cat.Name, e.Id); // the pick-up ball only on things you pick up (rules.json pickup)
                if (!Shows(st) && partLooks is not { Count: > 0 })
                {
                    // "show nothing" still claims the models, so a linked twin in another category (e.g. the same
                    // bobblehead under Aid & food) doesn't light them up in its own colours
                    foreach (var m in e.Models) done.TryAdd(@"meshes\" + m, Tf("{0} in {1} (set to show nothing)", e.Shown, cat.Shown));
                    log(Tf("  {0}: glow and beam are both off - left as in the game", e.Shown));
                    continue;
                }
                // what a look puts on a model (the entry's look, or a part's own)
                PatchOptions Options(Style s, bool main, string model)
                {
                    string? beamMat = s.Beam ? BeamMaterial(s, template, materials, files) : null;
                    // the arrow is a solid shape: the 3D-icon material (shaded by its vertex colours)
                    string? arrowMat = s.Arrow ? Icon3DMaterial(s.ArrowColour, s.ArrowFx.Walls, 100, template, materials) : null;
                    // animated objects (first aid kits, wall safes, ammo boxes: skinned, not creatures) showed no outline in
                    // game, only a fill (2026-11-05) - they get the fill whatever the look says
                    Style? filled = s.GlowFill || e.NoIcon ? null : s.Clone();
                    if (filled != null) filled.GlowFill = true;
                    // a "brightGlow" plant keeps its wind data in the vertex alpha: on the glow copy that made it see-through
                    // (Razorgrain showed nothing in game) - its copy goes without vertex colours
                    Func<GlowPart, GlowMat?>? glowFor = s.Glow ? part => GlowFor(part.Skinned && filled != null ? filled : s, part, game, template, materials, cutouts, files) is GlowMat gm
                                                                         ? gm with { NoVertexColors = gm.NoVertexColors || BreaksBright(part.Material), Lift = !s.GlowFx.Walls } : null
                                                      : s.ShowsOwnXray ? part => XrayFor(part, s.XrayScale, game, template, materials) : null;
                    var chosen = Icons.Get(s.Icon);
                    bool use3D = e.NoIcon || s.Icon3D; // creatures can only show the 3D shape
                    string? iconMat = main && !use3D && chosen != null ? IconMaterial(s, chosen, template, materials, files) : null;
                    // the solid version always comes along: a flat icon on an animated model (fish, safes with lids,
                    // flairs) would be dropped by the game, so NifPatch uses the solid one there
                    bool[,]? mask = main && chosen != null ? (masks.TryGetValue(chosen.Id, out var mk) ? mk : masks[chosen.Id] = Icons.Mask(chosen)) : null;
                    string? icon3dMat = mask != null ? Icon3DMaterial(s.IconColour, s.IconFx.Walls, s.IconStrength, template, materials) : null;
                    var model3d = main && s.Has("icon") ? Models3D.Get(s.Icon) : null;
                    Mesh? modelMesh = model3d != null ? Models3D.MeshOf(model3d) : null;
                    if (modelMesh == null) model3d = null;
                    string? modelMat = model3d != null ? ModelMaterial(s, model3d, false, template, materials, files) : null;
                    // item copy: a small copy of the item's own shape
                    Mesh? copyMesh = main && s.Copy ? Models3D.FromItem(game, Models3D.MiniSource(game, e, model), project.KeepOtherMods) : null;
                    string? copyMat = copyMesh?.Texture != null ? CopyMaterial(s, copyMesh, template, materials, files)
                                    : copyMesh != null ? ModelMaterial(s, Models3D.Self, true, template, materials, files) : null;
                    string? labelMat = null;
                    float labelRatio = 0;
                    if (main && s.Label)
                    {
                        string text = s.LabelText.Trim().Length > 0 ? s.LabelText.Trim() : Icons.LabelText(e.LabelName);
                        if (s.LabelCategory) text = Icons.LabelText(cat.Name) + " · " + text;
                        (labelMat, labelRatio) = LabelMaterial(s, text, template, materials, files, labels);
                    }
                    static PartMotion? M(PartFx x, bool flow = false) => x.Moves || x.HideAfter > 0
                        ? new PartMotion(x.Pulse, x.Rainbow, x.Spin, x.Bob, flow && x.Flow, x.HideAfter, x.HideAfter > 0 ? x.BlinkOff : 0) : null;
                    var motion = s.Moves || s.Timed ? new Motion(s.Glow ? M(s.GlowFx) : null, M(s.BeamFx, true), M(s.IconFx), M(s.LabelFx), M(s.ArrowFx), M(s.CopyFx)) : null;
                    return new PatchOptions(glowFor, main ? beamMat : null, s.BeamLength, s.BeamWidth, e.Harvestable, iconMat, s.IconSize, mask, icon3dMat,
                                            modelMesh, modelMat,
                                            labelMat, s.LabelSize * labelRatio, s.LabelSize, s.Invisible && e.CanHide,
                                            motion, p => materials.TryGetValue(p, out var mb) ? Materials.BaseScale(mb) : 1f,
                                            s.Stack, main ? arrowMat : null, s.ArrowWidth, copyMesh, copyMat, s.CopySize, s.IconScale / 100f, s.CopyScale / 100f,
                                            PickRange: pickOk ? s.PickRange : 0, PickDonor: s.PickRange > 0 && pickOk ? PickDonor(game) : null,
                                            PickMat: s.PickMat, PickCycle: Reveal(model) /* the reveal's zone layout (the user-facing "comes and goes" option was scrapped 2026-12-10) */, PickRimOnly: s.PickRimOnly, PickHeight: s.PickThickness / 100f,
                                            PickShowMaterial: s.PickRange > 0 && pickOk && s.PickShow ? Icon3DMaterial(s.PickColour, true, Math.Clamp(s.PickStrength, 5, 100), template, materials) : null,
                                            PingRange: main ? s.PingRange : 0,
                                            PingMaterial: main && s.PingRange > 0 ? PingMaterial(s.GlowColor, template, materials, files) : null,
                                            HitPole: HitPoleOf(s, model),
                                            HitShowMaterial: HitPoleOf(s, model) != null && s.HitShow ? Icon3DMaterial(s.GlowColor, true, 30, template, materials) : null,
                                            Reveal: Reveal(model), EveryAngle: enemyModels.Contains(model) ? everyAngleEnemies : everyAngle);
                }
                // invisible enemies: their shimmer's gradient in the glow colour (a game texture: into the texture archive)
                if (e.Gradients != null && st.Glow)
                    foreach (var tex in e.Gradients.Where(t => !replaced.Any(r => r.Path == t)))
                    {
                        var img = Gradient(game, tex, st);
                        byte fmt = game.Find(tex) is { } orig && Dxgi.IsSrgb(orig.Format) ? Dxgi.B8G8R8A8Srgb : Dxgi.B8G8R8A8;
                        replaced.Add(new TextureOut(tex, img.Width, img.Height, fmt, Dxgi.MipsBgra(img)));
                        log(Tf("  {0}: {1} recoloured", e.Shown, tex));
                    }
                var models = project.ModelsOf(e);
                // the beam / icon go on the main model - or the first part left when that one was unticked
                var beamModels = e.BeamModels?.Where(models.Contains).ToHashSet();
                if (beamModels is { Count: 0 } && models.Count > 0) beamModels.Add(models[0]);
                foreach (var model in models)
                {
                    // a part with its own look carries its own beam / icon
                    var own = partLooks?.GetValueOrDefault(model);
                    var look = own ?? st;
                    var path = @"meshes\" + model;
                    if (look is { Brighten: true, Glow: false } && look.GlowFx.Walls && brightNoXray.Contains(path))
                    {
                        look = look.Clone();
                        look.GlowFx.Walls = false;
                    }
                    var ownMats = new Dictionary<string, string>();
                    if (look.Brighten && !done.ContainsKey(path))
                    {
                        (var treeColour, ownMats) = Brighten(e.Name, path, look, game, brightened, log);
                        if (treeColour is System.Drawing.Color tc)
                        {
                            look = TreeGlow(look, tc);
                            log(Tf("  {0}: Bright doesn't work on it in game, so it gets a Fill glow in its own colour instead", e.Shown));
                        }
                    }
                    if (!ChangesModel(look) && HitPoleOf(look, model) == null && ownMats.Count == 0 && RaidHelpers.For(project, model).Count == 0)
                    {
                        // Bright without X-ray claims the model too: a linked twin's look (the Plants preset gives the twins
                        // their own copy of Bright, X-ray on) put its X-ray back on (Nexus report 2026-11-19)
                        done.TryAdd(path, look.Brighten ? Tf("{0} in {1}", e.Shown, cat.Shown) : Tf("{0} in {1} (set to show nothing)", e.Shown, cat.Shown));
                        continue;
                    }
                    bool mainModel = own != null || beamModels == null || beamModels.Contains(model);
                    var opts = WithHelpers(Options(look, mainModel, model), model);
                    if (ownMats.Count > 0) opts = opts with { MaterialFor = m => ownMats.GetValueOrDefault(GameIndex.MaterialPath(m)) };
                    if (look.PickRange > 0 && pickOk && opts.PickDonor == null)
                        log(Tf("  {0}: no pickup range - the game's {1} can't be used ({2})", e.Shown, Pickup.DonorModel, PickDonorError ?? "?"));
                    if (done.TryGetValue(path, out var by)) { log(Tf("  {0}: {1} is also selected as {2} - that look is used", e.Shown, model, by)); continue; }
                    // a hidden worn outfit: the bare body / hands go in its place (the outfit model is the body under it too)
                    var srcPath = path;
                    string? bareModel = null;
                    if (e.HideAs(model, look) is string bare)
                    {
                        opts = opts with { Invisible = false };
                        if (bare.Length > 0) { srcPath = @"meshes\" + bare; bareModel = bare; log(Tf("  {0}: {1} - shown as {2}", e.Shown, model, bare)); }
                        else log($"  {e.Name}: {model} - kept visible (covers hair / head, which can't be shown instead)");
                    }
                    var winner = game.Find(srcPath);
                    var src = project.KeepOtherMods ? winner : game.FindOriginal(srcPath) ?? winner;
                    if (src == null) { log(Tf("  {0}: {1} not found in the game files - skipped", e.Shown, model)); failed++; continue; }
                    try
                    {
                        PatchResult r;
                        bool fellBack = false, rawBody = false;
                        var bareKey = (srcPath, src.Archive.FileName, opts);
                        if (bareModel != null && bareCache.TryGetValue(bareKey, out var hit)) (r, fellBack, rawBody) = hit;
                        else
                        {
                        var srcData = src.Archive.ReadFile(src);
                        try { r = NifPatch.Apply(srcData, opts); }
                        catch (Exception ex) when (bareModel != null && project.KeepOtherMods && src != game.FindOriginal(srcPath))
                        {
                            // a body mod's bare body / hands in a form this app can't change (EVB76, Summer Kissed Skin: Fallout 4
                            // models, version 130 - the game loads them): copied as it is. The original game body would wear
                            // that mod's skin materials, laid out for its own mesh - broken textures (user report 2026-11-20)
                            r = new PatchResult(srcData, 0, false, "");
                            rawBody = true;
                            log(Tf("  {0}: {1} from {2} copied unchanged ({3}) - no glow or marker on it", e.Shown, bareModel, src.Archive.FileName, ex.Message));
                        }
                        catch (Exception ex) when (game.FindOriginal(srcPath) is { } orig && orig != src)
                        {
                            // the other mod's file is gone (removed while the app was open) or in a form this app can't change
                            log(Tf("  {0}: couldn't use {1} from {2} ({3}) - using the original game model", e.Shown, bareModel ?? model, src.Archive.FileName, ex.Message));
                            r = NifPatch.Apply(orig.Archive.ReadFile(orig), opts);
                            fellBack = true;
                        }
                        if (bareModel != null) bareCache[bareKey] = (r, fellBack, rawBody);
                        }
                        if (winner != null && !winner.Archive.FileName.StartsWith("SeventySix - ", StringComparison.OrdinalIgnoreCase))
                            conflicts.Add(rawBody
                                ? Tf("{0}: {1} is the body from {2} - used as it is (this app can't add a highlight to it)", e.Shown, model, winner.Archive.FileName)
                                : project.KeepOtherMods && !fellBack
                                ? Tf("{0}: {1} is also changed by {2} - kept its changes and added the highlight on top", e.Shown, model, winner.Archive.FileName)
                                : fellBack
                                ? Tf("{0}: {1} is also changed by {2} - its version couldn't be read, so this starts from the original game model and replaces it", e.Shown, model, winner.Archive.FileName)
                                : Tf("{0}: {1} is also changed by {2} - started from the original game model instead, so this replaces that mod's version", e.Shown, model, winner.Archive.FileName));
                        files.Add((path, r.Data));
                        done[path] = Tf("{0} in {1}", e.Shown, cat.Shown);
                        var parts = new List<string>();
                        if (opts.GlowFor != null) parts.Add(r.GlowShapes > 0 ? Tf("glow on {0} part(s)", r.GlowShapes) : Tr("no parts to glow"));
                        if (ownMats.Count > 0) parts.Add($"bright ({ownMats.Count} material(s))");
                        if (r.Beam) parts.Add("beam");
                        if (r.Note.Length > 0) parts.Add(r.Note);
                        log($"  {e.Name}: {model} - {string.Join(", ", parts)}{(own != null ? " (own look)" : "")}");
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        log(Tf("  {0}: {1} could not be changed ({2}) - skipped", e.Shown, model, ex.Message));
                    }
                }
            }
        // raid helpers on models no ticked entry patched: the helper alone
        foreach (var model in RaidHelpers.Models(project))
        {
            var path = @"meshes\" + model;
            if (files.Any(x => x.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
            var src = project.KeepOtherMods ? game.Find(path) : game.FindOriginal(path) ?? game.Find(path);
            if (src == null) { log(Tf("  Raid helper: {0} not found in the game files - skipped", model)); failed++; continue; }
            try
            {
                var r = NifPatch.Apply(src.Archive.ReadFile(src), WithHelpers(new PatchOptions(null, null, 0, 0, false), model));
                files.Add((path, r.Data));
                log($"  Raid helper: {model} - {r.Note}");
            }
            catch (Exception ex)
            {
                failed++;
                log(Tf("  Raid helper: {0} could not be changed ({1}) - skipped", model, ex.Message));
            }
        }
        if (files.Count == 0 && replaced.Count == 0 && brightened.Count == 0) throw new InvalidOperationException(Tr("Nothing to build - select at least one item that has glow or beam on."));
        var mapTexture = MapTexture(project, cats, game, mapFile, log);
        files.AddRange(materials.Select(kv => (kv.Key, kv.Value)));
        files.AddRange(brightened.Select(kv => (kv.Key, kv.Value)));
        files.Add((Importer.SetupPath, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(SavedSetup(project, cats), Json.Options))); // for Import
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        Ba2Writer.WriteGeneral(outFile, files);
        var texFile = TextureArchive(outFile);
        if (replaced.Count > 0) Ba2Writer.WriteTextures(texFile, replaced);
        else if (File.Exists(texFile)) File.Delete(texFile); // an earlier build's: no longer part of this one
        var mapBuilt = WriteMap(mapFile, mapTexture, project, cats);
        return new BuildResult(outFile, files.Count(f => f.Path.EndsWith(".nif")), failed, conflicts, replaced.Count > 0 ? texFile : null, brightened.Count,
                               mapBuilt);
    }

    /// <summary>Only the map (mapFile = "&lt;map name&gt; - Map.ba2"; Build & save with the ESP mod switched off, user
    /// 2026-12-08): the mod's own archives are left as they are. MapArchive null = nothing on the map (an old map stays).</summary>
    public static BuildResult BuildMap(Project project, List<Category> cats, GameData game, string mapFile, Action<string> log)
    {
        project = Json.Clone(project);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(mapFile))!);
        return new BuildResult(mapFile, 0, 0, new List<string>(), MapArchive: WriteMap(mapFile, MapTexture(project, cats, game, mapFile, log), project, cats), ModBuilt: false);
    }

    /// <summary>The spots of what is ticked on the Map page painted on the Pip-Boy map, each in its glow colour, with a
    /// legend (same rows and pins as the Map page); null = nothing to mark.</summary>
    static TextureOut? MapTexture(Project project, List<Category> cats, GameData game, string mapFile, Action<string> log)
    {
        if (!project.PipBoyMap || GameIndex.Current is not GameIndex gi) return null;
        var ws = WorldSpots.Load(game, gi, log);
        var catOf = new Dictionary<Entry, Category>();
        foreach (var c in cats)
            foreach (var e in c.Entries.SelectMany(MapLeaves).Where(e => project.MapShown.Contains(e.Id))) // picked or only on the map
                catOf.TryAdd(e, c);
        var mapEntries = catOf.Keys.ToList();
        if (project.MapShown.Contains(WorldSpots.GenericId)) mapEntries.Add(WorldSpots.GenericEntry());
        var items = MapItem.Make(mapEntries, e => project.MapDot(e, catOf.TryGetValue(e, out var ec) ? Materials.Parse(project.StyleOf(e, ec).GlowColor) : WorldSpots.GenericColour),
                                 e => ws.For(e, gi),
                                 e => project.MapIcon(e, catOf.TryGetValue(e, out var ic) ? CatIcons.KindOf(ic) : "target"), e => project.MapIcons.ContainsKey(e.Id),
                                 es => ws.For(es, gi), project.MapNoRandom)
                           .Where(i => i.Pins.Count > 0).ToList();
        int pins = items.Sum(i => i.Pins.Count);
        if (pins == 0 || MapView.LoadPaperMap(game) is not Bitmap paper)
        {
            log(pins == 0 ? Tr("Pip-Boy map: nothing ticked on the Map page is placed in the world - map left as it is") : Tr("Pip-Boy map: the game's map picture was not found - map left as it is"));
            return null;
        }
        // UniMap in the game: a page of its own in UniMap's map books, the game's map stays as it is
        bool uniMap = UniMap.Installed(game.DataFolder);
        TextureOut map;
        using (paper) map = PipBoyMap.Make(paper, items, uniMap ? UniMap.TexturePath(MapStem(mapFile)) : null);
        log(Tf("Pip-Boy map: {0:N0} points marked", pins));
        if (uniMap) log(Tr("Pip-Boy map: UniMap is installed - the map is a page in UniMap's \"ESP Maker\" map book (the game's own map stays as it is)."));
        return map;
    }

    /// <summary>Writes the map when there is one. No map (switched off, or nothing placed): a map built earlier stays in the
    /// game - the map and the ESP mod are built apart (user 2026-12-24: building the mod alone took the map away).</summary>
    static string? WriteMap(string mapFile, TextureOut? map, Project project, List<Category> cats)
    {
        // the map: its own small mod (user 2026-12-05: it is often wanted only for a while - the mod manager turns it
        // off or deletes it without touching the glow). The marker texture makes it ESP Maker's own (GameData.IsOwn).
        // The setup goes in too, so a map built on its own can be imported again (user report 2026-12-24).
        if (map != null)
            Ba2Writer.WriteTextures(mapFile, new List<TextureOut>
            {
                map, new TextureOut(@"textures\itemfinder\pipboymap.dds", 4, 4, 71, new() { new byte[8] }),
                Importer.SetupTexture(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(SavedSetup(project, cats, withMap: true), Json.Options))
            });
        return map != null ? mapFile : null;
    }

    /// <summary>An entry, or the entries a grouped row stands for (the map works per single entry).</summary>
    static IEnumerable<Entry> MapLeaves(Entry e) => e.Group == null ? new[] { e } : e.Group.SelectMany(MapLeaves);

    /// <summary>The setup stored in the archive: only what the ticked items use - looks, parts and category looks of
    /// unticked items stay out (bug report 2026-11-07: they showed up in setup.json).</summary>
    /// <summary>A list of everything of a kind (junk, aid, CAMP items, plants, outfits, Everything else): on a shared
    /// model it gives way to a category made for that thing (plans, loot bags, loot spots, events, enemies...).</summary>
    public static bool CatchAll(Category c) =>
        c.Section is "JUNK" or Catalog.AllSection || c.Name is "Junk & misc" or "Aid & food" or "Plants (all)" or Catalog.CampItemsName
        || c.Name.StartsWith("All outfits", StringComparison.Ordinal);

    /// <param name="withMap">For the map archive: items only on the map keep their looks too (their dots take the glow colour).</param>
    static Project SavedSetup(Project project, List<Category> cats, bool withMap = false)
    {
        // only what this mod is built from: looks of unselected items, parts left out and categories none of the
        // selected items take their look from stay out (user report, 2026-11-09)
        var p = Json.Clone(project);
        var known = cats.SelectMany(c => c.Entries).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        p.Selected = p.Selected.Where(known.ContainsKey).ToHashSet();
        bool On(string id) => p.Selected.Contains(id) || withMap && p.MapShown.Contains(id);
        p.Overrides = p.Overrides.Where(kv => On(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        p.OffParts = p.OffParts.Where(kv => On(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        p.PartLooks = p.PartLooks.Where(kv => On(kv.Key) && known.ContainsKey(kv.Key))
                       .Select(kv => (kv.Key, Parts: kv.Value.Where(m => p.ModelsOf(known[kv.Key]).Contains(m.Key)).ToDictionary(m => m.Key, m => m.Value)))
                       .Where(x => x.Parts.Count > 0).ToDictionary(x => x.Key, x => x.Parts);
        p.RecipeLooks = p.RecipeLooks.Where(On).ToHashSet();
        // (map ids can be the single entries of a grouped row)
        var usedCats = cats.Where(c => c.Entries.Any(e => On(e.Id) && !p.Overrides.ContainsKey(e.Id)
                                                       || withMap && MapLeaves(e).Any(l => p.MapShown.Contains(l.Id) && !p.Overrides.ContainsKey(l.Id))))
                           .Select(c => c.Name).ToHashSet();
        p.CategoryStyles = p.CategoryStyles.Where(kv => usedCats.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return p;
    }

    /// <summary>Name label: its text picture (once per text) and a material per text and colour, like the icon's.</summary>
    static (string Material, float Ratio) LabelMaterial(Style st, string text, byte[] template, Dictionary<string, byte[]> mats,
                                                         List<(string Path, byte[] Data)> files, Dictionary<string, float> ratios)
    {
        string slug = new string(text.ToLowerInvariant().Select(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '_').ToArray());
        if (slug.Length > 24) slug = slug[..24];
        string key = $"{slug}_{Ba2Hash.Crc(text):x8}";
        var tex = Icons.LabelTexture(key);
        if (!ratios.TryGetValue(tex, out float ratio))
            using (var bmp = Icons.DrawLabel(text))
            {
                files.Add((tex, Icons.Dds(bmp)));
                ratios[tex] = ratio = bmp.Width / (float)bmp.Height;
            }
        var c = Materials.Parse(st.LabelColour);
        var path = $@"materials\itemfinder\label_{key}_{Key(Materials.Hex(c))}{(st.LabelFx.Walls ? "_x" : "")}{Pct(st.LabelStrength)}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Icon(template, c, st.LabelFx.Walls, Icons.LabelMaterialTexture(key), Top(st.LabelStrength));
        return (path, ratio);
    }

    /// <summary>Bright or Off look with X-ray (<see cref="Style.ShowsOwnXray"/>): a copy of the item's parts in their own
    /// colours that shows through walls, colour scale <paramref name="scale"/>.</summary>
    static GlowMat? XrayFor(GlowPart part, float scale, GameData game, byte[] template, Dictionary<string, byte[]> mats)
    {
        string tex = "";
        byte? cut = null;
        int at = part.Material.IndexOf(@"materials\", StringComparison.OrdinalIgnoreCase);
        string key = at >= 0 ? part.Material[at..] : part.Material.Length > 0 ? @"materials\" + part.Material : "";
        try
        {
            if (key.Length > 0 && game.Find(key) is { } entry)
            {
                var m = entry.Archive.ReadFile(entry);
                tex = Materials.Diffuse(m);
                if (m.Length > 0x2A && m[0x2A] != 0) cut = m[0x29]; // its own alpha test
            }
        }
        catch { }
        if (tex.Length == 0) tex = StripTextures(part.InlineTexture);
        if (tex.Length == 0) return null;
        if (part.Cutout && cut == null) cut = part.Threshold;
        int k = (int)Math.Round(scale * 1000);
        var path = $@"materials\itemfinder\xray3_{Ba2Hash.Crc(tex.ToLowerInvariant()):x8}_{k}{(cut is byte r ? "_c" + r : "")}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Xray(template, tex, cut, k / 1000f);
        return new GlowMat(path, cut ?? -1); // its own additive alpha block, as the working glows
    }

    /// <summary>The hit-area pole for this model (it has a weak spot and the look has the layer), or null.</summary>
    /// <summary>rules.json "revealModels" (raid deposit dummy canisters, 2026-12-09): NifPatch reveal - glow + pick-up zone
    /// hidden until the autoplay graph shows them; statics never run it. Dev: env ESPM_REVEAL = part of a model path.</summary>
    static bool Reveal(string model) => Rules.Current.Reveals(model)
        || Environment.GetEnvironmentVariable("ESPM_REVEAL") is { Length: > 0 } rv && model.Contains(rv, StringComparison.OrdinalIgnoreCase);

    internal static Hitbox.Pole? HitPoleOf(Style s, string model) =>
        s.HitHeight > 0 && Hitbox.RecipeFor(model) is { } r
            ? new Hitbox.Pole(r.Bone, s.HitHeight / 100f, Math.Clamp(s.HitLean, 0, 500) / 100f, Math.Clamp(s.HitRadius, 5, 150) / 100f,
                              Math.Clamp(s.HitShape, 0, 2)) : null;

    static bool ChangesModel(Style s) => s.ShowsOwnXray || s.Glow || s.Beam || s.Arrow || s.Copy || s.Label || s.Invisible || s.PickRange > 0 || s.PingRange > 0 || Icons.Get(s.Icon) != null || Models3D.Get(s.Icon) != null;

    /// <summary>The "pick up from afar" donor collision (Pickup), read once from the game; null when it can't be used.</summary>
    static byte[]? PickDonor(GameData game)
    {
        if (pickDonorRead) return pickDonor;
        pickDonorRead = true;
        try
        {
            var e = game.FindOriginal(Pickup.DonorModel) ?? game.Find(Pickup.DonorModel);
            pickDonor = e != null ? Pickup.DonorBlob(e.Archive.ReadFile(e)) : null;
            if (pickDonor == null) PickDonorError = e == null ? "model not found" : "unexpected collision layout";
        }
        catch (Exception ex) { pickDonor = null; PickDonorError = ex.Message; }
        return pickDonor;
    }
    /// <summary>Why the pick-up ball can't be made (shown in the build log), or null.</summary>
    public static string? PickDonorError;
    static byte[]? pickDonor;
    static bool pickDonorRead;
    static bool Shows(Style s) => ChangesModel(s) || s.Brighten || s.HitHeight > 0;

    /// <summary>Brighter copies of the game materials a model uses, under the game's own paths. Always from the game's
    /// original: another mod's copy can be an older format (Oka's Plant Glow is v20) and already changed.</summary>
    /// <returns>For a model with a material Bright breaks in game (rules.json "brightGlow", Razorgrain): its colour
    /// texture's average colour, for the fill glow it gets instead.</returns>
    static (System.Drawing.Color? Tree, Dictionary<string, string> Own) Brighten(string item, string path, Style st, GameData game, Dictionary<string, byte[]> brightened, Action<string> log)
    {
        var own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var src = game.FindOriginal(path) ?? game.Find(path);
        if (src == null) return (null, own);
        System.Drawing.Color? tree = null;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try { NifPatch.Apply(src.Archive.ReadFile(src), new PatchOptions(p => { used.Add(p.Material); return null; }, null, 0, 0, false)); }
        catch (Exception ex) { log(Tf("  {0}: couldn't read {1} ({2}) - not brightened", item, path, ex.Message)); return (null, own); }
        // the brighter material under 'to'; false = not brightened
        bool Bright(string key, string to)
        {
            if (brightened.ContainsKey(to)) return true;
            var entry = game.FindOriginal(key);
            var mat = entry?.Archive.ReadFile(entry);
            if (mat != null && Rules.Current.BreaksBright(key))
            {
                tree ??= AverageColour(game, Materials.DiffuseOf(mat)) ?? System.Drawing.Color.White;
                return false;
            }
            if ((mat != null ? Materials.Brighten(mat, st.BrightenStrength / 100f) : null) is byte[] bright)
            {
                brightened[to] = bright;
                log(Tf("  {0}: {1} brightened", item, key));
                return true;
            }
            log(Tf("  {0}: {1} can't be brightened", item, key));
            return false;
        }
        // Each model gets its own brighter copies: changing the game's material file lit up everything else using it -
        // the robot loot pile is made of Protectron parts, so every Protectron shone; nests and stash boxes lit up the
        // world's trash piles (Nexus report 2026-12-01).
        // Except colour variants (MSWP: Rusted Vendor Bot = *_rusted.bgsm): the game swaps by the original path, so
        // those stay in place, with their swaps - only for Atomic Shop objects' own materials (atx\, in the model's own
        // folder: a scan of every game model found none of those used elsewhere; tyres, barn wood, boulders in their own
        // folders were used by hundreds of prefabs), or the variant shows X-ray but no Bright (user report 2026-11-24).
        // Other variants show the base colours, brightened
        string modelDir = Folder(path.StartsWith(@"meshes\", StringComparison.OrdinalIgnoreCase) ? path[7..] : path);
        var swaps = GameIndex.Current?.Swaps;
        foreach (var key in used.Select(GameIndex.MaterialPath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!key.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase)) continue;
            if (swaps?.GetValueOrDefault(key) is { Count: > 0 } variants && Folder(key[10..]) == modelDir && key.StartsWith(@"materials\atx\", StringComparison.OrdinalIgnoreCase))
            {
                Bright(key, key);
                foreach (var v in variants.Where(v => v.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase) && Folder(v[10..]) == modelDir)) Bright(v, v);
            }
            else if (Bright(key, $@"materials\itemfinder\bright\{st.BrightenStrength}\{key[10..]}"))
                own[key] = $@"materials\itemfinder\bright\{st.BrightenStrength}\{key[10..]}";
        }
        return (tree, own);
    }

    static string Folder(string p) => Path.GetDirectoryName(p)?.ToLowerInvariant() ?? "";

    /// <summary>The part's material is on rules.json "brightGlow" (a wind-sway plant Bright breaks).</summary>
    static bool BreaksBright(string material)
    {
        int at = material.IndexOf(@"materials\", StringComparison.OrdinalIgnoreCase);
        return material.Length > 0 && Rules.Current.BreaksBright(Ba2Path.Normalize(at >= 0 ? material[at..] : @"materials\" + material));
    }

    /// <summary>Bright on a wind-sway plant: a fill glow in the plant's own (average) colour, as strong as the shine
    /// (100 % shine = the default glow strength); X-ray as Bright had it.</summary>
    static Style TreeGlow(Style st, System.Drawing.Color colour)
    {
        var g = st.Clone();
        g.Brighten = false;
        g.Glow = g.GlowFill = true;
        g.GlowColor = Materials.Hex(colour);
        g.GlowOpacity = Math.Clamp(30 * st.BrightenStrength / 100, 5, 100);
        return g;
    }

    /// <summary>Average colour of a texture's visible pixels (alpha over half), lifted so its brightest channel is full:
    /// the glow colour of a wind-sway plant, which can't use its texture as glow map. Null = white.</summary>
    static System.Drawing.Color? AverageColour(GameData game, string texture)
    {
        if (ModelPreview.LoadTexture(game, texture) is not Rgba t) return null;
        long r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i + 3 < t.Pixels.Length; i += 4)
            if (t.Pixels[i + 3] > 127) { r += t.Pixels[i]; g += t.Pixels[i + 1]; b += t.Pixels[i + 2]; n++; }
        if (n == 0) return null;
        double max = Math.Max(1, Math.Max(r, Math.Max(g, b)) / (double)n);
        int L(long v) => (int)Math.Clamp(v / (double)n / max * 255, 0, 255);
        return System.Drawing.Color.FromArgb(L(r), L(g), L(b));
    }

    /// <summary>Models a build would change and roughly how big the .ba2 gets: each model's compressed size in the
    /// game files, x1.85 with glow (the glow copies the lit parts - measured on a 1,300-model build), x1.05 without.</summary>
    public static (int Models, long Bytes) Estimate(Project project, List<Category> cats, GameData game)
    {
        var seen = new HashSet<string>();
        long bytes = 0;
        foreach (var c in cats)
            foreach (var e in c.Entries.Where(e => project.Selected.Contains(e.Id)).OrderBy(e => project.Overrides.ContainsKey(e.Id) ? 0 : 1))
            {
                var st = project.StyleOf(e, c);
                if (!Shows(st) && !project.PartLooks.ContainsKey(e.Id)) continue;
                foreach (var m in project.ModelsOf(e))
                {
                    var path = @"meshes\" + m;
                    if (!seen.Add(path)) continue;
                    var src = project.KeepOtherMods ? game.Find(path) : game.FindOriginal(path) ?? game.Find(path);
                    if (src != null && ChangesModel(st)) bytes += (long)((src.Packed != 0 ? src.Packed : src.Size) * (st.Glow ? 1.85 : 1.05));
                }
            }
        foreach (var m in RaidHelpers.Models(project)) // raid helpers: the model about as big as it was
            if (seen.Add(@"meshes\" + m) && (project.KeepOtherMods ? game.Find(@"meshes\" + m) : game.FindOriginal(@"meshes\" + m) ?? game.Find(@"meshes\" + m)) is { } hs)
                bytes += (long)((hs.Packed != 0 ? hs.Packed : hs.Size) * 1.05);
        return (seen.Count, bytes);
    }

    static string Key(string hex) => hex.Trim().TrimStart('#').ToLowerInvariant();

    /// <summary>Solid: plain glow. Cutout: glow with the texture's cut-out. Unknown: a cut-out part whose
    /// material can't be read - no glow rather than a glowing rectangle.</summary>
    sealed record Cut(bool Solid, string Texture = "", byte Ref = 0);

    static GlowMat? GlowFor(Style st, GlowPart part, GameData game, byte[] template,
                           Dictionary<string, byte[]> mats, Dictionary<string, Cut> cache, List<(string Path, byte[] Data)> files)
    {
        var method = st.GlowMethod.Length > 0 ? st.GlowMethod : part.Cutout && !part.Skinned ? "A" : "B";
        if (method is "B" or "C")
        {
            var vc = Materials.Parse(st.GlowColor);
            if (st.GlowScan)
            {
                // scanlines: banded texture, the copy's UVs remade from its height, V offset animated (NifPatch)
                if (!files.Any(f => f.Path == ScanTexture))
                    using (var bmp = Materials.ScanTexture()) files.Add((ScanTexture, Icons.Dds(bmp)));
                var spath = $@"materials\itemfinder\glowb_{Key(Materials.Hex(vc))}_{st.GlowOpacity}{(st.GlowFx.Walls ? "_x" : "")}_s.bgem";
                if (!mats.ContainsKey(spath)) mats[spath] = Materials.ScanGlow(template, vc, st.GlowOpacity, st.GlowFx.Walls, "itemfinder/scanlines.dds");
                return new GlowMat(spath, -1, 1, Scan: true, ScanMoves: st.GlowFx.Flow);
            }
            var vpath = $@"materials\itemfinder\glow{method.ToLowerInvariant()}_{Key(Materials.Hex(vc))}_{st.GlowOpacity}{(st.GlowFx.Walls ? "_x" : "")}{(st.GlowFill ? "" : "_o")}.bgem";
            if (!mats.ContainsKey(vpath)) mats[vpath] = Materials.GlowVariant(template, vc, st.GlowOpacity, st.GlowFx.Walls, method == "B", !st.GlowFill);
            // no blending block at all: keeping a cut-out part's own block hid the glow (its alpha test fails on the
            // see-through colour) - so animated cut-out parts glow whole
            return new GlowMat(vpath, -1, 1, Outline: !st.GlowFill && method == "B");
        }
        var material = part.Material;
        int at = material.IndexOf(@"materials\", StringComparison.OrdinalIgnoreCase);
        string key = at >= 0 ? material[at..] : material.Length > 0 ? @"materials\" + material : "";
        string cacheKey = $"{key}|{part.Cutout}|{part.InlineTexture}|{part.Threshold}";
        if (!cache.TryGetValue(cacheKey, out var cut))
        {
            // a cut-out part without a usable material file: the game draws it with the texture written in the model
            var inline = part.Cutout && part.InlineTexture.Length > 0
                ? new Cut(false, StripTextures(part.InlineTexture), part.Threshold)
                : part.Cutout ? new Cut(false) : new Cut(true);
            try
            {
                var entry = key.EndsWith(".bgsm", StringComparison.OrdinalIgnoreCase) ? game.Find(key) : null;
                var info = entry != null ? Materials.Cutout(entry.Archive.ReadFile(entry)) : null;
                cut = info is { } i ? new Cut(false, i.Texture, i.Ref) : entry == null ? inline : new Cut(true);
            }
            catch { cut = inline; }
            cache[cacheKey] = cut;
        }
        if (cut.Solid) return new GlowMat(GlowMaterial(st, template, mats));
        if (cut.Texture.Length == 0) return null;
        var c = Materials.Parse(st.GlowColor);
        var path = $@"materials\itemfinder\glowa_{Key(Materials.Hex(c))}_{st.GlowOpacity}{(st.GlowFx.Walls ? "_x" : "")}{(st.GlowFill ? "" : "_o")}_cut{Ba2Hash.Crc(cut.Texture.ToLowerInvariant()):x8}.bgem";
        if (!mats.ContainsKey(path))
        {
            // the part's own texture would tint the glow (dark red berries glowed almost black, green leaves bright):
            // a white copy keeping only its see-through parts gives the same cut-out in one even colour
            // Outline: a mask of only a thin rim along the cut-out's edge (user, 2026-11-26: on flat leaf cards the
            // view-angle outline looked just like Fill) - drawn plain, without the angle fade
            var mask = CutMask(game, cut.Texture, files, st.GlowFill ? -1 : cut.Ref);
            mats[path] = Materials.CutoutGlow(template, c, st.GlowOpacity, st.GlowFx.Walls, mask ?? cut.Texture, cut.Ref, !st.GlowFill && mask == null, white: mask != null);
        }
        // Outline: the rims above are only the cut-out's edges - a solid area inside it (the carrot's root: one shape and
        // one texture with its leaves) also gets the angle outline, on its fully opaque triangles only
        GlowMat? also = null;
        if (!st.GlowFill && OpaqueTest(game, cut.Texture, cut.Ref) is { } opaque)
        {
            var opath = $@"materials\itemfinder\glowb_{Key(Materials.Hex(c))}_{st.GlowOpacity}{(st.GlowFx.Walls ? "_x" : "")}_ot.bgem";
            if (!mats.ContainsKey(opath)) mats[opath] = Materials.GlowVariant(template, c, st.GlowOpacity, st.GlowFx.Walls, true, true, tight: true);
            also = new GlowMat(opath, -1, 1, Outline: true, Opaque: opaque);
        }
        return new GlowMat(path, mats[path][0x29], Outline: !st.GlowFill, Also: also);
    }

    static readonly Dictionary<string, Func<float, float, bool>?> opaqueTests = new();
    /// <summary>Whether a UV point is solid in a cut-out texture: every pixel of its cell (≤ 256 px grid) passes the
    /// alpha test. Null when the texture can't be read.</summary>
    static Func<float, float, bool>? OpaqueTest(GameData game, string texture, byte testRef)
    {
        string key = texture.ToLowerInvariant() + "|" + testRef;
        lock (opaqueTests)
            if (opaqueTests.TryGetValue(key, out var known)) return known;
        Func<float, float, bool>? test = null;
        if (ModelPreview.LoadTexture(game, texture) is { } src)
        {
            int k = 1;
            while (src.Width / k > 256 || src.Height / k > 256) k *= 2;
            int w = Math.Max(1, src.Width / k), h = Math.Max(1, src.Height / k);
            var solid = new bool[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int a = 255; // the least opaque of the k x k pixels
                    for (int dy = 0; dy < k; dy++)
                        for (int dx = 0; dx < k; dx++)
                            a = Math.Min(a, src.Pixels[((y * k + dy) * src.Width + x * k + dx) * 4 + 3]);
                    solid[y * w + x] = a > testRef;
                }
            test = (u, v) =>
            {
                int x = (int)MathF.Floor((u - MathF.Floor(u)) * w), y = (int)MathF.Floor((v - MathF.Floor(v)) * h);
                return solid[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
            };
        }
        lock (opaqueTests) opaqueTests[key] = test;
        return test;
    }

    /// <summary>A cut-out texture as white with its own transparency (at most 256 px, like the game's lower mips), written
    /// once as textures\itemfinder\cut\[hash].dds; returns the path for the material, or null if the texture can't be read.</summary>
    /// <param name="edgeRef">≥ 0: only a rim along the edge of what passes this alpha test is kept (the cut-out's outline).</param>
    static string? CutMask(GameData game, string texture, List<(string Path, byte[] Data)> files, int edgeRef = -1)
    {
        string name = $"{Ba2Hash.Crc(texture.ToLowerInvariant()):x8}" + (edgeRef >= 0 ? $"_edge{edgeRef}" : "");
        string file = $@"textures\itemfinder\cut\{name}.dds", forMaterial = $"itemfinder/cut/{name}.dds";
        if (files.Any(f => f.Path == file)) return forMaterial;
        var src = ModelPreview.LoadTexture(game, texture);
        if (src == null) return null;
        int k = 1;
        while (src.Width / k > 256 || src.Height / k > 256) k *= 2;
        int w = Math.Max(1, src.Width / k), h = Math.Max(1, src.Height / k);
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // the most opaque of the k x k pixels, so thin cut-out edges (stems, grass) don't vanish
                int a = 0;
                for (int dy = 0; dy < k; dy++)
                    for (int dx = 0; dx < k; dx++)
                        a = Math.Max(a, src.Pixels[((y * k + dy) * src.Width + x * k + dx) * 4 + 3]);
                int i = (y * w + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = 255;
                px[i + 3] = (byte)a;
            }
        if (edgeRef >= 0) EdgeOnly(px, w, h, edgeRef);
        files.Add((file, DdsFile.WriteBgra(new Rgba(w, h, px))));
        return forMaterial;
    }

    /// <summary>Keeps (fully opaque) only the pixels that pass the alpha test and have a failing one (or the texture's
    /// border) within a few pixels; everything else becomes see-through.</summary>
    internal static void EdgeOnly(byte[] px, int w, int h, int testRef)
    {
        int r = Math.Max(1, (int)Math.Round(Math.Max(w, h) / 128f));
        var inside = new bool[w * h];
        for (int i = 0; i < inside.Length; i++) inside[i] = px[i * 4 + 3] > testRef;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool rim = false;
                if (inside[y * w + x])
                    for (int dy = -r; dy <= r && !rim; dy++)
                        for (int dx = -r; dx <= r && !rim; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            rim = xx < 0 || yy < 0 || xx >= w || yy >= h || !inside[yy * w + xx];
                        }
                px[(y * w + x) * 4 + 3] = rim ? (byte)255 : (byte)0;
            }
    }

    /// <summary>Texture paths in models may start with "textures\"; material files use paths inside textures\.</summary>
    static string StripTextures(string p)
    {
        p = p.Replace('\\', '/');
        int at = p.IndexOf("textures/", StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? p[(at + 9)..] : p;
    }

    static string GlowMaterial(Style st, byte[] template, Dictionary<string, byte[]> mats)
    {
        var c = Materials.Parse(st.GlowColor);
        var path = $@"materials\itemfinder\glowa_{Key(Materials.Hex(c))}_{st.GlowOpacity.ToString(CultureInfo.InvariantCulture)}{(st.GlowFx.Walls ? "_x" : "")}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Glow(template, c, st.GlowOpacity, st.GlowFx.Walls);
        return path;
    }

    /// <summary>Icon texture (once per icon) and a material per icon and colour (beam colour, or glow colour
    /// when there is no beam).</summary>
    static string IconMaterial(Style st, Icons.Icon icon, byte[] template, Dictionary<string, byte[]> mats, List<(string Path, byte[] Data)> files)
    {
        var tex = Icons.TexturePath(icon.Id);
        if (!files.Any(f => f.Path == tex))
            using (var bmp = Icons.Draw(icon)) files.Add((tex, Icons.Dds(bmp)));
        var c = Materials.Parse(st.IconColour);
        var path = $@"materials\itemfinder\icon_{icon.Id}_{Key(Materials.Hex(c))}{(st.IconFx.Walls ? "_x" : "")}{Pct(st.IconStrength)}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Icon(template, c, st.IconFx.Walls, Icons.MaterialTexture(icon.Id), Top(st.IconStrength));
        return path;
    }

    /// <summary>A 3D model's texture (once per model) and a material per model and colour; models in their own colours
    /// get white (one material per model).</summary>
    /// <summary>A textured item copy: its picture sheet (once per model) and a material per sheet, X-ray and strength.</summary>
    static string CopyMaterial(Style st, Mesh copy, byte[] template, Dictionary<string, byte[]> mats, List<(string Path, byte[] Data)> files)
    {
        var tex = $@"textures\itemfinder\copy_{copy.Key}.dds";
        if (!files.Any(f => f.Path == tex))
            using (var bmp = Bitmaps.FromRgba(copy.Texture!, opaque: true)) files.Add((tex, Icons.Dds(bmp)));
        bool walls = st.CopyFx.Walls;
        var path = $@"materials\itemfinder\copy_{copy.Key}{(walls ? "_x" : "")}{Pct(st.CopyStrength)}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Model(template, Color.White, walls, $"itemfinder/copy_{copy.Key}.dds", Top(st.CopyStrength));
        return path;
    }

    /// <param name="copy">The item copy layer (its own X-ray and strength), not the icon.</param>
    static string ModelMaterial(Style st, Model3D model, bool copy, byte[] template, Dictionary<string, byte[]> mats, List<(string Path, byte[] Data)> files)
    {
        var tex = Models3D.TexturePath(model);
        if (!files.Any(f => f.Path == tex)) files.Add((tex, Models3D.Dds(model)));
        var c = model.Tinted ? Materials.Parse(st.IconColour) : Color.White;
        bool walls = copy ? st.CopyFx.Walls : st.IconFx.Walls;
        int pct = copy ? st.CopyStrength : st.IconStrength;
        string id = model.Id[Models3D.Prefix.Length..];
        var path = $@"materials\itemfinder\model_{id}{(model.Tinted ? "_" + Key(Materials.Hex(c)) : "")}{(walls ? "_x" : "")}{Pct(pct)}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Model(template, c, walls, Models3D.MaterialTexture(model), Top(pct));
        return path;
    }

    /// <summary>The Pip-Boy map mod next to a mod archive: "ItemFinder.ba2" -> "ItemFinder - Map.ba2".</summary>
    public static string MapArchive(string modArchive) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modArchive))!, Path.GetFileNameWithoutExtension(modArchive) + MapSuffix);

    public const string MapSuffix = " - Map.ba2";

    /// <summary>The setup's map ("&lt;map name&gt; - Map.ba2") in the folder of the mod archive.</summary>
    public static string MapArchiveFor(string modArchive, Project project) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modArchive))!, MapFileName(project.MapNameOrMod));

    /// <summary>A map name as its file: "Bobbleheads" -> "Bobbleheads - Map.ba2" (a typed " - Map" is not doubled).</summary>
    public static string MapFileName(string mapName)
    {
        var n = mapName.Trim();
        if (n.EndsWith(".ba2", StringComparison.OrdinalIgnoreCase)) n = n[..^4];
        if (n.EndsWith(" - Map", StringComparison.OrdinalIgnoreCase)) n = n[..^6];
        return Path.GetFileNameWithoutExtension(MainForm.ArchiveName(n)) + MapSuffix;
    }

    /// <summary>"Bobbleheads - Map.ba2" -> "Bobbleheads" (the map's name, its UniMap page).</summary>
    public static string MapStem(string mapFile)
    {
        var n = Path.GetFileName(mapFile);
        return n.EndsWith(MapSuffix, StringComparison.OrdinalIgnoreCase) ? n[..^MapSuffix.Length] : Path.GetFileNameWithoutExtension(n);
    }

    /// <summary>The texture archive next to a mod archive: "ItemFinder.ba2" -> "ItemFinder - Textures.ba2".</summary>
    public static string TextureArchive(string modArchive) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modArchive))!, Path.GetFileNameWithoutExtension(modArchive) + " - Textures.ba2");

    /// <summary>An effect gradient (32 x 32: see-through at one end) in the glow colour: the original's brightness steps
    /// kept a little, its transparency exactly the original's (raising it made the shimmer vanish in game - the effect
    /// reads it as more than opacity).</summary>
    internal static Rgba Gradient(GameData game, string path, Style st)
    {
        var src = ModelPreview.LoadTexture(game, path);
        var c = Materials.Parse(st.GlowColor);
        int w = src?.Width ?? 32, h = src?.Height ?? 32;
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                float a0 = src != null ? src.Pixels[i + 3] : 255f * x / Math.Max(1, w - 1);
                float lum = src != null ? (0.3f * src.Pixels[i] + 0.59f * src.Pixels[i + 1] + 0.11f * src.Pixels[i + 2]) / 255f : 1f;
                float k = 0.75f + 0.25f * lum;
                px[i] = (byte)(c.R * k); px[i + 1] = (byte)(c.G * k); px[i + 2] = (byte)(c.B * k);
                px[i + 3] = (byte)a0;
            }
        return new Rgba(w, h, px);
    }

    /// <summary>The icon / mini item / name strength (1 = 100 %, as before) and its material-name suffix.</summary>
    static float Top(int pct) => Math.Clamp(pct, 10, 300) / 100f;
    static string Pct(int pct) => pct == 100 ? "" : "_s" + Math.Clamp(pct, 10, 300);

    /// <summary>The solid 3D icon's or the arrow's material (shaded by vertex colours).</summary>
    static string Icon3DMaterial(string colour, bool walls, int pct, byte[] template, Dictionary<string, byte[]> mats)
    {
        var c = Materials.Parse(colour);
        var path = $@"materials\itemfinder\icon3d_{Key(Materials.Hex(c))}{(walls ? "_x" : "")}{Pct(pct)}.bgem";
        if (!mats.ContainsKey(path)) mats[path] = Materials.Icon3D(template, c, walls, Top(pct));
        return path;
    }

    const string PingTexture = @"textures\itemfinder\ping.dds";

    /// <summary>The sonar ping disc's material in the glow colour (Materials.Ping) and its ring texture.</summary>
    static string PingMaterial(string colour, byte[] template, Dictionary<string, byte[]> mats, List<(string Path, byte[] Data)> files)
    {
        var c = Materials.Parse(colour);
        var path = $@"materials\itemfinder\ping_{Key(Materials.Hex(c))}.bgem";
        if (!files.Any(f => f.Path == PingTexture))
            using (var bmp = Materials.PingTexture()) files.Add((PingTexture, Icons.Dds(bmp)));
        if (!mats.ContainsKey(path)) mats[path] = Materials.Ping(template, c, "itemfinder/ping.dds");
        return path;
    }

    const string FlowTexture = @"textures\itemfinder\beamflow.dds";
    const string ScanTexture = @"textures\itemfinder\scanlines.dds";

    static string BeamMaterial(Style st, byte[] template, Dictionary<string, byte[]> mats, List<(string Path, byte[] Data)> files)
    {
        var c = Materials.Parse(st.BeamColor);
        // flowing beam: one band per 2 m of beam
        int tiles = st.BeamFx.Flow ?Math.Max(1, (int)Math.Round(st.BeamLength / 140f)) : 0;
        var path = $@"materials\itemfinder\beam_{Key(Materials.Hex(c))}_{st.BeamStrength}{(st.BeamFx.Walls ? "_x" : "")}{(tiles > 0 ? $"_flow{tiles}" : "")}.bgem";
        if (tiles > 0 && !files.Any(f => f.Path == FlowTexture))
            using (var bmp = Materials.FlowTexture()) files.Add((FlowTexture, Icons.Dds(bmp)));
        if (!mats.ContainsKey(path)) mats[path] = Materials.Beam(template, c, st.BeamFx.Walls, st.BeamStrength, tiles > 0 ? "itemfinder/beamflow.dds" : null, tiles);
        return path;
    }
}
