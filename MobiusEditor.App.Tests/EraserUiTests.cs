using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.App.Tests
{
    /// <summary>The Eraser and the Delete key work on what is clicked, whichever tab is open.</summary>
    public class EraserUiTests
    {
        private static readonly System.Drawing.Point At = new System.Drawing.Point(15, 15);

        private static MainWindow Open()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        private static void Click(MainWindow window, System.Drawing.Point cell)
        {
            Point at = Pump.CellCenter(window, cell.X, cell.Y);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        private static void Press(MainWindow window, PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        private static Infantry Soldier(MainWindow window)
        {
            Infantry man = window.Document.PlaceInfantry(At, window.Document.AvailableInfantry().Single(t => t.Name == "e1"));
            Dispatcher.UIThread.RunJobs();
            return man;
        }

        [AvaloniaFact]
        public void TheEraserTakesASoldierFromAnyTabAndSparesTheGround()
        {
            MainWindow window = Open();
            TabControl tabs = window.FindControl<TabControl>("ToolTabs");
            window.Document.PlaceTemplate(At, window.Document.Map.TemplateTypes.Single(t => t.Name == "sh09"));
            Template ground = window.Document.Map.Templates[At];
            Assert.NotNull(ground);
            for (int tab = 0; tab < tabs.Items.Count; tab++)
            {
                tabs.SelectedIndex = tab;
                Infantry man = Soldier(window);
                Pump.EraseClick(window, Pump.CellCenter(window, At.X, At.Y));
                Assert.False(window.Document.IsObjectOnMap(man), "tab " + tab);
                Pump.EraseClick(window, Pump.CellCenter(window, At.X, At.Y));
                Assert.Same(ground, window.Document.Map.Templates[At]);
            }
        }

        [AvaloniaFact]
        public void TheRedBoxCoversTheWholeBuildingThatWouldGo()
        {
            MainWindow window = Open();
            Assert.NotNull(window.Document.PlaceBuilding(At, window.Document.AvailableBuildings().Single(b => b.Name == "powr")));
            window.FindControl<Avalonia.Controls.Primitives.ToggleButton>("EraserButton").IsChecked = true;
            window.MouseMove(Pump.CellCenter(window, At.X + 1, At.Y + 1));
            Dispatcher.UIThread.RunJobs();
            Border box = window.FindControl<Border>("GhostBorder");
            int tile = window.Document.TileSize.Width;
            Assert.True(box.IsVisible);
            Assert.Equal((At.X * tile, At.Y * tile, 2 * tile, 2 * tile), ((int)box.Margin.Left, (int)box.Margin.Top, (int)box.Width, (int)box.Height));
        }

        [AvaloniaFact]
        public void DeleteRemovesTheSelectedObject()
        {
            MainWindow window = Open();
            Infantry man = Soldier(window);
            Click(window, At);
            Assert.Same(man, window.SelectedObject);
            Press(window, PhysicalKey.Delete);
            Assert.False(window.Document.IsObjectOnMap(man));
            Assert.Null(window.SelectedObject);
            Assert.False(window.FindControl<StackPanel>("PropertiesPanel").IsVisible);
            window.Document.Undo();
            Assert.True(window.Document.IsObjectOnMap(man));
            Press(window, PhysicalKey.Delete);
            Assert.True(window.Document.IsObjectOnMap(man));
        }

        [AvaloniaFact]
        public void DeleteWorksAfterPickingInTheListsButNotWhileTyping()
        {
            MainWindow window = Open();
            Infantry man = Soldier(window);
            Click(window, At);
            window.FindControl<TextBox>("PaletteSearch").Focus();
            Press(window, PhysicalKey.Delete);
            Assert.True(window.Document.IsObjectOnMap(man));
            window.FindControl<ComboBox>("PropMission").Focus();
            Press(window, PhysicalKey.Delete);
            Assert.False(window.Document.IsObjectOnMap(man));
        }

        [AvaloniaFact]
        public void TheTypeBoxSwapsASoldierAndHidesForBuildings()
        {
            MainWindow window = Open();
            Infantry man = Soldier(window);
            Click(window, At);
            ComboBox types = window.FindControl<ComboBox>("PropType");
            StackPanel row = window.FindControl<StackPanel>("PropTypeRow");
            Assert.True(row.IsVisible);
            InfantryType grenadier = window.Document.AvailableInfantry().Single(t => t.Name == "e2");
            types.SelectedIndex = MobiusEditor.Shell.ObjectPropertiesPresenter.For(window.Document.Plugin, man).Types.IndexOf(grenadier);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("e2", man.Type.Name);
            Assert.Same(man, window.SelectedObject);

            Building power = window.Document.PlaceBuilding(new System.Drawing.Point(20, 20), window.Document.AvailableBuildings().Single(b => b.Name == "powr"));
            Assert.NotNull(power);
            Dispatcher.UIThread.RunJobs();
            Click(window, new System.Drawing.Point(20, 20));
            Assert.Same(power, window.SelectedObject);
            Assert.False(row.IsVisible);
        }
    }
}
