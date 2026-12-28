using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MobiusCore.Tests;
using Xunit;

namespace MobiusEditor.App.Tests
{
    /// <summary>Everything a dialog says can be read: no label or number is cut off by what stands beside it.</summary>
    public class DialogLayoutTests
    {
        private static IEnumerable<string> CutOff(Window dialog)
        {
            Dispatcher.UIThread.RunJobs();
            foreach (TextBlock label in dialog.GetVisualDescendants().OfType<TextBlock>().Where(l => l.IsEffectivelyVisible && l.Parent is Grid))
            {
                if (label.TextLayout.Width > label.Bounds.Width + 0.5) yield return label.Text;
            }
            foreach (NumericUpDown number in dialog.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible))
            {
                if (number.GetVisualDescendants().OfType<TextBox>().Single().Bounds.Width < 48) yield return number.Name;
            }
            foreach (StackPanel row in dialog.GetVisualDescendants().OfType<StackPanel>().Where(r => r.IsEffectivelyVisible && r.Orientation == Avalonia.Layout.Orientation.Horizontal))
            {
                Control last = row.Children.LastOrDefault(c => c.IsVisible);
                if (last != null && last.Bounds.Right > row.Bounds.Width + 0.5) yield return last.Name;
            }
        }

        [AvaloniaFact]
        public void NoLabelOrNumberIsCutOff()
        {
            MainWindow window = new MainWindow(new[] { Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), "--game", TestPaths.GameDir });
            window.Show();
            Pump.UntilMapReady(window);
            MapSettingsWindow settings = window.OpenSettingsDialog();
            TabControl tabs = settings.FindControl<TabControl>("Tabs");
            for (int tab = 0; tab < tabs.ItemCount; ++tab)
            {
                tabs.SelectedIndex = tab;
                Assert.Empty(CutOff(settings));
            }
            settings.Close();
            TriggersWindow triggers = window.OpenTriggersDialog();
            Assert.Empty(CutOff(triggers));
            triggers.Close();
            TeamTypesWindow teams = window.OpenTeamsDialog();
            teams.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(CutOff(teams));
        }
    }
}
