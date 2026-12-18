using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>A mod colour that depends on the map's file name shows in the view as soon as a save renames the map.</summary>
    public class ModHouseRenderTests
    {
        [Fact]
        public void SavingUnderANameThatChangesAHousesColourRedrawsIt()
        {
            MapDocument doc = new MapDocument(new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { ModHouseTests.HouseMod() }));
            doc.NewMap();
            doc.Scale = 1.0 / 4;
            Rectangle b = doc.Map.Bounds;
            doc.PlaceWaypoint(0, new Point(b.Left + 2, b.Top + 2));
            doc.PlaceWaypoint(1, new Point(b.Right - 2, b.Bottom - 2));
            doc.PlacementHouse = doc.Map.HouseTypes.Single(h => h.Name == "USSR");
            Point at = new Point(b.Left + 10, b.Top + 10);
            doc.PlaceUnit(at, doc.Map.UnitTypes.First(u => u.Name == "2tnk"));
            string dir = TestPaths.Output("mod-house-render");
            Directory.CreateDirectory(dir);
            doc.Save(Path.Combine(dir, "SOV01.INI"));
            using (Bitmap stock = doc.Render())
            {
                doc.Save(Path.Combine(dir, "TFSOV01.INI"));
                using (Bitmap campaign = doc.Render())
                {
                    int tile = campaign.Width / doc.Map.Metrics.Width;
                    bool differs = Enumerable.Range(0, tile * tile).Any(i =>
                        stock.GetPixel(at.X * tile + i % tile, at.Y * tile + i / tile) != campaign.GetPixel(at.X * tile + i % tile, at.Y * tile + i / tile));
                    Assert.True(differs);
                }
            }
        }
    }
}
