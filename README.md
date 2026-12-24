# ESP Maker

Make your own ESP mod for **Fallout 76** without editing any files.

<img src="docs/screenshot.png" alt="ESP Maker window" width="800">

Choose what you want to spot: bobbleheads, magazines, plans, XP food, pre-war food, notes, plants (common plants, and the nuked flora for Stable Flux; search finds plants by what they give, e.g. Kaleidopore Flower), loot, loot bags, CAMP storage boxes, clothes, every outfit and armor piece (on the ground or worn), event objects, player vending machines, workbenches, legendary enemies or any kind of creature. Then choose how it looks:

- an outline or full glow, moving scanlines, or just brighter colours - optionally seen through walls (X-ray). On plants the outline follows the leaves' own edges
- a sonar ping: a ring in the glow colour runs out over the ground from the item every few seconds and shows through walls
- or Invisible: the item disappears and only what you add shows (it also hides foliage and worn outfits)

Above the item you stack layers in any order: a beam into the sky, an arrow, a flat icon or a small 3D model, a copy of the item itself, and a floating name label. Each layer has its own colour, strength and size, and effects: X-ray, rainbow colours, pulse, spin, bob, light running up the beam, and a timer that hides it after a set time.

A look can be set for one item, one part of it, a category, or a whole section or all your picks at once: there only the setting you change goes to each category (turn X-ray off everywhere and every category keeps its own colour).

The app speaks all 13 of the game's languages (**View → Language**). Item, enemy and category names come from your game's own text. The window text was translated with AI help, so some wording may be off; corrections are welcome.

**Pip-Boy map:** the **Map** button shows where the things you picked are found, on the game's own Pip-Boy map: zoom, drag, point at a mark to see what it is (squares are inside buildings, diamonds only during events, rings are random spawns - untick **Random spawns** to show only the sure spots). Pins carry their category's icon, and each item can have its own dot colour and icon. **Build & save** can mark the same spots on your in-game Pip-Boy map, with a legend (turn its **ESP mod** switch off to install only the map). With [UniMap](https://www.nexusmods.com/fallout76/mods/1534) installed, the map becomes a page in an "ESP Maker" map book instead of replacing the game's map. **Build map...** builds only the map, under its own name. In the look editor, the small card in the corner swaps the 3D view and the item's map, with **Random spawns** and **+ Add to map** on it.

**Raid helpers:** for the Gleaming Depths raid, the **Raid helpers** button opens a window of switches: the Guardian (EN06)'s shield generator and the 3 stage 3 shield generators get bigger hit areas, fuel canisters are picked up from 30 m (with a ring on the ground), and the Ultragenetic Stalkers and the drill attackers' weapons glow red (Stalkers through walls).

The 3D preview shows robots whole, standing in their idle pose, with every part in its own look. Parts that robots share are linked: colour one and it changes on every robot that uses it.

**Pickup range** (on things you can pick up) puts an invisible ball (up to 30 m) or a flat mat on the ground (up to 100 m) around the item, so you can take it from further away. It is off unless you turn it on, and you can show the zone in game to see how far it reaches. Use it at your own risk: it lets you take things from further away than the game normally allows, and the game's servers can see that.

ESP Maker builds the mod (`.ba2`) and installs it for you. It only changes files on your own PC. The result is a normal `.ba2` mod listed in your custom ini, like any other Fallout 76 mod.

**Online checks (only if you allow it):** the app asks once whether it may go online at start. It downloads [rules/rules.json](rules/rules.json) from this repository: that file lists which models belong to which enemy, event and item, so updates (new events, fixed items) arrive without a new version. It also asks Nexus Mods for the newest versions of your mods that come from Nexus, sending only their Nexus mod numbers. Nothing else is sent. You can change this in **File → Settings**.

## Download

Get the ready-to-run app from the [Releases](../../releases) page or from Nexus Mods. You don't need to build it yourself.

**Requirements:** Windows 10 or 11 (64-bit) and Fallout 76 on PC (Steam, or the Microsoft Store / PC Game Pass version). Mods don't work on consoles.

## How to use

1. Unzip anywhere and start `ESP Maker.exe`. If Windows shows "Windows protected your PC", click **More info → Run anyway** (the app isn't signed with a paid certificate).
2. Pick a section in the bar on the far left, then a category, or search (Ctrl+K jumps anywhere; **In:** next to the search box narrows it to one section or category). Select what you want to find.
3. Click the category (or an item) to choose its look in the look editor docked on the right (**Ctrl+L** opens and closes it, **Detach** floats it in its own window): start from a preset, then **+ Add on top** to stack layers above the item. The 3D preview beside it shows the real game model the way the mod will show it: turn it, zoom, walk around it, and add a person, a house, a wall or a shed to test it.
4. Close the game, click **Build & save**, name your mod, click **Build**, then start the game.

**Edit → Add presets...** adds common setups in one click: enemies, legendary enemies, bobbleheads, magazines, plans, XP buffs, player vendors and more. **Import .ba2...** opens an existing mod (yours or someone else's) so you can change it or merge it with another. **View → Mod manager** (or the **Mod Manager** button) turns any of your mods on or off, changes the load order and shows which mods change the same files. **Install mod...** (or drag a downloaded .zip / .7z / .rar / .ba2 onto the list) puts a downloaded mod into Data for you - its .ba2 and its loose files (settings, Interface files; a settings file you already have is kept), and lists what has to go elsewhere (a .dll for the game folder). Deleting a mod deletes its loose files too. If **Vortex** manages your mods, Build & save and Install mod... hand the mod to Vortex instead, so Vortex keeps it in the game's mod list (its deploys drop mods copied in by hand). The mod manager also shows when a mod has an **update on Nexus** (no Nexus account needed): mods installed from a Nexus download or by Vortex are linked by themselves, **Link to Nexus...** links any other, and **Nexus page** opens the mod's Files tab. Drag the download onto the list and the newer version replaces the old one in place; a red badge on the **Mods** button counts the updates. **xScal** and its plugins install the same way and are listed with their versions. Pick several mods (Ctrl / Shift + click) to move, turn on / off or delete them together, or right-click a mod for everything you can do with it.

The full guide, with limits and tips, is in [release-files/README.txt](release-files/README.txt). The version history is in [release-files/CHANGELOG.txt](release-files/CHANGELOG.txt).

## Good to know

- Changes show after you restart the game.
- The game highlights 3D models, not items, so things that share a model light up together.
- Only things lying in the world can glow. Loot inside containers and bodies can't.
- Your settings and setups are kept in `%AppData%\ESP Maker`.

## Building from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows.

Dev build (includes the test command-line modes):

```
dotnet build src -c Release
```

Release build (one self-contained exe, without the dev tools):

```
dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DevTools=false
```

The app is written in C# with WinForms. It reads the game's own `.ba2` archives and patches the `.nif` models and materials itself. It needs no other tools.

## Bug reports

If something goes wrong, the app writes `%AppData%\ESP Maker\error.log`. Please open an issue, attach that file, and describe what you did.

## License

[MIT](LICENSE). You can use, change and share the code freely; just keep the copyright notice.
