using Avalonia.Controls;

namespace MobiusEditor.App
{
    /// <summary>Asks before unsaved work is lost; Discard is true only when the user chose to lose it.</summary>
    public partial class DiscardWindow : Window
    {
        public bool Discard { get; private set; }

        public DiscardWindow() : this(null) { }

        public DiscardWindow(string mapTitle)
        {
            InitializeComponent();
            MessageLabel.Text = "“" + mapTitle + "” has changes you haven't saved.";
            DiscardButton.Click += (s, e) => { Discard = true; Close(); };
            KeepButton.Click += (s, e) => Close();
        }
    }
}
