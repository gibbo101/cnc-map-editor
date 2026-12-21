using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusCore.Tests
{
    /// <summary>
    /// The scenario patterns a campaign mission is built from: arriving in a zone wins, entering a zone springs
    /// an ambush, a reinforcement follows a route, and losing a team loses the mission. Zones are cell triggers
    /// on a rectangle given in map cells; nothing reaches the map unless the whole spec expands cleanly.
    /// </summary>
    public class MissionScenarioPatternTests
    {
        private static IGamePlugin LoadRA() =>
            EditorHost.Shared.Load(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), out _);

        private static bool Expand(IGamePlugin plugin, string patterns, out string[] errors)
        {
            MissionSpec spec = MissionSpec.Parse("{ \"patterns\": [" + patterns + "] }", out string[] parseErrors);
            Assert.Empty(parseErrors);
            return MissionExpander.Expand(plugin, spec, out errors, out _);
        }

        private static string Zone(IGamePlugin plugin, int dx, int dy, int w, int h) =>
            $"[{plugin.Map.Bounds.Left + dx}, {plugin.Map.Bounds.Top + dy}, {w}, {h}]";

        private static HouseType House(IGamePlugin plugin, string name) => plugin.Map.HouseTypes.First(h => h.Name == name);

        private static string CellTriggerAt(IGamePlugin plugin, int dx, int dy) =>
            plugin.Map.CellTriggers[plugin.Map.Bounds.Top + dy, plugin.Map.Bounds.Left + dx]?.Trigger;

        [Fact]
        public void ArrivingInTheZoneWins()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin, "{ \"pattern\": \"arrive\", \"name\": \"arv1\", \"house\": \"USSR\", \"by\": \"Neutral\", \"zone\": " + Zone(plugin, 5, 5, 3, 2) + " }", out string[] errors), string.Join("\n", errors));
            Trigger t = plugin.Map.Triggers.Single(x => x.Name == "arv1");
            Assert.Equal("Neutral", t.House);
            Assert.Equal(RA.EventTypes.TEVENT_PLAYER_ENTERED, t.Event1.EventType);
            Assert.Equal(House(plugin, "Neutral").ID, t.Event1.Data);
            Assert.Equal(RA.ActionTypes.TACTION_WIN, t.Action1.ActionType);
            Assert.Equal(House(plugin, "USSR").ID, t.Action1.Data);
            Assert.Equal(TriggerPersistentType.Volatile, t.PersistentType);
            Assert.Equal("arv1", CellTriggerAt(plugin, 5, 5));
            Assert.Equal("arv1", CellTriggerAt(plugin, 7, 6));
            Assert.Null(CellTriggerAt(plugin, 8, 6));
            Assert.Null(CellTriggerAt(plugin, 5, 7));
        }

        [Fact]
        public void EnteringTheZoneSpringsTheAmbush()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin, "{ \"pattern\": \"ambush\", \"name\": \"amb1\", \"house\": \"USSR\", \"by\": \"Greece\", \"units\": [\"E1:4\", \"1TNK:1\"], \"at\": 3, \"zone\": "
                + Zone(plugin, 10, 2, 1, 6) + " }", out string[] errors), string.Join("\n", errors));
            TeamType team = plugin.Map.TeamTypes.Single(x => x.Name == "amb1");
            Assert.Equal("USSR", team.House.Name);
            Assert.True(team.IsReinforcable);
            Assert.Equal(3, team.Origin);
            Assert.Equal(new[] { ("E1", 4), ("1TNK", 1) }, team.Classes.Select(c => (c.Type.Name.ToUpperInvariant(), (int)c.Count)).ToArray());
            Assert.Equal(RA.TeamMissionTypes.Attack, team.Missions.Single().Mission);
            Trigger t = plugin.Map.Triggers.Single(x => x.Name == "amb1");
            Assert.Equal("Greece", t.House);
            Assert.Equal(RA.EventTypes.TEVENT_PLAYER_ENTERED, t.Event1.EventType);
            Assert.Equal(House(plugin, "Greece").ID, t.Event1.Data);
            Assert.Equal(RA.ActionTypes.TACTION_REINFORCEMENTS, t.Action1.ActionType);
            Assert.Equal("amb1", t.Action1.Team);
            Assert.Equal(6, Enumerable.Range(0, 8).Count(dy => CellTriggerAt(plugin, 10, dy) == "amb1"));
        }

        [Fact]
        public void AReinforcementFollowsItsRoute()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin, "{ \"pattern\": \"reinforce\", \"name\": \"conv\", \"house\": \"Neutral\", \"units\": [\"TRUK:3\"], \"at\": 0, \"route\": [1, 2, 3], \"after\": 3 }", out string[] errors), string.Join("\n", errors));
            TeamType team = plugin.Map.TeamTypes.Single(x => x.Name == "conv");
            Assert.Equal(new[] { 1, 2, 3 }, team.Missions.Select(m => (int)m.Argument).ToArray());
            Assert.All(team.Missions, m => Assert.Equal(RA.TeamMissionTypes.Move, m.Mission));
        }

        [Fact]
        public void LosingTheTeamLosesTheMission()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin,
                "{ \"pattern\": \"reinforce\", \"name\": \"conv\", \"house\": \"Neutral\", \"units\": [\"TRUK:3\"], \"at\": 0, \"route\": [1, 2], \"after\": 3 },"
                + "{ \"pattern\": \"team-lost\", \"name\": \"lost\", \"team\": \"conv\", \"house\": \"Greece\" }", out string[] errors), string.Join("\n", errors));
            TeamType team = plugin.Map.TeamTypes.Single(x => x.Name == "conv");
            Assert.Equal("lost", team.Trigger);
            Trigger t = plugin.Map.Triggers.Single(x => x.Name == "lost");
            Assert.Equal("Neutral", t.House);
            Assert.Equal(TriggerPersistentType.SemiPersistent, t.PersistentType);
            Assert.Equal(RA.EventTypes.TEVENT_DESTROYED, t.Event1.EventType);
            Assert.Equal(RA.ActionTypes.TACTION_LOSE, t.Action1.ActionType);
            Assert.Equal(House(plugin, "Greece").ID, t.Action1.Data);
        }

        [Fact]
        public void LosingAnyOfTheTeamCanLoseTheMission()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin,
                "{ \"pattern\": \"reinforce\", \"name\": \"vip\", \"house\": \"Greece\", \"units\": [\"E1:1\"], \"at\": 0, \"after\": 0 },"
                + "{ \"pattern\": \"team-lost\", \"name\": \"vipx\", \"team\": \"vip\", \"house\": \"Greece\", \"when\": \"any\" }", out string[] errors), string.Join("\n", errors));
            Assert.Equal(TriggerPersistentType.Volatile, plugin.Map.Triggers.Single(x => x.Name == "vipx").PersistentType);
        }

        [Fact]
        public void AZoneOutsideTheMapOrOverAnotherCellTriggerChangesNothing()
        {
            IGamePlugin plugin = LoadRA();
            int triggers = plugin.Map.Triggers.Count;
            Assert.False(Expand(plugin, "{ \"pattern\": \"arrive\", \"name\": \"far\", \"house\": \"USSR\", \"by\": \"Greece\", \"zone\": " + Zone(plugin, -2, 0, 3, 1) + " }", out string[] errors));
            Assert.Contains(errors, e => e.Contains("zone"));
            Assert.True(Expand(plugin, "{ \"pattern\": \"arrive\", \"name\": \"a1\", \"house\": \"USSR\", \"by\": \"Greece\", \"zone\": " + Zone(plugin, 4, 4, 2, 2) + " }", out _));
            Assert.False(Expand(plugin, "{ \"pattern\": \"arrive\", \"name\": \"a2\", \"house\": \"USSR\", \"by\": \"Greece\", \"zone\": " + Zone(plugin, 5, 5, 2, 2) + " }", out errors));
            Assert.Contains(errors, e => e.Contains("a1"));
            Assert.Equal(triggers + 1, plugin.Map.Triggers.Count);
            Assert.Equal("a1", CellTriggerAt(plugin, 5, 5));
        }

        [Fact]
        public void TeamLostNeedsATeamTheMapOrSpecHas()
        {
            IGamePlugin plugin = LoadRA();
            Assert.False(Expand(plugin, "{ \"pattern\": \"team-lost\", \"name\": \"lost\", \"team\": \"nope\", \"house\": \"Greece\" }", out string[] errors));
            Assert.Contains(errors, e => e.Contains("nope"));
        }

        [Fact]
        public void AnAmbushCanMoveAlongARouteBeforeAttacking()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin, "{ \"pattern\": \"ambush\", \"name\": \"amb1\", \"house\": \"USSR\", \"by\": \"Greece\", \"units\": [\"E1:2\"], \"at\": 3, \"route\": [4, 5], \"zone\": "
                + Zone(plugin, 10, 2, 1, 2) + " }", out string[] errors), string.Join("\n", errors));
            TeamType team = plugin.Map.TeamTypes.Single(x => x.Name == "amb1");
            Assert.Equal(new[] { RA.TeamMissionTypes.Move, RA.TeamMissionTypes.Move, RA.TeamMissionTypes.Attack }, team.Missions.Select(m => m.Mission).ToArray());
            Assert.Equal(new[] { 4, 5 }, team.Missions.Take(2).Select(m => (int)m.Argument).ToArray());
        }

        [Fact]
        public void AReinforcementWithATargetAttacksAfterItsRoute()
        {
            IGamePlugin plugin = LoadRA();
            Assert.True(Expand(plugin, "{ \"pattern\": \"reinforce\", \"name\": \"flnk\", \"house\": \"USSR\", \"units\": [\"E1:3\"], \"at\": 1, \"route\": [2], \"target\": \"Anything\", \"after\": 25 }", out string[] errors), string.Join("\n", errors));
            TeamType team = plugin.Map.TeamTypes.Single(x => x.Name == "flnk");
            Assert.Equal(new[] { RA.TeamMissionTypes.Move, RA.TeamMissionTypes.Attack }, team.Missions.Select(m => m.Mission).ToArray());
        }

        private static IGamePlugin LoadRAWithBuildings() =>
            EditorHost.Shared.Load(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini"), out _);

        private static (System.Drawing.Point Cell, Building Building) UntriggeredBuilding(IGamePlugin plugin) =>
            plugin.Map.Buildings.OfType<Building>()
                .Where(b => b.Occupier.Trigger == Trigger.None && b.Occupier.House.Name != "Greece")
                .Select(b => (FootprintCell(plugin, b.Location, b.Occupier), b.Occupier)).First();

        private static System.Drawing.Point FootprintCell(IGamePlugin plugin, System.Drawing.Point location, Building building)
        {
            bool[,] mask = building.OccupyMask;
            for (int y = 0; y < mask.GetLength(0); ++y)
            {
                for (int x = 0; x < mask.GetLength(1); ++x)
                {
                    if (mask[y, x]) return new System.Drawing.Point(location.X + x, location.Y + y);
                }
            }
            throw new System.InvalidOperationException("building has no footprint");
        }

        [Fact]
        public void CapturingTheBuildingWinsAndLosingItLoses()
        {
            IGamePlugin plugin = LoadRAWithBuildings();
            (System.Drawing.Point cell, Building target) = UntriggeredBuilding(plugin);
            Assert.True(Expand(plugin, "{ \"pattern\": \"capture\", \"name\": \"dpot\", \"house\": \"Greece\", \"building\": ["
                + cell.X + ", " + cell.Y + "] }", out string[] errors), string.Join("\n", errors));
            Trigger t = plugin.Map.Triggers.Single(x => x.Name == "dpot");
            Assert.Equal("dpot", target.Trigger);
            Assert.Equal(TriggerMultiStyleType.Linked, t.EventControl);
            Assert.Equal(TriggerPersistentType.Volatile, t.PersistentType);
            Assert.Equal(RA.EventTypes.TEVENT_PLAYER_ENTERED, t.Event1.EventType);
            Assert.Equal(House(plugin, "Greece").ID, t.Event1.Data);
            Assert.Equal(RA.ActionTypes.TACTION_WIN, t.Action1.ActionType);
            Assert.Equal(House(plugin, "Greece").ID, t.Action1.Data);
            Assert.Equal(RA.EventTypes.TEVENT_DESTROYED, t.Event2.EventType);
            Assert.Equal(RA.ActionTypes.TACTION_LOSE, t.Action2.ActionType);
            Assert.Equal(House(plugin, "Greece").ID, t.Action2.Data);
        }

        [Fact]
        public void CaptureNeedsAnUntriggeredBuildingAtItsCell()
        {
            IGamePlugin plugin = LoadRAWithBuildings();
            int triggers = plugin.Map.Triggers.Count;
            Assert.False(Expand(plugin, "{ \"pattern\": \"capture\", \"name\": \"none\", \"house\": \"Greece\", \"building\": "
                + "[" + plugin.Map.Bounds.Left + ", " + plugin.Map.Bounds.Top + "] }", out string[] errors));
            Assert.Contains(errors, e => e.Contains("no building"));
            (System.Drawing.Point cell, Building target) = UntriggeredBuilding(plugin);
            Assert.True(Expand(plugin, "{ \"pattern\": \"capture\", \"name\": \"c1\", \"house\": \"Greece\", \"building\": [" + cell.X + ", " + cell.Y + "] }", out _));
            Assert.False(Expand(plugin, "{ \"pattern\": \"capture\", \"name\": \"c2\", \"house\": \"Greece\", \"building\": [" + cell.X + ", " + cell.Y + "] }", out errors));
            Assert.Contains(errors, e => e.Contains("c1"));
            Assert.Equal(triggers + 1, plugin.Map.Triggers.Count);
        }
    }
}
