using System.Collections.Generic;
using MobiusEditor.Headless;
using MobiusEditor.Model;

namespace MobiusEditor.Interface
{
    /// <summary>A map that can be played as a co-op mission by a mod that supports them.</summary>
    public interface ICoopMap
    {
        Map Map { get; }
        bool IsCoopMission { get; }
        /// <summary>The players of a co-op mission: the multiplayer houses the map has a section for.</summary>
        IEnumerable<House> CoopSeats { get; }
        /// <summary>The yes or no settings the loaded mods add to a house, each key once.</summary>
        IReadOnlyList<ManifestHouseSwitch> HouseSwitches { get; }
        /// <summary>The value of a key the map holds beyond the editor's own settings; null when it isn't there.</summary>
        string GetExtraValue(string section, string key);
        /// <summary>Sets such a key, or removes it when the value is null.</summary>
        void SetExtraValue(string section, string key, string value);
    }
}
