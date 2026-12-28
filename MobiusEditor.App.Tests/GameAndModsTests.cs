using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MobiusCore.Tests;
using MobiusEditor.App;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Shell;
using Xunit;

namespace MobiusEditor.App.Tests
{
    /// <summary>Starting without a command line, and the dialogs around opening and closing a map.</summary>
    public class GameAndModsTests
    {
        private static void Click(Window window, string button) => window.FindControl<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        [AvaloniaFact]
        public void TheSuggestedModsAreTickedAndChosen()
        {
            ModInfo tf = ModDiscovery.Read(TestPaths.ModDir, "mods");
            ModInfo art = new ModInfo { Name = "Art pack", Version = "1.0", Path = TestPaths.Output("art"), Source = "workshop:1" };
            GameAndModsWindow dialog = new GameAndModsWindow(null, game => game == GameType.RedAlert ? new List<ModInfo> { tf, art } : new List<ModInfo>());
            dialog.Show();
            dialog.FindControl<TextBox>("GameDirBox").Text = TestPaths.Output("");
            Click(dialog, "OkButton");
            Assert.Null(dialog.Result);
            Assert.Contains("folder called Data", dialog.FindControl<TextBlock>("ErrorLabel").Text);
            dialog.FindControl<TextBox>("GameDirBox").Text = TestPaths.GameDir;
            Click(dialog, "OkButton");
            Assert.Equal((TestPaths.GameDir, GameType.RedAlert), (dialog.Result.GameDir, dialog.Result.GameType));
            Assert.Equal(new[] { tf.Path }, dialog.Result.Mods);
        }

        [AvaloniaFact]
        public void TwoCopiesOfAModAreRefusedTogether()
        {
            string copy = TestPaths.Output("tf-copy");
            Directory.CreateDirectory(copy);
            foreach (string file in new[] { "ccmod.json", "mapeditor.json" }) File.Copy(Path.Combine(TestPaths.ModDir, file), Path.Combine(copy, file), true);
            GameAndModsWindow dialog = new GameAndModsWindow(null, game => new List<ModInfo> { ModDiscovery.Read(TestPaths.ModDir, "mods"), ModDiscovery.Read(copy, "workshop:1") });
            dialog.Show();
            dialog.FindControl<TextBox>("GameDirBox").Text = TestPaths.GameDir;
            CheckBox[] rows = dialog.FindControl<StackPanel>("ModsPanel").Children.OfType<CheckBox>().ToArray();
            Assert.Single(rows, r => r.IsChecked == true);
            foreach (CheckBox row in rows) row.IsChecked = true;
            Click(dialog, "OkButton");
            Assert.Null(dialog.Result);
            Assert.Contains("Tick only one", dialog.FindControl<TextBlock>("ErrorLabel").Text);
            rows[1].IsChecked = false;
            Click(dialog, "OkButton");
            Assert.Single(dialog.Result.Mods);
        }

        [AvaloniaFact]
        public void TheKeptChoiceStartsTheEditorWithTheMod()
        {
            string settings = TestPaths.Output("kept/settings.json");
            new EditorChoice { GameDir = TestPaths.GameDir, Mods = new List<string> { TestPaths.ModDir } }.Save(settings);
            MainWindow window = new MainWindow(new string[0], settings);
            window.Show();
            Pump.UntilSessionReady(window);
            Assert.Contains("Tiberian Factions", window.FindControl<TextBlock>("StatusLabel").Text);
            Assert.True(window.FindControl<Button>("OpenButton").IsEnabled);
            Assert.Contains(window.Document.Session.ModManifests, m => m.Theaters.Count > 0);
        }

        [AvaloniaFact]
        public void ATiberianDawnMapIsOfferedForConversion()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.GameDir, "Data/CNCDATA/TIBERIAN_DAWN/COMMUNITY/SCMC0EA.INI"), "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            ImportWindow dialog = null;
            Pump.Until(() => (dialog = window.OwnedWindows.OfType<ImportWindow>().FirstOrDefault()) != null, "no offer to convert");
            dialog.FindControl<RadioButton>("NodRadio").IsChecked = true;
            Click(dialog, "OkButton");
            Pump.Until(() => (string)dialog.FindControl<Button>("CancelButton").Content == "Close", "the conversion did not end");
            Assert.StartsWith("Converted", dialog.FindControl<TextBlock>("MessageLabel").Text);
            Assert.True(window.Document.Map.Theater.IsModTheater);
            Assert.True(window.Document.HasUnsavedChanges);
        }

        [AvaloniaTheory]
        [InlineData(true, new[] { "Temperate", "Snow", "Interior", "Desert", "TDTemperate", "Winter" })]
        [InlineData(false, new[] { "Temperate", "Snow", "Interior" })]
        public void ANewMapCanUseTheGamesTheatresAndTheLoadedMods(bool withMod, string[] expected)
        {
            MainWindow window = new MainWindow(withMod ? new[] { "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir } : new[] { "--game", TestPaths.GameDir });
            window.Show();
            Pump.UntilSessionReady(window);
            Assert.Equal(expected.OrderBy(t => t), window.OpenNewMapDialog().FindControl<ListBox>("TheaterList").Items.Cast<string>().OrderBy(t => t));
        }

        [AvaloniaFact]
        public void ClosingWithUnsavedWorkAsksFirst()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), "--game", TestPaths.GameDir });
            window.Show();
            Pump.UntilMapReady(window);
            window.Document.EditMapSettings(() => window.Document.Map.BasicSection.Name = "Changed");
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsVisible);
            Click(window.OwnedWindows.OfType<DiscardWindow>().Single(), "KeepButton");
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.IsVisible);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Click(window.OwnedWindows.OfType<DiscardWindow>().Single(), "DiscardButton");
            Dispatcher.UIThread.RunJobs();
            Assert.False(window.IsVisible);
        }

        [AvaloniaFact]
        public void TheSettingsMakeACoopMissionAndKeepItsRules()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), "--game", TestPaths.GameDir });
            window.Show();
            Pump.UntilMapReady(window);
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Assert.False(dialog.FindControl<CheckBox>("CoopCheck").IsChecked);
            dialog.FindControl<CheckBox>("CoopCheck").IsChecked = true;
            dialog.FindControl<NumericUpDown>("SeatsNud").Value = 3;
            StackPanel seats = dialog.FindControl<StackPanel>("SeatsPanel");
            Assert.Equal(3, seats.Children.Count(c => c.IsVisible));
            ((Grid)seats.Children[1]).Children.OfType<ComboBox>().Single().SelectedItem = "Nod";
            dialog.FindControl<TextBox>("RulesBox").Text = "[E1]\nCost=50\n";
            Click(dialog, "OkButton");
            ICoopMap map = (ICoopMap)window.Document.Plugin;
            Assert.True(map.IsCoopMission);
            Assert.Equal(3, map.CoopSeats.Count());
            Assert.Equal("Nod", map.GetExtraValue("Multi2", "Side"));
            Assert.Equal("50", map.GetExtraValue("E1", "Cost"));
            window.Document.Undo();
            Assert.False(map.IsCoopMission);
        }
    }
}
