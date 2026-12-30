using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Headless
{
    /// <summary>What the ground of the mods' own tiles is in the game, read from the tile files the mods ship.</summary>
    internal sealed class ModTileLands : IDisposable
    {
        private readonly List<MixFile> archives = new List<MixFile>();
        private readonly Dictionary<TemplateType, LandType[]> read = new Dictionary<TemplateType, LandType[]>();
        private readonly string extension;

        /// <param name="theater">The map's theatre: "TDTemperate" tiles end in .TEM, "Desert" ones in .DES.</param>
        public ModTileLands(IEnumerable<string> modDirs, TheaterType theater)
        {
            string name = theater.Name.StartsWith("TD", StringComparison.OrdinalIgnoreCase) ? theater.Name.Substring(2) : theater.Name;
            extension = "." + name.Substring(0, 3).ToLowerInvariant();
            foreach (string dir in modDirs.Select(d => PlatformPath.Resolve(Path.Combine(d, "ccdata"))).Where(Directory.Exists))
            {
                foreach (string file in Directory.EnumerateFiles(dir).Where(f => f.EndsWith(".mix", StringComparison.OrdinalIgnoreCase) && MixFile.CheckValidMix(f, true))) archives.Add(new MixFile(file));
            }
        }

        /// <summary>The ground of one cell of a template; the editor's own list says it where no mod ships the tile.</summary>
        public LandType Of(Template template)
        {
            TemplateType type = template.Type;
            if (!read.TryGetValue(type, out LandType[] lands))
            {
                byte[] file = archives.Select(a => a.ReadFile(type.Name + extension)).FirstOrDefault(f => f != null);
                read[type] = lands = file == null ? null : TemplateType.ReadLandTypes(file, out _, out _, out _);
            }
            return lands != null && template.Icon < lands.Length ? lands[template.Icon] : type.GetLandType(template.Icon);
        }

        public void Dispose() => archives.ForEach(a => a.Dispose());
    }
}
