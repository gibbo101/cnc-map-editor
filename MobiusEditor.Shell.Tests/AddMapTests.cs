using System;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>Adding another map to the open one is a single undo step, and a refused one leaves the open map alone.</summary>
    public class AddMapTests
    {
        private static string Saved(MapDocument doc)
        {
            string path = TestPaths.Output("add-map-state.mpr");
            Assert.True(doc.Plugin.Save(path, FileType.INI) > 0);
            return File.ReadAllText(path);
        }

        private static MapDocument Converted()
        {
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.ImportTiberianDawn(TiberianDawnSessionTests.CommunityMap, false, new Point(1, 1));
            return doc;
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(3, 2)]
        public void UndoTakesTheWholeMapOutAndRedoPutsItBack(int right, int down)
        {
            using (MapDocument doc = Converted())
            {
                Rectangle bounds = doc.Map.Bounds;
                Size size = MapStitch.PlayableSize(TiberianDawnSessionTests.CommunityMap);
                // Two cells of overlap make the added ground replace some that was there.
                Size move = new Size(right, down);
                Point at = new Point(bounds.Right - 2, bounds.Top) + move, trigger = new Point(5, 6);
                doc.Map.CellTriggers[trigger] = new CellTrigger("abcd");
                string before = Saved(doc);
                doc.AddMap(TiberianDawnSessionTests.CommunityMap, false, at, move);
                string after = Saved(doc);
                Assert.NotEqual(before, after);
                Assert.Equal(Rectangle.Union(new Rectangle(bounds.Location + move, bounds.Size), new Rectangle(at, size)), doc.Map.Bounds);
                Assert.NotNull(doc.Map.CellTriggers[trigger + move]);
                Assert.NotEmpty(doc.LoadNotes);
                Assert.True(doc.CanUndo);
                doc.Undo();
                Assert.False(doc.CanUndo);
                Assert.Equal(before, Saved(doc));
                Assert.NotNull(doc.Map.CellTriggers[trigger]);
                doc.Redo();
                Assert.Equal(after, Saved(doc));
                doc.Undo();
                Assert.Equal(before, Saved(doc));
            }
        }

        [Fact]
        public void ARefusedMapLeavesTheOpenOneAsItWas()
        {
            using (MapDocument doc = Converted())
            {
                doc.Plugin.Dirty = false;
                string redAlert = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
                Assert.Throws<InvalidOperationException>(() => doc.AddMap(redAlert, false, new Point(1, 1)));
                Assert.Throws<InvalidOperationException>(() => doc.AddMap(TiberianDawnSessionTests.CommunityMap, false, new Point(100, 100)));
                Assert.False(doc.HasUnsavedChanges);
                Assert.False(doc.CanUndo);
                Assert.True(doc.Map.Theater.IsModTheater);
                // Drawing works only while the tiles in use are the open map's.
                doc.Scale = 1.0 / 32;
                using (doc.Render()) { }
            }
        }
    }
}
