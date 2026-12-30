using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Model;
using MobiusEditor.TiberianDawn;

namespace MobiusEditor.Headless
{
    /// <summary>
    /// The changes Tiberian Dawn's own code makes to five of its missions as it reads them, by file name. The technician of
    /// GDI 8 is there from the start here, where Tiberian Dawn has him leave the Technology Center as it falls.
    /// </summary>
    internal static class MissionFixes
    {
        public static void Apply(string mapPath, Map map)
        {
            switch (Path.GetFileNameWithoutExtension(mapPath).ToLowerInvariant())
            {
                case "scg08eb":
                    foreach (Infantry man in map.Technos.OfType<InfantryGroup>().SelectMany(g => g.Occupier.Infantry).Where(i => i != null && i.Type.Equals("c7"))) man.Type = map.AllInfantryTypes.First(t => t.Equals("c5"));
                    break;
                case "scb09ea":
                    Carry(map, "hq", "dely");
                    break;
                case "scb10ea":
                    if (Carry(map, "miss", "miss")) Add(map, "miss", EventTypes.EVENT_DESTROYED, ActionTypes.ACTION_ALLOWWIN);
                    break;
                case "scb13eb":
                    foreach (Trigger t in map.Triggers.Where(t => Is(t.Name, "xxxx"))) t.PersistentType = TriggerPersistentType.Persistent;
                    int[] entered = { 276, 340, 404, 468 };
                    foreach (CellTrigger cell in map.CellTriggers.Where(c => entered.Contains(c.Cell)).Select(c => c.Value).ToArray()) cell.Trigger = "prod";
                    Add(map, "prod", EventTypes.EVENT_PLAYER_ENTERED, ActionTypes.ACTION_BEGIN_PRODUCTION);
                    break;
                case "scb13ec":
                    Carry(map, "hq", "delx");
                    break;
            }
        }

        private static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Gives GDI's first building of a type that carries no trigger this one.</summary>
        private static bool Carry(Map map, string type, string trigger)
        {
            Building building = map.Buildings.OfType<Building>().OrderBy(b => b.Location.Y).ThenBy(b => b.Location.X).Select(b => b.Occupier)
                .FirstOrDefault(b => b.IsPrebuilt && b.Type.Equals(type) && b.House.Equals("GoodGuy") && Trigger.IsEmpty(b.Trigger));
            if (building != null) building.Trigger = trigger;
            return building != null;
        }

        private static void Add(Map map, string name, string eventType, string action)
        {
            if (map.Triggers.Any(t => Is(t.Name, name))) return;
            Trigger trigger = new Trigger { Name = name, House = "BadGuy" };
            trigger.Event1.EventType = eventType;
            trigger.Action1.ActionType = action;
            map.Triggers = map.Triggers.Concat(new[] { trigger }).ToList();
        }
    }
}
