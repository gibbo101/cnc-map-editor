using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusCli
{
    /// <summary>
    /// Applies `edit` operations to a loaded map. An operation that can't do what it says throws an
    /// ArgumentException with the reason, so the caller never saves a half-applied list.
    /// </summary>
    internal sealed class MapEditor
    {
        private readonly IGamePlugin plugin;
        private readonly Map map;
        private readonly TextWriter output;
        private readonly DeterministicRandom random = new DeterministicRandom(0x5EED);

        public MapEditor(IGamePlugin plugin, TextWriter output)
        {
            this.plugin = plugin;
            map = plugin.Map;
            this.output = output;
        }

        /// <summary>Applies one operation; false when the option isn't an edit operation.</summary>
        public bool Apply(string option, string value)
        {
            switch (option)
            {
                case "place": PlaceTemplate(Named(value, "a template")); return true;
                case "erase": TemplateEdit.Erase(map.Templates, null, null, Cell(value).At, new Dictionary<int, Template>(), new Dictionary<int, Template>()); return true;
                case "place-overlay": PlaceOverlay(Named(value, "an overlay")); return true;
                case "erase-overlay": EraseOverlay(Cell(value).At); ReportHidden(value); return true;
                case "place-building": PlaceBuilding(ObjectSpec.Named(value)); return true;
                case "place-unit": PlaceUnit(ObjectSpec.Named(value)); return true;
                case "place-infantry": PlaceInfantry(ObjectSpec.Named(value)); return true;
                case "place-terrain": PlaceTerrain(ObjectSpec.Named(value)); return true;
                case "erase-building": ObjectEdit.RemoveBuilding(map, ObjectAt<Building>(map.Buildings, Cell(value).At, "building")); ReportHidden(value); return true;
                case "erase-unit": map.Technos.Remove(ObjectAt<Unit>(map.Technos, Cell(value).At, "unit")); ReportHidden(value); return true;
                case "erase-infantry": EraseInfantry(ObjectSpec.Cell(value)); ReportHidden(value); return true;
                case "erase-terrain": map.Technos.Remove(ObjectAt<Terrain>(map.Technos, Cell(value).At, "terrain")); ReportHidden(value); return true;
                case "set-waypoint": SetWaypoint(Named(value, "a waypoint")); return true;
                case "clear-waypoint": ClearWaypoint(value); return true;
                default: return false;
            }
        }

        private void PlaceTemplate(ObjectSpec spec)
        {
            TemplateType type = Find(map.TemplateTypes, t => t.Name, spec.Name, "template");
            if (!type.ExistsInTheater) throw NoArt("template", type.Name);
            TemplateEdit.Place(map.TemplateTypes, map.Templates, type, spec.At, null, random, new Dictionary<int, Template>(), new Dictionary<int, Template>());
        }

        private void PlaceOverlay(ObjectSpec spec)
        {
            OverlayType type = Find(map.OverlayTypes, t => t.Name, spec.Name, "overlay");
            if ((type.IsWall || type.IsSolid) && map.Buildings[spec.At] is ICellOccupier building) throw Blocked(type.Name, spec.At, HeldBy(spec.At, NameOf(building)));
            string existing = map.Overlay[spec.At]?.Type.Name;
            Dictionary<int, Overlay> placed = new Dictionary<int, Overlay>();
            OverlayEdit.Place(map, type, spec.At, new Dictionary<int, Overlay>(), placed);
            if (placed.Count > 0) return;
            throw Blocked(type.Name, spec.At, existing != null ? HeldBy(spec.At, existing) : "the game reads no overlay on the map's top and bottom rows");
        }

        private void EraseOverlay(Point at)
        {
            if (map.Overlay[at] is Overlay overlay) OverlayEdit.Erase(map, overlay.Type, at, new Dictionary<int, Overlay>(), new Dictionary<int, Overlay>());
        }

        private void PlaceUnit(ObjectSpec spec)
        {
            UnitType type = map.AllUnitTypes.FirstOrDefault(t => Same(t.Name, spec.Name));
            if (type == null && map.AllTeamTechnoTypes.Any(t => t.IsAircraft && Same(t.Name, spec.Name)))
            {
                throw new ArgumentException($"can't place '{spec.Name}': the game doesn't support aircraft placed on a map, and the editor has them disabled");
            }
            if (type == null) throw Unknown("unit", spec.Name);
            RequireExpansion(type);
            if (type.IsAircraft) spec.Accept("an aircraft", "house", "strength", "facing", "order");
            else spec.Accept("a unit", "house", "strength", "facing", "order", "trigger");
            Unit unit = ObjectEdit.PlaceUnit(map, type, DefaultHouse, OnMap(spec.At))
                ?? throw Blocked(type.Name, spec.At, Blocker(map.Technos, spec.At, type.OccupyMask));
            SetProperties(unit, spec, map.UnitDirectionTypes);
            if (spec["order"] != null) unit.Mission = Order(spec["order"]);
            WarnIfSharing(type.Name, spec.At, unit, map.Buildings);
        }

        private void PlaceInfantry(ObjectSpec spec)
        {
            InfantryType type = Find(map.AllInfantryTypes, t => t.Name, spec.Name, "infantry");
            RequireExpansion(type);
            spec.Accept("infantry", "house", "strength", "facing", "order", "trigger", "pos");
            int? stop = Position(spec);
            InfantryGroup present = map.Technos[OnMap(spec.At)] as InfantryGroup;
            if (stop.HasValue && present?.Infantry[stop.Value] is Infantry standing)
            {
                throw Blocked(type.Name, spec.At, $"position {stop} ({InfantryGroup.GetStoppingTypeName((InfantryStoppingType)stop)}) at {Text(spec.At)} is held by {standing.Type.Name}");
            }
            Infantry infantry = ObjectEdit.PlaceInfantry(map, type, DefaultHouse, spec.At, stop.HasValue ? new[] { stop.Value } : null)
                ?? throw Blocked(type.Name, spec.At, present != null ? "all five positions in the cell are held" : HeldBy(spec.At, NameOf(map.Technos[spec.At])));
            SetProperties(infantry, spec, map.UnitDirectionTypes);
            if (spec["order"] != null) infantry.Mission = Order(spec["order"]);
            WarnIfSharing(type.Name, spec.At, infantry.InfantryGroup, map.Buildings);
        }

        private void PlaceTerrain(ObjectSpec spec)
        {
            TerrainType type = Find(map.TerrainTypes, t => t.Name, spec.Name, "terrain");
            if (!type.ExistsInTheater) throw NoArt("terrain", type.Name);
            // Red Alert's map format has no trigger on terrain.
            if (plugin.GameInfo.GameType == GameType.RedAlert) spec.Accept("terrain");
            else spec.Accept("terrain", "trigger");
            Terrain terrain = ObjectEdit.PlaceTerrain(map, type, OnMap(spec.At))
                ?? throw Blocked(type.Name, spec.At, Blocker(map.Technos, spec.At, type.OccupyMask));
            SetProperties(terrain, spec, null);
            WarnIfSharing(type.Name, spec.At, terrain, map.Buildings);
        }

        private void PlaceBuilding(ObjectSpec spec)
        {
            BuildingType type = Find(map.BuildingTypes, t => t.Name, spec.Name, "building");
            if (!type.ExistsInTheater) throw NoArt("building", type.Name);
            RequireExpansion(type);
            if (plugin.GameInfo.GameType == GameType.RedAlert) spec.Accept("a building", "house", "strength", "facing", "trigger", "sellable", "rebuild", "base", "prebuilt");
            else spec.Accept("a building", "house", "strength", "facing", "trigger", "base", "prebuilt");
            if (spec["facing"] != null && !type.HasTurret) throw new ArgumentException($"{type.Name} has no turret, so it takes no facing");
            bool prebuilt = YesNo(spec, "prebuilt") ?? true;
            if (!prebuilt && spec["base"] == null) throw new ArgumentException("prebuilt=no needs a base priority: a building that isn't there at the start only exists in the rebuild base");
            string ignored = new[] { "house", "strength", "facing", "trigger", "sellable", "rebuild" }.FirstOrDefault(p => spec[p] != null);
            if (!prebuilt && ignored != null) throw new ArgumentException($"prebuilt=no can't take {ignored}: the rebuild base keeps only the type, the cell and the order");
            int inBase = ObjectEdit.RebuildBaseSize(map);
            Building building = ObjectEdit.PlaceBuilding(map, type, DefaultHouse, OnMap(spec.At), out _, out _)
                ?? throw Blocked(type.Name, spec.At, Blocker(map.Buildings, spec.At, type.OccupyMask));

            SetProperties(building, spec, map.BuildingDirectionTypes);
            building.Sellable = YesNo(spec, "sellable") ?? false;
            building.Rebuild = YesNo(spec, "rebuild") ?? false;
            building.IsPrebuilt = prebuilt;
            if (spec["base"] != null)
            {
                building.BasePriority = Number(spec, "base", 0, inBase, $" (the rebuild base has {inBase} so far)");
                ObjectEdit.ApplyBuildingRules(plugin, building);
            }
            WarnIfSharing(type.Name, spec.At, building, map.Technos);
        }

        private void EraseInfantry(ObjectSpec spec)
        {
            spec.Accept("infantry to erase", "pos");
            int? stop = Position(spec);
            InfantryGroup group = ObjectAt<InfantryGroup>(map.Technos, OnMap(spec.At), "infantry");
            if (stop.HasValue && group.Infantry[stop.Value] == null) throw new ArgumentException($"no infantry at position {stop} of {Text(spec.At)}");
            foreach (int i in stop.HasValue ? new[] { stop.Value } : Enumerable.Range(0, group.Infantry.Length).Where(i => group.Infantry[i] != null).ToArray())
            {
                ObjectEdit.RemoveInfantry(map, group, i);
            }
        }

        /// <summary>An erased cell can still hold an entry the map can't show; the save keeps it, so it is reported.</summary>
        private void ReportHidden(string value)
        {
            Point at = ObjectSpec.Cell(value).At;
            if (!map.Metrics.GetCell(at, out int cell)) return;
            foreach (UnknownEntry hidden in map.HiddenAt(cell)) output.WriteLine($"note: {hidden.TypeName} is still in the file at {Text(at)}, kept but not shown ({hidden.Reason})");
        }

        private void SetWaypoint(ObjectSpec spec)
        {
            Waypoint waypoint = FindWaypoint(spec.Name);
            map.Metrics.GetCell(spec.At, out int cell);
            waypoint.Cell = cell;
        }

        private void ClearWaypoint(string name)
        {
            Waypoint waypoint = FindWaypoint(name);
            if (!waypoint.Cell.HasValue) throw new ArgumentException($"waypoint {name} isn't set");
            waypoint.Cell = null;
        }

        /// <summary>A waypoint by its number in the map file, or by the editor's name for it.</summary>
        private Waypoint FindWaypoint(string name)
        {
            if (int.TryParse(name, out int index) && index >= 0 && index < map.Waypoints.Length) return map.Waypoints[index];
            return map.Waypoints.FirstOrDefault(w => Same(w.Name.TrimEnd('.'), name.TrimEnd('.')))
                ?? throw new ArgumentException($"unknown waypoint '{name}'; use 0 to {map.Waypoints.Length - 1}, or {string.Join(", ", map.Waypoints.Skip(map.Waypoints.Length - 3).Select(w => w.Name.TrimEnd('.')))}");
        }

        private HouseType DefaultHouse => map.HouseTypes.First();

        /// <summary>Sets the properties every kind of object shares; one that isn't given keeps the placement default.</summary>
        private void SetProperties(ITechno techno, ObjectSpec spec, IReadOnlyList<DirectionType> directions)
        {
            if (spec["house"] is string house)
            {
                techno.House = map.HouseTypes.FirstOrDefault(h => Same(h.Name, house))
                    ?? throw new ArgumentException($"unknown house '{house}'; this map has {string.Join(", ", map.HouseTypes.Select(h => h.Name))}");
            }
            if (spec["strength"] != null) techno.Strength = Number(spec, "strength", 1, 256, " (256 is full strength)");
            if (spec["facing"] is string facing)
            {
                techno.Direction = directions.FirstOrDefault(d => d.ID.ToString() == facing || Same(d.Name, facing))
                    ?? throw new ArgumentException($"facing '{facing}' isn't one {techno.TechnoType.Name} can have: {string.Join(", ", directions.Select(d => $"{d.ID} ({d.Name})"))}");
            }
            if (spec["trigger"] is string trigger && !Trigger.IsEmpty(trigger))
            {
                Trigger found = map.Triggers.FirstOrDefault(t => Same(t.Name, trigger)) ?? throw Unknown("trigger", trigger);
                if (!ObjectEdit.EligibleTriggers(map, techno).Contains(found))
                {
                    throw new ArgumentException($"trigger '{found.Name}' can't be attached to {techno.TechnoType.Name}: neither its events nor its actions apply to that kind of object");
                }
                techno.Trigger = found.Name;
            }
        }

        private string Order(string order) => map.MissionTypes.FirstOrDefault(m => Same(m, order))
            ?? throw new ArgumentException($"unknown order '{order}'; use {string.Join(", ", map.MissionTypes)}");

        /// <summary>The infantry position a spec asks for: 0 to 4 as in the map file, or its name, such as TopLeft.</summary>
        private static int? Position(ObjectSpec spec)
        {
            if (!(spec["pos"] is string pos)) return null;
            string[] names = Enum.GetValues<InfantryStoppingType>().Select(s => InfantryGroup.GetStoppingTypeName(s).Replace(" ", "")).ToArray();
            int stop = Array.FindIndex(names, n => Same(n, pos.Replace(" ", "")));
            if (stop < 0 && int.TryParse(pos, out int number)) stop = number;
            if (stop >= 0 && stop < names.Length) return stop;
            throw new ArgumentException($"unknown infantry position '{pos}'; use {string.Join(", ", names.Select((n, i) => $"{i} ({n})"))}");
        }

        private static bool? YesNo(ObjectSpec spec, string property)
        {
            string value = spec[property];
            if (value == null) return null;
            if (Same(value, "yes")) return true;
            if (Same(value, "no")) return false;
            throw new ArgumentException($"{property} is yes or no, not '{value}'");
        }

        private static int Number(ObjectSpec spec, string property, int min, int max, string note)
        {
            if (int.TryParse(spec[property], out int number) && number >= min && number <= max) return number;
            throw new ArgumentException($"{property} is a number from {min} to {max}{note}, not '{spec[property]}'");
        }

        private void RequireExpansion(ITechnoType type)
        {
            if (!type.IsExpansionOnly || map.BasicSection.ExpansionEnabled) return;
            throw new ArgumentException($"{type.Name} is an expansion type, and this map doesn't have the Aftermath expansion enabled");
        }

        /// <summary>The object whose footprint covers the cell, or else the one placed there: a tree can stand beside its own cell.</summary>
        private static T ObjectAt<T>(OccupierSet<ICellOccupier> layer, Point at, string kind) where T : class, ICellOccupier =>
            layer[at] as T ?? layer.OfType<T>().Where(o => o.Location == at).Select(o => o.Occupier).FirstOrDefault()
                ?? throw new ArgumentException($"no {kind} at {Text(at)}");

        /// <summary>Objects may stand on a building, as the game's own maps have them; it is rarely meant, so it is reported.</summary>
        private void WarnIfSharing(string name, Point at, ICellOccupier placed, OccupierSet<ICellOccupier> otherLayer)
        {
            foreach (Point p in OccupierSet.GetOccupyPoints(at, placed.BaseOccupyMask))
            {
                if (!(otherLayer[p] is ICellOccupier other)) continue;
                if (!OccupierSet.GetOccupyPoints(otherLayer[other].Value, other.BaseOccupyMask).Contains(p)) continue;
                output.WriteLine($"warning: {name} at {Text(at)} shares cell {Text(p)} with {NameOf(other)}");
                return;
            }
        }

        private string Blocker(OccupierSet<ICellOccupier> layer, Point at, bool[,] mask)
        {
            Point cell = OccupierSet.GetOccupyPoints(at, mask).First(p => !map.Metrics.Contains(p) || layer[p] != null);
            return map.Metrics.Contains(cell) ? HeldBy(cell, NameOf(layer[cell])) : OutsideMap(cell);
        }

        private ObjectSpec Named(string value, string kind)
        {
            ObjectSpec spec = ObjectSpec.Named(value);
            spec.Accept(kind);
            OnMap(spec.At);
            return spec;
        }

        private ObjectSpec Cell(string value)
        {
            ObjectSpec spec = ObjectSpec.Cell(value);
            spec.Accept("a cell to erase");
            OnMap(spec.At);
            return spec;
        }

        private Point OnMap(Point at) => map.Metrics.Contains(at) ? at : throw new ArgumentException(OutsideMap(at));

        private string OutsideMap(Point at) => $"{Text(at)} is outside the map, which is {map.Metrics.Width}x{map.Metrics.Height} cells";

        private static T Find<T>(IEnumerable<T> types, Func<T, string> nameOf, string name, string kind) where T : class =>
            types.FirstOrDefault(t => Same(nameOf(t), name)) ?? throw Unknown(kind, name);

        private ArgumentException NoArt(string kind, string name) => new ArgumentException($"{kind} '{name}' has no art in theater {map.Theater.Name}");
        private static ArgumentException Unknown(string kind, string name) => new ArgumentException($"unknown {kind} '{name}'");
        private static ArgumentException Blocked(string name, Point at, string reason) => new ArgumentException($"can't place {name} at {Text(at)}: {reason}");
        private static string HeldBy(Point cell, string holder) => $"{Text(cell)} is held by {holder}";
        private static string NameOf(ICellOccupier occupier) => occupier switch
        {
            ITechno techno => techno.TechnoType.Name,
            Overlay overlay => overlay.Type.Name,
            _ => "infantry",
        };
        private static string Text(Point p) => $"{p.X},{p.Y}";
        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
