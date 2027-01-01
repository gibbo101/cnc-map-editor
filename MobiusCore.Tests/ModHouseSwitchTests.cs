using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>A mod's DLL can read a yes or no of its own from a house's section; its manifest names it and says what to call it.</summary>
    public class ModHouseSwitchTests
    {
        private const string Switch = @"{ ""key"": ""HarvestBoost"", ""label"": ""Harvests pay far more"", ""tip"": ""Only while the computer plays it."" }";

        private static string Manifest(params string[] switches) => @"{ ""format"": 1, ""game_type"": ""RA"", ""house_switches"": [" + string.Join(",", switches) + "] }";

        [Fact]
        public void AMapOffersTheSwitchesOfItsMods()
        {
            string second = NamingMod.Write("SecondSwitchMod", Manifest(@"{ ""key"": ""harvestboost"", ""label"": ""Too late"" }", @"{ ""key"": ""Other"", ""label"": ""Another"" }"));
            ICoopMap map = (ICoopMap)new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { NamingMod.WithSwitch(), second }).New(null, out _);
            Assert.Equal(new[] { ("HarvestBoost", "Harvests pay far more", "Only while the computer plays it."), ("Other", "Another", null) }, map.HouseSwitches.Select(s => (s.Key, s.Label, s.Tip)));
        }

        [Fact]
        public void AKeyTheGameOrTheEditorHasOrThatCantBeOneIsRefused()
        {
            List<string> warnings = new List<string>();
            ModManifest manifest = ModManifest.Parse(Manifest(Switch, @"{ ""key"": ""credits"", ""label"": ""Rich"" }", @"{ ""key"": ""Side"", ""label"": ""Side"" }", @"{ ""key"": ""A=B"", ""label"": ""Odd"" }", @"{ ""key"": ""Fine"", ""label"": "" "" }"), "m", warnings);
            Assert.Equal("HarvestBoost", Assert.Single(manifest.HouseSwitches).Key);
            Assert.Equal(4, warnings.Count);
        }
    }
}
