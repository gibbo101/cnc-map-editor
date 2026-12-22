using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCli;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusCli.Tests
{
    /// <summary>
    /// `edit` authors a mission's objects: buildings, units, ships, infantry, terrain and waypoints,
    /// with the properties the game keeps for each. Every result here is read back from the saved file.
    /// </summary>
    public class EditObjectsCommandTests
    {
        // "boom" fires on destruction, so objects can carry it; "clok" is a timer, so nothing can.
        private static readonly string[] RaTriggers =
        {
            "[Trigs]",
            "boom=0,2,0,0,7,-1,0,0,-1,0,3,-1,-1,2,0,-1,-1,-1",
            "clok=0,2,0,0,13,-1,10,0,-1,0,3,-1,-1,2,0,-1,-1,-1",
        };
        private static readonly string[] TdTriggerRows = { "boom=Destroyed,Lose,0,GoodGuy,None,0", "tree=Attacked,Win,0,None,None,0", "clok=Time,Win,10,GoodGuy,None,0" };

        private static string RaMap()
        {
            string path = TestPaths.Output("cli-objects-source.ini");
            File.WriteAllLines(path, File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini")).Concat(new[] { "" }).Concat(RaTriggers));
            return path;
        }

        private static string TdMap()
        {
            string dir = TestPaths.Output("cli-objects-td");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "source.ini");
            File.Copy(Path.ChangeExtension(TiberianDawnSessionTests.CommunityMap, ".BIN"), Path.Combine(dir, "source.bin"), true);
            List<string> lines = File.ReadAllLines(TiberianDawnSessionTests.CommunityMap).ToList();
            lines.InsertRange(lines.FindIndex(l => l.Trim() == "[Triggers]") + 1, TdTriggerRows);
            File.WriteAllLines(path, lines);
            return path;
        }

        private static string[] Args(GameType game, string outPath, string[] ops)
        {
            string source = game == GameType.TiberianDawn ? TdMap() : RaMap();
            File.Delete(outPath);
            return new[] { "edit", source, "--out", outPath }.Concat(ops).ToArray();
        }

        /// <summary>The edit command on the shared session, which already has the game and the mod open.</summary>
        private static string Edit(GameType game, string outPath, params string[] ops)
        {
            StringWriter o = new StringWriter();
            Assert.Equal(0, Commands.Edit(Invocation.Parse(Args(game, outPath, ops)), EditorHost.SharedFor(game), o));
            return o.ToString();
        }

        private static Map Saved(GameType game, string name, params string[] ops)
        {
            string outPath = Path.Combine(TestPaths.Output(game == GameType.TiberianDawn ? "cli-objects-td" : "."), name + ".ini");
            Assert.Contains($"{ops.Length / 2} operation(s)", Edit(game, outPath, ops));
            IGamePlugin plugin = EditorHost.SharedFor(game).Load(outPath, out string[] errors);
            Assert.Empty(errors);
            return plugin.Map;
        }

        private static Map EditRa(string name, params string[] ops) => Saved(GameType.RedAlert, name, ops);
        private static Map EditTd(string name, params string[] ops) => Saved(GameType.TiberianDawn, name, ops);

        private static void Refused(GameType game, string outPath, string reason, string[] ops)
        {
            System.ArgumentException e = Assert.Throws<System.ArgumentException>(() => { Edit(game, outPath, ops); });
            Assert.Contains(reason, e.Message);
            Assert.False(File.Exists(outPath));
        }

        private static T At<T>(Map map, int x, int y) where T : class => map.Technos[new Point(x, y)] as T;
        private static Building BuildingAt(Map map, int x, int y) => map.Buildings[new Point(x, y)] as Building;

        [Fact]
        public void PlacesUnitsAndShipsWithTheirProperties()
        {
            Map map = EditRa("cli-objects-units",
                "--place-unit", "2TNK@40,50:house=USSR,facing=64,order=Hunt,strength=128,trigger=boom",
                "--place-unit", "dd@42,50:house=greece,facing=SouthWest,order=area guard",
                "--place-unit", "HARV@44,50");
            Unit tank = At<Unit>(map, 40, 50);
            Assert.Equal(("2tnk", "USSR", 128, (byte)64, "Hunt", "boom"), (tank.Type.Name, tank.House.Name, tank.Strength, tank.Direction.ID, tank.Mission, tank.Trigger));
            Unit ship = At<Unit>(map, 42, 50);
            Assert.True(ship.Type.IsVessel);
            Assert.Equal(("Greece", 256, (byte)160, "Area Guard"), (ship.House.Name, ship.Strength, ship.Direction.ID, ship.Mission));
            // With nothing given: the map's first house, full strength, facing north, the type's own order.
            Unit harvester = At<Unit>(map, 44, 50);
            Assert.Equal((map.HouseTypes[0].Name, 256, (byte)0, "Harvest", "None"), (harvester.House.Name, harvester.Strength, harvester.Direction.ID, harvester.Mission, harvester.Trigger));
        }

        [Fact]
        public void PlacesInfantryAtItsPositionInTheCell()
        {
            Map map = EditRa("cli-objects-infantry",
                "--place-infantry", "E1@40,50:house=USSR,pos=3,facing=96,order=Sleep,strength=60,trigger=boom",
                "--place-infantry", "e2@40,50:pos=TopRight",
                "--place-infantry", "e3@40,50",
                "--place-infantry", "TDE1@41,50:house=GoodGuy");
            Infantry[] men = At<InfantryGroup>(map, 40, 50).Infantry;
            Assert.Equal(new[] { "e3", null, "e2", "e1", null }, men.Select(i => i?.Type.Name));
            Infantry first = men[3];
            Assert.Equal(("USSR", 60, (byte)96, "Sleep", "boom"), (first.House.Name, first.Strength, first.Direction.ID, first.Mission, first.Trigger));
            Assert.Equal("tde1", At<InfantryGroup>(map, 41, 50).Infantry[0].Type.Name, ignoreCase: true);
        }

        [Fact]
        public void PlacesBuildingsWithTheirProperties()
        {
            Map map = EditRa("cli-objects-buildings",
                "--place-building", "GUN@40,50:house=USSR,facing=128,strength=200,trigger=boom,sellable=yes,rebuild=yes",
                "--place-building", "POWR@44,50:house=Spain");
            Building gun = BuildingAt(map, 40, 50);
            Assert.Equal(("gun", "USSR", (byte)128, 200, "boom"), (gun.Type.Name, gun.House.Name, gun.Direction.ID, gun.Strength, gun.Trigger));
            Assert.True(gun.Sellable && gun.Rebuild && gun.IsPrebuilt);
            Assert.Equal(-1, gun.BasePriority);
            Building power = BuildingAt(map, 44, 50);
            Assert.Equal(("Spain", 256, "None", false, false), (power.House.Name, power.Strength, power.Trigger, power.Sellable, power.Rebuild));
        }

        [Fact]
        public void BasePriorityOrdersTheRebuildBaseAndPrebuiltNoLeavesTheBuildingOffTheMapAtStart()
        {
            Map map = EditRa("cli-objects-base",
                "--place-building", "POWR@40,50:house=USSR,base=0",
                "--place-building", "BARR@44,50:base=1,prebuilt=no",
                "--place-building", "WEAP@48,50:house=USSR,base=0");
            Assert.Equal((1, true), (BuildingAt(map, 40, 50).BasePriority, BuildingAt(map, 40, 50).IsPrebuilt));
            Assert.Equal((2, false, "USSR"), (BuildingAt(map, 44, 50).BasePriority, BuildingAt(map, 44, 50).IsPrebuilt, BuildingAt(map, 44, 50).House.Name));
            Assert.Equal(0, BuildingAt(map, 48, 50).BasePriority);
        }

        [Fact]
        public void BasePriorityCountsTheRebuildEntriesTheMapCannotShow()
        {
            string source = RaMap(), withBase = TestPaths.Output("cli-objects-kept-base.ini"), outPath = TestPaths.Output("cli-objects-kept-base-out.ini");
            File.WriteAllLines(withBase, File.ReadAllLines(source).SelectMany(l => l.Trim() == "Count=0" ? new[] { "Count=1", "000=ZZNOPE,2000" } : new[] { l }));
            Assert.Equal(0, Commands.Edit(Invocation.Parse(new[] { "edit", withBase, "--out", outPath, "--place-building", "POWR@40,50:base=1" }), EditorHost.Shared, new StringWriter()));
            string[] saved = File.ReadAllLines(outPath);
            Assert.Contains("000=ZZNOPE,2000", saved);
            Assert.Contains("001=POWR,6440", saved);
        }

        [Fact]
        public void ErasesObjectsAndClosesTheGapInTheRebuildBase()
        {
            Map map = EditRa("cli-objects-erase",
                "--place-building", "POWR@40,50:base=0", "--place-building", "BARR@44,50:base=1",
                "--erase-building", "41,51",
                "--place-unit", "2TNK@50,50", "--erase-unit", "50,50",
                "--place-infantry", "E1@52,50:pos=1", "--place-infantry", "E2@52,50:pos=4", "--erase-infantry", "52,50:pos=1",
                "--place-infantry", "E1@54,50", "--place-infantry", "E2@54,50", "--erase-infantry", "54,50",
                // A tree can be named by the cell it was placed at, though it stands on the one below.
                "--place-terrain", "T01@56,50", "--erase-terrain", "56,50",
                "--place-terrain", "T01@58,50", "--erase-terrain", "58,51");
            Assert.Null(BuildingAt(map, 40, 50));
            Assert.Equal(0, BuildingAt(map, 44, 50).BasePriority);
            Assert.Null(At<Unit>(map, 50, 50));
            Assert.Equal(new[] { null, null, null, null, "e2" }, At<InfantryGroup>(map, 52, 50).Infantry.Select(i => i?.Type.Name));
            Assert.Null(map.Technos[new Point(54, 50)]);
            Assert.Null(map.Technos[new Point(56, 51)]);
            Assert.Null(map.Technos[new Point(58, 51)]);
        }

        [Fact]
        public void ErasingSaysWhatTheFileStillKeepsThere()
        {
            string first = TestPaths.Output("cli-hidden-first.ini"), stacked = TestPaths.Output("cli-hidden-stacked.ini");
            Edit(GameType.RedAlert, first, "--place-unit", "2TNK@50,50");
            List<string> lines = File.ReadAllLines(first).ToList();
            int tank = lines.FindIndex(l => l.Contains(",2TNK,") && l.Contains("," + (50 * 128 + 50) + ","));
            lines.Insert(tank + 1, "900=" + lines[tank].Split('=')[1].Replace("2TNK", "JEEP"));
            File.WriteAllLines(stacked, lines);
            StringWriter o = new StringWriter();
            Assert.Equal(0, Commands.Edit(Invocation.Parse(new[] { "edit", stacked, "--out", TestPaths.Output("cli-hidden-erased.ini"), "--erase-unit", "50,50" }), EditorHost.SharedFor(GameType.RedAlert), o));
            Assert.Contains("note: JEEP is still in the file at 50,50", o.ToString());
        }

        [Fact]
        public void PlacesTerrainAndWaypoints()
        {
            Map map = EditRa("cli-objects-terrain",
                "--place-terrain", "T01@56,50", "--set-waypoint", "20@30,31", "--set-waypoint", "home@32,33", "--clear-waypoint", "99");
            Assert.Equal((new Point(56, 50), "t01"), map.Technos.OfType<Terrain>().Where(t => t.Location == new Point(56, 50)).Select(t => (t.Location, t.Occupier.Type.Name)).Single());
            Assert.Equal(new Point(30, 31), map.Waypoints[20].Point);
            Assert.Equal(new Point(32, 33), map.Waypoints.Single(w => w.Flags.HasFlag(WaypointFlag.Home)).Point);
            Assert.Null(map.Waypoints[99].Cell);
        }

        [Fact]
        public void AuthorsATiberianDawnMap()
        {
            Map map = EditTd("all",
                "--place-building", "GUN@30,30:house=BadGuy,facing=64,strength=100,trigger=boom",
                "--place-building", "NUKE@34,30:base=0,prebuilt=no",
                "--place-unit", "MTNK@38,30:house=GoodGuy,facing=192,order=Hunt,trigger=boom",
                "--place-infantry", "E1@40,30:house=GoodGuy,pos=2,order=Guard",
                "--place-terrain", "ROCK1@42,30:trigger=tree",
                "--set-waypoint", "flare@20,21",
                "--set-waypoint", "9@22,23", "--clear-waypoint", "9");
            Building gun = BuildingAt(map, 30, 30);
            Assert.Equal(("gun", "BadGuy", (byte)64, 100, "boom"), (gun.Type.Name, gun.House.Name, gun.Direction.ID, gun.Strength, gun.Trigger));
            Assert.Equal((0, false), (BuildingAt(map, 34, 30).BasePriority, BuildingAt(map, 34, 30).IsPrebuilt));
            Unit tank = At<Unit>(map, 38, 30);
            Assert.Equal(("mtnk", "GoodGuy", (byte)192, "Hunt", "boom"), (tank.Type.Name, tank.House.Name, tank.Direction.ID, tank.Mission, tank.Trigger));
            Assert.Equal("e1", At<InfantryGroup>(map, 40, 30).Infantry[2].Type.Name);
            Assert.Equal("tree", map.Technos.OfType<Terrain>().Single(t => t.Location == new Point(42, 30)).Occupier.Trigger);
            Assert.Equal(new Point(20, 21), map.Waypoints.Single(w => w.Flags.HasFlag(WaypointFlag.Flare)).Point);
            Assert.Null(map.Waypoints[9].Cell);
        }

        [Fact]
        public void StandingOnABuildingIsAllowedButSaidOutLoud()
        {
            string stdout = Edit(GameType.RedAlert, TestPaths.Output("cli-objects-stacked.ini"),
                "--place-building", "POWR@40,50", "--place-unit", "2TNK@40,50");
            Assert.Contains("warning: 2tnk at 40,50 shares cell 40,50 with powr", stdout);
        }

        [Fact]
        public void TheCommandLineExitsNonZeroWithTheReasonAndWritesNothing()
        {
            string outPath = TestPaths.Output("cli-objects-exit.ini");
            StringWriter o = new StringWriter(), e = new StringWriter();
            string[] ops = { "--place-unit", "2TNK@40,50", "--place-unit", "2TNK@41,50:house=Narnia", "--game", TestPaths.GameDir };
            Assert.Equal(1, Cli.Run(Args(GameType.RedAlert, outPath, ops), o, e));
            Assert.Contains("unknown house 'Narnia'", e.ToString());
            Assert.False(File.Exists(outPath));
        }

        [Theory]
        // Types
        [InlineData("unknown unit 'NOPE'", "--place-unit", "NOPE@40,50")]
        [InlineData("unknown building 'NOPE'", "--place-building", "NOPE@40,50")]
        [InlineData("unknown infantry 'NOPE'", "--place-infantry", "NOPE@40,50")]
        [InlineData("unknown terrain 'NOPE'", "--place-terrain", "NOPE@40,50")]
        [InlineData("aircraft", "--place-unit", "HELI@40,50")]
        [InlineData("expansion", "--place-unit", "STNK@40,50")]
        [InlineData("no art in theater", "--place-terrain", "BOXES01@40,50")]
        // Properties
        [InlineData("unknown house 'Narnia'", "--place-unit", "2TNK@40,50:house=Narnia")]
        [InlineData("unknown order 'Dance'", "--place-unit", "2TNK@40,50:order=Dance")]
        [InlineData("unknown trigger 'nope'", "--place-unit", "2TNK@40,50:trigger=nope")]
        [InlineData("trigger 'clok' can't be attached", "--place-unit", "2TNK@40,50:trigger=clok")]
        [InlineData("trigger 'clok' can't be attached", "--place-building", "POWR@40,50:trigger=clok")]
        [InlineData("strength", "--place-unit", "2TNK@40,50:strength=0")]
        [InlineData("strength", "--place-unit", "2TNK@40,50:strength=257")]
        [InlineData("facing", "--place-unit", "2TNK@40,50:facing=65")]
        [InlineData("no turret", "--place-building", "POWR@40,50:facing=64")]
        [InlineData("position", "--place-infantry", "E1@40,50:pos=5")]
        [InlineData("yes or no", "--place-building", "POWR@40,50:sellable=maybe")]
        [InlineData("no property 'colour'", "--place-unit", "2TNK@40,50:colour=red")]
        [InlineData("no property 'pos'", "--place-unit", "2TNK@40,50:pos=1")]
        [InlineData("no property 'trigger'", "--place-terrain", "T01@56,50:trigger=boom")]
        [InlineData("'house' is given twice", "--place-unit", "2TNK@40,50:house=USSR,house=Spain")]
        [InlineData("<property>=<value>", "--place-unit", "2TNK@40,50:house")]
        [InlineData("base", "--place-building", "POWR@40,50:base=3")]
        [InlineData("needs a base", "--place-building", "POWR@40,50:prebuilt=no")]
        [InlineData("prebuilt=no", "--place-building", "POWR@40,50:base=0,prebuilt=no,strength=100")]
        // Cells
        [InlineData("outside the map", "--place-unit", "2TNK@128,50")]
        [InlineData("outside the map", "--place-building", "POWR@127,50")]
        [InlineData("outside the map", "--place", "sh09@200,10")]
        [InlineData("outside the map", "--erase", "200,10")]
        [InlineData("outside the map", "--set-waypoint", "20@200,10")]
        [InlineData("40,50 is held by 2tnk", "--place-unit", "2TNK@40,50", "--place-unit", "1TNK@40,50")]
        [InlineData("41,51 is held by powr", "--place-building", "POWR@40,50", "--place-building", "BARR@41,51")]
        [InlineData("is held by 2tnk", "--place-unit", "2TNK@40,50", "--place-infantry", "E1@40,50")]
        [InlineData("position 1 (Top left) at 40,50 is held by e1", "--place-infantry", "E1@40,50:pos=1", "--place-infantry", "E2@40,50:pos=1")]
        [InlineData("41,51 is held by brik", "--place-overlay", "brik@41,51", "--place-building", "POWR@40,50")]
        // Nothing there
        [InlineData("no unit at 40,50", "--erase-unit", "40,50")]
        [InlineData("no building at 40,50", "--erase-building", "40,50")]
        [InlineData("no infantry at 40,50", "--erase-infantry", "40,50")]
        [InlineData("no terrain at 40,50", "--erase-terrain", "40,50")]
        [InlineData("waypoint 20 isn't set", "--clear-waypoint", "20")]
        [InlineData("unknown waypoint '500'", "--set-waypoint", "500@40,50")]
        [InlineData("20,20 is held by brik", "--place-overlay", "brik@20,20", "--place-overlay", "sbag@20,20")]
        [InlineData("41,51 is held by powr", "--place-building", "POWR@40,50", "--place-overlay", "brik@41,51")]
        [InlineData("top and bottom rows", "--place-overlay", "brik@20,0")]
        [InlineData("unknown option --place-unti", "--place-unti", "2TNK@40,50")]
        public void RefusesWithAReasonAndWritesNothing(string reason, params string[] ops)
        {
            Refused(GameType.RedAlert, TestPaths.Output("cli-objects-refused.ini"), reason, ops);
        }

        [Theory]
        [InlineData("no property 'sellable'", "--place-building", "NUKE@30,30:sellable=yes")]
        [InlineData("trigger 'clok' can't be attached", "--place-terrain", "ROCK1@30,30:trigger=clok")]
        [InlineData("aircraft", "--place-unit", "ORCA@30,30")]
        // A multiplayer map needs two starting positions, and this one has two.
        [InlineData("the map can't be saved", "--clear-waypoint", "1")]
        public void RefusesWhatTiberianDawnDoesNotHave(string reason, params string[] ops)
        {
            Refused(GameType.TiberianDawn, Path.Combine(TestPaths.Output("cli-objects-td"), "refused.ini"), reason, ops);
        }
    }
}
