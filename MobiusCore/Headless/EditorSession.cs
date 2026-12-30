using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Headless
{
    /// <summary>
    /// The editor core brought up without a display: one game install plus an ordered list of
    /// mod folders (last wins, as the game resolves them). Loads maps into plugins that can be
    /// queried, rendered and saved.
    /// </summary>
    public sealed class EditorSession : IDisposable
    {
        public string GameDir { get; }
        public GameType GameType { get; }
        public IReadOnlyList<string> ModDirs { get; }
        /// <summary>Type manifests of the mods that ship one for this session's game, in mod order.</summary>
        public IReadOnlyList<ModManifest> ModManifests { get; }
        /// <summary>Problems reading the mods' mapeditor.json files; also appended to every Load's errors.</summary>
        public IReadOnlyList<string> ManifestLoadWarnings { get; }
        public MegafileManager Archives { get; }
        public GameInfo GameInfo { get; }
        private readonly Dictionary<TheaterType, TilesetManager> tilesets = new Dictionary<TheaterType, TilesetManager>();
        private readonly TeamColorManager teamColors;
        private readonly GameTextManager gameText;

        public EditorSession(string gameDir, IEnumerable<string> modDirs) : this(gameDir, GameType.RedAlert, modDirs) { }

        public EditorSession(string gameDir, GameType gameType, IEnumerable<string> modDirs)
        {
            GameDir = gameDir ?? throw new ArgumentNullException(nameof(gameDir));
            GameType = gameType;
            GameInfo = GameTypeFactory.GetGameInfos().FirstOrDefault(g => g != null && g.GameType == gameType) ?? throw new ArgumentException("Unsupported game " + gameType);
            bool hasData = Directory.Exists(gameDir) && Directory.EnumerateDirectories(gameDir).Any(d => string.Equals(Path.GetFileName(d), "DATA", StringComparison.OrdinalIgnoreCase));
            if (!hasData) throw new DirectoryNotFoundException("Not a C&C Remastered install (no DATA folder): " + gameDir);
            ModDirs = (modDirs ?? Enumerable.Empty<string>()).ToList();
            List<ModManifest> manifests = new List<ModManifest>();
            List<string> manifestWarnings = new List<string>();
            manifestGame = gameType == GameType.TiberianDawn ? "TD" : gameType == GameType.RedAlert ? "RA" : gameType.ToString();
            foreach (string dir in ModDirs)
            {
                ModInfo mod = ModDiscovery.Read(dir);
                if (mod?.EditorManifestPath == null) continue;
                ModManifest manifest = ModManifest.Load(mod.EditorManifestPath, mod.Name, manifestWarnings);
                if (manifest == null) continue;
                if (!string.Equals(manifest.GameType, manifestGame, StringComparison.OrdinalIgnoreCase))
                {
                    manifestWarnings.Add($"{mod.Name}: {ModManifest.FileName} is for {manifest.GameType}, this session is {manifestGame}; ignoring it.");
                    continue;
                }
                List<string> slotTilesets = LauncherTheaterTilesets(dir, mod.Name, manifestWarnings);
                foreach (ManifestTheater theater in manifest.Theaters)
                {
                    theater.Tileset = theater.Slot < slotTilesets.Count && slotTilesets[theater.Slot].Length > 0 ? slotTilesets[theater.Slot] : null;
                    if (theater.Tileset == null) manifestWarnings.Add($"{mod.Name}: theater {theater.Name} names slot {theater.Slot}, which the mod's {LauncherConstantsFile} gives no tileset; ignoring it.");
                }
                manifests.Add(manifest);
            }
            ModManifests = manifests;
            ManifestLoadWarnings = manifestWarnings;
            Globals.TheModManifests[manifestGame] = manifests;
            Dictionary<GameType, string[]> modPaths = new Dictionary<GameType, string[]> { { gameType, ModDirs.ToArray() } };
            Dictionary<GameType, string> gameFolders = new Dictionary<GameType, string>();
            GameInfo[] infos = GameTypeFactory.GetGameInfos();
            foreach (GameInfo gi in infos.Where(g => g != null)) gameFolders[gi.GameType] = gi.ClassicFolderRemasterData;
            Archives = new MegafileManager(Path.Combine(gameDir, "DATA"), gameDir, modPaths, null, gameFolders);
            foreach (string meg in GameInfo.RemasterMegFiles) Archives.LoadArchive(meg);
            Archives.LoadArchive(TilePatchTexturesMeg);
            // A mod's DLL mounts archives of its own; one named like a game archive would replace that archive instead.
            HashSet<string> gameMegs = new HashSet<string>(Directory.EnumerateFiles(DataFolder(gameDir)).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
            foreach (string dir in ModDirs)
            {
                string data = Directory.Exists(dir) ? DataFolder(dir) : null;
                if (data == null) continue;
                foreach (string meg in Directory.EnumerateFiles(data, "*.*").Where(f => f.EndsWith(".MEG", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    if (!gameMegs.Contains(Path.GetFileName(meg))) Archives.LoadArchive(Path.GetFullPath(meg));
                }
            }
            List<string> loadErrors = new List<string>(), fileLoadErrors = new List<string>();
            foreach (GameInfo gi in infos.Where(g => g != null)) gi.InitClassicFiles(Archives.ClassicFileManager, loadErrors, fileLoadErrors, true);
            Globals.TheArchiveManager = Archives;
            Globals.TheShapeCacheManager = new ShapeCacheManager();
            Globals.TheTeamColorManager = teamColors = new TeamColorManager(Archives);
            Globals.TheGameTextManager = gameText = new GameTextManager(Archives, String.Format(Globals.GameTextFilenameFormat, "EN-US"));
            // The Remaster's master text misses strings the editor names things with (gems,
            // tiberium, civilian buildings…); without these additions those types show their
            // raw TEXT_ keys.
            gameText.AddMissing = StartupLoader.AddMissingRemasterText;
            gameText.Reset(gameType);
        }

        /// <summary>The theater a map file declares, read before the plugin exists because the managers must be pointed at it first.</summary>
        /// <summary>The map file's NewINIFormat, or 0 when it has none.</summary>
        public static int PeekIniFormat(string mapPath)
        {
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(mapPath), @"(?im)^\s*NewINIFormat\s*=\s*(\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out int format) ? format : 0;
        }

        /// <summary>The game's theatres and those this session's mods add, whichever session was used last.</summary>
        public TheaterType[] Theaters()
        {
            Globals.TheModManifests[manifestGame] = ModManifests;
            return GameInfo.AllTheaters.ToArray();
        }

        public TheaterType PeekTheater(string mapPath)
        {
            string text = File.ReadAllText(mapPath);
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(text, @"(?im)^\s*Theater\s*=\s*([A-Za-z]+)");
            TheaterType[] theaters = Theaters();
            if (m.Success)
            {
                TheaterType found = theaters.FirstOrDefault(t => string.Equals(t.Name, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            return theaters[0];
        }

        /// <summary>The classic TD/RA .bin terrain file beside an .ini, whatever its case; null when absent.</summary>
        private static string SiblingBin(string mapPath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(mapPath));
            string stem = Path.GetFileNameWithoutExtension(mapPath);
            return Directory.EnumerateFiles(dir).FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), stem, StringComparison.OrdinalIgnoreCase) && string.Equals(Path.GetExtension(f), ".bin", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Points the process globals and tileset manager at a theater — the loading session
        /// owns the globals, which a session for the other game may have claimed since this
        /// session's ctor ran.
        /// </summary>
        private readonly string manifestGame;

        private const string LauncherConstantsFile = "GameConstants_Mod.xml";

        /// <summary>The launcher's terrain tileset per Red Alert theatre slot (CNCRATheaterTilesets in the mod's Data/XML/GameConstants_Mod.xml); empty when the mod sets none.</summary>
        private static List<string> LauncherTheaterTilesets(string modDir, string modName, List<string> warnings)
        {
            string data = Directory.Exists(modDir) ? DataFolder(modDir) : null;
            string xmlDir = data == null ? null : Directory.EnumerateDirectories(data).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "XML", StringComparison.OrdinalIgnoreCase));
            string file = xmlDir == null ? null : Directory.EnumerateFiles(xmlDir).FirstOrDefault(f => string.Equals(Path.GetFileName(f), LauncherConstantsFile, StringComparison.OrdinalIgnoreCase));
            if (file == null) return new List<string>();
            try
            {
                System.Xml.Linq.XElement slots = System.Xml.Linq.XDocument.Load(file).Descendants().FirstOrDefault(e => e.Name.LocalName == "CNCRATheaterTilesets");
                return slots?.Elements().Where(e => e.Name.LocalName == "Tileset").Select(e => e.Value.Trim()).ToList() ?? new List<string>();
            }
            catch (System.Xml.XmlException e)
            {
                warnings.Add($"{modName}: cannot read {LauncherConstantsFile}: {e.Message}");
                return new List<string>();
            }
        }

        private static string DataFolder(string root) =>
            Directory.EnumerateDirectories(root).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "DATA", StringComparison.OrdinalIgnoreCase));
        private const string TilePatchTexturesMeg = "TEXTURES_PATCHES_SRGB.MEG";

        /// <summary>Points the shared archive, tileset and text managers at this session and a theatre.</summary>
        public void Claim(TheaterType theater) => PrepareTheater(theater);

        private void PrepareTheater(TheaterType theater)
        {
            Globals.TheArchiveManager = Archives;
            Globals.TheModManifests[manifestGame] = ModManifests;
            Globals.TheTeamColorManager = teamColors;
            Globals.TheGameTextManager = gameText;
            Archives.Reset(GameType, theater);
            if (!tilesets.TryGetValue(theater, out TilesetManager manager))
            {
                manager = new TilesetManager(Archives, Globals.TilesetsXMLPath, Globals.TexturesPath);
                manager.Reset(GameType, theater);
                tilesets[theater] = manager;
            }
            Globals.TheTilesetManager = manager;
            foreach (TheaterType t in GameInfo.AllTheaters) t.IsRemasterTilesetFound = manager.TilesetExists(t.MainTileset);
        }

        /// <summary>Creates a fresh empty map in the given theater (the game's first when null).</summary>
        /// <summary>The first loaded mod whose manifest declares the 256 grid; null when none does.</summary>
        public string BigGridMod => ModManifests.FirstOrDefault(m => m.DeclaresBigGrid)?.ModName;

        /// <summary>A fresh empty map; the 256 grid only when a loaded mod declares it.</summary>
        public IGamePlugin New(string theaterName, out string[] errors, bool bigGrid = false)
        {
            if (bigGrid && BigGridMod == null) throw new InvalidOperationException("no loaded mod declares the 256 grid (a \"map\" section in its mapeditor.json)");
            TheaterType[] theaters = Theaters();
            TheaterType theater = theaters.FirstOrDefault(t => t.Name.Equals(theaterName ?? "", StringComparison.OrdinalIgnoreCase)) ?? theaters[0];
            PrepareTheater(theater);
            IGamePlugin plugin = GameInfo.CreatePlugin(false, true, bigGrid ? RedAlert.Constants.BigGridIniFormat : 0);
            IEnumerable<string> initErrors = InitializePlugin(plugin);
            plugin.New(theater.Name);
            errors = ManifestLoadWarnings.Concat(initErrors).ToArray();
            return plugin;
        }

        /// <summary>
        /// The GUI editor's LoadNewPlugin sequence between plugin creation and map load:
        /// Initialize reads the game's base rules layers and the team-color set — without it
        /// every unit and building renders unremapped and rule-derived stats stay at their
        /// table defaults. Flag colors resolve against the loaded team colors.
        /// </summary>
        private static IEnumerable<string> InitializePlugin(IGamePlugin plugin)
        {
            List<string> errors = plugin.Initialize().ToList();
            plugin.Map.FlagColors = plugin.GetFlagColors();
            return errors;
        }

        /// <summary>The game a map file is for, as far as this session's game leaves a choice.</summary>
        public GameType GameOf(string mapPath)
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(mapPath));
            bool redAlertMap = RedAlert.GamePluginRA.CheckForRAMap(ini);
            if (GameType != GameType.RedAlert) return redAlertMap ? GameType.RedAlert : GameType;
            return !redAlertMap && !INITools.CheckForIniInfo(ini, "MapPack") && SiblingBin(mapPath) != null ? GameType.TiberianDawn : GameType;
        }

        /// <summary>A map read as the other game's loses most of its content, so it isn't opened at all.</summary>
        private void RefuseOtherGame(string mapPath)
        {
            GameType game = GameOf(mapPath);
            if (game == GameType) return;
            bool redAlert = game == GameType.RedAlert;
            throw new OtherGameMapException(Path.GetFileName(mapPath) + (redAlert ? " is a Red Alert map; start with --game-type RA to open it." : " is a Tiberian Dawn map; start with --game-type TD to open it."), game);
        }

        /// <summary>Lets go of the archives and of every picture drawn from them; the maps it opened can't be drawn after that.</summary>
        public void Dispose()
        {
            foreach (TilesetManager manager in tilesets.Values) manager.Dispose();
            tilesets.Clear();
            Archives.Dispose();
        }

        /// <summary>Loads a map, pointing the archive and tileset managers at its theater first.</summary>
        public IGamePlugin Load(string mapPath, out string[] errors)
        {
            if (!File.Exists(mapPath)) throw new FileNotFoundException("Map not found: " + mapPath, mapPath);
            RefuseOtherGame(mapPath);
            PrepareTheater(PeekTheater(mapPath));
            FileType ft = FileType.INI;
            string binPath = GameType == GameType.RedAlert ? null : SiblingBin(mapPath);
            byte[] binContent = binPath == null ? null : File.ReadAllBytes(binPath);
            // Classic TD terrain is 64x64 (8 KiB of cells); the editor's 128x128 "megamap" .bin is four times that.
            bool megaMap = GameType == GameType.RedAlert || (binContent != null && binContent.Length >= 128 * 128 * 2);
            IGamePlugin plugin = GameInfo.CreatePlugin(false, megaMap, PeekIniFormat(mapPath));
            IEnumerable<string> initErrors = InitializePlugin(plugin);
            errors = ManifestLoadWarnings.Concat(initErrors)
                .Concat(plugin.Load(mapPath, mapPath, File.ReadAllBytes(mapPath), binPath, binContent, ref ft)).ToArray();
            plugin.Map.TilePatches = TilePatchIndex.Load(Archives, GameType == GameType.TiberianDawn ? "TD" : "RA", Path.GetFileNameWithoutExtension(mapPath));
            return plugin;
        }
    }
}
