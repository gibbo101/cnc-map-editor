using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using MobiusEditor.Shell;

namespace MobiusEditor.App
{
    /// <summary>Says whether a newer version of the editor is out, and leads to it in the browser.</summary>
    public partial class UpdateWindow : Window
    {
        private readonly UpdateCheck updates;

        public UpdateWindow() : this(new UpdateCheck(new Version(0, 0))) { }

        public UpdateWindow(UpdateCheck updates)
        {
            this.updates = updates;
            InitializeComponent();
            AnswerLabel.Text = "Asking GitHub…";
            AtStartCheck.IsChecked = updates.CheckAtStart;
            AtStartCheck.IsCheckedChanged += (s, e) => updates.CheckAtStart = AtStartCheck.IsChecked == true;
            DownloadButton.Click += async (s, e) => await Launcher.LaunchUriAsync(new Uri(UpdateCheck.Download));
            NewsButton.Click += async (s, e) => await Launcher.LaunchUriAsync(new Uri(UpdateCheck.ReleasePage));
            CloseButton.Click += (s, e) => Close();
            Opened += async (s, e) => await AskAsync();
        }

        private async Task AskAsync()
        {
            Version latest = await updates.LatestAsync();
            NewerPanel.IsVisible = latest > updates.Current;
            AnswerLabel.Text = latest == null ? $"Couldn't reach GitHub. You have version {updates.Current}."
                : latest > updates.Current ? $"Version {latest} is out. You have {updates.Current}." : $"You have the newest version, {updates.Current}.";
        }
    }
}
