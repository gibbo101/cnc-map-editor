using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using MobiusEditor;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Render;

namespace MobiusCli
{
    public static class Commands
    {
        private static string MapArg(Invocation inv)
        {
            if (inv.Positional.Count < 1) throw new ArgumentException("a map path is required");
            return inv.Positional[0];
        }

        /// <summary>Saves the map, or throws with the reason when it breaks the game's rules for a map; then nothing is written.</summary>
        private static void WriteMap(IGamePlugin plugin, string outPath)
        {
            if (plugin.Save(outPath, FileType.INI) > 0) return;
            throw new ArgumentException("the map can't be saved: " + plugin.Validate(FileType.INI, false, false)?.Trim());
        }

        public static int Info(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            IGamePlugin plugin = session.Load(mapPath, out string[] errors);
            Map map = plugin.Map;
            o.WriteLine("file: " + mapPath);
            o.WriteLine("game: " + plugin.GameInfo.GameType);
            o.WriteLine("name: " + map.BasicSection.Name);
            o.WriteLine("theater: " + map.Theater.Name);
            o.WriteLine($"size: {map.Metrics.Width}x{map.Metrics.Height}");
            o.WriteLine($"bounds: {map.Bounds.X},{map.Bounds.Y} {map.Bounds.Width}x{map.Bounds.Height}");
            o.WriteLine("templates: " + map.Templates.Count());
            o.WriteLine("overlay: " + map.Overlay.Count());
            o.WriteLine("smudge: " + map.Smudge.Count());
            o.WriteLine("terrain: " + map.Technos.Select(t => t.Occupier).OfType<Terrain>().Count());
            o.WriteLine("buildings: " + map.Buildings.Select(b => b.Occupier).OfType<Building>().Count());
            o.WriteLine("units: " + map.Technos.Select(t => t.Occupier).OfType<Unit>().Count());
            o.WriteLine("infantry: " + map.Technos.Select(t => t.Occupier).OfType<InfantryGroup>().Sum(g => g.Infantry.Count(i => i != null)));
            o.WriteLine("triggers: " + map.Triggers.Count);
            o.WriteLine("teamtypes: " + map.TeamTypes.Count);
            o.WriteLine("waypoints: " + map.Waypoints.Count(w => w.Cell.HasValue));
            List<string> requiredMods = RequiredMods(map, session);
            o.WriteLine(requiredMods.Count == 0 ? "requires mods: none (vanilla-safe)" : "requires mods: " + string.Join(", ", requiredMods));
            WriteEntries(o, "unknown entries", map.UnknownEntries.Where(u => !u.IsKnownContent).ToList());
            WriteEntries(o, "hidden entries", map.UnknownEntries.Where(u => u.IsKnownContent).ToList());
            o.WriteLine("load errors: " + errors.Length);
            foreach (string e in errors) o.WriteLine("  " + e);
            return 0;
        }

        /// <summary>
        /// Exit 0 when the map would save cleanly with nothing lost: unknown entries and blocking
        /// checks are problems (exit 1); load-time conversions of legacy content are notes only.
        /// </summary>
        public static int Validate(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            IGamePlugin plugin = session.Load(mapPath, out string[] notes);
            int problems = 0;
            string warnings = plugin.Validate(FileType.None, false, true);
            if (!string.IsNullOrWhiteSpace(warnings)) notes = notes.Append(warnings.Trim()).ToArray();
            foreach (string n in notes) o.WriteLine("note: " + n);
            List<string> requiredMods = RequiredMods(plugin.Map, session);
            // Needing a mod is not a problem while the mod is active; without it the map's
            // content would already fail as unknown entries below.
            if (requiredMods.Count > 0) o.WriteLine("note: requires mods: " + string.Join(", ", requiredMods));
            foreach (UnknownEntry u in plugin.Map.UnknownEntries.Where(u => !u.IsKnownContent)) { o.WriteLine("unknown: " + u); problems++; }
            if (plugin.Map.Metrics.Width > MobiusEditor.RedAlert.Constants.MaxSize.Width && session.BigGridMod == null)
            {
                o.WriteLine($"problem: the map is on the {plugin.Map.Metrics.Width} grid (NewINIFormat=4), and no loaded mod declares it; the stock game can't load it.");
                problems++;
            }
            string blocking = plugin.Validate(FileType.INI, false, false);
            if (!string.IsNullOrWhiteSpace(blocking)) { o.WriteLine("blocking: " + blocking.Trim()); problems++; }
            string suffix = notes.Length == 0 ? "" : $" ({notes.Length} note(s))";
            o.WriteLine(problems == 0 ? "ok" + suffix : problems + " problem(s)" + suffix);
            return problems == 0 ? 0 : 1;
        }

