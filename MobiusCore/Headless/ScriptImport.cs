using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using RA = MobiusEditor.RedAlert;
using TD = MobiusEditor.TiberianDawn;

namespace MobiusEditor.Headless
{
    /// <summary>
    /// Turns a Tiberian Dawn map's teams and triggers into Red Alert ones that do the same. What Tiberian Dawn would
    /// never carry out, or Red Alert can't, is left out and named in the notes.
    /// </summary>
    internal sealed class ScriptImport
    {
        /// <summary>The numbers Tiberian Factions gives Tiberian Dawn's special weapons.</summary>
        private const int IonCannon = 8, NuclearStrike = 9, Airstrike = 21;
        /// <summary>Set once the player has met a win condition that an Allow Win still holds back.</summary>
        private const int WinPending = 26;
        private static readonly int[] AllowWinGlobals = { 27, 25, 24, 23, 22, 21, 20, 19, 18 };
        /// <summary>Tiberian Dawn checks no house for being destroyed in the first 30 seconds; in tenths of a minute.</summary>
        private const int SafeStart = 5;
        private const int FlareWaypoint = 25, FirstLanding = 40;
        private const string Transport = "lst", CivilianTarget = "Civilians";

        private static readonly Dictionary<string, string> HouseEvents = new Dictionary<string, string>
        {
            [TD.EventTypes.EVENT_ALL_DESTROYED] = RA.EventTypes.TEVENT_ALL_DESTROYED,
            [TD.EventTypes.EVENT_UNITS_DESTROYED] = RA.EventTypes.TEVENT_UNITS_DESTROYED,
            [TD.EventTypes.EVENT_BUILDINGS_DESTROYED] = RA.EventTypes.TEVENT_BUILDINGS_DESTROYED,
        };

        private static readonly Dictionary<string, string> ObjectEvents = new Dictionary<string, string>
        {
            [TD.EventTypes.EVENT_DESTROYED] = RA.EventTypes.TEVENT_DESTROYED,
            [TD.EventTypes.EVENT_DISCOVERED] = RA.EventTypes.TEVENT_DISCOVERED,
            [TD.EventTypes.EVENT_ATTACKED] = RA.EventTypes.TEVENT_ATTACKED,
        };

        private static readonly Dictionary<string, string> NumberEvents = new Dictionary<string, string>
        {
            [TD.EventTypes.EVENT_TIME] = RA.EventTypes.TEVENT_TIME,
            [TD.EventTypes.EVENT_CREDITS] = RA.EventTypes.TEVENT_CREDITS,
            [TD.EventTypes.EVENT_NUNITS_DESTROYED] = RA.EventTypes.TEVENT_NUNITS_DESTROYED,
            [TD.EventTypes.EVENT_NBUILDINGS_DESTROYED] = RA.EventTypes.TEVENT_NBUILDINGS_DESTROYED,
        };

        private static readonly Regex DestroyTrigger = new Regex("^Dstry Trig '(\\w+)'$", RegexOptions.IgnoreCase);

        private readonly Map from, ra;
        private readonly Func<Point, Point> to;
        private readonly Func<string, HouseType, ITechnoType> techno;
        private readonly Func<string, HouseType, BuildingType> building;
        private readonly HovercraftLanding landing;
        private readonly HouseType player, opponent;
        private readonly Dictionary<string, List<(bool IsCell, HouseType Owner)>> links = new Dictionary<string, List<(bool, HouseType)>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> kept = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> teams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly SortedDictionary<string, SortedSet<string>> leftOut = new SortedDictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
        private bool attacksWithoutEnd;

        /// <param name="to">Where a cell of the Tiberian Dawn map is in the new one, whose ground is already there.</param>
        /// <param name="techno">The mod's unit or infantry type for a Tiberian Dawn name and its owner.</param>
        /// <param name="building">The mod's building type for a Tiberian Dawn name and its owner.</param>
        /// <param name="ground">What a tile of the new map is in the game.</param>
        public ScriptImport(Map from, Map ra, HouseType player, HouseType opponent, Func<Point, Point> to,
            Func<string, HouseType, ITechnoType> techno, Func<string, HouseType, BuildingType> building, Func<Template, LandType> ground)
        {
            this.from = from;
            this.ra = ra;
            this.player = player;
            this.opponent = opponent;
            this.to = to;
            this.techno = techno;
            this.building = building;
            landing = new HovercraftLanding(from, ra, to, ground);
        }

