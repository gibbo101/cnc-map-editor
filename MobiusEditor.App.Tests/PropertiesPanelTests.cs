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
    /// <summary>
    /// The properties panel: a brushless click selects the object under the cell, the panel
    /// shows the fields the fork's rules allow for it, each change is one undo step, and the
    /// panel drops the selection when undo retires the object. Semantics live in the Shell
    /// presenter and document; these tests pin the wiring.
    /// </summary>
    public class PropertiesPanelTests
    {
        private static MainWindow Open()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        private static Point CellCenter(MainWindow window, int cellX, int cellY) => Pump.CellCenter(window, cellX, cellY);

        private static void Click(MainWindow window, Point at, MouseButton button)
        {
            window.MouseDown(at, button);
            window.MouseUp(at, button);
            Dispatcher.UIThread.RunJobs();
        }

        [AvaloniaTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void ANewMapsSizeIsTheOneChosenFromTheList(bool withMod)
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            string[] args = { map, "--game", TestPaths.GameDir };
            MainWindow window = new MainWindow(withMod ? args.Concat(new[] { "--mod", TestPaths.ModDir }).ToArray() : args);
            window.Show();
            Pump.UntilMapReady(window);
            NewMapWindow dialog = window.OpenNewMapDialog();
            Dispatcher.UIThread.RunJobs();
            ComboBox sizes = dialog.FindControl<ComboBox>("SizePreset");
            foreach (string label in sizes.Items.Cast<string>().Reverse())
            {
                sizes.SelectedItem = label;
                Dispatcher.UIThread.RunJobs();
                decimal? width = dialog.FindControl<NumericUpDown>("WidthNud").Value;
                Assert.Contains("(" + width + " × " + width + ")", label);
            }
        }

        [AvaloniaFact]
        public void NewMapDialogCreatesAFreshMapInTheChosenTheater()
        {
            MainWindow window = Open();
            NewMapWindow dialog = window.OpenNewMapDialog();
            Dispatcher.UIThread.RunJobs();
            ListBox theaters = dialog.FindControl<ListBox>("TheaterList");
            theaters.SelectedItem = theaters.Items.Cast<string>().First(t => t == "Snow");
            dialog.FindControl<NumericUpDown>("WidthNud").Value = 64;
            dialog.FindControl<NumericUpDown>("HeightNud").Value = 48;
            dialog.FindControl<Button>("OkButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            // The map creates on a background thread now; pump until the new theater lands
            // (the old map is still open meanwhile, so the generic readiness pump would
            // return too early).
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            while (window.Document.Map?.Theater.Name != "Snow" && sw.ElapsedMilliseconds < 120000)
            {
                Dispatcher.UIThread.RunJobs();
                System.Threading.Thread.Sleep(25);
            }
            Dispatcher.UIThread.RunJobs();
            Assert.True(window.Document.IsOpen);
            Assert.Null(window.Document.Path);
            Assert.Equal("Snow", window.Document.Map.Theater.Name);
            Assert.Empty(window.Document.Map.Triggers);
            // The chosen playable size, centered on the fixed cell grid.
            Assert.Equal(new System.Drawing.Size(64, 48), window.Document.Map.Bounds.Size);
            Assert.Equal(new System.Drawing.Point(32, 40), window.Document.Map.Bounds.Location);
            // The bounds indicator follows the playable rectangle.
            Assert.True(window.FindControl<Border>("BoundsBorder").IsVisible);
            // The palettes follow the new plugin (snow tiles, not the old map's temperate set).
            ListBox palette = window.FindControl<ListBox>("TemplatePalette");
            Assert.NotEmpty(palette.Items.OfType<PaletteEntry>().Select(p => p.Type).OfType<TemplateType>());
        }

        [AvaloniaFact]
        public void BrushlessClickSelectsAndEditsAreUndoable()
        {
            MainWindow window = Open();
            Unit unit = window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit));
            Dispatcher.UIThread.RunJobs();
            StackPanel panel = window.FindControl<StackPanel>("PropertiesPanel");
            Assert.False(panel.IsVisible);

            Click(window, CellCenter(window, 15, 15), MouseButton.Left);
            Assert.Same(unit, window.SelectedObject);
            Assert.True(panel.IsVisible);

            ComboBox house = window.FindControl<ComboBox>("PropHouse");
            string otherHouse = house.Items.Cast<string>().First(h => h != unit.House.Name);
            house.SelectedItem = otherHouse;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(otherHouse, unit.House.Name);

            NumericUpDown strength = window.FindControl<NumericUpDown>("PropStrength");
            strength.Value = 100;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(100, unit.Strength);

            // Each change was one undo step.
            window.Document.Undo();
            Assert.Equal(256, unit.Strength);
            Assert.Equal(otherHouse, unit.House.Name);
            window.Document.Undo();
            Assert.NotEqual(otherHouse, unit.House.Name);
        }

        [AvaloniaFact]
        public void DraggingASelectedObjectMovesIt()
        {
            MainWindow window = Open();
            Unit unit = window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit));
            Dispatcher.UIThread.RunJobs();
            window.MouseDown(CellCenter(window, 15, 15), MouseButton.Left);
            window.MouseMove(CellCenter(window, 18, 15));
            window.MouseUp(CellCenter(window, 18, 15), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(window.Document.Map.Technos[new System.Drawing.Point(15, 15)]);
            Assert.Same(unit, window.Document.Map.Technos[new System.Drawing.Point(18, 15)]);
            Assert.Same(unit, window.SelectedObject);
            window.Document.Undo();
            Assert.Same(unit, window.Document.Map.Technos[new System.Drawing.Point(15, 15)]);
        }

        [AvaloniaFact]
        public void ATreesTriggerIsSetInATiberianDawnMap()
        {
            string community = Path.Combine(TestPaths.GameDir, "Data/CNCDATA/TIBERIAN_DAWN/COMMUNITY/SCMC0EA.INI");
            string dir = TestPaths.Output("tree-trigger-panel");
            Directory.CreateDirectory(dir);
            string map = Path.Combine(dir, "TREE.INI");
            bool keep = true;
            string[] own = { "[Triggers]", "[Terrain]", "[Overlay]", "[Structures]", "[Units]", "[Infantry]" };
            string[] lines = File.ReadAllLines(community)
                .Where(l => { if (l.StartsWith("[")) keep = !own.Contains(l.Trim(), System.StringComparer.OrdinalIgnoreCase); return keep; }).ToArray();
            File.WriteAllLines(map, lines.Concat(new[] { "", "[Triggers]", "burn=Attacked,Autocreate,0,BadGuy,None,0", "[Terrain]", "2300=T18,None" }));
            File.Copy(Path.ChangeExtension(community, ".BIN"), Path.ChangeExtension(map, ".BIN"), true);
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--game-type", "TD" });
            window.Show();
            Pump.UntilMapReady(window);
            Terrain tree = window.Document.Map.Technos.OfType<Terrain>().Single().Occupier;
            System.Drawing.Point trunk = System.Linq.Enumerable.Range(0, 64 * 64).Select(i => new System.Drawing.Point(i % 64, i / 64)).First(p => window.Document.Map.Technos[p] == tree);

            Click(window, CellCenter(window, trunk.X, trunk.Y), MouseButton.Left);
            Assert.Same(tree, window.SelectedObject);
            ComboBox trigger = window.FindControl<ComboBox>("PropTrigger");
            Assert.True(trigger.IsEnabled);
            trigger.SelectedItem = "burn";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("burn", tree.Trigger);
            window.Document.Undo();
            Assert.Equal("None", tree.Trigger);
        }

        [AvaloniaFact]
        public void UndoingThePlacementDropsThePanel()
        {
            MainWindow window = Open();
            window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit));
            Dispatcher.UIThread.RunJobs();
            Click(window, CellCenter(window, 15, 15), MouseButton.Left);
            StackPanel panel = window.FindControl<StackPanel>("PropertiesPanel");
            Assert.True(panel.IsVisible);
            window.Document.Undo();
            Dispatcher.UIThread.RunJobs();
            Assert.False(panel.IsVisible);
            Assert.Null(window.SelectedObject);
        }

        [AvaloniaFact]
        public void ClickingAnEmptyCellClearsTheSelection()
        {
            MainWindow window = Open();
            window.Document.PlaceUnit(new System.Drawing.Point(15, 15), window.Document.AvailableUnits().First(t => t.IsGroundUnit));
            Dispatcher.UIThread.RunJobs();
            Click(window, CellCenter(window, 15, 15), MouseButton.Left);
            Assert.NotNull(window.SelectedObject);
            Click(window, CellCenter(window, 5, 5), MouseButton.Left);
            Assert.Null(window.SelectedObject);
            Assert.False(window.FindControl<StackPanel>("PropertiesPanel").IsVisible);
        }

        [AvaloniaFact]
        public void BuildingSelectionShowsTheExtrasAndPrebuiltRules()
        {
            MainWindow window = Open();
            Building building = window.Document.PlaceBuilding(new System.Drawing.Point(10, 10), window.Document.AvailableBuildings().First(b => !b.HasTurret));
            Dispatcher.UIThread.RunJobs();
            Click(window, CellCenter(window, 10, 10), MouseButton.Left);
            Assert.Same(building, window.SelectedObject);
            Assert.True(window.FindControl<StackPanel>("PropBuildingRow").IsVisible);
            Assert.False(window.FindControl<StackPanel>("PropDirectionRow").IsVisible);
            Assert.False(window.FindControl<StackPanel>("PropMissionRow").IsVisible);
            CheckBox prebuilt = window.FindControl<CheckBox>("PropPrebuilt");
            Assert.False(prebuilt.IsEnabled);
            // The base renumbers to consecutive priorities: a lone base building clamps to 0.
            window.FindControl<NumericUpDown>("PropBasePriority").Value = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, building.BasePriority);
            Assert.True(prebuilt.IsEnabled);
        }
    }
}
