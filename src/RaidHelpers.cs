using static ItemFinder.Loc;

namespace ItemFinder;

/// <summary>One raid helper (rules.json "raidHelpers"): what it changes on which model. Kind "pole": a creature's weak spot
/// capsule (Bone) becomes a pole Height m up, Lean m back, Radius m thick (Hitbox.Pole). Kind "box": a static's collision
/// body (Body) is scaled out to a box Margin m bigger on the sides, Back m on its back, Front m on its front (body-local -y), Top m up,
/// Bottom m (negative = below its floor), on collision Layer; drawn under node DrawNode (Hitbox.Box). Kind "pickup": a
/// pick-up mat of Range m, Thickness m (Pickup) - unused by the app's own list (the fuel helper is the item's look).</summary>
public sealed class RaidHelperRule
{
    public string Id { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Model { get; set; } = "";
    public string Bone { get; set; } = "";
    public int Body { get; set; }
    public string DrawNode { get; set; } = "";
    public float Height { get; set; }
    public float Lean { get; set; }
    public float Radius { get; set; }
    public float Margin { get; set; }
    public float Front { get; set; }
    public float Back { get; set; }
    public float Top { get; set; }
    public float Bottom { get; set; }
    public int Layer { get; set; } = Hitbox.LayerCritter;
    public float Range { get; set; }
    public float Thickness { get; set; } = 0.5f;
}

/// <summary>Raid helpers (Gleaming Depths, user 2026-12-09): the raid's objectives made easier to hit or pick up, ticked in
/// their own window (rail button Raids), not through item looks - hit areas stay off everything else. Sizes are the ones
/// tested in game (tools\en06-test, tools\gen3-test, the Fuel Canister look).</summary>
public static class RaidHelpers
{
    public const string En06 = "en06", Fuel = "fuel", Generators = "generators", Stalkers = "stalkers", DrillWeapons = "drillweapons";
    /// <summary>The red-look helpers (user 2026-12-11; Stalkers stages 2 and 4, weapons stage 2): like the fuel helper they tick items and change their
    /// look. Stalkers = the Ultragenetic Mole Miner Stalker red, through walls (instakill, seen in the tunnels before it reaches
    /// you); drill weapons = Missile Launcher + Mole Miner Gauntlet red (the miners that damage the drill carry them - every
    /// copy of those weapons glows, players' too). Entry ids from the game index (SelfTest --list). The rest of the look
    /// (outline / fill, strength) stays as it is (MainForm.SetLookHelper).</summary>
    public static readonly IReadOnlyDictionary<string, string[]> LookEntries = new Dictionary<string, string[]>
    {
        [Stalkers] = new[] { "event:gleaming depths (raid):ultragenetic mole miner stalker" },
        [DrillWeapons] = new[] { "name:Weapons:missile launcher", "name:Weapons:mole miner gauntlet" },
    };
    /// <summary>The regular mole miners' entry: the Stalkers helper must leave it alone (user 2026-12-27).</summary>
    public const string MoleMiner = "enemy:other creatures:mole miner";
    public const string Red = "#FF0000";
    /// <summary>A red-look helper's change to a look: the glow on and red; the Stalker's also through walls.</summary>
    public static void Paint(string id, Style st)
    {
        st.Glow = true;
        st.GlowColor = Red;
        st.Invisible = false;
        if (id == Stalkers) st.GlowFx.Walls = true;
    }
    /// <summary>The look already is what the helper makes it.</summary>
    public static bool Painted(string id, Style st) =>
        st.Glow && string.Equals(st.GlowColor, Red, StringComparison.OrdinalIgnoreCase) && !st.Invisible && (id != Stalkers || st.GlowFx.Walls);
    /// <summary>The Fuel canisters helper is the Fuel Canister item itself (user 2026-12-09): ticking it ticks that item and
    /// gives its look a pick-up mat (in its colour at the time); the decoration copies get no pick-up zone (rules revealModels).
    /// Not a build recipe (MainForm.SetFuelHelper).</summary>
    public const int FuelRange = 30, FuelThickness = 50, FuelStrength = 5;
    public const string FuelCategory = "Gleaming Depths (raid)", FuelModel = @"dlc03\setdressing\quest\fogcondensor\fogcondensorcanister01.nif";
    /// <summary>The colour hit / pick-up areas are drawn in when "show in game" is on.</summary>
    public const string ShowColour = "#40C0FF";

    /// <summary>The app's own recipes, used while the rules in use have none.</summary>
    static readonly List<RaidHelperRule> BuiltIn = new()
    {
        // test 3 pole (in game 2026-12-01: generator hit from the front, torso crits kept)
        new() { Id = En06, Kind = "pole", Model = @"actors\createabot\guardianbot\torsoguardianbot.nif", Bone = "HeatShield",
                Height = 2.2f, Lean = 0.6f, Radius = 0.2f },
        // gen3-test test 7 (in game 2026-12-09: hit from the main room, walk through, layer 50 CRITTER)
        new() { Id = Generators, Kind = "box", Model = @"setdressing\raids_generator\raids_generator.nif", Body = 1,
                DrawNode = "Generator_low", Margin = 12, Front = 20, Back = 3, Top = 10, Bottom = -3 }, // back 12 -> 3, down 6 -> 3: reached the stage 4 prep room (user 2026-12-10)
    };

    public static List<RaidHelperRule> Recipes => Rules.Current.RaidHelpers.Count > 0 ? Rules.Current.RaidHelpers : BuiltIn;

    /// <summary>The window's groups (user 2026-12-11: one long list was hard to read): objectives made easier, dangers made easier to spot.</summary>
    public const string Objectives = "objectives", Dangers = "dangers";

    /// <summary>The helpers in the window, by group, in stage order: id, group, stage, title, what it does, card icon.</summary>
    public static IReadOnlyList<(string Id, string Group, string Stage, string Title, string Text, string Glyph)> Shown => new[]
    {
        (En06, Objectives, Tr("Stage 1"), Tr("Guardian (EN06)"), Tr("Its shield generator can be hit above its head - aim over it from the front."), "🤖"),
        (Fuel, Objectives, Tr("Stage 2"), Tr("Fuel canisters"), Tr("Picked up from 30 m. A ring on the ground around each canister shows how far."), "⛽"),
        (Generators, Objectives, Tr("Stage 3"), Tr("Enclave Squad Epsilon"), Tr("The 3 shield generators can be hit from the main room."), "🛡"),
        (Stalkers, Dangers, Tr("Stages 2 and 4"), Tr("Ultragenetic Stalkers"), Tr("Glow red, also through walls: you see them in the tunnels before they reach you."), "☠"),
        (DrillWeapons, Dangers, Tr("Stage 2"), Tr("Launcher and Gauntlet miners"), Tr("The miners that damage the drill carry Missile Launchers or Mole Miner Gauntlets: those weapons glow red, so you spot them early. Your own and other players' copies glow too."), "🚀"),
    };

    /// <summary>The ticked helpers' recipes for this model (path under meshes).</summary>
    public static List<RaidHelperRule> For(Project p, string model) =>
        p.RaidHelpers.Count == 0 ? new()
        : Recipes.Where(r => p.RaidHelpers.Contains(r.Id) && Ba2Path.Normalize(r.Model).Equals(Ba2Path.Normalize(model), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The models the ticked helpers change.</summary>
    public static IEnumerable<string> Models(Project p) =>
        Recipes.Where(r => p.RaidHelpers.Contains(r.Id)).Select(r => Ba2Path.Normalize(r.Model)).Distinct(StringComparer.OrdinalIgnoreCase);
}
