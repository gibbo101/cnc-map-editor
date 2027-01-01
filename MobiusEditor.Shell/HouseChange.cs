// Gives everything a house has and does in a map to another house: its objects, its teams, the triggers
// that are its own or name it, and its part as the player or the base player.
using System;
using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;

namespace MobiusEditor.Shell
{
    /// <summary>How much of a map is a house's.</summary>
    public readonly record struct HouseContents(int Buildings, int Units, int Infantry, int Teams, int Triggers)
    {
        public bool IsEmpty => this == default;

        public static HouseContents Of(Map map, HouseType house)
        {
            ITechno[] owned = HouseChange.Owners(map).Where(o => o.House == house).ToArray();
            return new HouseContents(owned.Count(o => o is Building), owned.Count(o => o is Unit), owned.Count(o => o is Infantry),
                map.TeamTypes.Count(t => t.House == house),
                map.Triggers.Count(t => house.Equals(t.House) || HouseChange.Named(t).Any(n => (n.Get() & 0xFF) == house.ID)));
        }

        public override string ToString() => IsEmpty ? "nothing" : string.Join(", ", new[]
        {
            Count(Buildings, "building"), Count(Units, "unit"), Count(Infantry, "soldier"), Count(Teams, "team"), Count(Triggers, "trigger"),
        }.Where(s => s != null));

        private static string Count(int number, string what) => number == 0 ? null : number + " " + what + (number == 1 ? "" : "s");
    }

    public sealed class HouseChange
    {
        private readonly Dictionary<HouseType, (HouseType To, bool Settings)> moves = new Dictionary<HouseType, (HouseType, bool)>();

        /// <summary>Lets a house give all it has to another, with its settings and alliances or without. Houses can swap.</summary>
        public void Give(HouseType from, HouseType to, bool settings) => moves[from] = (to, settings);

        public void Apply(IGamePlugin plugin)
        {
            Map map = plugin.Map;
            bool coop = plugin is ICoopMap { IsCoopMission: true };
            MoveSettings(map, coop);
            if (plugin is ICoopMap own) MoveSwitches(own);
            Move(map, moves.ToDictionary(m => m.Key, m => m.Value.To));
            // A co-op mission is always played by its first seat.
            if (!coop) map.BasicSection.Player = Moved(map.BasicSection.Player);
            map.BasicSection.BasePlayer = Moved(map.BasicSection.BasePlayer);
        }

        private string Moved(string name) => moves.Where(m => m.Key.Equals(name)).Select(m => m.Value.To.Name).FirstOrDefault() ?? name;

        private void MoveSettings(Map map, bool coop)
        {
            Dictionary<HouseType, Model.House> copies = map.Houses.Where(h => moves.ContainsKey(h.Type)).ToDictionary(h => h.Type, Copy);
            (HouseType From, HouseType To)[] replaced = moves.Where(m => m.Value.Settings).Select(m => (m.Key, m.Value.To)).ToArray();
            foreach ((HouseType from, HouseType to) in replaced)
            {
                Model.House target = map.Houses.First(h => h.Type == to);
                CopySettings(copies[from], target);
                target.Allies = copies[from].Allies;
                // In a co-op mission the lobby counts a seat for each player's house that is saved.
                if (!coop || !to.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase)) target.Enabled = true;
            }
            // A house left with nothing keeps its own allies; to all others, the new house is what the old one was.
            foreach (Model.House house in map.Houses.Where(h => replaced.Any(r => r.To == h.Type) || replaced.All(r => r.From != h.Type)))
            {
                AlliesMask was = house.Allies, now = was;
                foreach ((HouseType from, HouseType to) in replaced)
                {
                    now.Clear(from.ID);
                    now.Clear(to.ID);
                }
                foreach ((HouseType _, HouseType to) in replaced.Where(r => was.Contains(r.From.ID))) now.Set(to.ID);
                house.Allies = now;
            }
        }

        private void MoveSwitches(ICoopMap map)
        {
            (HouseType To, ManifestHouseSwitch Option, bool On)[] moved = moves.Where(m => m.Value.Settings)
                .SelectMany(m => map.HouseSwitches.Select(o => (m.Value.To, o, HouseSwitch.IsOn(map, m.Key, o)))).ToArray();
            foreach ((HouseType to, ManifestHouseSwitch option, bool on) in moved) HouseSwitch.Set(map, to, option, on);
        }

