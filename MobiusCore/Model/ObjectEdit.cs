// Placement and property rules for buildings, units, infantry and terrain. A new object gets the
// fork's defaults: full strength, north facing, the type's own order. Null means it can't stand there.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;

namespace MobiusEditor.Model
{
    public static class ObjectEdit
    {
        public static Unit PlaceUnit(Map map, UnitType type, HouseType house, Point location)
        {
            Unit unit = new Unit
            {
                Type = type,
                House = house,
                Strength = 256,
                Direction = map.UnitDirectionTypes.First(d => d.Facing == FacingType.North),
                Mission = map.GetDefaultMission(type),
            };
            return map.Technos.Add(location, unit) ? unit : null;
        }

        public static Terrain PlaceTerrain(Map map, TerrainType type, Point location)
        {
            Terrain terrain = new Terrain { Type = type };
            return map.Technos.Add(location, terrain) ? terrain : null;
        }

        /// <summary>
        /// Places one infantryman in the first free stop of those given, in order (all five when null);
        /// the shared group appears with the first man. Null when none is free or the cell is held.
        /// </summary>
        public static Infantry PlaceInfantry(Map map, InfantryType type, HouseType house, Point location, IEnumerable<int> stops = null)
        {
            if (!map.Metrics.Contains(location)) return null;
            ICellOccupier techno = map.Technos[location];
            InfantryGroup group = techno as InfantryGroup ?? (techno == null ? new InfantryGroup() : null);
            if (group == null) return null;
            int stop = (stops ?? Enumerable.Range(0, group.Infantry.Length)).Where(i => group.Infantry[i] == null).DefaultIfEmpty(-1).First();
            if (stop < 0 || (techno == null && !map.Technos.Add(location, group))) return null;
            Infantry infantry = new Infantry(group)
            {
                Type = type,
                House = house,
                Strength = 256,
                Direction = map.UnitDirectionTypes.First(d => d.Facing == FacingType.North),
                Mission = map.GetDefaultMission(type),
            };
            group.Infantry[stop] = infantry;
            return infantry;
        }

        /// <summary>Removes the infantryman at a stop; the group leaves the map with its last man.</summary>
        public static void RemoveInfantry(Map map, InfantryGroup group, int stop)
        {
            group.Infantry[stop] = null;
            if (group.Infantry.All(i => i == null)) map.Technos.Remove(group);
        }

        /// <summary>
        /// Places a prebuilt building outside the rebuild base, with its bib. What it replaced comes back
        /// for undo: hand-placed smudge under the bib, and the overlay under a wall-type building.
        /// </summary>
        public static Building PlaceBuilding(Map map, BuildingType type, HouseType house, Point location, out Dictionary<Point, Smudge> replacedSmudge, out Overlay replacedOverlay)
        {
            replacedSmudge = null;
            replacedOverlay = null;
            Building building = new Building
            {
                Type = type,
                House = house,
                Strength = 256,
                Direction = map.BuildingDirectionTypes.First(d => d.Facing == FacingType.North),
            };
            if (!map.Buildings.CanAdd(location, building)) return null;
            replacedSmudge = LooseSmudgeUnderBib(map, building, location);
            replacedOverlay = type.IsWall ? map.Overlay[location] : null;
            if (!map.Buildings.Add(location, building)) return null;
            if (replacedOverlay != null) map.Overlay[location] = null;
            return building;
        }

        /// <summary>The hand-placed smudge a building's bib would cover at a location; empty when there is none.</summary>
        public static Dictionary<Point, Smudge> LooseSmudgeUnderBib(Map map, Building building, Point location)
        {
            Dictionary<Point, Smudge> loose = new Dictionary<Point, Smudge>();
            foreach (Point p in building.GetBib(location, map.SmudgeTypes)?.Keys ?? Enumerable.Empty<Point>())
            {
                Smudge old = map.Smudge[p];
                if (old != null && !old.IsAutoBib) loose[p] = old;
            }
            return loose;
        }

        /// <summary>Removes a building; one that was in the rebuild base closes the gap it leaves.</summary>
        public static void RemoveBuilding(Map map, Building building)
        {
            map.Buildings.Remove(building);
            if (building.BasePriority >= 0) CompactBuildPriorities(map);
        }

