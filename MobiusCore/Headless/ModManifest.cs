//
// mapeditor.json: a mod's editor type tables, shipped beside its ccmod.json. The schema is
// documented in docs/mapeditor-json.md. Parsing never throws — an unsupported format skips
// the whole file, a malformed entry or unknown flag name skips just that entry, and every
// skip leaves a warning so nothing v2-shaped can silently half-apply.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Model;
using Newtonsoft.Json.Linq;

namespace MobiusEditor.Headless
{
    public enum ManifestUnitKind { Vehicle, Aircraft, Vessel }

    public sealed class ManifestBuilding
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string TextId { get; set; }
        /// <summary>Literal display name for types with no game-text entry; overrides TextId when set.</summary>
        public string DisplayName { get; set; }
        public int PowerProduction { get; set; }
        public int PowerUsage { get; set; }
        public int Storage { get; set; }
        public bool Capturable { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>Occupancy rows separated by spaces, '0' = free cell; null = full footprint.</summary>
        public string OccupyMask { get; set; }
        public string Owner { get; set; }
        public string FactoryOverlay { get; set; }
        public int FrameOffset { get; set; }
        /// <summary>Art name when it differs from Name; null falls back to Name.</summary>
        public string GraphicsSource { get; set; }
        public int ZOrder { get; set; }
        public BuildingTypeFlag Flags { get; set; }
    }

    public sealed class ManifestUnit
    {
        public int Id { get; set; }
        public ManifestUnitKind Kind { get; set; }
        public string Name { get; set; }
        public string TextId { get; set; }
        /// <summary>Literal display name for types with no game-text entry; overrides TextId when set.</summary>
        public string DisplayName { get; set; }
        public string Owner { get; set; }
        public FrameUsage BodyFrames { get; set; }
        /// <summary>Walker gait stride: body frames are facing blocks of this many frames, standing on the first. 0 = plain layout.</summary>
        public int WalkFrames { get; set; }
        public FrameUsage TurretFrames { get; set; }
        public string Turret { get; set; }
        public string Turret2 { get; set; }
        public int TurretOffset { get; set; }
        public int TurretY { get; set; }
        public UnitTypeFlag Flags { get; set; }
    }