        /// <summary>
        /// Applies the command line's operations in order and saves to --out (never the input).
        /// An operation that can't be applied is an error, and nothing is written.
        /// </summary>
        public static int Edit(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            string outPath = inv.Option("out") ?? throw new ArgumentException("edit needs --out <path>");
            if (string.Equals(System.IO.Path.GetFullPath(outPath), System.IO.Path.GetFullPath(mapPath), StringComparison.Ordinal))
            {
                throw new ArgumentException("--out must differ from the input map; edit never overwrites its input.");
            }
            IGamePlugin plugin = session.Load(mapPath, out _);
            MapEditor editor = new MapEditor(plugin, o);
            int ops = 0;
            foreach (KeyValuePair<string, string> op in inv.Sequence)
            {
                if (editor.Apply(op.Key, op.Value)) ops++;
                else if (!ProfileOptions.Contains(op.Key)) throw new ArgumentException("unknown option --" + op.Key);
            }
            WriteMap(plugin, outPath);
            o.WriteLine($"{ops} operation(s) applied; wrote {outPath}");
            return 0;
        }

        /// <summary>
        /// Creates a fresh empty map and writes it to the given path (refusing to overwrite).
        /// Two player-start waypoints are scaffolded at opposite corners of the bounds so the
        /// map satisfies the game's save rules immediately; move them in the editor.
        /// </summary>
        public static int New(Invocation inv, EditorSession session, TextWriter o)
        {
            if (inv.Positional.Count < 1) throw new ArgumentException("new needs an output path: cncmap new <out> [--theater <name>] [--grid 256]");
            string outPath = inv.Positional[0];
            if (File.Exists(outPath)) throw new ArgumentException("refusing to overwrite existing file " + outPath);
            string grid = inv.Option("grid", "128");
            if (grid != "128" && grid != "256") throw new ArgumentException("--grid is 128 or 256");
            IGamePlugin plugin = session.New(inv.Option("theater"), out string[] notes, grid == "256");
            foreach (string n in notes) o.WriteLine("note: " + n);
            Map map = plugin.Map;
            Waypoint[] starts = map.Waypoints.Where(w => w.Flags.HasFlag(WaypointFlag.PlayerStart)).Take(2).ToArray();
            map.Metrics.GetCell(new Point(map.Bounds.Left + 2, map.Bounds.Top + 2), out int first);
            map.Metrics.GetCell(new Point(map.Bounds.Right - 2, map.Bounds.Bottom - 2), out int second);
            starts[0].Cell = first;
            starts[1].Cell = second;
            WriteMap(plugin, outPath);
            o.WriteLine($"new {plugin.GameInfo.GameType} map, theater {map.Theater.Name}, bounds {map.Bounds.Width}x{map.Bounds.Height}; wrote {outPath}");
            return 0;
        }

        /// <summary>Makes a Red Alert map of a Tiberian Dawn one, for a mod that has Tiberian Dawn's theatres and types.</summary>
        public static int ConvertTiberianDawn(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            string outPath = inv.Option("out") ?? throw new ArgumentException("convert-td needs --out <path>");
            if (File.Exists(outPath)) throw new ArgumentException("refusing to overwrite existing file " + outPath);
            bool nod = PlayersAreNod(inv);
            Point? at = At(inv);
            if (session.GameType != GameType.RedAlert) throw new ArgumentException("convert-td makes a Red Alert map; leave out --game-type TD");
            IGamePlugin plugin = TiberianDawnImport.Convert(session, mapPath, nod, out string[] notes, at);
            foreach (string n in notes) o.WriteLine("note: " + n);
            WriteMap(plugin, outPath);
            o.WriteLine($"converted {mapPath} to theater {plugin.Map.Theater.Name}; wrote {outPath}");
            return 0;
        }

        private static bool PlayersAreNod(Invocation inv)
        {
            string side = inv.Option("side", "GDI").ToUpperInvariant();
            return side == "GDI" || side == "NOD" ? side == "NOD" : throw new ArgumentException("--side is GDI or Nod");
        }

        private static Point? At(Invocation inv) => inv.Option("at") is string at ? ObjectSpec.ParsePoint(at) : (Point?)null;

