using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>A map becomes a co-op mission for a number of players, each held to a side or not.</summary>
    public class CoopSettingsTests
    {
        private static MapDocument NewMission(int seats, params string[] sides)
        {
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.NewMap("Temperate");
            CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
            Assert.False(coop.IsCoop);
            coop.IsCoop = true;
            coop.Seats = seats;
            for (int i = 0; i < sides.Length; i++) coop.SeatSides[i] = sides[i];
            doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
            return doc;
        }

        private static void Start(MapDocument doc, int index, int x, int y)
        {
            doc.Map.Metrics.GetCell(new System.Drawing.Point(x, y), out int cell);
            doc.Map.Waypoints[index].Cell = cell;
        }

        [Fact]
        public void AThreePlayerMissionSavesASeatForEachPlayer()
        {
            using (MapDocument doc = NewMission(3, "GDI", null, "Nod"))
            {
                for (int i = 0; i < 3; i++) Start(doc, i, 20 + i * 5, 20);
                string path = TestPaths.Output("coop-three.mpr");
                doc.Save(path);
                MobiusEditor.Utility.INI ini = new MobiusEditor.Utility.INI();
                ini.Parse(File.ReadAllText(path));
                Assert.Equal("yes", ini.Sections["Basic"]["IsCoopMode"]);
                Assert.Equal("Multi1", ini.Sections["Basic"]["Player"]);
                Assert.Equal(new[] { "Multi1", "Multi2", "Multi3" }, ini.Sections.Select(s => s.Name).Where(n => n.StartsWith("Multi")));
                Assert.Equal("GDI", ini.Sections["Multi1"]["Side"]);
                Assert.Null(ini.Sections["Multi2"].TryGetValue("Side"));
                Assert.Equal("Nod", ini.Sections["Multi3"]["Side"]);
                Assert.All(new[] { "Multi1", "Multi2", "Multi3" }, seat => Assert.Equal(3, ini.Sections[seat]["Allies"].Split(',').Count(a => a.StartsWith("Multi"))));
                using (MapDocument again = new MapDocument(EditorHost.Shared))
                {
                    again.Open(path);
                    CoopSettings read = CoopSettings.Read((ICoopMap)again.Plugin);
                    Assert.Equal((true, 3), (read.IsCoop, read.Seats));
                    Assert.Equal(new[] { "GDI", null, "Nod" }, read.SeatSides.Take(3));
                }
            }
        }

        [Fact]
        public void UndoTakesTheMissionBack()
        {
            using (MapDocument doc = NewMission(2, "GDI", "GDI"))
            {
                Assert.True(((ICoopMap)doc.Plugin).IsCoopMission);
                doc.Undo();
                Assert.False(((ICoopMap)doc.Plugin).IsCoopMission);
                Assert.Null(((ICoopMap)doc.Plugin).GetExtraValue("Multi1", "Side"));
                doc.Redo();
                Assert.Equal("GDI", CoopSettings.Read((ICoopMap)doc.Plugin).SeatSides[0]);
            }
        }

        private static void AssertPlayedBy(MapDocument doc, string house)
        {
            HouseType player = doc.Map.HouseTypes.First(h => h.Equals(house));
            string[] owners = doc.Map.Technos.OfType<Unit>().Select(u => u.Occupier.House.Name).Distinct().OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "BadGuy", house }.OrderBy(n => n), owners);
            Assert.Contains(doc.Map.Technos.OfType<InfantryGroup>().SelectMany(g => g.Occupier.Infantry), i => i?.House == player);
            Trigger win = doc.Map.Triggers.Single(t => t.Name == "WIN"), lose = doc.Map.Triggers.Single(t => t.Name == "LOSE");
            Assert.Equal(("BadGuy", 9L, (long)player.ID), (win.House, win.Event1.Data, win.Action1.Data));
            Assert.Equal((house, (long)player.ID, (long)player.ID), (lose.House, lose.Event1.Data, lose.Action1.Data));
            Assert.Equal(player.ID, doc.Map.Triggers.Single(t => t.Name == "dely").Event1.Data);
        }

        [Fact]
        public void TheFirstPlayerTakesOverASinglePlayerMissionInOneStep()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTG403.INI"));
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                Assert.Equal(("GoodGuy", "GDI", "GDI"), (coop.HandOver.Name, coop.SeatSides[0], coop.SeatSides[1]));
                AssertPlayedBy(doc, "GoodGuy");
                coop.IsCoop = true;
                doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
                AssertPlayedBy(doc, "Multi1");
                Assert.All(new[] { "Multi1", "Multi2" }, name =>
                {
                    MobiusEditor.RedAlert.House seat = doc.Map.Houses.OfType<MobiusEditor.RedAlert.House>().First(h => h.Type.Equals(name));
                    Assert.Equal((true, 40, 3, "South"), (seat.Enabled, seat.Credits, seat.TechLevel, seat.Edge));
                    Assert.Contains(doc.Map.HouseTypes.First(h => h.Equals("Neutral")).ID, seat.Allies);
                });
                Assert.Null(CoopSettings.Read((ICoopMap)doc.Plugin).HandOver);
                doc.Undo();
                AssertPlayedBy(doc, "GoodGuy");
                doc.Redo();
                AssertPlayedBy(doc, "Multi1");
            }
        }

        private static int?[] RouteCells(MapDocument doc) =>
            doc.Map.TeamTypes.SelectMany(t => t.Missions).Where(m => m.Mission.ArgType == TeamMissionArgType.Waypoint).Select(m => doc.Map.Waypoints[m.Argument].Cell).ToArray();

        [Fact]
        public void TeamsKeepTheirRoutesWhenThePlayersTakeTheirWaypoints()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTG403.INI"));
                int?[] routes = RouteCells(doc), before = doc.Map.Waypoints.Select(w => w.Cell).ToArray();
                Assert.NotEmpty(routes);
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                coop.IsCoop = true;
                doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
                Assert.Equal(routes, RouteCells(doc));
                Assert.DoesNotContain(doc.Map.TeamTypes.SelectMany(t => t.Missions), m => m.Mission.ArgType == TeamMissionArgType.Waypoint && m.Argument < 2);
                int home = doc.Map.Waypoints.First(w => w.Flags.HasFlag(WaypointFlag.Home)).Cell.Value;
                Assert.Equal(new int?[] { home, home + 1 }, doc.Map.Waypoints.Take(2).Select(w => w.Cell));
                Assert.Equal(before.Skip(2).Take(6), doc.Map.Waypoints.Skip(2).Take(6).Select(w => w.Cell));
                Assert.DoesNotContain("no player start", doc.Warnings ?? "");
                doc.Undo();
                Assert.Equal(before, doc.Map.Waypoints.Select(w => w.Cell));
                Assert.Equal(routes, RouteCells(doc));
            }
        }

        [Fact]
        public void TheSinglePlayersForcesCanStayWhereTheyAre()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTG403.INI"));
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                coop.IsCoop = true;
                coop.HandOver = null;
                doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
                AssertPlayedBy(doc, "GoodGuy");
            }
        }

        [Fact]
        public void TurningItOffLeavesTheHousesAlone()
        {
            using (MapDocument doc = NewMission(2, "GDI", "Nod"))
            {
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                coop.IsCoop = false;
                doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
                Assert.False(((ICoopMap)doc.Plugin).IsCoopMission);
                Assert.Equal(2, ((ICoopMap)doc.Plugin).CoopSeats.Count());
                Assert.Equal("Nod", ((ICoopMap)doc.Plugin).GetExtraValue("Multi2", "Side"));
            }
        }

        [Fact]
        public void AnUnfinishedMissionIsWarnedAbout()
        {
            using (MapDocument doc = NewMission(3))
            {
                Start(doc, 0, 20, 20);
                Start(doc, 1, 25, 20);
                Assert.Contains("Player 3 of this co-op mission has no player start waypoint (number 2)", doc.Warnings);
                Assert.Contains(ActionTypes.TACTION_WIN, doc.Warnings);
                Assert.Contains(ActionTypes.TACTION_LOSE, doc.Warnings);
            }
        }

        [Fact]
        public void ASkirmishMapWhoseLobbyWillShowMoreSeatsThanItHasStartsIsWarnedAbout()
        {
            using (MapDocument doc = NewMission(2))
            {
                doc.EditMapSettings(() => new CoopSettings { IsCoop = false }.Apply((ICoopMap)doc.Plugin));
                Start(doc, 0, 20, 20);
                Start(doc, 1, 25, 20);
                Assert.DoesNotContain("lobby", doc.Warnings ?? "");
                Start(doc, 8, 30, 20);
                Assert.Contains("The lobby will show 3 seats, but the map has 2 player starts", doc.Warnings);
                for (int waypoint = 9; waypoint < 20; ++waypoint) Start(doc, waypoint, 30, 11 + waypoint);
                Assert.Contains("The lobby will show 8 seats", doc.Warnings);
                for (int player = 2; player < 8; ++player) Start(doc, player, 20 + player, 25);
                Assert.DoesNotContain("lobby", doc.Warnings ?? "");
            }
        }

        [Fact]
        public void ABundledMissionReadsAsItIsAndIsNotWarnedAbout()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFBA3001.INI"));
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                Assert.Equal((true, 2, "Allies", "Allies"), (coop.IsCoop, coop.Seats, coop.SeatSides[0], coop.SeatSides[1]));
                Assert.DoesNotContain("co-op", doc.Warnings ?? "");
            }
        }

        [Fact]
        public void TheLobbyGetsOneStartForEachPlayerWhateverElseTheStartWaypointsDo()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFBA3001.INI"));
                Assert.True(doc.Map.Waypoints.Count(w => w.Flags.HasFlag(WaypointFlag.PlayerStart) && w.Cell.HasValue) > 2);
                Assert.Equal(new[] { doc.Map.Waypoints[0].Cell.Value, doc.Map.Waypoints[1].Cell.Value }, SavedStarts(doc, "coop-starts.mpr"));
                int home = doc.Map.Waypoints.First(w => w.Flags.HasFlag(WaypointFlag.Home)).Cell.Value;
                doc.Map.Waypoints[0].Cell = doc.Map.Waypoints[1].Cell = null;
                Assert.Equal(new[] { home, home + 1 }, SavedStarts(doc, "coop-home-starts.mpr"));
            }
        }

        private static int[] SavedStarts(MapDocument doc, string name)
        {
            string path = TestPaths.Output(name);
            doc.Save(path);
            return Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(Path.ChangeExtension(path, ".json")))["Waypoints"].Select(w => (int)w).ToArray();
        }
    }
}
