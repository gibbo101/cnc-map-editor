# `mapeditor.json` — the per-mod editor type manifest (format 1)

A mod that adds entity types ships a `mapeditor.json` beside its `ccmod.json`. The editor
reads it per active mod (`--mod <dir>`, or discovery via `cncmap mods`) and constructs the
mod's building / unit / infantry / terrain-template / overlay types at runtime — nothing mod-specific
is compiled into the editor. Tiberian Factions generates its manifest with the mod repo's
`scripts/editor_manifest.py`; that script's embedded tables and derivations are the source
of truth for TF's data, this document is the source of truth for the format.

Parsing never throws and never half-applies: a file with an unsupported `format` is skipped
whole, a malformed entry or unknown flag/kind/z-order name skips just that entry, and every
skip surfaces as a load warning (`cncmap validate`, `EditorSession.ManifestLoadWarnings`).

## Top level

```json
{ "format": 1, "game_type": "RA",
  "buildings": [ ... ], "units": [ ... ], "infantry": [ ... ], "templates": [ ... ],
  "overlays": [ ... ], "terrain": [ ... ], "resources": [ ... ], "theaters": [ ... ], "houses": [ ... ], "quarries": [ ... ], "house_switches": [ ... ],
  "map": { "grid": 256, "ini_format": 4 } }
```

- `format` — integer, must be `1`. Anything else skips the file (with a warning).
- `game_type` — `"RA"` or `"TD"`; a manifest for the other game is ignored by the session.
- Every section is optional and defaults to empty.

## `map`

Optional. `{ "grid": 256, "ini_format": 4 }` declares that the mod's DLL reads Red Alert maps on
the 256-wide grid (`NewINIFormat=4`, cells `y*256+x`). It is the only supported value; any other
is ignored with a warning. With it loaded, the editor makes new maps past 126 cells a side
(`cncmap new --grid 256`, the New dialog's larger sizes) and saves them as format 4, and
`cncmap info` lists the mod under `requires mods`. Format-4 maps open whether or not a mod
declares the grid, but without one `validate` reports them as a problem: the stock game can't
load them. Maps that fit the 128 grid stay format 3. Per-cell art picks number cells on the 256
grid on every map.

## `theaters`

```json
"theaters": [ { "slot": 3, "name": "Desert" }, { "slot": 4, "name": "TDTemperate" }, { "slot": 5, "name": "Winter" } ]
```

Red Alert theatres the mod's DLL adds. `name` is what a map's `Theater=` key matches, without
regard to case; `slot` is the theatre's number, 3 or above (0 to 2 are the game's own). The
tileset that draws a slot comes from the mod's own launcher data, as it does in the game: the
slot's `<Tileset>` in `CNCRATheaterTilesets` in `Data/XML/GameConstants_Mod.xml`. A slot that
file leaves empty, or a mod without the file, drops the entry with a warning. A mod theatre
replaces a built-in one with the same name or slot, and borrows Red Alert temperate's classic
files. Templates on it save their ids straight into `[MapPack]`.

`overlay_art` is optional: `{ "tib01": { "art": "ti", "variants": 12 } }` draws that overlay on
the theatre from the tiles `ti1` to `ti12`, as a DLL does that sends the launcher other art
there. A cell takes tile `art` + (1 + ((cell * 2654435761) >> 20) % `variants`), in unsigned
32-bit arithmetic with `cell = y * grid width + x`, at its density frame. The grid width is
the DLL's: 256 when a loaded manifest's `map` declares that grid, whatever the map's own size. Maps still store the
overlay under its own name.

## `houses`

```json
"houses": [ { "name": "BadGuy", "display_name": "Nod", "unit_color": "BAD_UNIT", "building_color": "BAD_STRUCTURE" },
            { "name": "USSR", "unit_color": "TF_USSR", "building_color": "TF_USSR", "file_prefix": "TF", "solo_only": true },
            { "name": "Germany", "display_name": "TS GDI" } ]
```

Red Alert houses the mod names or its DLL repaints. `name` is the house as maps write it. Give a
`display_name`, a colour, or both.

`display_name` is what authors call the house. The editor's house lists, trigger arguments and
trigger summaries then show it with the internal name, as `Nod (BadGuy)`; a house without one shows
as `Spain`. It is only a label: it applies to every map, whatever `file_prefix` and `solo_only`
say, and maps, `cncmap edit` and mission files keep the internal name.

`unit_color` paints units, infantry and aircraft, and `building_color` paints buildings. Each is a
team colour name from the mod's `Data/XML/CNCRATEAMCOLORS.XML`. A missing `building_color` follows
`unit_color`. A name the colour file doesn't define leaves that part of the house in its stock
colour. With `file_prefix` the colours apply only to maps whose file name starts with it, ignoring
case, as a DLL that repaints by mission does. A new map counts as unnamed until it is saved. With
`"solo_only": true` they apply only to single-player maps (`SoloMission`), and follow that flag as
it changes.

The first entry for a house wins whole, across all loaded mods: a later one adds neither a name nor
colours, so put both in one entry.

