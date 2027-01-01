# A native Linux RA map editor, with an agent-drivable core

Decision record and plan, 2026-08-23. Written at the end of a session that set out to edit the
official RA skirmish maps and instead spent most of its time fighting the mono runtime.

**Status (end of 2026-08-30): spike passed, headless surface real.** `MobiusCore` builds and
renders on net8/Linux; `cncmap` (info / validate / render / save / mods) drives it for RA and
TD; saves are byte-identical to the mono editor on every map tried; unknown entities survive
load/save; installed mods are discovered from the Mods root and the Workshop cache. Next:
the per-mod editor manifest and map/profile binding (names are provisional — Luke to confirm),
then the Avalonia shell with triggers designed in. Repo: `cnc-map-editor/` (this file); the
mono fork `../mobius-editor/` is the reference and oracle.

---

## The decision

Build a **new Linux-native editor that reuses the Windows editor's core**, rather than continuing
to patch mono quirks in the WinForms fork.

Luke's framing, in his words: *"we build a new linux version based on the windows one"*, for
*"greater flexibility"* and a *"new gui, friendlier to use"*, and one that also gives Claude
programmatic access so it can help author campaign missions.

### Why, in one paragraph

The valuable part of the Mobius editor is not its UI. It is the reverse-engineered knowledge:
the LCW codec, the MIX and MEG readers, tileset XML resolution, template and occupancy models,
placement rules, house and team colours. Plus our own layer on top: `TemplateTypesTF`,
`BuildingTypesTF`, the corrected `OverlayTypes`, and the `[TFTDTiles]` round-trip. **All of that
already compiles on net8** (measured 2026-07-16: only ~10 peripheral files excluded, 140 errors,
all of them UI or Steam leakage, and zero in the file-format or map-logic code). The part that is
Windows-locked is the UI shell, which is also the part that keeps breaking on us. Rewrite what is
broken, keep what works.

### The evidence that patching mono is a treadmill

One short session on 2026-08-23 hit three more quirks, all fixed, all the same class:

- `EnhNumericUpDown.CurrentInternalValue` reflected `currentValue`, a .NET Framework field name.
  Mono calls it `dvalue` and has no `currentValueChanged` at all, so the first click on any
  spinner threw. This also killed the PageUp/PageDown brush-size keys.
- Seven unguarded `ToolTip.SetTool` reflection sites. That method does not exist under mono
  either, so each was a crash waiting on a tooltip.
- Tool dialogs that construct at sane on-screen geometry but never map (`IsUnMapped`). Still
  open, see the handover.

That is on top of the July batch (0-dpi bitmap crash, shlwapi natural-sort, user32 no-op guards,
path case-sensitivity). Each fix is small. The tail is long enough that content work keeps
getting interrupted by runtime archaeology.

---

## The one spike that gates everything

**Render a map to PNG on net8 with the imaging layer swapped off `System.Drawing`.**

Nothing else. This is the only genuine unknown. `MapRenderer` is heavy `System.Drawing` / GDI+,
and `System.Drawing.Common` is **Windows-only at runtime** on .NET 7+. That risk sits inside the
core we are counting on reusing, not in the UI we are planning to replace.

- Candidates: SkiaSharp, or KGySoft.Drawing.
- Reference harness: `tools/probes/RenderProbe.cs` already renders a full map headlessly to
  `/tmp/map-render.png` under mono. Port that probe first and compare output.
- **If a map renders correctly, everything after it is grunt work with no unknowns. If it fights
  us, we learn that in a day rather than a week.**

**Pass criterion (agreed 2026-08-30).** Oracle = the mono fork's `RenderProbe` PNG.
- Map layers at scale 1.0 (`MapLayerFlag.MapLayers`): **pixel-identical**, zero tolerance. This
  is where codec, palette, remap and frame-index bugs live.
- Annotation layers (labels, outlines): perceptual tolerance, numbers recorded in the test
  (start ±8/255 per channel, <0.5% differing pixels, tune down). AA fringe passes, a misplaced
  label fails.
- Scaled renders: not compared to GDI+ at all; a Skia-only golden reviewed by eye then locked.
- If a map-layer pixel refuses to match, suspect the oracle as well as the port (the blossom
  tree that never draws is a candidate) and say which it was.

**RESULT (2026-08-30): PASSED.** `MobiusCore/` (the fork's core, copied once and owned) builds
on net8 with a Skia-backed `System.Drawing` shim (`MobiusCore/Drawing/`, ~15 types, only the
surface the core calls). `MobiusCore.Tests/MapRenderOracleTests` renders `scm05ea` (official)
and TF CustomMap 06 (mod tiles + entities) at scale 1.0 and compares against the mono
`RenderProbe` PNGs: **zero pixels anywhere differ by more than 3, and zero pixels outside
partial-alpha sprite coverage differ at all.** 0.17% of pixels differ by ≤3, all under a
partially transparent sprite pixel. 19 tests, ~1 minute.

Findings on the way to green, each of which would have been a silent bug:
- **Pfim version:** the fork pins Pfim 0.10.1; 0.11.2 decodes DXT with different rounding →
  two-thirds of all terrain pixels off by one. The core must pin the same version as any oracle.
- **`Point.GetHashCode` is randomised per process on modern .NET.** `Map.UpdateResourceOverlays`
  seeded `Random` with it to pick ore/gem variants, so variants would change every run.
  Replaced with `DeterministicRandom` (the Framework Knuth generator, pinned by tests) seeded
  from the corefx point hash the mono editor computes (`((X << 5) + X) ^ Y`).
- **libgdiplus is the lossy one.** Its drawn bitmaps live as premultiplied cairo surfaces; a
  brute-force search showed two truncating premultiply/unpremultiply round trips on the sprite
  plus pixman's OVER reproduce 99.3% of the oracle's semi-transparent pixels. Our 1:1 blit uses
  pixman rounding on the untouched source art, so those pixels are more faithful than the
  oracle. Criterion adjusted to bound them (≤3, only under partial alpha) rather than emulate.
- The shim's 1:1 `DrawImage` path is a C# blit (also faster); Skia handles scaled draws, shapes
  and text. `PixelOffsetMode.Half` maps to a −0.5 translate for scaled draws.

Same de-risking pattern as the TS asset spike and the desert theatre spike: prove the one hard
thing in isolation before committing to the surrounding work.

---

## Scope

### Keep (already net8-clean)

`Model/`, `Utility/`, `RedAlert/`, `TiberianDawn/`, `Render/` logic, `Interface/`, plus all file
format I/O. **Do not reimplement the correctness that lives in `Model/`** (bib handling,
occupancy masks, placement rules, house colours). It comes along for free.

### Rewrite

The UI shell. ~90 files in EA's tree (`Dialogs/` 28, `Controls/` 27, `Tools/Dialogs/` 23,
`Tools/` 12), but that is a count of *their* files, not of the functionality we need.

### Triggers and TeamTypes are IN SCOPE from day one

