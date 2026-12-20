using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;
using RaBasic = MobiusEditor.RedAlert.BasicSection;
using RaHouse = MobiusEditor.RedAlert.House;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>
    /// Map settings (the [Basic] section plus the briefing) edit as one undo step, and the
    /// solo-mission flag flips which save rules apply: a solo map wants the Home waypoint
    /// placed instead of two player starts.
    /// </summary>
    public class MapSettingsTests
    {
        [Fact]
        public void SettingsEditAsOneUndoStep()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
                string originalName = doc.Map.BasicSection.Name;
                doc.EditMapSettings(() =>
                {
                    doc.Map.BasicSection.Name = "My Mission";
                    doc.Map.BasicSection.Author = "Luke";
                    doc.Map.BasicSection.SoloMission = true;
                    doc.Map.BriefingSection.Briefing = "Destroy everything.";
                });
                Assert.Equal("My Mission", doc.Map.BasicSection.Name);
                Assert.True(doc.Map.BasicSection.SoloMission);
                doc.Undo();
                Assert.Equal(originalName, doc.Map.BasicSection.Name);
                Assert.False(doc.Map.BasicSection.SoloMission);
                Assert.NotEqual("Destroy everything.", doc.Map.BriefingSection.Briefing);
                doc.Redo();
                Assert.Equal("My Mission", doc.Map.BasicSection.Name);
                Assert.Equal("Destroy everything.", doc.Map.BriefingSection.Briefing);
            }
        }

        [Fact]
        public void SoloMissionSwitchesTheSaveRules()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.NewMap("Temperate");
                // Skirmish: needs two start waypoints.
                Assert.Contains("starting locations", doc.Plugin.Validate(FileType.INI, false, false) ?? "");
                doc.EditMapSettings(() => doc.Map.BasicSection.SoloMission = true);
                // Solo: needs the Home waypoint instead.
                Assert.Contains("Home waypoint", doc.Plugin.Validate(FileType.INI, false, false) ?? "");
                Waypoint home = doc.Map.Waypoints.First(w => w.Flags.HasFlag(WaypointFlag.Home));
                doc.Map.Metrics.GetCell(new System.Drawing.Point(doc.Map.Bounds.Left + 3, doc.Map.Bounds.Top + 3), out int cell);
                home.Cell = cell;
                Assert.Null(doc.Plugin.Validate(FileType.INI, false, false));
            }
        }

        private static RaHouse Spain(MapDocument doc) => (RaHouse)doc.Map.Houses.First(h => h.Type.Name == "Spain");

        [Fact]
        public void HouseSettingsEditAsOneUndoStepAndSave()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
                RaHouse before = Spain(doc);
                (int credits, int tech, int iq, int maxUnit, string edge, int allies) = (before.Credits, before.TechLevel, before.IQ, before.MaxUnit, before.Edge, before.Allies.Value);
                doc.EditMapSettings(() =>
                {
                    RaHouse spain = Spain(doc);
                    spain.Credits = 4321;
                    spain.TechLevel = 3;
                    spain.IQ = 2;
                    spain.MaxUnit = 77;
                    spain.Edge = "West";
                    AlliesMask mask = spain.Allies;
                    mask.Set(doc.Map.HouseTypes.First(h => h.Name == "Greece").ID);
                    spain.Allies = mask;
                });
                string path = TestPaths.Output(Path.Combine("map-settings", "houses.ini"));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                doc.Save(path);
                doc.Undo();
                RaHouse undone = Spain(doc);
                Assert.Equal((credits, tech, iq, maxUnit, edge, allies), (undone.Credits, undone.TechLevel, undone.IQ, undone.MaxUnit, undone.Edge, undone.Allies.Value));
                doc.Redo();
                Assert.Equal(4321, Spain(doc).Credits);
                using (MapDocument reopened = new MapDocument(EditorHost.Shared))
                {
                    reopened.Open(path);
                    RaHouse saved = Spain(reopened);
                    Assert.Equal((4321, 3, 2, 77, "West"), (saved.Credits, saved.TechLevel, saved.IQ, saved.MaxUnit, saved.Edge));
                    Assert.Contains(reopened.Map.HouseTypes.First(h => h.Name == "Greece").ID, saved.Allies);
                }
            }
        }

        [Fact]
        public void ThemeMoviesAndMissionFlagsEditAsOneUndoStepAndSave()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
                RaBasic basic = (RaBasic)doc.Map.BasicSection;
                (string theme, string win, string intro, bool skip, bool carry) = (basic.Theme, basic.Win, basic.Intro, basic.SkipScore, basic.ToCarryOver);
                string newTheme = doc.Map.ThemeTypes.First(t => t != theme && t != doc.Map.ThemeEmpty);
                string newMovie = doc.Map.MovieTypes.First(m => m != win && m != intro && m != doc.Map.MovieEmpty);
                doc.EditMapSettings(() =>
                {
                    basic.Theme = newTheme;
                    basic.Win = newMovie;
                    basic.Intro = newMovie;
                    basic.SkipScore = !skip;
                    basic.ToCarryOver = !carry;
                });
                string path = TestPaths.Output(Path.Combine("map-settings", "scenario.ini"));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                doc.Save(path);
                doc.Undo();
                Assert.Equal((theme, win, intro, skip, carry), (basic.Theme, basic.Win, basic.Intro, basic.SkipScore, basic.ToCarryOver));
                using (MapDocument reopened = new MapDocument(EditorHost.Shared))
                {
                    reopened.Open(path);
                    RaBasic saved = (RaBasic)reopened.Map.BasicSection;
                    Assert.Equal((newTheme, newMovie, newMovie, !skip, !carry), (saved.Theme, saved.Win, saved.Intro, saved.SkipScore, saved.ToCarryOver));
                }
            }
        }
    }
}