## `quarries`

```json
"quarries": [ { "id": 12, "name": "Civilians" } ]
```

Red Alert targets the mod's DLL adds to the "Attack a Type" team order and the "Preferred
target" trigger action. `id` is the number maps write, from 12 to 255 (0 to 11 are the game's
own), and `name` is the label the editor shows. The first mod to use an id wins. A map using an
id nobody declares keeps it, but the editor shows only the number.

## `house_switches`

```json
"house_switches": [ { "key": "HarvestBoost", "label": "Harvests pay far more", "tip": "Only while the computer plays this house." } ]
```

Yes or no settings the mod's DLL reads from a house's own section of a Red Alert map. The editor shows
each as a tick box under Settings… > Houses, with `label` beside it and `tip` (optional) when the mouse
rests on it. Ticked, it writes `key=yes` in the section of that house; otherwise the key isn't there. The
boxes are greyed out for `Multi1` to `Multi8`, the houses of human players. `key` is made of letters,
digits and `_`, and can't be one of a house's own settings. The first mod to use a key wins. Editors
before 0.10.3 ignore this part, and every editor keeps the keys a map already has.

## Merge semantics

Types merge after the vanilla tables: vanilla declaration order first, then manifest entries
by (mod load order, id) — units grouped vehicle / aircraft / vessel. On an id or
case-insensitive name collision the first-loaded type wins and the dropped entry leaves a
warning; vanilla always beats a manifest, an earlier mod beats a later one. The editor's
`Globals` filters apply to manifest types exactly as to vanilla ones (wall buildings,
disabled air units).

## `resources`

Harvestable resource flavors the mod supports beyond the game's ore/gems. The editor parses
and validates them; nothing reads them while the random map generator is out of the editor:

```json
{ "flavor": "tiberium", "overlays": ["tib01"], "spawner_building": "tdblossom" }
```

- `flavor` — the flavor name the generator looks up (`"tiberium"` today).
- `overlays` — resource overlay names, tried in order until one has art in the theater.
- `spawner_building` / `spawner_terrain` — optional living seed the generator plants at a
  field's center (Tiberian Factions: the blossom tree building; ore fields get the ore
  mine terrain automatically).

## `buildings`

```json
{ "id": 91, "name": "tdsilo", "text_id": "TEXT_STRUCTURE_TITLE_GDI_SILO",
  "power_production": 0, "power_usage": 10, "storage": 1500, "capturable": true,
  "width": 2, "height": 1, "occupy_mask": "10", "owner": "GoodGuy",
  "factory_overlay": null, "frame_offset": 0, "graphics_source": null,
  "z_order": "default", "flags": ["Bib"] }
```

- `id` — the engine's `StructType` enum ordinal. `name` — IniName (lowercase). `text_id` —
  localisation key. `owner` — house name (`GoodGuy`, `BadGuy`, `Neutral`, ...).
- `display_name` — literal English label for a type with no game-text entry (buildings,
  units and infantry). Overrides `text_id` when both are set; each entry needs at least one
  of the two.
- `width`/`height` — footprint in cells; `occupy_mask` — rows separated by spaces, `'0'` a
  free cell, anything else occupied; `null`/omitted = fully occupied.
- `graphics_source` — art name when it differs from `name` (null falls back to `name`);
  `factory_overlay` — overlay art for factories; `frame_offset` — first art frame.
- `z_order` — `"default"`, `"paved"` or `"flat"`.
- `flags` — array of `BuildingTypeFlag` member names: `Factory`, `Bib`, `Fake`, `Turret`,
  `SingleFrame`, `NoRemap`, `GapGenerator`, `TheaterDependent`, `Wall`, `NoRules`.
- Defaults when omitted: powers/storage/frame_offset `0`, `capturable` false, masks and
  string fields `null`, `flags` empty.

## `units`

```json
{ "id": 24, "kind": "vehicle", "name": "tdmtnk", "text_id": "TEXT_UNIT_TITLE_GDI_MED_TANK",
  "owner": "GoodGuy", "body_frames": ["Frames32Full"], "turret_frames": ["Frames32Full"],
  "turret": null, "turret2": null, "turret_offset": 0, "turret_y": 0,
  "flags": ["Armed", "Turret"] }
```

- `kind` — `"vehicle"`, `"aircraft"` or `"vessel"`; picks the concrete engine type. Unit ids
  are **per-kind namespaces** (separate engine enums), so an aircraft and a vessel may share
  an id.
- `body_frames` / `turret_frames` — arrays of `FrameUsage` member names, OR-combined:
  `Frames32Full`, `Frames16Simple`, `Frames16Symmetrical`, `Frames08Cardinal`,
  `Frames01Single`, `DamageStates`, `HasUnloadFrames`, `Rotor`, `OnFlatBed`.
  `body_frames` is required; `turret_frames` defaults to none.
- `turret` / `turret2` — separate turret art names (only honoured with the `Turret` /
  `DoubleTurret` flags, matching the engine); `turret_offset` / `turret_y` — turret draw
  offsets.
