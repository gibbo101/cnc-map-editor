using System;

namespace MobiusEditor.Model
{
    /// <summary>
    /// A map-file entry the editor cannot show: an object type the active profile does not know, or
    /// known content with no place on the map. Kept verbatim so saving never silently drops it.
    /// </summary>
    public sealed class UnknownEntry
    {
        public string Section { get; }
        public string Key { get; }
        public string Value { get; }
        public string Reason { get; }
        /// <summary>Every type the entry names is known; it only has no place on the map.</summary>
        public bool IsKnownContent { get; }
        /// <summary>The mod whose type the entry names; null for the game's own and for unknown types.</summary>
        public string ModSource { get; }
        public UnknownEntry(string section, string key, string value, string reason, bool isKnownContent = false, string modSource = null)
        {
            Section = section;
            Key = key;
            Value = value;
            Reason = reason;
            IsKnownContent = isKnownContent;
            ModSource = modSource;
        }

        /// <summary>The same entry under another key.</summary>
        public UnknownEntry WithKey(string key) => new UnknownEntry(Section, key, Value, Reason, IsKnownContent, ModSource);

        /// <summary>
        /// The entry with one trigger's name replaced by another. Itself when it doesn't name the
        /// trigger; null when it is a cell trigger left without one.
        /// </summary>
        public UnknownEntry WithTriggerRenamed(string from, string to)
        {
            string[] tokens = Value.Split(',');
            int token = TriggerToken(Section);
            if (token < 0 || token >= tokens.Length || !tokens[token].Trim().Equals(from, StringComparison.OrdinalIgnoreCase)) return this;
            if (token == 0 && Trigger.IsEmpty(to)) return null;
            tokens[token] = to;
            return new UnknownEntry(Section, Key, String.Join(",", tokens), Reason, IsKnownContent, ModSource);
        }

        private static int TriggerToken(string section)
        {
            switch (section.ToUpperInvariant())
            {
                case "CELLTRIGGERS": return 0;
                case "TERRAIN": return 1;
                case "STRUCTURES": return 5;
                case "UNITS":
                case "SHIPS":
                case "AIRCRAFT": return 6;
                case "INFANTRY": return 7;
                default: return -1;
            }
        }
        public override string ToString() => $"[{Section}] {Key}={Value} ({Reason})";
    }
}
