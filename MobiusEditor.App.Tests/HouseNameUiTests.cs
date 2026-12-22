using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusEditor.App.Tests
{
    /// <summary>Every house picker shows a mod's name beside the internal one, and picking it sets the house maps save.</summary>
    public class HouseNameUiTests
    {
        private const string Gdi = "GDI (GoodGuy)", Nod = "Nod (BadGuy)";

        private static MainWindow Open()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", NamingMod.Dir() });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        private static void Click(Window dialog, string button)
        {
            dialog.FindControl<Button>(button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        private static void Pick(Window dialog, string combo, string label)
        {
            ComboBox box = dialog.FindControl<ComboBox>(combo);
            Assert.Contains(label, box.Items.Cast<string>());
            box.SelectedItem = label;
            Dispatcher.UIThread.RunJobs();
        }

        private static string Shown(Window dialog, string combo) => dialog.FindControl<ComboBox>(combo).SelectedItem as string;

        private static string Saved(MainWindow window, string name)
        {
            string path = TestPaths.Output(name);
            window.Document.Save(path);
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("GDI", text);
            Assert.DoesNotContain("Nod (", text);
            return text;
        }

        [AvaloniaFact]
        public void TheToolbarAndThePropertyPanelPickTheHouseBehindTheLabel()
        {
            MainWindow window = Open();
            Assert.Equal("Spain", Shown(window, "HouseCombo"));
            Pick(window, "HouseCombo", Gdi);
            Assert.Equal("GoodGuy", window.Document.PlacementHouse.Name);
            Unit unit = window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit));
            Dispatcher.UIThread.RunJobs();
            Avalonia.Point at = Pump.CellCenter(window, 15, 15);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(unit, window.SelectedObject);
            Assert.Equal(Gdi, Shown(window, "PropHouse"));
            Pick(window, "PropHouse", Nod);
            Assert.Equal("BadGuy", unit.House.Name);
            Assert.Equal(Nod, Shown(window, "PropHouse"));
            Assert.Contains("=BadGuy," + unit.Type.Name, Saved(window, "house-ui-objects.ini"), System.StringComparison.OrdinalIgnoreCase);
        }

        [AvaloniaFact]
        public void MapSettingsShowLabelsAndKeepInternalNames()
        {
            MainWindow window = Open();
            Map map = window.Document.Map;
            MapSettingsWindow dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(map.BasicSection.Player, Shown(dialog, "PlayerCombo"));
            Pick(dialog, "PlayerCombo", Gdi);
            Pick(dialog, "BasePlayerCombo", Nod);
            Pick(dialog, "HouseCombo", Gdi);
            dialog.FindControl<NumericUpDown>("CreditsNud").Value = 77;
            dialog.FindControl<StackPanel>("AlliesPanel").Children.OfType<CheckBox>().Single(c => (string)c.Content == Nod).IsChecked = true;
            Click(dialog, "OkButton");
            Assert.Equal(("GoodGuy", "BadGuy"), (map.BasicSection.Player, map.BasicSection.BasePlayer));
            House good = map.Houses.Single(h => h.Type.Name == "GoodGuy");
            Assert.Equal(77, good.Credits);
            Assert.Contains(map.HouseTypes.Single(h => h.Name == "BadGuy").ID, good.Allies);
            Assert.Contains("Player=GoodGuy", Saved(window, "house-ui-settings.ini"));

            dialog = window.OpenSettingsDialog();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((Gdi, Nod), (Shown(dialog, "PlayerCombo"), Shown(dialog, "BasePlayerCombo")));
            Click(dialog, "CancelButton");
        }

        [AvaloniaFact]
        public void ATeamTakesTheHouseBehindTheLabel()
        {
            MainWindow window = Open();
            TeamTypesWindow dialog = window.OpenTeamsDialog();
            Dispatcher.UIThread.RunJobs();
            Click(dialog, "AddButton");
            Pick(dialog, "HouseCombo", Nod);
            Assert.Equal("BadGuy", dialog.Selected.House.Name);
            Click(dialog, "AddButton");
            Assert.Equal("Spain", Shown(dialog, "HouseCombo"));
            dialog.FindControl<ListBox>("TeamList").SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(Nod, Shown(dialog, "HouseCombo"));
            Click(dialog, "OkButton");
            Assert.Contains(window.Document.Map.TeamTypes, t => t.House.Name == "BadGuy");
        }

        [AvaloniaFact]
        public void ATriggersHouseArgumentSummaryAndFilterUseTheLabel()
        {
            MainWindow window = Open();
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            Click(dialog, "AddButton");
            Assert.Equal(dialog.Selected.House, Shown(dialog, "HouseCombo"));
            Pick(dialog, "HouseCombo", Nod);
            Assert.Equal("BadGuy", dialog.Selected.House);
            Pick(dialog, "Action1Type", RA.ActionTypes.TACTION_WIN);
            Pick(dialog, "Action1Value", Gdi);
            Assert.Equal(window.Document.Map.HouseTypes.Single(h => h.Name == "GoodGuy").ID, dialog.Selected.Action1.Data);
            string summary = dialog.FindControl<TextBlock>("SummaryLabel").Text;
            Assert.StartsWith(Nod, summary);
            Assert.Contains(Gdi, summary);
            ListBox list = dialog.FindControl<ListBox>("TriggerList");
            foreach ((string filter, int count) in new[] { ("nod", 1), ("badguy", 1), ("gdi", 0), ("", 1) })
            {
                dialog.FindControl<TextBox>("FilterBox").Text = filter;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(count, list.Items.Count);
            }
            Click(dialog, "OkButton");
            Assert.Equal("BadGuy", window.Document.Map.Triggers.Single().House);
        }
    }
}
