using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Newtonsoft.Json.Linq;
using Xunit;
using Xunit.Abstractions;

namespace MobiusCore.Tests
{
    /// <summary>
    /// The Mono editor has no mod theatres, so a TD-theatre map is held to its own content: a save
    /// keeps every section, line and cell of the input, apart from the rewrites listed here.
    /// </summary>
    [Trait("Category", "Oracle")]
    public class TfMapRoundTripTests
    {
        private const int Cells = 128 * 128;
        private const int NoTemplate = 0xFFFF;

        /// <summary>Lines a save adds to a section the input leaves them out of, with the value the game assumes.</summary>
        private static readonly Dictionary<string, string[]> AddedDefaults = new Dictionary<string, string[]>
        {
            ["Basic"] = new[] { "ToCarryOver=no", "ToInherit=no", "TimerInherit=no", "CivEvac=no", "EndOfGame=no", "NoSpyPlane=no", "SkipScore=no",
                "OneTimeOnly=no", "SkipMapSelect=no", "FillSilos=no", "TruckCrate=no", "Win2=<none>", "Win3=<none>", "Win4=<none>" },
            ["Base"] = new[] { "Player=Spain", "Count=0" },
        };

        private static readonly Lazy<EditorSession> session = new Lazy<EditorSession>(() => new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { TestPaths.TfPack }));

        private readonly ITestOutputHelper output;
        public TfMapRoundTripTests(ITestOutputHelper output) { this.output = output; }

        private static string MapFolder => Path.Combine(TestPaths.TfPack, "CCDATA");

        public static IEnumerable<object[]> Maps()
        {
            if (!Directory.Exists(MapFolder)) yield break;
            foreach (string f in Directory.GetFiles(MapFolder, "TFTD*.INI").OrderBy(f => f)) yield return new object[] { Path.GetFileName(f) };
        }

