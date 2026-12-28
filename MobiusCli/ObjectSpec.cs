using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace MobiusCli
{
    /// <summary>One edit operand, <c>&lt;name&gt;@&lt;x&gt;,&lt;y&gt;[:&lt;property&gt;=&lt;value&gt;,...]</c>; an operand that only points at a cell has no name.</summary>
    internal sealed class ObjectSpec
    {
        public string Name { get; private set; }
        public Point At { get; private set; }
        private readonly Dictionary<string, string> properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The property's text, or null when it isn't given.</summary>
        public string this[string property] => properties.TryGetValue(property, out string value) ? value : null;

        public static ObjectSpec Named(string value)
        {
            int at = value.IndexOf('@');
            if (at <= 0) throw new ArgumentException($"expected <name>@<x>,<y>, got '{value}'");
            ObjectSpec spec = Cell(value.Substring(at + 1));
            spec.Name = value.Substring(0, at);
            return spec;
        }

        public static ObjectSpec Cell(string value)
        {
            int colon = value.IndexOf(':');
            ObjectSpec spec = new ObjectSpec { At = ParsePoint(colon < 0 ? value : value.Substring(0, colon)) };
            if (colon < 0) return spec;
            foreach (string pair in value.Substring(colon + 1).Split(','))
            {
                int equals = pair.IndexOf('=');
                if (equals <= 0 || equals == pair.Length - 1) throw new ArgumentException($"expected <property>=<value>, got '{pair}'");
                if (!spec.properties.TryAdd(pair.Substring(0, equals).Trim(), pair.Substring(equals + 1).Trim()))
                {
                    throw new ArgumentException($"'{pair.Substring(0, equals).Trim()}' is given twice in '{value}'");
                }
            }
            return spec;
        }

        /// <summary>Refuses any property this kind of operand doesn't have.</summary>
        public void Accept(string kind, params string[] accepted)
        {
            string unknown = properties.Keys.FirstOrDefault(p => !accepted.Contains(p, StringComparer.OrdinalIgnoreCase));
            if (unknown == null) return;
            throw new ArgumentException($"{kind} has no property '{unknown}' here" + (accepted.Length == 0 ? "" : $"; it takes {string.Join(", ", accepted)}"));
        }

        internal static Point ParsePoint(string value)
        {
            string[] parts = value.Split(',');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y))
            {
                throw new ArgumentException($"expected <x>,<y>, got '{value}'");
            }
            return new Point(x, y);
        }
    }
}
