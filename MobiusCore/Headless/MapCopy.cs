using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Headless
{
    /// <summary>
    /// Copies one map's ground, objects and waypoints into a Red Alert map: a Tiberian Dawn map's in the types a mod ports
    /// them as, a Red Alert map's as they are. A Tiberian Dawn map that becomes a new one brings its triggers and teams;
    /// an added map's stay behind, counted in the notes.
    /// </summary>
    internal sealed class MapCopy
    {
        /// <summary>Types whose name in the mod isn't Tiberian Dawn's with "td" before it. The mod names the two rocket launchers the other way round.</summary>
        private static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["msam"] = "tdmlrs", ["mlrs"] = "tdmsam", ["tran"] = "tran",
        };

        /// <summary>Types the mod has one of for each side, as (GDI's, Nod's).</summary>
        private static readonly Dictionary<string, (string Gdi, string Nod)> PerSide = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["fact"] = ("tdgfact", "tdnfact"), ["hpad"] = ("tdghpad", "tdnhpad"), ["mcv"] = ("tdgmcv", "tdnmcv"),
        };

        private static readonly HashSet<string> SkippedOverlay = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "road", "wcrate", "scrate" };
        private static readonly HashSet<string> BlossomTrees = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "split2", "split3" };
        private const string TiberiumOverlay = "tib01";

        /// <summary>Buildings that missions turn on: a tight base gives up another one first.</summary>
        private static readonly HashSet<string> PlacedFirst = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "fact", "eye", "tmpl" };

        private readonly IGamePlugin source, target;
        private readonly IEnumerable<string> modDirs;
        private readonly Map from, ra;
        private readonly bool sameGame, playersAreNod, adding;
        private readonly Rectangle area;
        private readonly Point offset;
        private readonly SortedDictionary<string, int> left = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly SortedSet<string> otherOrders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> renumbered = new List<string>(), moved = new List<string>();
        private int outside, replaced;
        /// <summary>The converted triggers and teams; null where they stay behind.</summary>
        private ScriptImport script;

        /// <summary>
        /// Copies into a new map, or adds to one that has content. With a corner only the playable area is copied, its first
        /// cell to that corner; without one everything is, to the middle.
        /// </summary>
        public MapCopy(IGamePlugin source, IGamePlugin target, IEnumerable<string> modDirs, bool playersAreNod, Point? corner, bool adding)
        {
            this.source = source;
            from = source.Map;
            this.target = target;
            this.modDirs = modDirs;
            ra = target.Map;
            sameGame = source.GameInfo.GameType == GameType.RedAlert;
            this.playersAreNod = playersAreNod;
            this.adding = adding;
            area = corner.HasValue ? from.Bounds : new Rectangle(Point.Empty, from.Metrics.Size);
            // Clear ground repeats every four cells, which a multiple of four keeps in step.
            offset = corner is Point at ? new Point(at.X - area.X, at.Y - area.Y)
                : new Point((ra.Metrics.Width - from.Metrics.Width) / 2 / 4 * 4, (ra.Metrics.Height - from.Metrics.Height) / 2 / 4 * 4);
        }

        private Point To(Point p) => new Point(p.X + offset.X, p.Y + offset.Y);

        /// <summary>Whether a cell belongs to the part that is copied; counts what doesn't.</summary>
        private bool Inside(Point p)
        {
            if (!area.Contains(p)) ++outside;
            return area.Contains(p);
        }

        private void NoRoom(Point p, string name) => Left($"{name} at {To(p).X},{To(p).Y} (no room)");
        private void Left(string what) => left[what] = left.TryGetValue(what, out int n) ? n + 1 : 1;

        public IEnumerable<string> Run()
        {
            if (adding)
            {
                Extend();
                ClearObjects();
            }
            else Settings();
            Ground();
            if (!sameGame && !adding) ConvertScript();
            int planned = adding ? ObjectEdit.RebuildBaseSize(ra) : 0;
            // Another house's rebuild list has no place in a map that has one house rebuilding.
            bool sameBase = !adding || RebuildingHouse(from.BasicSection.Player).Equals(ra.BasicSection.BasePlayer, StringComparison.OrdinalIgnoreCase);
            foreach ((Point p, Building b) in from.Buildings.OfType<Building>().Where(b => Inside(b.Location))
                .OrderByDescending(b => b.Occupier.IsPrebuilt && PlacedFirst.Contains(b.Occupier.Type.Name))) PlaceBuilding(p, b, sameBase, planned);
            foreach ((Point p, ICellOccupier o) in from.Technos.OfType<ICellOccupier>().Where(t => Inside(t.Location)))
            {
                if (o is Terrain tree) PlaceTerrain(p, tree);
                else if (o is Unit unit) PlaceUnit(p, unit);
                else if (o is InfantryGroup group) PlaceInfantry(p, group);
            }
            ObjectEdit.CompactBuildPriorities(ra);
            Waypoints();
            List<string> notes = new List<string>();
            if (renumbered.Count > 0) notes.Add("Waypoints that have another number here: " + string.Join(", ", renumbered) + ".");
            if (replaced > 0) notes.Add($"{replaced} object(s) that stood where it went were taken away.");
            if (moved.Count > 0) notes.Add("Moved one cell because their place was too tight: " + string.Join(", ", moved) + ".");
            if (outside > 0) notes.Add($"{outside} object(s) and waypoint(s) outside its playable area were left out.");
            if (left.Count > 0) notes.Add("Left out: " + string.Join(", ", left.Select(l => l.Value == 1 ? l.Key : l.Key + " ×" + l.Value)) + ".");
            if (otherOrders.Count > 0) notes.Add("Red Alert has no order " + string.Join(", ", otherOrders) + "; those units have their usual order.");
            if (script != null) notes.AddRange(script.Notes());
            else if (from.Triggers.Count + from.TeamTypes.Count > 0)
            {
                notes.Add($"Not copied: {from.Triggers.Count} trigger(s) and {from.TeamTypes.Count} team type(s) of the added map. Set them up again here.");
            }
            if (script != null && source.Map.BasicSection is TiberianDawn.BasicSection { BuildLevel: < 98 } td) notes.Add($"Tiberian Dawn let the player build up to level {td.BuildLevel}. Set how far the players can build with the tech levels under Houses.");
            if (from.UnknownEntries.Count > 0) notes.Add($"{from.UnknownEntries.Count} entry(ies) the map holds but doesn't show were left out.");
            if (sameGame && !string.IsNullOrWhiteSpace(source.GetExtraIniText())) notes.Add("The rules only that map uses were left out.");
            return notes;
        }

        private void ConvertScript()
        {
            HouseType player = House(ra.BasicSection.Player), opponent = House(RebuildingHouse(ra.BasicSection.Player));
            if (player.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase)) opponent = House(playersAreNod ? "GoodGuy" : "BadGuy");
            using (ModTileLands lands = new ModTileLands(modDirs, ra.Theater))
            {
                script = new ScriptImport(from, ra, player, opponent, To, (name, house) => Match(ra.AllTeamTechnoTypes, name, house),
                    (name, house) => Match(ra.BuildingTypes, name, house), lands.Of);
                script.Run();
            }
        }

        private void Settings()
        {
            ra.TopLeft = new Point(Math.Max(1, To(from.TopLeft).X), Math.Max(1, To(from.TopLeft).Y));
            ra.Size = new Size(Math.Min(from.Size.Width, ra.Metrics.Width - 1 - ra.TopLeft.X), Math.Min(from.Size.Height, ra.Metrics.Height - 1 - ra.TopLeft.Y));
            BasicSection basic = from.BasicSection, to = ra.BasicSection;
            to.Name = basic.Name;
            to.Author = basic.Author;
            to.SoloMission = basic.SoloMission;
            if (House(basic.Player) != null) to.Player = basic.Player;
            to.BasePlayer = RebuildingHouse(to.Player);
            ra.BriefingSection.Briefing = from.BriefingSection.Briefing;
            CopyHouses(house => true);
        }

        /// <summary>The house with the rebuild list; Tiberian Dawn names none, there it is the player's opponent.</summary>
        private string RebuildingHouse(string player) => House(from.GetBaseHouse(source.GameInfo)?.Name)?.Name ?? ("BadGuy".Equals(player, StringComparison.OrdinalIgnoreCase) ? "GoodGuy" : "BadGuy");

        /// <summary>Makes the playable area hold the added one too, and turns on the houses it brings.</summary>
        private void Extend()
        {
            ra.Bounds = Rectangle.Union(ra.Bounds, new Rectangle(To(area.Location), area.Size));
            // A multiplayer house is a seat in the lobby, which only the map's author adds.
            CopyHouses(house => !house.Enabled && !house.Type.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase));
        }

        private void CopyHouses(Func<House, bool> wanted)
        {
            foreach (House house in from.Houses.Where(h => h.Enabled || !adding))
            {
                House match = ra.Houses.FirstOrDefault(h => h.Type.Name.Equals(house.Type.Name, StringComparison.OrdinalIgnoreCase));
                if (match == null || match.Type.IsSpecial || !wanted(match)) continue;
                match.Enabled = house.Enabled;
                match.Credits = house.Credits;
                match.Edge = house.Edge;
                AlliesMask allies = new AlliesMask(0);
                allies.Set(match.Type.ID);
                foreach (int id in house.Allies)
                {
                    HouseType ally = House(from.HouseTypes.FirstOrDefault(h => h.ID == id)?.Name);
                    if (ally != null) allies.Set(ally.ID);
                }
                match.Allies = allies;
            }
        }

        private void Ground()
        {
            Dictionary<string, TemplateType> templates = ra.TemplateTypes.Where(t => t.ExistsInTheater && (sameGame || t.ModSource != null)).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            OverlayType tiberium = Overlay(TiberiumOverlay);
            ra.BeginUpdate();
            for (int cell = 0; cell < from.Metrics.Length; ++cell)
            {
                if (!from.Metrics.GetLocation(cell, out Point p) || !area.Contains(p) || !ra.Metrics.Contains(To(p))) continue;
                if (adding) ClearGround(To(p));
                Template template = from.Templates[cell];
                if (template != null && !template.Type.Flags.HasFlag(TemplateTypeFlag.Clear))
                {
                    if (templates.TryGetValue((sameGame ? "" : TiberianDawnImport.TilePrefix) + template.Type.Name, out TemplateType type)) ra.Templates[To(p)] = new Template { Type = type, Icon = template.Icon };
                    else Left("ground " + template.Type.Name);
                }
                Overlay overlay = from.Overlay[cell];
                if (overlay != null)
                {
                    OverlayType type = sameGame ? Overlay(overlay.Type.Name) : overlay.Type.IsTiberiumOrGold ? tiberium : SkippedOverlay.Contains(overlay.Type.Name) ? null : Overlay(overlay.Type.Name);
                    if (type == null) Left(overlay.Type.Name);
                    else if (ra.Buildings[To(p)] != null) NoRoom(p, overlay.Type.Name);
                    else ra.Overlay[To(p)] = new Overlay { Type = type, Icon = sameGame ? overlay.Icon : 0 };
                }
                Smudge smudge = from.Smudge[cell];
                if (smudge != null && !smudge.IsAutoBib)
                {
                    SmudgeType type = ra.SmudgeTypes.FirstOrDefault(s => s.ExistsInTheater && s.Name.Equals(smudge.Type.Name, StringComparison.OrdinalIgnoreCase));
                    if (type != null) ra.Smudge[To(p)] = new Smudge(type, smudge.Icon);
                    else Left("smudge " + smudge.Type.Name);
                }
            }
            ra.EndUpdate();
        }

        /// <summary>Takes away what the open map has where the added one goes, a building that reaches in included.</summary>
        private void ClearObjects()
        {
            HashSet<Point> covered = new Rectangle(To(area.Location), area.Size).Points().ToHashSet();
            foreach (Building building in covered.Select(p => ra.Buildings[p]).OfType<Building>().Distinct().ToList())
            {
                ObjectEdit.RemoveBuilding(ra, building);
                ++replaced;
            }
            foreach (ICellOccupier techno in covered.Select(p => ra.Technos[p]).Where(t => t != null).Distinct().ToList())
            {
                ra.Technos.Remove(techno);
                ++replaced;
            }
        }

        /// <summary>Takes away the ground, overlay and smudge of a cell; a building keeps its bib.</summary>
        private void ClearGround(Point p)
        {
            ra.Templates[p] = null;
            ra.Overlay[p] = null;
            if (ra.Smudge[p]?.IsAutoBib == false) ra.Smudge[p] = null;
        }

        private OverlayType Overlay(string name) => ra.OverlayTypes.FirstOrDefault(o => o.ExistsInTheater && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        private HouseType House(string name) => ra.HouseTypes.FirstOrDefault(h => h.Name.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));

        private bool IsNod(HouseType house) => house.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase) ? playersAreNod : house.Name.Equals("BadGuy", StringComparison.OrdinalIgnoreCase);

        private T Match<T>(IEnumerable<T> types, string name, HouseType house) where T : class, ITechnoType
        {
            if (sameGame) return types.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            List<string> names = new List<string>();
            if (PerSide.TryGetValue(name, out (string Gdi, string Nod) sides)) names.Add(IsNod(house) ? sides.Nod : sides.Gdi);
            if (Renamed.TryGetValue(name, out string renamed)) names.Add(renamed);
            else names.AddRange(new[] { "td" + name, name });
            return names.Select(n => types.FirstOrDefault(t => t.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(t => t != null);
        }

        private DirectionType Facing(IEnumerable<DirectionType> types, DirectionType from) =>
            types.OrderBy(d => Math.Abs(((d.ID - (from?.ID ?? 0) + 128) & 255) - 128)).First();

        private string Order(string order, string usual)
        {
            string known = ra.MissionTypes.FirstOrDefault(m => m.Equals(order, StringComparison.OrdinalIgnoreCase));
            if (known == null) otherOrders.Add(order);
            return known ?? usual;
        }

        private void PlaceBuilding(Point p, Building placed, bool sameBase, int planned)
        {
            if (!placed.IsPrebuilt && !sameBase) { Left(placed.Type.Name + " another house is to rebuild"); return; }
            // A building that is only in the rebuild list belongs to the house that rebuilds.
            HouseType house = House(placed.House?.Name) ?? (placed.IsPrebuilt ? null : House(ra.BasicSection.BasePlayer));
            BuildingType type = house == null ? null : Match(ra.BuildingTypes, placed.Type.Name, house);
            if (type == null) { Left(placed.Type.Name); return; }
            Building to = ObjectEdit.PlaceBuilding(ra, type, house, To(p), out _, out _);
            if (to == null && FreeBeside(p, placed, type) is Point beside)
            {
                to = ObjectEdit.PlaceBuilding(ra, type, house, beside, out _, out _);
                if (to != null) moved.Add($"{placed.Type.Name} from {To(p).X},{To(p).Y} to {beside.X},{beside.Y}");
            }
            if (to == null) { NoRoom(p, placed.Type.Name); return; }
            to.Strength = placed.Strength;
            to.Direction = Facing(ra.BuildingDirectionTypes, placed.Direction);
            if (placed.BasePriority >= 0 && sameBase) to.BasePriority = planned + placed.BasePriority;
            to.IsPrebuilt = placed.IsPrebuilt;
            to.Trigger = script?.Kept(placed.Trigger) ?? to.Trigger;
            if (script?.WinsWhenCaptured(placed.Trigger) == true) (target as ICoopMap)?.SetExtraValue(type.Name.ToUpperInvariant(), "Capturable", "true");
            // The computer sells failing buildings in Tiberian Dawn whatever the map says.
            to.Sellable = placed.Sellable || !sameGame;
            if (!sameGame) return;
            to.Rebuild = placed.Rebuild;
        }

        /// <summary>
        /// Free ground one cell from a building's place. Some buildings fill more cells here than in Tiberian Dawn, so a
        /// tight base may not fit as it is. Null when there is none.
        /// </summary>
        private Point? FreeBeside(Point p, Building placed, BuildingType type)
        {
            foreach (Size step in new[] { new Size(0, -1), new Size(1, 0), new Size(-1, 0), new Size(0, 1) })
            {
                Point corner = To(p) + step;
                if (OccupierSet.GetOccupyPoints(corner, type.OccupyMask).All(c => ra.Metrics.Contains(c) && ra.Buildings[c] == null && ra.Technos[c] == null
                    && ra.Overlay[c] == null && IsBuildable(ra.Templates[c]) && IsFreeInSource(c, placed))) return corner;
            }
            return null;
        }

        private static bool IsBuildable(Template ground) => ground == null || ground.Type.GetLandType(ground.Icon) is LandType.Clear or LandType.Road;

        /// <summary>Whether nothing else of the copied map will stand on this cell of the new one.</summary>
        private bool IsFreeInSource(Point c, Building placed)
        {
            Point p = new Point(c.X - offset.X, c.Y - offset.Y);
            return area.Contains(p) && from.Metrics.Contains(p) && (from.Buildings[p] == placed || (from.Buildings[p] == null && from.Technos[p] == null));
        }

        private void PlaceTerrain(Point p, Terrain placed)
        {
            if (!sameGame && BlossomTrees.Contains(placed.Type.Name))
            {
                BuildingType blossom = ra.BuildingTypes.FirstOrDefault(b => b.Name.Equals("tdblossom", StringComparison.OrdinalIgnoreCase));
                if (blossom == null || ObjectEdit.PlaceBuilding(ra, blossom, House("Neutral"), To(p), out _, out _) == null) Left(placed.Type.Name);
                return;
            }
            TerrainType type = ra.TerrainTypes.FirstOrDefault(t => t.ExistsInTheater && t.Name.Equals(placed.Type.Name, StringComparison.OrdinalIgnoreCase));
            if (type == null) Left(placed.Type.Name);
            else if (ObjectEdit.PlaceTerrain(ra, type, To(p)) == null) NoRoom(p, placed.Type.Name);
        }

        private void PlaceUnit(Point p, Unit placed)
        {
            HouseType house = House(placed.House?.Name);
            UnitType type = house == null ? null : Match(ra.UnitTypes, placed.Type.Name, house);
            if (type == null || (type.IsAircraft && !sameGame)) { Left(placed.Type.Name); return; }
            Unit to = ObjectEdit.PlaceUnit(ra, type, house, To(p));
            if (to == null) { NoRoom(p, placed.Type.Name); return; }
            to.Strength = placed.Strength;
            to.Direction = Facing(ra.UnitDirectionTypes, placed.Direction);
            to.Mission = Order(placed.Mission, to.Mission);
            to.Trigger = script?.Kept(placed.Trigger) ?? to.Trigger;
        }

        private void PlaceInfantry(Point p, InfantryGroup group)
        {
            for (int stop = 0; stop < group.Infantry.Length; ++stop)
            {
                Infantry placed = group.Infantry[stop];
                if (placed == null) continue;
                HouseType house = House(placed.House?.Name);
                InfantryType type = house == null ? null : Match(ra.InfantryTypes, placed.Type.Name, house);
                if (type == null) { Left(placed.Type.Name); continue; }
                Infantry to = ObjectEdit.PlaceInfantry(ra, type, house, To(p), new[] { stop });
                if (to == null) { NoRoom(p, placed.Type.Name); continue; }
                to.Strength = placed.Strength;
                to.Direction = Facing(ra.UnitDirectionTypes, placed.Direction);
                to.Mission = Order(placed.Mission, to.Mission);
                to.Trigger = script?.Kept(placed.Trigger) ?? to.Trigger;
            }
        }

        private void Waypoints()
        {
            const WaypointFlag special = WaypointFlag.Home | WaypointFlag.Reinforce;
            for (int i = 0; i < from.Waypoints.Length; ++i)
            {
                Waypoint placed = from.Waypoints[i];
                if (!(placed.Point is Point p) || !Inside(p)) continue;
                bool named = (placed.Flags & special) != 0;
                Waypoint to = named ? ra.Waypoints.FirstOrDefault(w => (w.Flags & placed.Flags & special) != 0) : ra.Waypoints[i];
                if (adding) to = FreeWaypoint(to, placed.Flags.HasFlag(WaypointFlag.PlayerStart));
                if (to == null) { Left("waypoint " + placed.Name); continue; }
                if (adding && to.Name != placed.Name) renumbered.Add(placed.Name + "→" + to.Name);
                if (ra.Metrics.GetCell(To(p), out int cell)) to.Cell = cell;
            }
        }

        /// <summary>
        /// The waypoint itself while it is free, else the first free one. A start stays a start only when it comes from a
        /// multiplayer map: in a mission those numbers mean something else, and here each would be a player.
        /// </summary>
        private Waypoint FreeWaypoint(Waypoint wanted, bool start)
        {
            bool stayStart = start && !from.BasicSection.SoloMission;
            if (!wanted.Cell.HasValue && (stayStart || !start)) return wanted;
            IEnumerable<Waypoint> free = ra.Waypoints.Where(w => !w.Cell.HasValue);
            return (stayStart ? free.FirstOrDefault(w => w.Flags.HasFlag(WaypointFlag.PlayerStart)) : null) ?? free.FirstOrDefault(w => w.Flags == WaypointFlag.None);
        }
    }
}