        /// <summary>The rules every change to a building's properties ends with: its own invariants, then consecutive base priorities.</summary>
        public static void ApplyBuildingRules(IGamePlugin plugin, Building building)
        {
            NormalizeBuilding(plugin, building);
            if (building.BasePriority >= 0) AdjustBuildPriorities(plugin.Map, building);
            else CompactBuildPriorities(plugin.Map);
        }

        /// <summary>The types a placed object can become: soldiers any soldier, units those that move as they do.</summary>
        public static IEnumerable<ITechnoType> ChangeableTypes(Map map, ITechno techno)
        {
            switch (techno)
            {
                case Infantry _: return map.InfantryTypes;
                case Unit unit: return map.UnitTypes.Where(t => t.IsAircraft == unit.Type.IsAircraft && t.IsVessel == unit.Type.IsVessel);
                default: return Enumerable.Empty<ITechnoType>();
            }
        }

        /// <summary>The triggers whose event or action applies to this kind of object.</summary>
        public static IEnumerable<Trigger> EligibleTriggers(Map map, ITechno techno)
        {
            switch (techno)
            {
                case Building _: return map.FilterStructureTriggers();
                case Terrain _: return map.FilterTerrainTriggers();
                default: return map.FilterUnitTriggers();
            }
        }

        /// <summary>
        /// Renumbers the AI's rebuild base 0..n-1, kept entries included, with the edited building at its
        /// requested (clamped) slot. No-op when the edited building is outside the base.
        /// </summary>
        public static void AdjustBuildPriorities(Map map, Building edited)
        {
            if (edited.BasePriority < 0)
            {
                return;
            }
            List<object> order = RebuildOrder(map);
            int newPriority = Math.Max(0, Math.Min(order.Count - 1, edited.BasePriority));
            order.Remove(edited);
            order.Insert(newPriority, edited);
            Renumber(map, order);
        }

        /// <summary>The rebuild base in order: placed buildings and the kept entries among them.</summary>
        private static List<object> RebuildOrder(Map map)
        {
            return map.Buildings.OfType<Building>()
                .OrderBy(b => { map.Metrics.GetCell(b.Location, out int cell); return cell; })
                .Where(b => b.Occupier.BasePriority >= 0)
                .Select(b => (Priority: b.Occupier.BasePriority, Item: (object)b.Occupier))
                .Concat(map.UnknownEntries.Where(u => u.Section == "Base").Select(u => (Priority: int.Parse(u.Key), Item: (object)u)))
                .OrderBy(e => e.Priority).Select(e => e.Item).ToList();
        }

        /// <summary>How many entries the rebuild base has, kept ones included.</summary>
        public static int RebuildBaseSize(Map map) => RebuildOrder(map).Count;

        private static void Renumber(Map map, List<object> order)
        {
            Dictionary<UnknownEntry, UnknownEntry> renumbered = new Dictionary<UnknownEntry, UnknownEntry>();
            for (int i = 0; i < order.Count; ++i)
            {
                if (order[i] is Building building) building.BasePriority = i;
                else if (order[i] is UnknownEntry entry) renumbered[entry] = entry.WithKey(i.ToString());
            }
            map.SetUnknownEntries(map.UnknownEntries.Select(u => renumbered.TryGetValue(u, out UnknownEntry r) ? r : u));
        }

        /// <summary>Closes the gap when a building leaves the rebuild base.</summary>
        public static void CompactBuildPriorities(Map map)
        {
            Renumber(map, RebuildOrder(map));
        }

        /// <summary>The fork's building invariants, applied after every edit.</summary>
        public static void NormalizeBuilding(IGamePlugin plugin, Building building)
        {
            if (building.BasePriority < 0 && !building.IsPrebuilt)
            {
                building.IsPrebuilt = true;
            }
            if (!building.IsPrebuilt)
            {
                HouseType baseHouse = plugin.Map.GetBaseHouse(plugin.GameInfo);
                if (baseHouse != null && baseHouse.ID >= 0)
                {
                    building.House = baseHouse;
                }
                building.Strength = 256;
                building.Direction = plugin.Map.BuildingDirectionTypes.First(d => d.Facing == FacingType.North);
                building.Trigger = Model.Trigger.None;
                building.Sellable = false;
                building.Rebuild = false;
            }
        }
    }
}
