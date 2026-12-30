using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using Newtonsoft.Json.Linq;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>
    /// A mod adds Red Alert theatres as the launcher does: its GameConstants_Mod.xml gives each slot
    /// a terrain tileset, its manifest names the slot, and its templates name their tile in it.
    /// </summary>
    public class ModTheaterTests
    {
        private const string Slots = @"<?xml version=""1.0"" encoding=""utf-8""?>
<GameConstants><GameConstantsClass>
  <CNCRATheaterTilesets network=""client"" overwrite=""true"">
    <Tileset></Tileset><Tileset>RA_Terrain_Snow</Tileset><Tileset>RA_Terrain_Interior</Tileset>
    <Tileset>TD_Terrain_Desert</Tileset><Tileset>TD_Terrain_Temperate</Tileset><Tileset>TD_Terrain_Winter</Tileset>
  </CNCRATheaterTilesets>
</GameConstantsClass></GameConstants>";

        private static readonly JArray Theaters = JArray.Parse(
            "[{\"slot\":3,\"name\":\"Desert\"},{\"slot\":4,\"name\":\"TDTemperate\"},{\"slot\":5,\"name\":\"Winter\"}]");

        private static string WriteMod(string name, JObject manifest)
        {
            string mod = TestPaths.Output(Path.Combine("fake-mods-theater", name));
            Directory.CreateDirectory(Path.Combine(mod, "Data", "XML"));
            File.WriteAllText(Path.Combine(mod, "ccmod.json"), "{ \"name\": \"" + name + "\", \"game_type\": \"RA\", \"version_high\": 1, \"version_low\": 0 }");
            File.WriteAllText(Path.Combine(mod, "Data", "XML", "GameConstants_Mod.xml"), Slots);
            File.WriteAllText(Path.Combine(mod, "mapeditor.json"), manifest.ToString());
            return mod;
        }

        public static string TheaterMod() => WriteMod("TheaterMod", new JObject
        {
            ["format"] = 1,
            ["game_type"] = "RA",
            ["theaters"] = Theaters,
            ["templates"] = JArray.Parse("[{\"id\":401,\"name\":\"tdsh1\",\"width\":3,\"height\":3,\"lands\":\"BBB BBB WWW\",\"mask\":null,\"art\":\"sh1\"}]"),
        });

        /// <summary>TD's desert terrain as TF's DLL defines it; ROCK2 is held to winter to show the theatre limit.</summary>
        private static readonly JArray DesertTerrain = JArray.Parse(@"[
            {""id"":35,""name"":""t18"",""text_id"":""TEXT_PROP_TITLE_TREE"",""width"":3,""height"":2,""occupy_mask"":""000 010"",""center"":[33,40],""theaters"":[""Desert""]},
            {""id"":36,""name"":""rock1"",""text_id"":""TEXT_PROP_TITLE_ROCK"",""width"":2,""height"":2,""occupy_mask"":""00 11"",""center"":[33,41],""theaters"":[""Desert""]},
            {""id"":37,""name"":""rock2"",""display_name"":""Rock"",""width"":3,""height"":1,""occupy_mask"":""110"",""theaters"":[""Winter""]}]");

        public static string VariantMod() => WriteMod("VariantMod", new JObject
        {
            ["format"] = 1,
            ["game_type"] = "RA",
            ["theaters"] = JArray.Parse(@"[{""slot"":3,""name"":""Desert"",""overlay_art"":{""tib01"":{""art"":""ti"",""variants"":12}}},
                {""slot"":4,""name"":""TDTemperate""}]"),
        });

        [Theory]
        [InlineData(0, 0)]
        [InlineData(8770, 11)]
        [InlineData(12345, 4)]
        public void TiberiumOnATheatreWithVariantArtDrawsFromTheCellsPickWithItsDensityFrame(int cell, int stage)
        {
            IGamePlugin plugin = Session(VariantMod()).New("Desert", out _);
            OverlayType tib = plugin.Map.OverlayTypes.Single(t => t.Name == "tib01");
            Assert.True(tib.ExistsInTheater);
            uint pick = 1 + (unchecked((uint)cell * 2654435761u) >> 20) % 12;
            Assert.Equal(("ti" + pick, stage), tib.ArtFor(stage, cell));
        }

        [Fact]
        public void APickUsesTheCellNumberOfTheGridTheModsDllDeclares()
        {
            JObject manifest = JObject.Parse(File.ReadAllText(Path.Combine(VariantMod(), "mapeditor.json")));
            manifest["map"] = JObject.Parse("{\"grid\":256,\"ini_format\":4}");
            IGamePlugin plugin = Session(WriteMod("VariantBigGridMod", manifest)).New("Desert", out _);
            Assert.Equal(128, plugin.Map.Metrics.Width);
            Assert.Equal(256, plugin.Map.EngineCellWidth);
            Assert.Equal(128, Session(VariantMod()).New("Desert", out _).Map.EngineCellWidth);
        }

        [Fact]
        public void TiberiumOnATheatreWithoutVariantArtKeepsItsOwnArt()
        {
            IGamePlugin plugin = Session(VariantMod()).New("TDTemperate", out _);
            Assert.Equal(("tib01", 3), plugin.Map.OverlayTypes.Single(t => t.Name == "tib01").ArtFor(3, 8770));
        }

        public static string TerrainMod() => WriteMod("TerrainMod", new JObject
        {
            ["format"] = 1,
            ["game_type"] = "RA",
            ["theaters"] = Theaters,
            ["terrain"] = DesertTerrain,
        });

        [Fact]
        public void AModTerrainTypeDrawsOnItsTheatre()
        {
            IGamePlugin plugin = Session(TerrainMod()).New("Desert", out _);
            TerrainType tree = plugin.Map.TerrainTypes.Single(t => t.Name == "t18");
            Assert.True(tree.ExistsInTheater);
            Assert.NotNull(tree.Thumbnail);
            Assert.Equal(new System.Drawing.Size(3, 2), tree.Size);
            Assert.Equal(new System.Drawing.Point(33, 40), tree.CenterPoint);
            Assert.Equal("TerrainMod", tree.ModSource);
        }

        [Fact]
        public void AModTerrainTypeIsOfferedOnlyOnTheTheatresItNames()
        {
            IGamePlugin plugin = Session(TerrainMod()).New("Desert", out _);
            Assert.False(plugin.Map.TerrainTypes.Single(t => t.Name == "rock2").ExistsInTheater);
        }

        [Fact]
        public void APlacedModTerrainObjectSavesAndReloads()
        {
            EditorSession session = Session(TerrainMod());
            IGamePlugin plugin = session.New("Desert", out _);
            TerrainType rock = plugin.Map.TerrainTypes.Single(t => t.Name == "rock1");
            System.Drawing.Point at = new System.Drawing.Point(plugin.Map.Bounds.Left + 10, plugin.Map.Bounds.Top + 10);
            Assert.True(plugin.Map.Technos.Add(at, new Terrain { Type = rock }));
            plugin.Map.Waypoints[0].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Left + 2, plugin.Map.Bounds.Top + 2), out int a) ? a : 0;
            plugin.Map.Waypoints[1].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Right - 2, plugin.Map.Bounds.Bottom - 2), out int b) ? b : 0;
            string outPath = TestPaths.Output("mod-terrain-save.ini");
            plugin.Save(outPath, FileType.INI);
            plugin.Map.Metrics.GetCell(at, out int cell);
            Assert.Contains(cell + "=ROCK1", File.ReadAllLines(outPath));
            IGamePlugin reloaded = session.Load(outPath, out string[] errors);
            Assert.DoesNotContain(errors, e => e.Contains("unknown terrain"));
            Assert.Contains(reloaded.Map.Technos.OfType<Terrain>(), t => t.Location == at && t.Occupier.Type.Name == "rock1");
        }

        /// <summary>TF's own manifest with the theatre names and template art its generator is to add.</summary>
        private static string TfWithTheaters()
        {
            JObject tf = JObject.Parse(File.ReadAllText(Path.Combine(TestPaths.ModDir, "mapeditor.json")));
            tf["theaters"] = Theaters;
            foreach (JObject t in tf["templates"]) t["art"] = ((string)t["name"]).Substring(2);
            return WriteMod("TfWithTheaters", tf);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASessionFindsItsModsTheatreAfterAnotherSessionWasOpened(bool fromFile)
        {
            EditorSession modded = Session(TheaterMod());
            string map = TestPaths.Output("theatre-of-its-session.ini");
            File.WriteAllText(map, "[Basic]\nName=Shore\n[Map]\nTheater=TDTemperate\nX=1\nY=1\nWidth=30\nHeight=30\n");
            new EditorSession(TestPaths.GameDir, GameType.RedAlert, new string[0]);
            IGamePlugin plugin = fromFile ? modded.Load(map, out _) : modded.New("TDTemperate", out _);
            Assert.True(Template(plugin, "tdsh1").ExistsInTheater);
        }

        private static EditorSession Session(string mod) => new EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { mod });

        [Fact]
        public void ANewMapOpensOnATheatreTheModDeclares()
        {
            EditorSession session = Session(TheaterMod());
            IGamePlugin plugin = session.New("TDTemperate", out _);
            Assert.Equal("TDTemperate", plugin.Map.Theater.Name);
            Assert.Equal("TD_Terrain_Temperate", plugin.Map.Theater.MainTileset);
        }

        [Fact]
        public void TheModsTheatreReplacesABuiltInOneOfTheSameName()
        {
            EditorSession session = Session(TheaterMod());
            TheaterType winter = session.GameInfo.AllTheaters.Single(t => t.Name == "Winter");
            Assert.Equal("TD_Terrain_Winter", winter.MainTileset);
        }

        [Fact]
        public void AModTemplateDrawsFromItsArtOnTheModsTheatre()
        {
            IGamePlugin plugin = Session(TheaterMod()).New("TDTemperate", out _);
            TemplateType shore = plugin.Map.TemplateTypes.Single(t => t.Name == "tdsh1");
            Assert.True(shore.ExistsInTheater);
            Assert.NotNull(shore.Thumbnail);
        }

        private static TemplateType Template(IGamePlugin plugin, string name) => plugin.Map.TemplateTypes.Single(t => t.Name == name);

        [Fact]
        public void ATemplateWithArtOfItsOwnIsOfferedOnlyOnTheModsTheatres()
        {
            // Red Alert's temperate tileset has an SH51 of its own, which is not TDSH51's art.
            IGamePlugin plugin = EditorHost.Shared.New("Temperate", out _);
            Assert.True(Template(plugin, "sh51").ExistsInTheater);
            Assert.False(Template(plugin, "tdsh51").ExistsInTheater);
            Assert.True(Template(EditorHost.Shared.New("Desert", out _), "tdsh51").ExistsInTheater);
        }

        [Fact]
        public void TheGamesOwnTemplatesAreNotOfferedOnTheTheatresOfAModThatNamesItsArt()
        {
            EditorSession session = Session(TheaterMod());
            IGamePlugin plugin = session.New("TDTemperate", out _);
            Assert.False(Template(plugin, "w1").ExistsInTheater);
            Assert.True(Template(plugin, "clear1").ExistsInTheater);
            Assert.True(Template(session.New("Temperate", out _), "w1").ExistsInTheater);
        }

        [Fact]
        public void ATemplatePlacedOnTheModsTheatreSavesInTheMapPackAndReloads()
        {
            EditorSession session = Session(TheaterMod());
            IGamePlugin plugin = session.New("TDTemperate", out _);
            TemplateType shore = plugin.Map.TemplateTypes.Single(t => t.Name == "tdsh1");
            System.Drawing.Point at = new System.Drawing.Point(plugin.Map.Bounds.Left + 10, plugin.Map.Bounds.Top + 10);
            plugin.Map.Templates[at] = new Template { Type = shore, Icon = 4 };
            plugin.Map.Waypoints[0].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Left + 2, plugin.Map.Bounds.Top + 2), out int a) ? a : 0;
            plugin.Map.Waypoints[1].Cell = plugin.Map.Metrics.GetCell(new System.Drawing.Point(plugin.Map.Bounds.Right - 2, plugin.Map.Bounds.Bottom - 2), out int b) ? b : 0;
            string outPath = TestPaths.Output("mod-theater-save.ini");
            plugin.Save(outPath, FileType.INI);
            string text = File.ReadAllText(outPath);
            Assert.Contains("Theater=TDTemperate", text);
            Assert.DoesNotContain("[TFTDTiles]", text);
            IGamePlugin reloaded = session.Load(outPath, out _);
            Assert.Equal("tdsh1", reloaded.Map.Templates[at]?.Type.Name);
            Assert.Equal(4, reloaded.Map.Templates[at].Icon);
        }

        [Fact]
        public void TfsTdTemperateMapLoadsOnItsTheatreWithItsTerrain()
        {
            EditorSession session = Session(TfWithTheaters());
            IGamePlugin plugin = session.Load(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTD901.INI"), out string[] errors);
            Assert.Equal("TDTemperate", plugin.Map.Theater.Name);
            Assert.DoesNotContain(errors, e => e.Contains("Theater") || e.Contains("emplate"));
            Assert.Contains(plugin.Map.Templates, c => c.Value != null && c.Value.Type.ID >= 401);
        }

        [Fact]
        public void TfsTdTemperateMapKeepsEveryTemplateThroughASave()
        {
            EditorSession session = Session(TfWithTheaters());
            IGamePlugin plugin = session.Load(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTD901.INI"), out _);
            string outPath = TestPaths.Output("tftd901-resaved.ini");
            plugin.Save(outPath, FileType.INI);
            IGamePlugin reloaded = session.Load(outPath, out _);
            Assert.Equal("TDTemperate", reloaded.Map.Theater.Name);
            var before = plugin.Map.Templates.Select(c => (c.Cell, c.Value.Type.ID, c.Value.Icon)).ToArray();
            var after = reloaded.Map.Templates.Select(c => (c.Cell, c.Value.Type.ID, c.Value.Icon)).ToArray();
            Assert.Equal(before, after);
        }

        [Fact]
        public void WhatTheEditorCannotDrawOnAModsTheatreStaysInTheMap()
        {
            EditorSession session = Session(TfWithTheaters());
            IGamePlugin plugin = session.Load(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTD901.INI"), out string[] errors);
            Assert.DoesNotContain(errors, e => e.Contains("set theater"));
            Assert.Equal(344, plugin.Map.Overlay.Count(c => c.Value?.Type.Name == "tib01"));
        }
    }
}
