using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>Unknown ≠ delete holds for Tiberian Dawn maps too.</summary>
    public class LosslessLoadTdTests
    {
        private static string Fixture()
        {
            string src = TiberianDawnSessionTests.CommunityMap;
            string dir = TestPaths.Output("td-unknown");
            Directory.CreateDirectory(dir);
            string ini = Path.Combine(dir, "SCMC0EA.INI");
            File.Copy(Path.ChangeExtension(src, ".BIN"), Path.Combine(dir, "SCMC0EA.BIN"), true);
            System.Collections.Generic.List<string> lines = File.ReadAllLines(src).ToList();
            int structures = lines.FindIndex(l => l.Trim().Equals("[STRUCTURES]", System.StringComparison.OrdinalIgnoreCase));
            if (structures < 0) { lines.AddRange(new[] { "", "[STRUCTURES]" }); structures = lines.Count - 1; }
            lines.Insert(structures + 1, "0=GoodGuy,ZZUNKNOWN,256,1500,0,None");
            File.WriteAllLines(ini, lines);
            return ini;
        }

        [Fact]
        public void UnknownStructureSurvivesTdSave()
        {
            EditorSession session = EditorHost.SharedFor(GameType.TiberianDawn);
            IGamePlugin plugin = session.Load(Fixture(), out string[] errors);
            Assert.Contains(errors, e => e.Contains("ZZUNKNOWN"));
            Assert.Contains(plugin.Map.UnknownEntries, u => u.Section == "STRUCTURES" && u.Value.Contains("ZZUNKNOWN"));
            string outPath = TestPaths.Output(Path.Combine("td-unknown", "saved.ini"));
            plugin.Save(outPath, FileType.INI);
            string[] saved = File.ReadAllLines(outPath);
            int idx = System.Array.FindIndex(saved, l => l.Trim().Equals("[STRUCTURES]", System.StringComparison.OrdinalIgnoreCase));
            Assert.True(idx >= 0, "no [STRUCTURES] in saved map");
            Assert.Contains(saved.Skip(idx + 1).TakeWhile(l => !l.StartsWith("[")), l => l.EndsWith("=GoodGuy,ZZUNKNOWN,256,1500,0,None"));
        }

        /// <summary>The community map with the named sections replaced: "[NAME]" starts one, the lines after it fill it.</summary>
        private static string FixtureWith(string name, params string[] replacement)
        {
            string dir = TestPaths.Output("td-" + name);
            Directory.CreateDirectory(dir);
            System.Collections.Generic.HashSet<string> replaced = replacement.Where(l => l.StartsWith("[")).ToHashSet(System.StringComparer.OrdinalIgnoreCase);
            System.Collections.Generic.List<string> lines = new System.Collections.Generic.List<string>();
            bool keep = true;
            foreach (string line in File.ReadAllLines(TiberianDawnSessionTests.CommunityMap))
            {
                if (line.StartsWith("[")) keep = !replaced.Contains(line.Trim());
                if (keep) lines.Add(line);
            }
            string ini = Path.Combine(dir, "FIXTURE.INI");
            File.WriteAllLines(ini, lines.Append("").Concat(replacement));
            File.Copy(Path.ChangeExtension(TiberianDawnSessionTests.CommunityMap, ".BIN"), Path.Combine(dir, "FIXTURE.BIN"), true);
            return ini;
        }

        private static IGamePlugin Load(string fixture, out string[] errors, GameType game = GameType.TiberianDawn)
        {
            return EditorHost.SharedFor(game).Load(fixture, out errors);
        }

        private static string[] SavedSection(IGamePlugin plugin, string fixture, string section)
        {
            string outPath = Path.Combine(Path.GetDirectoryName(fixture), "saved.ini");
            File.Delete(outPath);
            Assert.True(plugin.Save(outPath, FileType.INI) > 0, plugin.Validate(FileType.INI, false, false));
            return File.ReadAllLines(outPath).SkipWhile(l => !l.Equals("[" + section + "]", System.StringComparison.OrdinalIgnoreCase))
                .Skip(1).TakeWhile(l => !l.StartsWith("[")).Where(l => l.Contains('=')).ToArray();
        }

        [Theory]
        [InlineData("building", "Structures", "0=GoodGuy,NUKE,256,2000,0,None", "1=GoodGuy,PROC,200,2065,0,None")]
        [InlineData("bib", "Structures", "0=GoodGuy,PYLE,256,2000,0,None", "1=GoodGuy,HQ,200,2128,0,None")]
        [InlineData("unit", "Units", "0=GoodGuy,MTNK,256,2000,0,Guard,None", "1=GoodGuy,JEEP,200,2000,64,Hunt,None")]
        [InlineData("infantry", "Infantry", "0=GoodGuy,E1,256,2000,2,Guard,0,None", "1=GoodGuy,E2,200,2000,2,Hunt,64,None")]
        public void AnObjectOverlappingAnotherSurvivesASave(string name, string section, string placed, string overlapping)
        {
            string fixture = FixtureWith(name, "[Terrain]", "[Overlay]", "[" + section + "]", placed, overlapping);
            IGamePlugin plugin = Load(fixture, out string[] errors);
            string[] saved = SavedSection(plugin, fixture, section);
            Assert.Equal(2, saved.Length);
            Assert.EndsWith(overlapping.Substring(1), saved[1]);
            Assert.Contains(errors, e => e.Contains("overlaps") && e.Contains("kept"));
            Assert.All(plugin.Map.UnknownEntries, u => Assert.True(u.IsKnownContent));
            Assert.False(plugin.Dirty);
        }

        [Fact]
        public void InfantryInAVehiclesCellSurvivesASave()
        {
            string fixture = FixtureWith("infantry-in-unit", "[Terrain]", "[Overlay]", "[Infantry]", "0=GoodGuy,E1,256,2000,2,Guard,0,None", "1=GoodGuy,E2,256,2000,2,Hunt,0,None",
                "[Units]", "0=GoodGuy,MTNK,256,2000,0,Guard,None");
            IGamePlugin plugin = Load(fixture, out _);
            Assert.Equal(2, SavedSection(plugin, fixture, "Infantry").Length);
            Assert.Contains(SavedSection(plugin, fixture, "Units"), l => l.EndsWith("=GoodGuy,MTNK,256,2000,0,Guard,None"));
        }

        [Fact]
        public void ATreeOverlappingAnotherSurvivesASave()
        {
            string fixture = FixtureWith("tree", "[Overlay]", "[Terrain]", "2000=T18,None", "2065=T04,None");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Equal(new[] { "2000=T18,None", "2065=T04,None" }, SavedSection(plugin, fixture, "Terrain"));
            Assert.Contains(errors, e => e.Contains("'t04'") && e.Contains("kept"));
        }

        [Fact]
        public void OverlaysTheMapCannotShowSurviveASave()
        {
            string fixture = FixtureWith("overlay", "[Terrain]", "[Structures]", "0=GoodGuy,NUKE,256,2000,0,None", "[Overlay]", "2000=BRIK", "2010=SBAG", "2100=ZZWALL");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            string[] saved = SavedSection(plugin, fixture, "Overlay");
            foreach (string line in new[] { "2000=BRIK", "2010=SBAG", "2100=ZZWALL" }) Assert.Contains(line, saved);
            Assert.Contains(errors, e => e.Contains("brik") && e.Contains("kept"));
            Assert.Contains(errors, e => e.Contains("ZZWALL") && e.Contains("kept"));
            Assert.Equal("ZZWALL", Assert.Single(plugin.Map.UnknownEntries, u => !u.IsKnownContent).Value);
        }

        [Fact]
        public void AnOverlayPlacedOverAKeptOneReplacesIt()
        {
            string fixture = FixtureWith("overlay-replaced", "[Terrain]", "[Overlay]", "2100=ZZWALL");
            IGamePlugin plugin = Load(fixture, out _);
            plugin.Map.Overlay[2100] = new Overlay { Type = plugin.Map.OverlayTypes.First(o => o.Name == "sbag"), Icon = 0 };
            Assert.Equal("2100=SBAG", Assert.Single(SavedSection(plugin, fixture, "Overlay"), l => l.StartsWith("2100=")));
        }

        [Theory]
        [InlineData(GameType.TiberianDawn)]
        [InlineData(GameType.SoleSurvivor)]
        public void ACellTriggerWithoutACellEventSurvivesASave(GameType game)
        {
            // Cells count towards a semi-persistent trigger, so losing them changes when it fires.
            string fixture = FixtureWith("celltrigger-" + game, "[Triggers]", "hunt=Destroyed,All to Hunt,0,None,None,1", "[CellTriggers]", "2000=hunt");
            IGamePlugin plugin = Load(fixture, out string[] errors, game);
            Assert.Equal("2000=hunt", Assert.Single(SavedSection(plugin, fixture, "CellTriggers")));
            Assert.Contains(errors, e => e.Contains("'hunt'") && e.Contains("kept"));
        }

        [Fact]
        public void RebuildEntriesTheMapCannotShowKeepTheirPlace()
        {
            string fixture = FixtureWith("base", "[Terrain]", "[Overlay]", "[Base]", "Count=4", "000=SILO,335550464", "001=PROC,335550208", "002=ZZTYPE,335548416", "003=NUKE,335546368");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            string[] saved = SavedSection(plugin, fixture, "Base");
            foreach (string line in new[] { "Count=4", "000=SILO,335550464", "001=PROC,335550208", "002=ZZTYPE,335548416", "003=NUKE,335546368" }) Assert.Contains(line, saved);
            Assert.Contains(errors, e => e.Contains("'proc'") && e.Contains("kept"));
        }

        [Theory]
        [InlineData("Attack Base:99,Loop:99")]
        [InlineData("Move:-14,Unload:-65")]
        [InlineData("Move:28,Move:3000")]
        [InlineData("Guard:-1,Move to Cell:9000")]
        public void UnusualTeamOrderArgumentsSurviveASave(string orders)
        {
            string fixture = FixtureWith("orders", "[TeamTypes]", "zz=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:2,2," + orders + ",0,0");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Equal("zz=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:2,2," + orders + ",0,0", Assert.Single(SavedSection(plugin, fixture, "TeamTypes")));
            Assert.Contains(errors, e => e.Contains("'zz'") && e.Contains("kept"));
            Assert.NotNull(plugin.AssessMapItems().ToArray());
            Assert.NotNull(plugin.Map.GetTeamTypeRoute(plugin.Map.TeamTypes.Single().Missions, out _));
        }

        [Fact]
        public void ANegativeLoopOrderSurvivesASaveAndHasARoute()
        {
            string fixture = FixtureWith("negative-loop", "[TeamTypes]", "zz=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:2,2,Move:0,Loop:-3,0,0");
            IGamePlugin plugin = Load(fixture, out _);
            Assert.Contains(",Move:0,Loop:-3,", Assert.Single(SavedSection(plugin, fixture, "TeamTypes")));
            Assert.NotEmpty(plugin.Map.GetTeamTypeRoute(plugin.Map.TeamTypes.Single().Missions, out _));
        }

        [Fact]
        public void AnOrderArgumentThatIsNoNumberBecomesZeroAsInTheGame()
        {
            string fixture = FixtureWith("bad-order", "[TeamTypes]", "zz=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:2,1,Move:x,0,0");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Contains(",Move:0,", Assert.Single(SavedSection(plugin, fixture, "TeamTypes")));
            Assert.Contains(errors, e => e.Contains("non-numeric"));
        }

        [Theory]
        [InlineData("Structures", "=GoodGuy,AFLD,256,2000,0,tick")]
        [InlineData("Units", "=GoodGuy,LTNK,256,2000,0,Guard,tick")]
        [InlineData("Infantry", "=GoodGuy,E1,256,2000,2,Guard,0,tick")]
        [InlineData("Terrain", "2000=T18,tick")]
        public void ATriggerItsObjectCannotSetOffStaysAttached(string section, string line)
        {
            // The game's AI never sells a building that has a trigger, whatever the trigger waits for.
            string fixture = FixtureWith("trigger-" + section, new[] { "[Terrain]", "[Overlay]" }.Where(s => s != "[" + section + "]")
                .Concat(new[] { "[Triggers]", "tick=Time,Autocreate,230,BadGuy,None,0", "[" + section + "]", line.StartsWith("=") ? "0" + line.Replace("tick", "TICK") : line }).ToArray());
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.EndsWith(line, Assert.Single(SavedSection(plugin, fixture, section)));
            Assert.Contains(errors, e => e.Contains("tick", System.StringComparison.OrdinalIgnoreCase) && e.Contains("kept"));
        }

        [Fact]
        public void ATriggerTheMapDoesNotHaveIsStillCleared()
        {
            string fixture = FixtureWith("missing-trigger", "[Terrain]", "[Overlay]", "[Triggers]", "[Structures]", "0=GoodGuy,AFLD,256,2000,0,gone");
            Assert.EndsWith("=GoodGuy,AFLD,256,2000,0,None", Assert.Single(SavedSection(Load(fixture, out _), fixture, "Structures")));
        }

        [Theory]
        [InlineData(GameType.TiberianDawn)]
        [InlineData(GameType.SoleSurvivor)]
        public void TriggersAndTeamTypesKeepTheirFileOrder(GameType game)
        {
            // The game runs triggers and picks teams in file order.
            string[] triggers = { "zed=Time,Autocreate,20,BadGuy,None,0", "Abe=Time,Autocreate,10,BadGuy,None,0", "mid=Time,Autocreate,10,BadGuy,None,0" };
            string[] teams = { "zz=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:2,1,Move:0,0,0", "Aa=GoodGuy,0,0,0,0,0,7,0,0,0,1,E1:1,1,Move:0,0,0", "mm=BadGuy,0,0,0,0,0,7,0,0,0,1,E1:3,1,Move:0,0,0" };
            string fixture = FixtureWith("order-" + game, new[] { "[Triggers]" }.Concat(triggers).Append("[TeamTypes]").Concat(teams).ToArray());
            IGamePlugin plugin = Load(fixture, out _, game);
            Assert.Equal(new[] { "zed", "Abe", "mid" }, plugin.Map.Triggers.Select(t => t.Name));
            Assert.Equal(new[] { "zz", "Aa", "mm" }, plugin.Map.TeamTypes.Select(t => t.Name));
            Assert.Equal(triggers, SavedSection(plugin, fixture, "Triggers"));
            Assert.Equal(teams, SavedSection(plugin, fixture, "TeamTypes"));
        }

        [Fact]
        public void HiddenObjectsCountTowardsTheGamesLimits()
        {
            int limit = EditorHost.SharedFor(GameType.TiberianDawn).GameInfo.MaxUnits;
            string fixture = FixtureWith("limits", new[] { "[Terrain]", "[Overlay]", "[Units]" }
                .Concat(Enumerable.Range(0, limit + 1).Select(i => i + "=GoodGuy,LTNK,256,2000,0,Guard,None")).ToArray());
            Assert.Contains($"({limit + 1} > {limit})", Load(fixture, out _).Validate(FileType.INI, false, false));
        }

        [Fact]
        public void ATriggerNamingAnUnknownTeamIsReported()
        {
            string ini = FixtureWith("unknown-team", "[TeamTypes]", "[Triggers]", "gone=Time,Create Team,10,GoodGuy,nosuch,0");
            EditorHost.SharedFor(GameType.TiberianDawn).Load(ini, out string[] errors);
            Assert.Contains(errors, e => e.Contains("unknown teamtype 'nosuch'"));
        }

        [Fact]
        public void TdOrdersAreReadWhateverTheirCase()
        {
            string ini = FixtureWith("order-case", "[Infantry]", "0=GoodGuy,C3,256,2000,0,GUARD,0,None");
            IGamePlugin plugin = EditorHost.SharedFor(GameType.TiberianDawn).Load(ini, out _);
            Assert.Equal("Guard", plugin.Map.Technos.OfType<InfantryGroup>().Single().Occupier.Infantry.Single(i => i != null).Mission);
        }

        [Theory]
        [InlineData("Units", "=GoodGuy,JEEP,256,2000,0,Move,None")]
        [InlineData("Infantry", "=Neutral,C5,256,2000,2,Move,32,None")]
        [InlineData("Infantry", "=Neutral,C1,256,2000,2,Rescue,32,None")]
        [InlineData("Units", "=GoodGuy,MCV,256,2000,0,Rescue,None")]
        public void OrdersTheEditorWouldNotOfferAreKept(string section, string line)
        {
            string fixture = FixtureWith("kept-orders", new[] { "[Terrain]", "[Overlay]", "[Structures]", "[Units]", "[Infantry]" }.Where(s => s != "[" + section + "]")
                .Concat(new[] { "[" + section + "]", "0" + line }).ToArray());
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.EndsWith(line, Assert.Single(SavedSection(plugin, fixture, section)));
            Assert.Contains(errors, e => e.Contains("unsupported orders") && e.Contains("kept"));
        }

        [Fact]
        public void AircraftAreKeptWhileTheEditorDoesNotShowThem()
        {
            Assert.True(MobiusEditor.Globals.DisableAirUnits);
            string fixture = FixtureWith("aircraft", "[Aircraft]", "000=GoodGuy,ORCA,256,2000,0,Guard", "001=Neutral,TRAN,200,2010,64,Hunt");
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Equal(new[] { "000=GoodGuy,ORCA,256,2000,0,Guard", "001=Neutral,TRAN,200,2010,64,Hunt" }, SavedSection(plugin, fixture, "Aircraft"));
            Assert.Contains(errors, e => e.Contains("Aircraft") && e.Contains("kept"));
            Assert.All(plugin.Map.UnknownEntries, u => Assert.True(u.IsKnownContent));
            Assert.False(plugin.Dirty);
        }

        [Fact]
        public void ATilePastItsTemplatesEndStaysInTheFile()
        {
            // The game's 64x64 loader doesn't check the number's range, so a cliff's tile stays rock.
            const int cell = 2000;
            string fixture = FixtureWith("tile-past-end", "[Terrain]", "[Overlay]", "[Structures]", "[Units]", "[Infantry]");
            string bin = Path.ChangeExtension(fixture, ".BIN"), savedBin = Path.Combine(Path.GetDirectoryName(fixture), "saved.bin");
            TemplateType[] types = Load(fixture, out _).Map.TemplateTypes.ToArray();
            TemplateType cliff = types.First(t => t.ExistsInTheater && t.Name == "s36"), other = types.First(t => t.ExistsInTheater && t.Name == "s32");
            byte[] tiles = File.ReadAllBytes(bin);
            tiles[cell * 2] = (byte)cliff.ID;
            tiles[cell * 2 + 1] = 44;
            File.WriteAllBytes(bin, tiles);

            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Null(plugin.Map.Templates[cell]);
            Assert.Contains(errors, e => e.Contains($"cell {cell} ") && e.Contains("kept"));
            Assert.Single(plugin.Map.HiddenAt(cell));
            Assert.False(plugin.Dirty);
            SavedSection(plugin, fixture, "Map");
            Assert.Equal(new[] { (byte)cliff.ID, (byte)44 }, File.ReadAllBytes(savedBin).Skip(cell * 2).Take(2));

            plugin.Map.Templates[cell] = new Template { Type = other, Icon = 1 };
            SavedSection(plugin, fixture, "Map");
            Assert.Equal(new[] { (byte)other.ID, (byte)1 }, File.ReadAllBytes(savedBin).Skip(cell * 2).Take(2));
        }

        [Fact]
        public void AMapWithoutAircraftGetsNoAircraftSection()
        {
            string fixture = FixtureWith("no-aircraft", "[Aircraft]");
            IGamePlugin plugin = Load(fixture, out _);
            SavedSection(plugin, fixture, "Aircraft");
            Assert.DoesNotContain("[Aircraft]", File.ReadAllLines(Path.Combine(Path.GetDirectoryName(fixture), "saved.ini")));
        }

        [Theory]
        [InlineData("Create Team")]
        [InlineData("Reinforce.")]
        [InlineData("Dstry Teams")]
        public void ATriggerWithoutTheTeamItsActionNeedsStillSaves(string action)
        {
            // The game leaves such an action undone; one of EA's own missions has one.
            string trigger = "atk6=Time," + action + ",40,BadGuy,None,0";
            string fixture = FixtureWith("no-team", "[Triggers]", trigger);
            IGamePlugin plugin = Load(fixture, out string[] errors);
            Assert.Equal(trigger, Assert.Single(SavedSection(plugin, fixture, "Triggers")));
            Assert.Contains(errors, e => e.Contains("atk6") && e.Contains("There is no team set"));
        }

        [Fact]
        public void ASoleSurvivorMapOverTheGamesLimitsIsNotSaved()
        {
            int limit = EditorHost.SharedFor(GameType.SoleSurvivor).GameInfo.MaxTerrain;
            string fixture = FixtureWith("sole-limit", new[] { "[Overlay]", "[Structures]", "[Units]", "[Infantry]", "[Terrain]" }
                .Concat(Enumerable.Range(0, limit + 1).Select(i => (1000 + i) + "=T18,None")).ToArray());
            IGamePlugin plugin = Load(fixture, out _, GameType.SoleSurvivor);
            Assert.Contains($"({limit + 1} > {limit})", plugin.Validate(FileType.INI, false, false));
            Assert.Equal(0, plugin.Save(Path.Combine(Path.GetDirectoryName(fixture), "saved.ini"), FileType.INI));
        }
    }
}
