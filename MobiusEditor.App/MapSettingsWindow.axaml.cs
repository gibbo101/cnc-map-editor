using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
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
        private sealed class HouseValues
        {
            public int Credits, TechLevel, IQ, MaxBuilding, MaxUnit, MaxInfantry, MaxVessel;
            public string Edge;
            public bool PlayerControl;
            public AlliesMask Allies;
        }

        private readonly MapDocument document;
        private readonly Dictionary<string, HouseValues> houseValues = new Dictionary<string, HouseValues>();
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
            List<string> houses = map.HouseTypes.Select(h => h.Name).ToList();
            PlayerCombo.ItemsSource = houses;
            PlayerCombo.SelectedItem = houses.FirstOrDefault(h => h.Equals(basic.Player, StringComparison.OrdinalIgnoreCase));
            BasePlayerCombo.ItemsSource = houses;
            BasePlayerCombo.SelectedItem = houses.FirstOrDefault(h => h.Equals(basic.BasePlayer, StringComparison.OrdinalIgnoreCase));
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

            foreach (House house in map.Houses)
            {
                RA.House ra = house as RA.House;
                houseValues[house.Type.Name] = new HouseValues
                {
                    Credits = house.Credits, MaxBuilding = house.MaxBuilding, MaxUnit = house.MaxUnit, Edge = house.Edge, Allies = house.Allies,
                    TechLevel = ra?.TechLevel ?? 0, IQ = ra?.IQ ?? 0, MaxInfantry = ra?.MaxInfantry ?? 0, MaxVessel = ra?.MaxVessel ?? 0,
                    PlayerControl = ra?.PlayerControl ?? false,
                };
            }
            bool raHouses = map.Houses.Any(h => h is RA.House);
            foreach (Control c in new Control[] { TechLevelNud, IQNud, MaxInfantryNud, MaxVesselNud, PlayerControlCheck }) c.IsVisible = raHouses;
            EdgeCombo.ItemsSource = Globals.MapEdges;
            foreach (HouseType ally in map.HouseTypes.Where(h => h.IsForAlliances))
            {
                AlliesPanel.Children.Add(new CheckBox { Content = ally.Name, Tag = ally.ID });
            }
            HouseCombo.ItemsSource = houseValues.Keys.ToList();
            HouseCombo.SelectionChanged += (s, e) => ShowHouse(HouseCombo.SelectedItem as string);
            HouseCombo.SelectedItem = houseValues.Keys.FirstOrDefault();

            OkButton.Click += (s, e) =>
            {
                StoreShownHouse();
                document.EditMapSettings(() =>
                {
                    basic.Name = NameBox.Text;
                    basic.Author = AuthorBox.Text;
                    if (PlayerCombo.SelectedItem is string player) basic.Player = player;
                    if (BasePlayerCombo.SelectedItem is string basePlayer) basic.BasePlayer = basePlayer;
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
                        house.Credits = v.Credits;
                        house.MaxBuilding = v.MaxBuilding;
                        house.MaxUnit = v.MaxUnit;
                        house.Edge = v.Edge;
                        house.Allies = v.Allies;
                        if (house is RA.House ra)
                        {
                            ra.HasTechLevel |= ra.TechLevel != v.TechLevel;
                            ra.TechLevel = v.TechLevel;
                            ra.IQ = v.IQ;
                            ra.MaxInfantry = v.MaxInfantry;
                            ra.MaxVessel = v.MaxVessel;
                            ra.PlayerControl = v.PlayerControl;
                        }
                    }
                });
                Close();
            };
            CancelButton.Click += (s, e) => Close();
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
            AlliesMask allies = new AlliesMask(0);
            foreach (CheckBox ally in AlliesPanel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true)) allies.Set((int)ally.Tag);
            v.Allies = allies;
        }
    }
}
