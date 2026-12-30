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

        [AvaloniaFact]
        public void AnotherMapIsAddedToAConvertedOne()
        {
            string map = Path.Combine(TestPaths.GameDir, "Data/CNCDATA/TIBERIAN_DAWN/COMMUNITY/SCMC0EA.INI");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            ImportWindow convert = null;
            Pump.Until(() => (convert = window.OwnedWindows.OfType<ImportWindow>().FirstOrDefault()) != null, "no offer to convert");
            Assert.False(window.FindControl<Button>("AddMapButton").IsEnabled);
            convert.FindControl<CheckBox>("RoomCheck").IsChecked = true;
            Click(convert, "OkButton");
            Pump.Until(() => (string)convert.FindControl<Button>("CancelButton").Content == "Close", "the conversion did not end");
            convert.Close();
            Assert.Equal(new System.Drawing.Point(1, 1), window.Document.Map.TopLeft);
            Pump.Until(() => window.FindControl<Button>("AddMapButton").IsEnabled, "no way to add a map");
            System.Drawing.Size size = window.Document.Map.Size;

            AddMapWindow add = window.OpenAddMapDialog(map);
            Assert.Contains("experimental", add.Title);
            (int, int) Corner() => ((int)add.FindControl<NumericUpDown>("XNud").Value, (int)add.FindControl<NumericUpDown>("YNud").Value);
            Assert.Equal((1 + size.Width, 1), Corner());
            Pump.Until(() => add.FindControl<Button>("OkButton").IsEnabled, "the search for shared ground did not end");
            // It is the same map, so all of its ground is shared.
            Assert.Equal((1, 1), Corner());
            Assert.Contains("same ground", add.FindControl<TextBlock>("PlaceLabel").Text);
            Click(add, "BottomRightButton");
            Click(add, "MeetingButton");
            Assert.Equal((1, 1), Corner());
            Assert.Contains("Something is there already", add.FindControl<TextBlock>("PlaceLabel").Text);
            Click(add, "BottomRightButton");
            Click(add, "OkButton");
            add.Close();
            Assert.True(add.IsVisible);
            Pump.Until(() => (string)add.FindControl<Button>("CancelButton").Content == "Close", "the adding did not end");
            Assert.StartsWith("Added", add.FindControl<TextBlock>("MessageLabel").Text);
            add.Close();
            Assert.Equal(new System.Drawing.Rectangle(1, 1, 126, 126), window.Document.Map.Bounds);
            Click(window, "UndoButton");
            Assert.Equal(size, window.Document.Map.Size);

            AddMapWindow refused = window.OpenAddMapDialog(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"));
            Pump.Until(() => (string)refused.FindControl<Button>("CancelButton").Content == "Close", "the refusal did not come");
            Assert.StartsWith("This map can't be added", refused.FindControl<TextBlock>("MessageLabel").Text);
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
            window.Document.EditMapSettings(() => window.Document.Map.BasicSection.SoloMission = true);
            Dispatcher.UIThread.RunJobs();
            ListBox waypoints = window.FindControl<ListBox>("WaypointPalette");
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Assert.False(dialog.FindControl<CheckBox>("CoopCheck").IsChecked);
            Assert.Equal(Avalonia.Layout.HorizontalAlignment.Center, dialog.FindControl<Button>("OkButton").HorizontalContentAlignment);
            Assert.Equal("0: 0", waypoints.Items[0]);
            waypoints.SelectedIndex = 5;
            dialog.FindControl<CheckBox>("CoopCheck").IsChecked = true;
            dialog.FindControl<NumericUpDown>("SeatsNud").Value = 3;
            StackPanel seats = dialog.FindControl<StackPanel>("SeatsPanel");
            Assert.Equal(3, seats.Children.Count(c => c.IsVisible));
            ((Grid)seats.Children[1]).Children.OfType<ComboBox>().Single().SelectedItem = "Nod";
            dialog.FindControl<TextBox>("RulesBox").Text = "[E1]\nCost=50\n";
            Click(dialog, "OkButton");
            ICoopMap map = (ICoopMap)window.Document.Plugin;
            Assert.True(map.IsCoopMission);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("0: P0", waypoints.Items[0]);
            Assert.Equal("5: P5", waypoints.SelectedItem);
            Assert.Equal(3, map.CoopSeats.Count());
            Assert.Equal("Nod", map.GetExtraValue("Multi2", "Side"));
            Assert.Equal("50", map.GetExtraValue("E1", "Cost"));
            window.Document.Undo();
            Assert.False(map.IsCoopMission);
        }
    }
}