        /// <summary>The buildings a trigger wins the mission for capturing, by Tiberian Dawn name and trigger.</summary>
        public bool WinsWhenCaptured(string trigger) => kept.ContainsKey(trigger ?? "") && from.Triggers.Any(t => Same(t.Name, trigger) && t.Action1.ActionType == TD.ActionTypes.ACTION_WINLOSE);

        /// <summary>The name an object or cell keeps its trigger by: "None" when the trigger was left out.</summary>
        public string Kept(string trigger) => kept.TryGetValue(trigger ?? "", out string name) ? name : Trigger.None;

        public void Run()
        {
            ConvertTeams();
            FindLinks();
            ChooseTriggers();
            ConvertTriggers();
            foreach ((int cell, CellTrigger trigger) in from.CellTriggers)
            {
                if (from.Metrics.GetLocation(cell, out Point p) && !Trigger.IsEmpty(Kept(trigger.Trigger)) && ra.Metrics.GetCell(to(p), out int target)) ra.CellTriggers[target] = new CellTrigger(Kept(trigger.Trigger));
            }
        }

        public IEnumerable<string> Notes()
        {
            if (ra.Triggers.Count + ra.TeamTypes.Count > 0) yield return $"Converted {ra.Triggers.Count} trigger(s) and {ra.TeamTypes.Count} team(s). Play the mission through before you share it.";
            foreach (KeyValuePair<string, SortedSet<string>> reason in leftOut) yield return reason.Key + ": " + string.Join(", ", reason.Value) + ".";
            if (attacksWithoutEnd) yield return "Teams with an attack order keep attacking: Tiberian Dawn ends the order after a time and Red Alert doesn't.";
        }

