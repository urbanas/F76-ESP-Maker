using static ItemFinder.Loc;

namespace ItemFinder;

/// <summary>One row of the map's list (Map page and the built Pip-Boy map's legend): an item, or several that have
/// exactly the same spots - the same thing listed in several categories (a Toaster in every Junk component), or
/// things one random spawn picks from (every bobblehead, comic covers, outfits, a plant and its nuked kind).</summary>
sealed class MapItem
{
    public string Name = "";
    /// <summary>The category it is listed under (the most common of its entries').</summary>
    public string Category = "";
    public Color Colour;
    public List<Entry> Entries = new();
    public List<WorldSpots.Spot> Pins = new();
    /// <summary>Different things share these spots: the server decides which one spawns.</summary>
    public bool Random;

    /// <summary>For the tooltip: what is in it and why it is one row.</summary>
    public string Note => Random
        ? Tr("These all spawn at the same spots - the server decides which one appears there.") + "\n"
          + string.Join(", ", Entries.Select(e => e.Shown).Distinct().Take(30)) + (Entries.Select(e => e.Shown).Distinct().Count() > 30 ? "..." : "")
        : Entries.Count > 1 ? Tf("Listed in {0} categories - one item on the map.", Entries.Select(e => e.Category).Distinct().Count())
        : Entries.Any(e => e.Id == WorldSpots.GenericId)
            ? Tr("Places where enemies come, but the server picks which ones each time (Scorched, Super Mutants, ghouls, robots...) - the game files don't say.")
        : Entries.Any(e => e.Id.StartsWith("enemy:") || e.Id.StartsWith("boss:"))
            ? Tr("Spawn points of this creature. Points that can spawn many kinds of creature are left out.") : "";

    public bool Shown(HashSet<string> on) => Entries.Any(e => on.Contains(e.Id));

    /// <summary>Spots that are random spawns (<see cref="WorldSpots.Spot.Maybe"/>, hollow pins).</summary>
    public int RandomPins => Pins.Count(p => p.Maybe);

    /// <summary>A spot count with the random spawns apart, ○ = the ring pins: "106 + 1,200 ○", "418 ○", "106"
    /// (user 2026-12-07: Dandy Boy Apples said 1,306, nearly all random food spots). A symbol, not a word: the
    /// word cut the Map list's rows at the default width; the row tooltip says what a ring is.</summary>
    public static string CountText(int all, int random) =>
        random == 0 ? all.ToString("N0") : random == all ? $"{random:N0} ○" : $"{all - random:N0} + {random:N0} ○";

    /// <summary>The rows for these entries: entries with identical spots become one row.</summary>
    /// <summary>The category icon in its pins (<see cref="CatIcons"/> kind; "" = a plain dot). Items with more spots
    /// than <see cref="IconMax"/> (plants, junk) keep plain dots: hundreds of bigger icon pins would cover the map.</summary>
    public string Icon = "";
    public const int IconMax = 800;
    /// <summary>The user picked this icon (the dot menu): it shows whatever the spot count and the budget.</summary>
    public bool IconPicked;
    /// <summary>At most this many icon pins on a map: the items with the fewest spots get theirs first (bobbleheads,
    /// magazines), the rest stay plain dots (all plants ticked: thousands of icon pins covered the map).</summary>
    public const int IconBudget = 2500;

    /// <summary>The items whose pins show their icon (see <see cref="IconBudget"/>).</summary>
    static readonly HashSet<string> Mass = new() { "leaf", "ingot", "flask", "gear", "bricks", "cube", "wrench" };

    public static HashSet<T> WithIcons<T>(IEnumerable<T> items, Func<T, int> pins, Func<T, string> icon, Func<T, bool>? picked = null)
    {
        // picked ones always (outside the budget)
        var set = picked == null ? new HashSet<T>() : items.Where(i => icon(i).Length > 0 && picked(i)).ToHashSet();
        items = items.Where(i => !set.Contains(i));
        int used = 0;
        // collectibles, enemies, events first; then the kinds there are thousands of (plants, junk)
        foreach (var it in items.Where(i => icon(i).Length > 0).OrderBy(i => Mass.Contains(icon(i))).ThenBy(pins))
        {
            if (used + pins(it) > IconBudget) break;
            used += pins(it);
            set.Add(it);
        }
        return set;
    }

    /// <param name="rowPins">A row of several entries: its pins (<see cref="WorldSpots.For(IReadOnlyCollection{Entry}, GameIndex)"/>:
    /// a spawn that only picks among the row's items is sure for the row). Null: the first entry's.</param>
    /// <param name="sureOnly">Leave the random spawn spots out (<see cref="Project.MapNoRandom"/>) - after grouping:
    /// the 20 bobbleheads stay one row with its sure pins, though each alone has only random ones.</param>
    public static List<MapItem> Make(IEnumerable<Entry> entries, Func<Entry, Color> colour, Func<Entry, List<WorldSpots.Spot>> pins, Func<Entry, string>? icon = null, Func<Entry, bool>? picked = null,
                                     Func<List<Entry>, List<WorldSpots.Spot>>? rowPins = null, bool sureOnly = false)
    {
        var groups = new Dictionary<string, List<(Entry E, List<WorldSpots.Spot> P)>>();
        foreach (var e in entries.Where(e => e.Group == null).GroupBy(e => e.Id).Select(g => g.First()))
        {
            var p = pins(e);
            // nowhere in the world: each stays its own row (nothing to share)
            string key = p.Count == 0 ? "none:" + e.Id : string.Join(";", p.Select(s => $"{s.X:0},{s.Y:0}").Order());
            (groups.TryGetValue(key, out var l) ? l : groups[key] = new()).Add((e, p));
        }
        var items = new List<MapItem>();
        foreach (var g in groups.Values)
        {
            var first = g[0].E;
            var names = g.Select(x => x.E.Shown).Distinct().ToList();
            var cat = g.GroupBy(x => x.E.Category).OrderByDescending(c => c.Count()).First().Key;
            var es = g.Select(x => x.E).ToList();
            var it = new MapItem { Entries = es, Pins = WorldSpots.Sure(g.Count > 1 && rowPins != null ? rowPins(es) : g[0].P, sureOnly), Colour = colour(first), Category = cat, Random = names.Count > 1,
                                   IconPicked = picked?.Invoke(first) == true };
            // a picked icon always shows (user 2026-12-06); the category's only up to IconMax spots
            it.Icon = icon == null || g[0].P.Count == 0 ? "" : it.IconPicked || g[0].P.Count <= IconMax ? icon(first) : "";
            // one kind of thing (every name starts the same, "Bobblehead: ..."): the category's name; else the first + more
            it.Name = names.Count == 1 ? names[0]
                    : g.All(x => x.E.Category == cat) && SameStart(names) ? Tf("{0} ({1} kinds)", Loc.Name(cat), names.Count)
                    : Tf("{0} + {1} more", names.Order(StringComparer.CurrentCultureIgnoreCase).First(), names.Count - 1);
            items.Add(it);
        }
        return items.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The names share a first word of 4+ letters ("Bobblehead: Luck", "Bobblehead: Agility").</summary>
    static bool SameStart(List<string> names)
    {
        static string First(string s) => new string(s.TakeWhile(char.IsLetter).ToArray());
        var w = First(names[0]);
        return w.Length >= 4 && names.All(n => First(n).Equals(w, StringComparison.CurrentCultureIgnoreCase));
    }
}
