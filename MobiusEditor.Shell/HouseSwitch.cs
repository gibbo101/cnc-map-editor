using System;
using MobiusEditor.Headless;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Shell
{
    /// <summary>A yes or no a mod reads from a house's section. Only a house the computer plays has use for one.</summary>
    public static class HouseSwitch
    {
        public static bool AppliesTo(HouseType house) => !house.Name.StartsWith("Multi", StringComparison.OrdinalIgnoreCase);

        public static bool IsOn(ICoopMap map, HouseType house, ManifestHouseSwitch option) =>
            map.GetExtraValue(house.Name, option.Key) is string value && value.Length > 0 && "YT1".Contains(char.ToUpperInvariant(value[0]));

        /// <summary>Writes the setting when it changes; one that is off isn't in the map.</summary>
        public static void Set(ICoopMap map, HouseType house, ManifestHouseSwitch option, bool on)
        {
            if (AppliesTo(house) && IsOn(map, house, option) != on) map.SetExtraValue(house.Name, option.Key, on ? "yes" : null);
        }
    }
}
