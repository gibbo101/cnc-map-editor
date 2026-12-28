using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Headless
{
    /// <summary>A map that belongs to the game this session isn't running.</summary>
    public sealed class OtherGameMapException : InvalidOperationException
    {
        public GameType MapGame { get; }
        public OtherGameMapException(string message, GameType mapGame) : base(message) { MapGame = mapGame; }
    }

    /// <summary>
    /// Makes a Red Alert map from a Tiberian Dawn one for a mod that ports Tiberian Dawn's theatres and types: ground,
    /// objects, houses, waypoints and briefing. Triggers and team types stay behind, counted in the notes.
    /// </summary>
    public static class TiberianDawnImport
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

        /// <summary>The theatre a loaded mod adds for a Tiberian Dawn theatre, or null when none does.</summary>
        public static TheaterType TargetTheater(EditorSession redAlert, string tdTheater) =>
            new[] { "TD" + tdTheater, tdTheater }.Select(name => redAlert.GameInfo.AllTheaters.FirstOrDefault(t => t.IsModTheater && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(t => t != null && redAlert.ModManifests.Any(m => m.Theaters.Any(mt => mt.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase))));

        /// <summary>Converts a Tiberian Dawn map; the players' multiplayer houses get <paramref name="playersAreNod"/>'s buildings.</summary>
        public static IGamePlugin Convert(EditorSession redAlert, string mapPath, bool playersAreNod, out string[] notes)
        {
            EditorSession tiberianDawn = new EditorSession(redAlert.GameDir, GameType.TiberianDawn, null);
            string tdTheater = tiberianDawn.PeekTheater(mapPath).Name;
            TheaterType theater = TargetTheater(redAlert, tdTheater)
                ?? throw new InvalidOperationException("No loaded mod adds Tiberian Dawn's " + tdTheater + " theatre to Red Alert. Load one that does: Tiberian Factions has it from the version that plays co-op missions.");
            using (IGamePlugin source = tiberianDawn.Load(mapPath, out _))
            {
                IGamePlugin target = redAlert.New(theater.Name, out _);
                notes = new Conversion(source.Map, source.GameInfo, target.Map, playersAreNod).Run().ToArray();
                target.Dirty = true;
                return target;
            }
        }

        private sealed class Conversion
        {
            private readonly Map td, ra;
            private readonly GameInfo tdGame;
            private readonly bool playersAreNod;
            private readonly Point offset;
            private readonly SortedDictionary<string, int> left = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            private readonly SortedSet<string> otherOrders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

            public Conversion(Map td, GameInfo tdGame, Map ra, bool playersAreNod)
            {
                this.td = td;
                this.tdGame = tdGame;
                this.ra = ra;
                this.playersAreNod = playersAreNod;
                // Clear ground repeats every four cells, which a multiple of four keeps in step.
                offset = new Point((ra.Metrics.Width - td.Metrics.Width) / 2 / 4 * 4, (ra.Metrics.Height - td.Metrics.Height) / 2 / 4 * 4);
            }

            private Point To(Point p) => new Point(p.X + offset.X, p.Y + offset.Y);
            private void NoRoom(Point p, ITechnoType type) => Left($"{type.Name} at {To(p).X},{To(p).Y} (no room)");
            private void Left(string what) => left[what] = left.TryGetValue(what, out int n) ? n + 1 : 1;

            public IEnumerable<string> Run()
            {
                Settings();
                Ground();
                foreach ((Point p, Building b) in td.Buildings.OfType<Building>()) PlaceBuilding(p, b);
                foreach ((Point p, ICellOccupier o) in td.Technos.OfType<ICellOccupier>())
                {
                    if (o is Terrain tree) PlaceTerrain(p, tree);
                    else if (o is Unit unit) PlaceUnit(p, unit);
                    else if (o is InfantryGroup group) PlaceInfantry(p, group);
                }
                ObjectEdit.CompactBuildPriorities(ra);
                Waypoints();
                List<string> notes = new List<string>();
                if (left.Count > 0) notes.Add("Left out: " + string.Join(", ", left.Select(l => l.Value == 1 ? l.Key : l.Key + " ×" + l.Value)) + ".");
                if (otherOrders.Count > 0) notes.Add("Red Alert has no order " + string.Join(", ", otherOrders) + "; those units have their usual order.");
                if (td.Triggers.Count + td.TeamTypes.Count > 0) notes.Add($"Not converted: {td.Triggers.Count} trigger(s) and {td.TeamTypes.Count} team type(s). Red Alert's work differently, so set them up again here.");
                if (td.UnknownEntries.Count > 0) notes.Add($"{td.UnknownEntries.Count} entry(ies) the Tiberian Dawn map holds but doesn't show were left out.");
                return notes;
            }

            private void Settings()
            {
                ra.TopLeft = new Point(Math.Max(1, td.TopLeft.X + offset.X), Math.Max(1, td.TopLeft.Y + offset.Y));
                ra.Size = new Size(Math.Min(td.Size.Width, ra.Metrics.Width - 1 - ra.TopLeft.X), Math.Min(td.Size.Height, ra.Metrics.Height - 1 - ra.TopLeft.Y));
                BasicSection from = td.BasicSection, to = ra.BasicSection;
                to.Name = from.Name;
                to.Author = from.Author;
                to.SoloMission = from.SoloMission;
                if (House(from.Player) != null) to.Player = from.Player;
                to.BasePlayer = House(td.GetBaseHouse(tdGame)?.Name)?.Name ?? (to.Player.Equals("BadGuy", StringComparison.OrdinalIgnoreCase) ? "GoodGuy" : "BadGuy");
                ra.BriefingSection.Briefing = td.BriefingSection.Briefing;
                foreach (House house in td.Houses)
                {
                    House match = ra.Houses.FirstOrDefault(h => h.Type.Name.Equals(house.Type.Name, StringComparison.OrdinalIgnoreCase));
                    if (match == null || match.Type.IsSpecial) continue;
                    match.Enabled = house.Enabled;
                    match.Credits = house.Credits;
                    match.Edge = house.Edge;
                    AlliesMask allies = new AlliesMask(0);
                    allies.Set(match.Type.ID);
                    foreach (int id in house.Allies)
                    {
                        HouseType ally = House(td.HouseTypes.FirstOrDefault(h => h.ID == id)?.Name);
                        if (ally != null) allies.Set(ally.ID);
                    }
                    match.Allies = allies;
                }
            }

            private void Ground()
            {
                Dictionary<string, TemplateType> templates = ra.TemplateTypes.Where(t => t.ExistsInTheater && t.ModSource != null).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                OverlayType tiberium = Overlay(TiberiumOverlay);
                ra.BeginUpdate();
                for (int cell = 0; cell < td.Metrics.Length; ++cell)
                {
                    if (!td.Metrics.GetLocation(cell, out Point p) || !ra.Metrics.Contains(To(p))) continue;
                    Template template = td.Templates[cell];
                    if (template != null && !template.Type.Flags.HasFlag(TemplateTypeFlag.Clear))
                    {
                        if (templates.TryGetValue("td" + template.Type.Name, out TemplateType type)) ra.Templates[To(p)] = new Template { Type = type, Icon = template.Icon };
                        else Left("ground " + template.Type.Name);
                    }
                    Overlay overlay = td.Overlay[cell];
                    if (overlay != null)
                    {
                        OverlayType type = overlay.Type.IsTiberiumOrGold ? tiberium : SkippedOverlay.Contains(overlay.Type.Name) ? null : Overlay(overlay.Type.Name);
                        if (type != null) ra.Overlay[To(p)] = new Overlay { Type = type, Icon = 0 };
                        else Left(overlay.Type.Name);
                    }
                    Smudge smudge = td.Smudge[cell];
                    if (smudge != null && !smudge.IsAutoBib)
                    {
                        SmudgeType type = ra.SmudgeTypes.FirstOrDefault(s => s.ExistsInTheater && s.Name.Equals(smudge.Type.Name, StringComparison.OrdinalIgnoreCase));
                        if (type != null) ra.Smudge[To(p)] = new Smudge(type, smudge.Icon);
                        else Left("smudge " + smudge.Type.Name);
                    }
                }
                ra.EndUpdate();
            }

            private OverlayType Overlay(string name) => ra.OverlayTypes.FirstOrDefault(o => o.ExistsInTheater && o.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            private HouseType House(string name) => ra.HouseTypes.FirstOrDefault(h => h.Name.Equals(name ?? "", StringComparison.OrdinalIgnoreCase));

            private bool IsNod(HouseType house) => house.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase) ? playersAreNod : house.Name.Equals("BadGuy", StringComparison.OrdinalIgnoreCase);

            private T Match<T>(IEnumerable<T> types, string name, HouseType house) where T : class, ITechnoType
            {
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

            private void PlaceBuilding(Point p, Building from)
            {
                // A building that is only in the rebuild list belongs to the house that rebuilds.
                HouseType house = House(from.House?.Name) ?? (from.IsPrebuilt ? null : House(ra.BasicSection.BasePlayer));
                BuildingType type = house == null ? null : Match(ra.BuildingTypes, from.Type.Name, house);
                if (type == null) { Left(from.Type.Name); return; }
                Building to = ObjectEdit.PlaceBuilding(ra, type, house, To(p), out _, out _);
                if (to == null) { NoRoom(p, from.Type); return; }
                to.Strength = from.Strength;
                to.Direction = Facing(ra.BuildingDirectionTypes, from.Direction);
                to.BasePriority = from.BasePriority;
                to.IsPrebuilt = from.IsPrebuilt;
            }

            private void PlaceTerrain(Point p, Terrain from)
            {
                if (BlossomTrees.Contains(from.Type.Name))
                {
                    BuildingType blossom = ra.BuildingTypes.FirstOrDefault(b => b.Name.Equals("tdblossom", StringComparison.OrdinalIgnoreCase));
                    if (blossom == null || ObjectEdit.PlaceBuilding(ra, blossom, House("Neutral"), To(p), out _, out _) == null) Left(from.Type.Name);
                    return;
                }
                TerrainType type = ra.TerrainTypes.FirstOrDefault(t => t.ExistsInTheater && t.Name.Equals(from.Type.Name, StringComparison.OrdinalIgnoreCase));
                if (type == null) Left(from.Type.Name);
                else if (ObjectEdit.PlaceTerrain(ra, type, To(p)) == null) NoRoom(p, from.Type);
            }

            private void PlaceUnit(Point p, Unit from)
            {
                HouseType house = House(from.House?.Name);
                UnitType type = house == null ? null : Match(ra.UnitTypes, from.Type.Name, house);
                if (type == null || type.IsAircraft) { Left(from.Type.Name); return; }
                Unit to = ObjectEdit.PlaceUnit(ra, type, house, To(p));
                if (to == null) { NoRoom(p, from.Type); return; }
                to.Strength = from.Strength;
                to.Direction = Facing(ra.UnitDirectionTypes, from.Direction);
                to.Mission = Order(from.Mission, to.Mission);
            }

            private void PlaceInfantry(Point p, InfantryGroup group)
            {
                for (int stop = 0; stop < group.Infantry.Length; ++stop)
                {
                    Infantry from = group.Infantry[stop];
                    if (from == null) continue;
                    HouseType house = House(from.House?.Name);
                    InfantryType type = house == null ? null : Match(ra.InfantryTypes, from.Type.Name, house);
                    if (type == null) { Left(from.Type.Name); continue; }
                    Infantry to = ObjectEdit.PlaceInfantry(ra, type, house, To(p), new[] { stop });
                    if (to == null) { NoRoom(p, from.Type); continue; }
                    to.Strength = from.Strength;
                    to.Direction = Facing(ra.UnitDirectionTypes, from.Direction);
                    to.Mission = Order(from.Mission, to.Mission);
                }
            }

            private void Waypoints()
            {
                const WaypointFlag special = WaypointFlag.Home | WaypointFlag.Reinforce;
                for (int i = 0; i < td.Waypoints.Length; ++i)
                {
                    Waypoint from = td.Waypoints[i];
                    if (!(from.Point is Point p)) continue;
                    Waypoint to = (from.Flags & special) != 0 ? ra.Waypoints.FirstOrDefault(w => (w.Flags & from.Flags & special) != 0) : ra.Waypoints[i];
                    if (to != null && ra.Metrics.GetCell(To(p), out int cell)) to.Cell = cell;
                }
            }
        }
    }
}