        /// <summary>Adds another map of the same theatre to a Red Alert map, at the given cell, else where the two meet, else in the first empty place.</summary>
        public static int Stitch(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            if (inv.Positional.Count < 2) throw new ArgumentException("stitch needs two maps: cncmap stitch <map> <map to add> --out <path>");
            string addPath = inv.Positional[1];
            if (!File.Exists(addPath)) throw new FileNotFoundException("Map not found: " + addPath, addPath);
            string outPath = inv.Option("out") ?? throw new ArgumentException("stitch needs --out <path>");
            if (File.Exists(outPath)) throw new ArgumentException("refusing to overwrite existing file " + outPath);
            bool nod = PlayersAreNod(inv);
            Point? at = At(inv);
            IGamePlugin plugin = session.Load(mapPath, out _);
            Size size = MapStitch.PlayableSize(addPath);
            MapStitch.Meeting? meeting = at.HasValue ? null : MapStitch.FindMeeting(session, plugin, addPath);
            if (meeting.HasValue) o.WriteLine(meeting.Value.Landmark == null ? "note: both maps show some of the same ground, so the second is laid over the first there"
                : $"note: both maps have one {meeting.Value.Landmark}, so the second is laid over the first there");
            Point corner = at ?? meeting?.Corner ?? MapStitch.FindRoom(plugin.Map, size)
                ?? throw new ArgumentException($"no empty place for {size.Width} by {size.Height} cells; choose one with --at <x>,<y>");
            MapStitch.Add(session, plugin, addPath, nod, corner, out string[] notes, meeting?.Move ?? default);
            foreach (string n in notes) o.WriteLine("note: " + n);
            WriteMap(plugin, outPath);
            Rectangle bounds = plugin.Map.Bounds;
            o.WriteLine($"added {addPath} at {corner.X},{corner.Y}; the playable area is now {bounds.Width}x{bounds.Height} (experimental: check the edges); wrote {outPath}");
            return 0;
        }

        /// <summary>
        /// Expands a JSON mission spec (patterns + raw rows) into the map's triggers and
        /// teamtypes, and saves to --out (never the input). Refused entirely — nothing
        /// written — when any pattern fails to build or the expanded triggers fail the
        /// game's trigger check with fatals.
        /// </summary>
        public static int ExpandMission(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            if (inv.Positional.Count < 2) throw new ArgumentException("expand-mission needs a spec: cncmap expand-mission <map> <spec.json> --out <path>");
            string specPath = inv.Positional[1];
            string outPath = inv.Option("out") ?? throw new ArgumentException("expand-mission needs --out <path>");
            if (string.Equals(System.IO.Path.GetFullPath(outPath), System.IO.Path.GetFullPath(mapPath), StringComparison.Ordinal))
            {
                throw new ArgumentException("--out must differ from the input map; expand-mission never overwrites its input.");
            }
            MissionSpec spec = MissionSpec.Parse(File.ReadAllText(specPath), out string[] specErrors);
            if (spec == null || specErrors.Length > 0)
            {
                throw new ArgumentException("spec problems:\n  " + string.Join("\n  ", specErrors));
            }
            IGamePlugin plugin = session.Load(mapPath, out _);
            if (!MissionExpander.Expand(plugin, spec, out string[] errors, out string[] warnings))
            {
                throw new ArgumentException("expansion refused:\n  " + string.Join("\n  ", errors));
            }
            foreach (string w in warnings) o.WriteLine("warning: " + w);
            WriteMap(plugin, outPath);
            o.WriteLine($"expanded {spec.Patterns.Count} pattern(s): map now has {plugin.Map.Triggers.Count} trigger(s), {plugin.Map.TeamTypes.Count} teamtype(s); wrote {outPath}");
            return 0;
        }

        /// <summary>The options of `edit` that say what to open and where to write, not what to change.</summary>
        private static readonly HashSet<string> ProfileOptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "out", "game", "game-type", "mod" };

        private static void WriteEntries(TextWriter o, string label, List<UnknownEntry> entries)
        {
            o.WriteLine(label + ": " + entries.Count);
            foreach (UnknownEntry u in entries) o.WriteLine("  " + u);
        }

        /// <summary>The mods whose manifests declare the attack targets the map's teams and triggers use.</summary>
        private static IEnumerable<string> TargetMods(Map map, EditorSession session)
        {
            HashSet<long> targets = map.TeamTypes.SelectMany(t => t.Missions)
                .Where(m => m.Mission.Mission == MobiusEditor.RedAlert.TeamMissionTypes.Attack.Mission).Select(m => (long)m.Argument)
                .Concat(map.Triggers.SelectMany(t => new[] { t.Action1, t.Action2 })
                    .Where(a => a.ActionType == MobiusEditor.RedAlert.ActionTypes.TACTION_PREFERRED_TARGET).Select(a => a.Data)).ToHashSet();
            return session.ModManifests.Where(m => m.Quarries.Any(q => targets.Contains(q.Id))).Select(m => m.ModName);
        }