- `walk_frames` — walker gait stride (0/omitted = plain layout): the body tileset is laid
  out as one block of `walk_frames` frames per facing (facing count from `body_frames`),
  the standing shape is the first frame of a facing's block, and a shared-image turret
  block starts right after the whole body run.
- `flags` — array of `UnitTypeFlag` member names: `FixedWing`, `Turret`, `DoubleTurret`,
  `Armed`, `Harvester`, `NoRemap`, `BuildingRemap`, `ExpansionOnly`, `GapGenerator`,
  `Jammer`, `NoRules`.

## `infantry`

```json
{ "id": 26, "name": "tde1", "text_id": "TEXT_UNIT_TITLE_GDI_MINIGUNNER",
  "owner": "GoodGuy", "flags": ["Armed"] }
```

Same `flags` alphabet as units. Reserved for a future format (documented, not parsed in
format 1): `remap_table`, `no_image_rule`.

## `templates`

```json
{ "id": 401, "name": "tdsh1", "width": 3, "height": 3, "lands": "BBB BBB WWW", "mask": null }
```

- `id` — the engine `TemplateType` id (TF's TD range starts at 401). `width`/`height` — icons.
- `lands` — one character per icon, rows separated by spaces: `C` clear, `B` beach, `I`
  rock, `R` road, `W` water, `V` river, `H` rough; `X` (filler) and any unknown character
  read as clear, characters beyond `width*height` are ignored — the editor's historical
  parse, which the TF generator relies on for a few damaged source strings.
- `mask` — icon usage, `'0'` removes an icon, rows separated by spaces; `null` = all icons.
- `art` — optional: the template's tile name on the mod's own theatres, when it differs from
  `name` (a TD template the DLL sends as TD's own name: `tdsh17` draws as `sh17`). The game's
  theatres keep to `name`. When a manifest gives any template `art`, its theatres offer only the
  manifest's templates and clear ground, as such a DLL draws nothing else there.
- **No theatre data**: availability is resolved at runtime from the tileset XML
  (`TemplateType.Init`), so a template exists exactly where the mod ships art for it.

## `overlays`

```json
{ "id": 28, "name": "tibts", "display_name": "TS Tiberium", "graphics_source": "tibts", "flags": ["Tiberium"] }
```

- `id` — the engine `OverlayType` id, the byte the map's `[OverlayPack]` stores; 0 to 127
  (the pack's byte is signed, negative is empty). `name` — the INI name, lower case.
- `text_id` or `display_name` — as for buildings. `graphics_source` — the art name when it
  differs from `name`.
- `flags` — `OverlayTypeFlag` names: `Wall` (wall connection icons), `Tiberium` (a resource
  of its own: density icons, never folded into ore), `TiberiumOrGold` / `Gems` (ore-like or
  gem-like: random variant and density within the mod's own types), `Solid`, `Pavement`,
  `Concrete`, `WoodCrate`, `SteelCrate`, `Unplaceable`.
- `canvas` — optional, the HD pixel size the game draws the sprite at, centred on its cell (TF's
  TS Tiberium: 320, i.e. 2.5 cells, as its DLL reports the overlay 60 classic px wide). Without
  it the sprite is fitted into its one cell, as Mobius draws every overlay.
- `layouts` — optional, for resources: the art holds that many sets of 12 density stages, and a
  cell's frame is `stage + 12 * layout`, `layout = ((cell * 2654435761) >> 16) % layouts` in
  unsigned 32-bit arithmetic, `cell = y * grid width + x` on the DLL's grid, as for a theatre's
  `overlay_art`. Without it the frame is the stage.
- A save writes a mod overlay's own id. Stock ore and gems are folded into one id each for
  compression, as Mobius does; a mod's never are.
- An overlay id in a map that no loaded manifest declares is kept as an unknown entry and
  written back on save (`validate` reports it as a problem).

## `terrain`

```json
{ "id": 37, "name": "t18", "text_id": "TEXT_PROP_TITLE_TREE", "width": 3, "height": 2,
  "occupy_mask": "000 010", "center": [33, 40], "theaters": ["Desert"] }
```

- `id` — the engine `TerrainType` number. Maps store terrain by name, so the id only orders the
  type and catches collisions. `name` — the INI name, lower case.
- `text_id` or `display_name` — as for overlays.
- `width`, `height` — in cells. `occupy_mask` — the cells it blocks, rows separated by spaces,
  `0` free; null blocks them all.
- `center` — optional, the DLL's centre base offset in classic pixels (`XYP_COORD`), which
  orders the object among others. Without it the editor takes the middle of the occupied cells.
- `graphics_source` — the tile name when it differs from `name`.
- `theaters` — optional, the theatre names (as maps write `Theater=`) the DLL loads it on.
  Elsewhere the editor doesn't offer it. Without it, any theatre whose tileset has its art.

Its art is the tile of that name in the theatre's tileset, as for the game's own terrain.

Reserved for a future format: unit `graphics_source`.
