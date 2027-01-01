using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MobiusCore.Tests;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusEditor.App.Tests
{
    /// <summary>
    /// The map settings dialog edits the houses, the theme, the movies and the mission flags as
    /// working values: switching houses keeps what was typed, OK commits it all as one undo step,
    /// Cancel leaves the map alone.
    /// </summary>
    public class MapSettingsDialogTests
    {
        private static MainWindow Open()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        private static void Click(Window dialog, string button)
        {
            dialog.FindControl<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        private static RA.House House(MainWindow window, string name) => (RA.House)window.Document.Map.Houses.First(h => h.Type.Name == name);

        [AvaloniaFact]
        public void AnAllianceWithAWholeSideSurvivesOk()
        {
            MainWindow window = Open();
            RA.House spain = House(window, "Spain");
            MobiusEditor.Model.AlliesMask allies = spain.Allies;
            allies.Set(RA.HouseTypes.Allies.ID);
            spain.Allies = allies;
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.FindControl<StackPanel>("AlliesPanel").Children.OfType<CheckBox>().Single(c => (string)c.Content == "Allies").IsChecked);
            Click(dialog, "OkButton");
            Assert.Equal(allies.Value, House(window, "Spain").Allies.Value);
        }

        [AvaloniaFact]
        public void AHouseGivesAllItHasToAnotherInOneUndoStep()
        {
            MainWindow window = Open();
            MobiusEditor.Model.Map map = window.Document.Map;
            MobiusEditor.Model.HouseType spain = House(window, "Spain").Type, turkey = House(window, "Turkey").Type, france = House(window, "France").Type;
            window.Document.PlacementHouse = spain;
            Assert.NotNull(window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit)));
            window.Document.PlacementHouse = france;
            Assert.NotNull(window.Document.PlaceUnit(new System.Drawing.Point(17, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit)));
            MobiusEditor.Shell.HouseContents had = MobiusEditor.Shell.HouseContents.Of(map, spain);
            Assert.True(MobiusEditor.Shell.HouseContents.Of(map, turkey).IsEmpty);

            MapSettingsWindow dialog = window.OpenSettingsDialog();
            ComboBox house = dialog.FindControl<ComboBox>("HouseCombo"), give = dialog.FindControl<ComboBox>("GiveCombo");
            CheckBox settings = dialog.FindControl<CheckBox>("GiveSettingsCheck");
            void Pick(ComboBox combo, string name)
            {
                combo.SelectedItem = combo.Items.Cast<string>().Single(i => i == name || i.EndsWith("(" + name + ")"));
                Dispatcher.UIThread.RunJobs();
            }
            Pick(house, "Spain");
            Assert.Equal("On the map it has: " + had + ".", dialog.FindControl<TextBlock>("HasLabel").Text);
            Assert.Equal(("Nobody", false), (give.SelectedItem, settings.IsEnabled));
            // The settings go along by default only to a house with nothing of its own.
            Pick(give, "France");
            Assert.False(settings.IsChecked);
            Pick(give, "Turkey");
            Assert.True(settings.IsChecked);
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = 4321;
            Pick(house, "France");
            Assert.Equal("Nobody", give.SelectedItem);
            Pick(house, "Spain");
            Assert.Equal((turkey.Label, true), (give.SelectedItem, settings.IsChecked == true));
            Click(dialog, "OkButton");

            Assert.Equal(had, MobiusEditor.Shell.HouseContents.Of(map, turkey));
            Assert.True(MobiusEditor.Shell.HouseContents.Of(map, spain).IsEmpty);
            Assert.Equal(4321, House(window, "Turkey").Credits);
            window.Document.Undo();
            Assert.Equal(had, MobiusEditor.Shell.HouseContents.Of(map, spain));
            Assert.NotEqual(4321, House(window, "Turkey").Credits);
        }

        [AvaloniaFact]
        public void HouseThemeMovieAndFlagEditsCommitAsOneUndoStep()
        {
            MainWindow window = Open();
            RA.BasicSection basic = (RA.BasicSection)window.Document.Map.BasicSection;
            int credits = House(window, "Spain").Credits;
            string theme = basic.Theme;
            bool skip = basic.SkipScore;
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();

            ComboBox houses = dialog.FindControl<ComboBox>("HouseCombo");
            houses.SelectedItem = "Spain";
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = 5000;
            dialog.FindControl<ComboBox>("EdgeCombo").SelectedItem = "West";
            dialog.FindControl<StackPanel>("AlliesPanel").Children.OfType<CheckBox>().Single(c => (string)c.Content == "Greece").IsChecked = true;
            houses.SelectedItem = "Greece";
            Dispatcher.UIThread.RunJobs();
            houses.SelectedItem = "Spain";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(5000, dialog.FindControl<NumericUpDown>("CreditsNud").Value);

            string newTheme = window.Document.Map.ThemeTypes.First(t => t != theme && t != window.Document.Map.ThemeEmpty);
            dialog.FindControl<ComboBox>("ThemeCombo").SelectedItem = newTheme;
            string movie = window.Document.Map.MovieTypes.First(m => m != window.Document.Map.MovieEmpty);
            dialog.FindControl<ComboBox>("WinCombo").SelectedItem = movie;
            dialog.FindControl<CheckBox>("SkipScoreCheck").IsChecked = !skip;
            Assert.Equal(credits, House(window, "Spain").Credits);

            Click(dialog, "OkButton");
            RA.House spain = House(window, "Spain");
            Assert.Equal((5000, "West"), (spain.Credits, spain.Edge));
            Assert.Contains(window.Document.Map.HouseTypes.First(h => h.Name == "Greece").ID, spain.Allies);
            Assert.Equal((newTheme, movie, !skip), (basic.Theme, basic.Win, basic.SkipScore));
            window.Document.Undo();
            Assert.Equal(credits, House(window, "Spain").Credits);
            Assert.Equal((theme, skip), (basic.Theme, basic.SkipScore));
        }

        [AvaloniaFact]
        public void AHouseTheFileSaidNothingAboutIsSavedOnceItIsChanged()
        {
            MainWindow window = Open();
            string[] Saved() => window.Document.Map.Houses.Where(h => h.Enabled).Select(h => h.Type.Name).OrderBy(n => n).ToArray();
            foreach (MobiusEditor.Model.House house in window.Document.Map.Houses) house.Enabled = false;
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            foreach (object name in dialog.FindControl<ComboBox>("HouseCombo").Items)
            {
                dialog.FindControl<ComboBox>("HouseCombo").SelectedItem = name;
                Dispatcher.UIThread.RunJobs();
            }
            Click(dialog, "OkButton");
            Assert.Empty(Saved());

            dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<ComboBox>("HouseCombo").SelectedItem = "Greece";
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = 5000;
            dialog.FindControl<ComboBox>("HouseCombo").SelectedItem = "Spain";
            Dispatcher.UIThread.RunJobs();
            Click(dialog, "OkButton");
            Assert.Equal(new[] { "Greece" }, Saved());
            window.Document.Undo();
            Assert.Empty(Saved());
        }

        [AvaloniaFact]
        public void ChangingAPlayerHouseNobodySitsInAddsNoCoopSeat()
        {
            MainWindow window = Open();
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<CheckBox>("CoopCheck").IsChecked = true;
            dialog.FindControl<NumericUpDown>("SeatsNud").Value = 2;
            Click(dialog, "OkButton");
            dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<ComboBox>("HouseCombo").SelectedItem = "Multi5";
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = 5000;
            Click(dialog, "OkButton");
            Assert.Equal(5000, House(window, "Multi5").Credits);
            Assert.False(House(window, "Multi5").Enabled);
        }

        [AvaloniaTheory]
        [InlineData(true, "Multi1")]
        [InlineData(false, "Greece")]
        public void ASinglePlayersThingsBecomePlayerOnesWhenWanted(bool handOver, string owner)
        {
            MainWindow window = Open();
            window.Document.Map.BasicSection.Player = "Greece";
            window.Document.Map.TeamTypes.Clear();
            window.Document.Map.TeamTypes.Add(new MobiusEditor.Model.TeamType { Name = "help", House = House(window, "Greece").Type });
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            Assert.True(dialog.FindControl<StackPanel>("HandOverPanel").IsVisible);
            Assert.Equal("Player 1 takes over what Greece has", dialog.FindControl<CheckBox>("HandOverCheck").Content);
            dialog.FindControl<CheckBox>("CoopCheck").IsChecked = true;
            dialog.FindControl<CheckBox>("HandOverCheck").IsChecked = handOver;
            Click(dialog, "OkButton");
            Assert.Equal(owner, window.Document.Map.TeamTypes.Single().House.Name);
            dialog = window.OpenSettingsDialog();
            Assert.False(dialog.FindControl<StackPanel>("HandOverPanel").IsVisible);
        }

        [AvaloniaFact]
        public void CancelLeavesTheHousesAlone()
        {
            MainWindow window = Open();
            int credits = House(window, "Greece").Credits;
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<ComboBox>("HouseCombo").SelectedItem = "Greece";
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = credits + 100;
            Click(dialog, "CancelButton");
            Assert.Equal(credits, House(window, "Greece").Credits);
            Assert.False(window.Document.CanUndo);
        }

        [AvaloniaFact]
        public void AMovieTheListDoesNotKnowSurvivesOk()
        {
            MainWindow window = Open();
            window.Document.EditMapSettings(() => window.Document.Map.BasicSection.Lose = "MYMOVIE");
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            Click(dialog, "OkButton");
            Assert.Equal("MYMOVIE", window.Document.Map.BasicSection.Lose);
        }

        [AvaloniaFact]
        public void AModsSwitchIsTickedHouseByHouseAndSavedInTheHousesSection()
        {
            string map = TestPaths.Output("house-switch.ini"), saved = TestPaths.Output("house-switch-saved.ini");
            File.Copy(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), map, true);
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", NamingMod.WithSwitch() });
            window.Show();
            Pump.UntilMapReady(window);
            string[] On()
            {
                window.Document.Save(saved);
                MobiusEditor.Utility.INI ini = new MobiusEditor.Utility.INI();
                ini.Parse(File.ReadAllText(saved));
                return ini.Sections.Where(s => s.TryGetValue("HarvestBoost") == "yes").Select(s => s.Name).ToArray();
            }
            void Tick(string house, bool on)
            {
                MapSettingsWindow dialog = window.OpenSettingsDialog();
                ComboBox combo = dialog.FindControl<ComboBox>("HouseCombo");
                CheckBox box = dialog.FindControl<StackPanel>("SwitchesPanel").Children.OfType<CheckBox>().Single();
                Assert.Equal(("Harvests pay far more", "Only while the computer plays it."), (box.Content, ToolTip.GetTip(box)));
                void Pick(string name) { combo.SelectedItem = name; Dispatcher.UIThread.RunJobs(); }
                Pick("Multi2");
                Assert.False(box.IsEffectivelyEnabled);
                Pick(house);
                Assert.Equal((true, !on), (box.IsEffectivelyEnabled, box.IsChecked));
                box.IsChecked = on;
                Pick("Greece");
                Assert.False(box.IsChecked);
                Pick(house);
                Assert.Equal(on, box.IsChecked);
                Click(dialog, "OkButton");
            }
            Assert.Empty(On());
            Tick("Turkey", true);
            Assert.Equal(new[] { "Turkey" }, On());
            window.Document.Undo();
            Assert.Empty(On());
            window.Document.Redo();
            Tick("Turkey", false);
            Assert.Empty(On());
        }

        [AvaloniaFact]
        public void WithoutAModThatHasOneThereIsNoSwitch()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), "--game", TestPaths.GameDir });
            window.Show();
            Pump.UntilMapReady(window);
            Assert.Empty(window.OpenSettingsDialog().FindControl<StackPanel>("SwitchesPanel").Children);
        }
    }
}
