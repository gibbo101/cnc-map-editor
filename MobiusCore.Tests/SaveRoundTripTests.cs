using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;
using Xunit.Abstractions;

namespace MobiusCore.Tests
{
    /// <summary>
    /// Loading and saving a map must produce exactly what the mono-hosted editor produces
    /// (oracle/saves, from oracle/regen.sh). Covers the INI writer, LCW/UUBlock packing and
    /// [MapPack]/[OverlayPack], on official maps and on a mod's maps with its own objects and overlay.
    /// </summary>
    [Trait("Category", "Oracle")]
    public class SaveRoundTripTests
    {
        private readonly ITestOutputHelper output;
        public SaveRoundTripTests(ITestOutputHelper output) { this.output = output; }

        public static IEnumerable<object[]> CustomMaps()
        {
            string dir = TestPaths.TfRaTheatreMaps;
            if (!Directory.Exists(dir)) yield break;
            foreach (string f in Directory.GetFiles(dir, "*.ini").OrderBy(f => f)) yield return new object[] { Path.GetFileName(f) };
        }

        public static IEnumerable<object[]> OfficialMaps()
        {
            string dir = TestPaths.Oracle("saves-official");
            if (!Directory.Exists(dir)) yield break;
            foreach (string f in Directory.GetFiles(dir, "*.ini").OrderBy(f => f)) yield return new object[] { Path.GetFileName(f) };
        }

        [Theory]
        [MemberData(nameof(OfficialMaps))]
        public void SavedOfficialMapIsByteIdenticalToTheMonoEditorsSave(string mapName)
        {
            RoundTrip(Path.Combine(TestPaths.OfficialMapsDir, mapName), TestPaths.Oracle(Path.Combine("saves-official", mapName)), mapName);
        }

        [Theory]
        [MemberData(nameof(CustomMaps))]
        public void SavedMapIsByteIdenticalToTheMonoEditorsSave(string mapName)
        {
            RoundTrip(Path.Combine(TestPaths.TfRaTheatreMaps, mapName), TestPaths.Oracle(Path.Combine("saves", mapName)), mapName);
        }

        /// <summary>Lines where this editor deliberately writes what the game reads instead of what the fork writes; a null line is left out.</summary>
        private static readonly Dictionary<string, (string Fork, string Ours)[]> ExpectedDifferences = new Dictionary<string, (string, string)[]>
        {
            ["scm01ea.ini"] = new[] { ("CarryOverMoney=25", "CarryOverMoney=0.25") },
            ["scm03ea.ini"] = new[] { ("CarryOverMoney=25", "CarryOverMoney=0.25") },
            ["scmd9ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scme7ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmf3ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmf9ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmg0ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmg2ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmg4ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmg5ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmg6ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
            ["scmh7ea.ini"] = new[] { ("CarryOverMoney=100", (string)null) },
        };

        private static byte[] WithExpectedDifferences(byte[] oracle, string mapName)
        {
            if (!ExpectedDifferences.TryGetValue(mapName, out var differences)) return oracle;
            string text = System.Text.Encoding.Latin1.GetString(oracle);
            foreach (var (fork, ours) in differences)
            {
                string[] parts = text.Split("\r\n" + fork + "\r\n");
                Assert.True(parts.Length == 2, $"{mapName}: expected difference '{fork}' no longer appears exactly once in the oracle");
                text = parts[0] + "\r\n" + (ours == null ? "" : ours + "\r\n") + parts[1];
            }
            return System.Text.Encoding.Latin1.GetBytes(text);
        }

        // The Mono editor drops overlays that lie under a structure; ours keeps them as the map had them.
        private static readonly HashSet<string> OverlaysUnderStructures = new HashSet<string>
        {
            "UGC_F1BE000000000002_0000000000000002_MAPDATA.MPR",
            "UGC_F1BE000000000012_0000000000000012_MAPDATA.MPR",
        };

        private static byte[] Overlay(INI ini)
        {
            bool modified = false;
            return INITools.DecompressLCWSection(ini["OverlayPack"], new CellMetrics(128, 128), 1, new List<string>(), ref modified);
        }

        private static INI ReadIni(string path)
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(path));
            return ini;
        }

        private static void AssertSameButForKeptOverlays(string mapPath, string oraclePath, string outPath)
        {
            INI input = ReadIni(mapPath), oracle = ReadIni(oraclePath), saved = ReadIni(outPath);
            byte[] had = Overlay(input), dropped = Overlay(oracle), kept = Overlay(saved);
            int[] differing = Enumerable.Range(0, kept.Length).Where(i => kept[i] != dropped[i]).ToArray();
            Assert.NotEmpty(differing);
            Assert.All(differing, i => { Assert.Equal(0xFF, dropped[i]); Assert.Equal(had[i], kept[i]); });
            foreach (INI ini in new[] { oracle, saved })
            {
                ini.Sections.Remove("OverlayPack");
                ini.Sections.Remove("Digest");
            }
            Assert.Equal(oracle.ToString(), saved.ToString());
        }

        /// <summary>The Mono editor drops trees that overlap something; ours writes each back once, as the map had it.</summary>
        private static byte[] WithoutKeptTerrain(byte[] saved, Map map, string mapName)
        {
            string text = System.Text.Encoding.Latin1.GetString(saved);
            foreach (UnknownEntry tree in map.UnknownEntries.Where(u => u.IsKnownContent && u.Section == "TERRAIN"))
            {
                string[] parts = text.Split("\r\n" + tree.Key + "=" + tree.Value + "\r\n");
                Assert.True(parts.Length == 2, $"{mapName}: kept tree {tree} is not in the save exactly once");
                text = parts[0] + "\r\n" + parts[1];
            }
            return System.Text.Encoding.Latin1.GetBytes(text);
        }

        private void RoundTrip(string mapPath, string oraclePath, string mapName)
        {
            Assert.True(File.Exists(oraclePath), "Oracle save missing; run oracle/regen.sh: " + oraclePath);
            EditorSession host = EditorHost.Shared;
            IGamePlugin plugin = host.Load(mapPath, out string[] errors);
            output.WriteLine("load errors: " + errors.Length);
            foreach (string error in errors) output.WriteLine("  " + error);
            string outPath = TestPaths.Output(Path.Combine("saves", mapName));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            plugin.Save(outPath, FileType.INI);
            if (OverlaysUnderStructures.Contains(mapName))
            {
                AssertSameButForKeptOverlays(mapPath, oraclePath, outPath);
                return;
            }
            byte[] expected = WithExpectedDifferences(File.ReadAllBytes(oraclePath), mapName), actual = WithoutKeptTerrain(File.ReadAllBytes(outPath), plugin.Map, mapName);
            if (!expected.SequenceEqual(actual))
            {
                string[] e = System.Text.Encoding.Latin1.GetString(expected).Split("\r\n"), a = System.Text.Encoding.Latin1.GetString(actual).Split("\r\n");
                int line = Enumerable.Range(0, Math.Min(e.Length, a.Length)).FirstOrDefault(i => e[i] != a[i], Math.Min(e.Length, a.Length));
                string detail = $"{mapName}: {expected.Length} vs {actual.Length} bytes; first differing line {line + 1}: expected '{(line < e.Length ? e[line] : "<eof>")}' got '{(line < a.Length ? a[line] : "<eof>")}'";
                output.WriteLine(detail);
                Assert.Fail(detail);
            }
        }
    }
}
