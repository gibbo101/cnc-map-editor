using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>
    /// Entries a map keeps but can't show stay in step with the edits around them: they follow
    /// their trigger's name and keep their place in the rebuild order, and undo puts them back.
    /// </summary>
    public class KeptEntryTests
    {
        private static MapDocument Open(string name, params string[] sections)
        {
            string[] own = sections.Where(l => l.StartsWith("[")).ToArray();
            List<string> lines = new List<string>();
            bool skipping = false;
            foreach (string line in File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini")))
            {
                if (line.StartsWith("[")) skipping = own.Contains(line);
                if (!skipping) lines.Add(line);
            }
            string path = TestPaths.Output(name + ".ini");
            File.WriteAllLines(path, lines.Append("").Concat(sections));
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.Open(path);
            return doc;
        }

        private static string[] Kept(MapDocument doc, string section) =>
            doc.Map.UnknownEntries.Where(u => u.Section == section).Select(u => u.Value).ToArray();

        private static MapDocument WithHunt() => Open("kept-trigger",
            "[Trigs]", "hunt=1,1,0,0,7,-1,0,0,-1,0,6,-1,-1,-255,0,-1,-1,-255",
            "[CellTriggers]", "8000=hunt",
            "[STRUCTURES]", "0=Spain,POWR,256,8020,0,None,1,0", "1=Spain,PROC,256,8020,0,hunt,1,0",
            "[UNITS]", "0=Spain,1TNK,256,8040,0,Guard,None", "1=Spain,2TNK,256,8040,0,Guard,hunt",
            "[INFANTRY]", "0=Spain,E1,256,8050,0,Guard,0,None", "1=Spain,E2,256,8050,0,Guard,0,hunt");

        [Fact]
        public void RenamingATriggerRenamesItInKeptEntriesAndUndoPutsItBack()
        {
            using (MapDocument doc = WithHunt())
            {
                Assert.Equal(new[] { "hunt" }, Kept(doc, "CellTriggers"));
                doc.EditTriggers(e => Assert.Null(e.TryRename(e.Triggers.Single(), "hnt2")));
                Assert.Equal(new[] { "hnt2" }, Kept(doc, "CellTriggers"));
                Assert.EndsWith(",hnt2,1,0", Assert.Single(Kept(doc, "STRUCTURES")));
                Assert.EndsWith(",hnt2", Assert.Single(Kept(doc, "UNITS")));
                Assert.EndsWith(",hnt2", Assert.Single(Kept(doc, "INFANTRY")));
                doc.Undo();
                Assert.Equal(new[] { "hunt" }, Kept(doc, "CellTriggers"));
                Assert.EndsWith(",hunt", Assert.Single(Kept(doc, "UNITS")));
                doc.Redo();
                Assert.Equal(new[] { "hnt2" }, Kept(doc, "CellTriggers"));
            }
        }

        [Fact]
        public void TheStatusLineNamesWhatACellKeepsUnseen()
        {
            using (MapDocument doc = WithHunt())
            {
                Point tank = new Point(8040 % 128, 8040 / 128), infantry = new Point(8050 % 128, 8050 / 128);
                Assert.EndsWith("not shown: 2TNK", doc.Describe(tank));
                Assert.EndsWith("not shown: E2", doc.Describe(infantry));
                Assert.DoesNotContain("not shown", doc.Describe(new Point(tank.X + 1, tank.Y)));
            }
        }

        [Fact]
        public void RemovingATriggerClearsItFromKeptEntries()
        {
            using (MapDocument doc = WithHunt())
            {
                doc.EditTriggers(e => e.Remove(e.Triggers.Single()));
                Assert.Empty(Kept(doc, "CellTriggers"));
                Assert.EndsWith(",None,1,0", Assert.Single(Kept(doc, "STRUCTURES")));
                Assert.EndsWith(",None", Assert.Single(Kept(doc, "UNITS")));
                doc.Undo();
                Assert.Equal(new[] { "hunt" }, Kept(doc, "CellTriggers"));
            }
        }

        [Fact]
        public void AKeptBaseEntryHoldsItsPlaceWhenAnEarlierOneGoes()
        {
            string[] SavedBase(MapDocument doc)
            {
                string path = TestPaths.Output("kept-base-saved.ini");
                doc.Save(path);
                return File.ReadAllLines(path).SkipWhile(l => l != "[Base]").Skip(1).TakeWhile(l => !l.StartsWith("[")).Where(l => l.StartsWith("0")).ToArray();
            }
            using (MapDocument doc = Open("kept-base", "[Base]", "Player=BadGuy", "Count=4", "000=POWR,8020", "001=POWR,8030", "002=APWR,8030", "003=POWR,8040"))
            {
                doc.EraseBuildingAt(new Point(8020 % 128, 8020 / 128));
                Assert.Equal(new[] { "000=POWR,8030", "001=APWR,8030", "002=POWR,8040" }, SavedBase(doc));
                doc.Undo();
                Assert.Equal(new[] { "000=POWR,8020", "001=POWR,8030", "002=APWR,8030", "003=POWR,8040" }, SavedBase(doc));
            }
        }

        [Fact]
        public void AValueNobodyListsIsShownByNumberAndLeftAlone()
        {
            using (MapDocument doc = WithHunt())
            {
                TriggerAction act = new TriggerAction { ActionType = RA.ActionTypes.TACTION_PREFERRED_TARGET, Data = 200 };
                TriggerArgPresentation p = TriggerArgPresenter.ForAction(doc.Plugin, act, Enumerable.Empty<Trigger>(), true);
                Assert.Equal(200, act.Data);
                Assert.Equal(200, p.Value);
                Assert.Contains((200L, "200"), p.Options);
                p = TriggerArgPresenter.ForTeamMission(doc.Plugin, RA.TeamMissionTypes.Attack, 200, true);
                Assert.Equal(200, p.Value);
                Assert.Contains((200L, "200"), p.Options);
            }
        }
    }
}
