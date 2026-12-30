using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using MobiusCore.Tests;
using MobiusEditor.Shell;
using Xunit;

namespace MobiusEditor.App.Tests
{
    /// <summary>The editor says when a newer version is out, on asking and at its start.</summary>
    public class UpdateTests
    {
        private sealed class GitHub : HttpMessageHandler
        {
            public string Answer;
            public int Asked;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Asked++;
                Assert.Equal("https://api.github.com/repos/gibbo101/cnc-map-editor/releases/latest", request.RequestUri.ToString());
                Assert.Equal("cnc-map-editor", request.Headers.UserAgent.ToString());
                if (Answer == null) throw new HttpRequestException("offline");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answer) });
            }
        }

        private static UpdateCheck Check(GitHub gitHub, string name)
        {
            UpdateCheck updates = new UpdateCheck(new Version(0, 10, 0, 0), TestPaths.Output("updates-" + name + ".json"), gitHub);
            updates.CheckAtStart = true;
            return updates;
        }

        private static string Text(Window window, string name) => window.FindControl<TextBlock>(name).Text;

        [AvaloniaTheory]
        [InlineData("{\"tag_name\":\"v0.11.0\"}", "Version 0.11.0 is out. You have 0.10.0.", true)]
        [InlineData("{\"tag_name\":\"v0.10.0\"}", "You have the newest version, 0.10.0.", false)]
        [InlineData("{\"tag_name\":\"v0.9.0\"}", "You have the newest version, 0.10.0.", false)]
        [InlineData("{\"message\":\"Not Found\"}", "Couldn't reach GitHub. You have version 0.10.0.", false)]
        [InlineData("[]", "Couldn't reach GitHub. You have version 0.10.0.", false)]
        [InlineData("<html>", "Couldn't reach GitHub. You have version 0.10.0.", false)]
        [InlineData(null, "Couldn't reach GitHub. You have version 0.10.0.", false)]
        public void AskingAlwaysGivesAnAnswer(string gitHubSays, string answer, bool offersIt)
        {
            UpdateWindow window = new UpdateWindow(Check(new GitHub { Answer = gitHubSays }, "asked"));
            window.Show();
            Pump.Until(() => Text(window, "AnswerLabel") != "Asking GitHub…", "no answer");
            Assert.Equal(answer, Text(window, "AnswerLabel"));
            Assert.Equal(offersIt, window.FindControl<StackPanel>("NewerPanel").IsVisible);
            window.Close();
        }

        [AvaloniaFact]
        public void TheStartMentionsOnlyANewerVersionAndOnlyWhenWanted()
        {
            GitHub gitHub = new GitHub { Answer = "{\"tag_name\":\"v0.11.0\"}" };
            UpdateCheck updates = Check(gitHub, "start");
            MainWindow window = new MainWindow(new[] { "--game", TestPaths.GameDir }, updates: updates);
            window.Show();
            Pump.UntilSessionReady(window);
            Pump.Until(() => window.FindControl<Border>("UpdateBar").IsVisible, "the new version isn't mentioned");
            Assert.Equal("Version 0.11.0 of the editor is out.", Text(window, "UpdateLabel"));
            UpdateWindow dialog = window.OpenUpdatesDialog();
            dialog.FindControl<CheckBox>("AtStartCheck").IsChecked = false;
            dialog.Close();
            window.FindControl<Button>("UpdateHideButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.FindControl<Border>("UpdateBar").IsVisible);

            int asked = gitHub.Asked;
            window = new MainWindow(new[] { "--game", TestPaths.GameDir }, updates: updates);
            window.Show();
            Pump.UntilSessionReady(window);
            Assert.Equal(asked, gitHub.Asked);
            Assert.False(window.FindControl<Border>("UpdateBar").IsVisible);
        }
    }
}
