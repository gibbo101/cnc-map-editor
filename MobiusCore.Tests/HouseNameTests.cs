using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusCore.Tests
{
    /// <summary>
    /// A mod can name a house for authors: the editor labels it "GDI (GoodGuy)" whatever the entry's colour
    /// scope, and maps keep the internal name.
    /// </summary>
    public class HouseNameTests
    {
        private static EditorSession Session(params string[] mods) => new EditorSession(TestPaths.GameDir, GameType.RedAlert, mods);

        private static HouseType House(IGamePlugin plugin, string name) => plugin.Map.HouseTypes.Single(h => h.Name == name);

        [Fact]
        public void ANamedHouseIsLabelledWithBothNamesOutsideItsColourScope()
        {
            IGamePlugin plugin = Session(NamingMod.Dir()).New(null, out _);
            Assert.False(plugin.Map.BasicSection.SoloMission);
            Assert.Equal("GDI (GoodGuy)", House(plugin, "GoodGuy").Label);
            Assert.Equal("Nod (BadGuy)", House(plugin, "BadGuy").Label);
            Assert.Equal("GDI (GoodGuy)", plugin.Map.Houses.Single(h => h.Type.Name == "GoodGuy").Type.Label);
            Assert.Equal("GOOD", House(plugin, "GoodGuy").UnitTeamColor);
            Assert.Equal("BAD", House(plugin, "BadGuy").UnitTeamColor);
        }

        [Fact]
        public void AHouseWithNoNameOfItsOwnKeepsThePlainOne()
        {
            IGamePlugin plugin = Session(NamingMod.Dir()).New(null, out _);
            Assert.Equal("Spain", House(plugin, "Spain").Label);
            Assert.Equal("USSR", House(plugin, "USSR").Label);
            Assert.Equal("Turkey", House(plugin, "Turkey").Label);
        }

        [Fact]
        public void TheFirstModToNameAHouseWinsAndNoNameLeaksToOtherSessions()
        {
            string other = NamingMod.Write("OtherNames", @"{ ""format"": 1, ""game_type"": ""RA"", ""houses"": [ { ""name"": ""GoodGuy"", ""display_name"": ""Heroes"" }, { ""name"": ""Spain"", ""display_name"": ""Iberia"" } ] }");
            IGamePlugin plugin = Session(NamingMod.Dir(), other).New(null, out _);
            Assert.Equal("GDI (GoodGuy)", House(plugin, "GoodGuy").Label);
            Assert.Equal("Iberia (Spain)", House(plugin, "Spain").Label);
            Assert.Equal("GoodGuy", House(Session().New(null, out _), "GoodGuy").Label);
        }

        [Fact]
        public void TriggerHouseArgumentsAndSummariesShowTheLabel()
        {
            IGamePlugin plugin = Session(NamingMod.Dir()).New(null, out _);
            List<(long Value, string Label)> options = plugin.GetArgOptions(TriggerArgType.HouseType);
            Assert.Contains((House(plugin, "GoodGuy").ID, "GDI (GoodGuy)"), options.Select(o => ((int)o.Value, o.Label)));
            Assert.Contains((House(plugin, "Spain").ID, "Spain"), options.Select(o => ((int)o.Value, o.Label)));
            Trigger trigger = new Trigger { Name = "t1", House = "BadGuy" };
            trigger.Event1.EventType = RA.EventTypes.TEVENT_ALL_DESTROYED;
            trigger.Event1.Data = House(plugin, "GoodGuy").ID;
            trigger.Action1.ActionType = RA.ActionTypes.TACTION_WIN;
            trigger.Action1.Data = House(plugin, "BadGuy").ID;
            string summary = plugin.TriggerSummary(trigger, false, false);
            Assert.StartsWith("Nod (BadGuy), ", summary);
            Assert.Contains("GDI (GoodGuy)", summary);
            Assert.Equal(2, summary.Split("Nod (BadGuy)").Length - 1);
            trigger.House = MobiusEditor.Model.House.None;
            Assert.StartsWith("None, ", plugin.TriggerSummary(trigger, false, false));
        }

        /// <summary>A mission using named houses everywhere a map writes one, and the obsolete Italy that loads as Ukraine.</summary>
        private static string Mission()
        {
            string path = TestPaths.Output("house-names-mission.ini");
            // A second section of the same name is discarded, so the map's own ones make way.
            string[] replaced = { "[Base]", "[GoodGuy]", "[Ukraine]" };
            string section = "";
            List<string> kept = File.ReadAllLines(Path.Combine(TestPaths.OfficialMapsDir, "scm111ea.ini"))
                .Where(l => !replaced.Contains(section = l.StartsWith("[") ? l.Trim() : section)).ToList();
            File.WriteAllLines(path, kept.Concat(new[] { "",
                "[UNITS]", "0=GoodGuy,2TNK,256,4501,0,Guard,None", "1=Italy,2TNK,256,4504,0,Guard,None", "",
                "[INFANTRY]", "0=BadGuy,E1,256,4502,0,Guard,0,None", "",
                "[STRUCTURES]", "0=GoodGuy,POWR,256,5000,0,None,1,1", "",
                "[Base]", "Player=BadGuy", "Count=1", "000=POWR,5010", "",
                "[TeamTypes]", "tm1=9,0,7,0,0,-1,-1,1,E1:2,0", "",
                "[Trigs]", "trg1=0,9,0,0,1,-1,8,0,-1,0,1,-1,-1,9,0,-1,-1,-1", "",
                "[GoodGuy]", "Credits=12", "Allies=GoodGuy,Spain", "",
                "[ITALY]", "Credits=34", "Allies=BadGuy" }));
            return path;
        }

        [Fact]
        public void NamesNeverReachTheSavedMap()
        {
            string Saved(EditorSession session, string name)
            {
                IGamePlugin plugin = session.Load(Mission(), out _);
                Assert.NotEmpty(plugin.Map.Triggers);
                Assert.NotEmpty(plugin.Map.TeamTypes);
                string path = TestPaths.Output(name);
                plugin.Save(path, FileType.INI);
                return File.ReadAllText(path);
            }
            string plain = Saved(Session(), "house-names-plain.ini");
            string named = Saved(Session(NamingMod.Dir()), "house-names-named.ini");
            Assert.Equal(plain, named);
            Assert.Contains("=GoodGuy,2TNK,", named);
            Assert.Contains("Player=BadGuy", named);
            Assert.Contains("Credits=12", named);
            Assert.Contains("Credits=34", named);
            Assert.DoesNotContain("[ITALY]", named);
            Assert.DoesNotContain("GDI", named);
        }

        [Fact]
        public void AnObjectOfAnObsoleteHouseBelongsToTheMapsOwnHouse()
        {
            IGamePlugin plugin = Session(NamingMod.Dir()).Load(Mission(), out _);
            Assert.Contains(plugin.Map.Technos.OfType<Unit>().Select(u => u.Occupier.House), h => ReferenceEquals(h, House(plugin, "Ukraine")));
        }
    }
}
