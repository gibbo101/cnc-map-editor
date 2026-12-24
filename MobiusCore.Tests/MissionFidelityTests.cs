using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusCore.Tests
{
    /// <summary>A mission plays the same after a load and save: its scripts, limits and orders are written as the file had them.</summary>
    public class MissionFidelityTests
    {
        private static IGamePlugin Load(string name, out string[] errors, params string[] sections)
        {
            HashSet<string> own = sections.Where(l => l.StartsWith("[")).ToHashSet();
            List<string> lines = new List<string>();
            bool skipping = false;
            foreach (string line in File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scmm7ea.ini")))
            {
                if (line.StartsWith("[")) skipping = own.Contains(line);
                if (!skipping) lines.Add(line);
            }
            string path = TestPaths.Output("fidelity-" + name + ".ini");
            File.WriteAllLines(path, lines.Append("").Concat(sections));
            return EditorHost.Shared.Load(path, out errors);
        }

        private static string[] Saved(IGamePlugin plugin, string name, string section)
        {
            string path = TestPaths.Output("fidelity-" + name + "-saved.ini");
            plugin.Save(path, FileType.INI);
            return File.ReadAllLines(path).SkipWhile(l => l != "[" + section + "]").Skip(1).TakeWhile(l => !l.StartsWith("[")).Where(l => l != "").ToArray();
        }

        [Theory]
        [InlineData("yes", true)]
        [InlineData("no", false)]
        public void OnlyACoopMissionMayHaveAPlayerStartOutsideTheBounds(string coop, bool saves)
        {
            string name = "coop-starts-" + coop;
            IGamePlugin plugin = Load(name, out _, "[Basic]", "Name=Co-op", "Player=Multi1", "NewINIFormat=3", "IsCoopMode=" + coop,
                "[Map]", "Theater=TEMPERATE", "X=20", "Y=20", "Width=60", "Height=60",
                "[Waypoints]", "0=5160", "1=5170", "2=130");
            Assert.Equal(saves, string.IsNullOrEmpty(plugin.Validate(FileType.INI, false, false)));
            Assert.Equal(saves, plugin.Validate(FileType.None, false, true)?.Contains("outside the map bounds") == true);
            if (saves) Assert.Contains("2=130", Saved(plugin, name, "Waypoints"));
        }

        [Fact]
        public void OrdersAreReadWhateverTheirCase()
        {
            IGamePlugin plugin = Load("order-case", out string[] errors, "[UNITS]", "0=Spain,MCV,256,8040,0,guard,None", "[INFANTRY]", "0=Spain,C3,256,8050,0,AREA GUARD,0,None");
            Assert.EndsWith(",Guard,None", Saved(plugin, "order-case", "UNITS").Single());
            Assert.EndsWith(",Area Guard,0,None", Saved(plugin, "order-case", "INFANTRY").Single());
            Assert.DoesNotContain(errors, e => e.Contains("unknown orders"));
        }

        [Fact]
        public void AnObjectWithoutOrdersKeepsNone()
        {
            IGamePlugin plugin = Load("no-orders", out _, "[INFANTRY]", "0=Spain,C1,256,8050,0,None,0,None");
            Assert.EndsWith(",0,None,0,None", Saved(plugin, "no-orders", "INFANTRY").Single());
        }

        private static (ushort Type, byte Icon) TileIn(string path, IGamePlugin plugin, int cell)
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(path));
            bool modified = false;
            byte[] pack = INITools.DecompressLCWSection(ini["MapPack"], plugin.Map.Metrics, 3, new List<string>(), ref modified);
            return ((ushort)(pack[cell * 2] | pack[cell * 2 + 1] << 8), pack[plugin.Map.Metrics.Length * 2 + cell]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATileItsTemplateDoesNotHaveStaysInTheFile(bool pastTheEnd)
        {
            const int cell = 8050;
            string made = TestPaths.Output($"fidelity-tile-{pastTheEnd}.ini"), saved = TestPaths.Output($"fidelity-tile-{pastTheEnd}-saved.ini");
            IGamePlugin plugin = Load("tile-" + pastTheEnd, out _);
            TemplateType type = pastTheEnd ? plugin.Map.TemplateTypes.Single(t => t.Name == "bridge2")
                : plugin.Map.TemplateTypes.First(t => t.ExistsInTheater && t.IconMask != null && t.IconWidth > 1 && !t.IconMask[0, 0] && !t.Name.StartsWith("br"));
            byte icon = (byte)(pastTheEnd ? type.NumIcons : 0);
            plugin.Map.Templates[cell] = new Template { Type = type, Icon = icon };
            plugin.Save(made, FileType.INI);

            plugin = EditorHost.Shared.Load(made, out string[] errors);
            Assert.Null(plugin.Map.Templates[cell]);
            Assert.Contains(errors, e => e.Contains($"cell {cell} ") && e.Contains("kept"));
            Assert.Single(plugin.Map.HiddenAt(cell));
            plugin.Save(saved, FileType.INI);
            Assert.Equal((type.ID, icon), TileIn(saved, plugin, cell));

            TemplateType other = plugin.Map.TemplateTypes.First(t => t.ExistsInTheater && t.ID != type.ID && t.ID != 255 && (t.Flags & TemplateTypeFlag.Clear) == 0 && (t.Flags & TemplateTypeFlag.Group) == 0);
            plugin.Map.Templates[cell] = new Template { Type = other, Icon = 0 };
            plugin.Save(saved, FileType.INI);
            Assert.Equal((other.ID, (byte)0), TileIn(saved, plugin, cell));
        }

        [Fact]
        public void ATeamThatJumpsPastItsLastOrderStillEnds()
        {
            IGamePlugin plugin = Load("jump", out _, "[TeamTypes]", "gdi4=8,1,7,0,0,-1,-1,1,1TNK:1,4,3:0,3:1,5:2,6:4");
            Assert.EndsWith(",4,3:0,3:1,5:2,6:4", Saved(plugin, "jump", "TeamTypes").Single());
        }

        [Fact]
        public void OfSeveralTriggersWithOneNameTheFirstCounts()
        {
            IGamePlugin plugin = Load("repeated", out string[] errors, "[Trigs]",
                "Map1=0,1,0,0,13,-1,180,0,-1,0,28,-1,-1,1,0,-1,-1,-1", "Map1=0,1,0,0,13,-1,200,0,-1,0,28,-1,-1,2,0,-1,-1,-1");
            Assert.Equal(180, Assert.Single(plugin.Map.Triggers).Event1.Data);
            Assert.Contains(errors, e => e.Contains("[Trigs] has more than one 'Map1'"));
        }

        [Fact]
        public void ASecondActionTheMapSwitchedOffStaysOff()
        {
            const string off = "off1=1,1,0,0,13,-1,5,0,0,0,28,-1,-1,1,28,-1,-1,2", on = "on01=1,1,0,1,13,-1,5,0,0,0,28,-1,-1,1,28,-1,-1,2";
            IGamePlugin plugin = Load("action2", out _, "[Trigs]", off, on);
            string[] tokens = Saved(plugin, "action2", "Trigs").Select(l => l.Split(',')[3]).ToArray();
            Assert.Equal(new[] { "0", "1" }, tokens);
            Assert.Contains("switched off", plugin.TriggerSummary(plugin.Map.Triggers[0], false, false));
            Assert.DoesNotContain("switched off", plugin.TriggerSummary(plugin.Map.Triggers[1], false, false));
        }

        [Fact]
        public void ASecondActionAddedInTheEditorRuns()
        {
            IGamePlugin plugin = Load("action2-added", out _, "[Trigs]", "one1=1,1,0,0,13,-1,5,0,0,0,28,-1,-1,1,0,-1,-1,0");
            TriggerEditor editor = TriggerEditor.Begin(plugin);
            editor.Triggers[0].Action2.ActionType = RA.ActionTypes.TACTION_SET_GLOBAL;
            editor.Triggers[0].Action2.Data = 2;
            editor.Commit();
            Assert.Equal("1", Saved(plugin, "action2-added", "Trigs").Single().Split(',')[3]);
        }

        [Fact]
        public void TriggersAndTeamsKeepTheirOrderThroughLoadEditAndSave()
        {
            string[] triggers = { "zulu=1,1,0,0,13,-1,5,0,0,0,7,1,-1,0,0,-1,-1,0", "alfa=1,1,0,0,13,-1,5,0,0,0,22,-1,0,0,0,-1,-1,0" };
            string[] teams = { "yy=1,0,7,0,0,-1,-1,1,E1:2,0", "bb=1,0,7,0,0,-1,-1,1,E1:1,0" };
            IGamePlugin plugin = Load("order", out _, new[] { "[Trigs]" }.Concat(triggers).Concat(new[] { "", "[TeamTypes]" }).Concat(teams).ToArray());
            Assert.Equal(new[] { "zulu", "alfa" }, plugin.Map.Triggers.Select(t => t.Name));
            Assert.Equal(new[] { "yy", "bb" }, plugin.Map.TeamTypes.Select(t => t.Name));
            Assert.Equal("bb", plugin.Map.Triggers[0].Action1.Team);
            TriggerEditor triggerEditor = TriggerEditor.Begin(plugin);
            triggerEditor.Add();
            triggerEditor.Commit();
            TeamTypeEditor teamEditor = TeamTypeEditor.Begin(plugin);
            teamEditor.Add();
            teamEditor.Commit();
            string[] saved = Saved(plugin, "order", "Trigs");
            Assert.Equal(new[] { "zulu", "alfa" }, saved.Take(2).Select(l => l.Split('=')[0]));
            Assert.Equal("1", saved[0].Split(',')[11]);
            Assert.Equal("0", saved[1].Split(',')[12]);
            Assert.Equal(new[] { "yy", "bb" }, Saved(plugin, "order", "TeamTypes").Take(2).Select(l => l.Split('=')[0]));
        }

        [Fact]
        public void AHouseGetsNoLimitTheMapDidNotSet()
        {
            IGamePlugin plugin = Load("caps", out _, "[Greece]", "Credits=10", "MaxUnit=40", "[Spain]", "Credits=10");
            string[] keys = { "TechLevel", "MaxBuilding", "MaxInfantry", "MaxVessel", "MaxUnit" };
            string[] KeysOf(string house) => Saved(plugin, "caps", house).Select(l => l.Split('=')[0]).Intersect(keys).ToArray();
            Assert.Equal(new[] { "MaxUnit" }, KeysOf("Greece"));
            Assert.Empty(KeysOf("Spain"));
            ((RA.House)plugin.Map.Houses.Single(h => h.Type.Name == "Spain")).MaxVessel = 5;
            Assert.Equal(new[] { "MaxVessel" }, KeysOf("Spain"));
        }

        [Fact]
        public void AGlobalPastTheLastIsReportedNotRenumbered()
        {
            IGamePlugin plugin = Load("globals", out string[] errors, "[Trigs]", "set1=1,1,0,0,13,-1,5,0,0,0,28,-1,-1,30,0,-1,-1,0", "get1=1,1,0,0,27,-1,30,0,0,0,1,-1,-1,1,0,-1,-1,0",
                "[TeamTypes]", "tm=1,0,7,0,0,-1,-1,1,E1:2,1,12:31");
            string[] saved = Saved(plugin, "globals", "Trigs");
            Assert.Equal("30", saved[0].Split(',')[13]);
            Assert.Equal("30", saved[1].Split(',')[6]);
            Assert.Equal(31, plugin.Map.TeamTypes.Single().Missions.Single().Argument);
            Assert.Equal(3, errors.Count(e => e.Contains("illegal global value")));
        }

        [Fact]
        public void ATriggerThatCannotFireFromItsObjectStaysAttached()
        {
            string[] triggers = { "time=1,1,0,0,13,-1,5,0,0,0,28,-1,-1,1,0,-1,-1,0", "hit1=1,1,0,0,6,-1,0,0,0,0,28,-1,-1,2,0,-1,-1,0" };
            IGamePlugin plugin = Load("links", out string[] errors, new[] { "[Trigs]" }.Concat(triggers).Concat(new[] {
                "[TeamTypes]", "tm=1,0,7,0,0,-1,0,1,E1:2,0",
                "[STRUCTURES]", "0=Spain,POWR,256,8020,0,time,1,0",
                "[UNITS]", "0=Spain,1TNK,256,8040,0,Guard,time", "1=Spain,1TNK,256,8042,0,Guard,hit1",
                "[INFANTRY]", "0=Spain,E1,256,8050,0,Guard,0,time",
                "[SHIPS]", "0=Spain,DD,256,8060,0,Guard,time" }).ToArray());
            Assert.Equal(5, errors.Count(e => e.Contains("'time'") && e.Contains("kept")));
            void AssertLinked()
            {
                Assert.Equal("time", plugin.Map.TeamTypes.Single().Trigger);
                Assert.Contains(",time,", Saved(plugin, "links", "STRUCTURES").Single());
                Assert.EndsWith(",time", Saved(plugin, "links", "UNITS")[0]);
                Assert.EndsWith(",time", Saved(plugin, "links", "INFANTRY").Single());
                Assert.EndsWith(",time", Saved(plugin, "links", "SHIPS").Single());
            }
            AssertLinked();
            // An edit elsewhere leaves those links alone, and only drops the one it makes useless.
            TriggerEditor editor = TriggerEditor.Begin(plugin);
            editor.Triggers.Single(t => t.Name == "hit1").Event1.EventType = RA.EventTypes.TEVENT_TIME;
            editor.Commit();
            AssertLinked();
            Assert.EndsWith(",None", Saved(plugin, "links", "UNITS")[1]);
        }

        [Fact]
        public void OrdersTheEditorWouldNotOfferAreKept()
        {
            IGamePlugin plugin = Load("orders", out string[] errors, "[UNITS]", "0=Spain,HARV,256,8040,0,Enter,None", "1=Spain,1TNK,256,8042,0,Bogus,None",
                "[INFANTRY]", "0=Spain,C2,256,8050,0,Move,0,None", "[SHIPS]", "0=Spain,DD,256,8060,0,Attack,None");
            Assert.Contains(",Enter,", Saved(plugin, "orders", "UNITS")[0]);
            Assert.Contains(",Guard,", Saved(plugin, "orders", "UNITS")[1]);
            Assert.Contains(",Move,", Saved(plugin, "orders", "INFANTRY").Single());
            Assert.Contains(",Attack,", Saved(plugin, "orders", "SHIPS").Single());
            Assert.Equal(3, errors.Count(e => e.Contains("unsupported orders") && e.Contains("kept")));
        }

        [Fact]
        public void AircraftAreKeptWhileTheEditorDoesNotShowThem()
        {
            Assert.True(MobiusEditor.Globals.DisableAirUnits);
            IGamePlugin plugin = Load("aircraft", out string[] errors, "[AIRCRAFT]", "000=USSR,MIG,256,8040,0,Guard", "001=Spain,HELI,200,8050,64,Hunt");
            Assert.Equal(new[] { "000=USSR,MIG,256,8040,0,Guard", "001=Spain,HELI,200,8050,64,Hunt" }, Saved(plugin, "aircraft", "AIRCRAFT"));
            Assert.Contains(errors, e => e.Contains("Aircraft") && e.Contains("kept"));
            Assert.All(plugin.Map.UnknownEntries, u => Assert.True(u.IsKnownContent));
            Assert.False(plugin.Dirty);
        }
    }
}
