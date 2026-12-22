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
    /// (oracle/saves, from oracle/regen.sh). Covers the INI writer, LCW/UUBlock packing,
    /// [MapPack]/[OverlayPack] and the mod's [TFTDTiles] layer.
    /// </summary>
    [Trait("Category", "Oracle")]
    public class SaveRoundTripTests
    {
        private readonly ITestOutputHelper output;
        public SaveRoundTripTests(ITestOutputHelper output) { this.output = output; }

        public static IEnumerable<object[]> CustomMaps()
        {
            string dir = TestPaths.TfMaps;
            if (!Directory.Exists(dir)) yield break;
            foreach (string f in Directory.GetFiles(dir, "*.MPR").OrderBy(f => f)) yield return new object[] { Path.GetFileName(f) };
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
            RoundTrip(Path.Combine(TestPaths.TfMaps, mapName), TestPaths.Oracle(Path.Combine("saves", mapName)), mapName);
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

        private static readonly string[] HouseLimits = { "TechLevel", "MaxBuilding", "MaxInfantry", "MaxUnit", "MaxVessel" };

        /// <summary>The Mono editor gives houses limits the map never set, sorts scripts by name and switches every second action on; ours writes these as the map had them.</summary>
        private static byte[] WithTheMapsOwnScripts(byte[] oracle, string mapPath)
        {
            INI input = ReadIni(mapPath);
            string[] lines = System.Text.Encoding.Latin1.GetString(oracle).Split("\r\n");
            Dictionary<string, List<string>> sections = new Dictionary<string, List<string>>();
            List<List<string>> order = new List<List<string>> { new List<string>() };
            foreach (string line in lines)
            {
                if (line.StartsWith("[")) { order.Add(new List<string>()); sections[line.Trim('[', ']')] = order[^1]; }
                order[^1].Add(line);
            }
            // A map without [Ukraine] may use its obsolete name, [Italy]; a save writes the modern one.
            IEnumerable<INISection> Given(string name) => new[] { name, name == "Ukraine" ? "Italy" : name }.Select(n => input[n]).Where(g => g != null);
            foreach ((string name, List<string> section) in sections)
            {
                section.RemoveAll(l => HouseLimits.Any(k => l.StartsWith(k + "=")) && !Given(name).Any(g => g.Keys.Contains(l.Split('=')[0])));
            }
            string[] Names(IEnumerable<string> section) => section.Where(l => l.Contains('=')).Select(l => l.Split('=')[0]).ToArray();
            string[] Own(string section) => input[section]?.Select(k => k.Key).ToArray() ?? Array.Empty<string>();
            string[] sortedTriggers = sections.TryGetValue("Trigs", out List<string> trigs) ? Names(trigs) : Array.Empty<string>();
            string[] sortedTeams = sections.TryGetValue("TeamTypes", out List<string> teams) ? Names(teams) : Array.Empty<string>();
            string[] ownTriggers = Own("Trigs"), ownTeams = Own("TeamTypes");
            void Rewrite(List<string> section, string[] own, Action<string, string[]> edit)
            {
                Dictionary<string, string> rows = section.Where(l => l.Contains('=')).ToDictionary(l => l.Split('=')[0]);
                Assert.Equal(rows.Keys.OrderBy(k => k), own.OrderBy(k => k));
                int first = section.FindIndex(l => l.Contains('='));
                for (int i = 0; i < own.Length; ++i)
                {
                    string[] tokens = rows[own[i]].Split('=')[1].Split(',');
                    edit(own[i], tokens);
                    section[first + i] = own[i] + "=" + string.Join(",", tokens);
                }
            }
            void Move(string[] tokens, int at, string[] from, string[] to, int type = -1)
            {
                if (type >= 0 && tokens[type] == "0") return;
                int index = int.Parse(tokens[at]);
                if (index >= 0 && index < from.Length) tokens[at] = Array.IndexOf(to, from[index]).ToString();
            }
            if (ownTriggers.Length > 0)
            {
                Rewrite(trigs, ownTriggers, (name, tokens) =>
                {
                    foreach (int type in new[] { 4, 7, 10, 14 }) Move(tokens, type + 1, sortedTeams, ownTeams, type);
                    foreach (int type in new[] { 10, 14 }) Move(tokens, type + 2, sortedTriggers, ownTriggers, type);
                    if (tokens[14] != "0") tokens[3] = input["Trigs"][name].Split(',')[3];
                });
            }
            if (ownTeams.Length > 0) Rewrite(teams, ownTeams, (name, tokens) => Move(tokens, 6, sortedTriggers, ownTriggers));
            return System.Text.Encoding.Latin1.GetBytes(string.Join("\r\n", order.SelectMany(l => l)));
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

        private static void AssertSameButForKeptOverlays(string mapPath, byte[] expected, string outPath)
        {
            INI input = ReadIni(mapPath), oracle = new INI(), saved = ReadIni(outPath);
            oracle.Parse(System.Text.Encoding.Latin1.GetString(expected));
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
            byte[] expected = WithTheMapsOwnScripts(WithExpectedDifferences(File.ReadAllBytes(oraclePath), mapName), mapPath);
            if (OverlaysUnderStructures.Contains(mapName))
            {
                AssertSameButForKeptOverlays(mapPath, expected, outPath);
                return;
            }
            byte[] actual = WithoutKeptTerrain(File.ReadAllBytes(outPath), plugin.Map, mapName);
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
