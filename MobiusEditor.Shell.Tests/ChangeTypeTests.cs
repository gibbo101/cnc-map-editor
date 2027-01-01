using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>A placed soldier or unit can become another of its kind and keeps everything else.</summary>
    public class ChangeTypeTests
    {
        private static MapDocument Open()
        {
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
            return doc;
        }

        [Fact]
        public void AMinigunnerBecomesAGrenadierAndKeepsTheRest()
        {
            using (MapDocument doc = Open())
            {
                doc.PlacementHouse = doc.Map.HouseTypes.First(h => h.Name == "USSR");
                Infantry man = doc.PlaceInfantry(new Point(20, 20), doc.AvailableInfantry().Single(t => t.Name == "e1"));
                DirectionType south = doc.Map.UnitDirectionTypes.Single(d => d.Facing == FacingType.South);
                doc.EditObjectProperties(man, () => { man.Strength = 90; man.Mission = "Hunt"; man.Direction = south; });

                TypePicker types = ObjectPropertiesPresenter.For(doc.Plugin, man).Types;
                Assert.Equal("e1", types.At(types.IndexOf(man.Type)).Name);
                Assert.Equal(types.Labels.Count, types.Labels.Distinct().Count());
                ITechnoType grenadier = Enumerable.Range(0, types.Labels.Count).Select(types.At).Single(t => t.Name == "e2");
                doc.ChangeType(man, grenadier);

                Assert.Equal("e2", man.Type.Name);
                Assert.Equal(("USSR", 90, "Hunt", south), (man.House.Name, man.Strength, man.Mission, man.Direction));
                string path = TestPaths.Output("change-type.ini");
                doc.Save(path);
                Assert.Contains("=USSR,E2,90,", File.ReadAllText(path), System.StringComparison.OrdinalIgnoreCase);
                doc.Undo();
                Assert.Equal("e1", man.Type.Name);
                doc.Redo();
                Assert.Equal("e2", man.Type.Name);
            }
        }

        [Fact]
        public void AUnitIsOfferedOnlyItsOwnKind()
        {
            using (MapDocument doc = Open())
            {
                Unit tank = doc.PlaceUnit(new Point(20, 20), doc.AvailableUnits().First(t => t.IsGroundUnit));
                TypePicker types = ObjectPropertiesPresenter.For(doc.Plugin, tank).Types;
                UnitType[] offered = Enumerable.Range(0, types.Labels.Count).Select(i => (UnitType)types.At(i)).ToArray();
                Assert.Equal(doc.AvailableUnits().Count(t => t.IsGroundUnit), offered.Length);
                Assert.All(offered, t => Assert.True(t.IsGroundUnit));
                Assert.Equal(types.Labels.Count, types.Labels.Distinct().Count());
                doc.ChangeType(tank, doc.AvailableUnits().First(t => t.IsVessel));
                Assert.True(tank.Type.IsGroundUnit);
            }
        }

        [Fact]
        public void BuildingsAndTreesHaveNoTypesToOffer()
        {
            using (MapDocument doc = Open())
            {
                Building power = doc.PlaceBuilding(new Point(20, 20), doc.AvailableBuildings().Single(b => b.Name == "powr"));
                Assert.Null(ObjectPropertiesPresenter.For(doc.Plugin, power).Types);
                Terrain tree = doc.PlaceTerrain(new Point(25, 25), doc.AvailableTerrain().First());
                Assert.Null(ObjectPropertiesPresenter.For(doc.Plugin, tree).Types);
            }
        }
    }
}
