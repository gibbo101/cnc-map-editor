using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;
using RA = MobiusEditor.RedAlert;

namespace MobiusEditor.App.Tests
{
    /// <summary>
    /// The trigger and teamtype dialogs work end to end on the headless platform: they edit
    /// a working copy, populate the value controls the arg type calls for, commit as a
    /// single undo step on OK, and leave no trace on Cancel. Semantics live in the Shell
    /// and core editors; these tests pin the wiring.
    /// </summary>
    public class TriggerDialogTests
    {
        private static MainWindow Open()
        {
            string map = Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini");
            MainWindow window = new MainWindow(new[] { map, "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir });
            window.Show();
            Pump.UntilMapReady(window);
            return window;
        }

        [AvaloniaFact]
        public void AddRenameEditAndOkCommitAsOneUndoStep()
        {
            MainWindow window = Open();
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(dialog.Selected);
            dialog.FindControl<TextBox>("RenameBox").Text = "atk1";
            dialog.FindControl<Button>("RenameButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("atk1", dialog.Selected.Name);

            // Pick a number event and set its value through the spinner.
            ComboBox event1Type = dialog.FindControl<ComboBox>("Event1Type");
            event1Type.SelectedItem = RA.EventTypes.TEVENT_TIME;
            Dispatcher.UIThread.RunJobs();
            NumericUpDown nud = dialog.FindControl<NumericUpDown>("Event1Nud");
            Assert.True(nud.IsVisible);
            nud.Value = 30;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(30, dialog.Selected.Event1.Data);

            // A house action populates the option list.
            ComboBox action1Type = dialog.FindControl<ComboBox>("Action1Type");
            action1Type.SelectedItem = RA.ActionTypes.TACTION_WIN;
            Dispatcher.UIThread.RunJobs();
            ComboBox action1Value = dialog.FindControl<ComboBox>("Action1Value");
            Assert.True(action1Value.IsVisible);
            Assert.Contains("USSR", action1Value.Items.Cast<string>());

            // The map is untouched until OK, then the whole session is one undo step.
            Assert.DoesNotContain(window.Document.Map.Triggers, t => t.Name == "atk1");
            dialog.FindControl<Button>("OkButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Trigger committed = window.Document.Map.Triggers.Single(t => t.Name == "atk1");
            Assert.Equal(RA.EventTypes.TEVENT_TIME, committed.Event1.EventType);
            Assert.Equal(30, committed.Event1.Data);
            window.Document.Undo();
            Assert.DoesNotContain(window.Document.Map.Triggers, t => t.Name == "atk1");
        }

        [AvaloniaFact]
        public void ASwitchedOffSecondActionShowsAndCanBeSwitchedOn()
        {
            MainWindow window = Open();
            Trigger loaded = new Trigger { Name = "off1", House = "USSR", Action2SwitchedOff = true };
            loaded.Action2.ActionType = RA.ActionTypes.TACTION_WIN;
            window.Document.Map.Triggers.Add(loaded);
            window.Document.Map.Triggers.Add(new Trigger { Name = "abc1", House = "USSR" });
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            CheckBox runs = dialog.FindControl<CheckBox>("Action2RunsCheck");
            ListBox list = dialog.FindControl<ListBox>("TriggerList");
            Assert.Equal(new[] { "abc1", "off1" }, list.Items.Cast<string>());
            Assert.Equal("abc1", dialog.Selected.Name);
            Assert.False(runs.IsVisible);
            list.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            Assert.True(runs.IsVisible);
            Assert.False(runs.IsChecked);
            Assert.True(dialog.Selected.Action2SwitchedOff);
            runs.IsChecked = true;
            Assert.False(dialog.Selected.Action2SwitchedOff);
            runs.IsChecked = false;
            Assert.True(dialog.Selected.Action2SwitchedOff);
            dialog.FindControl<ComboBox>("Action2Type").SelectedItem = TriggerAction.None;
            Dispatcher.UIThread.RunJobs();
            Assert.False(runs.IsVisible);
            Assert.False(dialog.Selected.Action2SwitchedOff);
            dialog.FindControl<Button>("OkButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new[] { "off1", "abc1" }, window.Document.Map.Triggers.Select(t => t.Name));
        }

        [AvaloniaFact]
        public void EventTwoAppearsOnlyForMultiEventStyles()
        {
            MainWindow window = Open();
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            StackPanel event2Panel = dialog.FindControl<StackPanel>("Event2Panel");
            Assert.False(event2Panel.IsVisible);
            dialog.FindControl<ComboBox>("EventControlCombo").SelectedIndex = (int)TriggerMultiStyleType.And;
            Dispatcher.UIThread.RunJobs();
            Assert.True(event2Panel.IsVisible);
            Assert.Equal(TriggerMultiStyleType.And, dialog.Selected.EventControl);
        }

        [AvaloniaFact]
        public void FilterNarrowsTheListAndCheckReportsIntoTheDialog()
        {
            MainWindow window = Open();
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            Avalonia.Interactivity.RoutedEventArgs click = new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent);
            dialog.FindControl<Button>("AddButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("RenameBox").Text = "atk1";
            dialog.FindControl<Button>("RenameButton").RaiseEvent(click);
            dialog.FindControl<Button>("AddButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("RenameBox").Text = "lose";
            dialog.FindControl<Button>("RenameButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            ListBox list = dialog.FindControl<ListBox>("TriggerList");
            Assert.Equal(2, list.Items.Count);
            dialog.FindControl<TextBox>("FilterBox").Text = "atk";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new[] { "atk1" }, list.Items.Cast<string>());
            dialog.FindControl<TextBox>("FilterBox").Text = "";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, list.Items.Count);

            dialog.FindControl<Button>("CheckButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            TextBlock results = dialog.FindControl<TextBlock>("CheckResults");
            Assert.True(results.IsVisible);
            Assert.False(string.IsNullOrWhiteSpace(results.Text));
            dialog.FindControl<Button>("CancelButton").RaiseEvent(click);
        }

        [AvaloniaFact]
        public void OrderRowsUpdateInPlace()
        {
            MainWindow window = Open();
            TeamTypesWindow dialog = window.OpenTeamsDialog();
            Dispatcher.UIThread.RunJobs();
            Avalonia.Interactivity.RoutedEventArgs click = new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent);
            dialog.FindControl<Button>("AddButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            ComboBox missionCombo = dialog.FindControl<ComboBox>("MissionCombo");
            missionCombo.SelectedItem = RA.TeamMissionTypes.Guard.Mission;
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("MissionArgNud").Value = 10;
            dialog.FindControl<Button>("MissionAddButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(10, dialog.Selected.Missions.Single().Argument);

            ListBox missionList = dialog.FindControl<ListBox>("MissionList");
            missionList.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<NumericUpDown>("MissionArgNud").Value = 25;
            dialog.FindControl<Button>("MissionUpdateButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            TeamTypeMission row = dialog.Selected.Missions.Single();
            Assert.Equal(RA.TeamMissionTypes.Guard.ID, row.Mission.ID);
            Assert.Equal(25, row.Argument);
            dialog.FindControl<Button>("CancelButton").RaiseEvent(click);
        }

        [AvaloniaFact]
        public void AnUnlistedPreferredTargetSurvivesOk()
        {
            MainWindow window = Open();
            window.Document.Map.Triggers = new System.Collections.Generic.List<Trigger> { new Trigger { Name = "pref", House = "Spain" } };
            window.Document.Map.Triggers[0].Action1.ActionType = RA.ActionTypes.TACTION_PREFERRED_TARGET;
            window.Document.Map.Triggers[0].Action1.Data = 200;
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("200", dialog.FindControl<ComboBox>("Action1Value").SelectedItem);
            dialog.FindControl<Button>("OkButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(200, window.Document.Map.Triggers.Single().Action1.Data);
        }

        [AvaloniaFact]
        public void SelectingAnOrderShowsItsOwnTargetAndUpdateKeepsIt()
        {
            MainWindow window = Open();
            TeamTypesWindow dialog = window.OpenTeamsDialog();
            Dispatcher.UIThread.RunJobs();
            Avalonia.Interactivity.RoutedEventArgs click = new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent);
            dialog.FindControl<Button>("AddButton").RaiseEvent(click);
            Dispatcher.UIThread.RunJobs();
            TeamMission attack = window.Document.Map.TeamMissionTypes.Single(m => m.ID == RA.TeamMissionTypes.Attack.ID);
            dialog.FindControl<ComboBox>("MissionCombo").SelectedItem = attack.Mission;
            dialog.FindControl<Button>("MissionAddButton").RaiseEvent(click);
            dialog.FindControl<Button>("MissionAddButton").RaiseEvent(click);
            dialog.Selected.Missions[0].Argument = 3;
            dialog.Selected.Missions[1].Argument = 200;
            ListBox rows = dialog.FindControl<ListBox>("MissionList");
            foreach (int row in new[] { 0, 1 })
            {
                rows.SelectedIndex = row;
                Dispatcher.UIThread.RunJobs();
                dialog.FindControl<Button>("MissionUpdateButton").RaiseEvent(click);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(new[] { 3, 200 }, dialog.Selected.Missions.Select(m => m.Argument));
            dialog.FindControl<Button>("CancelButton").RaiseEvent(click);
        }

        [AvaloniaFact]
        public void CancelLeavesTheMapUntouched()
        {
            MainWindow window = Open();
            int before = window.Document.Map.Triggers.Count;
            TriggersWindow dialog = window.OpenTriggersDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            dialog.FindControl<Button>("CancelButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(before, window.Document.Map.Triggers.Count);
            Assert.False(window.Document.CanUndo);
        }

        [AvaloniaFact]
        public void OrderArgumentControlFollowsTheMissionArgType()
        {
            MainWindow window = Open();
            TeamTypesWindow dialog = window.OpenTeamsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            ComboBox missionCombo = dialog.FindControl<ComboBox>("MissionCombo");
            NumericUpDown argNud = dialog.FindControl<NumericUpDown>("MissionArgNud");
            ComboBox argCombo = dialog.FindControl<ComboBox>("MissionArgCombo");
            // A waypoint order shows the waypoint list; picking one lands its value as the argument.
            missionCombo.SelectedItem = RA.TeamMissionTypes.Move.Mission;
            Dispatcher.UIThread.RunJobs();
            Assert.True(argCombo.IsVisible);
            Assert.False(argNud.IsVisible);
            var waypointOptions = window.Document.Plugin.GetArgOptions(MobiusEditor.Model.TriggerArgType.Waypoint);
            Assert.Equal(waypointOptions.Count, argCombo.Items.Count);
            argCombo.SelectedIndex = 2;
            dialog.FindControl<Button>("MissionAddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((int)waypointOptions[2].Value, dialog.Selected.Missions.Single().Argument);
            // A time order swaps back to the spinner.
            missionCombo.SelectedItem = RA.TeamMissionTypes.Guard.Mission;
            Dispatcher.UIThread.RunJobs();
            Assert.True(argNud.IsVisible);
            Assert.False(argCombo.IsVisible);
        }

        [AvaloniaFact]
        public void TeamDialogBuildsATeamAndCommitsAsOneUndoStep()
        {
            MainWindow window = Open();
            TeamTypesWindow dialog = window.OpenTeamsDialog();
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("AddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<TextBox>("RenameBox").Text = "crew";
            dialog.FindControl<Button>("RenameButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            ComboBox classType = dialog.FindControl<ComboBox>("ClassTypeCombo");
            classType.SelectedItem = classType.Items.Cast<string>().First(n => n.Equals("e1", System.StringComparison.OrdinalIgnoreCase));
            dialog.FindControl<NumericUpDown>("ClassCountNud").Value = 3;
            dialog.FindControl<Button>("ClassAddButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(dialog.Selected.Classes);
            dialog.FindControl<CheckBox>("ReinforcableCheck").IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            dialog.FindControl<Button>("OkButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            TeamType committed = window.Document.Map.TeamTypes.Single(t => t.Name == "crew");
            Assert.True(committed.IsReinforcable);
            Assert.Equal(3, committed.Classes.Single().Count);
            window.Document.Undo();
            Assert.DoesNotContain(window.Document.Map.TeamTypes, t => t.Name == "crew");
        }
    }
}
