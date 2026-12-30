using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MobiusCore.Tests;
using MobiusEditor.App;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.App.Tests
{
    /// <summary>
    /// Painting works end to end on the headless platform: pick a template in the palette,
    /// click the canvas, the cell changes; right-click erases; Ctrl+Z undoes. The window
    /// stays a thin skin — all semantics live in MapDocument and are tested there.
    /// </summary>
    public class PaintingTests
    {
        private static MainWindow OpenTemperate()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        private static Point CellCenter(MainWindow window, int cellX, int cellY) => Pump.CellCenter(window, cellX, cellY);

        [AvaloniaFact]
        public void ClickingTheCanvasPaintsTheSelectedTemplateAndCtrlZUndoesIt()
        {
            MainWindow window = OpenTemperate();
            ListBox palette = window.FindControl<ListBox>("TemplatePalette");
            PaletteEntry sh1Entry = palette.Items.OfType<PaletteEntry>().Single(p => (p.Type as TemplateType)?.Name == "sh09");
            TemplateType sh1 = (TemplateType)sh1Entry.Type;
            palette.SelectedItem = sh1Entry;
            Template before = window.Document.Map.Templates[10, 10];

            Point click = CellCenter(window, 10, 10);
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(sh1, window.Document.Map.Templates[10, 10].Type);

            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(before, window.Document.Map.Templates[10, 10]);
        }

        [AvaloniaFact]
        public void RightClickErases()
        {
            MainWindow window = OpenTemperate();
            ListBox palette = window.FindControl<ListBox>("TemplatePalette");
            palette.SelectedItem = palette.Items.OfType<PaletteEntry>().Single(p => (p.Type as TemplateType)?.Name == "sh09");
            Point click = CellCenter(window, 20, 20);
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(window.Document.Map.Templates[20, 20]);

            Pump.EraseClick(window, click);
            Assert.Null(window.Document.Map.Templates[20, 20]);
        }

        [AvaloniaTheory]
        [InlineData(22, 10)]
        [InlineData(22, 16)]
        [InlineData(5, 20)]
        public void AFastDragLeavesNoGaps(int toX, int toY)
        {
            MainWindow window = OpenTemperate();
            ListBox overlays = window.FindControl<ListBox>("OverlayPalette");
            overlays.SelectedItem = overlays.Items.OfType<PaletteEntry>().Single(p => (p.Type as OverlayType)?.Name == "sbag");
            CellGrid<Overlay> map = window.Document.Map.Overlay;
            Point from = CellCenter(window, 5, 10);
            int tile = (int)(128 * window.Document.Scale);
            from = new Point(from.X + 5 * tile, from.Y);
            Point to = new Point(from.X + (toX - 10) * tile, from.Y + (toY - 10) * tile);
            int Bags() => map.Count(o => o.Value?.Type.Name == "sbag");
            int before = Bags();
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(to);
            window.MouseUp(to, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(System.Math.Max(System.Math.Abs(toX - 10), System.Math.Abs(toY - 10)) + 1, Bags() - before);

            window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, Bags());
        }

        [AvaloniaFact]
        public void SelectingAnOverlayPaintsItAndDeselectsTheTemplateBrush()
        {
            MainWindow window = OpenTemperate();
            ListBox templates = window.FindControl<ListBox>("TemplatePalette");
            ListBox overlays = window.FindControl<ListBox>("OverlayPalette");
            templates.SelectedItem = templates.Items.OfType<PaletteEntry>().Single(p => (p.Type as TemplateType)?.Name == "sh09");
            overlays.SelectedItem = overlays.Items.OfType<PaletteEntry>().Single(p => (p.Type as OverlayType)?.Name == "brik");
            Assert.Null(templates.SelectedItem);

            window.Document.Map.Overlay[15, 15] = null;
            Point click = CellCenter(window, 15, 15);
            window.MouseDown(click, MouseButton.Left);
            window.MouseUp(click, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("brik", window.Document.Map.Overlay[15, 15].Type.Name);

            // Right-click with the wall brush erases the wall again.
            Pump.EraseClick(window, click);
            Assert.Null(window.Document.Map.Overlay[15, 15]);
        }

        [AvaloniaFact]
        public void PaletteOffersOnlyTheaterAvailableTemplates()
        {
            MainWindow window = OpenTemperate();
            ListBox palette = window.FindControl<ListBox>("TemplatePalette");
            var names = palette.Items.OfType<PaletteEntry>().Select(p => ((TemplateType)p.Type).Name).ToList();
            Assert.Contains("sh09", names);
            // The mod's TD templates draw only in its TD theatres; a Temperate map must not offer them.
            Assert.DoesNotContain("tdsh1", names);
        }
    }
}
