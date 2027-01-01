using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Shell;
using RA = MobiusEditor.RedAlert;

namespace MobiusEditor.App
{
    /// <summary>
    /// Edits the map settings: [Basic], the music and movies, the mission flags, each house and the briefing.
    /// The controls hold working values; OK applies everything as one undo step through the document, Cancel discards.
    /// </summary>
    public partial class MapSettingsWindow : Window
    {
        /// <summary>One house's working values while the dialog is open.</summary>
        private sealed record HouseValues
        {
            public int Credits, TechLevel, IQ, MaxBuilding, MaxUnit, MaxInfantry, MaxVessel;
            public string Edge;
            public bool PlayerControl;
            public AlliesMask Allies;
            /// <summary>The keys of the mods' own switches that are on.</summary>
            public string Switches = "";
        }

        private readonly MapDocument document;
        private readonly Dictionary<string, HouseValues> houseValues = new Dictionary<string, HouseValues>();
        private readonly Dictionary<string, HouseValues> houseValuesAsShown = new Dictionary<string, HouseValues>();
        private string shownHouse;

        public MapSettingsWindow()
        {
            InitializeComponent();
        }

        public MapSettingsWindow(MapDocument document) : this()
        {
            this.document = document;
            Map map = document.Map;
            BasicSection basic = map.BasicSection;
            RA.BasicSection raBasic = basic as RA.BasicSection;
            NameBox.Text = basic.Name;
            AuthorBox.Text = basic.Author;
            HousePicker players = new HousePicker(map.HouseTypes);
            PlayerCombo.ItemsSource = players.Labels;
            PlayerCombo.SelectedIndex = players.IndexOf(basic.Player);
            BasePlayerCombo.ItemsSource = players.Labels;
            BasePlayerCombo.SelectedIndex = players.IndexOf(basic.BasePlayer);
            PercentNud.Value = basic.Percent;
            CarryOverMoneyNud.Value = basic.CarryOverMoney;
            CarryOverCapNud.Value = basic.CarryOverCap;
            SoloCheck.IsChecked = basic.SoloMission;
            ExpansionCheck.IsChecked = basic.ExpansionEnabled;
            BriefingBox.Text = map.BriefingSection.Briefing;

            List<string> themes = new[] { map.ThemeEmpty }.Concat(map.ThemeTypes.Where(t => t != map.ThemeEmpty)).ToList();
            Choose(ThemeCombo, themes, basic.Theme ?? map.ThemeEmpty);
            List<string> movies = new[] { map.MovieEmpty }.Concat(map.MovieTypes.Where(m => m != map.MovieEmpty)).ToList();
            (ComboBox combo, string value)[] movieCombos =
            {
                (IntroCombo, basic.Intro), (BriefCombo, basic.Brief), (ActionCombo, basic.Action), (WinCombo, basic.Win),
                (Win2Combo, basic.Win2), (Win3Combo, basic.Win3), (Win4Combo, basic.Win4), (LoseCombo, basic.Lose),
            };
            foreach ((ComboBox combo, string value) in movieCombos)
            {
                Choose(combo, movies, value ?? map.MovieEmpty);
            }

            CheckBox[] flagChecks = { ToCarryOverCheck, ToInheritCheck, TimerInheritCheck, CivEvacCheck, EndOfGameCheck, NoSpyPlaneCheck,
                SkipScoreCheck, OneTimeOnlyCheck, SkipMapSelectCheck, FillSilosCheck, TruckCrateCheck };
            if (raBasic != null)
            {
                ToCarryOverCheck.IsChecked = raBasic.ToCarryOver;
                ToInheritCheck.IsChecked = raBasic.ToInherit;
                TimerInheritCheck.IsChecked = raBasic.TimerInherit;
                CivEvacCheck.IsChecked = raBasic.CivEvac;
                EndOfGameCheck.IsChecked = raBasic.EndOfGame;
                NoSpyPlaneCheck.IsChecked = raBasic.NoSpyPlane;
                SkipScoreCheck.IsChecked = raBasic.SkipScore;
                OneTimeOnlyCheck.IsChecked = raBasic.OneTimeOnly;
                SkipMapSelectCheck.IsChecked = raBasic.SkipMapSelect;
                FillSilosCheck.IsChecked = raBasic.FillSilos;
                TruckCrateCheck.IsChecked = raBasic.TruckCrate;
            }
            else
            {
                foreach (CheckBox check in flagChecks) check.IsVisible = false;
            }

            ICoopMap switches = document.Plugin as ICoopMap;
            foreach (House house in map.Houses)
            {
                RA.House ra = house as RA.House;
                houseValues[house.Type.Name] = new HouseValues
                {
                    Credits = house.Credits, MaxBuilding = house.MaxBuilding, MaxUnit = house.MaxUnit, Edge = house.Edge, Allies = house.Allies,
                    TechLevel = ra?.TechLevel ?? 0, IQ = ra?.IQ ?? 0, MaxInfantry = ra?.MaxInfantry ?? 0, MaxVessel = ra?.MaxVessel ?? 0,
                    PlayerControl = ra?.PlayerControl ?? false,
                    Switches = switches == null ? "" : string.Join(" ", switches.HouseSwitches.Where(o => HouseSwitch.IsOn(switches, house.Type, o)).Select(o => o.Key)),
                };
            }
            bool raHouses = map.Houses.Any(h => h is RA.House);
            foreach (Control c in new Control[] { TechLevelNud, IQNud, MaxInfantryNud, MaxVesselNud, PlayerControlCheck }) c.IsVisible = raHouses;
            EdgeCombo.ItemsSource = Globals.MapEdges;
            foreach (HouseType ally in map.HousesForAlliances.Select(h => h.Type))
            {
                AlliesPanel.Children.Add(new CheckBox { Content = ally.Label, Tag = ally.ID });
            }
            foreach (ManifestHouseSwitch option in switches?.HouseSwitches ?? Array.Empty<ManifestHouseSwitch>())
            {
                CheckBox box = new CheckBox { Content = option.Label, Tag = option.Key };
                if (!string.IsNullOrWhiteSpace(option.Tip)) ToolTip.SetTip(box, option.Tip);
                SwitchesPanel.Children.Add(box);
            }
            receivers = new HousePicker(map.Houses.Select(h => h.Type), withNone: true);
            GiveCombo.ItemsSource = new[] { "Nobody" }.Concat(receivers.Labels.Skip(1)).ToList();
            GiveCombo.SelectionChanged += (s, e) =>
            {
                HouseType to = receivers.At(GiveCombo.SelectedIndex);
                GiveSettingsCheck.IsEnabled = to != null;
                if (!showingHouse) GiveSettingsCheck.IsChecked = to != null && HouseContents.Of(map, to).IsEmpty;
            };
            HousePicker houses = new HousePicker(map.Houses.Select(h => h.Type));
            HouseCombo.ItemsSource = houses.Labels;
            HouseCombo.SelectionChanged += (s, e) => ShowHouse(houses.NameAt(HouseCombo.SelectedIndex));
            HouseCombo.SelectedIndex = 0;

            ShowCoop();
            rulesAsOpened = Lines(document.Plugin.GetExtraIniText());
            RulesBox.Text = rulesAsOpened;

            OkButton.Click += (s, e) =>
            {
                StoreShownHouse();
                if (!RulesAccepted()) return;
                document.EditMapSettings(() =>
                {
                    if (RulesChanged) document.Plugin.SetExtraIniText(RulesBox.Text, out _, out _);
                    basic.Name = NameBox.Text;
                    basic.Author = AuthorBox.Text;
                    if (players.NameAt(PlayerCombo.SelectedIndex) is string player) basic.Player = player;
                    if (players.NameAt(BasePlayerCombo.SelectedIndex) is string basePlayer) basic.BasePlayer = basePlayer;
                    basic.Percent = (int)(PercentNud.Value ?? basic.Percent);
                    basic.CarryOverMoney = (int)(CarryOverMoneyNud.Value ?? basic.CarryOverMoney);
                    basic.CarryOverCap = (int)(CarryOverCapNud.Value ?? basic.CarryOverCap);
                    basic.SoloMission = SoloCheck.IsChecked == true;
                    basic.ExpansionEnabled = ExpansionCheck.IsChecked == true;
                    map.BriefingSection.Briefing = BriefingBox.Text;
                    if (ThemeCombo.SelectedItem is string theme) basic.Theme = theme;
                    basic.Intro = (string)IntroCombo.SelectedItem;
                    basic.Brief = (string)BriefCombo.SelectedItem;
                    basic.Action = (string)ActionCombo.SelectedItem;
                    basic.Win = (string)WinCombo.SelectedItem;
                    basic.Win2 = (string)Win2Combo.SelectedItem;
                    basic.Win3 = (string)Win3Combo.SelectedItem;
                    basic.Win4 = (string)Win4Combo.SelectedItem;
                    basic.Lose = (string)LoseCombo.SelectedItem;
                    if (raBasic != null)
                    {
                        raBasic.ToCarryOver = ToCarryOverCheck.IsChecked == true;
                        raBasic.ToInherit = ToInheritCheck.IsChecked == true;
                        raBasic.TimerInherit = TimerInheritCheck.IsChecked == true;
                        raBasic.CivEvac = CivEvacCheck.IsChecked == true;
                        raBasic.EndOfGame = EndOfGameCheck.IsChecked == true;
                        raBasic.NoSpyPlane = NoSpyPlaneCheck.IsChecked == true;
                        raBasic.SkipScore = SkipScoreCheck.IsChecked == true;
                        raBasic.OneTimeOnly = OneTimeOnlyCheck.IsChecked == true;
                        raBasic.SkipMapSelect = SkipMapSelectCheck.IsChecked == true;
                        raBasic.FillSilos = FillSilosCheck.IsChecked == true;
                        raBasic.TruckCrate = TruckCrateCheck.IsChecked == true;
                    }
                    foreach (House house in map.Houses)
                    {
                        HouseValues v = houseValues[house.Type.Name];
                        bool changed = houseValuesAsShown.TryGetValue(house.Type.Name, out HouseValues shown) && v != shown;
                        // Only a house with a section of its own is saved. In a co-op mission a player's section is a seat.
                        if (changed && !(CoopCheck.IsChecked == true && house.Type.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase))) house.Enabled = true;
                        house.Credits = v.Credits;
                        house.MaxBuilding = v.MaxBuilding;
                        house.MaxUnit = v.MaxUnit;
                        house.Edge = v.Edge;
                        house.Allies = v.Allies;
                        if (house is RA.House ra)
                        {
                            ra.TechLevel = v.TechLevel;
                            ra.IQ = v.IQ;
                            ra.MaxInfantry = v.MaxInfantry;
                            ra.MaxVessel = v.MaxVessel;
                            ra.PlayerControl = v.PlayerControl;
                        }
                        // One that wasn't touched stays as the map or its changed rules have it.
                        foreach (ManifestHouseSwitch option in switches?.HouseSwitches ?? Array.Empty<ManifestHouseSwitch>())
                        {
                            bool on = v.Switches.Split(' ').Contains(option.Key);
                            if (changed && on != shown.Switches.Split(' ').Contains(option.Key)) HouseSwitch.Set(switches, house.Type, option, on);
                        }
                    }
                    if (coop != null && StoreCoop()) coop.Apply((ICoopMap)document.Plugin);
                    HouseChange change = new HouseChange();
                    foreach ((HouseType from, (HouseType to, bool settings)) in gifts) change.Give(from, to, settings);
                    if (gifts.Count > 0) change.Apply(document.Plugin);
                });
                Close();
            };
            CancelButton.Click += (s, e) => Close();
        }

