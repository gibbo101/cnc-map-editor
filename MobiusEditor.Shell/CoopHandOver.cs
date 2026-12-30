using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;

namespace MobiusEditor.Shell
{
    /// <summary>
    /// Makes a single-player mission's player the first of its co-op players: the first gets everything the player's house
    /// has and does in the script, and all of them its settings and a start.
    /// </summary>
    internal static class CoopHandOver
    {
        /// <summary>The house a map's single player plays, when it has something to hand over; otherwise null.</summary>
        public static HouseType From(Map map)
        {
            HouseType player = map.HouseTypes.FirstOrDefault(h => h.Equals(map.BasicSection.Player));
            if (player == null || player.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase)) return null;
            return Owners(map).Any(o => o.Get() == player) || map.TeamTypes.Any(t => t.House == player) ? player : null;
        }

        public static void Run(Map map, HouseType player, HouseType[] seats)
        {
            Model.House old = map.Houses.First(h => h.Type == player);
            foreach (Model.House house in map.Houses.Where(h => h.Allies.Contains(player.ID)))
            {
                AlliesMask allies = house.Allies;
                foreach (HouseType seat in seats) allies.Set(seat.ID);
                house.Allies = allies;
            }
            foreach (Model.House house in map.Houses.Where(h => seats.Contains(h.Type)))
            {
                house.Allies = old.Allies;
                house.Credits = old.Credits;
                house.Edge = old.Edge;
                house.MaxBuilding = old.MaxBuilding;
                house.MaxUnit = old.MaxUnit;
                if (!(house is RedAlert.House to) || !(old is RedAlert.House from)) continue;
                to.MaxInfantry = from.MaxInfantry;
                to.MaxVessel = from.MaxVessel;
                to.TechLevel = from.TechLevel;
            }
            foreach ((Func<HouseType> get, Action<HouseType> set) in Owners(map).Where(o => o.Get() == player)) set(seats[0]);
            foreach (TeamType team in map.TeamTypes.Where(t => t.House == player)) team.House = seats[0];
            foreach (Trigger trigger in map.Triggers)
            {
                if (player.Equals(trigger.House)) trigger.House = seats[0].Name;
                foreach (TriggerEvent e in new[] { trigger.Event1, trigger.Event2 }.Where(e => TriggerArgTypes.ForEvent(e.EventType) == TriggerArgType.HouseType && (e.Data & 0xFF) == player.ID)) e.Data = seats[0].ID;
                foreach (TriggerAction a in new[] { trigger.Action1, trigger.Action2 }.Where(a => TriggerArgTypes.ForAction(a.ActionType) == TriggerArgType.HouseType && (a.Data & 0xFF) == player.ID)) a.Data = seats[0].ID;
            }
        }

        /// <summary>
        /// Frees the waypoints that are the players' starts by giving the script's own points among them other numbers, then
        /// puts each start that has no place beside the single player's.
        /// </summary>
        public static void PlaceStarts(Map map, int seats)
        {
            for (int start = 0; start < seats; ++start)
            {
                (Func<long> Get, Action<long> Set)[] uses = WaypointUses(map).Where(u => u.Get() == start).ToArray();
                if (uses.Length == 0 || !map.Waypoints[start].Cell.HasValue) continue;
                int free = Array.FindIndex(map.Waypoints, w => w.Flags == WaypointFlag.None && !w.Cell.HasValue);
                if (free < 0) return;
                (map.Waypoints[free].Cell, map.Waypoints[start].Cell) = (map.Waypoints[start].Cell, null);
                foreach ((Func<long> _, Action<long> set) in uses) set(free);
            }
            if (!(map.Waypoints.FirstOrDefault(w => w.Flags.HasFlag(WaypointFlag.Home))?.Cell is int home) || !map.Metrics.GetLocation(home, out Point at)) return;
            for (int start = 0; start < seats; ++start)
            {
                int x = at.X + start < map.Bounds.Right ? at.X + start : at.X - start;
                if (!map.Waypoints[start].Cell.HasValue && map.Metrics.GetCell(new Point(x, at.Y), out int cell)) map.Waypoints[start].Cell = cell;
            }
        }

        /// <summary>Every place where the script names a waypoint by its number.</summary>
        private static IEnumerable<(Func<long> Get, Action<long> Set)> WaypointUses(Map map)
        {
            foreach (TeamType team in map.TeamTypes)
            {
                yield return (() => team.Origin, n => team.Origin = (int)n);
                foreach (TeamTypeMission order in team.Missions.Where(m => m.Mission.ArgType == TeamMissionArgType.Waypoint)) yield return (() => order.Argument, n => order.Argument = (int)n);
            }
            foreach (Trigger trigger in map.Triggers)
            {
                foreach (TriggerEvent e in new[] { trigger.Event1, trigger.Event2 }.Where(e => TriggerArgTypes.ForEvent(e.EventType) == TriggerArgType.Waypoint)) yield return (() => e.Data, n => e.Data = n);
                foreach (TriggerAction a in new[] { trigger.Action1, trigger.Action2 }.Where(a => TriggerArgTypes.ForAction(a.ActionType) == TriggerArgType.Waypoint)) yield return (() => a.Data, n => a.Data = n);
            }
        }

        /// <summary>Puts back, when called, who owns what, where the waypoints are and what the script does as they are now.</summary>
        public static Action Remember(Map map)
        {
            List<Action> restore = new List<Action>();
            foreach (Waypoint waypoint in map.Waypoints)
            {
                int? cell = waypoint.Cell;
                restore.Add(() => waypoint.Cell = cell);
            }
            foreach ((Func<long> get, Action<long> set) in WaypointUses(map))
            {
                long number = get();
                restore.Add(() => set(number));
            }
            foreach ((Func<HouseType> get, Action<HouseType> set) in Owners(map))
            {
                HouseType owner = get();
                restore.Add(() => set(owner));
            }
            foreach (TeamType team in map.TeamTypes)
            {
                HouseType owner = team.House;
                restore.Add(() => team.House = owner);
            }
            foreach (Trigger trigger in map.Triggers)
            {
                (string house, long event1, long event2, long action1, long action2) = (trigger.House, trigger.Event1.Data, trigger.Event2.Data, trigger.Action1.Data, trigger.Action2.Data);
                restore.Add(() => (trigger.House, trigger.Event1.Data, trigger.Event2.Data, trigger.Action1.Data, trigger.Action2.Data) = (house, event1, event2, action1, action2));
            }
            return () => restore.ForEach(r => r());
        }

        private static IEnumerable<(Func<HouseType> Get, Action<HouseType> Set)> Owners(Map map)
        {
            foreach (Building b in map.Buildings.OfType<Building>().Select(b => b.Occupier).Where(b => b.IsPrebuilt)) yield return (() => b.House, h => b.House = h);
            foreach (ICellOccupier o in map.Technos.OfType<ICellOccupier>().Select(t => t.Occupier))
            {
                if (o is Unit unit) yield return (() => unit.House, h => unit.House = h);
                else if (o is InfantryGroup group) foreach (Infantry man in group.Infantry.Where(i => i != null)) yield return (() => man.House, h => man.House = h);
            }
        }
    }
}