        private static INI Read(string path)
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(path));
            return ini;
        }

        private static byte[] Unpack(INI ini, string section, int bytesPerCell)
        {
            bool modified = false;
            List<string> errors = new List<string>();
            byte[] data = INITools.DecompressLCWSection(ini[section], new CellMetrics(128, 128), bytesPerCell, errors, ref modified);
            Assert.Empty(errors);
            Assert.Equal(Cells * bytesPerCell, data.Length);
            return data;
        }

        private static (int Type, int Icon)[] Templates(INI ini)
        {
            byte[] data = Unpack(ini, "MapPack", 3);
            return Enumerable.Range(0, Cells).Select(i => ((int)BitConverter.ToUInt16(data, 2 * i), (int)data[2 * Cells + i])).ToArray();
        }

        /// <summary>The icons each template leaves out of its shape, from the mod's own manifest.</summary>
        private static HashSet<(int Type, int Icon)> IconsOutsideTheShape()
        {
            JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(TestPaths.TfPack, "mapeditor.json")));
            return manifest["templates"].Where(t => (string)t["mask"] != null)
                .SelectMany(t => ((string)t["mask"]).Replace(" ", "").Select((c, icon) => (c, icon)).Where(m => m.c == '0').Select(m => ((int)t["id"], m.icon))).ToHashSet();
        }

        private static string[] Lines(INI ini, string section) =>
            ini[section]?.Select(kvp => kvp.Key + "=" + kvp.Value).OrderBy(l => l, StringComparer.Ordinal).ToArray() ?? Array.Empty<string>();

        /// <summary>A section's lines as a save writes them: trees shown on the map lose their unused trigger, buildings a three-digit number by cell and the sellable and rebuild flags.</summary>
        private static string[] AsSaved(INI input, string section, HashSet<string> keptTrees)
        {
            IEnumerable<KeyValuePair<string, string>> lines = input[section];
            switch (section)
            {
                case "TERRAIN":
                    return lines.Select(l => l.Key + "=" + (l.Value.EndsWith(",None") && !keptTrees.Contains(l.Key) ? l.Value[..^",None".Length] : l.Value)).OrderBy(l => l, StringComparer.Ordinal).ToArray();
                case "STRUCTURES":
                    return lines.OrderBy(l => int.Parse(l.Value.Split(',')[3])).Select((l, i) => i.ToString("D3") + "=" + l.Value + ",0,0").OrderBy(l => l, StringComparer.Ordinal).ToArray();
                default:
                    IEnumerable<string> added = AddedDefaults.TryGetValue(section, out string[] defaults) ? defaults.Where(d => !input[section].Keys.Contains(d.Split('=')[0])) : Array.Empty<string>();
                    return Lines(input, section).Concat(added).OrderBy(l => l, StringComparer.Ordinal).ToArray();
            }
        }

        [Theory]
        [MemberData(nameof(Maps))]
        public void SavedTdTheatreMapKeepsAllItHad(string mapName)
        {
            string path = Path.Combine(MapFolder, mapName), outPath = TestPaths.Output(Path.Combine("saves-td-theatres", mapName));
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            IGamePlugin plugin = session.Value.Load(path, out string[] errors);
            plugin.Save(outPath, FileType.INI);
            INI input = Read(path), saved = Read(outPath);

            Assert.NotNull(plugin.Map.Theater.ModSource);
            // Known trees that overlap something, and cells naming a part their template leaves out, are kept as they were written.
            Assert.All(plugin.Map.UnknownEntries, u => Assert.True(u.IsKnownContent && u.Section is ("TERRAIN" or "MapPack"), u.ToString()));
            HashSet<string> keptTrees = plugin.Map.UnknownEntries.Where(u => u.Section == "TERRAIN").Select(u => u.Key).ToHashSet();
            HashSet<(int, int)> outside = IconsOutsideTheShape();
            (int Type, int Icon)[] had = Templates(input);
            Assert.Equal(had, Templates(saved));
            int[] hidden = Enumerable.Range(0, Cells).Where(c => outside.Contains(had[c])).ToArray();
            Assert.Equal(hidden, plugin.Map.UnknownEntries.Where(u => u.Section == "MapPack").Select(u => u.Cell.Value));
            Assert.True(errors.Length == hidden.Length + keptTrees.Count, $"{hidden.Length} tiles and {keptTrees.Count} trees kept, but {errors.Length} load errors: " + string.Join("\n", errors));
            output.WriteLine($"{had.Count(t => t.Type != NoTemplate)} template cells, {hidden.Length} kept but not shown, {keptTrees.Count} overlapping trees kept");

            Assert.Equal(Unpack(input, "OverlayPack", 1), Unpack(saved, "OverlayPack", 1));

            string[] packs = { "MapPack", "OverlayPack" };
            foreach (string section in input.Sections.Select(s => s.Name).Except(packs))
            {
                if (saved[section] == null) Assert.Empty(Lines(input, section));
                else Assert.Equal(AsSaved(input, section, keptTrees), Lines(saved, section));
            }
            Assert.Empty(saved.Sections.Select(s => s.Name).Except(input.Sections.Select(s => s.Name), StringComparer.OrdinalIgnoreCase));
        }

        [Theory]
        [MemberData(nameof(Maps))]
        public void EveryTemplateCellOfATdTheatreMapHasTileArt(string mapName)
        {
            IGamePlugin plugin = session.Value.Load(Path.Combine(MapFolder, mapName), out _);
            string[] missing = plugin.Map.Templates.Where(c => c.Value != null).Select(c => (c.Value.Type, c.Value.Icon)).Distinct()
                .Where(t => !Globals.TheTilesetManager.GetTileData(t.Type.TileName, t.Type.GetShapeIndex(t.Icon), out Tile tile) || tile?.Image == null)
                .Select(t => t.Type.Name + "[" + t.Icon + "]").ToArray();
            Assert.Empty(missing);
        }
    }
}
