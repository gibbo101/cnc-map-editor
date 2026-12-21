using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>A mod's DLL can add targets to a team's "Attack a Type" order; its manifest names them.</summary>
    public class ModQuarryTests
    {
        private static string QuarryMod()
        {
            string mod = TestPaths.Output(Path.Combine("fake-mods-quarry", "QuarryMod"));
            Directory.CreateDirectory(mod);
            File.WriteAllText(Path.Combine(mod, "ccmod.json"), "{ \"name\": \"QuarryMod\", \"game_type\": \"RA\", \"version_high\": 1, \"version_low\": 0 }");
            File.WriteAllText(Path.Combine(mod, "mapeditor.json"),
                "{ \"format\": 1, \"game_type\": \"RA\", \"quarries\": [ { \"id\": 12, \"name\": \"Civilians\" } ] }");
            return mod;
        }

        [Fact]
        public void AModsTargetIsOfferedForAttackOrdersAndPreferredTargets()
        {
            IGamePlugin plugin = new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { QuarryMod() }).New(null, out _);
            TeamMission attack = plugin.Map.TeamMissionTypes.Single(m => m.ID == 0);
            Assert.Contains((12, "Civilians"), attack.DropdownOptions);
            Assert.Equal(13, attack.DropdownOptions.Length);
            Assert.Contains((12L, "Civilians"), plugin.GetArgOptions(TriggerArgType.PreferredTarget));
            Assert.Equal(12, TeamMissionTypes.Attack.DropdownOptions.Length);
        }

        [Fact]
        public void ATargetWithTheGamesOwnNumberIsRefused()
        {
            List<string> warnings = new List<string>();
            ModManifest manifest = ModManifest.Parse(
                "{ \"format\": 1, \"game_type\": \"RA\", \"quarries\": [ { \"id\": 11, \"name\": \"Clash\" }, { \"id\": 12, \"name\": \"Civilians\" } ] }", "m", warnings);
            Assert.Equal(12, Assert.Single(manifest.Quarries).Id);
            Assert.Single(warnings);
        }
    }
}
