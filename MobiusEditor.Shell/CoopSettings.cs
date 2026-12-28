using System;
using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Shell
{
    /// <summary>A co-op mission's own settings: the flag, how many play it and the side each plays.</summary>
    public sealed class CoopSettings
    {
        public const int MaxSeats = 8;
        /// <summary>The sides a mod's lobby can hold a player to; null leaves the pick to the player.</summary>
        public static readonly string[] Sides = { null, "Allies", "Soviet", "GDI", "Nod" };

        public bool IsCoop { get; set; }
        public int Seats { get; set; } = 2;
        public string[] SeatSides { get; } = new string[MaxSeats];

        public static CoopSettings Read(ICoopMap plugin)
        {
            CoopSettings settings = new CoopSettings { IsCoop = plugin.IsCoopMission };
            if (settings.IsCoop) settings.Seats = Math.Clamp(plugin.CoopSeats.Count(), 1, MaxSeats);
            for (int i = 0; i < MaxSeats; i++) settings.SeatSides[i] = plugin.GetExtraValue(SeatName(i), "Side");
            return settings;
        }

        /// <summary>
        /// Makes the map a co-op mission: only the players' houses keep a section, since the lobby counts a seat for each,
        /// and they are each other's allies. Turning it off only takes the flag away.
        /// </summary>
        public void Apply(ICoopMap plugin)
        {
            if (!IsCoop)
            {
                if (plugin.IsCoopMission) plugin.SetExtraValue("Basic", "IsCoopMode", null);
                return;
            }
            if (!plugin.IsCoopMission) plugin.SetExtraValue("Basic", "IsCoopMode", "yes");
            Map map = plugin.Map;
            map.BasicSection.SoloMission = false;
            Dictionary<int, HouseType> seats = Enumerable.Range(0, MaxSeats).Select(i => (Index: i, House: map.HouseTypes.FirstOrDefault(h => h.Name == SeatName(i)))).Where(s => s.House != null).ToDictionary(s => s.Index, s => s.House);
            if (!seats.Any(s => s.Key < Seats && s.Value.Name.Equals(map.BasicSection.Player, StringComparison.OrdinalIgnoreCase))) map.BasicSection.Player = SeatName(0);
            foreach ((int index, HouseType seat) in seats)
            {
                House house = map.Houses.First(h => h.Type == seat);
                house.Enabled = index < Seats;
                plugin.SetExtraValue(seat.Name, "Side", house.Enabled ? SeatSides[index] : null);
                AlliesMask allies = house.Allies;
                foreach ((int other, HouseType otherSeat) in seats)
                {
                    if (other < Seats) allies.Set(otherSeat.ID);
                    else allies.Clear(otherSeat.ID);
                }
                if (house.Enabled) house.Allies = allies;
            }
        }

        private static string SeatName(int index) => "Multi" + (index + 1);
    }
}
