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

        [Theory]
        [InlineData("no", false)]
        [InlineData("0", false)]
        [InlineData("False", false)]
        [InlineData("yes", true)]
        [InlineData("1", true)]
        [InlineData("true", true)]
        public void AFlagWrittenByHandReadsAsTheGameReadsIt(string written, bool solo)
        {
            System.Collections.Generic.List<string> lines = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini")).Where(l => !l.StartsWith("SoloMission")).ToList();
            lines.Insert(lines.IndexOf("[Basic]") + 1, "SoloMission=" + written);
            string path = TestPaths.Output("solo-flag.ini");
            File.WriteAllLines(path, lines);
            Assert.Equal(solo, EditorHost.Shared.Load(path, out _).Map.BasicSection.SoloMission);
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

        /// <summary>Red Alert's DLL reads terrain from [MapPack] only; an older mod's own tile layer rides along untouched.</summary>
        [Fact]
        public void ATileLayerNoLongerReadStaysInTheMapWithoutChangingItsTerrain()
        {
            EditorSession session = new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { ModTheaterTests.TheaterMod() });
            IGamePlugin plugin = session.New("TDTemperate", out _);
            string path = TestPaths.Output("tftdtiles.ini"), outPath = TestPaths.Output("tftdtiles-saved.ini");
            plugin.Map.Waypoints[0].Cell = 5000;
            plugin.Map.Waypoints[1].Cell = 9000;
            plugin.Save(path, FileType.INI);
            byte[] tiles = Enumerable.Repeat((byte)0xFF, 128 * 128 * 3).ToArray();
            (tiles[2 * 6000], tiles[2 * 6000 + 1], tiles[2 * 128 * 128 + 6000]) = (401 & 0xFF, 401 >> 8, 4);
            INI layer = new INI();
            INITools.CompressLCWSection(layer.Sections.Add("TFTDTiles"), tiles);
            File.AppendAllText(path, "\r\n" + layer.ToString());

            IGamePlugin loaded = session.Load(path, out _);
            Assert.Null(loaded.Map.Templates[6000]);
            loaded.SetExtraIniText(loaded.GetExtraIniText(), out _, out _);
            loaded.Save(outPath, FileType.INI);
            Assert.NotEmpty(SectionLines(File.ReadAllLines(path), "TFTDTiles"));
            Assert.Equal(SectionLines(File.ReadAllLines(path), "TFTDTiles"), SectionLines(File.ReadAllLines(outPath), "TFTDTiles"));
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

        private static string[] SavedSection(string fixture, string section, out string[] errors)
        {
            IGamePlugin plugin = EditorHost.Shared.Load(fixture, out errors);
            string outPath = TestPaths.Output("saved-" + Path.GetFileName(fixture));
            plugin.Save(outPath, FileType.INI);
            return SectionLines(File.ReadAllLines(outPath), section);
        }

        [Fact]
        public void MovieNamesTheGameDoesNotShipSurviveASave()
        {
            string[] basic = SavedSection(FixtureWithSection("Basic", "Name=Movies", "NewINIFormat=3", "Intro=GDI1", "Brief=LANDING", "Win=CONSYARD",
                "Win2=ZZWIN(1)", "Win3=ZZWIN3", "Win4=ZZWIN4", "Lose=GAMEOVER", "Action=AAGUN", "Player=Greece"), "Basic", out _);
            foreach (string line in new[] { "Intro=GDI1", "Brief=LANDING", "Win=CONSYARD", "Win2=ZZWIN(1)", "Win3=ZZWIN3", "Win4=ZZWIN4", "Lose=GAMEOVER", "Action=AAGUN" })
                Assert.Contains(line, basic);
        }

        [Fact]
        public void HiddenObjectsCountTowardsTheGamesLimits()
        {
            int limit = EditorHost.Shared.GameInfo.MaxUnits;
            string fixture = FixtureWithSection("UNITS", Enumerable.Range(0, limit + 1).Select(i => i + "=Spain,1TNK,256,8000,0,Guard,None").ToArray());
            string result = EditorHost.Shared.Load(fixture, out _).Validate(MobiusEditor.Interface.FileType.INI, false, false);
            Assert.Contains($"({limit + 1} > {limit})", result);
        }

        [Fact]
        public void MovieRemarksAreShownButNeverSaved()
        {
            string fixture = FixtureWithSection("Basic", "Name=Movies", "NewINIFormat=3", "Intro=ENGLISH", "Brief=x", "Player=Greece");
            Assert.Equal("ENGLISH (Classic only)", ((MobiusEditor.RedAlert.BasicSection)EditorHost.Shared.Load(fixture, out _).Map.BasicSection).Intro);
            string[] basic = SavedSection(fixture, "Basic", out _);
            Assert.Contains("Intro=ENGLISH", basic);
            Assert.Contains("Brief=<none>", basic);
        }

        [Fact]
        public void AnAttackTargetTheGameDoesNotKnowSurvivesASave()
        {
            string[] teams = SavedSection(FixtureWithSection("TeamTypes", "zz=1,0,7,0,0,-1,-1,1,E1:2,2,0:99,0:3"), "TeamTypes", out string[] errors);
            Assert.EndsWith(",2,0:99,0:3", Assert.Single(teams, l => l.StartsWith("zz=")));
            Assert.Contains(errors, e => e.Contains("'zz'") && e.Contains("99"));
        }

        [Theory]
        [InlineData("STRUCTURES", "0=Spain,POWR,256,8000,0,None,1,0", "1=Spain,PROC,200,8129,0,None,0,1", "=Spain,PROC,200,8129,0,None,0,1")]
        [InlineData("UNITS", "0=Spain,1TNK,256,8000,0,Guard,None", "1=Spain,2TNK,200,8000,64,Hunt,None", "=Spain,2TNK,200,8000,64,Hunt,None")]
        [InlineData("INFANTRY", "0=Spain,E1,256,8000,2,Guard,0,None", "1=Spain,E2,200,8000,2,Hunt,64,None", "=Spain,E2,200,8000,2,Hunt,64,None")]
        public void AnObjectOverlappingAnotherSurvivesASave(string section, string placed, string overlapping, string kept)
        {
            string[] saved = SavedSection(FixtureWithSection(section, placed, overlapping), section, out string[] errors);
            Assert.Equal(2, saved.Length);
            Assert.EndsWith(kept, saved[1]);
            Assert.Contains(errors, e => e.Contains("overlaps") && e.Contains("kept"));
        }

        [Fact]
        public void ATreeOverlappingAUnitSurvivesASave()
        {
            string fixture = FixtureWithSection("TERRAIN", "8000=TC01,None");
            File.AppendAllLines(fixture, new[] { "", "[UNITS]", "0=Spain,1TNK,256,8128,0,Guard,None" });
            Assert.Contains(SavedSection(fixture, "TERRAIN", out string[] errors), l => l.StartsWith("8000=TC01"));
            Assert.Contains(errors, e => e.Contains("tc01") && e.Contains("kept"));
        }

        [Fact]
        public void AWallUnderABuildingSurvivesASave()
        {
            const int cell = 8000;
            string fixture = FixtureWithSection("STRUCTURES", "0=Spain,POWR,256," + cell + ",0,None,1,0");
            INI ini = new INI();
            ini.Parse(File.ReadAllText(fixture));
            CellMetrics metrics = new CellMetrics(128, 128);
            bool modified = false;
            byte[] overlay = INITools.DecompressLCWSection(ini["OverlayPack"], metrics, 1, new System.Collections.Generic.List<string>(), ref modified);
            const byte brickWall = 2;
            overlay[cell] = brickWall;
            ini.Sections.Remove("OverlayPack");
            INITools.CompressLCWSection(ini.Sections.Add("OverlayPack"), overlay);
            string path = TestPaths.Output("wall-under-building.ini");
            File.WriteAllText(path, ini.ToString());

            IGamePlugin plugin = EditorHost.Shared.Load(path, out _);
            string outPath = TestPaths.Output("wall-under-building-saved.ini");
            plugin.Save(outPath, FileType.INI);
            INI saved = new INI();
            saved.Parse(File.ReadAllText(outPath));
            Assert.Equal(brickWall, INITools.DecompressLCWSection(saved["OverlayPack"], metrics, 1, new System.Collections.Generic.List<string>(), ref modified)[cell]);
        }

        [Fact]
        public void ACellTriggerWithoutACellEventSurvivesASave()
        {
            // Cells count towards a semi-persistent trigger, so losing them changes when it fires.
            string fixture = FixtureWithSection("Trigs", "hunt=1,1,0,0,7,-1,0,0,-1,0,6,-1,-1,-255,0,-1,-1,-255");
            File.AppendAllLines(fixture, new[] { "", "[CellTriggers]", "8000=hunt" });
            Assert.Contains("8000=hunt", SavedSection(fixture, "CellTriggers", out string[] errors));
            Assert.Contains(errors, e => e.Contains("'hunt'") && e.Contains("kept"));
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
