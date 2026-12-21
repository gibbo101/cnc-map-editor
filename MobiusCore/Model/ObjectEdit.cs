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
        /// Renumbers every building in the AI's rebuild base 0..n-1, with the edited one at its requested
        /// (clamped) slot. No-op when the edited building is outside the base.
        /// </summary>
        public static void AdjustBuildPriorities(Map map, Building edited)
        {
            if (edited.BasePriority < 0)
            {
                return;
            }
            List<Building> baseBuildings = map.Buildings.OfType<Building>()
                .OrderBy(b => { map.Metrics.GetCell(b.Location, out int cell); return cell; })
                .Select(b => b.Occupier)
                .Where(b => b.BasePriority >= 0)
                .ToList();
            int newPriority = Math.Max(0, Math.Min(baseBuildings.Count - 1, edited.BasePriority));
            List<Building> sorted = baseBuildings.OrderBy(b => b.BasePriority).ToList();
            sorted.Remove(edited);
            sorted.Insert(newPriority, edited);
            for (int i = 0; i < sorted.Count; ++i)
            {
                sorted[i].BasePriority = i;
            }
        }

        /// <summary>Closes the gap when a building leaves the rebuild base.</summary>
        public static void CompactBuildPriorities(Map map)
        {
            Building[] baseBuildings = map.Buildings.OfType<Building>()
                .Select(b => b.Occupier)
                .Where(b => b.BasePriority >= 0)
                .OrderBy(b => b.BasePriority)
                .ToArray();
            for (int i = 0; i < baseBuildings.Length; ++i)
            {
                baseBuildings[i].BasePriority = i;
            }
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
