using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusCore.Tests;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.RedAlert;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>Everything one house has and does in a map becomes another's, in one undo step.</summary>
    public class HouseChangeTests
    {
        private static MapDocument Open()
        {
            MapDocument doc = new MapDocument(EditorHost.Shared);
            doc.Open(Path.Combine(TestPaths.ModDir, "CCDATA", "TFTG403.INI"));
            return doc;
        }

        private static HouseType House(MapDocument doc, string name) => doc.Map.HouseTypes.Single(h => h.Equals(name));
        private static RedAlert.House Settings(MapDocument doc, string name) => doc.Map.Houses.OfType<RedAlert.House>().Single(h => h.Type.Equals(name));

        private static void Change(MapDocument doc, bool settings, params (string From, string To)[] moves)
        {
            HouseChange change = new HouseChange();
            foreach ((string from, string to) in moves) change.Give(House(doc, from), House(doc, to), settings);
            doc.EditMapSettings(() => change.Apply(doc.Plugin));
        }

        /// <summary>What a saved map says, house by house, in the sections where one is named.</summary>
        private static string[] Lines(MapDocument doc, string house)
        {
            string path = TestPaths.Output("house-change-" + Guid.NewGuid().ToString("N") + ".mpr");
            doc.Save(path);
            MobiusEditor.Utility.INI ini = new MobiusEditor.Utility.INI();
            ini.Parse(File.ReadAllText(path));
            File.Delete(path);
            return new[] { "STRUCTURES", "UNITS", "INFANTRY" }.SelectMany(s => ini.Sections[s].Select(kv => kv.Value)).Where(v => v.StartsWith(house + ",", StringComparison.OrdinalIgnoreCase)).ToArray();
        }

        [Fact]
        public void EverythingMovesInOneStepAndComesBack()
        {
            using (MapDocument doc = Open())
            {
                HouseContents nod = HouseContents.Of(doc.Map, House(doc, "BadGuy")), nobody = HouseContents.Of(doc.Map, House(doc, "Ukraine"));
                Assert.True(nobody.IsEmpty);
                Assert.True(nod.Buildings > 5 && nod.Units > 3 && nod.Infantry > 20 && nod.Teams > 3 && nod.Triggers > 3, nod.ToString());
                string[] lines = Lines(doc, "BadGuy");
                string basePlayer = doc.Map.BasicSection.BasePlayer;
                Assert.Equal("BadGuy", basePlayer, true);

                Change(doc, false, ("BadGuy", "Ukraine"));
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "Ukraine")));
                Assert.True(HouseContents.Of(doc.Map, House(doc, "BadGuy")).IsEmpty);
                Assert.Equal("Ukraine", doc.Map.BasicSection.BasePlayer);
                Assert.Equal("GoodGuy", doc.Map.BasicSection.Player, true);
                Assert.Empty(Lines(doc, "BadGuy"));
                Assert.Equal(lines.Select(l => l.Substring(l.IndexOf(','))), Lines(doc, "Ukraine").Select(l => l.Substring(l.IndexOf(','))));

                doc.Undo();
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "BadGuy")));
                Assert.Equal(basePlayer, doc.Map.BasicSection.BasePlayer);
                Assert.Equal(lines, Lines(doc, "BadGuy"));
                doc.Redo();
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "Ukraine")));
            }
        }

        [Fact]
        public void EventsAndActionsThatNameTheHouseFollow()
        {
            using (MapDocument doc = Open())
            {
                Trigger lose = doc.Map.Triggers.Single(t => t.Name == "LOSE");
                long gdi = House(doc, "GoodGuy").ID;
                Assert.Equal(("GoodGuy", gdi, gdi), (lose.House, lose.Event1.Data, lose.Action1.Data));
                Change(doc, false, ("GoodGuy", "England"));
                long england = House(doc, "England").ID;
                lose = doc.Map.Triggers.Single(t => t.Name == "LOSE");
                Assert.Equal(("England", england, england), (lose.House, lose.Event1.Data, lose.Action1.Data));
                Assert.Equal("England", doc.Map.BasicSection.Player);
            }
        }

        [Fact]
        public void TwoHousesCanSwap()
        {
            using (MapDocument doc = Open())
            {
                HouseContents gdi = HouseContents.Of(doc.Map, House(doc, "GoodGuy")), nod = HouseContents.Of(doc.Map, House(doc, "BadGuy"));
                int credits = Settings(doc, "GoodGuy").Credits, others = Settings(doc, "BadGuy").Credits;
                Change(doc, true, ("GoodGuy", "BadGuy"), ("BadGuy", "GoodGuy"));
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "GoodGuy")));
                Assert.Equal(gdi, HouseContents.Of(doc.Map, House(doc, "BadGuy")));
                Assert.Equal(("BadGuy", "GoodGuy"), (doc.Map.BasicSection.Player, doc.Map.BasicSection.BasePlayer));
                Assert.Equal((others, credits), (Settings(doc, "GoodGuy").Credits, Settings(doc, "BadGuy").Credits));
            }
        }

        [Fact]
        public void EnemiesStayEnemiesWhenTheySwapOrMove()
        {
            using (MapDocument doc = Open())
            {
                string[] Allies(string house) => Settings(doc, house).Allies.Select(id => doc.Map.HouseTypes.Single(h => h.ID == id).Name).Order().ToArray();
                AlliesMask wrong = Settings(doc, "GoodGuy").Allies;
                wrong.Set(House(doc, "Ukraine").ID);
                Settings(doc, "GoodGuy").Allies = wrong;
                Assert.Equal(new[] { "GoodGuy", "Neutral", "Ukraine" }, Allies("GoodGuy"));
                Assert.Equal(new[] { "BadGuy" }, Allies("BadGuy"));

                Change(doc, true, ("GoodGuy", "BadGuy"), ("BadGuy", "GoodGuy"));
                Assert.Equal(new[] { "BadGuy", "Neutral", "Ukraine" }, Allies("BadGuy"));
                Assert.Equal(new[] { "GoodGuy" }, Allies("GoodGuy"));
                doc.Undo();

                // The house that takes Nod's place is GDI's enemy, as Nod was.
                Change(doc, true, ("BadGuy", "Ukraine"));
                Assert.Equal(new[] { "GoodGuy", "Neutral" }, Allies("GoodGuy"));
                Assert.Equal(new[] { "Ukraine" }, Allies("Ukraine"));
                Assert.Equal(new[] { "BadGuy" }, Allies("BadGuy"));
            }
        }

        [Fact]
        public void TheSettingsAndAlliancesGoAlongWhenAsked()
        {
            using (MapDocument doc = Open())
            {
                int neutral = House(doc, "Neutral").ID, england = House(doc, "England").ID;
                RedAlert.House gdi = Settings(doc, "GoodGuy");
                AlliesMask friends = Settings(doc, "Neutral").Allies;
                friends.Set(gdi.Type.ID);
                Settings(doc, "Neutral").Allies = friends;
                (int Credits, int TechLevel, int IQ, string Edge, int MaxUnit) before = (4321, 7, 3, "South", 77);
                (gdi.Credits, gdi.TechLevel, gdi.IQ, gdi.Edge, gdi.MaxUnit) = before;

                Change(doc, false, ("GoodGuy", "England"));
                Assert.NotEqual(4321, Settings(doc, "England").Credits);
                Assert.DoesNotContain(england, Settings(doc, "Neutral").Allies);
                doc.Undo();

                Change(doc, true, ("GoodGuy", "England"));
                RedAlert.House now = Settings(doc, "England");
                Assert.True(now.Enabled);
                Assert.Equal(before, (now.Credits, now.TechLevel, now.IQ, now.Edge, now.MaxUnit));
                Assert.Contains(neutral, now.Allies);
                Assert.Contains(england, now.Allies);
                Assert.Contains(england, Settings(doc, "Neutral").Allies);
                doc.Undo();
                Assert.DoesNotContain(england, Settings(doc, "Neutral").Allies);
            }
        }

        [Fact]
        public void ObjectsTheEditorOnlyKeepsChangeOwnerToo()
        {
            using (MapDocument doc = Open())
            {
                UnknownEntry kept = new UnknownEntry("UNITS", "900", "BadGuy,NOSUCH,256,8000,0,Guard,None", "test", false, null);
                doc.Map.SetUnknownEntries(new[] { kept });
                Change(doc, false, ("BadGuy", "Ukraine"));
                Assert.Equal("Ukraine,NOSUCH,256,8000,0,Guard,None", doc.Map.UnknownEntries.Single().Value);
                doc.Undo();
                Assert.Equal(kept.Value, doc.Map.UnknownEntries.Single().Value);
            }
        }

        [Fact]
        public void UndoStillWorksAfterALaterTriggerAndTeamEditIsUndone()
        {
            using (MapDocument doc = Open())
            {
                HouseContents nod = HouseContents.Of(doc.Map, House(doc, "BadGuy"));
                Change(doc, false, ("BadGuy", "Ukraine"));
                doc.EditTriggers(ed => ed.Add());
                doc.EditTeamTypes(ed => ed.Add());
                doc.Undo();
                doc.Undo();
                doc.Undo();
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "BadGuy")));
                Assert.True(HouseContents.Of(doc.Map, House(doc, "Ukraine")).IsEmpty);
                doc.Redo();
                Assert.Equal(nod, HouseContents.Of(doc.Map, House(doc, "Ukraine")));
            }
        }

        [Fact]
        public void TheFirstSeatOfACoopMissionStaysThePlayer()
        {
            using (MapDocument doc = Open())
            {
                CoopSettings coop = CoopSettings.Read((ICoopMap)doc.Plugin);
                coop.IsCoop = true;
                doc.EditMapSettings(() => coop.Apply((ICoopMap)doc.Plugin));
                HouseContents first = HouseContents.Of(doc.Map, House(doc, "Multi1"));
                Change(doc, true, ("Multi1", "Multi3"));
                Assert.Equal(first, HouseContents.Of(doc.Map, House(doc, "Multi3")));
                Assert.Equal("Multi1", doc.Map.BasicSection.Player);
                Assert.False(Settings(doc, "Multi3").Enabled);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AModsOwnSwitchGoesAlongWithTheSettings(bool settings)
        {
            using (MapDocument doc = new MapDocument(new MobiusEditor.Headless.EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { NamingMod.WithSwitch() })))
            {
                doc.NewMap("Temperate");
                ICoopMap map = (ICoopMap)doc.Plugin;
                string[] On() => new[] { "BadGuy", "Ukraine", "Turkey" }.Where(h => map.GetExtraValue(h, "HarvestBoost") == "yes").ToArray();
                map.SetExtraValue("BadGuy", "HarvestBoost", "yes");
                Change(doc, settings, ("BadGuy", "Ukraine"), ("Ukraine", "BadGuy"));
                Assert.Equal(new[] { settings ? "Ukraine" : "BadGuy" }, On());
                doc.Undo();
                Assert.Equal(new[] { "BadGuy" }, On());
                // A house that only takes over keeps nothing of its own, and the one that gave it all keeps its own settings.
                Change(doc, settings, ("Turkey", "BadGuy"));
                Assert.Equal(settings ? new string[0] : new[] { "BadGuy" }, On());
            }
        }

        [Fact]
        public void APlayersHouseNeverGetsAModsSwitch()
        {
            using (MapDocument doc = new MapDocument(new MobiusEditor.Headless.EditorSession(TestPaths.GameDir, GameType.RedAlert, new[] { NamingMod.WithSwitch() })))
            {
                doc.NewMap("Temperate");
                ICoopMap map = (ICoopMap)doc.Plugin;
                map.SetExtraValue("BadGuy", "HarvestBoost", "yes");
                Change(doc, true, ("BadGuy", "Multi3"));
                Assert.Null(map.GetExtraValue("Multi3", "HarvestBoost"));
            }
        }
    }
}
