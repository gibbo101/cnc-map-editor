using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>
    /// Unknown ≠ delete. Entities the active profile does not know (a mod's objects opened without
    /// the mod, a newer game's types) must survive load and save untouched and be reported, never
    /// silently dropped.
    /// </summary>
    public class LosslessLoadTests
    {
        private static string FixtureWithUnknownStructure()
        {
            string[] lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini"));
            string path = TestPaths.Output("unknown-structure.ini");
            File.WriteAllLines(path, lines.Append("").Append("[STRUCTURES]").Append("0=Spain,ZZUNKNOWN,256,4500,0,None,1,1"));
            return path;
        }

        private static string FixtureWithUnknownObjects()
        {
            // The fixture map already has a [TERRAIN] section (a duplicate would be discarded), so inject into it.
            System.Collections.Generic.List<string> lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini")).ToList();
            int terrain = lines.IndexOf("[TERRAIN]");
            Assert.True(terrain >= 0, "fixture has no [TERRAIN] section");
            lines.Insert(terrain + 1, "4503=ZZTREE");
            lines.AddRange(new[] { "", "[UNITS]", "0=Spain,ZZUNIT,256,4501,0,Guard,None", "", "[INFANTRY]", "0=Spain,ZZINF,256,4502,0,Guard,0,None" });
            string path = TestPaths.Output("unknown-objects.ini");
            File.WriteAllLines(path, lines);
            return path;
        }

        [Theory]
        [InlineData("UNITS", "ZZUNIT", "=Spain,ZZUNIT,256,4501,0,Guard,None")]
        [InlineData("INFANTRY", "ZZINF", "=Spain,ZZINF,256,4502,0,Guard,0,None")]
        [InlineData("TERRAIN", "ZZTREE", "4503=ZZTREE")]
        public void UnknownObjectsOfEveryKindSurvive(string section, string typeName, string savedLineSuffix)
        {
            EditorSession session = EditorHost.Shared;
            IGamePlugin plugin = session.Load(FixtureWithUnknownObjects(), out string[] errors);
            Assert.Contains(errors, e => e.Contains(typeName));
            Assert.Contains(plugin.Map.UnknownEntries, u => u.Section == section && u.Value.Contains(typeName));
            string outPath = TestPaths.Output("unknown-objects-saved.ini");
            plugin.Save(outPath, FileType.INI);
            string[] saved = File.ReadAllLines(outPath);
            int idx = System.Array.IndexOf(saved, "[" + section + "]");
            Assert.True(idx >= 0, "no [" + section + "] in saved map");
            Assert.Contains(saved.Skip(idx + 1).TakeWhile(l => !l.StartsWith("[")), l => l.EndsWith(savedLineSuffix));
        }

        [Fact]
        public void UnknownOverlayIdsSurviveSaveAndAreReported()
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini")));
            CellMetrics metrics = new CellMetrics(128, 128);
            bool modified = false;
            byte[] overlay = INITools.DecompressLCWSection(ini["OverlayPack"], metrics, 1, new System.Collections.Generic.List<string>(), ref modified);
            const int cell = 60 * 128 + 60;
            overlay[cell] = 100;
            ini.Sections.Remove("OverlayPack");
            INITools.CompressLCWSection(ini.Sections.Add("OverlayPack"), overlay);
            string path = TestPaths.Output("unknown-overlay.ini");
            File.WriteAllText(path, ini.ToString());

            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            Assert.Contains(plugin.Map.UnknownEntries, u => u.Section == "OverlayPack" && u.Key == cell.ToString() && u.Value == "100");
            string outPath = TestPaths.Output("unknown-overlay-saved.ini");
            plugin.Save(outPath, FileType.INI);
            INI saved = new INI();
            saved.Parse(File.ReadAllText(outPath));
            byte[] savedOverlay = INITools.DecompressLCWSection(saved["OverlayPack"], metrics, 1, new System.Collections.Generic.List<string>(), ref modified);
            Assert.Equal(100, savedOverlay[cell]);
        }

        [Fact]
        public void AnUnknownSectionSurvivesASaveVerbatim()
        {
            // TF's TS maps link tunnel mouths as "n=enter cell,exit cell,steps".
            string[] lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini"));
            string path = TestPaths.Output("unknown-section.ini");
            File.WriteAllLines(path, lines.Concat(new[] { "", "[TFTubes]", "0=4500,4620,7", "1=4620,4500,7" }));
            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            string outPath = TestPaths.Output("unknown-section-saved.ini");
            plugin.Save(outPath, FileType.INI);
            string[] saved = File.ReadAllLines(outPath);
            int idx = System.Array.IndexOf(saved, "[TFTubes]");
            Assert.True(idx >= 0, "no [TFTubes] in saved map");
            Assert.Equal(new[] { "0=4500,4620,7", "1=4620,4500,7" }, saved.Skip(idx + 1).Take(2).ToArray());
        }

        [Fact]
        public void ATsMapsTunnelsSurviveASave()
        {
            string map = TestPaths.Oracle(Path.Combine("inputs", "ts-theatres", "CCDATA", "TFTS1014.INI"));
            string[] Tubes(string path)
            {
                string[] lines = File.ReadAllLines(path);
                int idx = System.Array.IndexOf(lines, "[TFTubes]");
                Assert.True(idx >= 0, "no [TFTubes] in " + path);
                return lines.Skip(idx + 1).TakeWhile(l => l.Length > 0 && !l.StartsWith("[")).ToArray();
            }
            IGamePlugin plugin = EditorHost.Shared.Load(map, out _);
            string outPath = TestPaths.Output("tfts1014-saved.ini");
            plugin.Save(outPath, FileType.INI);
            Assert.NotEmpty(Tubes(map));
            Assert.Equal(Tubes(map), Tubes(outPath));
        }

        private static string[] SectionLines(string[] lines, string section)
        {
            int idx = System.Array.IndexOf(lines, "[" + section + "]");
            Assert.True(idx >= 0, "no [" + section + "]");
            return lines.Skip(idx + 1).TakeWhile(l => !l.StartsWith("[")).Where(l => l.Length > 0).ToArray();
        }

        /// <summary>scmm7ea with <paramref name="section"/> replaced by, or added as, the given lines.</summary>
        private static string FixtureWithSection(string section, params string[] sectionLines)
        {
            System.Collections.Generic.List<string> lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini")).ToList();
            int start = lines.IndexOf("[" + section + "]");
            if (start >= 0)
            {
                int end = lines.FindIndex(start + 1, l => l.StartsWith("["));
                lines.RemoveRange(start, (end < 0 ? lines.Count : end) - start);
            }
            else
            {
                start = lines.Count;
            }
            lines.InsertRange(start, new[] { "[" + section + "]" }.Concat(sectionLines).Append(""));
            string path = TestPaths.Output(section.ToLowerInvariant() + "-fixture.ini");
            File.WriteAllLines(path, lines);
            return path;
        }

        [Fact]
        public void AHouseThatLeavesTechLevelOutSavesWithoutOne()
        {
            // The game gives such a house the scenario number, which the map cannot know; a fixed default would change it.
            string path = FixtureWithSection("Greece", "Credits=10");
            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            string outPath = TestPaths.Output("techlevel-fixture-saved.ini");
            plugin.Save(outPath, FileType.INI);
            string[] saved = File.ReadAllLines(outPath);
            Assert.DoesNotContain(SectionLines(saved, "Greece"), l => l.StartsWith("TechLevel="));
            Assert.Contains("TechLevel=15", SectionLines(saved, "USSR"));
        }

        private static string FixtureWithCarryOver(string value)
        {
            string[] lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini"))
                .Select(l => l.StartsWith("CarryOverMoney=") ? "CarryOverMoney=" + value : l).ToArray();
            string path = TestPaths.Output("carryover-fixture.ini");
            File.WriteAllLines(path, lines);
            return path;
        }

        [Theory]
        [InlineData("0.125", 12)]
        [InlineData("1", 100)]
        [InlineData("40%", 40)]
        public void CarryOverMoneyLoadsAsTheGameReadsItAndSavesAsWritten(string written, int percent)
        {
            // Red Alert reads the key as a fixed-point fraction: "1" is all of it, "0.25" a quarter.
            IGamePlugin plugin = EditorHost.Shared.Load(FixtureWithCarryOver(written), out _);
            Assert.Equal(percent, plugin.Map.BasicSection.CarryOverMoney);
            string outPath = TestPaths.Output("carryover-fixture-saved.ini");
            plugin.Save(outPath, FileType.INI);
            Assert.Contains("CarryOverMoney=" + written, SectionLines(File.ReadAllLines(outPath), "Basic"));
        }

        [Fact]
        public void AMapWithoutCarryOverMoneyCarriesNothingAndSavesWithoutIt()
        {
            string path = TestPaths.Output("carryover-absent-fixture.ini");
            File.WriteAllLines(path, File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini")).Where(l => !l.StartsWith("CarryOverMoney=")));
            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            Assert.Equal(0, plugin.Map.BasicSection.CarryOverMoney);
            string outPath = TestPaths.Output("carryover-absent-saved.ini");
            plugin.Save(outPath, FileType.INI);
            Assert.DoesNotContain(SectionLines(File.ReadAllLines(outPath), "Basic"), l => l.StartsWith("CarryOverMoney="));
        }

        [Fact]
        public void AChangedCarryOverMoneySavesAsAFraction()
        {
            IGamePlugin plugin = EditorHost.Shared.Load(FixtureWithCarryOver("0.125"), out _);
            plugin.Map.BasicSection.CarryOverMoney = 25;
            string outPath = TestPaths.Output("carryover-changed-saved.ini");
            plugin.Save(outPath, FileType.INI);
            Assert.Contains("CarryOverMoney=0.25", SectionLines(File.ReadAllLines(outPath), "Basic"));
        }

        [Fact]
        public void ABriefingWithAGapInItsLineNumbersLoadsWhole()
        {
            string path = FixtureWithSection("Briefing", "1=First part.@@", "3=Third part,", "4=and the end.");
            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            Assert.Equal("First part." + System.Environment.NewLine + System.Environment.NewLine + "Third part, and the end.",
                plugin.Map.BriefingSection.Briefing);
        }

        [Fact]
        public void ABaseEntryOverlappingABuildingSurvivesASaveInItsPlace()
        {
            // V01 sits on 9017 and V02 on 9531; the POWR entry shares V01's cell, so it cannot be placed on the map.
            string path = FixtureWithSection("Base", "Player=BadGuy", "Count=3", "000=V01,9017", "001=POWR,9017", "002=V02,9531");
            IGamePlugin plugin = EditorHost.Shared.Load(path, out string[] errors);
            Assert.Contains(errors, e => e.Contains("POWR"));
            string outPath = TestPaths.Output("base-fixture-saved.ini");
            plugin.Save(outPath, FileType.INI);
            Assert.Equal(new[] { "Player=BadGuy", "Count=3", "000=V01,9017", "001=POWR,9017", "002=V02,9531" },
                SectionLines(File.ReadAllLines(outPath), "Base"));
        }

        [Fact]
        public void UnknownStructureIsReportedNotDropped()
        {
            EditorSession session = EditorHost.Shared;
            IGamePlugin plugin = session.Load(FixtureWithUnknownStructure(), out string[] errors);
            Assert.Contains(errors, e => e.Contains("ZZUNKNOWN"));
            Assert.Contains(plugin.Map.UnknownEntries, u => u.Section == "STRUCTURES" && u.Value.Contains("ZZUNKNOWN"));
        }

        [Fact]
        public void UnknownStructureSurvivesSave()
        {
            EditorSession session = EditorHost.Shared;
            IGamePlugin plugin = session.Load(FixtureWithUnknownStructure(), out _);
            string outPath = TestPaths.Output("unknown-structure-saved.ini");
            plugin.Save(outPath, FileType.INI);
            string[] saved = File.ReadAllLines(outPath);
            int idx = System.Array.IndexOf(saved, "[STRUCTURES]");
            Assert.True(idx >= 0);
            Assert.Contains(saved.Skip(idx + 1).TakeWhile(l => !l.StartsWith("[")), l => l.EndsWith("=Spain,ZZUNKNOWN,256,4500,0,None,1,1"));
        }
    }
}