    public sealed class ManifestOverlay
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string TextId { get; set; }
        /// <summary>Literal display name for types with no game-text entry; overrides TextId when set.</summary>
        public string DisplayName { get; set; }
        public string GraphicsSource { get; set; }
        public OverlayTypeFlag Flags { get; set; }
        /// <summary>HD pixel size the game draws the sprite at, centred on its cell; null fits one cell.</summary>
        public int? Canvas { get; set; }
        /// <summary>Frame sets per resource stage; null or 1 is one set.</summary>
        public int? Layouts { get; set; }
    }

    public sealed class ManifestTerrain
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string TextId { get; set; }
        /// <summary>Literal display name for types with no game-text entry; overrides TextId when set.</summary>
        public string DisplayName { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>Occupied cells, rows separated by spaces, '0' free; null = all occupied.</summary>
        public string OccupyMask { get; set; }
        /// <summary>The DLL's centre base offset in classic pixels; null = the centre of the occupied cells.</summary>
        public System.Drawing.Point? Center { get; set; }
        public string GraphicsSource { get; set; }
        /// <summary>Theatre names the type is offered on; null = all.</summary>
        public string[] Theaters { get; set; }
    }

    public sealed class ManifestInfantry
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string TextId { get; set; }
        /// <summary>Literal display name for types with no game-text entry; overrides TextId when set.</summary>
        public string DisplayName { get; set; }
        public string Owner { get; set; }
        public UnitTypeFlag Flags { get; set; }
    }

    public sealed class ManifestTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        /// <summary>Per-icon land type rows (chars X,C,B,I,R,W,V,H), rows separated by spaces.</summary>
        public string Lands { get; set; }
        /// <summary>Icon usage mask, '0' removes an icon; null = all icons in use.</summary>
        public string Mask { get; set; }
        /// <summary>The tile name in a theatre's tileset, when it differs from the template's name.</summary>
        public string Art { get; set; }
    }

    /// <summary>A theatre the mod's DLL adds: the name a map's Theater= key matches, and the launcher slot
    /// whose terrain tileset draws it (CNCRATheaterTilesets in the mod's GameConstants_Mod.xml).</summary>
    public sealed class ManifestTheater
    {
        public int Slot { get; set; }
        public string Name { get; set; }
        /// <summary>Resolved by the session from the mod's launcher data; null when the slot has none.</summary>
        public string Tileset { get; set; }
        /// <summary>Overlays drawn on this theatre from numbered variant tiles: overlay name to (art prefix, variant count).</summary>
        public Dictionary<string, (string Art, int Variants)> OverlayArt { get; set; } = new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The engine theatre built from this entry, once.</summary>
        public Model.TheaterType Type { get; set; }
    }

    /// <summary>A harvestable resource flavor a mod supports: its overlay names and the
    /// living spawner the generator seeds fields with (a building like a blossom tree, or a
    /// terrain object like the ore mine).</summary>
    public sealed class ManifestResource
    {
        public string Flavor { get; set; }
        public List<string> Overlays { get; set; } = new List<string>();
        public string SpawnerBuilding { get; set; }
        public string SpawnerTerrain { get; set; }
    }

    /// <summary>A house the mod names or repaints. FilePrefix and SoloOnly limit the colours (names from the mod's
    /// CNCRATEAMCOLORS.XML) to maps whose file name starts so and to single-player maps, never the display name.</summary>
    public sealed class ManifestHouse
    {
        public string Name { get; set; }
        /// <summary>What authors call the house; null = only its internal name.</summary>
        public string DisplayName { get; set; }
        public string UnitColor { get; set; }
        public string BuildingColor { get; set; }
        public string FilePrefix { get; set; }
        public bool SoloOnly { get; set; }
    }

    /// <summary>A target the mod's DLL adds to the "Attack a Type" team order.</summary>
    public sealed class ManifestQuarry
    {
        public int Id { get; set; }
        public string Name { get; set; }
    }

    /// <summary>A yes or no the mod's DLL reads from a house's own section of a map.</summary>
    public sealed class ManifestHouseSwitch
    {
        public string Key { get; set; }
        public string Label { get; set; }
        public string Tip { get; set; }
    }

    public sealed class ModManifest
    {
        public const string FileName = "mapeditor.json";
        public const int SupportedFormat = 1;

        public string ModName { get; private set; }
        public string GameType { get; private set; }
        public List<ManifestBuilding> Buildings { get; } = new List<ManifestBuilding>();
        public List<ManifestUnit> Units { get; } = new List<ManifestUnit>();
        public List<ManifestInfantry> Infantry { get; } = new List<ManifestInfantry>();
        public List<ManifestTemplate> Templates { get; } = new List<ManifestTemplate>();
        public List<ManifestOverlay> Overlays { get; } = new List<ManifestOverlay>();
        public List<ManifestTerrain> Terrain { get; } = new List<ManifestTerrain>();
        public List<ManifestResource> Resources { get; } = new List<ManifestResource>();
        public List<ManifestTheater> Theaters { get; } = new List<ManifestTheater>();
        public List<ManifestHouse> Houses { get; } = new List<ManifestHouse>();
        public List<ManifestQuarry> Quarries { get; } = new List<ManifestQuarry>();
        public List<ManifestHouseSwitch> HouseSwitches { get; } = new List<ManifestHouseSwitch>();
        /// <summary>The mod's DLL reads Red Alert maps on the 256 grid (NewINIFormat=4), so the editor may make them.</summary>
        public bool DeclaresBigGrid { get; private set; }

        /// <summary>Reads a manifest file; null (with a warning) when it cannot be used at all.</summary>
        public static ModManifest Load(string path, string modName, List<string> warnings)
        {
            string json;
            try { json = File.ReadAllText(path); }
            catch (Exception e) { warnings.Add($"{modName}: cannot read {FileName}: {e.Message}"); return null; }
            return Parse(json, modName, warnings);
        }

        /// <summary>Parses manifest JSON; null (with a warning) when the whole file must be skipped.</summary>
        public static ModManifest Parse(string json, string modName, List<string> warnings)
        {
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Exception e) { warnings.Add($"{modName}: unparseable {FileName}: {e.Message}"); return null; }
            int format = (int?)root["format"] ?? 0;
            if (format != SupportedFormat)
            {
                warnings.Add($"{modName}: {FileName} format {format} is not supported (this editor reads format {SupportedFormat}); ignoring the file.");
                return null;
            }
            ModManifest manifest = new ModManifest
            {
                ModName = modName,
                GameType = (string)root["game_type"],
            };
            ParseEntries(root["buildings"], "building", modName, warnings, ParseBuilding, manifest.Buildings);
            ParseEntries(root["units"], "unit", modName, warnings, ParseUnit, manifest.Units);
            ParseEntries(root["infantry"], "infantry", modName, warnings, ParseInfantry, manifest.Infantry);
            ParseEntries(root["templates"], "template", modName, warnings, ParseTemplate, manifest.Templates);
            ParseEntries(root["overlays"], "overlay", modName, warnings, ParseOverlay, manifest.Overlays);
            ParseEntries(root["terrain"], "terrain", modName, warnings, ParseTerrain, manifest.Terrain);
            ParseEntries(root["resources"], "resource", modName, warnings, ParseResource, manifest.Resources);
            ParseEntries(root["theaters"], "theater", modName, warnings, ParseTheater, manifest.Theaters);
            ParseEntries(root["houses"], "house", modName, warnings, ParseHouse, manifest.Houses);
            ParseEntries(root["quarries"], "quarry", modName, warnings, ParseQuarry, manifest.Quarries);
            ParseEntries(root["house_switches"], "house switch", modName, warnings, ParseHouseSwitch, manifest.HouseSwitches);
            if (root["map"] is JObject map)
            {
                int? grid = (int?)map["grid"], iniFormat = (int?)map["ini_format"];
                if (grid == 256 && iniFormat == 4) manifest.DeclaresBigGrid = true;
                else warnings.Add($"{modName}: map grid {grid} with ini_format {iniFormat} is not supported (the editor knows grid 256, ini_format 4); ignoring it.");
            }
            return manifest;
        }

        private static ManifestResource ParseResource(Newtonsoft.Json.Linq.JObject o)
        {
            var overlays = (o["overlays"] as Newtonsoft.Json.Linq.JArray)?.Select(t => (string)t)
                .Where(n => !string.IsNullOrWhiteSpace(n)).ToList() ?? new List<string>();
            string flavor = (string)o["flavor"];
            if (string.IsNullOrWhiteSpace(flavor) || overlays.Count == 0)
            {
                throw new ArgumentException("resource entries need a flavor and at least one overlay");
            }
            return new ManifestResource
            {
                Flavor = flavor,
                Overlays = overlays,
                SpawnerBuilding = (string)o["spawner_building"],
                SpawnerTerrain = (string)o["spawner_terrain"],
            };
        }

        private static void ParseEntries<T>(JToken array, string category, string modName, List<string> warnings, Func<JObject, T> parse, List<T> into)
        {
            if (array == null) return;
            foreach (JToken token in array)
            {
                string name = (token as JObject)?["name"]?.ToString() ?? token.ToString(Newtonsoft.Json.Formatting.None);
                try { into.Add(parse((JObject)token)); }
                catch (Exception e) { warnings.Add($"{modName}: skipping {category} '{name}': {e.Message}"); }
            }
        }

        private static ManifestBuilding ParseBuilding(JObject o) => new ManifestBuilding
        {
            Id = Required<int>(o, "id"),
            Name = Required<string>(o, "name"),
            TextId = TextIdOrDisplayName(o),
            DisplayName = (string)o["display_name"],
            PowerProduction = (int?)o["power_production"] ?? 0,
            PowerUsage = (int?)o["power_usage"] ?? 0,
            Storage = (int?)o["storage"] ?? 0,
            Capturable = (bool?)o["capturable"] ?? false,
            Width = Required<int>(o, "width"),
            Height = Required<int>(o, "height"),
            OccupyMask = (string)o["occupy_mask"],
            Owner = Required<string>(o, "owner"),
            FactoryOverlay = (string)o["factory_overlay"],
            FrameOffset = (int?)o["frame_offset"] ?? 0,
            GraphicsSource = (string)o["graphics_source"],
            ZOrder = ParseZOrder((string)o["z_order"]),
            Flags = ParseFlags<BuildingTypeFlag>(o["flags"]),
        };

        private static ManifestUnit ParseUnit(JObject o) => new ManifestUnit
        {
            Id = Required<int>(o, "id"),
            Kind = ParseKind(Required<string>(o, "kind")),
            Name = Required<string>(o, "name"),
            TextId = TextIdOrDisplayName(o),
            DisplayName = (string)o["display_name"],
            Owner = Required<string>(o, "owner"),
            BodyFrames = ParseFlags<FrameUsage>(Require(o, "body_frames")),
            WalkFrames = (int?)o["walk_frames"] ?? 0,
            TurretFrames = ParseFlags<FrameUsage>(o["turret_frames"]),
            Turret = (string)o["turret"],
            Turret2 = (string)o["turret2"],
            TurretOffset = (int?)o["turret_offset"] ?? 0,
            TurretY = (int?)o["turret_y"] ?? 0,
            Flags = ParseFlags<UnitTypeFlag>(o["flags"]),
        };

        private static ManifestInfantry ParseInfantry(JObject o) => new ManifestInfantry
        {
            Id = Required<int>(o, "id"),
            Name = Required<string>(o, "name"),
            TextId = TextIdOrDisplayName(o),
            DisplayName = (string)o["display_name"],
            Owner = Required<string>(o, "owner"),
            Flags = ParseFlags<UnitTypeFlag>(o["flags"]),
        };

        // The overlay pack stores one signed byte per cell; negative means empty.
        private static ManifestOverlay ParseOverlay(JObject o)
        {
            int id = Required<int>(o, "id");
            if (id < 0 || id > 127) throw new FormatException($"overlay id {id} is outside 0 to 127");
            int? canvas = (int?)o["canvas"], layouts = (int?)o["layouts"];
            if (canvas <= 0) throw new FormatException($"overlay canvas {canvas} must be positive");
            if (layouts <= 0) throw new FormatException($"overlay layouts {layouts} must be positive");
            return new ManifestOverlay
            {
                Id = id,
                Name = Required<string>(o, "name"),
                TextId = TextIdOrDisplayName(o),
                DisplayName = (string)o["display_name"],
                GraphicsSource = (string)o["graphics_source"],
                Flags = ParseFlags<OverlayTypeFlag>(o["flags"]),
                Canvas = canvas,
                Layouts = layouts,
            };
        }

        private static ManifestTerrain ParseTerrain(JObject o)
        {
            System.Drawing.Point? center = null;
            if (o["center"] is JArray c)
            {
                if (c.Count != 2) throw new FormatException("terrain center must be [x, y]");
                center = new System.Drawing.Point((int)c[0], (int)c[1]);
            }
            return new ManifestTerrain
            {
                Id = Required<int>(o, "id"),
                Name = Required<string>(o, "name"),
                TextId = TextIdOrDisplayName(o),
                DisplayName = (string)o["display_name"],
                Width = Required<int>(o, "width"),
                Height = Required<int>(o, "height"),
                OccupyMask = (string)o["occupy_mask"],
                Center = center,
                GraphicsSource = (string)o["graphics_source"],
                Theaters = (o["theaters"] as JArray)?.Select(t => (string)t).ToArray(),
            };
        }

        private static ManifestTemplate ParseTemplate(JObject o) => new ManifestTemplate
        {
            Id = Required<int>(o, "id"),
            Name = Required<string>(o, "name"),
            Width = Required<int>(o, "width"),
            Height = Required<int>(o, "height"),
            Lands = Required<string>(o, "lands"),
            Mask = (string)o["mask"],
            Art = (string)o["art"],
        };

        private static ManifestHouse ParseHouse(JObject o)
        {
            ManifestHouse house = new ManifestHouse
            {
                Name = Required<string>(o, "name"),
                DisplayName = string.IsNullOrWhiteSpace((string)o["display_name"]) ? null : ((string)o["display_name"]).Trim(),
                UnitColor = (string)o["unit_color"],
                BuildingColor = (string)o["building_color"],
                FilePrefix = (string)o["file_prefix"],
                SoloOnly = (bool?)o["solo_only"] ?? false,
            };
            if (house.DisplayName == null && house.UnitColor == null && house.BuildingColor == null)
            {
                throw new ArgumentException("a house needs a display_name, a unit_color or a building_color");
            }
            return house;
        }

        private static ManifestQuarry ParseQuarry(JObject o)
        {
            int id = Required<int>(o, "id");
            if (id < 12 || id > 255) throw new ArgumentException("ids run from 12 to 255; 0 to 11 are the game's own targets");
            return new ManifestQuarry { Id = id, Name = Required<string>(o, "name") };
        }

        /// <summary>The keys of a house's section that the game or the editor has a meaning for already.</summary>
        private static readonly HashSet<string> houseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Allies", "Credits", "Edge", "IQ", "MaxBuilding", "MaxInfantry", "MaxUnit", "MaxVessel", "PlayerControl", "Side", "TechLevel",
        };

        private static ManifestHouseSwitch ParseHouseSwitch(JObject o)
        {
            string key = Required<string>(o, "key"), label = Required<string>(o, "label").Trim();
            if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) throw new ArgumentException($"key '{key}' must be letters and digits");
            if (houseKeys.Contains(key)) throw new ArgumentException($"key '{key}' is one of a house's own settings");
            if (label.Length == 0) throw new ArgumentException($"key '{key}' needs a label");
            return new ManifestHouseSwitch { Key = key, Label = label, Tip = (string)o["tip"] };
        }

        private static ManifestTheater ParseTheater(JObject o)
        {
            int slot = Required<int>(o, "slot");
            if (slot < 3) throw new ArgumentException("slots 0 to 2 are the game's own theatres");
            ManifestTheater theater = new ManifestTheater { Slot = slot, Name = Required<string>(o, "name") };
            if (o["overlay_art"] is JObject art)
            {
                foreach (var (overlay, value) in art)
                {
                    int variants = Required<int>((JObject)value, "variants");
                    if (variants <= 0) throw new FormatException($"overlay_art {overlay}: variants {variants} must be positive");
                    theater.OverlayArt[overlay] = (Required<string>((JObject)value, "art"), variants);
                }
            }
            return theater;
        }

        /// <summary>Every named entry carries text_id, display_name, or both; neither is an error.</summary>
        private static string TextIdOrDisplayName(JObject o)
        {
            string textId = (string)o["text_id"];
            if (textId == null && (string)o["display_name"] == null)
            {
                throw new FormatException("missing 'text_id' (or 'display_name')");
            }
            return textId;
        }

        private static T Required<T>(JObject o, string key)
        {
            JToken token = Require(o, key);
            return token.ToObject<T>() ?? throw new FormatException($"'{key}' is null");
        }

        private static JToken Require(JObject o, string key)
        {
            JToken token = o[key];
            if (token == null || token.Type == JTokenType.Null) throw new FormatException($"missing '{key}'");
            return token;
        }

        private static ManifestUnitKind ParseKind(string kind) => kind switch
        {
            "vehicle" => ManifestUnitKind.Vehicle,
            "aircraft" => ManifestUnitKind.Aircraft,
            "vessel" => ManifestUnitKind.Vessel,
            _ => throw new FormatException($"unknown kind '{kind}'"),
        };

        private static int ParseZOrder(string zOrder) => zOrder switch
        {
            null or "default" => Globals.ZOrderDefault,
            "paved" => Globals.ZOrderPaved,
            "flat" => Globals.ZOrderFlat,
            _ => throw new FormatException($"unknown z_order '{zOrder}'"),
        };

        /// <summary>Flag names combine by OR; matching is exact against the enum member names.</summary>
        private static T ParseFlags<T>(JToken array) where T : struct, Enum
        {
            int combined = 0;
            if (array == null) return default;
            foreach (JToken token in array)
            {
                string name = (string)token;
                if (!Enum.TryParse(name, ignoreCase: false, out T flag) || !Enum.GetNames<T>().Contains(name))
                {
                    throw new FormatException($"unknown {typeof(T).Name} '{name}'");
                }
                combined |= Convert.ToInt32(flag);
            }
            return (T)Enum.ToObject(typeof(T), combined);
        }
    }
}
