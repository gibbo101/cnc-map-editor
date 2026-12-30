using System;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>A Tiberian Dawn map becomes a Red Alert one for a mod that has Tiberian Dawn's theatres and types.</summary>
    public class TiberianDawnImportTests
    {
        /// <summary>A community map, made temperate, with the given lines in place of the sections they name.</summary>
        internal static string Fixture(string name, params string[] replacement)
        {
            string source = TiberianDawnSessionTests.CommunityMap;
            string dir = TestPaths.Output("td-import-" + name);
            Directory.CreateDirectory(dir);
            var replaced = replacement.Where(l => l.StartsWith("[")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool keep = true;
            var lines = File.ReadAllLines(source).Where(l => { if (l.StartsWith("[")) keep = !replaced.Contains(l.Trim()); return keep; }).ToList();
            lines = lines.Select(l => l.StartsWith("Theater=", StringComparison.OrdinalIgnoreCase) ? "Theater=TEMPERATE" : l).ToList();
            string ini = Path.Combine(dir, "FIXTURE.INI");
            File.WriteAllLines(ini, lines.Append("").Concat(replacement));
            File.Copy(Path.ChangeExtension(source, ".BIN"), Path.Combine(dir, "FIXTURE.BIN"), true);
            return ini;
        }

        private static readonly string[] Objects =
        {
            "[TERRAIN]", "[OVERLAY]", "[SMUDGE]", "[Base]", "000=NUKE,805320960", "Count=1",
            "[STRUCTURES]", "000=GoodGuy,FACT,200,1300,0,None", "001=BadGuy,FACT,256,1306,0,None", "002=Multi1,HPAD,256,1700,0,None", "003=Neutral,V01,256,1712,0,None",
            "[UNITS]", "000=GoodGuy,MSAM,128,2084,64,Hunt,None", "001=BadGuy,MLRS,256,2087,0,Guard,None",
            "[INFANTRY]", "000=GoodGuy,E1,256,2212,3,Area Guard,128,None",
        };

        private static Building At(IGamePlugin plugin, int tdCell) => 
            plugin.Map.Buildings.OfType<Building>().Single(b => b.Location == new System.Drawing.Point(tdCell % 64 + 32, tdCell / 64 + 32)).Occupier;

        [Fact]
        public void GroundAndSettingsCarryOver()
        {
            Map td = EditorHost.SharedFor(GameType.TiberianDawn).Load(TiberianDawnSessionTests.CommunityMap, out _).Map;
            string tdTheater = td.Theater.Name;
            var ground = td.Templates.Where(t => t.Value != null && !t.Value.Type.Flags.HasFlag(TemplateTypeFlag.Clear)).Select(t => (t.Cell % 64 + 32, t.Cell / 64 + 32, "td" + t.Value.Type.Name, t.Value.Icon)).ToList();
            int tiberium = td.Overlay.Count(o => o.Value.Type.IsTiberiumOrGold);
            Map ra = TiberianDawnImport.Convert(EditorHost.Shared, TiberianDawnSessionTests.CommunityMap, false, out _).Map;
            Assert.Equal(tdTheater, ra.Theater.Name, ignoreCase: true);
            Assert.True(ra.Theater.IsModTheater);
            Assert.Equal(new System.Drawing.Rectangle(td.Bounds.X + 32, td.Bounds.Y + 32, td.Bounds.Width, td.Bounds.Height), ra.Bounds);
            Assert.Equal(td.BasicSection.Name, ra.BasicSection.Name);
            Assert.True(ground.Count > 100);
            Assert.Equal(ground, ra.Templates.Where(t => t.Value != null).Select(t => (t.Cell % 128, t.Cell / 128, t.Value.Type.Name, t.Value.Icon)));
            Assert.True(tiberium > 10);
            Assert.Equal(tiberium, ra.Overlay.Count(o => o.Value.Type.Name == "tib01"));
            Assert.Equal(td.Waypoints.Count(w => w.Cell.HasValue), ra.Waypoints.Count(w => w.Cell.HasValue));
        }

        [Fact]
        public void ObjectsBecomeTheModsTypesForTheirSide()
        {
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, Fixture("objects", Objects), true, out string[] notes);
            Assert.Equal("tdgfact", At(plugin, 1300).Type.Name);
            Assert.Equal(200, At(plugin, 1300).Strength);
            Assert.Equal("tdnfact", At(plugin, 1306).Type.Name);
            Assert.Equal("tdnhpad", At(plugin, 1700).Type.Name);
            Assert.Equal("v01", At(plugin, 1712).Type.Name);
            Unit[] units = plugin.Map.Technos.OfType<Unit>().Select(u => u.Occupier).OrderBy(u => u.Type.Name).ToArray();
            Assert.Equal(new[] { "tdmlrs", "tdmsam" }, units.Select(u => u.Type.Name));
            Assert.Equal(("GoodGuy", 128, 64, "Hunt"), (units[0].House.Name, units[0].Strength, units[0].Direction.ID, units[0].Mission));
            Infantry man = plugin.Map.Technos.OfType<InfantryGroup>().Single().Occupier.Infantry[3];
            Assert.Equal(("tde1", "Area Guard"), (man.Type.Name, man.Mission));
            Assert.DoesNotContain(notes, n => n.StartsWith("Left out"));
        }

        [Fact]
        public void ABuildingOnlyInTheRebuildListBelongsToTheHouseThatRebuilds()
        {
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, Fixture("base", Objects), false, out string[] notes);
            Building planned = plugin.Map.Buildings.OfType<Building>().Select(b => b.Occupier).Single(b => !b.IsPrebuilt);
            Assert.Equal(("tdnuke", "BadGuy", 0), (planned.Type.Name, planned.House.Name, planned.BasePriority));
        }

        [Theory]
        [InlineData("FACT", "tdnfact", 2)]
        [InlineData("EYE", "tdeye", 2)]
        [InlineData("TMPL", "tdtmpl", 3)]
        public void WhereABaseIsTooTightTheBuildingsAMissionTurnsOnKeepTheirPlace(string type, string converted, int height)
        {
            // The plant's free corner holds the other building's apron, and here the plant fills it.
            System.Drawing.Point plant = new System.Drawing.Point(30, 20), other = new System.Drawing.Point(31, 20 - height);
            string source = Fixture("first-" + type, "[TERRAIN]", "[OVERLAY]", "[SMUDGE]", "[UNITS]", "[INFANTRY]", "[Base]", "Count=0",
                "[STRUCTURES]", $"000=BadGuy,NUKE,256,{plant.Y * 64 + plant.X},0,None", $"001=BadGuy,{type},256,{other.Y * 64 + other.X},0,None");
            System.Drawing.Rectangle area = EditorHost.SharedFor(GameType.TiberianDawn).Load(source, out _).Map.Bounds;
            Map map = TiberianDawnImport.Convert(EditorHost.Shared, source, false, out _, area.Location).Map;
            Assert.Equal(other, map.Buildings.OfType<Building>().Single(b => b.Occupier.Type.Name == converted).Location);
        }

        [Fact]
        public void ABuildingPackedTooTightForTheModsCellsMovesToFreeGroundBesideIt()
        {
            // The yard's apron runs under the plant's top right corner, which only Tiberian Dawn leaves free; the yard keeps its place, so the plant moves.
            string map = Fixture("packed", "[OVERLAY]", "[SMUDGE]", "[Base]", "[UNITS]", "[INFANTRY]", "[TERRAIN]",
                "[STRUCTURES]", "000=BadGuy,NUK2,256,2893,0,None", "001=BadGuy,FACT,256,2766,0,None");
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, map, false, out string[] notes);
            Assert.Equal("tdnfact", At(plugin, 2766).Type.Name);
            System.Drawing.Point plant = plugin.Map.Buildings.OfType<Building>().Single(b => b.Occupier.Type.Name == "tdnuk2").Location;
            Assert.Equal(new System.Drawing.Point(12 + 32, 45 + 32), plant);
            Assert.Contains(notes, n => n.Contains("nuk2 from 45,77 to 44,77"));
            Assert.DoesNotContain(notes, n => n.StartsWith("Left out"));
        }

        [Fact]
        public void WhatIsLeftBehindIsNamed()
        {
            string map = Fixture("notes", "[STRUCTURES]", "000=GoodGuy,NUKE,256,1300,0,None", "001=GoodGuy,NUKE,256,1301,0,None",
                "[Triggers]", "win1=All Destr.,Win,0,BadGuy,None,0", "[TeamTypes]", "[OVERLAY]", "1310=WCRATE");
            TiberianDawnImport.Convert(EditorHost.Shared, map, false, out string[] notes);
            Assert.Contains(notes, n => n.Contains("Converted 1 trigger(s) and 0 team(s)"));
            Assert.Contains(notes, n => n.Contains("wcrate", StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void TheConvertedMapSavesAndLoadsAgainWhole()
        {
            IGamePlugin plugin = TiberianDawnImport.Convert(EditorHost.Shared, Fixture("saved", "[SMUDGE]", "[TeamTypes]", "nod1=BadGuy,0,0,0,0,0,7,0,0,0,1,E1:2,1,Attack Units:20,0,0",
                "[Triggers]", "wave=Player Enters,Create Team,0,GoodGuy,nod1,2", "[CellTriggers]", "1310=wave"), false, out _);
            Assert.Equal("TDTemperate", plugin.Map.Theater.Name);
            int templates = plugin.Map.Templates.Count(), trees = plugin.Map.Technos.OfType<Terrain>().Count(), buildings = plugin.Map.Buildings.OfType<Building>().Count();
            string path = TestPaths.Output("td-import.mpr");
            Assert.True(plugin.Save(path, FileType.INI) > 0);
            Map again = EditorHost.Shared.Load(path, out string[] errors).Map;
            Assert.Empty(errors);
            Assert.Equal((templates, trees, buildings), (again.Templates.Count(), again.Technos.OfType<Terrain>().Count(), again.Buildings.OfType<Building>().Count()));
            Assert.Equal(("nod1", 2, "wave", "nod1", 1), (again.TeamTypes.Single().Name, (int)again.TeamTypes.Single().Classes.Single().Count, again.Triggers.Single().Name, again.Triggers.Single().Action1.Team, again.CellTriggers.Count()));
            // The lobby knows only the stock climates.
            Assert.Contains("\"Theater\":\"TEMPERATE\"", File.ReadAllText(Path.ChangeExtension(path, ".json")));
        }

        [Fact]
        public void WithoutAModThatHasTheTheatreItSaysWhatIsMissing()
        {
            EditorSession withMod = EditorHost.Shared;
            try
            {
                EditorSession plain = new EditorSession(TestPaths.GameDir, null);
                string message = Assert.Throws<InvalidOperationException>(() => TiberianDawnImport.Convert(plain, TiberianDawnSessionTests.CommunityMap, false, out _)).Message;
                Assert.Contains("No loaded mod adds Tiberian Dawn's", message);
                Assert.Equal("TDTemperate", TiberianDawnImport.TargetTheater(withMod, "Temperate").Name);
            }
            finally { EditorHost.Shared.New("Temperate", out _); }
        }
    }
}
