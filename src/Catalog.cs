using static ItemFinder.Loc;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ItemFinder;

/// <summary>How a highlighted thing looks.</summary>
public sealed class Style : IJsonOnDeserialized
{
    /// <summary>The layers above the item (look stack, user 2026-11-15), each on its own: beam, arrow, icon, item copy, text.</summary>
    public static readonly string[] Kinds = { "beam", "arrow", "icon", "copy", "text" };
    /// <summary>Their order, lowest (just above the item) first. Kinds that are on but not listed go on top, in <see cref="Kinds"/> order.</summary>
    public List<string> Layers { get; set; } = new();
    public bool Has(string kind) => kind switch { "beam" => Beam, "arrow" => Arrow, "icon" => Icon.Length > 0 && Icon != Models3D.Self.Id, "copy" => Copy, "text" => Label, _ => false };
    /// <summary>The layers that are on, lowest first.</summary>
    [JsonIgnore] public string[] Stack => Kinds.Where(Has).OrderBy(k => Layers.IndexOf(k) is int i and >= 0 ? i : 100 + Array.IndexOf(Kinds, k)).ToArray();
    /// <summary>Switches a layer on (on top, or where it was) or off. The icon is switched by setting <see cref="Icon"/> first.</summary>
    public void Set(string kind, bool on)
    {
        var order = Stack.ToList();
        switch (kind) { case "beam": Beam = on; break; case "arrow": Arrow = on; break; case "copy": Copy = on; break; case "text": Label = on; break; }
        if (on && !order.Contains(kind)) order.Add(kind);
        if (!on) order.Remove(kind);
        Layers = order;
    }