        /// <summary>The houses that give all they have away, and to whom.</summary>
        private readonly Dictionary<HouseType, (HouseType To, bool Settings)> gifts = new Dictionary<HouseType, (HouseType, bool)>();
        private HousePicker receivers;
        private bool showingHouse;
        private CoopSettings coop;
        private string rulesAsOpened, rulesWarnedAbout;
        private static readonly string[] SideLabels = CoopSettings.Sides.Select(side => side ?? "The player's choice").ToArray();

        private void ShowCoop()
        {
            coop = document.Plugin is ICoopMap map ? CoopSettings.Read(map) : null;
            CoopTab.IsVisible = coop != null;
            if (coop == null) return;
            CoopCheck.IsChecked = CoopPanel.IsEnabled = coop.IsCoop;
            CoopCheck.IsCheckedChanged += (s, e) => CoopPanel.IsEnabled = CoopCheck.IsChecked == true;
            SeatsNud.Value = coop.Seats;
            HandOverPanel.IsVisible = coop.HandOver != null;
            HandOverCheck.Content = $"Player 1 takes over what {coop.HandOver?.Name} has";
            for (int i = 0; i < CoopSettings.MaxSeats; i++)
            {
                string side = coop.SeatSides[i];
                int known = Array.FindIndex(CoopSettings.Sides, x => string.Equals(x, side, StringComparison.OrdinalIgnoreCase));
                ComboBox sides = new ComboBox { ItemsSource = known >= 0 ? SideLabels : SideLabels.Append(side).ToArray(), SelectedIndex = known >= 0 ? known : SideLabels.Length, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                Grid row = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*"), IsVisible = i < coop.Seats };
                row.Children.Add(new TextBlock { Text = "Player " + (i + 1), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                Grid.SetColumn(sides, 1);
                row.Children.Add(sides);
                SeatsPanel.Children.Add(row);
            }
            SeatsNud.ValueChanged += (s, e) =>
            {
                for (int i = 0; i < SeatsPanel.Children.Count; i++) SeatsPanel.Children[i].IsVisible = i < (SeatsNud.Value ?? 2);
            };
        }

        /// <summary>Takes over what the co-op tab shows; false when it is as it was opened.</summary>
        private bool StoreCoop()
        {
            bool changed = coop.IsCoop != (CoopCheck.IsChecked == true) || coop.Seats != (int)(SeatsNud.Value ?? coop.Seats);
            coop.IsCoop = CoopCheck.IsChecked == true;
            if (HandOverCheck.IsChecked != true) coop.HandOver = null;
            coop.Seats = (int)(SeatsNud.Value ?? coop.Seats);
            for (int i = 0; i < CoopSettings.MaxSeats; i++)
            {
                int index = ((Grid)SeatsPanel.Children[i]).Children.OfType<ComboBox>().First().SelectedIndex;
                string side = index < 0 || index >= CoopSettings.Sides.Length ? coop.SeatSides[i] : CoopSettings.Sides[index];
                changed |= !string.Equals(side, coop.SeatSides[i], StringComparison.OrdinalIgnoreCase);
                coop.SeatSides[i] = side;
            }
            return changed;
        }

        private static string Lines(string text) => (text ?? "").Replace("\r\n", "\n");
        private bool RulesChanged => Lines(RulesBox.Text) != rulesAsOpened;

        /// <summary>Shows what is wrong with changed rules once; pressing OK again takes them as they are.</summary>
        private bool RulesAccepted()
        {
            if (!RulesChanged || RulesBox.Text == rulesWarnedAbout) return true;
            IEnumerable<string> notes = document.Plugin.TestSetExtraIniText(RulesBox.Text, SoloCheck.IsChecked == true, ExpansionCheck.IsChecked == true, out _);
            if (notes != null && !notes.Any()) return true;
            Tabs.SelectedItem = RulesTab;
            RulesNotes.Text = notes == null ? "These rules can't be read. Each line belongs under a [Section] and looks like Key=Value." : string.Join("\n", notes) + "\nPress OK again to keep them anyway.";
            if (notes != null) rulesWarnedAbout = RulesBox.Text;
            return false;
        }

        /// <summary>Offers the choices and selects the map's value, adding it when the list lacks it so OK keeps it.</summary>
        private static void Choose(ComboBox combo, List<string> choices, string value)
        {
            string known = choices.FirstOrDefault(c => c.Equals(value, StringComparison.OrdinalIgnoreCase));
            combo.ItemsSource = known != null ? choices : new[] { value }.Concat(choices).ToList();
            combo.SelectedItem = known ?? value;
        }

        private void ShowHouse(string name)
        {
            StoreShownHouse();
            shownHouse = name;
            if (name == null || !houseValues.TryGetValue(name, out HouseValues v)) return;
            CreditsNud.Value = v.Credits;
            TechLevelNud.Value = v.TechLevel;
            IQNud.Value = v.IQ;
            MaxBuildingNud.Value = v.MaxBuilding;
            MaxUnitNud.Value = v.MaxUnit;
            MaxInfantryNud.Value = v.MaxInfantry;
            MaxVesselNud.Value = v.MaxVessel;
            EdgeCombo.SelectedItem = Globals.MapEdges.FirstOrDefault(e => e.Equals(v.Edge, StringComparison.OrdinalIgnoreCase));
            PlayerControlCheck.IsChecked = v.PlayerControl;
            foreach (CheckBox ally in AlliesPanel.Children.OfType<CheckBox>()) ally.IsChecked = v.Allies.Contains((int)ally.Tag);
            HouseType house = document.Map.HouseTypes.First(h => h.Equals(name));
            SwitchesPanel.IsEnabled = HouseSwitch.AppliesTo(house);
            foreach (CheckBox box in SwitchesPanel.Children.OfType<CheckBox>()) box.IsChecked = v.Switches.Split(' ').Contains((string)box.Tag);
            bool gives = gifts.TryGetValue(house, out (HouseType To, bool Settings) gift);
            showingHouse = true;
            HasLabel.Text = "On the map it has: " + HouseContents.Of(document.Map, house) + ".";
            GiveCombo.SelectedIndex = gives ? receivers.IndexOf(gift.To.Name) : 0;
            GiveSettingsCheck.IsChecked = gives && gift.Settings;
            showingHouse = false;
            StoreShownHouse();
            houseValuesAsShown.TryAdd(name, v with { });
        }

        private void StoreShownHouse()
        {
            if (shownHouse == null || !houseValues.TryGetValue(shownHouse, out HouseValues v)) return;
            v.Credits = (int)(CreditsNud.Value ?? v.Credits);
            v.TechLevel = (int)(TechLevelNud.Value ?? v.TechLevel);
            v.IQ = (int)(IQNud.Value ?? v.IQ);
            v.MaxBuilding = (int)(MaxBuildingNud.Value ?? v.MaxBuilding);
            v.MaxUnit = (int)(MaxUnitNud.Value ?? v.MaxUnit);
            v.MaxInfantry = (int)(MaxInfantryNud.Value ?? v.MaxInfantry);
            v.MaxVessel = (int)(MaxVesselNud.Value ?? v.MaxVessel);
            if (EdgeCombo.SelectedItem is string edge) v.Edge = edge;
            v.PlayerControl = PlayerControlCheck.IsChecked == true;
            v.Switches = string.Join(" ", SwitchesPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag));
            AlliesMask allies = new AlliesMask(0);
            foreach (CheckBox ally in AlliesPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true)) allies.Set((int)ally.Tag);
            v.Allies = allies;
            HouseType house = document.Map.HouseTypes.First(h => h.Equals(shownHouse)), to = receivers.At(GiveCombo.SelectedIndex);
            if (to != null && to != house) gifts[house] = (to, GiveSettingsCheck.IsChecked == true);
            else gifts.Remove(house);
        }
    }
}
