using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using MobiusEditor.Shell;

namespace MobiusEditor.App
{
    /// <summary>Offers to turn a Tiberian Dawn map into a Red Alert one, then says what was left behind.</summary>
    public partial class ImportWindow : Window
    {
        public ImportWindow() { InitializeComponent(); }

        public ImportWindow(MapDocument document, string path) : this()
        {
            MessageLabel.Text = Path.GetFileName(path) + " is a Tiberian Dawn map. Convert it to a new Red Alert map? The file itself stays as it is.";
            OkButton.Click += async (s, e) =>
            {
                bool nod = NodRadio.IsChecked == true;
                System.Drawing.Point? corner = RoomCheck.IsChecked == true ? new System.Drawing.Point(1, 1) : null;
                OkButton.IsEnabled = CancelButton.IsEnabled = SidePanel.IsEnabled = RoomCheck.IsEnabled = false;
                Progress.IsVisible = true;
                try
                {
                    await Task.Run(() => document.ImportTiberianDawn(path, nod, corner));
                    MessageLabel.Text = "Converted. It's a new map, so save it under a name of its own.";
                    NotesLabel.Text = string.Join(Environment.NewLine + Environment.NewLine, document.LoadNotes);
                    NotesLabel.IsVisible = document.LoadNotes.Length > 0;
                }
                catch (Exception ex) { MessageLabel.Text = "This map can't be converted. " + ex.Message; }
                Progress.IsVisible = SidePanel.IsVisible = RoomCheck.IsVisible = OkButton.IsVisible = false;
                CancelButton.Content = "Close";
                CancelButton.IsEnabled = true;
            };
            CancelButton.Click += (s, e) => Close();
        }
    }
}