    /// <summary>The arrow pointing down at what is under it (its own layer; until 2026-11-15 the beam drawn as an arrow, BeamArrow).</summary>
    public bool Arrow { get; set; }
    /// <summary>"" = the item's (glow) colour.</summary>
    public string? ArrowColor { get; set; }
    public float ArrowWidth { get; set; } = 3.5f;
    public PartFx ArrowFx { get; set; } = new();
    /// <summary>Icon / 3D model and item copy size in % of the item's biggest side (100 = as big as the item; user 2026-11-15).
    /// IconSize / CopySize are only used when a model's size can't be measured.</summary>
    public int IconScale { get; set; } = 100;
    public int CopyScale { get; set; } = 100;
    /// <summary>A small copy of the item in its own colours (until 2026-11-15 the icon "model:self").</summary>
    public bool Copy { get; set; }
    public float CopySize { get; set; } = 35f;
    public int CopyStrength { get; set; } = 100;
    public PartFx CopyFx { get; set; } = new();
    /// <summary>Icon / text colour, "" = the item's colour; strength in % (100 = as before, less = more see-through).</summary>
    public string? IconColor { get; set; }
    public int IconStrength { get; set; } = 100;
    public string? LabelColor { get; set; }
    public int LabelStrength { get; set; } = 100;
    [JsonIgnore] public string ArrowColour => string.IsNullOrEmpty(ArrowColor) ? GlowColor : ArrowColor;
    [JsonIgnore] public string IconColour => string.IsNullOrEmpty(IconColor) ? GlowColor : IconColor;
    [JsonIgnore] public string LabelColour => string.IsNullOrEmpty(LabelColor) ? GlowColor : LabelColor;
    // legacy (before the look stack): read once, converted in OnDeserialized, never written
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BeamArrow { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? TopColor { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int TopStrength { get; set; }

    /// <summary>Old looks into the stack: the beam-as-arrow becomes the Arrow layer, "model:self" the Copy layer, the shared
    /// icon / name colour (TopColor: "" = the beam's with a beam, else the glow's) and strength go to each layer.</summary>
    public void OnDeserialized()
    {
        string oldTop = !string.IsNullOrEmpty(TopColor) ? TopColor : Beam ? BeamColor : GlowColor;
        string Own(string c) => c.Equals(GlowColor, StringComparison.OrdinalIgnoreCase) ? "" : c;
        if (BeamArrow)
        {
            if (Beam) { Arrow = true; ArrowWidth = BeamWidth; ArrowFx = BeamFx.Clone(); ArrowFx.Flow = false; ArrowColor = Own(BeamColor); }
            Beam = false;
            BeamArrow = false;
        }
        ArrowColor ??= Own(BeamColor);
        if (Icon == Models3D.Self.Id) { Icon = ""; Copy = true; CopySize = IconSize; CopyFx = IconFx.Clone(); }
        IconColor ??= Own(oldTop);
        LabelColor ??= Own(oldTop);
        if (TopStrength > 0) { IconStrength = LabelStrength = CopyStrength = TopStrength; TopStrength = 0; }
        TopColor = null;
    }

    public bool Glow { get; set; } = true;
    public string GlowColor { get; set; } = "#00E5FF";
    /// <summary>0..100 %.</summary>
    /// <summary>Glow brightness, 5..100 (100 = what was 40 before setup version 2 - that was too bright).</summary>
    public int GlowOpacity { get; set; } = 30;
    /// <summary>How the glow layer is drawn - for in-game tests, not in the editor. "" = the default, "B": untextured, normal
    /// blending set in the material, no blending block (tested: shows in the Pip-Boy, lights heads and Scorched arms);
    /// non-animated cut-out parts (leaves) use "A". "A" = added light with its own blending block, cut-out parts
    /// textured (shows as flat colour in the Pip-Boy, not on heads). "C" = added light in the material only (made
    /// mirelurks invisible).</summary>
    public string GlowMethod { get; set; } = "";
    /// <summary>Colour over the whole item (hides its texture). Off = an outline: clear where the surface faces you,
    /// coloured towards the edges - like the outline ESP mods, the item keeps its normal look.</summary>
    public bool GlowFill { get; set; }
    /// <summary>Scanlines (2026-11-25, after the Slasher ESP Scanlines mod): bands of light run up the item, see-through between
    /// them. A glow shape like Outline / Fill (Glow stays on; GlowFill is ignored). GlowFx.Flow = the lines move (on when picked).</summary>
    public bool GlowScan { get; set; }
    /// <summary>Off by default - beams are added where wanted (category or single item).</summary>
    public bool Beam { get; set; }
    public string BeamColor { get; set; } = "#00E5FF";
    /// <summary>Game units (1 m ≈ 70 units).</summary>
    public int BeamLength { get; set; } = 1000;
    /// <summary>Beam radius in game units (1 unit ≈ 1.43 cm).</summary>
    public float BeamWidth { get; set; } = 3.5f; // radius in game units: 10 cm wide
    /// <summary>Beam brightness, 100 % = the tested Spooky beam.</summary>
    public int BeamStrength { get; set; } = 30;
    /// <summary>Legacy (one switch for all): reading it sets every section; never written (each section has its own).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ThroughWalls
    {
        get => false;
        set { GlowFx.Walls = BeamFx.Walls = IconFx.Walls = LabelFx.Walls = ArrowFx.Walls = CopyFx.Walls = value; }
    }
    /// <summary>Effects per section of the look: the glow, the beam / arrow, the icon (flat, 3D or model), the name.</summary>
    public PartFx GlowFx { get; set; } = new();
    public PartFx BeamFx { get; set; } = new();
    public PartFx IconFx { get; set; } = new();
    public PartFx LabelFx { get; set; } = new();
    /// <summary>Every section, in the order of NifPatch's Motion parts.</summary>
    [JsonIgnore] public PartFx[] AllFx => new[] { GlowFx, BeamFx, IconFx, LabelFx, ArrowFx, CopyFx };
    /// <summary>All sections through walls (or none).</summary>
    [JsonIgnore] public bool AllWalls { get => AllFx.All(x => x.Walls); set { foreach (var x in AllFx) x.Walls = value; } }
    /// <summary>Icon above the item / at the top of the beam (<see cref="Icons"/> id), "" = none.</summary>
    public string Icon { get; set; } = "";
    /// <summary>Icon half size in game units.</summary>
    public float IconSize { get; set; } = 35f; // 100 cm wide (was 70 cm until 2026-11-12)
    /// <summary>A solid 3D shape instead of the flat camera-facing icon (creatures always get 3D).</summary>
    public bool Icon3D { get; set; }
    /// <summary>The item's name floats above it (above the icon), turned to the camera. Not on animated models.</summary>
    public bool Label { get; set; }
    /// <summary>Label text height in game units (half the card height).</summary>
    /// <remarks>The old default 10.5 (30 cm, too small to read from afar - user, 2026-11-09) is read as the new one.</remarks>
    public float LabelSize { get => labelSize; set => labelSize = value == 10.5f ? 35f : value; }
    float labelSize = 35f; // 100 cm tall
    /// <summary>The label's own text; "" = the item's name.</summary>
    public string LabelText { get; set; } = "";
    /// <summary>The item's own colours shine: its game material gets its colour texture as a glow map. Works on the
    /// material, so everything using that material brightens; nothing is added to the model, nothing shows through walls.</summary>
    public bool Brighten { get; set; }
    /// <summary>Brighten strength, 100 % = the texture's own colours at full light, day or night.</summary>
    public int BrightenStrength { get; set; } = 100;
    /// <summary>Item look "Off" + X-ray (user, 2026-11-15): the item stays normal, a copy in its own colours shows through
    /// walls (Builder.XrayFor). Its own switch, not GlowFx.Walls (that is on by default and would add it to every Off look).</summary>
    public bool OwnXray { get; set; }
    /// <summary>Strength of that copy in %, 100 = Medium.</summary>
    public int XrayStrength { get; set; } = 100;
    /// <summary>The X-ray copy of the item's own colours: Bright + X-ray, or Off + its own X-ray.</summary>
    [JsonIgnore] public bool ShowsOwnXray => !Glow && (Brighten ? GlowFx.Walls : OwnXray && !Invisible);
    /// <summary>Colour scale of that copy: Bright 0.35 x the shine (tested in game), Off 0.25 x its strength (Medium 0.25 - Bright
    /// stays the stronger one, user 2026-11-15).</summary>
    [JsonIgnore] public float XrayScale => Brighten ? 0.35f * Math.Clamp(BrightenStrength, 25, 300) / 100f : 0.25f * Math.Clamp(XrayStrength, 25, 300) / 100f;
    /// <summary>The item's own parts are hidden in the game (the hidden flag); what the look adds (glow, marker, icon,
    /// name) still shows. Still there to pick up and bump into. Not on creatures.</summary>
    public bool Invisible { get; set; }
    /// <summary>"Pick up from afar" (Nexus request, 2026-11-16): radius in metres of an invisible sphere round the item that
    /// the game's pick-up aim hits (you walk through it); 0 = off. The item becomes static (doesn't fall or get knocked
    /// about). Not on creatures / worn outfits. See Pickup.</summary>
    public int PickRange { get; set; }
    /// <summary>Pick-up zone shape (2026-11-18, test): false = ball (nested shells, capped at Pickup.BallMax), true = a flat
    /// "mat" at the item's foot spreading over the floor - never blocks what you aim at higher up, no inside dead zone.</summary>
    public bool PickMat { get; set; }
    /// <summary>Testing aid: the pick-up zone is drawn in game as a faint see-through shape.</summary>
    public bool PickShow { get; set; }
    /// <summary>The drawn zone's colour (PickShow); "" = the item's glow colour (user, 2026-11-25: zone = its own layer).</summary>
    public string PickColor { get; set; } = "";
    [JsonIgnore] public string PickColour => string.IsNullOrEmpty(PickColor) ? GlowColor : PickColor;
    /// <summary>The drawn zone's strength in % (as the 3D icon's material; the old fixed drawing was 25).</summary>
    public int PickStrength { get; set; } = 25;
    /// <summary>The drawn zone: only its rim (mat edge / ball equator), no inner rings or faint fill.</summary>
    public bool PickRimOnly { get; set; }
    /// <summary>The mat's thickness above the ground in cm (= its top; Pickup.MatTop = 10 by default), its bottom stays
    /// just under the item's foot.</summary>
    public int PickThickness { get; set; } = 10;
    /// <summary>Sonar ping (user, 2026-11-18): a ring on the ground at the item's foot grows out to this many metres and
    /// fades, every NifPatch.PingPeriod s, in the glow colour, through walls; 0 = off. Not on creatures / worn outfits.</summary>
    public int PingRange { get; set; }
    /// <summary>"Hit area" layer (Gleaming Depths, user 2026-12-01): a creature's weak spot (Hitbox) becomes a pole this many
    /// cm high, rising from it - shot over the creature's head from the front; 0 = off. Only on parts with a weak spot.</summary>
    public int HitHeight { get; set; }
    /// <summary>How far back (cm) the pole's top leans: it stays behind the body, so front shots still hit the body.</summary>
    public int HitLean { get; set; } = 60;
    /// <summary>The pole's / ball's radius in cm (a pole narrower than the body in front of it).</summary>
    public int HitRadius { get; set; } = 20;
    /// <summary>The hit area's shape (Hitbox.Shape*): 0 pole, 1 ball round the weak spot, 2 ball above (at the pole's top).</summary>
    public int HitShape { get; set; }
    /// <summary>The pole is drawn in game (see-through, in the glow colour), so you see where to aim.</summary>
    public bool HitShow { get; set; } = true;
    // legacy (2.1 and the first motion build): one setting for the whole look, spread over the sections on reading,
    // never written (the getters give the default)
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int HideAfter { get => 0; set { foreach (var x in AllFx) x.HideAfter = value; } }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int BlinkOff { get => 0; set { foreach (var x in AllFx) x.BlinkOff = value; } }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Pulse { get => false; set => GlowFx.Pulse = value; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ColorCycle { get => false; set => GlowFx.Rainbow = BeamFx.Rainbow = IconFx.Rainbow = value; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Spin { get => false; set => IconFx.Spin = value; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Bob { get => false; set => BeamFx.Bob = IconFx.Bob = value; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BeamFlow { get => false; set => BeamFx.Flow = value; }
    /// <summary>The name label starts with the category ("Plans · Tato Planter").</summary>
    public bool LabelCategory { get; set; }
    [JsonIgnore] public bool Moves => AllFx.Any(x => x.Moves);
    [JsonIgnore] public bool Timed => AllFx.Any(x => x.HideAfter > 0);

    /// <summary>The look pop-up's rules (setup v8): Bright (shine) is a glow shape - with a glow the glow stays; an icon
    /// or a name above the item - with both the icon stays.</summary>
    public void OneAtATime()
    {
        if (Glow && Brighten) Brighten = false;
        if (Icon.Length > 0 && Label) Label = false;
        foreach (var fx in AllFx) fx.BlinkOff = 0; // blink is gone (setup v9; pulse covers it)
    }

    public Style Clone()
    {
        var c = (Style)MemberwiseClone();
        c.GlowFx = GlowFx.Clone(); c.BeamFx = BeamFx.Clone(); c.IconFx = IconFx.Clone(); c.LabelFx = LabelFx.Clone();
        c.ArrowFx = ArrowFx.Clone(); c.CopyFx = CopyFx.Clone(); c.Layers = new List<string>(Layers);
        return c;
    }

    /// <summary>Several items' look edited at once (Nexus report 2026-12-03: one change reset all their colours): a copy of
    /// this look with only the settings that differ between <paramref name="before"/> and <paramref name="after"/> taken over.</summary>
    public Style WithChanges(Style before, Style after)
    {
        var c = Clone();
        foreach (var p in typeof(Style).GetProperties())
        {
            if (!p.CanWrite || !p.CanRead || p.IsDefined(typeof(JsonIgnoreAttribute), false) || p.Name == nameof(Layers)) continue;
            if (p.PropertyType == typeof(PartFx))
            {
                PartFx b = (PartFx)p.GetValue(before)!, a = (PartFx)p.GetValue(after)!, mine = (PartFx)p.GetValue(c)!;
                foreach (var q in typeof(PartFx).GetProperties())
                    if (q.CanWrite && !Equals(q.GetValue(b), q.GetValue(a))) q.SetValue(mine, q.GetValue(a));
            }
            else if (!Equals(p.GetValue(before), p.GetValue(after))) p.SetValue(c, p.GetValue(after));
        }
        // layer order: the edited order, then this look's other layers
        if (!before.Layers.SequenceEqual(after.Layers)) c.Layers = after.Layers.Concat(Layers.Except(after.Layers)).ToList();
        return c;
    }
}

/// <summary>One section's extras: through walls, motion, hide timer.</summary>
public sealed class PartFx
{
    public bool Walls { get; set; } = true;
    /// <summary>Brighter / dimmer every 2 s.</summary>
    public bool Pulse { get; set; }
    /// <summary>Steps through the rainbow (its own colour is replaced).</summary>
    public bool Rainbow { get; set; }
    /// <summary>Turns round (3D icon / model).</summary>
    public bool Spin { get; set; }
    /// <summary>Floats up and down (arrow, icon, name).</summary>
    public bool Bob { get; set; }
    /// <summary>Bands of light run up (the beam).</summary>
    public bool Flow { get; set; }
    /// <summary>Shrinks away this many seconds after the model loads; 0 = never.</summary>
    public int HideAfter { get; set; }
    /// <summary>With HideAfter: back after this many seconds, and again (blink); 0 = stays hidden.</summary>
    public int BlinkOff { get; set; }
    [JsonIgnore] public bool Moves => Pulse || Rainbow || Spin || Bob || Flow;
    public PartFx Clone() => (PartFx)MemberwiseClone();
}

/// <summary>One thing the user can tick. Everything sharing one of its models lights up with it.</summary>
public sealed class Entry
{
    public string Id = "";
    public string Category = "";
    public string Name = "";
    /// <summary>What the game calls it when that differs ("Thrasher (RadTurkey)": the enemy lists are named after the game's races).
    /// Shown and searched in place of Name; Name and Id stay as they are (saved ticks, colours, map spots; rules inGameNames).</summary>
    public string? InGame;
    /// <summary>For the text label in the game: the game's name without the bracket.</summary>
    public string LabelName => InGame?.Split(" (")[0] is string s && Loc.Has(s) ? s : Name;
    /// <summary>The name to show: another language may have no word for the game's name, or one word for both.</summary>
    string Title => InGame == null || Loc.Name(LabelName) == Loc.Name(Name) ? Loc.Name(Name) : Loc.Name(InGame);
    /// <summary>Extra info shown next to the name (what it's for, how many items share the model).</summary>
    public string Detail = "";
    public List<string> Models = new();
    /// <summary>Effect gradient textures this entry recolours in its glow colour (the shimmer of invisible enemies).</summary>
    public List<string>? Gradients;
    /// <summary>Every item name that uses one of the models (for search and the "also lights up" list).</summary>
    public List<string> ItemNames = new();
    /// <summary>Plants: the beam/glow is attached to the unharvested state only.</summary>
    public bool Harvestable;
    /// <summary>Weapons: put together from all its models (receiver, barrel, grip...) - the preview shows them as one.</summary>
    public bool Assembled;
    /// <summary>A creature built from parts (EN06): the skeleton (under meshes) the preview places its parts' bones by.</summary>
    public string? Skeleton;
    /// <summary>The material swap (MSWP editor id) the game paints it with (EN06: Sentrybot_Guardian) - the preview uses it.</summary>
    public string? MaterialSwap;
    /// <summary>The models the preview puts together (a robot: one standard set out of its many part variants); null = all.</summary>
    public List<string>? PreviewModels;
    /// <summary>Models that get the beam (null = all). Creatures are several parts at the same spot - one beam each.</summary>
    public HashSet<string>? BeamModels;
    /// <summary>Form ids of the random encounter points that can bring it (<see cref="PickRule.SpawnAt"/>); null = none.</summary>
    public List<uint>? SpawnAt;
    /// <summary>Creatures: the game drops the camera-facing node from animated (skinned) models, so no icon.</summary>
    public bool NoIcon;
    /// <summary>The row's own default colour ("#RRGGBB"), used while its category colour is the default - e.g. a flux plant
    /// in the colour of the flux it gives (rules' GivesColors).</summary>
    public string? Colour;
    /// <summary>Worn clothes (All outfits, worn): animated like creatures (no icon), but can be made invisible.</summary>
    public bool Worn;
    /// <summary>The Invisible look applies: not on creatures, but on worn clothes.</summary>
    public bool CanHide => !NoIcon || Worn;
    /// <summary>The pick-up ball applies: something you pick up, harvest or open where it lies (Pickup.Allowed).</summary>
    public bool CanPick => !NoIcon && Pickup.Allowed(Category, Id);
    /// <summary>The "Hit area" layer applies: one of its models has a weak spot (Hitbox, rules.json "hitboxes").</summary>
    public bool CanHit => Hitbox.Offered(Models);
    /// <summary>Worn clothes: the bare model shown in a part's place when the look hides it (an outfit model is also the
    /// body under it - hiding it hid the whole character). Body parts → the bare body, gloves → bare hands; "" = the part
    /// stays visible (it takes the hair or head slot: hiding it would leave no hair / head). Not listed = just hidden.</summary>
    public Dictionary<string, string>? Bare;
    /// <summary>The model built in place of <paramref name="model"/> for this look, or null = the model itself.</summary>
    public string? HideAs(string model, Style look) => look.Invisible && Bare != null && Bare.TryGetValue(model, out var b) ? b : null;
    /// <summary>Not ticked together with other entries that share a model (a recipe shares its carrots with others).</summary>
    public bool NoLink;
    /// <summary>Linked part by part, not as a whole: entries with this flag share single parts (EN06 and the robots built
    /// from the same files), and a shared part selected in one is selected in all of them.</summary>
    public bool LinkParts;
    /// <summary>Junk listed again under one of its other scrap components (not its main one).</summary>
    public bool JunkCopy;
    /// <summary>Its models are also the ordinary scenery everywhere (harvestable logs and stumps = every fallen log):
    /// the detail warns, and Select all leaves it out - only ticked one by one (user 2026-11-17).</summary>
    public bool Scenery;
    /// <summary>Names for the parts list (model -> "Carrot (plant)"); file names otherwise.</summary>
    public Dictionary<string, string>? PartNames;
    /// <summary>Armour and clothing worn over the body, which stays in place under it (Super Mutant, Feral Ghoul...): its own
    /// group in the parts list, and left out when the entry is newly ticked - the body alone makes the enemy glow, and
    /// these are most of the .ba2 (Nexus request 2026-12-25). Null = no such split.</summary>
    public HashSet<string>? Gear;
    /// <summary>A group of other entries (an XP recipe: its ingredients as they are listed in Plants, Aid &amp; food...).
    /// Ticking it ticks them; it has no models of its own and is never saved as ticked.</summary>
    public List<Entry>? Group;
    /// <summary>A recipe ingredient: the models that are this ingredient. Its entries may list more (Sugar Bombs: the
    /// irradiated cereal box the recipe needs and the clean box) - only these parts are ticked and previewed.</summary>
    public HashSet<string>? Only;
    /// <summary>Spots in the world where something with these models is placed or can spawn; -1 = not counted
    /// (enemies). 0 = only ever in inventories - never visible in the world (a dropped item becomes a loot bag).</summary>
    public int Spots = -1;
    /// <summary>The model the 3D view opens on (the most placed one; null = the first). Ties keep the first, so parts of
    /// one thing (all from the same records) keep their order.</summary>
    public string? PreviewModel;
    /// <summary>Editor ids of the records using the models (Everything else only: searchable there).</summary>
    public List<string>? EditorIds;
    /// <summary>Plants: what harvesting gives, when it is named otherwise than the plant ("Kaleidopore" gives "Kaleidopore
    /// Flower"): searchable and in the details (Nexus request 2026-12-12: searching the flower found nothing).</summary>
    public List<string>? Gives;

    /// <summary>The name in the app's language (Name stays the English key). Cached: the language is fixed for a session
    /// (a change restarts the app); the cache is dropped if the language or the name changes (dev tests switch it).</summary>
    public string Shown => shownLang == Loc.Lang && shownFor == (InGame ?? Name) ? shown! : Cache();
    string? shown, shownFor, shownLang;
    List<string>? search;
    string Cache()
    {
        (shown, shownFor, shownLang, search) = (Title + (Which.Length > 0 ? " " + Tr(Which) : ""), InGame ?? Name, Loc.Lang, null);
        return shown;
    }
    /// <summary>"(loose)" / "(plant)" after the shown name when a plant and its loose ingredient have the same name
    /// (user, 2026-11-26: the loose carrot looks planted in the 3D view). Name, Id and the in-game label stay as they are.</summary>
    public string Which = "";

    /// <summary>Marks Aid &amp; food entries named like a plant "(loose)" and those plants "(plant)".</summary>
    public static void MarkLoose(List<Category> cats)
    {
        var loose = cats.Where(c => c.Name == "Aid & food").SelectMany(c => c.Entries).Where(e => e.Group == null).ToList();
        var plants = cats.SelectMany(c => c.Entries).Where(e => e.Harvestable && e.Group == null).ToList();
        var both = loose.Select(e => e.Name).Intersect(plants.Select(e => e.Name), StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var e in loose.Where(e => both.Contains(e.Name))) e.Which = "(loose)";
        foreach (var e in plants.Where(e => both.Contains(e.Name))) e.Which = "(plant)";
    }
    /// <summary>For search: the English names and, in another language, the translated ones too.</summary>
    public IEnumerable<string> SearchNames
    {
        get
        {
            if (Loc.English && InGame != null) return ItemNames.Prepend(Name).Append(InGame).Concat(Gives ?? new());
            if (Loc.English) return Gives == null ? ItemNames.Prepend(Name) : ItemNames.Prepend(Name).Concat(Gives);
            var s = Shown; // refreshes the cache (and drops a stale list) when the language changed
            var gives = Gives ?? new();
            return search ??= ItemNames.Prepend(Name).Prepend(InGame ?? Name).Concat(ItemNames.Select(Loc.Name)).Concat(gives).Concat(gives.Select(Loc.Name)).Append(s).Distinct().ToList();
        }
    }

    public override string ToString() => Name;
}

public sealed class Category
{
    public string Name = "";
    /// <summary>The name in the app's language (Name stays the English key).</summary>
    public string Shown => Loc.Name(Name);
    public string Description = "";
    public Style DefaultStyle = new();
    public List<Entry> Entries = new();
    /// <summary>Heading the category is listed under.</summary>
    public string Section = "ITEMS";
    /// <summary>Sub-heading inside the section ("" = none), e.g. "Seasonal" in EVENTS; ordered by <see cref="Catalog.GroupRank"/>.</summary>
    public string Group = "";
    /// <summary>Its entries are groups of other entries (XP recipes). Its look goes to the entries a recipe ticks, as their
    /// own look (Project.RecipeLooks).</summary>
    public bool Groups;
}

/// <summary>The user's setup: what is ticked and how it should look. Saved next to the exe.</summary>
public sealed class Project
{
    public string ModName { get; set; } = "ESPMaker"; // new setups; older ones keep "ItemFinder"
    /// <summary>The Pip-Boy map's own name ("&lt;name&gt; - Map.ba2"); null = the mod's name (setups from before it had one).
    /// Set when a map is built (user 2026-12-24: the map and the ESP mod named and built apart).</summary>
    public string? MapName { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string MapNameOrMod => string.IsNullOrWhiteSpace(MapName) ? ModName : MapName;
    public Dictionary<string, Style> CategoryStyles { get; set; } = new();
    public HashSet<string> Selected { get; set; } = new();
    public Dictionary<string, Style> Overrides { get; set; } = new();
    /// <summary>Start from other mods' versions of a model (keeps e.g. another ESP mod's highlight); false = the game's original.</summary>
    public bool KeepOtherMods { get; set; } = true;
    /// <summary>The build also marks the picks' spots on the Pip-Boy map (a replaced map texture in the textures archive).</summary>
    public bool PipBoyMap { get; set; }
    /// <summary>Build & save builds the ESP mod (glow, beams...); false = only the Pip-Boy map, the installed mod stays
    /// as it is (the "ESP mod" switch in Build & save, user 2026-12-08).</summary>
    public bool BuildMod { get; set; } = true;
    /// <summary>Entry ids ticked in the Map page's list: shown there and marked on the built Pip-Boy map.</summary>
    public HashSet<string> MapShown { get; set; } = new();
    /// <summary>Only sure spots on the maps (Map page, look panel, built Pip-Boy map): random spawn spots (rings)
    /// left out (user 2026-12-07).</summary>
    public bool MapNoRandom { get; set; }
    /// <summary>Map dot colours picked apart from the glow (entry id -> "#RRGGBB"; user 2026-12-05). None = the glow colour.</summary>
    public Dictionary<string, string> MapColours { get; set; } = new();
    /// <summary>The colour of an entry's dots on the maps (the Map page, the look panel's map, the built Pip-Boy map).</summary>
    public Color MapDot(Entry e, Color glow) => MapColours.TryGetValue(e.Id, out var c) ? Materials.Parse(c) : glow;
    /// <summary>Map pin icons picked apart from the category's (entry id -> CatIcons kind, "" = a plain dot; user
    /// 2026-12-06). None = the category's icon.</summary>
    public Dictionary<string, string> MapIcons { get; set; } = new();
    public string MapIcon(Entry e, string category) => MapIcons.TryGetValue(e.Id, out var k) ? k : category;
    /// <summary>Raid helpers ticked in the Raids window (RaidHelpers ids en06, generators, stalkers, drillweapons; user 2026-12-09). The fuel helper
    /// isn't kept here: it is the Fuel Canister item's tick + pick-up mat (MainForm.FuelHelperOn).</summary>
    public HashSet<string> RaidHelpers { get; set; } = new();
    /// <summary>The raid helpers' hit areas are drawn in game (see-through, RaidHelpers.ShowColour).</summary>
    public bool RaidShowAreas { get; set; }
    /// <summary>What the Fuel canisters helper did to the Fuel Canister item, so unticking it takes back only that:
    /// "tick:&lt;id&gt;" (it ticked the item), "look:&lt;id&gt;" (it made the item's own look).</summary>
    public HashSet<string> RaidAdded { get; set; } = new();
    /// <summary>The red-look raid helpers (Stalkers, drill attackers' weapons; user 2026-12-11) recolour items that may already
    /// have their own look: entry id -> that look, put back when the helper is unticked.</summary>
    public Dictionary<string, Style> RaidLooks { get; set; } = new();
    /// <summary>Per entry: models (parts) left out of the mod - e.g. a robot's weapons or the EN06 base.</summary>
    public Dictionary<string, HashSet<string>> OffParts { get; set; } = new();
    /// <summary>Parts with their own look (entry id -> model -> look), e.g. the Pint-Sized Slasher mask inside Spooky Scorched.</summary>
    public Dictionary<string, Dictionary<string, Style>> PartLooks { get; set; } = new();

    /// <summary>The models of an entry that go into the mod.</summary>
    public List<string> ModelsOf(Entry e) =>
        OffParts.TryGetValue(e.Id, out var off) ? e.Models.Where(m => !off.Contains(m)).ToList() : e.Models;
    /// <summary>Setup format: 2 = glow strength rescaled (old 40 % = new 100 %); 3 = glow test methods dropped.
    /// Missing in older files (0).</summary>
    public int Version { get; set; }
    /// <summary>The newest setup format (MainForm.MigrateSetup brings older ones up to it).</summary>
    public const int CurrentVersion = 12; // 6: ESP Maker's own enemy colours; 7: junk split by component; 8, 9: Style.OneAtATime; 10: The Lost; 11: Plants (Common); 12: Stalkers helper off the mole miners
    /// <summary>A new, empty setup - already in the newest format (a plain new Project() reads as a very old one).</summary>
    public static Project Fresh() => new() { Version = CurrentVersion };
    /// <summary>Entries whose own look came from ticking an XP recipe (and follows the XP recipes look); unticking them
    /// takes it away again. An Item look set by hand takes them off this list.</summary>
    public HashSet<string> RecipeLooks { get; set; } = new();
    /// <summary>Other mods' archives this project was imported from: never a starting point for builds (their highlight
    /// would stay under ours).</summary>
    public List<string> ImportedFrom { get; set; } = new();

    /// <summary>Brings an older setup up to date (glow strength scale).</summary>
    public void Upgrade()
    {
        if (Version < 2)
            foreach (var st in CategoryStyles.Values.Concat(Overrides.Values))
                st.GlowOpacity = Math.Clamp((int)Math.Round(st.GlowOpacity / 0.4 / 5) * 5, 5, 100);
        if (Version < 3) // the glow test is over: everything uses the method that won
            foreach (var st in CategoryStyles.Values.Concat(Overrides.Values)) st.GlowMethod = "";
        Version = Math.Max(Version, 3); // 4: recipe looks given (MainForm.MigrateSetup - it needs the entries)
    }

    /// <summary>An item's own look, else its category's look. While the category colour is still the default,
    /// things keep their enemy colour (each creature its own, see Palette); a colour the user picks for the
    /// category goes to everything in it.</summary>
    public Style StyleOf(Entry e, Category c)
    {
        if (Overrides.GetValueOrDefault(e.Id) is Style own) return own;
        var cs = CategoryStyles.GetValueOrDefault(c.Name) ?? c.DefaultStyle;
        if ((Palette.EnemyColour(e) ?? e.Colour) is not string colour) return cs;
        bool glowDefault = string.Equals(cs.GlowColor, c.DefaultStyle.GlowColor, StringComparison.OrdinalIgnoreCase);
        bool beamDefault = string.Equals(cs.BeamColor, c.DefaultStyle.BeamColor, StringComparison.OrdinalIgnoreCase);
        if (!glowDefault && !beamDefault) return cs;
        var st = cs.Clone();
        if (glowDefault) st.GlowColor = colour;
        if (beamDefault) st.BeamColor = colour;
        return st;
    }

    public static string AutosavePath => AppPaths.File("autosave.itemfinder.json");

    /// <summary>Everything that changes the built mod, as one string (selection order doesn't matter).</summary>
    public string Fingerprint()
    {
        var copy = Json.Clone(this);
        var sel = Selected.OrderBy(s => s, StringComparer.Ordinal).ToList();
        copy.Selected = new();
        return System.Text.Json.JsonSerializer.Serialize(new { copy, sel }, Json.Options);
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static T? Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
    public static void Write<T>(string path, T value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Options));
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;
}

/// <summary>Builds the categories from the game's own data, so new items appear after game updates.</summary>
public static class Catalog
{
    public const string Bobbleheads = "Bobbleheads", Magazines = "Magazines", XpPlants = "XP food ingredients (plants)", XpRecipes = "XP recipes", Plans = "Plans", LootSpots = "Loot spots & event objects";

    /// <summary>Food effects that boost XP or Intelligence (Intelligence also raises XP gain).</summary>
    /// <summary>Old "xpplant:..." ids -> the plant models they lit (to move old setups to Plants (all)).</summary>
    public static readonly Dictionary<string, HashSet<string>> OldXpPlantModels = new();

    static HashSet<string> XpEffects => (xpEffects?.From == Rules.Current ? xpEffects : xpEffects = (Rules.Current, new(Rules.Current.Catalog.XpEffects, StringComparer.OrdinalIgnoreCase))).Value.Set;
    static (Rules From, HashSet<string> Set)? xpEffects;

    /// <summary>Editor IDs of cut / test / backup records - their names are hidden when the model has better ones.</summary>
    static Regex Junk => Rules.Rx(Rules.Current.Catalog.Junk);

    /// <summary>Item colours, from the hues no enemy colour uses (enemies: red/orange, yellow, teal,
    /// blue, purple, pink): nothing glows white; 120-165 deg green and 225-265 deg blue-violet are free.</summary>
    public const string Collectible = "#FFFFFF", PlantGreen = "#2EFF8A", LootViolet = "#6E5CFF", Everyday = "#C8E6FF";

    /// <summary>The item defaults before the colour scheme (to move setups still on them).</summary>
    public static readonly Dictionary<string, (string Old, string Now)> OldItemColours = new()
    {
        [Bobbleheads] = ("#FFD84A", Collectible), [Magazines] = ("#FF4FD8", Collectible), [Plans] = ("#38D8FF", Collectible),
        [XpRecipes] = ("#40FF60", PlantGreen), [LootSpots] = ("#FFD040", LootViolet), ["Plants (all)"] = ("#80FF40", PlantGreen),
        ["Aid & food"] = ("#FF5050", Everyday), ["Junk & misc"] = ("#FFA040", Everyday),
    };

    static Style Look(string color, int length = 1000) => new() { GlowColor = color, BeamColor = color, BeamLength = length };

    // a few records start with "/Meshes/" (the default paper loot bag)
    public static string NormalizeModel(string model) => Regex.Replace(Ba2Path.Normalize(model).Replace("\\\\", "\\"), @"^meshes\\", "");

    /// <param name="modelExists">Whether meshes\&lt;model&gt; is in the game files - records whose model is missing are left out.</param>
    public static List<Category> Build(GameIndex idx, Func<string, bool>? modelExists = null)
    {
        var exists = new Dictionary<string, bool>();
        bool Exists(string m) => modelExists == null || (exists.TryGetValue(m, out var x) ? x : exists[m] = modelExists(m));
        var world = idx.Records.Where(r => GameIndex.WorldTypes.Contains(r.Type) && Exists(NormalizeModel(r.Model))).ToList();
        var byModel = world.GroupBy(r => NormalizeModel(r.Model)).ToDictionary(g => g.Key, g => g.ToList());
        // weapons are put together from their default mods' models (receiver, barrel, grip, blade...); the record's own
        // model is often an empty dummy receiver. The part models count as the weapon's models (spots, names).
        var weaponModels = new Dictionary<EsmRecord, List<string>>();
        foreach (var r in world.Where(r => r.Type == "WEAP"))
        {
            var parts = (r.Parts ?? new()).Select(p => idx.ById.GetValueOrDefault(p)).Where(o => o?.Type == "OMOD" && o.Model.Length > 0)
                .Select(o => NormalizeModel(o!.Model)).Where(Exists).ToList();
            var own = NormalizeModel(r.Model);
            var models = (parts.Count > 0 && own.Contains("dummy", StringComparison.OrdinalIgnoreCase) ? parts : parts.Prepend(own))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            weaponModels[r] = models;
            foreach (var m in models.Where(m => m != own))
                if (byModel.TryGetValue(m, out var users)) { if (!users.Contains(r)) users.Add(r); }
                else byModel[m] = new() { r };
        }
        var cats = new List<Category>();

        // --- Bobbleheads: every type has its own model.
        var bobble = new Category
        {
            Name = Bobbleheads,
            Description = Tr("Each bobblehead type has its own model, so you can pick them one by one. Bobbleheads shown on a Bobblehead Stand in a CAMP light up too."),
            DefaultStyle = Look(Collectible),
        };
        foreach (var g in world.Where(r => r.Type is "MISC" or "ALCH" && Regex.IsMatch(r.Name, @"^(Glowing )?Bobblehead: ", RegexOptions.IgnoreCase))
                               .GroupBy(r => NormalizeModel(r.Model)))
        {
            var name = g.Select(r => Regex.Replace(r.Name, "^Glowing ", "", RegexOptions.IgnoreCase)).GroupBy(n => n).OrderByDescending(n => n.Count()).First().Key;
            bobble.Entries.Add(MakeEntry(bobble, "bobble:" + g.Key, name, new[] { g.Key }, byModel, ""));
        }
        bobble.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        cats.Add(bobble);

        // --- Magazines: hundreds of titles share four models (only the cover differs), so it's all or nothing.
        var mags = new Category
        {
            Name = Magazines,
            Description = Tr("Magazines have no model of their own: each sits on one of a few covers, and every title on a cover lights up together (hover an entry to see its titles). Pick the covers you want. Magazines lying around as decoration light up too."),
            DefaultStyle = Look(Collectible),
        };
        var magRecs = world.Where(r => r.Type is "BOOK" or "ALCH" && Regex.IsMatch(r.EditorId, @"^(Magazine_|PerkMag)", RegexOptions.IgnoreCase)).ToList();
        foreach (var g in magRecs.GroupBy(r => NormalizeModel(r.Model)).OrderByDescending(g => g.Select(r => r.Name).Distinct().Count()))
        {
            var titles = g.Select(r => r.Name.Trim()).Distinct().OrderBy(n => n).ToList();
            var series = titles.GroupBy(n => Regex.Replace(n, @"\s*\d+$", "")).OrderByDescending(x => x.Count()).ToList();
            var file = Path.GetFileNameWithoutExtension(g.Key);
            var month = Regex.Match(file, "^comic_grognak(jan|feb|mar|apr)$", RegexOptions.IgnoreCase);
            var months = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["jan"] = "January", ["feb"] = "February", ["mar"] = "March", ["apr"] = "April" };
            var robco = Regex.Match(file, "^robcofun(.+)$", RegexOptions.IgnoreCase);
            string name = month.Success ? $"{months[month.Groups[1].Value]} comic cover ({titles.Count} magazines)"
                : robco.Success ? $"RobCo Fun ({System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(robco.Groups[1].Value)} cover)"
                : titles.Count == 1 ? titles[0] : series.Count == 1 ? $"{series[0].Key} ({titles.Count} issues)" : $"{file} ({titles.Count} magazines)";
            var e = MakeEntry(mags, "magazines:" + g.Key, name, new[] { g.Key }, byModel, "");
            e.ItemNames = titles.Concat(e.ItemNames).Distinct().ToList(); // the titles first in the hover list
            e.Detail = series.Count == 1 ? Tf("{0} title(s)", titles.Count) : string.Join(", ", series.Take(4).Select(x => $"{x.Key} ×{x.Count()}")) + (series.Count > 4 ? ", ..." : "");
            mags.Entries.Add(e);
        }
        var magModels = mags.Entries.SelectMany(e => e.Models).ToHashSet();
        var bobbleModels = bobble.Entries.SelectMany(e => e.Models).ToHashSet();
        cats.Add(mags);

        // --- XP recipes: food that boosts XP or Intelligence, from the game's own recipes; each recipe lights up its
        // ingredients - the plants that give them and the ingredients lying in the world.
        var xp = new Category
        {
            Name = XpRecipes,
            Description = Tr("Food that boosts XP or Intelligence (from the game's own recipes). Selecting a recipe selects its ingredients - the plants to harvest and the ingredients lying in the world, as listed in Plants, Aid & food... (they show in Your picks one by one, each with its own category's look). Click ► in front of a recipe to see them and deselect the ones you already have. The look set here goes to what a recipe selects (shown as their own look)."),
            DefaultStyle = Look(PlantGreen, 600),
            Groups = true,
        };
        // each recipe's ingredients and their models (plant bush + the thing lying around): matched to entries at the end
        var recipeModels = new List<(Entry Recipe, Dictionary<string, List<string>> Ingredients)>();
        var xpFoods = idx.Records.Where(r => r.Type == "ALCH" && r.Effects != null &&
                                             r.Effects.Any(f => idx.ById.TryGetValue(f, out var m) && XpEffects.Contains(m.EditorId))).ToList();
        var crafted = idx.Records.Where(r => r.Type == "COBJ" && r.Product != 0).Select(r => r.Product).ToHashSet();
        var flora = world.Where(r => r.Type == "FLOR" && r.Harvest != 0).ToList();
        var worldSpots = idx.WorldSpots();
        foreach (var food in xpFoods.GroupBy(f => f.Name.Trim()).Select(g => g.First()))
        {
            var ingredients = idx.Records.Where(r => r.Type == "COBJ" && r.Product == food.FormId && r.Parts != null)
                                 .SelectMany(r => r.Parts!).Distinct().Select(p => idx.ById.GetValueOrDefault(p)).OfType<EsmRecord>().ToList();
            if (ingredients.Count == 0) continue;
            var partNames = new Dictionary<string, string>();
            var make = new List<string>();
            var elsewhere = new List<string>();
            foreach (var ing in ingredients.OrderBy(i => i.Name))
            {
                bool found = false;
                // the plants that give it (the plant's name must match - some harvest lists are shared by odd plants)
                foreach (var p in flora.Where(f => idx.Gives(f.Harvest, ing.FormId) && SameThing(f.Name, ing.Name)))
                {
                    partNames.TryAdd(NormalizeModel(p.Model), $"{ing.Name} (plant)");
                    // what the old "XP food ingredients (plants)" entry of this ingredient stood for (setup migration)
                    (OldXpPlantModels.TryGetValue("xpplant:" + ing.FormId.ToString("x8"), out var old) ? old
                        : OldXpPlantModels["xpplant:" + ing.FormId.ToString("x8")] = new()).Add(NormalizeModel(p.Model));
                    found = true;
                }
                // lying in the world - not water (its carton model is in every house)
                bool water = ing.Name.Contains("Water", StringComparison.OrdinalIgnoreCase);
                if (!water && worldSpots.GetValueOrDefault(ing.FormId) > 0 && ing.Model.Length > 0)
                {
                    partNames.TryAdd(NormalizeModel(ing.Model), ing.Name);
                    found = true;
                }
                if (found) continue;
                (crafted.Contains(ing.FormId) || water ? make : elsewhere).Add(ing.Name);
            }
            var models = partNames.Keys.Where(modelExists).ToList();
            if (models.Count == 0) continue;
            // several plant models of one ingredient: "Firecracker Berry (plant 1)", "(plant 2)"
            foreach (var same in models.GroupBy(m => partNames[m]).Where(g => g.Count() > 1).ToList())
            {
                int n = 0;
                foreach (var m in same) partNames[m] = partNames[m].EndsWith(" (plant)") ? partNames[m][..^1] + $" {++n})" : partNames[m] + $" {++n}";
            }
            var e = new Entry
            {
                Id = "recipe:" + food.FormId.ToString("x8"), Category = xp.Name, Name = food.Name.Trim(), Spots = -1, NoLink = true,
                ItemNames = ingredients.Select(i => i.Name).Distinct().ToList(),
                Detail = string.Join(" · ", new[]
                {
                    make.Count > 0 ? "also needs: " + string.Join(", ", make) : "",
                    elsewhere.Count > 0 ? "from creatures / fishing: " + string.Join(", ", elsewhere) : "",
                }.Where(x => x.Length > 0)),
            };
            var byIngredient = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in models)
            {
                var ing = Regex.Replace(partNames[m], @" \(plant( \d+)?\)$", "");
                (byIngredient.TryGetValue(ing, out var l) ? l : byIngredient[ing] = new()).Add(m);
            }
            recipeModels.Add((e, byIngredient));
            xp.Entries.Add(e);
        }
        xp.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        cats.Add(xp);

        // --- Plans: almost every plan uses one of two models, so per-plan choice is impossible. Only models
        // used mostly by plans - the few plans on e.g. the recipe book would light up all recipes too.
        var plans = new Category
        {
            Name = Plans,
            Description = Tr("Almost all plans use one of two models - a rolled blueprint or Brotherhood tech documents - so the game can't light up a single plan. Select one or both kinds."),
            DefaultStyle = Look(Collectible),
        };
        var planLabels = new Dictionary<string, string>
        {
            [@"props\instr03blueprint.nif"] = "Plans (blueprint)",
            [@"props\bostechdocs.nif"] = "Plans (Brotherhood tech documents)",
        };
        foreach (var g in world.Where(r => r.Type == "BOOK" && r.Name.StartsWith("Plan: ", StringComparison.OrdinalIgnoreCase))
                               .GroupBy(r => NormalizeModel(r.Model)))
        {
            int onModel = byModel[g.Key].Count(r => !Junk.IsMatch(r.EditorId));
            if (g.Count() * 2 < onModel) continue; // the model mostly shows other things
            var label = planLabels.GetValueOrDefault(g.Key) ?? g.OrderBy(r => r.Name.Length).First().Name;
            var e = MakeEntry(plans, "plans:" + g.Key, label, new[] { g.Key }, byModel, "");
            int n = g.Select(r => r.Name).Distinct().Count();
            e.Detail = n == 1 ? Tr("1 plan") : Tf("{0} plans", n);
            plans.Entries.Add(e);
        }
        plans.Entries.Sort((a, b) => b.ItemNames.Count.CompareTo(a.ItemNames.Count));
        cats.Add(plans);

        // --- Loot spots & event objects: containers / activators worth finding, by their in-game name.
        var spots = new Category
        {
            Name = LootSpots,
            Description = Tr("Containers and spots worth finding - caps stashes, safes, treasure map mounds... (event objects are under EVENTS) They keep their beam after you've looted them (the game uses one model for full and empty)."),
            DefaultStyle = Look(LootViolet),
        };
        foreach (var (label, names, extra) in new (string, string, string[])[]
                 {
                     ("Caps stashes", "^Caps Stash$", Array.Empty<string>()),
                     ("Safes", "^(Safe|Wall Safe|Loot Safe|Loot Wall Safe)$", Array.Empty<string>()),
                     ("Treasure map mounds", "^Mound$", Array.Empty<string>()),
                     ("Duffle bags", "^Duffle Bag$", Array.Empty<string>()),
                     ("Overseer's caches", "^Overseer's Cache$", Array.Empty<string>()),
                     ("First aid boxes", "^(First Aid|Chem Box|Animal Control Kit)$", Array.Empty<string>()),
                     ("Ammo boxes", "^Ammo Box$", new[] { @"setdressing\ammo\ammoboxnotskinned.nif" }),
                     ("Chem containers", "(?!)", new[] { @"setdressing\arktoschemcontainer01.nif" }),
                     ("Deathclaw nests", "^Deathclaw Nest$", Array.Empty<string>()),
                 })
        {
            var rx = new Regex(names, RegexOptions.IgnoreCase);
            var models = world.Where(r => r.Type is "CONT" or "ACTI" && rx.IsMatch(r.Name.Trim()))
                              .Select(r => NormalizeModel(r.Model)).Concat(extra.Where(Exists)).Distinct().OrderBy(m => m).ToList();
            if (models.Count == 0) continue;
            var e = MakeEntry(spots, "spot:" + label.ToLowerInvariant(), label, models, byModel, "");
            e.Detail = models.Count == 1 ? Tr("1 model") : Tf("{0} models", models.Count);
            spots.Entries.Add(e);
        }
        cats.Add(spots);

        // --- Pre-war food: the game has no keyword for it - a list of names (Fallout wiki), one entry per food.
        var prewar = new Category
        {
            Name = PreWarFood,
            Description = Tr("Packaged food from before the war (Fancy Lads, Sugar Bombs, Cram, InstaMash...). The same entries as in Aid & food - selecting one here selects it there too. Some share a model with cooked food (hover to see)."),
            DefaultStyle = Look(Everyday),
        };
        var prewarNames = PreWarFoods.ToHashSet(StringComparer.OrdinalIgnoreCase);
        // foods on the same model(s) are one entry: the six bubblegum flavours look the same
        foreach (var g in world.Where(r => r.Type == "ALCH" && prewarNames.Contains(r.Name.Trim()) && !Junk.IsMatch(r.EditorId))
                               .GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                               .Select(n => (Name: n.Key, Models: n.Select(r => NormalizeModel(r.Model)).Distinct().OrderBy(m => m).ToList()))
                               .GroupBy(n => string.Join("|", n.Models)))
        {
            var foods = g.Select(n => n.Name).OrderBy(n => n.Length).ThenBy(n => n).ToList();
            var name = foods.Count == 1 ? foods[0] : foods.Count == 2 ? $"{foods[0]} / {foods[1]}" : $"{foods[0]} ({foods.Count} kinds)";
            var e = MakeEntry(prewar, "prewar:" + g.First().Models[0], name, g.First().Models, byModel, "");
            if (foods.Count > 2) e.Detail = string.Join(", ", foods);
            prewar.Entries.Add(e);
        }
        prewar.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        cats.Add(prewar);

        // --- Notes & holotapes: thousands of notes share a few paper models (like magazines), so one entry per model.
        // Only models used mostly by notes - a note on a book or a toy would light up every copy of it.
        var notes = new Category
        {
            Name = Notes,
            Description = Tr("Notes, letters and holotapes lying around. They share a few models (paper, torn paper, holotape...), so every note on a model lights up together - hover an entry to see them. Notes you've already read light up too."),
            DefaultStyle = Look(Collectible),
        };
        bool IsNote(EsmRecord r) => r.Type is "BOOK" or "NOTE" && !Junk.IsMatch(r.EditorId)
                                    && !Regex.IsMatch(r.Name, @"^(Plan|Recipe|Schematic|Diagram): ", RegexOptions.IgnoreCase)
                                    && !Regex.IsMatch(r.EditorId, @"^(Magazine_|PerkMag)", RegexOptions.IgnoreCase);
        var noteLabels = new Dictionary<string, string>
        {
            [@"props\note_classified.nif"] = "Notes (paper)",
            [@"props\note_classfied.nif"] = "Notes (paper, folded)",
            [@"props\note_lowpoly.nif"] = "Notes (paper, small)",
            [@"props\noteripped_lowpoly.nif"] = "Notes (torn paper)",
            [@"props\holotape_prop.nif"] = "Holotapes",
            [@"interface\note\dotmatrixpage01.nif"] = "Printouts",
            [@"interface\note\postcard_lowpoly01.nif"] = "Postcards",
            [@"interface\note\lowpoly_notepad01.nif"] = "Notepads",
            [@"props\note_topsecret.nif"] = "Top secret notes",
        };
        foreach (var g in world.Where(IsNote).GroupBy(r => NormalizeModel(r.Model)))
        {
            if (magModels.Contains(g.Key) || bobbleModels.Contains(g.Key)) continue;
            int onModel = byModel[g.Key].Count(r => !Junk.IsMatch(r.EditorId));
            if (g.Count() * 2 < onModel) continue; // the model mostly shows other things
            var titles = g.Select(r => r.Name.Trim()).Distinct().OrderBy(n => n).ToList();
            var e = MakeEntry(notes, "notes:" + g.Key, noteLabels.GetValueOrDefault(g.Key) ?? (titles.Count == 1 ? titles[0] : Label(g.ToList())), new[] { g.Key }, byModel, "");
            e.ItemNames = titles.Concat(e.ItemNames).Distinct().ToList();
            e.Detail = titles.Count == 1 ? Tr("1 note") : Tf("{0} notes", titles.Count);
            notes.Entries.Add(e);
        }
        notes.Entries.Sort((a, b) => b.ItemNames.Count.CompareTo(a.ItemNames.Count));
        cats.Add(notes);

        // --- Everything else, by kind of record, one entry per model.
        var generic = new (string Name, string[] Types, string Description, string Color)[]
        {
            ("Plants (all)", new[] { "FLOR" }, "Every harvestable plant. The beam disappears once the plant is harvested.", PlantGreen),
            ("Aid & food", new[] { "ALCH", "INGR" }, "Food, drinks, chems and ingredients lying in the world. Many of these show in your Pip-Boy item preview with the same model.", Everyday),
            ("Junk & misc", new[] { "MISC" }, "Misc items lying in the world that don't scrap into anything (scrap junk is under JUNK, by its main component).", Everyday),
            ("Weapons", new[] { "WEAP" }, "Weapons lying in the world (baseball bats, pipe guns...). The game uses the same model for a weapon " +
                                         "in someone's hands: your own weapon and weapons enemies or players carry glow too.", Everyday),
        };
        foreach (var (name, types, description, color) in generic)
        {
            var c = new Category { Name = name, Description = description, DefaultStyle = Look(color) };
            // junk: one category per main scrap component (the first one the game lists), under JUNK; entry ids stay
            // "name:Junk & misc:..." so older setups keep their ticks
            var junk = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
            string? Component(string model)
            {
                if (!types.Contains("MISC")) return null;
                return (byModel.GetValueOrDefault(model) ?? new()).Where(r => r.Type == "MISC" && r.Parts is { Count: > 0 })
                    .Select(r => idx.ById.GetValueOrDefault(r.Parts![0])).Where(x => x?.Type == "CMPO" && x.Name.Trim().Length > 0)
                    .GroupBy(x => x!.Name.Trim()).OrderByDescending(x => x.Count()).FirstOrDefault()?.Key;
            }
            List<string> Scraps(IEnumerable<string> models) => models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new())
                .Where(r => r.Type == "MISC" && r.Parts != null).SelectMany(r => r.Parts!).Select(p => idx.ById.GetValueOrDefault(p))
                .Where(x => x?.Type == "CMPO").Select(x => x!.Name.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            Category JunkCat(string comp) => junk.TryGetValue(comp, out var jc) ? jc : junk[comp] = new Category
            {
                Name = "Junk: " + comp, Section = "JUNK", Group = JunkKind(comp), DefaultStyle = Look(color),
                Description = Tf("Junk that scraps into {0} (hover an entry to see everything it scraps into). Junk with several components is listed under each of them. Give each component its own colour to tell look-alike junk apart.",
                                 Loc.Name(comp).ToLower()),
            };
            // one label per model, then models with the same label become one entry
            var labelled = new List<(string Label, string Model)>();
            // weapons: grouped by their first real model (the receiver when the record's own is a dummy)
            foreach (var g in world.Where(r => types.Contains(r.Type) && Real(r))
                         .GroupBy(r => weaponModels.TryGetValue(r, out var wm) && wm.Count > 0 ? wm[0] : NormalizeModel(r.Model)))
            {
                if (magModels.Contains(g.Key)) continue; // magazine covers: in Magazines (named for what they hold)
                if (bobbleModels.Contains(g.Key)) continue; // bobbleheads: in Bobbleheads (not three times over)
                // the loose mod box: ~2,600 mod items share it ("X-01 Headlamp"), so it scrapped into every component
                if (g.Key == @"props\modspartbox\modcrate.nif") continue;
                // creature attacks, and props used as thrown "weapons" (gas canisters, Tato, ore) - in their own categories
                if (types.Contains("WEAP") && (g.Key.StartsWith(@"actors\") || !g.Key.Contains(@"weapons\"))) continue;
                // the recipe book is one misc item among ~190 recipes (books) - name it for what lights up
                var users = byModel.GetValueOrDefault(g.Key) ?? new();
                int recipes = users.Count(r => r.Type == "BOOK" && r.Name.StartsWith("Recipe: ", StringComparison.OrdinalIgnoreCase));
                labelled.Add((recipes >= 8 && recipes * 2 > users.Count ? "Recipes (recipe book)" : BobbleName(users) ?? Label(g.ToList(), worldSpots, byPlacement: types.Contains("FLOR")), g.Key));
            }
            foreach (var g in labelled.GroupBy(x => x.Label, StringComparer.OrdinalIgnoreCase))
            {
                var models = g.Select(x => x.Model).Distinct().OrderBy(m => m).ToList();
                // weapons: the whole gun of one record - the base weapon (named like the entry, plainest editor id);
                // variants with other default parts would overlap in the preview
                if (types.Contains("WEAP"))
                    models = models.SelectMany(k => (byModel.GetValueOrDefault(k) ?? new())
                            .Where(r => weaponModels.TryGetValue(r, out var wm) && wm.Count > 0 && wm[0] == k))
                        .OrderBy(r => r.Name.Trim().Equals(g.Key, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(r => r.EditorId.Length)
                        .Take(1).SelectMany(r => weaponModels[r]).ToList();
                if (models.Count == 0) continue;
                var main = Component(models[0]);
                var into = main != null ? JunkCat(main) : c;
                var e = MakeEntry(into, $"name:{name}:{g.Key.ToLowerInvariant()}", g.Key, models, byModel, "");
                if (models.Count > 1) e.Detail = Tf("{0} models", models.Count) + (e.Detail.Length > 0 ? ", " + e.Detail : "");
                var scraps = main != null ? Scraps(models) : new();
                if (scraps.Count > 0) e.Detail = Tr("scraps into: ") + string.Join(", ", scraps) + (e.Detail.Length > 0 ? " · " + e.Detail : "");
                e.Harvestable = types.Contains("FLOR");
                // what harvesting gives, when it isn't just the plant's own name (Kaleidopore -> Kaleidopore Flower)
                if (e.Harvestable)
                {
                    var gives = models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).Where(r => r.Type == "FLOR" && r.Harvest != 0)
                        .SelectMany(r => idx.Leaves(r.Harvest)).Select(r => r.Name.Trim()).Where(n => n.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                    if (gives.Any(g => !e.ItemNames.Contains(g, StringComparer.OrdinalIgnoreCase) && !g.Equals(e.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        e.Gives = gives;
                        var shown = string.Join(", ", gives.Take(4)) + (gives.Count > 4 ? ", ..." : "");
                        e.Detail = string.Join(" · ", new[] { Tr("harvest gives: ") + shown, e.Detail }.Where(s => s.Length > 0));
                    }
                }
                // harvestable logs, log piles and stumps share their models with every plain fallen log and stump
                if (e.Harvestable && models.All(m => m.Contains(@"landscape\trees\", StringComparison.OrdinalIgnoreCase)))
                {
                    e.Scenery = true;
                    e.Detail = "⚠ " + Tr("lights up every log or stump in the world with this model, not just the harvestable ones") + (e.Detail.Length > 0 ? " · " + e.Detail : "");
                }
                e.Assembled = types.Contains("WEAP") && models.Count > 1;
                into.Entries.Add(e);
                // the same junk under each of its other components (own tick and look: Duct Tape for adhesive or for cloth)
                foreach (var comp in scraps.Where(s => !s.Equals(main, StringComparison.OrdinalIgnoreCase)))
                {
                    var other = JunkCat(comp);
                    var copy = MakeEntry(other, $"junk:{comp.ToLowerInvariant()}:{g.Key.ToLowerInvariant()}", g.Key, models, byModel, "");
                    copy.Detail = e.Detail;
                    copy.JunkCopy = true;
                    other.Entries.Add(copy);
                }
            }
            c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            cats.Add(c);
            foreach (var jc in junk.Values.OrderBy(j => j.Name))
            {
                jc.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                cats.Add(jc);
            }
        }
        CountSpots(cats.Where(c => !c.Groups).SelectMany(c => c.Entries), byModel, idx.WorldSpots());
        cats.Add(VendingMachines(idx, Exists, byModel));
        cats.Add(WorkbenchCategory(idx, Exists));
        cats.Add(LootBags(world, byModel));
        cats.Add(StorageBoxes(world, byModel));
        cats.Add(Apparel(idx, Exists, worldSpots));
        cats.Add(AllOutfits(idx, Exists, worn: false));
        cats.Add(AllOutfits(idx, Exists, worn: true));
        cats.Add(CampItems(idx, Exists, cats));
        // recipes: their ingredients are the entries listing those models (Cranberry in Plants, Sugar in Aid & food...)
        var others = cats.Where(c => !c.Groups).SelectMany(c => c.Entries).ToList();
        foreach (var (recipe, ingredients) in recipeModels)
        {
            // one row per ingredient: the bush to harvest and the thing lying around together (not CAMP planters - the
            // same plant model, but nothing to find in the world)
            recipe.Group = new();
            foreach (var (ing, models) in ingredients)
            {
                var members = others.Where(o => o.Models.Any(models.Contains) && !o.Name.EndsWith(" planter", StringComparison.OrdinalIgnoreCase))
                                    .Distinct().ToList();
                if (members.Count == 0) continue;
                recipe.Group.Add(new Entry
                {
                    Id = recipe.Id + ":" + ing.ToLowerInvariant(), Category = string.Join(" + ", members.Select(m => m.Category).Distinct()),
                    Name = ing, Group = members, Only = models.ToHashSet(), Spots = -1, NoLink = true, ItemNames = new() { ing },
                    Detail = string.Join(" · ", members.Select(m => (m.Category.StartsWith("Plants") ? Tr("harvest: ") : Tr("lying around: ")) + m.Name)),
                });
            }
            recipe.Detail = string.Join(" · ", new[] { string.Join(", ", recipe.Group.Select(g => g.Name)), recipe.Detail }.Where(x => x.Length > 0));
        }
        xp.Entries.RemoveAll(r => r.Group is not { Count: > 0 });
        // spots set up only as scenery (no item record to count) are in the world but can't be counted
        foreach (var e in spots.Entries.Where(e => e.Spots == 0)) e.Spots = -1;
        return cats;
    }

    /// <summary>Records with a real in-game name (not an editor name like "CarFrame03Static_LN").</summary>
    static bool Real(EsmRecord r) => !(r.Name.Contains('_') && !r.Name.Contains(' '));

    static bool SameThing(string a, string b)
    {
        static IEnumerable<string> Stems(string s) => Regex.Split(s.ToLowerInvariant(), "[^a-z]+").Where(w => w.Length >= 4).Select(w => w[..4]);
        return Stems(a).Intersect(Stems(b)).Any();
    }

    /// <summary>Name for a model: its most common proper name, or "All plans" etc. for a big shared group.</summary>
    /// <summary>A bobblehead's model is named after the bobblehead, whatever else reuses it (the Sheepsquatch Horn
    /// consumable has the Sneak bobblehead as its model).</summary>
    static string? BobbleName(List<EsmRecord> users) =>
        users.Where(r => r.Type == "MISC" && r.Name.StartsWith("Bobblehead: ", StringComparison.OrdinalIgnoreCase)).Select(r => r.Name.Trim()).FirstOrDefault();

    /// <param name="spots">World spots per record: a name that is never placed loses to one that is (the Brain Fungus item,
    /// not the Brain Bombs food that reuses its model).</param>
    /// <param name="byPlacement">Plants: up to three plants on one bush are named together, most placed first.</param>
    static string Label(List<EsmRecord> recs, Dictionary<uint, int>? spots = null, bool byPlacement = false)
    {
        var good = recs.Where(r => !Junk.IsMatch(r.EditorId)).ToList();
        if (good.Count == 0) good = recs;
        var names = good.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count >= 8)
        {
            var prefix = names.Where(n => n.Contains(": ")).GroupBy(n => n[..n.IndexOf(": ")]).OrderByDescending(x => x.Count()).FirstOrDefault();
            if (prefix != null && prefix.Count() >= names.Count * 0.6) return $"All {prefix.Key.ToLowerInvariant()}s";
        }
        if (byPlacement && spots != null)
        {
            // plants sharing a bush are named together ("Firecracker Berry / Bomb Berry"): which one you see depends on
            // the region, and the game's random-plant lists aren't counted - so neither name can be called the main one
            var plantNames = good.GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase)
                                 .OrderByDescending(n => n.Sum(r => spots.GetValueOrDefault(r.FormId))).ThenByDescending(n => n.Count())
                                 .Select(n => n.Key).ToList();
            if (plantNames.Count is > 1 and <= 3) return string.Join(" / ", plantNames);
            return plantNames[0];
        }
        // a name that never lies in the world loses to one that does; otherwise the most common name
        return good.GroupBy(r => r.Name.Trim()).OrderByDescending(n => spots == null || n.Any(r => spots.GetValueOrDefault(r.FormId) > 0))
                   .ThenByDescending(n => n.Count()).ThenBy(n => n.Key.Length).First().Key;
    }

    /// <summary>Spots per entry: every placement / spawn spot of anything that uses one of its models.</summary>
    public static void CountSpots(IEnumerable<Entry> entries, Dictionary<string, List<EsmRecord>> byModel, Dictionary<uint, int> spots)
    {
        foreach (var e in entries)
        {
            e.Spots = e.Models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new()).Distinct().Sum(r => spots.GetValueOrDefault(r.FormId));
            // the 3D view opens on the model met most often (Sugar Bombs: the dirty box, not the rarer clean one - user 2026-11-16)
            if (e.Models.Count > 1)
                e.PreviewModel = e.Models.OrderByDescending(m => (byModel.GetValueOrDefault(m) ?? new()).Sum(r => spots.GetValueOrDefault(r.FormId))).First();
        }
    }

    public const string Vending = "Vending machines";

    /// <summary>Player vending machines (every CAMP design has a model of its own, so only shops light up) and the
    /// Legendary Exchange machines. CAMP objects are never placed in the world itself: their spots are unknown (-1),
    /// so they aren't dropped with the things the game never places.</summary>
    static Category VendingMachines(GameIndex idx, Func<string, bool> exists, Dictionary<string, List<EsmRecord>> byModel)
    {
        var c = new Category
        {
            Name = Vending,
            Description = Tr("Player vending machines in CAMPs - every design (Vendor Bot, Slocum's Joe, cash registers...) has a model of its own, so only shops light up. Tick them all (the box at the top of the list) to find any player's shop. The Legendary Exchange machines at train stations are here too."),
            DefaultStyle = Look("#FFB347"),
        };
        // designs that come in several colours / versions: one entry, named for all of them
        var names = new Dictionary<string, string>
        {
            [@"atx\workshop\atx_playervendingstation_cashregister\atx_cashregister.nif"] = "Cash Register Vending Machine (all colours)",
            [@"atx\workshop\atx_vendorbot\atx_vendorbot.nif"] = "Vendor Bot Vending Machine (all versions)",
            [@"atx\workshop\atx_slocum_joe_vending_protectron\atx_workshop_slocum_joe_vending_protectron.nif"] = "Slocum's Joe Vending Machine (all colours)",
            [@"atx\workshop\atx_old_west_bartender_vending_protectron\atx_workshop_old_west_bartender_vending_protectron.nif"] = "Tipsy Tom Vending Machine (all colours)",
            [@"setdressing\workshop\vendingmachines\workshopplayervendingmachine01.nif"] = "Vending Machine (the basic one)",
        };
        var designs = idx.Records.Where(r => r.Type == "ACTI" && r.Model.Length > 0 && r.Name.Trim().Length > 0
                                             && Regex.IsMatch(r.EditorId, "PlayerVend", RegexOptions.IgnoreCase)
                                             && !Regex.IsMatch(r.EditorId, "^(Test|zzz|DEPRECATED)", RegexOptions.IgnoreCase))
                                 .GroupBy(r => NormalizeModel(r.Model)).Where(g => exists(g.Key));
        foreach (var g in designs)
        {
            var name = names.GetValueOrDefault(g.Key) ?? g.Select(r => r.Name.Trim()).GroupBy(n => n).OrderByDescending(n => n.Count()).ThenBy(n => n.Key.Length).First().Key;
            // a "static" model is the kind the world's decoration uses: those machines may light up too
            var e = MakeEntry(c, "vending:" + g.Key, name, new[] { g.Key }, byModel,
                              g.Key.Contains("static") ? "CAMP shop · Nuka-Cola machines in the world may light up too" : "CAMP shop");
            e.Spots = -1;
            c.Entries.Add(e);
        }
        const string exchange = @"props\legendaryscrappingstation\legendaryscrappingstation.nif";
        if (exists(exchange))
        {
            var e = MakeEntry(c, "vending:" + exchange, "Legendary Exchange machines", new[] { exchange }, byModel, "train stations");
            CountSpots(new[] { e }, byModel, idx.WorldSpots());
            c.Entries.Add(e);
        }
        c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return c;
    }

    public const string Workbenches = "Workbenches";

    /// <summary>Crafting stations (furniture records): one entry per kind with every design of it - the world's and the
    /// CAMP ones. Seats called "bench" and power armor frames aren't stations.</summary>
    static Category WorkbenchCategory(GameIndex idx, Func<string, bool> exists)
    {
        var c = new Category
        {
            Name = Workbenches,
            Description = Tr("Crafting stations: every design of each kind, in the world and in CAMPs (players' CAMP stations light up too)."),
            DefaultStyle = Look("#7FE0FF"),
        };
        var kinds = new (string Name, string Match)[]
        {
            ("Tinker's Workbench", @"tinker"),
            ("Armor Workbench", @"armor workbench|workbencharmor"),
            ("Weapons Workbench", @"weapons? workbench|workbenchweapons|sam's workbench"),
            ("Power Armor Station", @"power armor station|workbenchpowerarmor"),
            ("Chemistry Station", @"chemistry station|workbenchchemistry"),
            ("Cooking Station", @"cooking|workbenchcooking|grill|radhog spit|donut fryer|meat spit"),
            ("Brewing Station", @"brewing|workbenchbrewing"),
        };
        var stations = idx.Records.Where(r => r.Type == "FURN" && r.Model.Length > 0 && r.Name.Trim().Length > 0
                                              && !Regex.IsMatch(r.EditorId, "^(zzz|Test|DELETE)|DoNotUse|Fabricator", RegexOptions.IgnoreCase)
                                              && !NormalizeModel(r.Model).StartsWith(@"markers\")).ToList();
        foreach (var (name, match) in kinds)
        {
            var rx = new Regex(match, RegexOptions.IgnoreCase);
            var mine = stations.Where(r => rx.IsMatch(r.Name) || rx.IsMatch(r.EditorId)).ToList();
            var models = mine.Select(r => NormalizeModel(r.Model)).Distinct().Where(exists).OrderBy(m => m).ToList();
            if (models.Count == 0) continue;
            int placed = mine.Sum(r => idx.Placed.GetValueOrDefault(r.FormId));
            c.Entries.Add(new Entry
            {
                Id = "workbench:" + name.ToLowerInvariant(), Category = Workbenches, Name = name, Models = models,
                ItemNames = mine.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList(),
                Detail = Tf("{0} design{1} · CAMP ones too", models.Count, (models.Count == 1 ? "" : "s")),
                Spots = placed > 0 ? placed : -1, // CAMP-only kinds aren't placed in the world: unknown, not "never"
            });
        }
        return c;
    }

    public const string PreWarFood = "Pre-war food", Notes = "Notes & holotapes", LootBagsName = "Loot bags",
                        StorageBoxesName = "CAMP storage boxes", ApparelName = "Clothes lying around",
                        OutfitsGroundName = "All outfits (ground & display model)", OutfitsWornName = "All outfits (worn - wearers glow)";

    /// <summary>Pre-war food (Fallout wiki list, 2026-11).</summary>
    static List<string> PreWarFoods => Rules.Current.Catalog.PreWarFoods;

    /// <summary>What's left when someone dies or drops things: the paper bag, creature meat piles, robot scrap piles and
    /// the loot bag skins players pick (Atom Shop / Scoreboard). Never placed in the world: spots unknown.</summary>
    static Category LootBags(List<EsmRecord> world, Dictionary<string, List<EsmRecord>> byModel)
    {
        var c = new Category
        {
            Name = LootBagsName,
            Description = Tr("Loot bags: dropped items (paper bag), creature meat piles, robot scrap piles and every loot bag skin players can pick. Some skins reuse a world model (paper bags, gravestones...) - those light up too."),
            DefaultStyle = Look(LootViolet),
        };
        var names = new Dictionary<string, string>
        {
            [@"setdressing\brownbag01\brownbag01.nif"] = "Paper bag (dropped items)",
            [@"setdressing\corpse_meatbag01.nif"] = "Meat pile (creature loot)",
            [@"setdressing\robotdebris\robotpile.nif"] = "Metal pile (robot loot)",
        };
        // not skins: the cut backpack, a test record on the fire hydrant, a quest duffle bag (under Loot spots)
        foreach (var g in world.Where(r => r.Type == "CONT" && Regex.IsMatch(r.EditorId, "lootbag", RegexOptions.IgnoreCase)
                                           && !Regex.IsMatch(r.EditorId, "^(CUT_|BURN_)|_Test$", RegexOptions.IgnoreCase))
                               .GroupBy(r => NormalizeModel(r.Model)).Where(g => byModel.ContainsKey(g.Key)))
        {
            // skins that share a model (Guts + Mutated Guts, Gravestone + Drifter...) are one entry: name them all, or
            // the longer names look missing (user report, 2026-11-11)
            var name = names.GetValueOrDefault(g.Key) ?? string.Join(" / ", g.OrderBy(r => Junk.IsMatch(r.EditorId) ? 1 : 0).ThenBy(r => r.Name.Length)
                                                                              .Select(r => r.Name.Trim()).Where(n => n != "").Distinct(StringComparer.OrdinalIgnoreCase));
            var e = MakeEntry(c, "lootbag:" + g.Key, name, new[] { g.Key }, byModel, names.ContainsKey(g.Key) ? "" : "loot bag skin");
            e.Spots = -1;
            c.Entries.Add(e);
        }
        // the everyday bags first, then the skins
        c.Entries = c.Entries.OrderBy(e => names.ContainsValue(e.Name) ? 0 : 1).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return c;
    }

    /// <summary>CAMP storage: the stash box and the Fallout 1st aid, ammo and scrap boxes - one entry per kind with every
    /// design of it. A shared model: every player's box lights up, not only yours.</summary>
    static Category StorageBoxes(List<EsmRecord> world, Dictionary<string, List<EsmRecord>> byModel)
    {
        var c = new Category
        {
            Name = StorageBoxesName,
            Description = Tr("Stash boxes and the Fallout 1st aid, ammo and scrap boxes in CAMPs, every design. Every player's box lights up, not only yours."),
            DefaultStyle = Look("#B08CFF"),
        };
        foreach (var (name, match) in new[] { ("Aid boxes", "^My Aid Box$"), ("Ammo boxes", "^My Ammo Storage Box$"), ("Scrapboxes", "^My Scrapbox$"), ("Stash boxes", "^My Stash Box$") })
        {
            // not designs that reuse a world container (the Hunter's Blind tent's aid box is a first aid kit): they would
            // light up every one of those in the world, and tie this entry to that loot spot
            var models = world.Where(r => r.Type == "CONT" && Regex.IsMatch(r.Name.Trim(), match, RegexOptions.IgnoreCase))
                              .Select(r => NormalizeModel(r.Model)).Where(byModel.ContainsKey).Distinct()
                              .Where(m => byModel[m].All(u => u.Type != "CONT" || u.Name.Trim().StartsWith("My ", StringComparison.OrdinalIgnoreCase)))
                              .OrderBy(m => m).ToList();
            if (models.Count == 0) continue;
            var e = MakeEntry(c, "storage:" + name.ToLowerInvariant(), name, models, byModel, $"{models.Count} design{(models.Count == 1 ? "" : "s")}");
            e.Spots = -1;
            c.Entries.Add(e);
        }
        return c;
    }

    /// <summary>Apparel lying on the ground, by its ground model - only models nobody wears (a worn model would light
    /// up every player and NPC in that outfit).</summary>
    static Category Apparel(GameIndex idx, Func<string, bool> exists, Dictionary<uint, int> worldSpots)
    {
        var c = new Category
        {
            Name = ApparelName,
            Description = Tr("Clothes and hats lying on the ground (pre-war dresses, suits, hats...). Only their ground models - clothes whose ground model is also the worn one are left out, so players wearing them don't glow."),
            DefaultStyle = Look(Everyday),
        };
        var worn = idx.Records.Where(r => r.Type == "ARMA" && r.Models != null).SelectMany(r => r.Models!).Select(NormalizeModel).ToHashSet();
        var armo = idx.Records.Where(r => r.Type == "ARMO" && r.Models != null && r.Name.Trim() is { Length: > 0 } n && n != "Default" && !Junk.IsMatch(r.EditorId)).ToList();
        var users = armo.SelectMany(r => r.Models!.Select(m => (Model: NormalizeModel(m), Rec: r))).GroupBy(x => x.Model)
                        .ToDictionary(g => g.Key, g => g.Select(x => x.Rec).Distinct().ToList());
        foreach (var (model, recs) in users)
        {
            // clothes and hats only: armour pieces are named after their mods ("Default", "BoS Epic")
            if (worn.Contains(model) || !model.Contains(@"clothes\") || !exists(model)) continue;
            if (model == @"clothes\hats\gomininghelmet.nif") continue; // no shapes that can glow
            int spots = recs.Sum(r => worldSpots.GetValueOrDefault(r.FormId));
            if (spots == 0) continue; // never lies in the world
            var names = recs.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
            c.Entries.Add(new Entry
            {
                Id = "apparel:" + model, Category = ApparelName, Name = Label(recs, worldSpots), Models = new() { model },
                ItemNames = names, Spots = spots, Detail = names.Count > 1 ? Tf("+{0} more share this model", names.Count - 1) : "",
            });
        }
        c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return c;
    }

    /// <summary>Every named outfit in the game, found in the world or not (Atomic Shop, rewards...), one row per name.
    /// worn = false: its ground model (lying around, on display). worn = true: its worn models (armor addons) - everyone
    /// wearing it glows, the player too. Clothes only (paths with "clothes\"); bodies and hands shared by many outfits
    /// are left out. Not linked to other rows sharing a model, so ticking one never ticks a creature or another list.</summary>
    /// <summary>Worn models taken: clothes and armour pieces (not power armour, not the bare bodies themselves).</summary>
    static bool WornModel(string m) => (m.Contains(@"clothes\") || m.Contains(@"armor\")) && !m.Contains("powerarmor") && !m.StartsWith(@"actors\");

    static Category AllOutfits(GameIndex idx, Func<string, bool> exists, bool worn)
    {
        var name = worn ? OutfitsWornName : OutfitsGroundName;
        var c = new Category
        {
            Name = name,
            Description = worn
                ? Tr("Every outfit, hat and armour piece in the game (not power armour), as worn: anyone wearing it glows - other players, NPCs and you too. " +
                  "Glow and marker only (no icon or name on worn clothes). Invisible: outfits show the bare body, gloves bare hands; " +
                  "hats and helmets that cover the hair or head stay visible (the game draws no hair or head under them).")
                : Tr("Every outfit and hat in the game, found in the world or not (Atomic Shop, rewards, events): its ground model - " +
                  "lying around, dropped, or on a display. Nobody wearing it glows (unless that outfit's ground model is also its worn one)."),
            DefaultStyle = Look(Everyday),
        };
        var armo = idx.Records.Where(r => r.Type == "ARMO" && r.Name.Trim() is { Length: > 0 } n && n != "Default" && !Junk.IsMatch(r.EditorId)).ToList();
        List<string> ModelsOf(EsmRecord r) => (worn
            ? (r.Parts ?? new()).Select(p => idx.ById.GetValueOrDefault(p)).Where(a => a?.Type == "ARMA" && a.Models != null).SelectMany(a => a!.Models!)
            : r.Models ?? new()).Select(NormalizeModel).Where(m => (worn ? WornModel(m) : m.Contains(@"clothes\")) && exists(m)).Distinct().ToList();
        var byRec = armo.ToDictionary(r => r, ModelsOf);
        // ground: a model many outfits use is a base piece - lighting it would light nearly everything
        var shared = worn ? new HashSet<string>() : byRec.Values.SelectMany(m => m).GroupBy(m => m).Where(g => g.Count() > 25).Select(g => g.Key).ToHashSet();
        // worn: what each part becomes when hidden, by the body slots it takes (the game draws no hair / head / body /
        // hands under a part that takes that slot): hair or head → stays visible (hair and faces are per character,
        // nothing can stand in), body → the bare body, hands → bare hands, the rest (armour pieces, hats on top) → hidden
        var bare = new Dictionary<string, string>();
        if (worn)
            foreach (var a in armo.SelectMany(r => r.Parts ?? new()).Distinct().Select(p => idx.ById.GetValueOrDefault(p)))
            {
                if (a?.Type != "ARMA" || a.Models == null) continue;
                string? kind = (a.Slots & 0x7) != 0 ? "" : (a.Slots & 0x8) != 0 ? "body" : (a.Slots & 0x30) != 0 ? "hands" : null;
                if (kind == null) continue;
                for (int i = 0; i < a.Models.Count; i++)
                    bare.TryAdd(NormalizeModel(a.Models[i]), kind.Length == 0 ? "" :
                        NormalizeModel($@"actors\character\characterassets\{(i == a.FemaleAt ? "female" : "male")}{kind}.nif"));
            }
        foreach (var g in armo.GroupBy(r => r.Name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var models = g.SelectMany(r => byRec[r]).Where(m => !shared.Contains(m)).Distinct().ToList();
            if (models.Count == 0 || models.Contains(@"clothes\hats\gomininghelmet.nif")) continue;
            c.Entries.Add(new Entry
            {
                Id = (worn ? "outfitworn:" : "outfit:") + g.Key.ToLowerInvariant(), Category = name, Name = g.Key, Models = models,
                ItemNames = new() { g.Key }, NoLink = true, NoIcon = worn, Worn = worn,
                BeamModels = worn ? new() { models[0] } : null,
                Bare = worn ? models.Where(bare.ContainsKey).ToDictionary(m => m, m => bare[m]) : null,
                Detail = models.Count > 1 ? Tf("{0} parts", models.Count) : "",
            });
        }
        c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return c;
    }

    /// <summary>Section of the advanced "Everything else" categories (always shown; was an option until 2.0).</summary>
    public const string PlantsAll = "Plants (all)", PlantsCommon = "Plants (Common)";

    /// <summary>Plants (Common): Plants (all) without the flux plants (the rules' categories copied from it by what the
    /// harvest gives: Nuked flora, Flux plants outside blast zones) and without what isn't a plant - mineral deposits and
    /// veins, acid, oil, gravel, junk and wood piles, logs (Nexus request 2026-12-12). The same entries as in Plants (all):
    /// linked twins (same models), ticked together. Runs after the rules' categories and model fixes.</summary>
    public static void AddCommonPlants(List<Category> cats)
    {
        if (cats.FirstOrDefault(c => c.Name == PlantsAll) is not Category all || cats.Any(c => c.Name == PlantsCommon)) return;
        var fluxNames = Rules.Current.Categories.Where(r => r.HarvestGives != null && r.From == PlantsAll).Select(r => r.Name.Trim()).ToHashSet();
        var flux = cats.Where(c => fluxNames.Contains(c.Name)).SelectMany(c => c.Entries).SelectMany(e => e.Models).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var notPlant = new Regex(@"\\harvestables\\|\\floramineral|\\mineralwall|\\florairradiatedore|^landscape\\trees\\", RegexOptions.IgnoreCase);
        var c = new Category
        {
            Name = PlantsCommon, Section = all.Section, Group = all.Group, DefaultStyle = all.DefaultStyle.Clone(),
            Description = Tr("Harvestable plants that don't give flux: berries, flowers, fungi, crops... Flux plants are in Nuked flora and Flux plants outside blast zones; mineral deposits, veins and other resources stay in Plants (all). The same entries as in Plants (all) - selecting one here selects it there too."),
        };
        foreach (var e in all.Entries.Where(e => e.Group == null && e.Models.Count > 0))
        {
            if (e.Scenery || e.Models.Any(flux.Contains) || e.Models.Any(notPlant.IsMatch)) continue;
            int colon = e.Id.LastIndexOf(':');
            c.Entries.Add(new Entry
            {
                Id = "commonplant:" + (colon >= 0 ? e.Id[(colon + 1)..] : e.Id), Category = c.Name, Name = e.Name, Models = e.Models.ToList(),
                ItemNames = e.ItemNames.ToList(), Gives = e.Gives, Harvestable = e.Harvestable, NoIcon = e.NoIcon, BeamModels = e.BeamModels?.ToHashSet(),
                Scenery = e.Scenery, Spots = e.Spots, PreviewModel = e.PreviewModel, Detail = e.Detail, Colour = e.Colour,
            });
        }
        if (c.Entries.Count > 0) cats.Insert(cats.IndexOf(all) + 1, c);
    }

    public const string AllSection = "ALL";

    /// <summary>A sub-heading's place inside its section. Events' come from the item rules (Rules.Events.Groups), junk's
    /// are fixed. Not listed = last.</summary>
    public static int GroupRank(string group)
    {
        int i = Rules.Current.Events.Groups.FindIndex(g => g.Name == group);
        if (i >= 0) return i;
        i = Array.IndexOf(JunkGroups, group);
        return i >= 0 ? 1000 + i : int.MaxValue;
    }

    static readonly string[] JunkGroups = { "Metals", "Chemicals", "Parts & tech", "Materials", "Other" };

    /// <summary>A scrap component's kind (the junk section's sub-heading).</summary>
    static string JunkKind(string comp) => comp.ToLowerInvariant() switch
    {
        "aluminum" or "black titanium" or "copper" or "gold" or "lead" or "silver" or "steel" or "ultracite" => "Metals",
        "acid" or "adhesive" or "antiseptic" or "asbestos" or "coal" or "fertilizer" or "nuclear material" or "oil" or "lubricant" => "Chemicals",
        "circuitry" or "crystal" or "fiber optics" or "gear" or "screw" or "spring" or "ballistic fiber" => "Parts & tech",
        "bone" or "ceramic" or "cloth" or "concrete" or "cork" or "fiberglass" or "glass" or "leather" or "plastic" or "rubber" or "wood" => "Materials",
        _ => "Other",
    };
    /// <summary>Names of its categories ("Other: Doors"); older setups said "All: ".</summary>
    public const string OtherPrefix = "Other: ", OldOtherPrefix = "All: ";
    /// <summary>Loose things only count where they are placed; activators, containers and furniture stay (events spawn them).</summary>
    static bool PlacedOnly(string[] types) => !types.Any(t => t is "ACTI" or "CONT" or "FURN");
    static Regex NothingDrawn => Rules.Rx(Rules.Current.Catalog.NothingDrawn);

    /// <summary>Every named game object whose model no other category uses, one entry per model, sorted only by record
    /// type - nothing hand-picked. Items that never lie in the world are left out (they can't show their model); activators,
    /// containers and furniture stay, events and quests may spawn them.</summary>
    public static List<Category> Rest(GameIndex idx, Func<string, bool> exists, List<Category> cats)
    {
        var covered = cats.SelectMany(c => c.Entries).SelectMany(e => e.Models).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var spots = idx.WorldSpots();
        var result = new List<Category>();
        foreach (var (name, types) in new[]
        {
            ("Activators", new[] { "ACTI" }), ("Containers", new[] { "CONT" }), ("Furniture", new[] { "FURN" }),
            ("Misc items", new[] { "MISC" }), ("Food & aid", new[] { "ALCH", "INGR" }), ("Notes & books", new[] { "BOOK", "NOTE" }),
            ("Plants", new[] { "FLOR" }), ("Weapons", new[] { "WEAP" }), ("Ammo", new[] { "AMMO" }), ("Keys", new[] { "KEYM" }),
            ("Doors", new[] { "DOOR" }), ("Apparel on the ground", new[] { "ARMO" }), ("Moveable objects", new[] { "MSTT" }),
        })
        {
            var c = new Category
            {
                Name = OtherPrefix + name, Section = AllSection, DefaultStyle = Look("#7FE3FF"),
                Description = Tf("{0} the other categories don't have, named after the game's records - not sorted or checked by hand. Search also finds editor ids here.", Loc.Name(name))
                              + (PlacedOnly(types) ? " " + Tr("Only ones placed in the world (or by a spawn list) are listed.") : ""),
            };
            bool placedOnly = PlacedOnly(types);
            // apparel: its ground models (male / female); the rest: the record's model
            foreach (var g in idx.Records.Where(r => types.Contains(r.Type) && r.Name.Trim().Length > 0)
                                         .SelectMany(r => (r.Type == "ARMO" ? r.Models ?? new() : new List<string> { r.Model }).Where(m => m.Length > 0).Select(m => (r, m)))
                                         .GroupBy(x => NormalizeModel(x.m), x => x.r, StringComparer.OrdinalIgnoreCase))
            {
                // creature attacks; editor markers and dummies have nothing to draw
                if (covered.Contains(g.Key) || g.Key.StartsWith(@"actors\") || NothingDrawn.IsMatch(g.Key) || !exists(g.Key)) continue;
                covered.Add(g.Key); // used by several record types: listed under the first one only
                var recs = g.Distinct().ToList();
                int n = recs.Sum(r => spots.GetValueOrDefault(r.FormId));
                if (n == 0 && placedOnly) continue;
                var names = recs.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
                var ids = recs.Select(r => r.EditorId).Where(x => x.Length > 0).Distinct().OrderBy(x => x).ToList();
                c.Entries.Add(new Entry
                {
                    Id = "all:" + g.Key, Category = c.Name, Name = Label(recs, spots), Models = new() { g.Key },
                    ItemNames = names, EditorIds = ids, Spots = n == 0 ? -1 : n, Harvestable = types.Contains("FLOR"),
                    Detail = string.Join(" · ", new[] { ids.FirstOrDefault() ?? "", names.Count > 1 ? Tf("+{0} more share this model", names.Count - 1) : "",
                                                        n == 0 ? "not placed directly - only where something spawns it" : "" }.Where(x => x.Length > 0)),
                });
            }
            c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            if (c.Entries.Count > 0) result.Add(c);
        }
        return result;
    }

    public const string CampItemsName = "CAMP items";

    /// <summary>Plants and trees in the way (the Mire's thick growth): ready to be made invisible so loot on the ground
    /// shows. Model files by folder (landscape\grass, plants, swamp, trees) - no records needed; harvestable plants (FLOR)
    /// and their states are left out.</summary>
    public static Category Foliage(GameIndex idx, IReadOnlyCollection<string> gameFiles)
    {
        var look = Look("#80C060");
        look.Glow = false; look.Invisible = true;
        var c = new Category
        {
            Name = "Foliage (hide it)", DefaultStyle = look,
            Description = Tr("Grass, bushes, vines and trees, already set to Invisible: check what gets in your way (the Mire) and loot on the ground shows. Invisible trees and bushes are still there - you bump into them. Harvestable plants are not in here."),
        };
        var flora = idx.Records.Where(r => r.Type == "FLOR" && r.Model.Length > 0).Select(r => NormalizeModel(r.Model)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var skip = new Regex(@"flora|hulk|marker|fx|lod|planter|picked|switchnode|harvest|ingredient|placeholder|decal|_go\b", RegexOptions.IgnoreCase);
        var models = gameFiles.Where(p => p.StartsWith(@"meshes\landscape\") && p.EndsWith(".nif")).Select(p => p[7..])
                              .Where(m => !flora.Contains(m) && !skip.IsMatch(m)).ToList();
        string File(string m) => m[(m.LastIndexOf('\\') + 1)..];
        var groups = new (string Id, string Name, Func<string, bool> Has, string Detail)[]
        {
            ("grass", "Grass & ground cover", m => m.StartsWith(@"landscape\grass\") || m.StartsWith(@"landscape\grassmounds\"), "low, but it hides things lying in it"),
            ("bushes", "Bushes, shrubs & hedges", m => m.StartsWith(@"landscape\plants\") && Regex.IsMatch(File(m), "shrub|hedge|bramble|bush|creosote|forsythia|dogwood|holly|boxwood|privet|bleachbark"), ""),
            ("vines", "Vines & creepers", m => m.StartsWith(@"landscape\plants\") && Regex.IsMatch(File(m), "vine|creeper"), "also the Mire's parasite vines on houses"),
            ("swampplants", "Ferns, moss, fungus & swamp plants", m => m.StartsWith(@"landscape\plants\") && Regex.IsMatch(File(m), "fern|moss|cattail|seaweed|kelp|fung|mushroom|swamp|marsh|stalk")
                                                                     || m.StartsWith(@"landscape\swamp\") && !File(m).StartsWith("swamptree"), ""),
            ("swamptrees", "Swamp trees (the Mire)", m => m.StartsWith(@"landscape\swamp\swamptree"), "the giant Mire trees too - you still bump into them"),
            ("trees", "Trees (everywhere)", m => m.StartsWith(@"landscape\trees\"), "every forest goes see-through - you still bump into the trunks"),
        };
        foreach (var (id, name, has, detail) in groups)
        {
            var ms = models.Where(has).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(m => m).ToList();
            if (ms.Count == 0) continue;
            c.Entries.Add(new Entry { Id = "foliage:" + id, Category = c.Name, Name = name, Models = ms, NoLink = true,
                                      Detail = (detail.Length > 0 ? detail + " · " : "") + Tf("{0} models", ms.Count) });
        }
        return c;
    }
    static Regex CampId => Rules.Rx(Rules.Current.Catalog.CampId);

    /// <summary>Things built in a CAMP (collectors, extractors, generators, purifiers, turrets, signs, displays...): the
    /// activators / containers / furniture whose editor id says CAMP, workshop, Atomic Shop or Scoreboard - one entry per
    /// model, none another category already has. Every player's copy lights up, and world spots using the same model.</summary>
    static Category CampItems(GameIndex idx, Func<string, bool> exists, List<Category> cats)
    {
        var c = new Category
        {
            Name = CampItemsName, DefaultStyle = Look("#FFB45C"),
            Description = Tr("Things built in CAMPs - collectors (Pumpkin Pie Stand, Toxic Gooler Cooler...), extractors, generators, purifiers, turrets, signs and displays, named after the game's records. Every player's copy lights up, not only yours. Plain decorations (chairs, beds, statues) aren't in the game index, so they're not here."),
        };
        var covered = cats.SelectMany(x => x.Entries).SelectMany(e => e.Models).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var spots = idx.WorldSpots();
        bool Placeable(EsmRecord r) => r.Type is "ACTI" or "CONT" or "FURN" && r.Name.Trim().Length > 0 && r.Model.Length > 0;
        var camp = idx.Records.Where(r => Placeable(r) && CampId.IsMatch(r.EditorId)).Select(r => NormalizeModel(r.Model)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // names: every named record on that model (the same stand under two names)
        foreach (var g in idx.Records.Where(Placeable).GroupBy(r => NormalizeModel(r.Model), StringComparer.OrdinalIgnoreCase))
        {
            if (!camp.Contains(g.Key) || covered.Contains(g.Key) || g.Key.StartsWith(@"actors\") || NothingDrawn.IsMatch(g.Key) || !exists(g.Key)) continue;
            var all = g.ToList();
            var recs = all.Where(r => CampId.IsMatch(r.EditorId)).ToList();
            int n = all.Sum(r => spots.GetValueOrDefault(r.FormId));
            var names = all.Select(r => r.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
            var ids = all.Select(r => r.EditorId).Where(x => x.Length > 0).Distinct().OrderBy(x => x).ToList();
            c.Entries.Add(new Entry
            {
                Id = "camp:" + g.Key, Category = c.Name, Name = Label(recs), Models = new() { g.Key },
                ItemNames = names, EditorIds = ids, Spots = n == 0 ? -1 : n,
                Detail = string.Join(" · ", new[] { recs[0].EditorId, names.Count > 1 ? Tf("+{0} more share this model", names.Count - 1) : "" }.Where(x => x.Length > 0)),
            });
        }
        c.Entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return c;
    }

    static Entry MakeEntry(Category c, string id, string name, IEnumerable<string> models, Dictionary<string, List<EsmRecord>> byModel, string detail)
    {
        var e = new Entry { Id = id, Category = c.Name, Name = name, Models = models.ToList() };
        var names = e.Models.SelectMany(m => byModel.GetValueOrDefault(m) ?? new())
                            .Select(r => r.Name.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        e.ItemNames = names;
        int others = names.Count(n => !n.Equals(name, StringComparison.OrdinalIgnoreCase));
        e.Detail = detail.Length > 0 ? detail : others > 0 ? Tf("+{0} more share this model", others) : "";
        return e;
    }
}
