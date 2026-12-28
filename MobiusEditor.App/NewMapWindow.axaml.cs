using System;
using System.Linq;
using Avalonia.Controls;
using MobiusEditor.Shell;

namespace MobiusEditor.App
{
    /// <summary>Theater picker for a fresh empty map; Create replaces the document's open map.</summary>
    public partial class NewMapWindow : Window
    {
        private readonly MapDocument document;

        public NewMapWindow()
        {
            InitializeComponent();
        }

        public NewMapWindow(MapDocument document) : this()
        {
            this.document = document;
            // The other theaters the core knows have no art in this game unless a loaded mod brings it.
            TheaterList.ItemsSource = document.Session.GameInfo.AllTheaters
                .Where(t => !t.IsModTheater || document.Session.ModManifests.Any(m => m.Theaters.Any(mt => mt.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase))))
                .Select(t => t.Name).ToList();
            TheaterList.SelectedIndex = 0;
            // The cell grid is fixed by the format; the choice is the playable bounds.
            int maxPlayable = document.MaxPlayableSize;
            WidthNud.Maximum = HeightNud.Maximum = maxPlayable;
            WidthNud.Value = HeightNud.Value = maxPlayable;
            // Standard presets fill the boxes; the boxes stay editable for odd sizes.
            (string Label, int Size)[] presets =
            {
                ($"Full ({maxPlayable} × {maxPlayable})", maxPlayable),
                ("Huge (192 × 192)", 192),
                ("Large (96 × 96)", 96),
                ("Medium (64 × 64)", 64),
                ("Small (48 × 48)", 48),
            };
            presets = presets.Where(p => p.Size <= maxPlayable).ToArray();
            SizePreset.ItemsSource = presets.Select(p => p.Label).ToList();
            SizePreset.SelectedIndex = 0;
            SizePreset.SelectionChanged += (s, e) =>
            {
                if (SizePreset.SelectedIndex >= 0)
                {
                    WidthNud.Value = HeightNud.Value = presets[SizePreset.SelectedIndex].Size;
                }
            };
            OkButton.Click += async (s, e) =>
            {
                if (!(TheaterList.SelectedItem is string theater))
                {
                    Close();
                    return;
                }
                // First use of a theater loads its whole tileset — seconds of work that must
                // not freeze the window. The progress lives HERE, in the window being looked
                // at — the main window's overlay would be hidden right behind this dialog.
                OkButton.IsEnabled = CancelButton.IsEnabled = TheaterList.IsEnabled = false;
                CreateProgressLabel.Text = "Creating " + theater + " map…";
                CreateProgress.IsVisible = true;
                System.Drawing.Size playable = new System.Drawing.Size((int)(WidthNud.Value ?? 126), (int)(HeightNud.Value ?? 126));
                await System.Threading.Tasks.Task.Run(() => document.NewMap(theater, playable));
                Close();
            };
            CancelButton.Click += (s, e) => Close();
        }
    }
}
