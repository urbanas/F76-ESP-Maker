ESP Maker 2.11 - make your own ESP mod for Fallout 76
==================================================

ESP Maker lets you pick what you want to spot in Fallout 76 - bobbleheads, magazines, plans,
XP food, pre-war food, notes, plants, loot, loot bags, CAMP storage boxes, clothes, event objects, players' vending machines,
workbenches, legendary enemies, any kind of creature - and how it should
look: an outline glow (also through walls), a beam into the sky, an arrow, a flat icon or a little
3D model, a copy of the item or its name above it, or simply brighter colours. It then builds the mod (.ba2) for you and installs it.

Everything is client-side and visual only: the app writes a normal .ba2 mod and lists it in your
custom ini, like any other Fallout 76 mod.


REQUIREMENTS
- Windows 10 or 11 (64-bit).
- Fallout 76 on PC: Steam, or the Microsoft Store / PC Game Pass version (Xbox app).
  Consoles can't use mods.
- Nothing else to install.


INSTALL
1. Unzip anywhere (e.g. your Desktop or Documents) and start "ESP Maker.exe".
2. Windows may show "Windows protected your PC" (the app isn't signed with a paid certificate):
   click "More info" -> "Run anyway".
3. The first start reads the game's item list (a few seconds; again after game updates) and shows
   a short tour, then offers ready-made presets.

The app finds the game by itself. If it can't, it asks for the folder:
- Steam: ...\steamapps\common\Fallout76
- Microsoft Store / Game Pass: e.g. C:\XboxGames\Fallout 76


HOW TO USE
1. Pick a section in the bar on the far left, then a category - or search (Ctrl+K jumps to any
   category or item). Select what you want to find. "In:" next to the search box narrows a search
   to one section or category (or click the search's Category column).
2. Choose the look in the look editor on the right (the "Look" tab or Ctrl+L opens and closes
   it). Click the category for its look, an item for its own look (or click its Look cell); the
   editor follows the row you pick, and arrow keys move through the list. Click a section (or Your
   picks) to change all its categories at once: only the setting you change goes to each, e.g.
   X-ray off everywhere while every category keeps its colour. "Detach" floats it
   in its own window; drag that window to the main window's right edge to dock it again.
   Start from a preset (Glow only / Glow + beam / Glow + beam + name). The bottom row is the item
   itself (Outline / Fill / Bright glow, colour, strength, or Off / Invisible). "+ Add on top"
   stacks layers above it: Beam, Arrow, Icon (picture or 3D model), Item copy, Text - in any
   order; drag a row to move it. Click a row for its settings: colour, strength, size and
   effects - X-ray (seen through walls), Pulse, Rainbow, Spin, Bob, Light runs up (beam), and
   Hide after (it shrinks away after a while). On creatures, Spin, Bob and Hide after can't work
   (greyed out) and text faces the way the creature faces.
   "Pickup range" (on things you can pick up) puts an invisible ball around the item: point at
   it and you can take the item from up to that many metres away. Use at your own risk: it lets
   you take things from further than the game normally allows, and the game's servers see that.
   The 3D preview shows the real model the way the mod will show it: turn, zoom, walk around it
   (WASD). The icons on the right of the picture add a person, a house, a wall behind, a shed
   around it, junk or other selected items to compare; "View options" changes the camera, the
   light and shows colour-blind views.
   "Show the look" off shows the plain game model (preview only). The preview plays the
   effects too: Pulse, Rainbow, Spin, Bob, Light runs up and Hide after.
3. Close the game, click "Build & save", type a name for your mod, click Build, start the game.
   Uncheck "Install in the game" to only make the .ba2.
Changed something? Click "Build & save" again and pick the same name to replace the mod.
Ctrl+Z / Ctrl+Y undo and redo. View -> Dark mode, Compact rows.
View -> Language: the app and the item names follow your game's language (all 13 of them), or
pick one yourself; the app restarts in the new language. The translations are new and were made
with AI help - some wording may be off. Please report anything that reads wrong.
View -> Mod manager (or the Mod Manager button at the bottom of the left bar): every mod in your Data
folder - tick to turn it on or off, drag to change the load order (lower wins), see which mods
change the same files, delete a mod. Pick several (Ctrl / Shift + click) to move, turn on / off or
delete them together; right-click a mod for everything you can do with it. Your ini is backed up
before saving. "Install mod..." (or drag
a downloaded .zip / .7z / .rar / .ba2 onto the list) puts a downloaded mod into Data for you -
its .ba2 and its loose files (settings, Interface files) after a tick list; a settings file you
already have starts unticked, so yours is kept. Files for elsewhere (a .dll for the game folder)
are listed, not installed. Deleting a mod also deletes the loose files it brought along.
Vortex users: Vortex removes mods copied in by hand from the game's mod list when it deploys, so
"Build & save" and "Install mod..." hand your mod to Vortex instead (confirm the install in
Vortex). "Hand to Vortex" in the Mod manager does the same for a mod already in Data.
Uninstalled Vortex? Its mods stay in the game as links into the folder Vortex leaves behind. The
Mod manager says so above the list: "Make them normal files" copies the real files into Data.
Mod updates: the Mod manager's Version column shows when a mod has a newer version on Nexus (with
the online check allowed, or press "Check for updates"). No Nexus account is needed. Mods installed
from a Nexus download or by Vortex are linked to Nexus by themselves; "Link to Nexus..." links any
other. "Nexus page" opens the mod's Files tab - download the update there, then drag it onto the
list: a newer version replaces the old one and keeps its place. A red badge on the Mods button
counts the mods with an update. xScal: Install mod... puts xScal next to the game and its
plugins in Data\XSCAL\Plugins; they are listed at the end with their versions and Nexus updates.
Map (left bar, View -> Map, Ctrl+M): where the things you picked are found, on the game's Pip-Boy
map. Wheel zooms, drag moves, point at a mark to see what it is. Square = inside a building (marked
at its entrance), diamond = only during an event, ring = a random spawn (something else often
spawns there; untick "Random spawns" to show only the sure spots). Place names are only on this
screen, not on the game map. Tick what to show; "Show" picks a category to add items you
didn't pick. Build & save can mark the same on your in-game Pip-Boy map, with a
legend; turn its "ESP mod" switch off to install only the map. With UniMap (Multi Map Extender)
installed, the map is a page in an "ESP Maker" map book instead of replacing the game's map (Home
/ End switch books in the Pip-Boy). "Build map..." builds only the map, under its own name. In the
look editor, the small card in the corner swaps the 3D view and the item's map; "+ Add to map" puts it on your
map, and "On your map" picks its dot colour and icon.
Raid helpers (left bar, above Map): help for the Gleaming Depths raid, each one a switch. Objectives:
the Guardian (EN06)'s shield generator can be hit above its head from the front, fuel canisters are
picked up from 30 m (a ring on the ground shows how far), the 3 shield generators can be hit from
the main room. Dangers: Ultragenetic Stalkers and the drill attackers' weapons (Missile Launchers,
Mole Miner Gauntlets - yours too) glow red. "Show the hit areas in game" draws the bigger hit areas
faint blue. They go into your mod with the next Build & save.
File -> Settings (Ctrl+,): dark mode, language, output folder, online checks and more.
Edit -> "Colour by priority..." colours your picks by how much they matter (white rare, gold worth
a detour, green useful, red junk).

