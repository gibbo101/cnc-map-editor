//
// Turns a trigger event/action into the value control a dialog shows for it: nothing, a
// number spinner with a range, a Data-bound option list, or a name list (teams from the
// map, triggers from the working list being edited). The value is coerced into validity
// first — the headless equivalent of the fork dialog's Update*Controls switches, built on
// the plugin's structured arg-type tables.
using System;
using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Shell
{
    public enum TriggerArgControl
    {
        None,
        Number,
        DataList,
        NameList,
    }

    public sealed class TriggerArgPresentation
    {
        public TriggerArgType ArgType { get; internal set; }
        public TriggerArgControl Control { get; internal set; }
        /// <summary>Number: inclusive spinner range and the current (coerced) value.</summary>
        public long Min { get; internal set; }
        public long Max { get; internal set; }
        public long Value { get; internal set; }
        /// <summary>DataList: the options; Value is the selected one.</summary>
        public IReadOnlyList<(long Value, string Label)> Options { get; internal set; }
        /// <summary>NameList: the names; Name is the selected one.</summary>
        public IReadOnlyList<string> Names { get; internal set; }
        public string Name { get; internal set; }
    }

    public static class TriggerArgPresenter
    {
        /// <summary>Coerces the event for its type and describes its value control; keepUnlisted offers a value missing from its option list by number instead.</summary>
        public static TriggerArgPresentation ForEvent(IGamePlugin plugin, TriggerEvent evt, bool keepUnlisted = false)
        {
            TriggerArgType argType = plugin.GetEventArgType(evt.EventType);
            if (!keepUnlisted || !IsUnlisted(plugin, argType, evt.Data)) plugin.CoerceEventArg(evt);
            return Present(plugin, argType, evt.Data, evt.Team, null, null);
        }

        private static bool IsUnlisted(IGamePlugin plugin, TriggerArgType argType, long data) =>
            TriggerArg.FieldOf(argType) == TriggerArgField.Data && (plugin.GetArgRange(argType) is (long Min, long Max) range
                ? data < range.Min || data > range.Max
                : plugin.GetArgOptions(argType)?.Any(o => o.Value == data) == false);

        private static List<(long Value, string Label)> WithValue(IEnumerable<(long Value, string Label)> options, long value)
        {
            List<(long Value, string Label)> all = options.ToList();
            if (all.All(o => o.Value != value)) all.Add((value, value.ToString()));
            return all;
        }

        /// <summary>Coerces the action for its type and describes its value control; trigger references list the working set. For keepUnlisted see ForEvent.</summary>
        public static TriggerArgPresentation ForAction(IGamePlugin plugin, TriggerAction act, IEnumerable<Trigger> workingTriggers, bool keepUnlisted = false)
        {
            List<Trigger> working = workingTriggers?.ToList() ?? new List<Trigger>();
            TriggerArgType argType = plugin.GetActionArgType(act.ActionType);
            if (!keepUnlisted || !IsUnlisted(plugin, argType, act.Data)) plugin.CoerceActionArg(act, working);
            return Present(plugin, argType, act.Data, act.Team, act.Trigger, working);
        }

        /// <summary>
        /// The value control for a teamtype order's argument, per its TeamMissionArgType —
        /// the fork's MissionItemControl switch. Waypoint orders share the trigger waypoint
        /// option list; options-list orders use the mission's own dropdown; numeric kinds get
        /// a spinner with the fork's ranges. The returned Value is the argument coerced into
        /// validity (clamped, or snapped to the first option unless keepUnlisted).
        /// </summary>
        public static TriggerArgPresentation ForTeamMission(IGamePlugin plugin, TeamMission mission, int argument, bool keepUnlisted = false)
        {
            TriggerArgPresentation p = new TriggerArgPresentation();
            List<(long Value, string Label)> Listed(List<(long Value, string Label)> options) => keepUnlisted ? WithValue(options, argument) : options;
            switch (mission.ArgType)
            {
                case TeamMissionArgType.None:
                    p.Control = TriggerArgControl.None;
                    break;
                case TeamMissionArgType.Waypoint:
                    p.Control = TriggerArgControl.DataList;
                    p.Options = Listed(plugin.GetArgOptions(TriggerArgType.Waypoint));
                    p.Value = TriggerArg.CheckInList(argument, p.Options.ToList());
                    break;
                case TeamMissionArgType.OptionsList:
                    p.Control = TriggerArgControl.DataList;
                    p.Options = Listed(mission.DropdownOptions.Select(o => ((long)o.Value, o.Label)).ToList());
                    p.Value = TriggerArg.CheckInList(argument, p.Options.ToList());
                    break;
                case TeamMissionArgType.GlobalNumber:
                    (long gMin, long gMax) = plugin.GetArgRange(TriggerArgType.GlobalNumber) ?? (0L, int.MaxValue);
                    p.Control = TriggerArgControl.Number;
                    p.Min = keepUnlisted ? Math.Min(gMin, argument) : gMin;
                    p.Max = keepUnlisted ? Math.Max(gMax, argument) : gMax;
                    p.Value = ((long)argument).Restrict(p.Min, p.Max);
                    break;
                case TeamMissionArgType.MapCell:
                    p.Control = TriggerArgControl.Number;
                    p.Min = 0;
                    p.Max = plugin.Map.Metrics.Length - 1;
                    p.Value = ((long)argument).Restrict(p.Min, p.Max);
                    break;
                default:
                    // Number, Time, MissionNumber, Tarcom: a plain non-negative spinner.
                    p.Control = TriggerArgControl.Number;
                    p.Min = 0;
                    p.Max = int.MaxValue;
                    p.Value = ((long)argument).Restrict(p.Min, p.Max);
                    break;
            }
            return p;
        }

        private static TriggerArgPresentation Present(IGamePlugin plugin, TriggerArgType argType, long data, string team, string trigger, List<Trigger> working)
        {
            TriggerArgPresentation p = new TriggerArgPresentation { ArgType = argType };
            switch (TriggerArg.FieldOf(argType))
            {
                case TriggerArgField.None:
                    p.Control = TriggerArgControl.None;
                    break;
                case TriggerArgField.Team:
                    p.Control = TriggerArgControl.NameList;
                    p.Names = TeamType.None.Yield().Concat(plugin.Map.TeamTypes.Select(t => t.Name).OrderBy(n => n, new ExplorerComparer())).ToList();
                    p.Name = team;
                    break;
                case TriggerArgField.Trigger:
                    p.Control = TriggerArgControl.NameList;
                    p.Names = Trigger.None.Yield().Concat(working.Select(t => t.Name).OrderBy(n => n, new ExplorerComparer())).ToList();
                    p.Name = trigger;
                    break;
                default:
                    (long Min, long Max)? range = plugin.GetArgRange(argType);
                    if (range.HasValue)
                    {
                        p.Control = TriggerArgControl.Number;
                        p.Min = Math.Min(range.Value.Min, data);
                        p.Max = Math.Max(range.Value.Max, data);
                        p.Value = data;
                    }
                    else
                    {
                        p.Control = TriggerArgControl.DataList;
                        p.Options = WithValue(plugin.GetArgOptions(argType), data);
                        p.Value = data;
                    }
                    break;
            }
            return p;
        }
    }
}
