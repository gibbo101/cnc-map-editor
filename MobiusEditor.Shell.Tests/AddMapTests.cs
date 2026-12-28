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

        [Fact]
        public void UndoTakesTheWholeMapOutAndRedoPutsItBack()
        {
            using (MapDocument doc = Converted())
            {
                Rectangle bounds = doc.Map.Bounds;
                Size size = MapStitch.PlayableSize(TiberianDawnSessionTests.CommunityMap);
                // Two cells of overlap make the added ground replace some that was there.
                Point at = new Point(bounds.Right - 2, bounds.Top);
                string before = Saved(doc);
                doc.AddMap(TiberianDawnSessionTests.CommunityMap, false, at);
                string after = Saved(doc);
                Assert.NotEqual(before, after);
                Assert.Equal(Rectangle.Union(bounds, new Rectangle(at, size)), doc.Map.Bounds);
                Assert.NotEmpty(doc.LoadNotes);
                Assert.True(doc.CanUndo);
                doc.Undo();
                Assert.False(doc.CanUndo);
                Assert.Equal(before, Saved(doc));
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