        private static Model.House Copy(Model.House house)
        {
            Model.House copy = house is RedAlert.House ? new RedAlert.House(house.Type) : new Model.House(house.Type);
            CopySettings(house, copy);
            copy.Allies = house.Allies;
            return copy;
        }

        private static void CopySettings(Model.House from, Model.House to)
        {
            (to.Credits, to.Edge, to.MaxBuilding, to.MaxUnit) = (from.Credits, from.Edge, from.MaxBuilding, from.MaxUnit);
            if (!(from is RedAlert.House f) || !(to is RedAlert.House t)) return;
            (t.MaxInfantry, t.MaxVessel, t.TechLevel, t.IQ, t.PlayerControl) = (f.MaxInfantry, f.MaxVessel, f.TechLevel, f.IQ, f.PlayerControl);
        }

        /// <summary>Gives each house's objects, teams and part in the script to the house it maps to.</summary>
        internal static void Move(Map map, IReadOnlyDictionary<HouseType, HouseType> to)
        {
            foreach (ITechno techno in Owners(map).Where(o => o.House != null && to.ContainsKey(o.House))) techno.House = to[techno.House];
            foreach (TeamType team in map.TeamTypes.Where(t => t.House != null && to.ContainsKey(t.House))) team.House = to[team.House];
            foreach (Trigger trigger in map.Triggers)
            {
                trigger.House = to.Where(m => m.Key.Equals(trigger.House)).Select(m => m.Value.Name).FirstOrDefault() ?? trigger.House;
                foreach ((Func<long> get, Action<long> set) in Named(trigger))
                {
                    HouseType named = to.Where(m => m.Key.ID == (get() & 0xFF)).Select(m => m.Value).FirstOrDefault();
                    if (named != null) set(named.ID);
                }
            }
            map.SetUnknownEntries(map.UnknownEntries.Select(u => u.WithOwnerChanged(to.ToDictionary(m => m.Key.Name, m => m.Value.Name, StringComparer.OrdinalIgnoreCase))).ToArray());
        }

        /// <summary>The objects that are someone's. A building the computer has yet to build is the base player's, whoever that is.</summary>
        internal static IEnumerable<ITechno> Owners(Map map)
        {
            foreach (Building b in map.Buildings.OfType<Building>().Select(b => b.Occupier).Where(b => b.IsPrebuilt)) yield return b;
            foreach (ICellOccupier o in map.Technos.OfType<ICellOccupier>().Select(t => t.Occupier))
            {
                if (o is Unit unit) yield return unit;
                else if (o is InfantryGroup group) foreach (Infantry man in group.Infantry.Where(i => i != null)) yield return man;
            }
        }

        /// <summary>The numbers in a trigger's events and actions that name a house.</summary>
        internal static IEnumerable<(Func<long> Get, Action<long> Set)> Named(Trigger trigger)
        {
            foreach (TriggerEvent e in new[] { trigger.Event1, trigger.Event2 }.Where(e => TriggerArgTypes.ForEvent(e.EventType) == TriggerArgType.HouseType)) yield return (() => e.Data, n => e.Data = n);
            foreach (TriggerAction a in new[] { trigger.Action1, trigger.Action2 }.Where(a => TriggerArgTypes.ForAction(a.ActionType) == TriggerArgType.HouseType)) yield return (() => a.Data, n => a.Data = n);
        }

        /// <summary>Puts back, when called, who owns what and whom the script names, in the map's teams and triggers of that moment.</summary>
        internal static Action Remember(Map map)
        {
            (ITechno Object, HouseType House)[] owners = Owners(map).Select(o => (o, o.House)).ToArray();
            HouseType[] teams = map.TeamTypes.Select(t => t.House).ToArray();
            string[] triggers = map.Triggers.Select(t => t.House).ToArray();
            long[] named = map.Triggers.SelectMany(Named).Select(n => n.Get()).ToArray();
            UnknownEntry[] kept = map.UnknownEntries.ToArray();
            return () =>
            {
                foreach ((ITechno techno, HouseType house) in owners) techno.House = house;
                foreach ((TeamType team, HouseType house) in map.TeamTypes.Zip(teams)) team.House = house;
                foreach ((Trigger trigger, string house) in map.Triggers.Zip(triggers)) trigger.House = house;
                foreach (((Func<long> _, Action<long> set), long number) in map.Triggers.SelectMany(Named).ToArray().Zip(named)) set(number);
                map.SetUnknownEntries(kept);
            };
        }
    }
}
