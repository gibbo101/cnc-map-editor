using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>Every Tiberian Dawn mission of the game converts to the script Tiberian Factions plays it with.</summary>
    [Trait("Category", "Oracle")]
    public class TiberianDawnMissionsTests
    {
        // The mod's file for each of the game's missions; a letter after it names the console folder it comes from.
        private const string Missions =
            "TFTG401=scg01ea TFTG402=scg02ea TFTG403=scg03ea TFTG404=scg04wb TFTG405=scg04wa TFTG406=scg04ea TFTG407=scg05wa TFTG408=scg05wb TFTG409=scg05ea " +
            "TFTG410=scg05eb TFTG411=scg06ea TFTG412=scg07ea TFTG413=scg08ea TFTG414=scg08eb TFTG415=scg09ea TFTG416=scg10ea TFTG417=scg10eb TFTG418=scg11ea " +
            "TFTG419=scg12ea TFTG420=scg12eb TFTG421=scg13ea TFTG422=scg13eb TFTG423=scg14ea TFTG424=scg15ea TFTG425=scg15eb TFTG426=scg15ec TFTX421=scg22ea " +
            "TFTX422=scg23ea TFTX423=scg36ea TFTX424=scg38ea TFTX425=scg40ea TFTX426=scg41ea TFTX427=scg50ea TFTX441=scg60ea:1 TFTX442=scg61ea:1 TFTX443=scg62ea:1 " +
            "TFTX444=scg30ea:2 TFTX445=scg90ea:2 TFTX446=scg72ea:1 TFTX461=scj01ea TFTX462=scj02ea TFTX463=scj03ea TFTX464=scj04ea TFTX465=scj05ea TFTN501=scb01ea " +
            "TFTN502=scb02ea TFTN503=scb02eb TFTN504=scb03ea TFTN505=scb03eb TFTN506=scb04ea TFTN507=scb04eb TFTN508=scb05ea TFTN509=scb06ea TFTN510=scb06eb " +
            "TFTN511=scb06ec TFTN512=scb07ea TFTN513=scb07eb TFTN514=scb07ec TFTN515=scb08ea TFTN516=scb08eb TFTN517=scb09ea TFTN518=scb10ea TFTN519=scb10eb " +
            "TFTN520=scb11ea TFTN521=scb11eb TFTN522=scb12ea TFTN523=scb13ea TFTN524=scb13eb TFTN525=scb13ec TFTX521=scb20ea TFTX522=scb21ea TFTX523=scb30ea " +
            "TFTX524=scb31ea TFTX525=scb32ea TFTX526=scb33ea TFTX527=scb35ea TFTX528=scb37ea TFTX541=scb60ea:1 TFTX542=scb61ea:1 TFTX543=scb21ea:2 TFTX544=scb22ea:2";

        // Buildings that overlap in the mod's file: the editor shows one of them there, and converting moves one or leaves it out.
        private static readonly string[] PlacedApart =
        {
            "TFTN520 scb11ea lacks object tdnuke hunt x2", "TFTN520 scb11ea adds  object tdnuke hunt x3", "TFTX441 scg60ea adds  object tdhq win x1",
            "TFTN522 scb12ea lacks object tdnuk2 hunt x2", "TFTN522 scb12ea adds  object tdnuk2 hunt x1",
        };

        private static readonly string GameData = Path.Combine(TestPaths.GameDir, "Data", "CNCDATA", "TIBERIAN_DAWN");

        [Theory]
        [InlineData("TFTG")]
        [InlineData("TFTN")]
        [InlineData("TFTX")]
        public void EveryMissionHasTheScriptTheModPlaysItWith(string set)
        {
            string dir = TestPaths.Output("td-missions-" + set);
            Directory.CreateDirectory(dir);
            var differences = new List<string>();
            int compared = 0;
            foreach (string[] pair in Missions.Split(' ').Where(m => m.StartsWith(set)).Select(m => m.Split('=')))
            {
                string theirs = Path.Combine(TestPaths.ModDir, "CCDATA", pair[0] + ".INI");
                if (!File.Exists(theirs)) continue;
                string[] mission = pair[1].Split(':');
                string source = Extract(dir, mission[0], mission.Length > 1 ? mission[1] : null);
                using IGamePlugin ours = TiberianDawnImport.Convert(EditorHost.Shared, EditorHost.SharedFor(GameType.TiberianDawn), source, false, out _), mods = EditorHost.Shared.Load(theirs, out _);
                string[] a = Script(ours.Map), b = Script(mods.Map);
                differences.AddRange(b.Except(a).Select(l => $"{pair[0]} {mission[0]} lacks {l}"));
                differences.AddRange(a.Except(b).Select(l => $"{pair[0]} {mission[0]} adds  {l}"));
                ++compared;
            }
            Assert.True(compared > 0, "The mod has no converted missions to compare with.");
            differences.RemoveAll(d => PlacedApart.Any(d.StartsWith));
            File.WriteAllLines(Path.Combine(dir, "differences.txt"), differences);
            Assert.True(differences.Count == 0, $"{differences.Count} difference(s) in {compared} missions:\n" + string.Join("\n", differences.Take(60)));
        }

        private static string Extract(string dir, string name, string console)
        {
            string stem = Path.Combine(dir, console == null ? "" : "console" + console, name.ToUpperInvariant());
            Directory.CreateDirectory(Path.GetDirectoryName(stem));
            foreach (string extension in new[] { ".INI", ".BIN" })
            {
                byte[] data = console != null ? File.ReadAllBytes(Path.Combine(GameData, "CONSOLE_" + console, name.ToUpperInvariant() + extension)) : FromArchives(name + extension);
                if (extension == ".INI" && name.StartsWith("scj")) data = Encoding.Latin1.GetBytes(PlayedByGdi(Encoding.Latin1.GetString(data)));
                File.WriteAllBytes(stem + extension, data);
            }
            return stem + ".INI";
        }

        private static byte[] FromArchives(string name)
        {
            foreach (string archive in new[] { "GENERAL.MIX", "SC-001.MIX" })
            {
                using (MixFile mix = new MixFile(Path.Combine(GameData, "CD1", archive)))
                {
                    if (mix.ReadFile(name) is byte[] data) return data;
                }
            }
            throw new FileNotFoundException(name);
        }

        // The mod gives the Funpark missions, which a multiplayer house plays, to GDI.
        private static string PlayedByGdi(string ini) => Regex.Replace(Regex.Replace(ini, @"(?ims)^\[GoodGuy\].*?(?=^\[)", ""), @"(?i)\bMulti4\b", "GoodGuy");

        /// <summary>A map's teams, triggers, trigger cells, waypoints and linked objects, one per line, whatever number a team or trigger has.</summary>
        private static string[] Script(Map map)
        {
            // The triggers that join Allow Wins aren't in the source, so each converter names its own.
            string Name(Trigger t) => t.UsesEvent2 && t.Event1.EventType == MobiusEditor.RedAlert.EventTypes.TEVENT_GLOBAL_SET ? "*" : t.Name.ToLowerInvariant();
            IEnumerable<string> teams = map.TeamTypes.Select(t => $"team {t.Name.ToLowerInvariant()} {t.House.Name} {t.IsRoundAbout}{t.IsSuicide}{t.IsAutocreate}{t.IsPrebuilt}{t.IsReinforcable} {t.RecruitPriority} {t.InitNum} {t.MaxAllowed} {t.Origin} "
                + string.Join(",", t.Classes.Select(c => c.Type.Name + ":" + c.Count)) + " " + string.Join(",", t.Missions.Where(m => !(m.Mission.Equals(MobiusEditor.RedAlert.TeamMissionTypes.Guard) && m.Argument == 0)).Select(m => m.Mission.ID + ":" + m.Argument)));
            IEnumerable<string> triggers = map.Triggers.Select(t => $"trigger {Name(t)} {t.PersistentType} {t.House} {t.EventControl} [{t.Event1.EventType} {t.Event1.Data}]"
                + (t.UsesEvent2 ? $" [{t.Event2.EventType} {t.Event2.Data}]" : "") + string.Concat(new[] { t.Action1, t.Action2 }.Where(a => !TriggerAction.IsEmpty(a.ActionType)).Select(a => $" ({a.ActionType} {a.Team.ToLowerInvariant()} {a.Trigger.ToLowerInvariant()} {a.Data})")));
            IEnumerable<string> cells = map.CellTriggers.Select(c => $"cell {c.Cell} {c.Value.Trigger.ToLowerInvariant()}");
            IEnumerable<string> waypoints = map.Waypoints.Where(w => w.Cell.HasValue).Select(w => $"waypoint {w.Name} {w.Cell}");
            IEnumerable<string> linked = map.Buildings.OfType<Building>().Select(b => (b.Occupier.Type.Name, b.Occupier.Trigger))
                .Concat(map.Technos.OfType<Unit>().Select(u => (u.Occupier.Type.Name, u.Occupier.Trigger)))
                .Concat(map.Technos.OfType<InfantryGroup>().SelectMany(g => g.Occupier.Infantry).Where(i => i != null).Select(i => (i.Type.Name, i.Trigger)))
                .Where(o => !Trigger.IsEmpty(o.Item2)).GroupBy(o => o).Select(g => $"object {g.Key.Item1} {g.Key.Item2.ToLowerInvariant()} x{g.Count()}");
            return teams.Concat(triggers).Concat(cells).Concat(waypoints).Concat(linked).ToArray();
        }
    }
}
