using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>What a Tiberian Dawn map keeps but can't show follows the edits around it, and undo puts it back.</summary>
    public class KeptEntryTdTests
    {
        private static MapDocument Open(string name, params string[] sections)
        {
            string dir = TestPaths.Output("td-" + name);
            Directory.CreateDirectory(dir);
            bool keep = true;
            string[] lines = File.ReadAllLines(TiberianDawnSessionTests.CommunityMap)
                .Where(l => { if (l.StartsWith("[")) keep = !sections.Contains(l.Trim(), System.StringComparer.OrdinalIgnoreCase); return keep; }).ToArray();
            string path = Path.Combine(dir, "FIXTURE.INI");
            File.WriteAllLines(path, lines.Append("").Concat(sections));
            File.Copy(Path.ChangeExtension(TiberianDawnSessionTests.CommunityMap, ".BIN"), Path.ChangeExtension(path, ".BIN"), true);
            MapDocument doc = new MapDocument(EditorHost.SharedFor(GameType.TiberianDawn));
            doc.Open(path);
            return doc;
        }

        private static string[] Kept(MapDocument doc, string section) =>
            doc.Map.UnknownEntries.Where(u => u.Section == section).Select(u => u.Value).ToArray();

        private static MapDocument WithHunt() => Open("kept-trigger", "[Overlay]",
            "[Triggers]", "hunt=Destroyed,All to Hunt,0,None,None,1",
            "[CellTriggers]", "2000=hunt",
            "[Terrain]", "2300=T18,None", "2365=T04,hunt",
            "[Structures]", "0=GoodGuy,NUKE,256,2000,0,None", "1=GoodGuy,HQ,256,2000,0,hunt",
            "[Units]", "0=GoodGuy,LTNK,256,2010,0,Guard,None", "1=GoodGuy,MTNK,256,2010,0,Guard,hunt",
            "[Infantry]", "0=GoodGuy,E1,256,2020,2,Guard,0,None", "1=GoodGuy,E2,256,2020,2,Guard,0,hunt");

        [Fact]
        public void RenamingATriggerRenamesItInKeptEntriesAndUndoPutsItBack()
        {
            using (MapDocument doc = WithHunt())
            {
                void AssertNamed(string name)
                {
                    Assert.Equal(new[] { name }, Kept(doc, "CELLTRIGGERS"));
                    Assert.Equal(new[] { "T04," + name }, Kept(doc, "TERRAIN"));
                    Assert.Equal(new[] { "GoodGuy,HQ,256,2000,0," + name }, Kept(doc, "STRUCTURES"));
                    Assert.Equal(new[] { "GoodGuy,MTNK,256,2010,0,Guard," + name }, Kept(doc, "UNITS"));
                    Assert.Equal(new[] { "GoodGuy,E2,256,2020,2,Guard,0," + name }, Kept(doc, "INFANTRY"));
                }
                AssertNamed("hunt");
                doc.EditTriggers(e => Assert.Null(e.TryRename(e.Triggers.Single(), "hnt2")));
                AssertNamed("hnt2");
                doc.Undo();
                AssertNamed("hunt");
                doc.Redo();
                AssertNamed("hnt2");
            }
        }

        [Fact]
        public void RemovingATriggerClearsItFromKeptEntries()
        {
            using (MapDocument doc = WithHunt())
            {
                doc.EditTriggers(e => e.Remove(e.Triggers.Single()));
                Assert.Empty(Kept(doc, "CELLTRIGGERS"));
                Assert.EndsWith(",None", Assert.Single(Kept(doc, "TERRAIN")));
                Assert.EndsWith(",None", Assert.Single(Kept(doc, "STRUCTURES")));
                doc.Undo();
                Assert.Equal(new[] { "hunt" }, Kept(doc, "CELLTRIGGERS"));
            }
        }

        [Fact]
        public void AKeptBaseEntryHoldsItsPlaceWhenAnEarlierOneGoes()
        {
            string[] SavedBase(MapDocument doc)
            {
                string path = TestPaths.Output(Path.Combine("td-kept-base", "saved.ini"));
                doc.Save(path);
                return File.ReadAllLines(path).SkipWhile(l => l != "[Base]").Skip(1).TakeWhile(l => !l.StartsWith("[")).Where(l => l.StartsWith("0")).OrderBy(l => l).ToArray();
            }
            string At(int x, int y) => ((y << 24) | (x << 8)).ToString();
            using (MapDocument doc = Open("kept-base", "[Terrain]", "[Overlay]", "[Structures]", "[Base]", "Count=4",
                "000=NUKE," + At(20, 20), "001=NUKE," + At(26, 20), "002=PROC," + At(26, 20), "003=NUKE," + At(32, 20)))
            {
                doc.EraseBuildingAt(new Point(20, 20));
                Assert.Equal(new[] { "000=NUKE," + At(26, 20), "001=PROC," + At(26, 20), "002=NUKE," + At(32, 20) }, SavedBase(doc));
                doc.Undo();
                Assert.Equal(new[] { "000=NUKE," + At(20, 20), "001=NUKE," + At(26, 20), "002=PROC," + At(26, 20), "003=NUKE," + At(32, 20) }, SavedBase(doc));
            }
        }

        [Fact]
        public void ATreeOffersTheTriggersItCanSetOff()
        {
            using (MapDocument doc = Open("tree-trigger", "[Overlay]", "[Triggers]", "burn=Attacked,Autocreate,0,BadGuy,None,0", "tick=Time,Autocreate,230,BadGuy,None,0", "[Terrain]", "2300=T18,burn"))
            {
                Terrain tree = doc.Map.Technos.OfType<Terrain>().Single().Occupier;
                ObjectPropertiesPresentation p = ObjectPropertiesPresenter.For(doc.Plugin, tree);
                Assert.True(p.TriggerEnabled);
                Assert.Equal("burn", p.Trigger);
                Assert.Equal(new[] { "None", "burn" }, p.Triggers);
                Assert.False(p.HouseEnabled || p.StrengthEnabled || p.DirectionVisible || p.MissionVisible || p.BuildingExtrasVisible);
                doc.EditObjectProperties(tree, () => tree.Trigger = "None");
                doc.Undo();
                Assert.Equal("burn", tree.Trigger);
            }
        }
    }
}
