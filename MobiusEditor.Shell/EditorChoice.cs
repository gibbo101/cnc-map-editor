using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Newtonsoft.Json;

namespace MobiusEditor.Shell
{
    /// <summary>Which game install, game and mods the editor works with; kept between runs.</summary>
    public sealed class EditorChoice
    {
        public string GameDir { get; set; }
        public GameType GameType { get; set; } = GameType.RedAlert;
        public List<string> Mods { get; set; } = new List<string>();
        [JsonIgnore]
        public string MapPath { get; set; }

        public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "cncmap-editor", "settings.json");

        /// <summary>The choice the command line makes; <paramref name="complete"/> is false when it names at most a map.</summary>
        public static EditorChoice FromArguments(string[] args, out bool complete)
        {
            EditorChoice choice = new EditorChoice();
            complete = false;
            for (int i = 0; i < args.Length; i++)
            {
                bool hasValue = i + 1 < args.Length;
                if (args[i] == "--game" && hasValue) { choice.GameDir = args[++i]; complete = true; }
                else if (args[i] == "--mod" && hasValue) { choice.Mods.Add(args[++i]); complete = true; }
                else if (args[i] == "--game-type" && hasValue)
                {
                    string name = args[++i].ToUpperInvariant();
                    if (name != "RA" && name != "TD") throw new ArgumentException("Unknown --game-type " + name + " (RA or TD).");
                    choice.GameType = name == "TD" ? GameType.TiberianDawn : GameType.RedAlert;
                    complete = true;
                }
                else if (!args[i].StartsWith("--") && File.Exists(args[i])) choice.MapPath = args[i];
            }
            return choice;
        }

        /// <summary>The kept choice, without mods that are no longer installed; null when there is none to use.</summary>
        public static EditorChoice Load(string file)
        {
            try
            {
                EditorChoice choice = File.Exists(file) ? JsonConvert.DeserializeObject<EditorChoice>(File.ReadAllText(file)) : null;
                if (choice?.GameDir == null || !Directory.Exists(choice.GameDir)) return null;
                choice.Mods = (choice.Mods ?? new List<string>()).Where(m => ModDiscovery.Read(m) != null).ToList();
                return choice;
            }
            catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException) { return null; }
        }

        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, JsonConvert.SerializeObject(this, Formatting.Indented));
        }

        public static string FindGame() => SteamAssist.TryGetSteamGameFolder(MobiusEditor.Program.RemasterSteamId, "TiberianDawn.dll", "RedAlert.dll");

        /// <summary>The installed mods of a game, those that teach the editor their types first.</summary>
        public static List<ModInfo> InstalledMods(GameType gameType)
        {
            string game = gameType == GameType.TiberianDawn ? "TD" : "RA";
            string root = ModDiscovery.DefaultModsRoot(MobiusEditor.Program.RemasterSteamId);
            IEnumerable<ModInfo> own = root == null ? Enumerable.Empty<ModInfo>() : ModDiscovery.Scan(root, game);
            return Ordered(own.Concat(ModDiscovery.ScanWorkshop(MobiusEditor.Program.RemasterSteamId, game)));
        }

        public static List<ModInfo> Ordered(IEnumerable<ModInfo> mods) =>
            mods.OrderBy(m => m.EditorManifestPath == null).ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>The mods to start with when nothing is chosen yet: those that teach the editor types, the newest where several define the same ones, and of the same version the release.</summary>
        public static List<string> Suggested(IEnumerable<ModInfo> mods)
        {
            List<ModInfo> suggested = new List<ModInfo>();
            foreach (ModInfo mod in mods.Where(m => m.EditorManifestPath != null).OrderByDescending(m => Version.TryParse(m.Version, out Version v) ? v : new Version(0, 0)).ThenBy(m => m.Name.Contains("beta", StringComparison.OrdinalIgnoreCase)))
            {
                if (Clash(suggested.Append(mod)) == null) suggested.Add(mod);
            }
            return suggested.Select(m => m.Path).ToList();
        }

        /// <summary>The names of two mods that define a building, unit or soldier of the same name and so can't be edited for together; null when none do.</summary>
        public static (string, string)? Clash(IEnumerable<ModInfo> mods)
        {
            Dictionary<string, string> definedBy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModInfo mod in mods.Where(m => m.EditorManifestPath != null))
            {
                ModManifest manifest = ModManifest.Load(mod.EditorManifestPath, mod.Name, new List<string>());
                if (manifest == null) continue;
                foreach (string type in manifest.Buildings.Select(b => b.Name).Concat(manifest.Units.Select(u => u.Name)).Concat(manifest.Infantry.Select(i => i.Name)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!definedBy.TryAdd(type, mod.Name)) return (definedBy[type], mod.Name);
                }
            }
            return null;
        }

        /// <summary>The folder the lobby lists a player's own maps from; null when the game hasn't made its folders yet.</summary>
        public static string CustomMapsFolder(GameType gameType)
        {
            string mods = ModDiscovery.DefaultModsRoot(MobiusEditor.Program.RemasterSteamId);
            string documents = mods == null ? null : Path.GetDirectoryName(mods);
            return documents == null || !Directory.Exists(documents) ? null : Path.Combine(documents, "Local_Custom_Maps", gameType == GameType.TiberianDawn ? "Tiberian_Dawn" : "Red_Alert");
        }
    }
}