An earlier draft of this plan proposed a first cut without them. **That was wrong and Luke
corrected it.** `gdi-nod-campaign-story.md` is 17 missions (9 GDI "First Light", 8 Nod "Out of
the Shadows"), and `coop-missions-design.md:154` states each needs hand-authored Teamtypes and
Triggers plus briefing and scripted win/lose. Trigger authoring is the single biggest planned use
of this editor. A resources-and-buildings first cut would hit a wall the moment campaign work
starts.

Note this cuts both ways. `TriggersDialog` is the largest and fiddliest thing in EA's UI, and a
half-done trigger editor that silently writes bad triggers is worse than WinForms under Wine.
But EA's trigger UI is also raw event and action rows, and our 17 missions use a narrow,
repeating pattern set: pre-placed enemy base, triggered attack waves, reinforcements,
destroy-all win, briefing. **DECIDED (Luke, 2026-08-30 evening): templates are generators over
real raw rows, never a replacement.** The foundation is a complete raw trigger/teamtype model,
byte-round-trip tested against real maps; mission-pattern templates expand into ordinary raw
triggers the user can still open, tweak or delete. Generators are pure functions (spec in →
trigger lines out): headless-testable and CLI-drivable, which is how campaign scaffolding gets
generated from a mission spec. Raw rows stay visible in an advanced view by choice.

Timing gives us runway. Campaign authoring is deferred behind the AI milestone, so nothing is
blocked today. That is runway, not permission to descope triggers.

---

## Architecture: core library, thin GUI, headless surface

The "Claude support" is not a feature to build. It falls out of this split, and it is worth
designing for explicitly because it also improves the GUI's testability.

```
  core library  (formats, map model, renderer, mod tables, validation)
       |
       +-- GUI          (docked panels, canvas, tools)
       +-- headless CLI (open / query / mutate / validate / render / save)
```

**It already half-works.** Everything verified on 2026-08-23 drove the editor core with no GUI:
loading `scm05ea.ini`, round-tripping it, diffing decoded overlay bytes, probing blossom sprite
frames. What is missing is that these are ad-hoc probe programs rather than a real surface.

**The correctness argument for a shared core.** Decoding that OverlayPack meant hand-rolling LCW
in Python, and `scripts/td_map_to_ra.py` carries yet another implementation of the same codec.
Those are second and third implementations that can drift from what the editor actually writes.
A shared core means an agent touching a map uses the identical codec the GUI uses. This is the
same single-source-of-truth argument as generating the mod tables rather than transcribing them.

**Division of labour for the campaign:** Claude generates the trigger and teamtype scaffolding
from a mission spec; Luke shapes terrain, placement and pacing in the GUI. Same core, same
validation, same file.

**Constraint:** the editor must stay fully useful to Luke solo. Agent access is an addition,
never a dependency.

---

## GUI improvements worth designing in

Each of these is grounded in a real problem hit in practice, not speculative polish.

- **Docked panels, not floating tool dialogs.** EA's tool windows are separate always-on-top
  forms that remember positions across sessions. That design is exactly why the `IsUnMapped` bug
  was possible. A docked panel cannot be unmapped or drift off-screen. Better even on Windows.
- **Drift-proof mod tables.** `OverlayTypes`, `BuildingTypesTF` and `TemplateTypesTF` are
  hand-transcribed from the mod's C++. On 2026-08-23 they were five days stale and would have
  silently written Tiberium as haystacks. **Generate them from `redalert/` at build time, or
  validate against the DLL on load and refuse to open a map on mismatch.** This kills an entire
  bug class and would have prevented today's blocker outright.
- **Tools shaped around the actual workflow.** A one-step "convert ore field to Tiberium"
  (today it is erase-then-repaint, because `AddResource` skips non-empty cells). A blossom-tree
  brush that seeds a field. A "deploy to CCDATA and verify overlay bytes" action.
- **Our renderer, our bugs.** The blossom tree that never draws on the canvas is effectively
  unfixable today because it is buried in someone else's `MapRenderer`.

---

## Mod awareness is generic, not TF-specific (Luke, 2026-08-30)

The editor must work for vanilla RA and TD, for Tiberian Factions, and for other people's mods.
Hardwiring it to `redalert/` C++ was the wrong shape.

**Profiles.** The game loads base install + an ordered list of mod folders; the editor mirrors
that. A profile = game (RA or TD) + zero or more mods, discovered by reading `ccmod.json` under
the `Mods/` root (inside the Proton prefix on Linux) and the Workshop cache
(`steamapps/workshop/content/1213210/`, read-only inspection of other authors' mods). Vanilla
is the empty profile. **The user chooses, in a picker**: which mods to load assets for and in
what order, at startup or from a menu at any time; switching re-resolves the open map (entities
that stop being known become placeholders, kept not deleted). Assets and tables resolve through
the ordered list last-write-wins, exactly as the game does, so the editor shows what that load
order would show in-game. Ordered from day one even if v1 only ever holds one mod.

**Mod manifests, generated at mod build time.** A mod's added entities come from a manifest in
the mod folder (working name `mapeditor.json`: templates, overlays, buildings, units, theatre
slot overrides, custom sections such as `[TFTDTiles]`). TF generates it from the C++ in the
mod's build (`generate_tf_templates.py` already extracts the data; it emits C# today and will
emit the manifest instead). Other authors can hand-write one. The manifest records the hash of
the DLL it was generated from; the editor compares it to the DLL actually present and warns on
drift. This replaces the "generate tables at editor build time" idea above.

**Unknown ≠ delete. Loading is lossless by default.** Today's editor drops unknown structures
silently and then saves without them, which is the data-loss hazard in the handover. The new
core keeps unknown template ids, overlays and objects as opaque entries, renders a marked
placeholder, lists them in a Problems panel, and writes them back byte-for-byte. Stripping them
is an explicit user action. Known entry with missing art gets placeholder art, data intact.

**Maps remember their profile.** A custom INI section (the game ignores unknown sections;
`[TFTDTiles]` proves it) records the mod names + versions the map was authored against. Loading
under a different profile offers: switch profile / load anyway. That turns "loaded with a
different mod in mind" from silent corruption into a one-click fix.

**Where a saved map is usable is a game fact; the editor makes it visible.** The validator
classifies every map as *vanilla-safe* or *needs mod X* by checking entities against the base
tables. Maps saved into `<mod>/CustomMaps/` ship with the mod and exist only when it is loaded;
maps in `Local_Custom_Maps/` appear regardless but degrade or crash without their mod. The save
dialog knows the target kind and warns when a mod-dependent map goes to a non-mod location.

## Licensing

The Mobius source is GPL with EA's Section 7 additional restrictions. Anything reusing that core
inherits it. This blocks nothing (the mod DLL is already GPL v3) but it shapes how the editor
would be published, so decide it up front rather than at release.

---

## Wine: dropped (2026-08-30)

Wine 9.0 is installed but running the prebuilt exe under real .NET Framework has never been
tested, and on 2026-08-30 Luke confirmed the earlier discussion: **build native, do not lean on
Wine.** It would not inform the native build at all, nothing is blocked today that a stopgap
would unblock (campaign authoring is deferred behind the AI milestone), and a working stopgap
would only tempt the native editor to slip. Not part of the plan.

## RESUME HERE (2026-12-28 — Windows, downloads and co-op missions)

**Why:** the author of TF's co-op maps wants to make co-op missions on Windows, from Tiberian Dawn's.

**Done:**
- The editor runs on Windows. Started without options it asks for the game folder and the mods
  (`GameAndModsWindow`, `EditorChoice`) and keeps the answer. Mods that define the same types can't
  be ticked together, and the newest is suggested, before a beta of the same version.
- `TiberianDawnImport` turns a TD map into a RA one in the mod's theatre and types: Open… offers it,
  `cncmap convert-td` does it from the shell. All 107 of EA's maps convert, and the ground matches TF's own
  converter but for 28 cells.
- The conversion carries teams and triggers (`ScriptImport`), by the rules of TF's `td_sp_convert.py`.
  `TiberianDawnMissionsTests` compares EA's 81 missions with TF's own conversions: teams, triggers, trigger
  cells, waypoints and linked objects are the same. Hovercraft land at the shore in the mod's tile files
  (`ModTileLands`), because `mapeditor.json` calls 42 of the shore tiles water where they are rock or beach. Not
  carried: TD's build levels, which TF's converter turns into a tech level for each type.
- Turning a single-player mission into a co-op one can hand the player's forces, teams and triggers to
  player 1 and that house's settings to every player (`CoopHandOver`), in one undo step. Teams' route points
  numbered as player starts get free numbers.
- The editor asks GitHub for its newest release at the start and on **Check for updates** (`UpdateCheck`,
  `UpdateWindow`). It only names the version and opens the browser, and never installs. The release tag must be
  `v<version>` and the release not a pre-release, or nobody is told.
- The Eraser removes the top thing under the pointer whichever tab is open (`MapDocument.EraseTopAt`). It leaves the
  ground unless a ground brush is chosen, and cell triggers and waypoints unless their tab is open. Delete removes the
  selected object, and a Type box turns a soldier or unit into another of its kind.
- Settings… > Houses can give all a house has to another (`HouseChange`): objects, teams, triggers and the numbers in
  them that name it, kept entries, and its part as the player or base player, in one undo step. Its settings and
  alliances go along when ticked, which is the default for a house with nothing on the map. Two houses can swap.
  Handing a mission to co-op players uses the same code.
- TD's campaign AI earns 708 credits for each bail where a player earns 25, by a slip in EA's sum that the Remaster
  kept (`DriveClass::Offload_Tiberium_Bail`). TF pays both alike (`TF_Bank_Bail`), and no rule or trigger can
  change that for one house. Without `HarvestBoost` a map can only give the AI more starting Credits.
- A mod adds yes/no settings to a house with `house_switches` in its `mapeditor.json`; the Houses tab shows a tick box for
  each (`HouseSwitch`). `HarvestBoost` is the first, for TF: 0.10.3 is released together with the TF version that reads it
  and declares it. OCC may want neutral keys later; they need no change here.
- Settings… has a Co-op tab (`CoopSettings`) and a Rules tab. Saving a co-op map warns of a missing
  start, win or lose, and its `.json` lists one start per player.
- Maps can be put together (experimental): `MapStitch` adds a TD or RA map's playable area to an open
  RA map of the same theatre, `cncmap stitch` and "Add map…" use it, and undo is one step. `MapCopy`
  does the copying for this and for the conversion. `FindMeeting` finds where two maps of one battlefield
  meet, by the ground both show or a superweapon building each has one of, and the open map moves to make
  room. Of 2,416 pairs of EA's missions, the five that share ground score 66% or more on it and the
  rest 24% at most, so the bar is 40%. The three GDI finales make one battlefield around the Temple.
  Nod's meet at GDI's comm centre, on ground that was redrawn, so their joins need work by hand.
  A building the mod's bigger cells leave no room for moves one cell, or is named in the notes;
  construction yards and superweapon buildings go in first.
- Choosing a waypoint or a cell trigger draws the names of all of them on the map. The window had turned
  those layers on without drawing them, and the test had checked only the layer.
- A drawing shifted by whole pixels copies pictures exactly, as an unshifted one does. The zoomed-in view
  is drawn that way, so names came out half a pixel off until then.
- `DialogLayoutTests` finds labels, numbers and buttons cut off in the settings, triggers and teams dialogs.
- Save, Ctrl+S, a `.bak` of the file's previous content, and a question before unsaved work is lost.
- The user manual is public: repo `gibbo101/cnc-map-editor-manual`, site https://gibbo101.github.io/cnc-map-editor-manual/. A push to its `main` republishes the site. Change a page when the feature it describes changes.
- `package-release.sh` builds both downloads from the version in `Directory.Build.props`.
  `docs/co-op-missions.md` is the author's guide and ships in both.

- A map offers only the tiles the game draws on its theatre: TF's `td…` tiles on its TD theatres and
  nowhere else, Red Alert's own on Red Alert's theatres. TF sends anything else as clear ground.
  Tiles already in a map stay.

**Tried on Windows 11 (2026-12-30):** the command line writes the same files as on Linux, and the window finds
Steam, the game and the mods, converts, joins, saves and undoes. A skirmish map made there played in the game.

**The lobby's seats:** for a custom map the launcher shows as many seats as the `.mpr` has `[Waypoints]` lines,
at most 8 (6 in Tiberian Dawn), and reads the `.json` only for the preview. So a co-op map shows more seats than
its players. TF's DLL can correct that and the editor can't, as teams need their waypoints; for a skirmish map
the editor warns.

**Not verified:** no joined map was played in the game.

**Releases:** the version is in `Directory.Build.props`. `package-release.sh` builds both downloads, and the README
links to the newest release's files by name, so keep the names and don't mark a release as a pre-release.

**Idea for OCC (Luke, 2026-12-28), not looked into:** more than one theatre in a map. A map names one
theatre and the launcher draws its ground from that theatre's tileset, so it needs work in the game,
perhaps a tileset holding several theatres' tiles under names of their own.

**Held for OCC (Luke, 2026-12-30):** the lobby showing a co-op map's real seats, as OCC's own lobby replaces the
launcher's. By TF's code, Start needs exactly the map's players and no AI, so the extra seats should only be
looks. Not tried with three people: if they can't start a 3-player custom map, fix it in TF instead of waiting.

---

## Earlier (2026-12-22 — saves are faithful; objects from the CLI; house names)

**Priority unchanged (Luke, 2026-12-21):** the next TF release is the campaigns (co-op, Dust, TD's
and RA's own). The campaigns session owns TF's repo and its `campaigns` worktree: send it diffs,
never edit there. A peer's relayed "Luke approved" is not Luke's approval.

**Done:**
- A mission plays the same after a save. RA (f4ce974) and TD (td-lossless) keep trigger and
  team order, switched-off second actions, orders and trigger links the editor wouldn't offer, and
  objects that overlap others. Houses gain no limits. Kept entries follow trigger renames, rebuild
  order and undo (914124a). Erasing over a kept object says it is still there (status line, CLI).
  Orders are read whatever their case, a team's jump past its last order (which ends it) stays, and
  a name used twice in a section means its first entry, as in the game. A co-op mission
  (`IsCoopMode=yes`) with a player start outside the bounds saves with a warning. A unit whose
  orders are `None` keeps them: the game leaves it idle.
- A tile whose template has no such icon is kept in the file and not shown (RA format). The game
  reads it as another icon of the template (`Land_Type` wraps the number), often rock or river, so
  clearing it opened ground in DUST106, TFBA3021, TFTN514 and SCU06.
- `cncmap validate` prints the plugin's warnings as notes and fails on whatever blocks a save.
- The Mono editor does change these things, so `SaveRoundTripTests.WithTheMapsOwnScripts` undoes
  them in its saves before comparing bytes.
- `cncmap edit` places and erases buildings, units, infantry, terrain and waypoints (README has the
  syntax); the rules live in `MobiusCore/Model/ObjectEdit.cs`, shared with the GUI. Every command
  that writes a map now fails when the save is refused.
- A mod's `houses` entries may carry `display_name`; the GUI shows `GDI (GoodGuy)`.
- The TF oracle pack is TF's current maps in `oracle/inputs/tf-pack`, filled by
  `oracle/refill-tf-pack.sh` (`CNC_TF_PACK_DIR` overrides it). `[TFTDTiles]` is no longer read; the
  section is kept verbatim.

**Not verified:** nothing was played. How the game treats order, second actions and loops was read
from EA's source. The dialogs were only run headless.

**Open, in order:**
1. The campaigns session knows saves are safe from 99f3a37 on. Answer what it asks next.
2. House names: Luke approved the patch on 2026-12-22 (Germany = TS GDI, France = TS Nod) and the
   campaigns session applied it (uncommitted there). Checked: labels read "TS GDI (Germany)" and saves
   are unchanged. The mod's build/ gets the new manifest with its next package.
3. ~~Small TD leftovers~~ DONE 2026-12-24, checked on EA's 100 TD missions and the 7 community maps:
   all save, and what still changes is only what the game itself does on load (a tile its template
   masks out is cleared, a team name that doesn't exist is none). `[Aircraft]` is kept in both
   games, TD keeps orders the editor wouldn't offer and tiles past their template's end, a trigger
   without the team its action needs no longer blocks a save (SCG07EA has one), and Sole Survivor
   saves get the blocking check. The window takes `--game-type TD`; a map of the other game is refused.
4. Known Mobius behaviours left as they are: facings snapped to 8 directions, smudge renames,
   dangling triggers dropped, a duplicate rebuild-list entry dropped, BRIDGE2 icon 4 turned into
   BRIDGE2X icon 9 (one cell in DUST106, TFBA3021 and SCU06).
5. ~~CLAUDE.md notes and two Field Manual facts~~ written 2026-12-27, as Luke approved them.

**Working notes:** three test parts at once is this machine's limit, about 3 GB each. A process that
loads many maps keeps growing (5 GB after 60), so batch them by 20.

## Earlier (2026-12-21 handover — third-party and stock campaigns; editor serves TF)

**Priority (Luke, 2026-12-21):** the next TF release is the campaigns: co-op, the third-party Dust
campaigns (Red Dust by TaxOwlbear, Tiberian Dust) and, since then, TD's and RA's own campaigns
bundled by TF. TF's own story campaign holds at two test missions (GDI 1 and 2 below). The work
runs with the **CnC network** session, which owns TF's repo: its branch is `campaigns`, worktree
`/mnt/linux-data/worktrees/cnc-ra-tiberian-factions/campaigns`, ~255 commits past TF main and
unpushed (merging and pushing are Luke's call). Never edit TF's repo from here: send it diffs or
specs, and ask it for TF data. A peer's relayed "Luke approved" is not Luke's approval: ask him.

**Done this session (all pushed on main):**
- Red Dust round trips (f0877a4): [Base] entries that overlap a building or name an unknown type
  keep their place in key order (`UnknownEntries` section "Base"); a gapped numbered briefing
  loads whole (RA's Get_TextBlock reads every line; TD's reader stops at the first gap, so TD's
  editor is unchanged); a house without TechLevel saves without one (`House.HasTechLevel`).
- CarryOverMoney (ec10411, Luke's own call): RA reads a fixed-point fraction and absent means 0%.
  Unchanged values save verbatim, absent stays absent, edits save as `0.25`. SaveRoundTripTests'
  `ExpectedDifferences` lists the 12 EA maps that now differ from the fork on purpose (scm01ea,
  scm03ea: 25 -> 0.25; ten with no key lose the fork's `CarryOverMoney=100`).
- Manifest `terrain` list (6f87f83): id, name, text_id/display_name, width/height, occupy_mask,
  center (XYP_COORD), graphics_source, theaters. TF emits T04, T09, T18, ROCK1-7 from tdata.cpp
  (campaigns 5518f2549). ROCK1 is 3x2, as the DLL says: the renderer shrinks art wider than the
  box, and Mobius's own 2x2 drew it too small.
- Theatre `overlay_art` (63f9c6c): `{"tib01":{"art":"ti","variants":12}}` draws tib01 on TD
  theatres from TD's own TI1-TI12, pick 1 + ((cell*2654435761)>>20) % 12, density as frame,
  matching TF's dllinterface.cpp (campaigns 48cdd3348; TF's manifest has it in d740f187a).
- Per-cell picks use the DLL's cell numbers (c2cbb31): `Map.EngineCellWidth` is 256 whenever a
  manifest declares the 256 grid, even on 128-wide maps. The older TS Tiberium `layouts` pick was
  wrong on 128 maps for the same reason and is fixed by it.
- For TF (committed there by CnC network): `scripts/td_sp_convert.py` (Tiberian Dust -> TFDU301-305,
  waypoint 28 as home when 26 is absent), and `house_swaps` counting team members and the [Base]
  list (c5c6ffea3).

**Not verified:** nothing above has been seen in game by this session. CnC network reported the
Deck test passing (all three Dust campaigns launch, chain, save; Tiberian Dust GDI 2's MCV deploys
as a GDI ConYard). TF's TI1-TI12 change is built but unplayed. The TFDU maps' terrain and Tiberium
art in the editor were checked against a scratch copy of the campaigns build's manifest, not TF's
final file: rerun `cncmap info`/`render` on `CCDATA/TFDU30*.INI` with `--mod` the campaigns build
once it's rebuilt, and expect 0 unknown entries and no grey Tiberium.

**Open, in order:**
1. Answer whatever CnC network asks next; its stock-campaign conversions (TD GDI/Nod from
   GENERAL.MIX, RA's) may surface more editor round-trip gaps. Check a converted map with
   `cncmap validate` and a load-save diff before trusting the editor with it.
2. Known Mobius behaviours left as they are: facings snapped to 8 directions, smudge renames,
   dangling triggers dropped, TD infantry orders Move/Attack noted. RDS09's `[Steam]` with
   PublishedFileId=0 is dropped on save (harmless). MissionExpander's 4-character trigger-name
   limit could be relaxed if a converter needs it.
3. Waiting on Luke: CLAUDE.md notes (Mono via `sudo apt install mono-devel` for the fork; footprint
   drift in BuildingTypesTF.cs) and a Field Manual entry for the Zone_Span lesson.
4. ~~cncmap edit placing objects, house display names, the TF oracle pack~~ DONE 2026-12-22.

**Working notes:** the official-map oracle (`SavedOfficialMapIsByteIdentical`, ~13 min) runs past
the 10-minute foreground limit, so it goes to the background; read its whole output, not `head
-20`, or failures past the cut hide. To try a TF manifest change without TF's repo, make a scratch
mod: symlink every file of the campaigns build except `mapeditor.json`, write an edited copy, and
pass that folder to `--mod`. Rebuild the CLI (`dotnet build MobiusCli`) after core changes. In C#,
a positional pattern `(int a, string b)` never matches a null `b`: use `var`. Red Dust lives in
`../reference/sp-campaigns/red-dust/`; renders and patches from this session are in
`~/Desktop/Tiberian Factions/campaigns/`.

## Earlier (2026-12-18 — TF campaigns begin; TD theatres open)

**Shipped 2026-12-18:** the RA2 support is gone (7a2d69e; Luke: TF started RA2 again from
scratch, and TF dropped its five RA2 manifest entries in 993ef7c89). TF's TD-art units draw
from the base game's `TEXTURES_TD_SRGB.MEG` (627fe00), and new RA maps write `<none>` movies, as
EA's maps do. Mod theatres (781bda7): the manifest's `theaters` (slot and name), the slot's tileset
from the mod's `GameConstants_Mod.xml`, and template `art`. Templates save straight into `[MapPack]`;
`[TFTDTiles]` is read but no longer written. On a mod theatre, load keeps what the editor can't draw
(d0f38aa). The fork's TDBLOSSOM is 2x2 like TF's (362a325), and the TF oracles were regenerated.

**Campaign litmus:** GDI 1 ("Stone from the Sky") is
`~/Desktop/Tiberian Factions/campaigns/TFGDI01.INI`. It was written by a C# program over
`MapDocument`, kept beside it in `tfgdi01-source/`. The CnC network session plays it through
TF's mission carrier. Luke expects to restructure the story, now that missions are unlimited.

**Open, in order:**
1. TF has applied the `editor_manifest.py` diff (`theaters` + `art`) as branch `editor-theatres`
   (02abe147a), unpushed; merging it is Luke's call.
2. Done 2026-12-21: TF's manifest lists the desert `terrain` (T04, T09, T18, ROCK1-7).
3. TIB01 on the TD slots: done 2026-12-21 through `overlay_art` (TD's TI1-TI12). The blossom
   trees as terrain (TF's td-base-art.md step 3) are still TF's to do.
4. Authoring gaps found building GDI 1. Done: the Map Settings GUI (houses, theme, movies,
   mission flags), and the expander's `arrive`, `ambush`, `team-lost`, `capture`, `reinforce`
   route and target. GDI 1's triggers rebuild from `tfgdi01-source/triggers.json` to the same rows. Left:
   nothing; `cncmap edit` for objects and house display names came on 2026-12-22.
5. Campaign colours: the editor's `houses` section is done (287b2cc, `solo_only` in 326ffeb).
   Luke's rule: TF's own single-player missions only. Vanilla RA stays stock, and so do skirmish
   maps, TFTD9xx included. So BadGuy (BAD_UNIT / BAD_STRUCTURE) and USSR (TF_USSR) both carry
   `file_prefix: TF` and `solo_only`. The DLL side, tested on the Deck by the CnC network
   session, goes by GAME_NORMAL and a TF* file name. TF has the generator diff for it, stacked on `editor-theatres`
   (02abe147a). The colours themselves are on TF's `campaigns` branch. Merging both is Luke's call.
6. The open items in the 2026-11-24 block below. The TF oracle pack was replaced on 2026-12-22.
7. **GDI 2, "The Quiet Inheritance"** (2026-12-21): `~/Desktop/Tiberian Factions/campaigns/TFGDI02.INI`, a
   single-player base mission built by `tfgdi02-source/`: Spain's MCV, a Soviet depot whose MSLO an engineer
   captures to win (`capture`). Playing it needs TF's DLL to make Spain act as GDI in TF solo missions (the CnC
   network session's). Luke: TF's campaign is single-player and stays at GDI 1 and 2 for now, a test of getting
   missions in game; the next release is the co-op campaigns and the third-party Dust campaigns.
8. TD co-op pack fixes, done with the CnC network session: walls, seat credits and LVL tech level
   (coop-bundle e84cfaa3c) and the Zone_Span diagonal bridge fix (e7486fb6c, Deck-tested), both
   in `campaigns` at fa41691de, unpushed. Luke's calls: merging and pushing, the TD-faithful
   gunboat/hovercraft port, and a Field Manual entry for the Zone_Span lesson.

## Previous block (2026-11-24 — TS Theatres maps open; manual held until it all works)

**Shipped 2026-11-24 (Luke: "go ahead, hold the manual till it's all working"):** unknown
overlay ids survive a save and fail validate (0b13420); mods declare `overlays` in
mapeditor.json, a mod resource keeps its own id (59f9a10); the launcher's tile patches draw over
the terrain from CONFIG.MEG + TEXTURES_PATCHES_SRGB.MEG + mod loose files + a mod's own MEGs
(8cbb19c, layer `TilePatches`, in `GameView`, off in the Mobius oracles); NewINIFormat=4 maps
load and save on the 256 grid, the window opens fitted to the bounds down to 1/32 (90a85ff).
Fixtures: `oracle/inputs/ts-theatres/` (TFTS1036 Tiers of Sorrow, TFTS1005 Crater, their MEGs).

**Also shipped (8a7fbce):** the `map` manifest section (`{"grid":256,"ini_format":4}`, Luke: TF
itself declares it); `cncmap new --grid 256` and the New dialog make big maps only with it;
info names the declaring mod, validate fails an undeclared big map. TF's overlays 26–29 are in
its manifest on branch ts-maps (909a7887c, unpushed); against that build both TS maps load with 0
unknown entries.

**Also (4f8d308):** overlay `canvas` (HD px, centred on the cell) and `layouts` (TF's cell hash),
so TS Tiberium draws as the game's carpet; an edit within two cells of such an overlay redraws
the whole map.

**Open, in order:** (1) TF adds `canvas: 320, layouts: 8` to tibts/tibtsblue (asked); its `map`
key is on ts-maps (73596fe4c); ts-maps reaches TF main, then rerun against TF's main build. (2) TF
session to confirm the carpet matches the game. (3) The manual: the held map-editor section gains tile patches, overlays and big maps;
Bigger maps drops "no editor writes them". (4) TD theatres for TF's maps; TS-HD pack with TF;
growing an existing 128-grid map onto the 256 grid.

## Previous block (2026-11-23 — generator out, fixtures self-contained, manual section next)

**The random map generator is out of main (Luke, 2026-11-23: not satisfied, no more time on
it for now).** Everything below about lakes, rivers, islands, coasts, the coast walker, the
mined corpus and the bridge arc lives on branch `random-map-generator` (tip `e6c9e2e`, the
last commit with it, all tiers green). Bring it back by merging that branch. The manifest's
`resources` section is still parsed; nothing reads it until then.

**Fixtures:** official maps are extracted from the game on first use (`TestPaths.OfficialMapsDir`);
the TF pack is `oracle/inputs/tf-maps/` (31 maps from a June backup, an older TF format: both
Mobius and this core drop its `[TFTDTiles]` under current TF, and the oracle saves were
regenerated to match). TF retired `[TFTDTiles]` on 2026-10-19 (TD maps now load in TD theatres
with TD template ids in `[MapPack]`).

**Next, in order:** (1) the Field Manual's own map-editor section (layout agreed with Luke:
index, faithful-to-Mobius, mapeditor.json, command line, triggers and missions; worktree, the
manual's checkout is another session's); (2) format-4 big maps, opted into by a mod through an
optional `map` section in `mapeditor.json` (maps that fit 128 keep saving as format 3);
(3) TD theatres for TF's current maps, replacing the oracle pack with `td_map_to_ra.py convert`
output and retiring the compiled-in `[TFTDTiles]` code; (4) the TS-HD pack loading with TF.

**Tile patches (TF's "TS Theatres" add-on, 2026-11-24; order vs format 4 waits on Luke).** A
converted TS map is a plain RA INI (TEMPERATE or SNOW) whose templates are land types only
(CLEAR1 clear, W1 water, B1 rock); what shows is TS's render, shipped as the launcher's per-map
TILEPATCHES: `Data/XML/TILEPATCHES/MAPS/RA/<KEY>_MAPPATCHES.XML` (`<Entry>` X,Y relative to the
bounds' top-left, PatchName) → `Data/XML/TILEPATCHES/PATCHES/<NAME>_PATCH.XML` (DirectoryPath,
TextureName, X, Y) → `Data/ART/TEXTURES/SRGB/PATCHES/<NAME>/<TEXTURENAME>-00.DDS` (128 px DXT).
EA ships the same for its own maps in CONFIG.MEG. KEY = the running map's file stem; custom-list
maps (UGC_….MPR) get an empty key, so they never get patches. Patch names are
`<GAME>_<KEY>_<nnnn>`, unique per map. The add-on is its own mod folder (own ccmod.json, loads
after TF) holding the patches, DDS and CCDATA INIs. Plan: a separate patch layer read CONFIG.MEG
then each loaded mod (last wins), off in the Mobius oracles; a converted map is recognised from
its data (patches cover the bounds, templates only CLEAR1/W1/B1) and terrain edits warn. Fixture:
the TF session sends one converted map's files after its first pack build.

## Previous block (2026-09-02 session end — Luke playtests the Deck build; findings next session)

**STATE: everything pushed and green at `f031cf6`; Deck deployed + smoke-verified (a
stream-river map generated ON the Deck).** All four fast tiers + full oracle (chunked)
green. Luke tests at home through the New dialog and will bring findings next session
— START THERE: his findings first, then the design-locked bridge arc below.

**What Luke is testing (tonight's full delivery, ten commits `259b728..f031cf6`):**
- Lakes: walked centerpiece (audit-clean) + block ponds; mixed beach/cliff shores.
- River — Wide (2-3): meandering sh banks, grass-to-grass ford strips (braided —
  known compromise, superseded by Stream for authentic crossings).
- River — Stream (width 1 / Auto at low water): rv chain, NS, corpus-mined fords the
  water flows through, road approaches, runs off both map edges.
- Islands: ONE walked landmass (causeways = natural isthmuses), ~30-tile base-sized
  lobes, cliff islands carry landing beaches; `--causeways off` = separate islands.
- Ocean: walked coast, flavor-rolled.
- Resources: big graded fields (gold04→01), gem chokepoints, tiberium via TF manifest
  (Deck manifest re-synced — it was stale with NO resources section).
- New dialog: Coast (Mixed/Beach/Cliff) + River (Auto/Stream/Wide/Broad) combos.

**Known residue (told to Luke, don't re-discover):** islands audit 32 (flood-exposure
art → waterness arc), small offshore stubs, village roads stop short of rocky stream
banks (correct but visible), wide-river ford braid, streams NS-only, ocean band can
run thin, sh55 legacy speckles GONE by design.

## Previous block (2026-09-02 — ISLANDS AS ONE WALKED LANDMASS + placement-exact walks)

**THE ISLAND REWORK (after the shore-rule commit; Luke: junctions/size/J-shapes all
needed real work):** the island world is no longer rings + causeway surgery. The
archipelago (island squares + causeway rectangles, serpentine-linked) is rasterized
into a landmass mask; each 4-connected component's boundary is Moore-traced clockwise
and sampled into anchors carrying their outward normals (seaward-only 0–1 jitter so no
two islands clone); **`CoastWalker.PlanRing`** (PlanLoop generalized to arbitrary
anchor rings — the ellipse loop is now a thin wrapper) walks ONE continuous coastline
around each component. Junction surgery no longer exists: an isthmus is just coast
turning through mined corner idioms, and the old J/L-causeway geometry reads as a
natural curved land bridge. `--causeways off` yields separate walked islands (mixed
beach/cliff flavor per ring). Gate strips, pins, punches, corner stamps and
PlaceCauseway are gone from the walked path (block fallback still uses them).

**PLACEMENT-EXACT WALKS SHIPPED (arc 2 of the previous block, pulled forward):**
`PlanPath` takes a `placed` composite (built by PlanRing as segments accrete, trailing
the 4-piece joint window) and rejects any candidate creating a cross-stamp water-clear
junction against ANYTHING already laid — the triple-overwrite class a pair check
cannot see. Also: the self-separation joint exemption widened 2→4 pieces (corner
idioms stride 1–2 cells; the narrow window rejected legal turns and killed long
rings), and `EnforceShoreRule` now REVERTS any pass that fails to reduce the count
(erosion bites at the waterline were themselves violations).

**Island audit: 68 → 32** (bound pinned ≤40 in the test). The residue is
flood-exposure art — fill water against a piece's land-side clear cells, fixable only
by scoring edge-column waterness from the tile art (the miner-art arc) — plus a few
local tangles and small offshore stubs the orphan sweep misses (4+ cells or
diagonally coast-linked).

**Also landed:** landing beaches on cliff coasts (Luke's amphibious rule — every
fourth segment of a wc ring prefers sh, spliced by the mined wc-sh idioms; per-segment
flavors are a PlanRing parameter), the orphan-islet drown threshold raised to six
cells, and **the resource formula rebuilt after Luke called the old fields "a pitiful
amount": fields were radius 2-4 of the CHEAPEST stage (gold01/gem01, Icon 0). Now
radius 3+round(4·Ore) (≈11 tiles across at the default dial) and graded by value
stage — gold04/gem04 hearts thinning to 01 rims like hand-placed fields.** Bridges
over pinched rv channels are the answer for island links (Luke asked bridges-or-fords;
fords are 1-cell-stream art with zero mined edges) — rides on the rv-stream arc.

**DECK IS CURRENT (2026-09-02): editor + CLI deployed with everything through the
stream river and the GUI coast/river combos; the TF mod's mapeditor.json on the Deck
was stale (no `resources` section — tiberium dial dead there) and was re-synced,
md5-verified against the local build copy. Luke tests at home through the GUI's New
dialog. Background `dotnet test` runs get KILLED on this box (three in a row) — run
tiers foreground in <10-min chunks; oracle tier = OfficialMaps+Miner chunk (~9 min),
SaveRoundTrip chunk (~14 min, 261 byte-exact), MapRenderOracle chunk (~1 min) — ALL
THREE GREEN on the final pushed state (8dfb694), full hygiene closed.**

**RV-STREAM RIVER — SHIPPED (2026-09-02, Luke steering live):** `--river-width 1`
(and the default at low water) is now the rv-chain stream. What the iteration taught:
- The mined rv↔d idioms are roads BESIDE streams — stamping one CUTS the river (Luke:
  "should be a ford or a bridge"). Crossings are ford1 stamped ON the stream with its
  V lane aligned (water flows through the ford art), plus SettlementBuilder road
  approaches abutting both banks.
- `LandType.River` IS the engine's encoding of self-banked water — the audit and
  composite checks exempt it (official maps run rv streams through open meadow).
- Streams chain only THROUGH-pieces (CourseExits == 2) — springs/fork blobs dangle
  arms that "abruptly begin" mid-map (Luke caught one). NOTE: the perimeter-cluster
  metric misreads the 2x2 EW corner pieces (wrap-around clusters), which is fine while
  streams are NS-only — the rv set has no EW straight, so streams run north-south and
  the meander gives the EW character.
- Watercourse continuity at bends: orthogonal water touch (corner-touch renders
  broken) + a successor may not BURY the predecessor's course under land (pair rule in
  WatersTouch AND protectCourse in CompositeSeals for the composite).
- Shape control: a ±12 corridor around one base line, sparse jogs (a jog at every
  anchor renders a mechanical sawtooth), and every THIRD anchor exact-goal-pins the
  chain back onto rv06 — free walks sawtooth through corner idioms, pinning every
  anchor renders a canal.
- Both ends extend through the border frame to the true map edge (ExtendToEdge gained
  a `within` area) — a stream must never just stop at the playable bounds.
**CROSSINGS ARE NOW CORPUS-MINED (same night): the miner's family list had excluded
ford/bridge/falls — extended it and re-mined: 1,028 crossing entries appeared.
rv06→ford1 @0,2 ×85 confirmed the hand alignment (now deleted); ford→d edges
(ford1→d02 @-2,1 ×268, ford1→d04 @3,0 ×256) hang the road approaches; the stream's
crossing code is pure mined lookup. br3a self-chains @-1,1 ×227 = the diagonal wooden
bridge spans — THE opening for destroyable bridges and island links next.**
Polish notes: approach roads can gap ~1-2 cells where the footprint guard meets rocky
bank cells; streams hug one side on some seeds; EW streams need real corner topology.

**Original design notes (kept for the bridge/EW follow-ups):**
`--river-width 1` becomes the rv-chain stream (width ≥2 stays the wide sh-banked
river). Corpus facts that shape it (probed from mined-transitions.txt):
- rv-rv chains run BOTH orientations (rv08–rv11 2x2 corners chain EW: rv10→rv03 @2,0
  ×226, rv04→rv11 @4,0 ×180; NS via rv05/06/07 @0,2..3) — no orientation limit.
- **Crossings are mined road idioms** — rv↔d is the largest splice family (1,493
  counts: rv06→d04 @3,2 ×47, d02→rv06 @2,2 ×42, rv05→d04 @3,3 ×41...). Stamp 1–2 of
  these as the `--fords` equivalent; ALSO the basis for island bridges later.
- Mouths into sea/shore are mined (sh30→rv05 ×32, rv05→sh09 ×28, rv01/02→sh39).
Build: meander-curve anchors edge to edge, PlanPath segments with desiredSide=-1
(rv is side-unclassified; the side/seam prunes are gated off), preferPrefix "rv",
self-separation forbidden ON, and the placement-exact composite accumulated per
segment (PlanRing-style). No flood, no banks — the art is complete. Expected: the
first fully audit-clean river; pin audit==0 in its test.

**ISLAND BRIDGES — DESIGN LOCKED FROM THE EXTENDED CORPUS (build next session):**
RA's long wooden bridges span open water SHORE TO SHORE (never rv): mined grammar =
near head `sh08→br1x @1,0 ×27` (cliff variants via wc15/wc01/wc21 splices) →
`br1x→br3a @-1,2` → spans `br3a→br3a @-1,1 ×227` (NE-SW diagonal; the br3f family
chains @1,0/@2,0 for the other orientation) → far head `br3a→br2a @-2,1`,
`br2a→br2x @0,2`, landing `br2a→sh29 @-1,1`; roads hook the head (`d03→br1x @-3,2
×42`). The br a/b/c stages are the engine's destroyable-bridge swap — placing br?a
gives Luke cuttable bridges for free. Build: a Links mode for the islands world
(separate islands + bridge links along the serpentine chain): pick the strait pair,
compute span count from the gap, PIN sh08 on ring A and sh29 on ring B at the exact
chain-derived origins (PlanRing pins — machinery exists), stamp the chain after the
sea flood, hook d03 roads. Every offset is corpus-observed; nothing hand-aligned.

**THEN:** miner-art waterness scoring (kills the islands' 32 residual audit
violations), remaining offshore stubs, EW streams via real corner topology,
landing-beach flavors for cliff oceans/lakes, composite for wide-river banks/ocean.

## Previous block (2026-09-02 early — THE SHORE RULE, islands, cliffs; Luke steering live)

**LUKE'S DESIGN LAW (2026-09-02, verbatim intent): "between water and land tiles should
always be a cliff or a beach, no exceptions."** Formalized: authored pieces carry the
transition INSIDE a stamp (16 sh + wc14 + all rv/ford pieces have internal W|C cell
contacts — the art paints the beach within the tile), so the mechanical rule is: a
water cell may touch a clear cell only when both belong to the SAME stamp. Everything
below serves that rule.

**Shipped this stretch (uncommitted until tiers pass):**
- **`CoastWalker.AuditShoreRule(map)`** — the rule as code (cross-stamp W|C detection by
  template + icon arithmetic). THE quality gauge for all water work from now on.
- **Seam sealing in the walker:** chain transitions must have land bands touching
  (8-way; blocks 4-way flood), waterlines touching, AND no cross-stamp W|C contact in
  the post-overwrite pair union. This killed the leak channels (a walk that came near
  itself left 1-2 row water channels through the coast — found via a flooded island
  interior) together with **self-separation**: planned geometry is forbidden (1-cell
  moat) to later segments/rings, joints exempt.
- **`EnforceShoreRule`** (replaces PatchBareContacts + its sh55 speckles, which
  themselves broke the rule — sh55 is River-typed): drains small enclosed fill pockets,
  erodes isolated junction cells with a non-shrinking cutoff (structural fronts stop —
  open water cannot be receded, it just marches a bare line), erases 1-wet piece pokes.
- **`DrownOrphanIslets`** — Luke's "random beach tiles in water": ≤3-cell land scraps
  (8-connected — shore art chains land diagonally; 4-way drowned REAL shore nubs, and
  an aborted-scan `seen` bug faked orphans) fully surrounded by water become water.
- **Coast flavor** `--coast mixed|beach|cliff` (GUI pending): per-feature family pick +
  A* cost bias + flavored start piece; unbiased retry when a flavor cannot close a
  ring. Luke's "where are the cliffs" — wc cliff islands/coasts now appear.
- **Trees:** full footprint must stand on Clear (origin-only check planted canopies in
  the water — Luke caught it in-render).
- **Islands rework** (Luke: junctions bad, too small, causeways dominated): tight
  centered archipelago (3-block straits, islands ~30 cells = base-sized — "how are you
  meant to build a base on that?"), gate STRIPS (3 straight self-run pieces) at
  causeway exits, doorway punched only through the middle, concave corner shores
  where ring coast turns into causeway flanks.

**SCOREBOARD (AuditShoreRule, pinned in tests):** Lakes 0 ✅ · Ocean ≤2 (coast-terminus
at map frame) · River = crossings only + ≤2 stragglers · Islands ~60 (junction class).

**NEXT ARCS (designed, in order):**
1. **rv-stream rivers**: fords have ZERO mined transitions; ford1 = EW road over a
   1-CELL NS stream ("CVC RHR CHR" — v column x=1), i.e. fords belong ON rv river
   courses. rv is the corpus's true river idiom (rv05: 325 transition kinds incl.
   sh30 splices ×32 and d04 road crossings ×41 — art-contained rocky banks, zero seam
   liability). Build: PlanPath through the rv family (desiredSide=-1), ford1 stamped
   over an rv06/rv07 NS segment (V columns align at same x); note the rv set has no
   compact EW straight (rv06/rv07 are the NS pair) — EW rivers need a solution or
   NS-only stream rivers. Kills the river's crossing-residue class.
2. **Placement-exact walks**: validate each candidate piece against the placed-so-far
   cell state instead of pair-wise (triple-overwrite artifacts are the remaining
   violation source — pair checks cannot see a third stamp's overwrite). Kills the
   island junction class and the ≤2 stragglers.
3. Landing-beach splices on cliff coasts (amphibious rule), rf land-cliff family,
   mined road curves, GUI coast-flavor control + `mapeditor.json`/Shell parity check.

## Previous block (2026-09-01 night — walked lakes AND meandering rivers SHIPPED)

**MEANDERING WALKED RIVERS (after the lakes commit):** the River style now walks both
banks through mined idioms, ford-first — `PlaceWalkedRiver`:
- **One shared meander curve** (bounded random walk sampled every 12 cells) anchors BOTH
  banks, so they stay parallel; independent walks crossed each other and pinched the
  corridor into pockets (seen, fixed).
- **Ford sites snap onto their nearest curve anchor** (window-matching had an off-by-one
  dead zone that silently dropped a ford) and become pinned assemblies: each bank's walk
  must enter the most idiom-rich straight 3x3 bank piece at its exact origin (the
  exact-goal mode from the lakes commit).
- **Luke's mid-session catch: the crossing must be continuous grass-to-grass.** The
  pinned straight banks put their WATER column exactly where the road lands (sh16 =
  "WBC" rows), so the ford strip now stamps OVER both pinned bank blocks (width+2
  blocks), and the ford template is orientation-matched — ford1 = EW road over NS
  stream, ford2 the transpose; the wrong one runs the road along the river. Continuity
  is pinned by test: every crossing-row cell from grass to grass must be passable land.
- **Walks with a commanded water side now exclude side-unclassified pieces** (rv river
  courses, falls) in PlanPath AND ExtendToEdge — an rv piece is porous as a bank; the
  flood leaked through and PatchBareContacts salted sh55 staircases along the leak line.
- **FloodWater takes the shared undo** — a mid-river revert used to leave earlier
  basins' orphan water behind, then stamp the block fallback on top of it.
- Basins flood per inter-ford region, seeded every 4 cells (bank bulges split a basin
  into sub-pockets; one seed silently missed some), scanning strictly between the banks.

Verified by render, seed 17 vertical river: continuous meandering banks edge to edge,
two grass-to-grass ford crossings with shallow-rock fringes, roads stopping at the
banks. `--river-width` clamps to 2..3 for walked rivers (a 1-block corridor pinches
shut); width 1 requests still fall back to the block corridor, as does TD.

**WALKER NEXT (updated):** island coasts (walked loop inverted — land inside), landing-
beach splices on cliff coasts (Luke's amphibious rule; 2,119 mined wc↔sh splices),
cliff-vs-beach coast flavor tunable, the rf land-cliff family (cliffs setting), mined
road curves, and the land-column-art polish item from the lakes block (now also visible
as the slightly tiled ford band and regular sh55 fringe rows — same root: single-strand
walks expose art the corpus covered with second pieces).

## Previous block (2026-09-01 night — closed-loop walked lakes SHIPPED)

**CLOSED-LOOP LAKES (this session):** the Lakes style now places one corpus-walked
centerpiece lake — `CoastWalker.PlanLoop` rings 8 ellipse anchors (water inside, water
side rotating to face the center, outward-only jitter) and the final segment must
re-enter the start piece at its exact origin via `PlanPath`'s new exact-goal mode
(`goalPiece`), so the loop closes on a mined transition, never a lucky abutment. Block
ponds fill the remaining lake count. A failed plan or a flood that escapes the ring
reverts every stamped cell (`Place` grew an optional undo capture) and falls back to
block lakes; TD still falls back wholesale (RA-only corpus). Verified by render at seed
21: organic coves, rock outcrops, a hooked-peninsula idiom — nothing like the block
ponds.

Fixes that rode along:
- **Road stamps now guard their whole footprint** (Clear or Road on every cell; one
  shore/water cell rejects the stamp) — origin-only checking let multi-cell road pieces
  overwrite shore next to fill water. Roads still overlap each other (bends/junctions).
- **`PatchBareContacts` patches diagonal contacts too** (corner-only touch rendered as a
  hard square step) and now runs at the end of `PlaceLakes` for EVERY style — the seam
  invariant (zero fill-water cells touching bare Clear) is now generator-wide, asserted
  in `LakesStyleWalksAClosedLoopCenterpiece`.

**Known polish item (logged, not chased):** occasional hard square step where fill water
meets a mined piece's land-side column (e.g. sh44's west column: LandType Beach, art
mostly grass — every invariant passes, art shows an edge). In the corpus a second
covering piece hides these; our walk is single-strand. Candidate fixes: mine multi-piece
cover idioms, or have the miner score edge-column "waterness" from the tile art and
penalize exposing land-heavy columns to the water side.

**Test state (2026-09-01 night):** ALL TIERS GREEN — full oracle 391/391 (the hygiene
run the previous block asked for; it covered the daytime commits, and tonight's changes
are Headless-side only), Core-fast 129, CLI 24, Shell 83, App 31. **DECK STILL STALE** —
the previous block's Deck checklist still applies, now including tonight's work.

**WALKER NEXT (updated order):** meandering river banks (two walked coasts), island
coasts, landing-beach splices on cliff coasts (Luke's amphibious rule: cliff coasts MUST
carry sh landing beaches — 2,119 mined wc↔sh splices make it data-driven; count/spacing
tunable), cliff-vs-beach coast flavor tunable, the rf land-cliff family (cliffs setting),
mined road curves, and the land-column-art polish item above.

## Previous block (2026-09-01 continued — coast walker + resource flavors SHIPPED)

**⭐ THE COAST WALKER IS REAL (4c5e604, pushed):** Luke's "train on existing maps" idea
works end-to-end. Corpus baked into `MobiusCore/Resources/mined-transitions.txt` (14,138
idioms, 6 families, 2,119 cliff↔beach splices; regenerate via the oracle-tier miner test).
`TransitionGraph` (reverse edges, frequency-sorted) + `CoastWalker.PlanPath` (deterministic
A*, common idioms cheaper, water-side lock ±45°, edge-sharing seal) + `ExtendToEdge`,
mask-seal by growth-from-water, 3-seed flood, `PatchBareContacts` (sh55 shallow tile),
`ExtendWaterIntoBorder` (terrain continues under the map frame — Luke spotted it).
**Ocean style now walks its coast** (verified temperate+snow, both orientations —
showcase-quality natural shorelines); block shoreline = fallback (TD). Strict invariant
pinned: ZERO flood-water cells touching bare clear land. KEY LESSON: authored pieces paint
their own internal grass-water transitions — the seam invariant must count only
FILL-water (w1/w2) contacts, not piece-internal ones.

**TIBERIUM DIAL (3e8318a + mod repo 9c6cbfc5):** manifest `resources` section (flavor/
overlays/spawner) — TF declares tiberium/tib01/tdblossom; generator fields: ore seeds an
ORE MINE, tiberium a BLOSSOM TREE (Luke's ecology rule); `--tiberium 0..1` share + GUI
slider. Patches avoid building cells.

**SESSION-END STATE (2026-09-01 evening):** Core-fast 126, CLI 24, Shell 83 all green
after the final commits; App tier was finishing at session end (expected green — its last
full run passed and later changes were Core/Headless-side; re-run if in doubt). Full
oracle tier NOT re-run since the walker/tiberium commits — LOW RISK (all changes live in
Headless/ + manifest parsing; renders and saves untouched; fast tier covers the manifest
seam) but run it as next session's first background task for hygiene. **DECK IS STALE:**
none of today's daytime work (terrain suite, tunables, tiberium ecology, coast walker) is
deployed — Deck was off; when Luke wakes it: `DECK_HOST=deck@<deck-ip>
./deploy-deck.sh` and md5-check the TF mod's mapeditor.json (the tiberium `resources`
section must be present — mod repo 9c6cbfc5 regenerated it; the build-dir copy was synced
by hand, verify it survived any mod-side rebuild). Luke verifies in-editor after deploy.

**WALKER NEXT (same machinery, in rough order):** closed-loop lakes (segment ring, strict
closure = final piece has a mined transition back to the start piece), meandering river
banks (two walked coasts), island coasts, landing-beach splices on cliff coasts (Luke's
amphibious rule: cliff coasts MUST carry sh landing beaches — splice idioms are mined,
make count/spacing a tunable), cliff-vs-beach coast flavor tunable, then the rf land-cliff
family (cliffs setting) and mined road curves.

## Previous block (2026-09-01, daytime session — the generator terrain arc)

**TERRAIN SUITE SHIPPED (b871bd2, pushed):** the generator grew real water, villages and
roads, all seeded/deterministic/tunable (CLI flags + New-dialog controls):
- **Shore machinery:** `ShoreCatalog` classifies RA's 58 sh pieces from their per-icon
  LandTypes (quadrant dominance → Straight/Diagonal per water side; the game's own
  equivalence groups override ragged variants; Rock counts as land). `LakeBuilder` draws
  with 3x3 blocks: straights on edges, land-dominant (convex) diagonals as lake corner
  cuts, water-dominant (concave) as island corners; w2 patches scattered through w1 fill
  (official-map idiom), pure-water variants preferred near open sea.
- **Styles:** lakes (showcase-quality: beach ring, ragged waterline, rock outcrops, no
  seams), river (straight strait + ford crossings — fords are `ford1/2` templates whose
  road strip crosses the waterline), ocean (edge band + continuous shoreline), islands
  (BETA: flood bounds, carve same-sized islands in a grid, serpentine chain of
  punched-doorway causeways; small corner blemishes remain).
- **Villages + roads:** `SettlementBuilder` — neutral `vNN` building clusters; roads as
  d07/d08 + d11/d12 runs with REAL tileset bends (d14/d16/d22/d31) stamped over elbows.
  Junction render verified — the track curves continuously.
- **Tunables:** water dial + `--water-style none|lakes|river|ocean|islands`, plus
  `--lakes --islands --causeways --river-width --fords --ocean-depth --ocean-edge
  --villages --roads`; GUI has style combo + water slider + villages/roads.
- Land-awareness everywhere: starts/ore/trees/villages sit on Clear ground only; starts
  fall back to the nearest buildable cell (islands maps).

**⭐ NEXT ARC — THE TRANSITION-MINED COAST WALKER (Luke's "train on existing maps" idea):**
the 3x3 block approach cannot do watery quarter-turns (the sh set lacks them in 2 of 4
quadrants — root cause of the island corner blemishes and why the river is straight, not
meandering). Ground truth from scm03ea shows hand maps chain the LARGER diagonal pieces at
cell offsets (sh52→sh03→sh49 etc.). `TransitionMiner` (shipped) reconstructs piece
instances from any map's template grid and accumulates (from,to,offset,count) transitions;
`TransitionMinerTests.MinesShoreIdiomsFromTheOfficialCorpus` (oracle-tier) mines all 230
official maps. **FIRST CORPUS RUN (2026-09-01): 214/230 maps contribute, 8,404 distinct
transitions.** KEY FINDING: official shores are dominated by the `wc` WATER-CLIFF family
(rocky coastlines — top idiom wc02→wc03 @2,1 ×149; dense 2-cell chains), not the sandy
`sh` beaches (which chain too: sh53→sh54 @0,3 ×89 vertical runs). The walker should learn
per-family sub-graphs (wc coasts, sh beaches, rv rivers, d roads) and offer coast
flavor (cliff vs beach) as a tunable. BUILD NEXT: a coast walker that plans closed loops/paths through the mined
transition graph (A* over piece+position states) → organic lakes, meandering rivers,
proper island corners, and then the cliffs setting Luke asked for (rf rock-face family,
same mined-transition treatment) plus richer road curves.

**Deck deployed this morning** (08:26, retry loop over hotspot; smoke-tested incl.
`generate` on-Deck). The terrain suite is NOT yet deployed to the Deck — redeploy
(`DECK_HOST=deck@<deck-ip> ./deploy-deck.sh`) when Luke wants it there.

## Previous resume block (2026-09-01, overnight session)

**WALKER CHANGE FULLY VERIFIED:** the b8dbe89 walk_frames change is green on every tier —
CLI 23, App, Shell, fast Core 108, full oracle 372/372 (16 min). The pending-verification
note from the previous session-end is closed.

**LUKE'S UI FEEDBACK ROUND (before bed) — SHIPPED (8c8be06):**
- **Palette search box** (`PaletteSearch` above the tool tabs): narrows every palette at
  once, matching display name OR INI name (`PaletteFilter` in Shell — headless-tested;
  `PaletteItem` grew `IniName`). Group headers survive only with entries; a surviving
  selection keeps its brush. TRAP FIXED with it: `SelectedWaypoint` was the ListBox
  index — filtered lists broke the mapping; it now parses the row's leading number.
- **Scrollable top tab strip**: the nine tool tabs sit in one horizontally scrollable
  strip (TabControl retemplated: ScrollViewer + horizontal StackPanel items panel,
  compact TabItem style) instead of wrapping into a block in the 220px sidebar.
- Luke also 100%-approved the interaction scheme (right-click deselect / eraser toggle /
  wheel zoom / WASD pan) — treat it as settled, extend rather than rework.

**⭐ REAL BUG FOUND: `plugin.Initialize()` was never called.** The fork's LoadNewPlugin
calls it between CreatePlugin and map load; our EditorSession skipped it, so the base
RULES.INI stat layers and the team-color XML never loaded — every unit/building rendered
UNREMAPPED (no house colors) on desktop and Deck since day one. The oracle never caught it
because our own probes (RenderProbe/RoundTripProbe/ObjectProbe in the fork's tools/probes)
skip Initialize the same way. Fix: `EditorSession.New/Load` now run Initialize (+
`Map.FlagColors = GetFlagColors()`, fork order) and surface its errors; all three probes
patched to match; oracle fixtures REGENERATED (renders + saves + saves-official; the
fork sweep round-trips all 31 shipped maps byte-exact WITH Initialize, and our 261-map
save oracle stays byte-identical). Found via TDD on the ghost preview:
`BrushPreviewTests.UnitPreviewRemapsToThePlacementHouse` (Greece vs USSR pixels) was the
red test. Render-oracle blend bound widened 3→5 (team-color remap adds a truncating
premultiply pass on the mono side; the strict outside-partial-alpha invariant still
exact). **SESSION-END: EVERY tier green on the committed tree — Core+oracle 378/378,
Shell 83, App 31, CLI 24.** Commits: 8c8be06 search+tabs, c9cc6a9 Initialize, 22ed7cd
generator, 2fb2e97 ghost+dialog; fork repo 77fc58a probes. main is 56 ahead of origin —
pushing has not been part of this repo's flow, left for Luke.

**GHOST POLISH SHIPPED:** the placement ghost is now a live render —
`MapDocument.RenderBrushPreview(type)` renders the brush type at the current tile size
through the renderer's own preview path (`IsPreview` alpha, placement-house remap;
buildings/units/infantry/terrain/overlay/smudge; templates return null — their thumbnails
are already exact). The App caches one preview per (type, house, scale); thumbnail
fallback keeps the old dimmed-stretch look. `BrushPreviewTests` + updated ghost UI test.

**RANDOM MAP GENERATOR SHIPPED (Luke's stretch-goal request):**
`Headless/MapGenerator.cs` — deterministic skirmish synthesis: best-candidate-spaced
player starts, value-noise tree cover (budgeted under `GameInfo.MaxTerrain`, clump cores
fill first so capped budgets give solid forests), an ore field beside every start, gem
patches between neighbours; vanilla types only, placed through the brush guard paths.
`cncmap generate <out> [--theater] [--seed] [--players] [--trees 0..1] [--ore 0..1]`;
GUI: New… dialog "Random skirmish fill" checkbox (seed/players/trees/ore) →
`MapDocument.NewRandomMap` (fill is starting state — undo history empty).
`MapGeneratorTests` (5: byte-identical same seed, spacing/bounds, density dials, validate+
save+reload, player clamp) + CLI + headless dialog tests. Verified visually by rendering a
generated map. NOT YET: water/lakes (needs the shore-tile matching problem — deliberate
v1 cut), TD generate (RA-shaped resource names work, TD untested).

**Deck is STALE tonight by Luke's instruction** ("overnight, work on linux; tomorrow
morning I'll wake deck again for the latest build") — when the Deck is up in the morning:
md5-check the adjacent DLL, push `build/remaster/Vanilla_RA/mapeditor.json` if the mod
session's manifest drifted, and `DECK_HOST=deck@<deck-ip> ./deploy-deck.sh`.

Blossom-tree mature-frame thumbnail: WON'T DO — `FrameOffset` drives map rendering too,
and frame 0 (young tree) is what the game shows on placement; a thumbnail-only frame
would need a new manifest field for a cosmetic nicety.

## Previous resume block (2026-08-31, end of the trigger-arc session)

**The trigger arc SHIPPED steps 1–3 (2026-08-31 overnight, all committed on main):**
1. ~~The structured event/action parameter-type table~~ DONE: `TriggerArgType` enum
   (`Model/TriggerArg.cs`) + per-game tables (`RedAlert/TriggerArgTypes.cs`,
   `TiberianDawn/TriggerArgTypes.cs`, SS inherits TD), exposed through six new IGamePlugin
   members (GetEventArgType / GetActionArgType / GetArgOptions / GetArgRange /
   CoerceEventArg / CoerceActionArg). Full 33-event/37-action RA mapping pinned in
   `TriggerArgTypesTests` against the fork's dialog switches. Coercion asymmetries pinned
   deliberately: RA no-arg EVENTS blank Data+Team, no-arg ACTIONS leave them; TD no-arg
   events blank Data only; matched team refs take the list's casing, trigger refs keep
   their own.
2. ~~The mission-pattern generators~~ DONE: `Headless/MissionSpec.cs` (Newtonsoft, //
   comments OK, flat pattern list) + `Headless/MissionExpander.cs` → `cncmap
   expand-mission <map> <spec.json> --out <path>`. v1 patterns win/lose/reinforce/
   attack-wave (times in game TIME units = tenths of a minute) + `raw` rows parsed by
   `GamePluginRA.ParseRawScriptRows` (reuses the private load path; index refs resolve
   within the pattern's own rows). All-or-nothing: build errors or CheckTriggers fatals →
   nothing committed, CLI writes nothing. Grounded against scu01ea.ini (extracted from
   MAIN.MIX → general.mix — the workspace's ra_mix_extract.py can NOT read the Remastered
   MAIN.MIX; our own MixFile can).
3. ~~Trigger GUI panel~~ DONE: `MapDocument.BeginTriggerEdit`/`BeginTeamTypeEdit`
   interactive sessions (working copy open across a dialog's life, Commit = one undo
   step, Cancel = no trace; EditTriggers/EditTeamTypes now wrap them),
   `Shell/TriggerArgPresenter` (headless Update*Controls: coerce then say
   None/Number/DataList/NameList + options/range/value), and Avalonia `TriggersWindow` +
   `TeamTypesWindow` off the toolbar. Event 2 hides+resets outside multi-event styles.
   Teamtype dialog first pass: flags/numbers/house/trigger link + plain class & order
   rows; the ORDER ARGUMENT is a raw number with an ArgType hint line — a per-ArgType
   value control (waypoint list, options dropdown) is the known polish gap.

4. ~~Docked tool panels + dirty-cell rendering~~ BOTH DONE (same session): `Render()` keeps
   a cached bitmap and repaints only touched cells via the renderer's location-set (dirty
   set expanded 1 cell — Overlay self-heals neighbors unjournaled); invariant pinned:
   incremental render == full render pixel-exact (`DirtyCellRenderTests`). Left dock is now
   tool TABS (Terrain / Overlay / Cell trig. / Waypoints); routing stays selection-based,
   one brush across all four palettes. Cell-trigger brush (fork guards: empty cell only,
   cell-eligible triggers only, stroke-batched) + waypoint brush (one undo step per move,
   click-only placement) ship with their indicator layers auto-toggled. NOTE:
   `CellGrid[a,b]` is **[y,x]** — use the Point indexer in tests.
5. ~~Teamtype order-argument value controls~~ DONE: `TriggerArgPresenter.ForTeamMission`
   (fork's MissionItemControl switch); the dialog's order row shows waypoint list /
   options dropdown / ranged spinner per `TeamMissionArgType`.

**OBJECT TOOLS ALSO SHIPPED (same session, commits 6ccf114 → 3b81a70): every fork tool
family now has a brush.** Terrain (trees/rocks through the occupier set; occupy masks
needn't claim the origin cell — erase from an OCCUPIED cell), units (fork defaults:
toolbar placement house, 256 strength, north, default mission), infantry (InfantryGroup
of five stops, one man per placement, group appears with the first man and leaves with
the last), buildings (map auto-manages bibs; eaten hand-placed smudge and wall-overlay
restored on undo; BasePriority -1 — rebuild-base plumbing not started), and smudge
(`MobiusCore/Model/SmudgeEdit.cs`, full fork port incl. multi-cell bibs + attached-bib
protection + RestoreNearbySmudge). All placements undoable, all pinned to keep
incremental rendering pixel-identical, and `PlacedObjectSaveTests` pins that
editor-CREATED objects survive save/reload. Tool tabs: Tiles / Terrain / Overlay /
Buildings / Units / Infantry / Smudge / Cell trig. / Waypoints + a toolbar House combo.

**PROPERTY EDITING + POLISH SHIPPED (2026-08-31 morning, commits a6b191c → 969a5a6):**
- ~~Object property editing~~ DONE: brushless left click selects the object under the cell
  (sub-cell aware for infantry); a docked properties panel edits it with the fork's
  ObjectProperties rules (`Shell/ObjectPropertiesPresenter` — aircraft never get triggers,
  buildings gate house/strength/direction/trigger behind IsPrebuilt, turret-only direction,
  RA extras with NormalizeBuilding invariants). One undo step per change via CloneDataFrom
  snapshots; the panel drops the selection when undo retires the object.
- ~~Sub-cell infantry stops~~ DONE: place/erase/select use `ClosestStoppingTypes` over the
  pointer's 24x24 in-cell position.
- ~~Trigger dialog polish~~ DONE: Check button (CheckTriggers over the working list,
  results in-dialog), filter box (name/house/event/action match), teamtype order rows
  update in place.

**DRAG-MOVE + BASE PRIORITIES + DECK DEPLOY SHIPPED (2026-08-31 while Luke away,
commits bc9bbd3 → 1309629):**
- ~~Drag-moving placed objects~~ DONE: hold the brushless selection click, release on the
  target cell — one undo step, blocked moves change nothing, buildings carry bibs and give
  back eaten smudge, infantry land in the pointer-closest stop.
- ~~Rebuild-base priority editor~~ DONE: fork's AdjustBuildPriorities ported — base
  priorities stay consecutive 0..n-1 through edits, base-leaves and erases; undo restores
  every affected building's priority via a before/after priority map on the undo step.
- ~~Per-control tooltips~~ RESOLVED N/A: the fork's OWN RA plugin returns null from
  TriggerEventInfo/TriggerActionInfo (only TD has the description tables) — our null stubs
  are fork-faithful; RA's useful hover content is TriggerSummary, already shown inline.
- **STEAM DECK DEPLOYED (2026-08-31): `deploy-deck.sh`** publishes self-contained linux-x64
  editor+CLI and rsyncs to Luke's Deck (`~/cnc-map-editor/`, desktop-mode
  `run-editor.sh` auto-loads the deployed TF mod, `--no-mod` opts out). Verified ON the
  Deck: deployed CLI loaded a TF CustomMaps .mpr with the deployed mod's manifest. Deploy
  is CURRENT as of accddb2 (drag-move, base priorities, New maps) — REDEPLOY
  (`DECK_HOST=deck@<deck-ip> ./deploy-deck.sh`) after further changes; the Deck comes
  online intermittently. **GAME MODE (Luke's request, 2026-08-31): "C&C Map Editor" is a
  Non-Steam Game on Luke's Deck user (<steam-id>)** — added via `steamos-add-to-steam` on a
  `.desktop` entry (`~/.local/share/applications/cnc-map-editor.desktop`) because that
  registers through the LIVE client: editing shortcuts.vdf directly requires a Steam
  restart and is clobbered if Steam is running (a game was in progress at the time).

**NEW MAPS SHIPPED (accddb2):** `EditorSession.New` + GUI New… theater picker + `cncmap
new <out> [--theater X]` (scaffolds 2 player-start waypoints — the game REFUSES to save a
skirmish map without them, and plugin.Save writes NOTHING on validation failure, which
`MapDocument.Save` now surfaces as an error instead).

**MAP SETTINGS SHIPPED (ee183f4):** Settings… dialog edits [Basic] + briefing as one undo
step (`MapDocument.EditMapSettings`); the SoloMission flag flips the save rules (Home
waypoint instead of 2 player starts — pinned). THEATER FACTS: the core defines 8 RA
theaters but only Temperate/Snow/Interior are real — Winter/Desert/Jungle/Barren/Cave are
`IsModTheater` CnCNet extras with no Remastered art (TD: Desert/Temperate/Winter real;
Jungle/Snow/Caribbean extras). The New dialog filters to `!IsModTheater`. Deck deploy
current as of ee183f4.

**DECK LAG FIX (b6d569e, after Luke reported "really slow and laggy"):** every op was
raw-copying the whole map bitmap twice + allocating a fresh GPU frame (2×64MB + 4096px
texture upload per painted cell at the old fixed 25% zoom). Now: `MapDocument.
UpdateRenderCache(out dirtyPixels)` exposes the cache + changed region; the window keeps
ONE reused WriteableBitmap, copies only that region, InvalidateVisual; fresh maps open
FITTED to the viewport (Deck = 1/16 scale, 16× smaller surface), first render deferred
until layout. **VERIFIED LIVE ON THE DECK IN GAME MODE** (Luke authorized remote runs):
launched via `steam steam://rungameid/13165712167015546880` (shortcut appid 3065381238),
screenshot via `gamescopectl screenshot <path>` — TF map rendered fitted at 6.3%, palettes
+ status live. REMAINING KNOWN SLOWNESS: session startup ≈15-20s (MEG/archive load, same
cost as CLI) — a splash/async load is the follow-up if it bothers.
TRAP: `pgrep -f "reaper SteamLaunch"` over ssh matches its own command line — use
`pgrep -af` and eyeball, or exact names.

~~Async session startup~~ DONE (03c9e95): session + map loads run off the UI thread behind
status lines; the window paints immediately (verified live: fully interactive UI 4s after
Game Mode launch). Deck deploy current as of 03c9e95.

**FIRST UI FEEDBACK ROUND (Luke, from the Deck, 2026-08-31 evening — commits accddb2…8d2cd83):**
Luke: New→Snow froze a long time (→ New now creates on a background thread; first use of
a theater loads its tileset, that was the cost); "the rest feels snappier already" (lag
fix confirmed on-device); palettes were bare INI names with no preview and placement was
blind (→ palettes now show each type's rendered thumbnail + display name via
`Shell/PaletteItem` + `App/PaletteEntry`; templates label as `code (W×H)`; hovering with
a brush shows a footprint-sized ghost of the selected type snapped to the hovered cell,
plain highlight box for cell-trigger/waypoint brushes). Palette thumbnails verified by
Deck screenshot. Deck deploy current as of 8d2cd83.

**LIVE FEEDBACK ROUNDS 2-4 (2026-08-31 late evening, Luke testing on desktop via
editor.sh — commits bcf804d, 38ba086; crash fix 071dbae):**
- 100% zoom CRASHED the Deck (SIGABRT in journal: 16384² = 1 GB bitmap) → **viewport
  rendering** past a 4096² surface budget: `MapDocument.RenderBlock(cellBlock)` renders
  only the cells around the viewport (pixel-identical to the full render's crop within 1
  channel unit of Skia transform rounding — tolerance-1 in the test), positioned inside a
  full-size panel so scrollbars span the map; pointer handling moved to the panel
  (map-absolute coords in both modes).
- Interaction redesign per Luke: RIGHT CLICK DESELECTS (brush, eraser, selection);
  erase = toolbar **Eraser toggle** + left click/drag (brush picks the category, active
  tab when no brush; red ghost box). Wheel zooms without modifier, pivoting on the
  viewport center; WASD/arrows pan (unless an input control has focus); grid splitters
  resize both sidebars; playable-bounds cyan indicator (map edge ≠ boundary); New… takes
  a playable size (centered on the fixed grid) and shows progress IN the dialog (the main
  overlay sat hidden exactly behind it); dialogs open CenterOwner.
- Palettes group with headers: Allies/Soviets (vanilla owner houses), GDI (mod)/Nod (mod)
  from TF's GoodGuy/BadGuy manifest owners, ts- name prefix → TS GDI (mod); Civilian,
  Misc; Resources leads Overlay (ore/gems/tib) and Terrain (ore mine, blossom trees).
  Headers unselectable.
- Bugs from screenshots: raw TEXT_ overlay labels (EditorSession never wired the fork's
  `AddMissing` text patches; RA also needed TEXT_OVERLAY_TIBERIUM — vanilla RA has no
  Tiberium, TF does) and white-square placements (palette offered overlays with no
  theater art — now `ExistsInTheater`-filtered). NOTE: already-placed white tib01 squares
  on saved maps still render white (the map really holds them); eraser with a resource
  brush removes them.

**MANIFEST BUILDINGS DRIFT CLOSED (2026-08-31, Luke: "No TS buildings?"):** the mod's
`editor_manifest.py` BUILDINGS table now runs to id 136 — all 25 buildings added since the
seed (TS tree, faction-split yards/factories/helipads), committed on the mod repo's
`drop-pods` branch (a000ce6a) with sizes/occupancy re-verified against the bdata.cpp ctors
(the defines.h enum comments were STALE: TSPROC is 4×3, TSWEAP 5×3). None have vanilla
text ids, so the manifest grew an optional `display_name` (editor: parse + NameOverride;
one of text_id/display_name required). TRAP FIXED: a rules pass reset `NameOverride=null`,
wiping manifest names — types now carry `DefaultNameOverride` and resets restore it (and
`BuildingType.Clone()` now copies both). Grouping: mod types owned by a vanilla side
(afact/sweap…) group under Allies/Soviets, not the mod bucket. Deck: new manifest pushed
(md5-verified, adjacent DLL confirmed = local build), editor redeployed.

**UNITS DRIFT ALSO CLOSED (2026-09-01, editor commit b8dbe89):** 14 vehicles (ids 37–51:
TS wave + the four split MCVs — SMCV 40 and AMCV 43 were missing from the original list;
TSMDIV 49 is a purchase token, deliberately absent). Vessels and aircraft turned out to
already be in the manifest. The walkers needed a real feature: manifest `walk_frames`
(TSTITN/TSSMEC 8 facings × 12, TSHMEC 32 × 8) — walker tilesets pack facing BLOCKS of
walk stages (unit.cpp gait contract; TSTITN's shared-image turret block at 96–127), and
the renderer now multiplies the facing index by the stride (`WalkerFrameTests` pins east
= shape 72/192). NOTE: Luke's mod-repo session swept the 14 uncommitted vehicle entries
into its own commit 691e3db6 ("Pod dome...") on main — content landed, just not under its
own commit. SESSION-END STATE: core fast + full Shell tiers green with the walker change;
CLI + App tiers and a final oracle run were NOT yet re-run after it (walker guard is
`WalkFrames > 1`, vanilla types 0 → no-op, so low risk); Deck still has the 28-unit
manifest and the pre-walk_frames editor — push `build/remaster/Vanilla_RA/mapeditor.json`
(md5-check the adjacent DLL first; Luke's session deployed a new DLL 2026-08-31 night)
and `./deploy-deck.sh`.

Next candidates (no committed order):
- More UI feedback from Luke as he uses it (desktop editor.sh always builds fresh).
- Ghost polish: live semi-transparent RENDER preview (fork-style) instead of the
  thumbnail stretch. Blossom-tree thumbnail could show the mature frame (frame_offset).
- Random map generator — Luke asked 2026-08-31 (stretch goal). Nothing exists in the
  fork to port; would be our own feature (terrain synthesis onto the template tables +
  resource/start-point seeding, deterministic via DeterministicRandom).
- TD mission patterns for `expand-mission` — agreed LOW priority (Luke, 2026-08-31:
  feature-completeness only; defer until a real TD authoring need appears).
Full oracle tier re-verified green mid-session (363/363, 14m50s) after the IGamePlugin
additions and `ParseRawScriptRows`, and again at session end after SmudgeEdit landed.

## Order of work for the next session

1. ~~The renderer spike.~~ PASSED 2026-08-30.
2. ~~Scaffold the headless CLI~~ STARTED 2026-08-30: `MobiusCore/Headless/EditorSession` +
   `MobiusCli` (`cncmap info|render|save`, `--game` autodetected from Steam, `--mod` repeatable
   and ordered). Save path is **byte-identical to the mono editor's saves on all 31 CustomMaps**
   (`SaveRoundTripTests`, oracle in `oracle/saves/`). `OfficialMaps.Extract` pulls the official
   skirmish maps out of `MAIN.MIX → general.mix`: **230 files** (130 numeric + 100 letter-coded
   `scmd0`–`scmm9`), not the 124 the display list shows; **all 230 round-trip byte-identical**
   to the mono editor's saves (`oracle/saves-official/`, ~12 min, oracle tier). `validate`
   distinguishes notes (legacy conversions) from problems (lost content, blocking checks).
   Still to add: query/mutate commands.
3. Mod profiles + manifest format. **DECIDED (Luke, 2026-08-30 evening): no `[MapEditor]`
   section in saves — the editor computes "vanilla-safe / needs mod X" from map content, and
   the 261-map byte-exact save oracle stays pristine. And the manifest seam comes before more
   GUI: mod tables move from compiled-in C# to mod-build-time data (`mapeditor.json`), TF being
   the first mod that ships one.** **THE MANIFEST SEAM SHIPPED 2026-08-31 (overnight):** the
   four compiled `*TF.cs` tables are DELETED; a mod ships `mapeditor.json` beside `ccmod.json`
   (schema: `docs/mapeditor-json.md`, format 1 — buildings/units/infantry/templates; templates
   carry no theatre data, availability stays tileset-resolved). Editor side:
   `Headless/ModManifest` (never-throwing parser, per-entry skip + warning), `ModTypeFactory`
   (fresh instances per plugin; merge = vanilla order then (load order, id), units grouped
   vehicle/aircraft/vessel, first-loaded-wins collisions), `Globals.TheModManifests` keyed
   **per game** (an RA and a TD session coexist in-process — a single slot cost 33 oracle
   tests before `ModManifestSessionTests` pinned it). TF side:
   `scripts/editor_manifest.py` in the mod repo generates the manifest — buildings/units/
   infantry as reviewed embedded tables, templates derived from `td_ra_tile_map.json` + the
   **fork's TD `TemplateTypes.cs`** (proven provenance of the old generated table, quirks and
   all: rv13's comma, sh27 over-length, sh51 zeros, clear1 as ordinary 4x4). Field-level
   parity with the compiled tables was proven pre-deletion (`ModManifestParityTests`' first
   revision, in git history); the full oracle tier is the permanent proof. `cncmap info` /
   `validate` now report `requires mods: <names>` vs `vanilla-safe` from placed content
   (`ModSource` provenance on the four type classes). The oracle also flushed out a
   **pre-existing cross-game session bug**: theater probes (smudge availability, template
   tiles) go through `Globals.TheArchiveManager`, which whichever session's CTOR ran last
   owned — so an RA load after a TD load checked `cr1.tem` against TD-desert archives and
   silently dropped scm06ea's five craters from the save (order-dependent: only visible in a
   full-suite run). Fix: `EditorSession.Load` re-points the session-scoped globals (archive /
   team-color / game-text managers) the way it already re-pointed the tileset manager —
   the loading session owns the process globals. Pinned by `ModManifestSessionTests`. NOTE: the manifest ships TF's
   editor-known types — the DLL's drifted extras (TDGFACT/TDNFACT/TSPOWR, the TS tree,
   TDNMCV/TDGMCV…) and the `building-upgrades` branch's new types are the data follow-up in
   `editor_manifest.py`. Map remembering its profile: dead by decision (content-derived).
   ~~Lossless loading of unknown entities~~ DONE 2026-08-30:
   `Map.UnknownEntries` keeps unknown structures/units/infantry/aircraft/ships/terrain/smudge
   verbatim and the RA save writes them back after the known entries (`LosslessLoadTests`);
   `cncmap info` lists them. Not yet covered: `[OVERLAY]` text entries, unknown trigger/team
   references, TD plugin.
4. The Avalonia shell with triggers designed in. STARTED 2026-08-30: `MobiusEditor.Shell`
   (headless view-model layer, `MapDocument`: open / render at scale / cell hit-test / describe /
   save; tested without a window) + `MobiusEditor.App` (Avalonia 12, net8): open dialog, zoom
   (buttons + Ctrl+wheel), scrollable map canvas, cell status line, save-as that refuses to
   overwrite the open map. Verified with Avalonia headless UI tests (`MobiusEditor.App.Tests`,
   xunit v3): the window opens a map from its arguments and its painted frame matches the CLI
   render pixel-mean for pixel-mean — never launched on the desktop. **EDITING CORE STARTED
   2026-08-31:** `TemplateEdit`/`OverlayEdit` in MobiusCore port the fork's tool semantics
   headlessly (row-major stamps, masked-icon skip, theater-unavailable all-false-mask no-op,
   clip at edges, group/random resolution via injected `DeterministicRandom`, wall/resource
   category guards — the Overlay grid self-heals adjacency icons and resource density on
   assignment). `MapDocument` gains PlaceTemplate/EraseTemplate/PlaceOverlay/EraseOverlay with
   per-stroke undo/redo over the already-ported `UndoRedoList` (BeginStroke/EndStroke batches
   a drag into one step). Invariant pinned: edits + undo leave a save byte-identical.
   **`cncmap edit` SHIPPED** (ordered `--place <tile>@<x>,<y>` / `--erase` / `--place-overlay`
   / `--erase-overlay` ops, never overwrites its input, theater-unavailable template = error
   not silent no-op) and the **first GUI brush SHIPPED**: theater-filtered template palette
   (docked left), left-click/drag paints with stroke batching, right-click erases the
   footprint, Ctrl+Z/Ctrl+Y + toolbar Undo/Redo — proven by headless pointer/keyboard tests
   (`PaintingTests`), still never launched on a desktop. Known perf debt: every op re-renders
   the whole map bitmap; fine at 128x128, wants dirty-cell rendering before bigger brushes.
   **Overlay/wall/resource brushes SHIPPED in the GUI** (second palette, one active brush at
   a time, same category-guarded core ops as the CLI). **TRIGGER FOUNDATION STARTED
   2026-08-31:** `TriggerEditor`/`TeamTypeEditor` in MobiusCore port the fork's dialog
   semantics headlessly — working copy + rename ledger, the fork's name invariant ladder
   (non-empty / length cap / not "None" / INI-safe / case-insensitively unique), add/clone/
   remove/rename with in-list action-reference rewriting, one-shot Commit through the
   already-ported `Map.ApplyTriggerNameChanges` / `ApplyTeamTypeRenames` + cleanup sweeps,
   committed list sorted (saves write trigger/team references as LIST INDICES — order is
   file format). Not yet: undo integration into MapDocument, a trigger GUI, the structured
   event/action parameter-type table (lift from `GetEventString`/`GetActionString` + the
   fork's `Update*Controls` coercion switches), and the mission-pattern GENERATORS (pure
   functions, spec in → raw trigger/teamtype rows out). **SPEC FORMAT DECIDED (Luke,
   2026-08-31): JSON** — the toolchain already speaks Newtonsoft everywhere, `//` comments
   are tolerated for inline design notes, and flexibility comes from the spec's shape, not
   the format: a flat pattern list (new patterns = new generator functions, never format
   changes) plus a `raw` escape hatch of literal trigger/teamtype rows, so the spec's floor
   is the raw format itself. Expansion is ONE-TIME scaffolding via a cncmap command (tweak
   in the editor afterwards; no two-way sync). Next: those, plus docked tool panels.

Open shim gaps to close as they are hit: `RotateFlip` rotations, sub-byte indexed writes,
text metrics are approximate (annotation layers only), `Region.Exclude` on infinite regions.

Current blocker if you go back to the existing editor first: tool dialogs never become visible.
Diagnosis and the prime suspect are at the top of `NATIVE_PORT_HANDOVER.md`.

## Backlog

- ~~Unlisted official maps~~ CORRECTED (Luke, 2026-08-30 evening): the 124-entry `[Missions]`
  section is a legacy *name table*, not the Remaster's roster — the game's skirmish list already
  offers the letter-coded Aftermath maps ("C&C" among them), and CONFIG.MEG ships tile patches
  for them. All 230 files are game content. The contact sheet stands as a catalogue of the pool
  (curation reference + editor fixtures), not as hidden content to surface.
- Generalise the fork's RenderProbe to TD so TD rendering gets an oracle, not just eyeballs.
