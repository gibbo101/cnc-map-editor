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
            string blocking = plugin.Validate(FileType.INI, false, true);
            if (!string.IsNullOrWhiteSpace(blocking)) { o.WriteLine("blocking: " + blocking.Trim()); problems++; }
            string suffix = notes.Length == 0 ? "" : $" ({notes.Length} note(s))";
            o.WriteLine(problems == 0 ? "ok" + suffix : problems + " problem(s)" + suffix);
            return problems == 0 ? 0 : 1;
        }

        /// <summary>
        /// Applies the command line's place/erase options in order and saves to --out (never the
        /// input). A template with no art in the map's theater is an error, not a silent no-op.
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
            Map map = plugin.Map;
            MobiusEditor.Utility.DeterministicRandom random = new MobiusEditor.Utility.DeterministicRandom(0x5EED);
            System.Collections.Generic.Dictionary<int, Template> tUndo = new System.Collections.Generic.Dictionary<int, Template>(), tRedo = new System.Collections.Generic.Dictionary<int, Template>();
            System.Collections.Generic.Dictionary<int, Overlay> oUndo = new System.Collections.Generic.Dictionary<int, Overlay>(), oRedo = new System.Collections.Generic.Dictionary<int, Overlay>();
            int ops = 0;
            foreach (System.Collections.Generic.KeyValuePair<string, string> op in inv.Sequence)
            {
                switch (op.Key)
                {
                    case "place":
                        (string tileName, Point tileAt) = ParseNameAt(op.Value);
                        TemplateType template = map.TemplateTypes.FirstOrDefault(t => string.Equals(t.Name, tileName, StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException($"unknown template '{tileName}'");
                        if (!template.ExistsInTheater) throw new ArgumentException($"template '{tileName}' has no art in theater {map.Theater.Name}");
                        TemplateEdit.Place(map.TemplateTypes, map.Templates, template, tileAt, null, random, tUndo, tRedo);
                        ops++;
                        break;
                    case "erase":
                        TemplateEdit.Erase(map.Templates, null, null, ParsePoint(op.Value), tUndo, tRedo);
                        ops++;
                        break;
                    case "place-overlay":
                        (string overlayName, Point overlayAt) = ParseNameAt(op.Value);
                        OverlayType overlayType = map.OverlayTypes.FirstOrDefault(t => string.Equals(t.Name, overlayName, StringComparison.OrdinalIgnoreCase))
                            ?? throw new ArgumentException($"unknown overlay '{overlayName}'");
                        OverlayEdit.Place(map, overlayType, overlayAt, oUndo, oRedo);
                        ops++;
                        break;
                    case "erase-overlay":
                        Point at = ParsePoint(op.Value);
                        if (map.Metrics.GetCell(at, out int cell) && map.Overlay[cell] != null)
                        {
                            OverlayEdit.Erase(map, map.Overlay[cell].Type, at, oUndo, oRedo);
                        }
                        ops++;
                        break;
                }
            }
            plugin.Save(outPath, FileType.INI);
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
            plugin.Save(outPath, FileType.INI);
            o.WriteLine($"new {plugin.GameInfo.GameType} map, theater {map.Theater.Name}, bounds {map.Bounds.Width}x{map.Bounds.Height}; wrote {outPath}");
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
            plugin.Save(outPath, FileType.INI);
            o.WriteLine($"expanded {spec.Patterns.Count} pattern(s): map now has {plugin.Map.Triggers.Count} trigger(s), {plugin.Map.TeamTypes.Count} teamtype(s); wrote {outPath}");
            return 0;
        }

        private static (string name, Point at) ParseNameAt(string value)
        {
            int split = value.LastIndexOf('@');
            if (split <= 0) throw new ArgumentException($"expected <name>@<x>,<y>, got '{value}'");
            return (value.Substring(0, split), ParsePoint(value.Substring(split + 1)));
        }

        private static Point ParsePoint(string value)
        {
            string[] parts = value.Split(',');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y))
            {
                throw new ArgumentException($"expected <x>,<y>, got '{value}'");
            }
            return new Point(x, y);
        }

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
            plugin.Save(outPath, FileType.INI);
            o.WriteLine("saved " + outPath);
            return 0;
        }
    }
}
