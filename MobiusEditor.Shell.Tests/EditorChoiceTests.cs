using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>The choice of game and mods: from the command line, or kept between runs.</summary>
    public class EditorChoiceTests
    {
        [Fact]
        public void TheCommandLineMakesTheWholeChoiceOrNone()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            EditorChoice choice = EditorChoice.FromArguments(new[] { map, "--mod", "a", "--mod", "b", "--game-type", "td" }, out bool complete);
            Assert.True(complete);
            Assert.Equal((GameType.TiberianDawn, map), (choice.GameType, choice.MapPath));
            Assert.Equal(new[] { "a", "b" }, choice.Mods);
            choice = EditorChoice.FromArguments(new[] { map }, out complete);
            Assert.False(complete);
            Assert.Equal(map, choice.MapPath);
            Assert.Throws<ArgumentException>(() => EditorChoice.FromArguments(new[] { "--game-type", "RA2" }, out _));
        }

        [Fact]
        public void AKeptChoiceComesBackWithoutModsThatAreGone()
        {
            string file = TestPaths.Output("choice/settings.json");
            new EditorChoice { GameDir = TestPaths.GameDir, GameType = GameType.TiberianDawn, Mods = new List<string> { TestPaths.ModDir, TestPaths.Output("no-such-mod") } }.Save(file);
            EditorChoice kept = EditorChoice.Load(file);
            Assert.Equal((TestPaths.GameDir, GameType.TiberianDawn), (kept.GameDir, kept.GameType));
            Assert.Equal(new[] { TestPaths.ModDir }, kept.Mods);
            File.WriteAllText(file, "not json");
            Assert.Null(EditorChoice.Load(file));
            Assert.Null(EditorChoice.Load(file + ".missing"));
        }

        private static ModInfo Mod(string name, string version, params string[] buildings)
        {
            ModInfo mod = new ModInfo { Name = name, Version = version, Path = "/" + name, Source = "mods" };
            if (buildings.Length > 0)
            {
                mod.EditorManifestPath = TestPaths.Output("choice/" + name + ".json");
                Directory.CreateDirectory(Path.GetDirectoryName(mod.EditorManifestPath));
                File.WriteAllText(mod.EditorManifestPath, "{\"format\":1,\"game_type\":\"RA\",\"buildings\":[" + string.Join(",", buildings.Select((b, i) => "{\"id\":" + (90 + i) + ",\"name\":\"" + b + "\",\"width\":1,\"height\":1,\"owner\":\"Neutral\",\"display_name\":\"Thing\"}")) + "]}");
            }
            return mod;
        }

        [Fact]
        public void TheNewestOfModsWithTheSameTypesIsSuggestedAndNoneOfTheOthers()
        {
            List<ModInfo> mods = EditorChoice.Ordered(new[] { Mod("Art pack", "1.0"), Mod("Factions", "6.9", "ZZONE", "ZZTWO"), Mod("Factions BETA", "6.12", "ZZTWO"), Mod("Other", "1.0", "ZZOTHER") });
            Assert.Equal("Art pack", mods.Last().Name);
            Assert.Equal(new[] { "/Factions BETA", "/Other" }, EditorChoice.Suggested(mods).OrderBy(p => p));
            Assert.Equal(("Factions", "Factions BETA"), EditorChoice.Clash(mods));
            Assert.Null(EditorChoice.Clash(mods.Where(m => m.Name != "Factions")));
        }

        [Fact]
        public void OfTwoModsOfTheSameVersionTheReleaseIsSuggestedNotItsBeta()
        {
            List<ModInfo> mods = EditorChoice.Ordered(new[] { Mod("Factions BETA", "6.53", "ZZONE"), Mod("Factions for Red Alert", "6.53", "ZZONE") });
            Assert.Equal(new[] { "/Factions for Red Alert" }, EditorChoice.Suggested(mods));
        }

        [Fact]
        public void TheSettingsHaveAPlaceBeforeAnyProgramMadeTheSettingsFolder()
        {
            if (OperatingSystem.IsWindows()) return;
            string before = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            string folder = Path.Combine(Path.GetTempPath(), "cncmap-" + Guid.NewGuid());
            try
            {
                Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", folder);
                Assert.Equal(Path.Combine(folder, "cncmap-editor", "settings.json"), EditorChoice.DefaultFile);
                Assert.False(Directory.Exists(folder));
            }
            finally { Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", before); }
        }
    }
}
