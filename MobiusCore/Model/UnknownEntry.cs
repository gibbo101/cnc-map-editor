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
        public UnknownEntry(string section, string key, string value, string reason, bool isKnownContent = false)
        {
            Section = section;
            Key = key;
            Value = value;
            Reason = reason;
            IsKnownContent = isKnownContent;
        }
        public override string ToString() => $"[{Section}] {Key}={Value} ({Reason})";
    }
}
