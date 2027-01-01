// The types a placed object can be changed to, by the names the game shows. Two that share a name
// carry the one maps use as well.
using System.Collections.Generic;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Shell
{
    public sealed class TypePicker
    {
        private readonly List<ITechnoType> types;

        /// <summary>The rows to show, in order.</summary>
        public IReadOnlyList<string> Labels { get; }

        public TypePicker(IEnumerable<ITechnoType> types)
        {
            List<(string Label, ITechnoType Type)> rows = types.Select(t => (PaletteItem.From(t).Label, t)).ToList();
            HashSet<string> shared = rows.GroupBy(r => r.Label).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            rows = rows.Select(r => (shared.Contains(r.Label) ? r.Label + " (" + r.Type.Name + ")" : r.Label, r.Type))
                .OrderBy(r => r.Item1, System.StringComparer.OrdinalIgnoreCase).ToList();
            this.types = rows.Select(r => r.Type).ToList();
            Labels = rows.Select(r => r.Label).ToList();
        }

        /// <summary>The type on a row; null for no row.</summary>
        public ITechnoType At(int index) => index >= 0 && index < types.Count ? types[index] : null;

        public int IndexOf(ITechnoType type) => types.IndexOf(type);
    }
}
