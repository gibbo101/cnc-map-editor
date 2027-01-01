# C&C Remastered Map Editor

A map editor for Command & Conquer Remastered (Red Alert and Tiberian Dawn), for Linux and Windows, that
understands mods: vanilla, Tiberian Factions, or any mod that ships an editor manifest.

## Download

| System | Download |
|---|---|
| Windows 10 or later, 64-bit | [cnc-map-editor-windows-x64.zip](https://github.com/gibbo101/cnc-map-editor/releases/latest/download/cnc-map-editor-windows-x64.zip) |
| Linux, 64-bit | [cnc-map-editor-linux-x64.tar.gz](https://github.com/gibbo101/cnc-map-editor/releases/latest/download/cnc-map-editor-linux-x64.tar.gz) |

Unpack it anywhere and run `cncmap-editor`. You need the Command & Conquer Remastered Collection from Steam and
nothing else. The [manual](https://gibbo101.github.io/cnc-map-editor-manual/) shows how to make a map, and the
[releases page](https://github.com/gibbo101/cnc-map-editor/releases) lists what changed. The editor says when a newer version is out;
to update, delete its folder and unpack the new download. Your maps are safe unless you saved them inside that folder.

## Where it comes from

The core (file formats, codecs, map model, renderer) is derived from Nyerguds' Mobius Map
Editor, itself derived from EA's released editor source. Licence: GPL v3 with EA's Section 7
additional terms — see `LICENSE.txt`. The WinForms shell is replaced, not ported.

See `PLAN.md` for the decision record and `CLAUDE.md` for working conventions.

Verified against the original editor: the map-layer render matches pixel for pixel (bounded
only by blend rounding under partially transparent sprites), and saving reproduces the original
editor's output byte for byte on all 31 Tiberian Factions maps and all 230 official RA maps.

## Headless CLI

```bash
export PATH="$HOME/.dotnet:$PATH"
dotnet run --project MobiusCli -- info <map> [--mod <dir>]...        # describe a map (game, theater, bounds, counts, unknown entries)
dotnet run --project MobiusCli -- validate <map>                      # exit 0 when nothing would be lost (legacy conversions are notes)
dotnet run --project MobiusCli -- render <map> out.png --scale 0.25 --bounds-only
dotnet run --project MobiusCli -- save <map> <out>                    # never overwrites the input
dotnet run --project MobiusCli -- edit <map> --out <path> <operation>...  # place and remove tiles, overlays, objects and waypoints; see below
dotnet run --project MobiusCli -- expand-mission <map> <spec.json> --out <path>   # scaffold triggers/teamtypes from a pattern spec
dotnet run --project MobiusCli -- convert-td <map> --out <path> [--side GDI|Nod] [--at <x>,<y>] --mod <dir>   # a Tiberian Dawn map as a Red Alert one, in a mod's TD theatres and types
dotnet run --project MobiusCli -- stitch <map> <map to add> --out <path> [--at <x>,<y>] --mod <dir>   # experimental: another map of the same theatre put into a map
dotnet run --project MobiusCli -- mods                                # installed mods (Mods root + Workshop cache)
```

`--game <dir>` overrides Steam autodetection; `--game-type TD` for Tiberian Dawn (INI + BIN), in the window too;
`--mod <dir>` may repeat and is applied in order, last wins, like the game.

`edit` applies its operations in the order given and writes the result to `--out`, never over the
input. If any operation can't be done (an unknown name, a held cell, a cell outside the map), or the
result breaks the game's rules for a map, it says why and writes nothing.

| Operation | What it does |
|---|---|
| `--place <tile>@<x>,<y>`, `--erase <x>,<y>` | place a template, clear one cell |
| `--place-overlay <name>@<x>,<y>`, `--erase-overlay <x>,<y>` | walls, resources and other overlay |
| `--place-building <type>@<x>,<y>[:<properties>]`, `--erase-building <x>,<y>` | buildings |
| `--place-unit <type>@<x>,<y>[:<properties>]`, `--erase-unit <x>,<y>` | vehicles and ships |
| `--place-infantry <type>@<x>,<y>[:<properties>]`, `--erase-infantry <x>,<y>[:pos=<n>]` | one infantryman; erasing without `pos` clears the cell's infantry |
| `--place-terrain <type>@<x>,<y>[:<properties>]`, `--erase-terrain <x>,<y>` | trees and rocks |
| `--set-waypoint <n>@<x>,<y>`, `--clear-waypoint <n>` | `<n>` is the number in the map file, or `Home`, `Reinf`, `Special` (RA), `Flare` (TD) |

Properties are `<name>=<value>`, separated by commas:

| Property | For | Value | When not given |
|---|---|---|---|
| `house` | buildings, units, infantry | a house name, such as `USSR` | the map's first house (Spain in RA, GoodGuy in TD) |
| `strength` | buildings, units, infantry | 1 to 256 | 256 (full) |
| `facing` | units, infantry, buildings with a turret | 0 (north), 32, 64 (east)... in steps of 32 (16 for a building), or a name such as `SouthWest` | north |
| `order` | units, infantry | an order such as `Hunt` or `"Area Guard"` | the type's own (`Guard`, `Harvest`...) |
| `trigger` | buildings, units, infantry; terrain in TD | a trigger in the map that fits the object | none |
| `pos` | infantry | 0 to 4, or `Center`, `TopLeft`, `TopRight`, `BottomLeft`, `BottomRight` | the first free one |
| `base` | buildings | place in the AI's rebuild order, from 0; later ones move down | not in the rebuild base |
| `prebuilt` | buildings with a `base` | `no` for one that isn't there at the start; it takes no other property | `yes` |
| `sellable`, `rebuild` | buildings, RA only | `yes` or `no` | `no` |

```bash
cncmap edit in.ini --out out.ini \
  --place-building TSLA@40,48:house=USSR,base=0,sellable=yes \
  --place-unit 2TNK@40,50:house=USSR,facing=64,order=Hunt \
  --place-infantry E1@42,50:house=USSR,pos=TopLeft --set-waypoint 20@45,45
```

Aircraft can't be placed: the game doesn't support them on a map. An object may stand on a building,
as some of the game's own maps have it; `edit` allows it and prints a warning.

`expand-mission` reads a JSON spec (Newtonsoft, `//` comments allowed) holding a flat list of
patterns:
- `win` and `lose`, when a house is destroyed;
- `reinforce`, a team that arrives after a time, optionally along a `route` of waypoints and then
  attacking a `target`;
- `attack-wave`, a team sent every so often;
- `arrive`, a `zone` that wins for `house` when `by` enters it;
- `ambush`, a team that arrives, follows an optional `route` and attacks when `by` enters a `zone`;
- `team-lost`, `house` loses when `all` (the default) or `any` of a team's units are destroyed;
- `capture`, one trigger on the `building` at map cell `[x, y]`: `house` wins by capturing it and
  loses if it is destroyed;
- `raw`, an escape hatch of literal `[Trigs]`/`[TeamTypes]` rows in the game's own encoding.

A zone is `[x, y, width, height]` in map cells, laid as cell triggers. Times are the game's TIME
units (tenths of a minute). An escorted convoy:

```json
{ "patterns": [
  { "pattern": "reinforce", "name": "conv", "house": "Neutral", "units": ["TRUK:3"], "at": 0, "route": [1, 2, 3], "after": 3 },
  { "pattern": "team-lost", "name": "lost", "team": "conv", "house": "Spain" },
  { "pattern": "ambush", "name": "amb1", "house": "BadGuy", "by": "Neutral", "units": ["TDE1:4"], "at": 10, "zone": [29, 8, 1, 25] },
  { "pattern": "arrive", "name": "arrv", "house": "Spain", "by": "Neutral", "zone": [60, 20, 3, 3] } ] }
```

Expansion is all-or-nothing scaffolding: tweak the result in the editor afterwards. Red Alert only.

## GUI

```bash
dotnet run --project MobiusEditor.App -- [map] [--game <dir>] [--mod <dir>]...
```

Started without options, it asks for the game folder and the mods and keeps the answer; "Game and
mods…" changes it. Options are used as given and not kept.

Opening a Tiberian Dawn map while editing Red Alert offers to convert it, teams and triggers included. Settings… has a tab for
co-op missions and one for rules only the map uses: see [Making a co-op mission](docs/co-op-missions.md).
"Add map…" (experimental) puts another map of the same theatre, Red Alert's or Tiberian Dawn's, into the open one.
Save (Ctrl+S) writes over the open map; the first save of a session keeps the old file as `.bak`.

Tool tabs (Tiles / Terrain / Overlay / Buildings / Units / Infantry / Smudge / Cell trig. /
Waypoints) with one brush active at a time — left-click paints, the Eraser removes the top
thing under the pointer whichever tab is open, and right-click puts the brush away. Objects place with the toolbar's House. A left click with **no** brush
selects the object under the cell for the properties panel (type, house, strength, direction, order,
trigger, and the building base/prebuilt/sellable/rebuild extras, with the original editor's
eligibility rules); holding that click and releasing elsewhere moves the object, and Delete removes it. Triggers…
and Teams… open the scripting dialogs — working-copy editing, committed on OK as a single
undo step, with a trigger filter box and an in-dialog Check run.

## Steam Deck

`./deploy-deck.sh [--smoke]` publishes self-contained linux-x64 builds (no .NET needed on the
Deck) and deploys them over Tailscale. On the Deck, desktop mode:
`~/cnc-map-editor/run-editor.sh` — the game install is autodetected and a deployed Tiberian
Factions mod is loaded automatically (`--no-mod` opts out).

## Release packages

`./package-release.sh` builds the Windows zip and the Linux tar.gz into `publish/release/`, both
self-contained and both from the version in `Directory.Build.props`. It uploads nothing: publish them as a
GitHub release tagged `v<version>`, with these file names, because the download links above
and the editor's own update check use them.
