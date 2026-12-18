using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>
    /// A mod repaints a house as its DLL does: its manifest names the house's unit and building colours
    /// from the mod's CNCRATEAMCOLORS.XML, optionally only on maps whose file name has a prefix.
    /// </summary>
    public class ModHouseTests
    {
        private const string Manifest = @"{ ""format"": 1, ""game_type"": ""RA"", ""houses"": [
            { ""name"": ""BadGuy"", ""unit_color"": ""BAD_UNIT"", ""building_color"": ""BAD_STRUCTURE"" },
            { ""name"": ""USSR"", ""unit_color"": ""TF_USSR"", ""building_color"": ""TF_USSR"", ""file_prefix"": ""TF"" },
            { ""name"": ""Greece"", ""unit_color"": ""NO_SUCH_COLOR"" },
            { ""name"": ""England"", ""unit_color"": ""BAD_UNIT"", ""solo_only"": true } ] }";

        /// <summary>TF's own team colours, plus the three campaign ones copied from stock BAD.</summary>
        public static string HouseMod()
        {
            string mod = TestPaths.Output(Path.Combine("fake-mods-houses", "HouseMod"));
            string xmlDir = Path.Combine(mod, "Data", "XML");
            Directory.CreateDirectory(xmlDir);
            File.WriteAllText(Path.Combine(mod, "ccmod.json"), "{ \"name\": \"HouseMod\", \"game_type\": \"RA\", \"version_high\": 1, \"version_low\": 0 }");
            File.WriteAllText(Path.Combine(mod, "mapeditor.json"), Manifest);
            string colors = File.ReadAllText(Path.Combine(TestPaths.ModDir, "Data", "XML", "CNCRATEAMCOLORS.XML"));
            string bad = Regex.Match(colors, "<TeamColorTypeClass Name=\"BAD\".*?</TeamColorTypeClass>", RegexOptions.Singleline).Value;
            foreach (string name in new[] { "BAD_UNIT", "BAD_STRUCTURE", "TF_USSR" })
            {
                if (!colors.Contains("Name=\"" + name + "\""))
                    colors = colors.Replace("</CNCRATeamColors>", bad.Replace("Name=\"BAD\"", "Name=\"" + name + "\"") + "\n</CNCRATeamColors>");
            }
            File.WriteAllText(Path.Combine(xmlDir, "CNCRATEAMCOLORS.XML"), colors);
            return mod;
        }

        private static EditorSession Session() => new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { HouseMod() });

        private static HouseType House(IGamePlugin plugin, string name) => plugin.Map.HouseTypes.Single(h => h.Name == name);

        private static string SavedAs(IGamePlugin plugin, string fileName)
        {
            plugin.Map.Waypoints[0].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Left + 2, plugin.Map.Bounds.Top + 2), out int a) ? a : 0;
            plugin.Map.Waypoints[1].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Right - 2, plugin.Map.Bounds.Bottom - 2), out int b) ? b : 0;
            plugin.Map.Waypoints.First(w => w.Flags.HasFlag(WaypointFlag.Home)).Cell = plugin.Map.Waypoints[0].Cell;
            string path = TestPaths.Output(Path.Combine("mod-houses", fileName));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            plugin.Save(path, FileType.INI);
            return path;
        }

        [Fact]
        public void AHouseTakesTheModsUnitAndBuildingColours()
        {
            IGamePlugin plugin = Session().New(null, out _);
            Assert.Equal("BAD_UNIT", House(plugin, "BadGuy").UnitTeamColor);
            Assert.Equal("BAD_STRUCTURE", House(plugin, "BadGuy").BuildingTeamColor);
        }

        [Fact]
        public void APrefixedColourAppliesOnlyToMapsWhoseFileNameHasIt()
        {
            EditorSession session = Session();
            IGamePlugin plugin = session.New(null, out _);
            Assert.Equal("USSR", House(plugin, "USSR").UnitTeamColor);
            string campaign = SavedAs(plugin, "TFSOV01.INI");
            Assert.Equal("TF_USSR", House(plugin, "USSR").BuildingTeamColor);
            Assert.Equal("TF_USSR", House(session.Load(campaign, out _), "USSR").UnitTeamColor);
            File.Copy(campaign, TestPaths.Output(Path.Combine("mod-houses", "SOV01.INI")), true);
            Assert.Equal("USSR", House(session.Load(TestPaths.Output(Path.Combine("mod-houses", "SOV01.INI")), out _), "USSR").UnitTeamColor);
        }

        [Fact]
        public void AColourTheModDoesNotDefineLeavesTheHouseAsItWas()
        {
            IGamePlugin plugin = Session().New(null, out _);
            Assert.Equal("GREECE", House(plugin, "Greece").UnitTeamColor);
        }

        [Fact]
        public void ASessionWithoutTheModKeepsTheStockColours()
        {
            Session().New(null, out _);
            IGamePlugin vanilla = new EditorSession(TestPaths.GameDir, GameType.RedAlert, new string[0]).New(null, out _);
            Assert.Equal("BAD", House(vanilla, "BadGuy").UnitTeamColor);
            Assert.Equal("BAD", House(vanilla, "BadGuy").BuildingTeamColor);
        }

        [Fact]
        public void ObjectsOnTheMapUseTheRepaintedHouse()
        {
            EditorSession session = Session();
            IGamePlugin plugin = session.New(null, out _);
            System.Drawing.Point at = new System.Drawing.Point(plugin.Map.Bounds.Left + 10, plugin.Map.Bounds.Top + 10);
            plugin.Map.Technos.Add(at, new Unit { Type = plugin.Map.UnitTypes.First(u => u.IsGroundUnit), House = House(plugin, "BadGuy"), Strength = 256, Direction = plugin.Map.UnitDirectionTypes.First(), Mission = "Guard" });
            IGamePlugin reloaded = session.Load(SavedAs(plugin, "NOD01.INI"), out _);
            Unit unit = reloaded.Map.Technos.OfType<Unit>().Single().Occupier;
            Assert.Equal("BAD_UNIT", unit.House.UnitTeamColor);
        }

        [Fact]
        public void ASoloOnlyColourAppliesOnlyToSinglePlayerMaps()
        {
            EditorSession session = Session();
            IGamePlugin plugin = session.New(null, out _);
            Assert.False(plugin.Map.BasicSection.SoloMission);
            Assert.Equal("ENGLAND", House(plugin, "England").UnitTeamColor);
            plugin.Map.BasicSection.SoloMission = true;
            Assert.Equal("BAD_UNIT", House(plugin, "England").UnitTeamColor);
            string solo = SavedAs(plugin, "ENG01.INI");
            Assert.Equal("BAD_UNIT", House(session.Load(solo, out _), "England").UnitTeamColor);
            plugin.Map.BasicSection.SoloMission = false;
            Assert.Equal("ENGLAND", House(plugin, "England").UnitTeamColor);
        }
    }
}
