using System;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>Another map's playable area goes into an open one of the same theatre, whichever game it is from.</summary>
    public class MapStitchTests
    {
        private static readonly Point OpenAt = new Point(10, 10);

        /// <summary>A Red Alert map of 20 by 20 cells at 10,10 with a base, a wall and used waypoints.</summary>
        private static IGamePlugin Open(string theater)
        {
            IGamePlugin plugin = EditorHost.Shared.New(theater, out _);
            Map map = plugin.Map;
            map.Bounds = new Rectangle(OpenAt, new Size(20, 20));
            map.BasicSection.Name = "Open";
            map.BasicSection.SoloMission = true;
            map.BasicSection.BasePlayer = "BadGuy";
            Building planned = Place(map, "powr", "BadGuy", new Point(12, 12));
            planned.BasePriority = 0;
            map.Templates[new Point(28, 12)] = Tile(map);
            map.Overlay[new Point(27, 27)] = new Overlay { Type = map.OverlayTypes.First(o => o.Name == "brik") };
            SetWaypoint(map, w => w.Flags.HasFlag(WaypointFlag.Home), OpenAt);
            SetWaypoint(map, w => w.Name == "20", OpenAt);
            return plugin;
        }

        private static Template Tile(Map map) => new Template { Type = map.TemplateTypes.First(t => t.ExistsInTheater && !t.IsGroup && !t.Flags.HasFlag(TemplateTypeFlag.Clear) && t.IconWidth > 1), Icon = 0 };

        private static Building Place(Map map, string type, string house, Point at) =>
            ObjectEdit.PlaceBuilding(map, map.BuildingTypes.First(b => b.Name == type), map.HouseTypes.First(h => h.Name == house), at, out _, out _);

        private static void SetWaypoint(Map map, Func<Waypoint, bool> which, Point at)
        {
            map.Metrics.GetCell(at, out int cell);
            map.Waypoints.First(which).Cell = cell;
        }

        private static Point? WaypointAt(Map map, string name) => map.Waypoints.First(w => w.Name == name).Point;

        /// <summary>A saved Red Alert map of 30 by 24 cells at 40,50, with things inside its playable area and one outside.</summary>
        private static string Other(string name, bool solo = true, string extraRules = null)
        {
            IGamePlugin plugin = EditorHost.Shared.New("Temperate", out _);
            Map map = plugin.Map;
            map.Bounds = new Rectangle(40, 50, 30, 24);
            map.BasicSection.Name = "Other";
            map.BasicSection.SoloMission = solo;
            map.BasicSection.BasePlayer = "BadGuy";
            Building tesla = Place(map, "tsla", "BadGuy", new Point(45, 55));
            tesla.BasePriority = 0;
            tesla.Strength = 99;
            Place(map, "powr", "BadGuy", new Point(5, 5));
            Unit tank = ObjectEdit.PlaceUnit(map, map.UnitTypes.First(u => u.Name == "2tnk"), map.HouseTypes.First(h => h.Name == "Greece"), new Point(50, 60));
            tank.Strength = 77;
            ObjectEdit.PlaceInfantry(map, map.InfantryTypes.First(i => i.Name == "e1"), map.HouseTypes.First(h => h.Name == "Greece"), new Point(52, 60), new[] { 2 });
            ObjectEdit.PlaceTerrain(map, map.TerrainTypes.First(t => t.ExistsInTheater && t.Name == "t01"), new Point(55, 60));
            map.Templates[new Point(41, 51)] = Tile(map);
            map.Overlay[new Point(60, 60)] = new Overlay { Type = map.OverlayTypes.First(o => o.Name == "brik") };
            map.Houses.First(h => h.Type.Name == "Greece").Enabled = true;
            SetWaypoint(map, w => w.Flags.HasFlag(WaypointFlag.Home), new Point(42, 52));
            SetWaypoint(map, w => w.Name == "20", new Point(43, 52));
            SetWaypoint(map, w => w.Name == "21", new Point(44, 52));
            SetWaypoint(map, w => w == map.Waypoints[0], new Point(46, 52));
            if (!solo) SetWaypoint(map, w => w == map.Waypoints[1], new Point(47, 52));
            if (extraRules != null) plugin.SetExtraIniText(extraRules, out _, out _);
            string path = TestPaths.Output("stitch-" + name + ".mpr");
            Assert.True(plugin.Save(path, FileType.INI) > 0);
            return path;
        }

        [Fact]
        public void ARedAlertMapsPlayableAreaIsAddedAsItIs()
        {
            string other = Other("as-is");
            IGamePlugin plugin = Open("Temperate");
            Map map = plugin.Map;
            plugin.Dirty = false;
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out string[] notes);
            Assert.True(plugin.Dirty);
            Assert.Equal(new Rectangle(10, 10, 60, 24), map.Bounds);
            Assert.Equal("Open", map.BasicSection.Name);
            Building tesla = map.Buildings.OfType<Building>().Single(b => b.Location == new Point(45, 15)).Occupier;
            Assert.Equal(("tsla", "BadGuy", 99, 1), (tesla.Type.Name, tesla.House.Name, tesla.Strength, tesla.BasePriority));
            Assert.Equal(2, map.Buildings.OfType<Building>().Count());
            Unit tank = Assert.IsType<Unit>(map.Technos[new Point(50, 20)]);
            Assert.Equal(("2tnk", "Greece", 77), (tank.Type.Name, tank.House.Name, tank.Strength));
            Assert.Equal("e1", Assert.IsType<InfantryGroup>(map.Technos[new Point(52, 20)]).Infantry[2].Type.Name);
            Assert.Contains(map.Technos.OfType<Terrain>(), t => t.Location == new Point(55, 20));
            Assert.NotNull(map.Templates[new Point(41, 11)]);
            Assert.NotNull(map.Templates[new Point(28, 12)]);
            Assert.Equal("brik", map.Overlay[new Point(60, 20)].Type.Name);
            Assert.True(map.Houses.First(h => h.Type.Name == "Greece").Enabled);
            Assert.Contains(notes, n => n.StartsWith("1 object(s) and waypoint(s) outside"));
        }

        [Fact]
        public void WaypointsInUseStayAndTheAddedOnesTakeFreeNumbers()
        {
            string other = Other("waypoints");
            Map map;
            IGamePlugin plugin = Open("Temperate");
            map = plugin.Map;
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out string[] notes);
            Assert.Equal(OpenAt, WaypointAt(map, "Home"));
            Assert.Equal(OpenAt, WaypointAt(map, "20"));
            Assert.Equal(new Point(44, 12), WaypointAt(map, "21"));
            Assert.Null(map.Waypoints[0].Point);
            string note = Assert.Single(notes, n => n.StartsWith("Waypoints"));
            foreach ((string name, Point at) in new[] { ("Home", new Point(42, 12)), ("20", new Point(43, 12)), ("0", new Point(46, 12)) })
            {
                Waypoint moved = Assert.Single(map.Waypoints, w => w.Point == at);
                Assert.Contains(name + "→" + moved.Name, note);
            }
        }

        [Fact]
        public void AStartOfAMultiplayerMapStaysAStart()
        {
            string other = Other("starts", solo: false);
            IGamePlugin plugin = Open("Temperate");
            SetWaypoint(plugin.Map, w => w == plugin.Map.Waypoints[0], OpenAt);
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out _);
            Assert.Equal(new Point?[] { OpenAt, new Point(46, 12), new Point(47, 12) }, plugin.Map.Waypoints.Take(3).Select(w => w.Point));
        }

        [Fact]
        public void WhereMapsOverlapTheAddedOneReplacesGroundAndObjects()
        {
            string other = Other("overlap");
            IGamePlugin plugin = Open("Temperate");
            Map map = plugin.Map;
            Building rebuilt = Place(map, "tsla", "Greece", new Point(20, 20));
            rebuilt.BasePriority = 1;
            // One foot of this building is in the added area.
            Place(map, "weap", "BadGuy", new Point(13, 18));
            ObjectEdit.PlaceUnit(map, map.UnitTypes.First(u => u.Name == "2tnk"), map.HouseTypes.First(h => h.Name == "Greece"), new Point(26, 26));
            ObjectEdit.PlaceTerrain(map, map.TerrainTypes.First(t => t.ExistsInTheater && t.Name == "t01"), new Point(12, 24));
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(15, 15), out string[] notes);
            Building tesla = map.Buildings.OfType<Building>().Single(b => b.Location == new Point(20, 20)).Occupier;
            Assert.Equal(("BadGuy", 1), (tesla.House.Name, tesla.BasePriority));
            Assert.Equal(new[] { "powr", "tsla" }, map.Buildings.OfType<Building>().Select(b => b.Occupier.Type.Name).OrderBy(n => n));
            Assert.Null(map.Technos[new Point(26, 26)]);
            Assert.Contains(map.Technos.OfType<Terrain>(), t => t.Location == new Point(12, 24));
            Assert.Null(map.Overlay[new Point(27, 27)]);
            Assert.NotNull(map.Templates[new Point(28, 12)]);
            Assert.Contains(notes, n => n.StartsWith("3 object(s) that stood where it went"));
            Assert.DoesNotContain(notes, n => n.Contains("no room"));
        }

        [Fact]
        public void GroundTwoMapsShareIsFound()
        {
            string source = TiberianDawnSessionTests.CommunityMap;
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, source, false, out _, new Point(30, 25));
            MapStitch.Meeting expected = new MapStitch.Meeting(new Point(30, 25), Size.Empty, null);
            Assert.Equal(expected, MapStitch.FindMeeting(EditorHost.Shared, plugin, source));
            // Half of it is another map's by now, and the rest still tells where it was.
            for (int cell = 0; cell < plugin.Map.Metrics.Length / 2; ++cell) plugin.Map.Templates[cell] = null;
            Assert.Equal(expected, MapStitch.FindMeeting(EditorHost.Shared, plugin, source));
            Assert.Null(MapStitch.FindMeeting(EditorHost.Shared, Open("Desert"), source));
        }

        /// <summary>A Tiberian Dawn map whose only buildings are comm centres on those cells.</summary>
        private static string Eyes(string name, params Point[] at) => TiberianDawnImportTests.Fixture("stitch-eyes-" + name,
            new[] { "[TERRAIN]", "[OVERLAY]", "[SMUDGE]", "[UNITS]", "[INFANTRY]", "[Base]", "Count=0", "[STRUCTURES]" }.Concat(at.Select((p, n) => $"{n:000}=GoodGuy,EYE,256,{p.Y * 64 + p.X},0,None")).ToArray());

        [Fact]
        public void MapsWithTheSameSuperweaponBuildingMeetAtItAndTheOpenOneMovesToMakeRoom()
        {
            string source = Eyes("one", new Point(30, 20));
            Rectangle area = EditorHost.SharedFor(GameType.TiberianDawn).Load(source, out _).Map.Bounds;
            Size inside = new Size(30 - area.X, 20 - area.Y);
            IGamePlugin plugin = Open("TDTemperate");
            Assert.Null(MapStitch.FindMeeting(EditorHost.Shared, plugin, source));
            Building eye = Place(plugin.Map, "tdeye", "GoodGuy", new Point(20, 20));
            MapStitch.Meeting meeting = MapStitch.FindMeeting(EditorHost.Shared, plugin, source).Value;
            Point wanted = new Point(20, 20) - inside;
            Size move = new Size(Math.Max(0, 1 - wanted.X), Math.Max(0, 1 - wanted.Y));
            Assert.False(move.IsEmpty);
            Assert.Equal(new MapStitch.Meeting(wanted + move, move, eye.Type.DisplayName), meeting);
            // Two of them say nothing about which one is meant.
            Assert.Null(MapStitch.FindMeeting(EditorHost.Shared, plugin, Eyes("two", new Point(30, 20), new Point(30, 30))));

            MapStitch.Add(EditorHost.Shared, plugin, source, false, meeting.Corner, out string[] notes, meeting.Move);
            Assert.Equal(new Point(20, 20) + move, plugin.Map.Buildings.OfType<Building>().Single(b => b.Occupier.Type.Name == "tdeye").Location);
            Assert.Equal(Rectangle.Union(new Rectangle(OpenAt + move, new Size(20, 20)), new Rectangle(meeting.Corner, area.Size)), plugin.Map.Bounds);
            Assert.Contains(notes, n => n.Contains("open map") && n.Contains("moved"));
        }

        [Fact]
        public void MovingAMapTakesEverythingOnItAlong()
        {
            IGamePlugin plugin = Open("Temperate");
            Map map = plugin.Map;
            ObjectEdit.PlaceUnit(map, map.UnitTypes.First(u => u.Name == "2tnk"), map.HouseTypes.First(h => h.Name == "Greece"), new Point(26, 26));
            map.CellTriggers[new Point(22, 23)] = new CellTrigger("abcd");
            Smudge[] Bibs() => map.Smudge.Where(s => s.Value != null).Select(s => s.Value).ToArray();
            int bibs = Bibs().Length;
            MapStitch.Move(map, new Size(5, 7));
            Assert.Equal(new Rectangle(15, 17, 20, 20), map.Bounds);
            Assert.Equal(new Point(17, 19), map.Buildings.OfType<Building>().Single().Location);
            Assert.Equal(0, map.Buildings.OfType<Building>().Single().Occupier.BasePriority);
            Assert.Equal(new Point(31, 33), map.Technos.OfType<Unit>().Single().Location);
            Assert.Equal((true, false), (map.Templates[new Point(33, 19)] != null, map.Templates[new Point(28, 12)] != null));
            Assert.Equal((true, false), (map.Overlay[new Point(32, 34)] != null, map.Overlay[new Point(27, 27)] != null));
            Assert.Equal("abcd", map.CellTriggers[new Point(27, 30)]?.Trigger);
            Assert.Null(map.CellTriggers[new Point(22, 23)]);
            Assert.Equal(new Point(15, 17), WaypointAt(map, "20"));
            Assert.Equal(bibs, Bibs().Length);
            string message = Assert.Throws<InvalidOperationException>(() => MapStitch.Move(map, new Size(100, 0))).Message;
            Assert.Contains("no room to move", message);
            Assert.Equal(new Rectangle(15, 17, 20, 20), map.Bounds);
        }

        [Fact]
        public void AnotherHousesRebuildListIsLeftOut()
        {
            string other = Other("rebuild");
            IGamePlugin plugin = Open("Temperate");
            plugin.Map.BasicSection.BasePlayer = "USSR";
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out _);
            Assert.Equal(-1, plugin.Map.Buildings.OfType<Building>().Single(b => b.Location == new Point(45, 15)).Occupier.BasePriority);
        }

        [Fact]
        public void TheOpenMapsRulesHoldAfterwards()
        {
            string other = Other("rules", extraRules: "[2TNK]\nName=Their tank\n\n[E1]\nName=Their man\n");
            IGamePlugin plugin = Open("Temperate");
            plugin.SetExtraIniText("[2TNK]\nName=Our tank\n", out _, out _);
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out string[] notes);
            Assert.Equal("Our tank", plugin.Map.AllUnitTypes.First(u => u.Name == "2tnk").NameOverride);
            Assert.NotEqual("Their man", plugin.Map.AllInfantryTypes.First(i => i.Name == "e1").NameOverride);
            Assert.Contains("Name=Our tank", plugin.GetExtraIniText());
            Assert.Contains(notes, n => n.Contains("rules"));
        }

        [Fact]
        public void ATiberianDawnMapIsAddedInTheModsTypes()
        {
            string source = TiberianDawnSessionTests.CommunityMap;
            Map td = EditorHost.SharedFor(GameType.TiberianDawn).Load(source, out _).Map;
            Rectangle area = td.Bounds;
            int ground = td.Templates.Count(t => t.Value != null && !t.Value.Type.Flags.HasFlag(TemplateTypeFlag.Clear) && area.Contains(new Point(t.Cell % 64, t.Cell / 64)));
            IGamePlugin plugin = Open(td.Theater.Name);
            int before = plugin.Map.Templates.Count(t => t.Value != null);
            MapStitch.Add(EditorHost.Shared, plugin, source, false, new Point(40, 10), out _);
            Assert.True(ground > 100);
            Assert.Equal(before + ground, plugin.Map.Templates.Count(t => t.Value != null));
            Assert.Equal(Rectangle.Union(new Rectangle(10, 10, 20, 20), new Rectangle(new Point(40, 10), area.Size)), plugin.Map.Bounds);
            Assert.True(plugin.Map.Templates[new Point(28, 12)] != null);
        }

        [Theory]
        [InlineData("BadGuy", 1)]
        [InlineData("USSR", -1)]
        public void ATiberianDawnRebuildListFollowsOnWhenTheSameHouseRebuilds(string rebuilds, int priority)
        {
            string source = TiberianDawnImportTests.Fixture("stitch-base", "[TERRAIN]", "[OVERLAY]", "[SMUDGE]", "[UNITS]", "[INFANTRY]",
                "[STRUCTURES]", "000=BadGuy,NUKE,256,1300,0,None", "[Base]", "000=NUKE," + ((20 << 24) | (20 << 8)), "Count=1");
            IGamePlugin plugin = Open("TDTemperate");
            plugin.Map.BasicSection.BasePlayer = rebuilds;
            MapStitch.Add(EditorHost.Shared, plugin, source, false, new Point(40, 10), out _);
            Building nuke = plugin.Map.Buildings.OfType<Building>().Single(b => b.Occupier.Type.Name == "tdnuke").Occupier;
            Assert.Equal((true, priority), (nuke.IsPrebuilt, nuke.BasePriority));
        }

        [Fact]
        public void AMapOfAnotherTheatreOrThatDoesNotFitIsRefusedAndNothingChanges()
        {
            string other = Other("refused");
            IGamePlugin plugin = Open("Snow");
            string message = Assert.Throws<InvalidOperationException>(() => MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out _)).Message;
            Assert.Contains("Temperate map and the open one is Snow", message);
            Assert.Equal(new Rectangle(10, 10, 20, 20), plugin.Map.Bounds);
            plugin = Open("Temperate");
            message = Assert.Throws<InvalidOperationException>(() => MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(98, 10), out _)).Message;
            Assert.Contains("30 by 24 cells and doesn't fit at 98,10", message);
            Assert.Equal(new Rectangle(10, 10, 20, 20), plugin.Map.Bounds);
        }

        [Fact]
        public void RoomIsFoundBesideThePlayableAreaAndNotOverIt()
        {
            Map map = Open("Temperate").Map;
            Assert.Equal(new Point(30, 10), MapStitch.FindRoom(map, new Size(30, 24)));
            map.Bounds = new Rectangle(1, 1, 126, 126);
            Assert.Equal(new Point(67, 1), MapStitch.FindRoom(map, new Size(60, 60)));
            Assert.Null(MapStitch.FindRoom(map, new Size(120, 120)));
        }

        [Fact]
        public void TheStitchedMapSavesAndLoadsAgainWhole()
        {
            string other = Other("saved");
            IGamePlugin plugin = Open("Temperate");
            MapStitch.Add(EditorHost.Shared, plugin, other, false, new Point(40, 10), out _);
            string path = TestPaths.Output("stitched.mpr");
            Assert.True(plugin.Save(path, FileType.INI) > 0);
            Map map = plugin.Map, again = EditorHost.Shared.Load(path, out string[] errors).Map;
            Assert.Empty(errors);
            Assert.Equal(map.Bounds, again.Bounds);
            Assert.Equal((map.Buildings.OfType<Building>().Count(), map.Technos.Count(), map.Waypoints.Count(w => w.Cell.HasValue)),
                (again.Buildings.OfType<Building>().Count(), again.Technos.Count(), again.Waypoints.Count(w => w.Cell.HasValue)));
        }

        [Fact]
        public void AConvertedMapCanStartAtACorner()
        {
            Map map = TiberianDawnImport.Convert(EditorHost.Shared, TiberianDawnSessionTests.CommunityMap, false, out _, new Point(1, 1)).Map;
            Assert.Equal(new Rectangle(new Point(1, 1), MapStitch.PlayableSize(TiberianDawnSessionTests.CommunityMap)), map.Bounds);
            Assert.True(map.Templates.Count(t => t.Value != null) > 100);
        }
    }
}
