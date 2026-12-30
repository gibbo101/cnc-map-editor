using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>A converted Tiberian Dawn mission's teams and triggers do in Red Alert what they did there.</summary>
    public class TiberianDawnScriptTests
    {
        private static readonly string[] Bare = { "[TERRAIN]", "[OVERLAY]", "[SMUDGE]", "[Base]", "Count=0", "[INFANTRY]", "[Waypoints]", "26=1300", "3=1310" };

        private static Map Convert(string name, out string[] notes, params string[] script)
        {
            IEnumerable<string> units = script.Contains("[UNITS]") ? new string[0] : new[] { "[UNITS]", "000=GoodGuy,JEEP,256,2084,64,Guard,None", "001=BadGuy,BGGY,256,2087,0,Guard,None" };
            IEnumerable<string> basic = new[] { "[Basic]", "Name=Script", "Player=GoodGuy", "SoloMission=1" };
            IEnumerable<string> buildings = script.Contains("[STRUCTURES]") ? new string[0] : new[] { "[STRUCTURES]" };
            string file = TiberianDawnImportTests.Fixture("script-" + name, Bare.Concat(units).Concat(basic).Concat(buildings).Concat(script).ToArray());
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, EditorHost.SharedFor(GameType.TiberianDawn), file, false, out notes);
            string saved = TestPaths.Output("td-script-" + name + ".mpr");
            plugin.Save(saved, FileType.INI);
            Map map = EditorHost.Shared.Load(saved, out string[] errors).Map;
            Assert.Empty(errors);
            return map;
        }

        private static long House(Map map, string name) => map.HouseTypes.First(h => h.Name == name).ID;
        private static Trigger Named(Map map, string name) => map.Triggers.Single(t => t.Name == name);

        [Fact]
        public void ATeamKeepsItsMembersOrdersAndOptions()
        {
            Map map = Convert("team", out _, "[Triggers]", "[TeamTypes]",
                "nod1=BadGuy,1,0,1,1,0,10,3,2,0,2,E1:3,MCV:1,6,Move:3,Attack Base:30,Attack Units:20,Attack Civil.:9,Guard:4,Loop:1,1,1");
            TeamType team = map.TeamTypes.Single();
            Assert.Equal("BadGuy", team.House.Name);
            Assert.Equal((true, true, true, true, true), (team.IsRoundAbout, team.IsSuicide, team.IsAutocreate, team.IsReinforcable, team.IsPrebuilt));
            Assert.Equal((10, 3, 2), (team.RecruitPriority, team.MaxAllowed, team.InitNum));
            Assert.Equal(new[] { ("tde1", 3), ("tdnmcv", 1) }, team.Classes.Select(c => (c.Type.Name, (int)c.Count)));
            Assert.Equal(new[] { (3, 3), (0, 2), (0, 1), (0, 12), (5, 4), (6, 1) }, team.Missions.Select(m => (m.Mission.ID, m.Argument)));
        }

        [Fact]
        public void AnOrderToACellFollowsTheMapToItsNewPlace()
        {
            Map map = Convert("cell", out _, "[Triggers]", "[TeamTypes]", "nod1=BadGuy,0,0,0,0,0,7,0,0,0,1,E1:1,1,Move to Cell:1300,0,0");
            Assert.Equal((1300 / 64 + 32) * map.Metrics.Width + 1300 % 64 + 32, map.TeamTypes.Single().Missions.Single().Argument);
        }

        [Fact]
        public void AnOrderRedAlertLacksIsAWaitSoAJumpStillFindsItsPlace()
        {
            Map map = Convert("lacks", out string[] notes, "[Triggers]", "[TeamTypes]", "nod1=BadGuy,0,0,0,0,0,7,0,0,0,1,E1:1,3,Retreat:5,Move:3,Loop:1,0,0");
            Assert.Equal(new[] { (5, 0), (3, 3), (6, 1) }, map.TeamTypes.Single().Missions.Select(m => (m.Mission.ID, m.Argument)));
            Assert.Contains(notes, n => n.Contains("Retreat"));
        }

        [Fact]
        public void TriggersKeepTheirEventActionAndLinks()
        {
            Map map = Convert("links", out string[] notes, "[STRUCTURES]", "000=BadGuy,SAM,256,1300,0,air2", "[CellTriggers]", "1310=delx",
                "[TeamTypes]", "nod6=BadGuy,0,0,1,0,0,30,0,0,0,1,E3:5,1,Move:3,0,0",
                "[Triggers]", "air2=Destroyed,Airstrike,0,None,None,1", "delx=Player Enters,Dstry Trig 'XXXX',0,GoodGuy,None,0", "xxxx=Time,Create Team,50,BadGuy,nod6,2");
            Assert.Equal(new[] { "air2", "delx", "xxxx" }, map.Triggers.Select(t => t.Name));
            Trigger strike = Named(map, "air2"), stop = Named(map, "delx"), wave = Named(map, "xxxx");
            Assert.Equal((EventTypes.TEVENT_DESTROYED, ActionTypes.TACTION_FULL_SPECIAL, 21L, "GoodGuy"), (strike.Event1.EventType, strike.Action1.ActionType, strike.Action1.Data, strike.House));
            Assert.Equal(TriggerPersistentType.SemiPersistent, strike.PersistentType);
            Assert.Equal((EventTypes.TEVENT_PLAYER_ENTERED, House(map, "GoodGuy"), ActionTypes.TACTION_DESTROY_TRIGGER, "xxxx"), (stop.Event1.EventType, stop.Event1.Data, stop.Action1.ActionType, stop.Action1.Trigger));
            Assert.Equal((EventTypes.TEVENT_TIME, 50L, ActionTypes.TACTION_CREATE_TEAM, "nod6", TriggerPersistentType.Persistent), (wave.Event1.EventType, wave.Event1.Data, wave.Action1.ActionType, wave.Action1.Team, wave.PersistentType));
            Building sam = map.Buildings.OfType<Building>().Single(b => b.Occupier.Type.Name == "tdsam").Occupier;
            Assert.Equal(("air2", true), (sam.Trigger, sam.Sellable));
            (int cell, CellTrigger trigger) = map.CellTriggers.Single();
            Assert.Equal(((1310 / 64 + 32) * map.Metrics.Width + 1310 % 64 + 32, "delx"), (cell, trigger.Trigger));
            Assert.DoesNotContain(notes, n => n.Contains("left out"));
        }

        [Fact]
        public void LosingEverythingCountsOnlyAfterTheFirstThirtySeconds()
        {
            Map map = Convert("grace", out _, "[TeamTypes]", "[Triggers]", "LOSE=All Destr.,Lose,0,GoodGuy,None,0", "WIN=All Destr.,Win,0,BadGuy,None,0");
            Trigger lose = Named(map, "LOSE"), win = Named(map, "WIN");
            Assert.Equal((TriggerMultiStyleType.And, EventTypes.TEVENT_ALL_DESTROYED, House(map, "GoodGuy"), EventTypes.TEVENT_TIME, 5L), (lose.EventControl, lose.Event1.EventType, lose.Event1.Data, lose.Event2.EventType, lose.Event2.Data));
            Assert.Equal((ActionTypes.TACTION_LOSE, House(map, "GoodGuy")), (lose.Action1.ActionType, lose.Action1.Data));
            Assert.Equal((ActionTypes.TACTION_WIN, House(map, "GoodGuy"), House(map, "BadGuy")), (win.Action1.ActionType, win.Action1.Data, win.Event1.Data));
        }

        [Fact]
        public void AWinWaitsForEveryAllowWin()
        {
            Map map = Convert("allow", out _, "[TeamTypes]", "[Triggers]", "WIN=All Destr.,Win,0,BadGuy,None,0", "ok1=Time,Allow Win,20,GoodGuy,None,0", "ok2=Time,Allow Win,30,GoodGuy,None,0");
            long Set(string name) { Trigger t = Named(map, name); Assert.Equal(ActionTypes.TACTION_SET_GLOBAL, t.Action1.ActionType); return t.Action1.Data; }
            long[] flags = { Set("WIN"), Set("ok1"), Set("ok2") };
            Assert.Equal(3, flags.Distinct().Count());
            Trigger wins = map.Triggers.Single(t => t.Action1.ActionType == ActionTypes.TACTION_WIN);
            Trigger both = map.Triggers.Single(t => t.Action1.ActionType == ActionTypes.TACTION_SET_GLOBAL && !new[] { "WIN", "ok1", "ok2" }.Contains(t.Name));
            Assert.Equal(new[] { flags[1], flags[2] }.OrderBy(f => f), new[] { both.Event1.Data, both.Event2.Data }.OrderBy(f => f));
            Assert.Equal(new[] { flags[0], both.Action1.Data }.OrderBy(f => f), new[] { wins.Event1.Data, wins.Event2.Data }.OrderBy(f => f));
            Assert.Equal((TriggerMultiStyleType.And, TriggerMultiStyleType.And), (both.EventControl, wins.EventControl));
        }

        [Fact]
        public void CaptureToWinDestroyToLoseMakesTheBuildingCapturable()
        {
            string[] script = { "[STRUCTURES]", "000=BadGuy,BIO,256,1300,0,cap", "[TeamTypes]", "[Triggers]", "cap=Any,Cap=Win/Des=Lose,0,None,None,0" };
            Map map = Convert("capture", out _, script);
            Trigger cap = Named(map, "cap");
            Assert.Equal((TriggerMultiStyleType.Linked, EventTypes.TEVENT_PLAYER_ENTERED, EventTypes.TEVENT_DESTROYED), (cap.EventControl, cap.Event1.EventType, cap.Event2.EventType));
            Assert.Equal((ActionTypes.TACTION_WIN, ActionTypes.TACTION_LOSE), (cap.Action1.ActionType, cap.Action2.ActionType));
            Assert.Contains("[BIO]\nCapturable=true", System.IO.File.ReadAllText(TestPaths.Output("td-script-capture.mpr")).Replace("\r", ""));
        }

        [Fact]
        public void WhatCanNeverHappenInTiberianDawnIsLeftOutWithItsLinksAndTheReason()
        {
            Map map = Convert("dead", out string[] notes, "[STRUCTURES]", "000=BadGuy,NUKE,256,1300,0,dead", "[TeamTypes]", "[Triggers]",
                "dead=Destroyed,Create Team,0,None,None,0", "lone=Destroyed,Lose,0,None,None,0", "good=Time,Lose,10,GoodGuy,None,0");
            Assert.Equal("good", map.Triggers.Single().Name);
            Assert.Equal(Trigger.None, map.Buildings.OfType<Building>().Single().Occupier.Trigger);
            Assert.Contains(notes, n => n == "Triggers left out because their team isn't there: dead.");
            Assert.Contains(notes, n => n == "Triggers left out because nothing on the map carries them: lone.");
        }

        [Fact]
        public void ABuiltItTriggerNamesTheModsBuilding()
        {
            Map map = Convert("built", out _, "[TeamTypes]", "[Triggers]", "bld=Built It,Win,6,GoodGuy,None,0");
            Assert.Equal(map.BuildingTypes.First(b => b.Name == "tdgfact").ID, Named(map, "bld").Event1.Data);
        }
    }
}