Edit -> "Add presets...": Enemies, Legendary enemies, Bobbleheads, Magazines, Plans, XP buffs,
Player vendors and Bright plants in one click.
Several mods: each name you build under is its own .ba2 - e.g. one for enemies, one for
collectibles - and they work side by side. The bottom of the window lists your mods in the game.
"Import .ba2..." opens a mod so you can change it, yours or someone else's. With something already
selected it asks whether to replace that or add to it (that is how you merge mods into one).
Other people's mods: models that aren't in ESP Maker's lists can't be included (the log lists them).
Turn the original mod off in your mod manager once yours is built.


UPDATE TO A NEW VERSION
Close the app, replace "ESP Maker.exe" with the new one and start it - your setups live in
%AppData%\ESP Maker and stay. To get the fixes into a mod, import it ("Import .ba2...") and click
"Build & save" under the same name. See CHANGELOG.txt for what changed.


UNINSTALL
File -> "Uninstall from the game..." lets you pick which mods to remove, with their ini entries.
Then delete the app folder, and %AppData%\ESP Maker if you don't want to keep your setups.


GOOD TO KNOW
- Changes show after a game restart (the game reads mods only when it starts).
- The game highlights 3D models, not items: things that share a model light up together (hover an
  item to see what shares it). Magazines share a few covers; plans share two models.
- Only things lying in the world can glow - loot inside containers and bodies can't.
- CAMP storage boxes and loot bag skins light up for every player, not only yours. "Clothes lying
  around" glow only on the ground; "All outfits (worn - wearers glow)" lights up whoever wears
  them, you too. Invisible on a worn outfit hides it on everyone wearing it.
- Foliage (hide it) makes grass, bushes and trees invisible - easier to spot things on the ground.
- Enemies that turn invisible (cloaking) can't be highlighted while cloaked.
- Plants lose their beam once harvested, but keep their pickup range - it can get in the way of
  using things right next to them.
- Online checks: only if you allow it (asked once, File -> Settings to change). At start the app
  downloads one small text file from GitHub (github.com/urbanas/F76-ESP-Maker) with updates to its
  item lists (new events, fixed items), and asks Nexus Mods (api.nexusmods.com) for the newest
  versions of your mods that come from Nexus, sending only their Nexus mod numbers. Nothing else
  is sent. New item list updates apply after a restart.
- Bright colours changes the game's material, not the item: everything using that material brightens.
- NPC vendors can't be highlighted: they share their models with ordinary robots and players' clothes.
- If you also use other ESP mods: when two mods change the same model, the one listed later in the
  ini wins. ESP Maker lists its mods last.
- Your settings and setups: %AppData%\ESP Maker. The game's ini: Documents\My Games\Fallout 76\
  (Fallout76Custom.ini on Steam, Project76Custom.ini on the Microsoft Store / Game Pass version).
  The first change makes a backup next to it (.before-espmaker).


PROBLEMS?
If something goes wrong, the app writes %AppData%\ESP Maker\error.log - please attach it to your
bug report, together with what you did. "Show log" (bottom right) shows what the last build did.