        /// <summary>Distinct mods that supplied the types the map holds, shown or hidden, and the targets it uses, and the mod declaring its grid when it's past 128; empty = vanilla-safe.</summary>
        private static List<string> RequiredMods(Map map, EditorSession session) =>
            map.Templates.Select(t => t.Value?.Type?.ModSource)
                .Append(map.Metrics.Width > MobiusEditor.RedAlert.Constants.MaxSize.Width ? session.BigGridMod : null)
                .Concat(map.Overlay.Select(o => o.Value?.Type?.ModSource))
                .Concat(map.Buildings.Select(b => b.Occupier).OfType<Building>().Select(b => b.Type?.ModSource))
                .Concat(map.Technos.Select(t => t.Occupier).OfType<Unit>().Select(u => u.Type?.ModSource))
                .Concat(map.Technos.Select(t => t.Occupier).OfType<InfantryGroup>()
                    .SelectMany(g => g.Infantry).Where(i => i != null).Select(i => i.Type?.ModSource))
                .Concat(map.UnknownEntries.Select(u => u.ModSource))
                .Concat(TargetMods(map, session))
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                .ToList();

        public static int Mods(Invocation inv, TextWriter o)
        {
            string gameType = inv.Option("game-type", "RA");
            string root = inv.Option("mods-root") ?? ModDiscovery.DefaultModsRoot(MobiusEditor.Program.RemasterSteamId);
            int n = 0;
            if (root != null && Directory.Exists(root))
            {
                foreach (ModInfo m in ModDiscovery.Scan(root, gameType)) { o.WriteLine(m.ToString()); n++; }
            }
            if (inv.Option("no-workshop", "false") != "true")
            {
                foreach (ModInfo m in ModDiscovery.ScanWorkshop(MobiusEditor.Program.RemasterSteamId, gameType)) { o.WriteLine(m.ToString()); n++; }
            }
            o.WriteLine(n + " mod(s)");
            return 0;
        }

        public static int Render(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            if (inv.Positional.Count < 2) throw new ArgumentException("render needs <map> <out.png>");
            string outPath = inv.Positional[1];
            double scale = double.Parse(inv.Option("scale", "0.25"), System.Globalization.CultureInfo.InvariantCulture);
            bool boundsOnly = inv.Option("bounds-only", "false") == "true";
            MapLayerFlag layers = inv.Option("no-tile-patches", "false") == "true" ? MapLayerFlag.MapLayers : MapLayerFlag.GameView;
            IGamePlugin plugin = session.Load(mapPath, out _);
            Size tileSize = new Size(Math.Max(1, (int)Math.Round(Globals.OriginalTileWidth * scale)), Math.Max(1, (int)Math.Round(Globals.OriginalTileHeight * scale)));
            Map map = plugin.Map;
            using (Bitmap full = new Bitmap(map.Metrics.Width * tileSize.Width, map.Metrics.Height * tileSize.Height, PixelFormat.Format32bppArgb))
            {
                full.SetResolution(96, 96);
                using (Graphics g = Graphics.FromImage(full))
                {
                    MapRenderer.Render(plugin.GameInfo, map, g, null, layers, scale, false, Globals.TheShapeCacheManager);
                }
                if (boundsOnly)
                {
                    Rectangle crop = new Rectangle(map.Bounds.X * tileSize.Width, map.Bounds.Y * tileSize.Height, map.Bounds.Width * tileSize.Width, map.Bounds.Height * tileSize.Height);
                    using (Bitmap cropped = full.Clone(crop, PixelFormat.Format32bppArgb)) cropped.Save(outPath, ImageFormat.Png);
                }
                else full.Save(outPath, ImageFormat.Png);
            }
            o.WriteLine("rendered " + outPath);
            return 0;
        }

        public static int Save(Invocation inv, EditorSession session, TextWriter o)
        {
            string mapPath = MapArg(inv);
            if (inv.Positional.Count < 2) throw new ArgumentException("save needs <map> <out>");
            string outPath = inv.Positional[1];
            if (Path.GetFullPath(outPath) == Path.GetFullPath(mapPath)) throw new ArgumentException("refusing to overwrite the input map; save to a new path");
            IGamePlugin plugin = session.Load(mapPath, out _);
            WriteMap(plugin, outPath);
            o.WriteLine("saved " + outPath);
            return 0;
        }
    }
}