        private void LeaveOut(string reason, string what)
        {
            if (!leftOut.TryGetValue(reason, out SortedSet<string> names)) leftOut[reason] = names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            names.Add(what);
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        private HouseType House(string name) => Model.House.IsEmpty(name) ? null : ra.HouseTypes.FirstOrDefault(h => Same(h.Name, name));

        private void ConvertTeams()
        {
            foreach (TeamType team in from.TeamTypes)
            {
                HouseType owner = House(team.House?.Name);
                TeamType target = new TeamType
                {
                    Name = team.Name, House = owner, IsRoundAbout = team.IsRoundAbout, IsSuicide = team.IsSuicide, IsAutocreate = team.IsAutocreate,
                    IsPrebuilt = team.IsPrebuilt, IsReinforcable = team.IsReinforcable, RecruitPriority = team.RecruitPriority, InitNum = team.InitNum, MaxAllowed = team.MaxAllowed,
                };
                foreach (TeamTypeClass member in team.Classes.Where(c => owner != null))
                {
                    ITechnoType type = techno(member.Type.Name, owner);
                    if (type == null) LeaveOut("The mod has no type for these members of teams", member.Type.Name);
                    else target.Classes.Add(new TeamTypeClass { Type = type, Count = member.Count });
                }
                if (target.Classes.Count == 0)
                {
                    LeaveOut("Teams left out because nobody is in them", team.Name);
                    continue;
                }
                bool lands = team.Classes.Any(c => Same(c.Type.Name, Transport));
                if (lands && !Land(target))
                {
                    LeaveOut("Hovercraft teams left out because the map has no shore they can land at", team.Name);
                    continue;
                }
                int added = target.Missions.Count;
                foreach (TeamTypeMission order in team.Missions) target.Missions.Add(Order(order, lands, added));
                teams[team.Name] = team.Name;
                ra.TeamTypes.Add(target);
            }
        }

        private static TeamTypeMission Do(TeamMission order, int argument) => new TeamTypeMission { Mission = order, Argument = argument };

        /// <summary>Red Alert's order for a Tiberian Dawn one: always one for one, as a jump counts them.</summary>
        private TeamTypeMission Order(TeamTypeMission order, bool lands, int added)
        {
            string name = order.Mission.Mission;
            TeamMission attack = RA.TeamMissionTypes.AttackFor(ra);
            if (name == TD.TeamMissionTypes.Move.Mission || name == TD.TeamMissionTypes.Unload.Mission)
            {
                if (order.Argument < 0) return Do(RA.TeamMissionTypes.Guard, 1);
                return Do(name == TD.TeamMissionTypes.Move.Mission ? RA.TeamMissionTypes.Move : RA.TeamMissionTypes.Unload, WaypointNumber(order.Argument));
            }
            if (name == TD.TeamMissionTypes.AttackBase.Mission) return Attack(attack, "Buildings");
            if (name == TD.TeamMissionTypes.AttackUnits.Mission || name == TD.TeamMissionTypes.Rampage.Mission) return Attack(attack, "Anything");
            if (name == TD.TeamMissionTypes.AttackCivilians.Mission) return Attack(attack, CivilianTarget);
            if (name == TD.TeamMissionTypes.Guard.Mission || name == TD.TeamMissionTypes.DefendBase.Mission) return Do(RA.TeamMissionTypes.Guard, order.Argument);
            if (name == TD.TeamMissionTypes.Loop.Mission) return Do(RA.TeamMissionTypes.Loop, order.Argument + added);
            // A hovercraft leaves by itself once it has unloaded.
            if (name == TD.TeamMissionTypes.MoveToCell.Mission && !lands && from.Metrics.GetLocation(order.Argument, out Point p) && ra.Metrics.GetCell(to(p), out int cell)) return Do(RA.TeamMissionTypes.Movecell, cell);
            if (name != TD.TeamMissionTypes.MoveToCell.Mission) LeaveOut("Orders Red Alert lacks, now no wait at all", name);
            return Do(RA.TeamMissionTypes.Guard, 0);
        }

        private TeamTypeMission Attack(TeamMission attack, string target)
        {
            attacksWithoutEnd = true;
            (int Value, string Label)[] options = attack.DropdownOptions;
            return Do(attack, options.Where(o => o.Label == target).Concat(options.Where(o => o.Label == "Anything")).First().Value);
        }

        /// <summary>The Red Alert number of a Tiberian Dawn waypoint: the two with a name have other numbers there.</summary>
        private int WaypointNumber(int number)
        {
            const WaypointFlag named = WaypointFlag.Home | WaypointFlag.Reinforce;
            WaypointFlag flag = number < from.Waypoints.Length ? from.Waypoints[number].Flags & named : WaypointFlag.None;
            return flag == WaypointFlag.None ? number : Array.FindIndex(ra.Waypoints, w => (w.Flags & flag) != 0);
        }

        /// <summary>Has a hovercraft team land where Tiberian Dawn lands it; false when the map has no such shore.</summary>
        private bool Land(TeamType team)
        {
            if (!(landing.Water is int cell)) return false;
            int number = Enumerable.Range(FirstLanding, ra.Waypoints.Length - FirstLanding).First(i => !ra.Waypoints[i].Cell.HasValue || ra.Waypoints[i].Cell == cell);
            ra.Waypoints[number].Cell = cell;
            team.Origin = number;
            team.Missions.Add(Do(RA.TeamMissionTypes.Move, number));
            team.Missions.Add(Do(RA.TeamMissionTypes.Unload, number));
            return true;
        }

        private void FindLinks()
        {
            void Link(string trigger, bool isCell, HouseType owner)
            {
                if (Trigger.IsEmpty(trigger)) return;
                if (!links.TryGetValue(trigger, out List<(bool, HouseType)> list)) links[trigger] = list = new List<(bool, HouseType)>();
                list.Add((isCell, owner));
            }
            foreach (Building b in from.Buildings.OfType<Building>().Select(b => b.Occupier).Where(b => b.IsPrebuilt)) Link(b.Trigger, false, House(b.House?.Name));
            foreach (ICellOccupier o in from.Technos.OfType<ICellOccupier>().Select(t => t.Occupier))
            {
                if (o is Unit unit) Link(unit.Trigger, false, House(unit.House?.Name));
                else if (o is Terrain tree) Link(tree.Trigger, false, null);
                else if (o is InfantryGroup group) foreach (Infantry man in group.Infantry.Where(i => i != null)) Link(man.Trigger, false, House(man.House?.Name));
            }
            foreach ((int _, CellTrigger trigger) in from.CellTriggers) Link(trigger.Trigger, true, null);
        }

        private List<(bool IsCell, HouseType Owner)> LinksOf(Trigger t) => links.TryGetValue(t.Name, out List<(bool, HouseType)> list) ? list : new List<(bool, HouseType)>();

        /// <summary>Keeps the triggers that can go off, dropping also those that act on a dropped one.</summary>
        private void ChooseTriggers()
        {
            foreach (Trigger t in from.Triggers) kept[t.Name] = t.Name;
            for (bool changed = true; changed;)
            {
                changed = false;
                foreach (Trigger t in from.Triggers.Where(t => kept.ContainsKey(t.Name)))
                {
                    if (!(NeverActs(t) is string why)) continue;
                    LeaveOut("Triggers left out because " + why, t.Name);
                    kept.Remove(t.Name);
                    changed = true;
                }
            }
        }

        /// <summary>
        /// Why Tiberian Dawn never springs a trigger or carries it out, or null. A trigger that names a house counts as one
        /// more object carrying it, so one that waits for all its objects never goes off.
        /// </summary>
        private string NeverActs(Trigger t)
        {
            string e = t.Event1.EventType, action = t.Action1.ActionType;
            bool isObject = ObjectEvents.ContainsKey(e), hasHouse = House(t.House) != null;
            if (TriggerEvent.IsEmpty(e)) return "they have no event";
            if (TriggerAction.IsEmpty(action)) return "they have no action";
            if (hasHouse && t.PersistentType == TriggerPersistentType.SemiPersistent && isObject) return "they wait for all their objects and also name a house";
            if (!hasHouse && !isObject && e != TD.EventTypes.EVENT_ANY) return "their event needs a house";
            if (e == TD.EventTypes.EVENT_ANY != (action == TD.ActionTypes.ACTION_WINLOSE)) return "\"Any\" and \"Cap=Win/Des=Lose\" only work with each other";
            if ((isObject || e == TD.EventTypes.EVENT_ANY) && LinksOf(t).Count == 0 && !(e == TD.EventTypes.EVENT_ATTACKED && hasHouse)) return "nothing on the map carries them";
            if (e == TD.EventTypes.EVENT_BUILD && Built(t) == null) return "the mod lacks the building they wait for";
            if (NamesTeam(action) && !teams.ContainsKey(t.Action1.Team ?? "")) return "their team isn't there";
            if (DestroyTrigger.Match(action) is { Success: true } destroyed && !kept.ContainsKey(destroyed.Groups[1].Value)) return "the trigger they destroy isn't there";
            if (action == TD.ActionTypes.ACTION_ALLOWWIN && !hasHouse) return "\"Allow Win\" needs a house";
            return null;
        }

        private static bool NamesTeam(string action) => action == TD.ActionTypes.ACTION_REINFORCEMENTS || action == TD.ActionTypes.ACTION_CREATE_TEAM || action == TD.ActionTypes.ACTION_DESTROY_TEAM;

        private BuildingType Built(Trigger t) => from.BuildingTypes.FirstOrDefault(b => b.ID == t.Event1.Data) is BuildingType type ? building(type.Name, House(t.House)) : null;

        private void ConvertTriggers()
        {
            Trigger[] all = from.Triggers.Where(t => kept.ContainsKey(t.Name)).ToArray();
            Dictionary<string, int> allowWin = AllowWins(all);
            List<Trigger> converted = all.Select(t => Convert(t, allowWin)).ToList();
            AddWin(converted, allowWin.Values.OrderByDescending(g => g).ToArray());
            ra.Triggers = converted;
        }

        /// <summary>The global each Allow Win of the player's sets; past the spare ones, a trigger holds back no win.</summary>
        private Dictionary<string, int> AllowWins(IEnumerable<Trigger> all)
        {
            string[] names = all.Where(t => t.Action1.ActionType == TD.ActionTypes.ACTION_ALLOWWIN && House(t.House) == player).Select(t => t.Name).ToArray();
            int room = (AllowWinGlobals.Length + 1) / 2;
            foreach (string name in names.Skip(room)) LeaveOut("\"Allow Win\" triggers that hold back no win, as there are too many", name);
            return names.Take(room).Select((name, i) => (name, Global: AllowWinGlobals[i])).ToDictionary(n => n.name, n => n.Global, StringComparer.OrdinalIgnoreCase);
        }

        private HouseType[] Enemies()
        {
            IEnumerable<HouseType> owners = from.Buildings.OfType<Building>().Where(b => b.Occupier.IsPrebuilt).Select(b => b.Occupier.House)
                .Concat(from.Technos.OfType<Unit>().Select(u => u.Occupier.House))
                .Concat(from.Technos.OfType<InfantryGroup>().SelectMany(g => g.Occupier.Infantry).Where(i => i != null).Select(i => i.House));
            return owners.Select(h => House(h?.Name)).Concat(ra.TeamTypes.Select(t => t.House))
                .Where(h => h != null && h != player && !Same(h.Name, "Neutral") && !Same(h.Name, "Special")).Distinct().OrderBy(h => h.ID).ToArray();
        }

        private Trigger Convert(Trigger t, Dictionary<string, int> allowWin)
        {
            List<(bool IsCell, HouseType Owner)> carried = LinksOf(t);
            HouseType owner = House(t.House) ?? player;
            string e = t.Event1.EventType, action = t.Action1.ActionType;
            Trigger to = new Trigger { Name = t.Name, PersistentType = t.PersistentType };
            bool byCell = e == TD.EventTypes.EVENT_PLAYER_ENTERED && carried.Any(l => l.IsCell);
            bool byObject = ObjectEvents.ContainsKey(e) || (e == TD.EventTypes.EVENT_PLAYER_ENTERED && !byCell);

            void Act(TriggerAction slot, string type, long data = 0, string team = null, string trigger = null)
            {
                slot.ActionType = type;
                slot.Data = data;
                slot.Team = team ?? TeamType.None;
                slot.Trigger = trigger ?? Trigger.None;
            }
            void ActOn(string type, IEnumerable<HouseType> houses)
            {
                HouseType[] on = houses.ToArray();
                if (on.Length > 2) LeaveOut("Triggers that act on more houses than Red Alert's two actions reach", t.Name);
                if (on.Length > 0) Act(to.Action1, type, on[0].ID);
                if (on.Length > 1) Act(to.Action2, type, on[1].ID);
            }
            void Win()
            {
                if (allowWin.Count > 0) Act(to.Action1, RA.ActionTypes.TACTION_SET_GLOBAL, WinPending);
                else Act(to.Action1, RA.ActionTypes.TACTION_WIN, player.ID);
            }

            if (action == TD.ActionTypes.ACTION_WINLOSE)
            {
                to.House = owner.Name;
                to.EventControl = TriggerMultiStyleType.Linked;
                Set(to.Event1, RA.EventTypes.TEVENT_PLAYER_ENTERED, player.ID);
                Set(to.Event2, RA.EventTypes.TEVENT_DESTROYED, 0);
                Win();
                Act(to.Action2, RA.ActionTypes.TACTION_LOSE, player.ID);
                return to;
            }

            if (HouseEvents.TryGetValue(e, out string houseEvent))
            {
                to.EventControl = TriggerMultiStyleType.And;
                Set(to.Event1, houseEvent, owner.ID);
                Set(to.Event2, RA.EventTypes.TEVENT_TIME, SafeStart);
            }
            else if (ObjectEvents.TryGetValue(e, out string objectEvent)) Set(to.Event1, objectEvent, 0);
            else if (NumberEvents.TryGetValue(e, out string numberEvent)) Set(to.Event1, numberEvent, t.Event1.Data);
            else if (e == TD.EventTypes.EVENT_HOUSE_DISCOVERED) Set(to.Event1, RA.EventTypes.TEVENT_HOUSE_DISCOVERED, owner.ID);
            else if (e == TD.EventTypes.EVENT_PLAYER_ENTERED) Set(to.Event1, RA.EventTypes.TEVENT_PLAYER_ENTERED, owner.ID);
            else if (e == TD.EventTypes.EVENT_NOFACTORIES) Set(to.Event1, RA.EventTypes.TEVENT_NOFACTORIES, 0);
            else if (e == TD.EventTypes.EVENT_EVAC_CIVILIAN) Set(to.Event1, RA.EventTypes.TEVENT_EVAC_CIVILIAN, 0);
            else if (e == TD.EventTypes.EVENT_BUILD) Set(to.Event1, RA.EventTypes.TEVENT_BUILD, Built(t).ID);

            string team = NamesTeam(action) ? teams[t.Action1.Team] : null;
            if (action == TD.ActionTypes.ACTION_WIN) Win();
            else if (action == TD.ActionTypes.ACTION_LOSE) Act(to.Action1, RA.ActionTypes.TACTION_LOSE, player.ID);
            else if (action == TD.ActionTypes.ACTION_REINFORCEMENTS) Act(to.Action1, RA.ActionTypes.TACTION_REINFORCEMENTS, team: team);
            else if (action == TD.ActionTypes.ACTION_CREATE_TEAM) Act(to.Action1, RA.ActionTypes.TACTION_CREATE_TEAM, team: team);
            else if (action == TD.ActionTypes.ACTION_DESTROY_TEAM) Act(to.Action1, RA.ActionTypes.TACTION_DESTROY_TEAM, team: team);
            else if (action == TD.ActionTypes.ACTION_BEGIN_PRODUCTION) ActOn(RA.ActionTypes.TACTION_BEGIN_PRODUCTION, new[] { byCell ? opponent : owner });
            else if (action == TD.ActionTypes.ACTION_AUTOCREATE)
            {
                ActOn(RA.ActionTypes.TACTION_AUTOCREATE, byCell ? Enemies()
                    : byObject ? carried.Select(l => l.Owner).Where(h => h != null).Distinct().OrderBy(h => h.ID) : new[] { owner });
            }
            else if (action == TD.ActionTypes.ACTION_ALL_HUNT) ActOn(RA.ActionTypes.TACTION_ALL_HUNT, Enemies());
            else if (action == TD.ActionTypes.ACTION_AIRSTRIKE)
            {
                owner = byCell ? owner : player;
                Act(to.Action1, RA.ActionTypes.TACTION_FULL_SPECIAL, Airstrike);
            }
            else if (action == TD.ActionTypes.ACTION_NUKE)
            {
                owner = House("BadGuy");
                Act(to.Action1, RA.ActionTypes.TACTION_1_SPECIAL, NuclearStrike);
            }
            else if (action == TD.ActionTypes.ACTION_ION)
            {
                owner = House("GoodGuy");
                Act(to.Action1, RA.ActionTypes.TACTION_1_SPECIAL, IonCannon);
            }
            else if (action == TD.ActionTypes.ACTION_DZ) Act(to.Action1, RA.ActionTypes.TACTION_DZ, FlareWaypoint);
            else if (action == TD.ActionTypes.ACTION_ALLOWWIN)
            {
                if (allowWin.TryGetValue(t.Name, out int global)) Act(to.Action1, RA.ActionTypes.TACTION_SET_GLOBAL, global);
            }
            else if (DestroyTrigger.Match(action) is { Success: true } destroyed) Act(to.Action1, RA.ActionTypes.TACTION_DESTROY_TRIGGER, trigger: kept[destroyed.Groups[1].Value]);
            to.House = owner.Name;
            return to;
        }

        private static void Set(TriggerEvent slot, string type, long data)
        {
            slot.EventType = type;
            slot.Data = data;
        }

        /// <summary>Adds the trigger that wins once a win is pending and every Allow Win has gone off, chaining them in pairs.</summary>
        private void AddWin(List<Trigger> triggers, int[] globals)
        {
            if (globals.Length == 0) return;
            Queue<int> spare = new Queue<int>(AllowWinGlobals.Except(globals));
            int done = globals[0];
            Trigger Both(string name, int other, string action, long data)
            {
                while (triggers.Any(t => Same(t.Name, name))) name = name.Substring(0, 3) + (char)(name[3] + 1);
                Trigger both = new Trigger { Name = name, House = player.Name, EventControl = TriggerMultiStyleType.And };
                Set(both.Event1, RA.EventTypes.TEVENT_GLOBAL_SET, other);
                Set(both.Event2, RA.EventTypes.TEVENT_GLOBAL_SET, done);
                both.Action1.ActionType = action;
                both.Action1.Data = data;
                triggers.Add(both);
                return both;
            }
            foreach (int next in globals.Skip(1))
            {
                int joined = spare.Dequeue();
                Both("alw1", next, RA.ActionTypes.TACTION_SET_GLOBAL, joined);
                done = joined;
            }
            Both("win1", WinPending, RA.ActionTypes.TACTION_WIN, player.ID);
        }
    }
}
