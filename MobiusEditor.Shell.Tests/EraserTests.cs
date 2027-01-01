using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>
    /// The eraser takes the top thing off a cell whatever its kind, and never the ground. An
    /// object can also be removed by itself, as the Delete key does.
    /// </summary>
    public class EraserTests
    {
        private static readonly Point At = new Point(20, 20);

        private static MapDocument Open()
        {
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
            return doc;
        }

        private static OverlayType Overlay(MapDocument doc, string name) => doc.Map.OverlayTypes.Single(o => o.Name == name);

        [Fact]
        public void TakesTheUnitThenTheOreThenTheCraterAndLeavesTheGround()
        {
            using (MapDocument doc = Open())
            {
                doc.Map.Overlay[At] = null;
                doc.PlaceTemplate(At, doc.Map.TemplateTypes.Single(t => t.Name == "sh09"));
                Template ground = doc.Map.Templates[At];
                Assert.NotNull(ground);
                doc.PlaceSmudge(At, doc.AvailableSmudge().First(s => !s.IsMultiCell));
                doc.PlaceOverlay(At, doc.Map.OverlayTypes.First(o => o.IsResource && o.ExistsInTheater));
                Unit unit = doc.PlaceUnit(At, doc.AvailableUnits().First(t => t.IsGroundUnit));
                Assert.NotNull(unit);
                Assert.NotNull(doc.Map.Overlay[At]);

                Assert.True(doc.EraseTopAt(At));
                Assert.Null(doc.Map.Technos[At]);
                Assert.NotNull(doc.Map.Overlay[At]);
                Assert.True(doc.EraseTopAt(At));
                Assert.Null(doc.Map.Overlay[At]);
                Assert.NotNull(doc.Map.Smudge[At]);
                Assert.True(doc.EraseTopAt(At));
                Assert.Null(doc.Map.Smudge[At]);
                Assert.False(doc.EraseTopAt(At));
                Assert.Same(ground, doc.Map.Templates[At]);

                for (int i = 0; i < 3; i++) doc.Undo();
                Assert.Same(unit, doc.Map.Technos[At]);
                Assert.NotNull(doc.Map.Overlay[At]);
                Assert.NotNull(doc.Map.Smudge[At]);
            }
        }

        [Theory]
        [InlineData("brik")]
        [InlineData("wcrate")]
        [InlineData("gem01")]
        public void TakesEveryKindOfOverlay(string name)
        {
            using (MapDocument doc = Open())
            {
                doc.Map.Overlay[At] = null;
                doc.PlaceOverlay(At, Overlay(doc, name));
                Assert.NotNull(doc.Map.Overlay[At]);
                Assert.True(doc.EraseTopAt(At));
                Assert.Null(doc.Map.Overlay[At]);
            }
        }

        [Fact]
        public void TakesTheSoldierNearestThePointer()
        {
            using (MapDocument doc = Open())
            {
                InfantryType type = doc.AvailableInfantry().First();
                Infantry upperLeft = doc.PlaceInfantry(At, type, new Point(2, 2));
                Infantry lowerRight = doc.PlaceInfantry(At, type, new Point(21, 21));
                Assert.True(doc.EraseTopAt(At, new Point(21, 21)));
                Assert.True(doc.IsObjectOnMap(upperLeft));
                Assert.False(doc.IsObjectOnMap(lowerRight));
            }
        }

        [Fact]
        public void RemovesAnObjectWhoseCornerCellIsEmpty()
        {
            using (MapDocument doc = Open())
            {
                Terrain tree = doc.PlaceTerrain(At, doc.AvailableTerrain().Single(t => t.Name == "t01"));
                Assert.NotNull(tree);
                Assert.Null(doc.Map.Technos[At]);
                Assert.True(doc.EraseObject(tree));
                Assert.False(doc.IsObjectOnMap(tree));
                Assert.False(doc.EraseObject(tree));
                doc.Undo();
                Assert.True(doc.IsObjectOnMap(tree));
            }
        }

        [Fact]
        public void RemovesEachKindOfObjectAsOneUndoStep()
        {
            using (MapDocument doc = Open())
            {
                object[] placed =
                {
                    doc.PlaceBuilding(new Point(20, 20), doc.AvailableBuildings().Single(b => b.Name == "powr")),
                    doc.PlaceUnit(new Point(25, 20), doc.AvailableUnits().First(t => t.IsGroundUnit)),
                    doc.PlaceInfantry(new Point(27, 20), doc.AvailableInfantry().First()),
                };
                foreach (object techno in placed)
                {
                    Assert.NotNull(techno);
                    Assert.True(doc.EraseObject(techno));
                    Assert.False(doc.IsObjectOnMap(techno));
                    doc.Undo();
                    Assert.True(doc.IsObjectOnMap(techno));
                }
                Assert.False(doc.EraseObject(null));
            }
        }

        [Fact]
        public void TheBoundsAreThoseOfWhatWouldGo()
        {
            using (MapDocument doc = Open())
            {
                doc.PlaceBuilding(At, doc.AvailableBuildings().Single(b => b.Name == "powr"));
                Assert.Equal(new Rectangle(20, 20, 2, 2), doc.EraseBoundsAt(new Point(21, 21)));
                doc.Map.Overlay[new Point(30, 30)] = null;
                Assert.Null(doc.EraseBoundsAt(new Point(30, 30)));
                doc.PlaceOverlay(new Point(30, 30), Overlay(doc, "brik"));
                Assert.Equal(new Rectangle(30, 30, 1, 1), doc.EraseBoundsAt(new Point(30, 30)));
            }
        }
    }
}
