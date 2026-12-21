using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>A house picker shows the label a mod gives a house and picks the house itself.</summary>
    public class HousePickerTests
    {
        private static MapDocument Open()
        {
            MapDocument doc = new MapDocument(new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { NamingMod.Dir() }));
            doc.Open(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
            return doc;
        }

        [Fact]
        public void RowsShowLabelsAndStandForHouses()
        {
            using (MapDocument doc = Open())
            {
                HousePicker picker = new HousePicker(doc.Map.HouseTypes);
                int good = picker.IndexOf("goodguy");
                Assert.Equal("GDI (GoodGuy)", picker.Labels[good]);
                Assert.Equal("GoodGuy", picker.NameAt(good));
                Assert.Same(doc.Map.HouseTypes.Single(h => h.Name == "GoodGuy"), picker.At(good));
                Assert.Equal("Spain", picker.Labels[picker.IndexOf("Spain")]);
                Assert.Equal(-1, picker.IndexOf("GDI (GoodGuy)"));
                Assert.Equal(-1, picker.IndexOf(null));
                Assert.Equal(-1, picker.IndexOf("None"));
                Assert.Null(picker.At(-1));
                Assert.Null(picker.NameAt(-1));
            }
        }

        [Fact]
        public void NoneLeadsWhenAskedFor()
        {
            using (MapDocument doc = Open())
            {
                HousePicker picker = new HousePicker(doc.Map.HouseTypes, withNone: true);
                Assert.Equal(House.None, picker.Labels[0]);
                Assert.Equal(House.None, picker.NameAt(0));
                Assert.Null(picker.At(0));
                Assert.Equal(0, picker.IndexOf("none"));
                Assert.Equal("BadGuy", picker.NameAt(picker.Labels.ToList().IndexOf("Nod (BadGuy)")));
            }
        }

        [Fact]
        public void PropertiesOfferLabelsAndNameTheOwner()
        {
            using (MapDocument doc = Open())
            {
                doc.PlacementHouse = doc.Map.HouseTypes.Single(h => h.Name == "BadGuy");
                Unit unit = doc.PlaceUnit(new Point(20, 20), doc.AvailableUnits().First(t => t.IsGroundUnit));
                ObjectPropertiesPresentation p = ObjectPropertiesPresenter.For(doc.Plugin, unit);
                Assert.Equal("BadGuy", p.House);
                Assert.Equal("Nod (BadGuy)", p.Houses.Labels[p.Houses.IndexOf(p.House)]);
            }
        }
    }
}
