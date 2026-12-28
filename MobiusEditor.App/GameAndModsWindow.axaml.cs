using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MobiusEditor.Headless;
using MobiusEditor.Model;
using MobiusEditor.Shell;

namespace MobiusEditor.App
{
    /// <summary>Picks the game install, the game and the mods; Result is the choice after OK, null after Cancel.</summary>
    public partial class GameAndModsWindow : Window
    {
        private static readonly (string Label, GameType Game)[] Games = { ("Red Alert", GameType.RedAlert), ("Tiberian Dawn", GameType.TiberianDawn) };
        private readonly Func<GameType, List<ModInfo>> installedMods;
        private List<ModInfo> mods = new List<ModInfo>();

        public EditorChoice Result { get; private set; }

        public GameAndModsWindow() { InitializeComponent(); }

        /// <summary>Opens on the current choice, or with none on the game Steam has and the mods that teach the editor their types.</summary>
        public GameAndModsWindow(EditorChoice current, Func<GameType, List<ModInfo>> installedMods = null) : this()
        {
            this.installedMods = installedMods ?? EditorChoice.InstalledMods;
            GameDirBox.Text = current?.GameDir ?? EditorChoice.FindGame();
            GameCombo.ItemsSource = Games.Select(g => g.Label).ToList();
            GameCombo.SelectedIndex = Math.Max(0, Array.FindIndex(Games, g => g.Game == (current?.GameType ?? GameType.RedAlert)));
            GameCombo.SelectionChanged += (s, e) => ListMods(null);
            ListMods(current?.Mods);
            BrowseButton.Click += async (s, e) => GameDirBox.Text = await PickFolder("The C&C Remastered folder") ?? GameDirBox.Text;
            AddModButton.Click += async (s, e) => { if (await PickFolder("The mod's folder, with its ccmod.json") is string folder) AddMod(folder); };
            OkButton.Click += (s, e) => Accept();
            CancelButton.Click += (s, e) => Close();
        }

        private GameType SelectedGame => Games[Math.Max(0, GameCombo.SelectedIndex)].Game;

        /// <summary>Lists the installed mods and ticks the chosen ones; null ticks the suggested ones.</summary>
        private void ListMods(List<string> chosen)
        {
            mods = installedMods(SelectedGame);
            List<string> ticked = chosen ?? EditorChoice.Suggested(mods);
            mods.InsertRange(0, ticked.Where(t => mods.All(m => !SamePath(m.Path, t))).Select(t => ModDiscovery.Read(t)).Where(m => m != null));
            ModsPanel.Children.Clear();
            foreach (ModInfo mod in mods) AddRow(mod, ticked.Any(t => SamePath(mod.Path, t)));
            ModsHint.Text = mods.Count == 0 ? "No mods found for this game. Subscribe to one in the Steam Workshop, or add its folder."
                : "Tick the mods your map is for. Those marked ★ bring their own buildings and units into the editor.";
        }

        private void AddRow(ModInfo mod, bool ticked) => ModsPanel.Children.Add(new CheckBox
        {
            Content = (mod.EditorManifestPath != null ? "★ " : "") + mod.Name + " " + mod.Version + (mod.Source.StartsWith("workshop") ? "  (Workshop)" : "  (Mods folder)"),
            Tag = mod.Path, IsChecked = ticked,
        });

        public void AddMod(string folder)
        {
            ModInfo mod = ModDiscovery.Read(folder);
            string game = SelectedGame == GameType.TiberianDawn ? "TD" : "RA";
            if (mod == null) { ErrorLabel.Text = "That folder has no ccmod.json, so it isn't a mod."; return; }
            if (!string.Equals(mod.GameType, game, StringComparison.OrdinalIgnoreCase)) { ErrorLabel.Text = mod.Name + " is a mod for the other game."; return; }
            ErrorLabel.Text = null;
            CheckBox known = ModsPanel.Children.OfType<CheckBox>().FirstOrDefault(c => SamePath((string)c.Tag, mod.Path));
            if (known != null) known.IsChecked = true;
            else AddRow(mod, true);
        }

        private void Accept()
        {
            string game = GameDirBox.Text?.Trim();
            if (string.IsNullOrEmpty(game) || !Directory.Exists(game) || !Directory.EnumerateDirectories(game).Any(d => Path.GetFileName(d).Equals("DATA", StringComparison.OrdinalIgnoreCase)))
            {
                ErrorLabel.Text = "Choose the folder C&C Remastered is installed in; it holds a folder called Data.";
                return;
            }
            List<string> chosen = ModsPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
            if (EditorChoice.Clash(chosen.Select(c => ModDiscovery.Read(c)).Where(m => m != null)) is (string one, string other))
            {
                ErrorLabel.Text = one + " and " + other + " define the same buildings and units. Tick only one of them.";
                return;
            }
            Result = new EditorChoice { GameDir = game, GameType = SelectedGame, Mods = chosen };
            Close();
        }

        private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        private async Task<string> PickFolder(string title) =>
            (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();
    }
}
