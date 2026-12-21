//
// The houses a dialog offers: shown by label ("GDI (GoodGuy)" when a mod names the house),
// chosen by position, so the text on screen never stands in for the name a map uses.
using System;
using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Model;

namespace MobiusEditor.Shell
{
    public sealed class HousePicker
    {
        private readonly List<HouseType> houses;

        /// <summary>The rows to show, in order.</summary>
        public IReadOnlyList<string> Labels { get; }

        /// <summary>With withNone the first row is "None", the house of a trigger that has none.</summary>
        public HousePicker(IEnumerable<HouseType> houses, bool withNone = false)
        {
            this.houses = houses.ToList();
            if (withNone) this.houses.Insert(0, null);
            Labels = this.houses.Select(h => h?.Label ?? House.None).ToList();
        }

        /// <summary>The house on a row; null for "None" and for no row.</summary>
        public HouseType At(int index) => index >= 0 && index < houses.Count ? houses[index] : null;

        /// <summary>The name maps use for the house on a row; null for no row.</summary>
        public string NameAt(int index) => index >= 0 && index < houses.Count ? houses[index]?.Name ?? House.None : null;

        /// <summary>The row of the house maps call name, ignoring case; -1 when it isn't offered.</summary>
        public int IndexOf(string name) => houses.FindIndex(h => (h?.Name ?? House.None).Equals(name, StringComparison.OrdinalIgnoreCase));
    }
}
