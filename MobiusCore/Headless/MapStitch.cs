using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Headless
{
    /// <summary>Puts another map's playable area into an open Red Alert map of the same theatre.</summary>
    public static class MapStitch
    {
        /// <summary>The size of the playable area a map file declares.</summary>
        public static Size PlayableSize(string mapPath)
        {
            INI ini = new INI();
            ini.Parse(File.ReadAllText(mapPath));
            INISection map = ini.Sections["Map"];
            int Read(string key) => int.TryParse(map?.TryGetValue(key), out int value) ? value : 0;
            Size size = new Size(Read("Width"), Read("Height"));
            return size.Width > 0 && size.Height > 0 ? size : throw new InvalidOperationException(Path.GetFileName(mapPath) + " doesn't say how large it is.");
        }

        /// <summary>The cells a playable area may use: a map keeps one cell free on every side.</summary>
        private static Rectangle Usable(Size grid) => new Rectangle(1, 1, grid.Width - 2, grid.Height - 2);

        internal static void RequireRoom(Size grid, Size size, Point at)
        {
            Rectangle usable = Usable(grid);
            if (!usable.Contains(new Rectangle(at, size)))
                throw new InvalidOperationException($"It is {size.Width} by {size.Height} cells and doesn't fit at {at.X},{at.Y}: the map's cells run from {usable.Left},{usable.Top} to {usable.Right - 1},{usable.Bottom - 1}.");
        }

        /// <summary>Whether anything stands or is painted in the area.</summary>
        public static bool IsEmpty(Map map, Rectangle area) => !area.Points().Any(p => map.Metrics.Contains(p)
            && (map.Templates[p] != null || map.Overlay[p] != null || map.Technos[p] != null || map.Buildings[p] != null));

        /// <summary>The first empty place for an area of that size: beside the playable area, else in a corner of the map; null when there is none.</summary>
        public static Point? FindRoom(Map map, Size size)
        {
            Rectangle usable = Usable(map.Metrics.Size), bounds = map.Bounds;
            Point[] places =
            {
                new Point(bounds.Right, bounds.Top), new Point(bounds.Left, bounds.Bottom), new Point(bounds.Left - size.Width, bounds.Top), new Point(bounds.Left, bounds.Top - size.Height),
                usable.Location, new Point(usable.Right - size.Width, usable.Top), new Point(usable.Left, usable.Bottom - size.Height), new Point(usable.Right - size.Width, usable.Bottom - size.Height),
            };
            return places.Where(p => usable.Contains(new Rectangle(p, size)) && IsEmpty(map, new Rectangle(p, size))).Select(p => (Point?)p).FirstOrDefault();
        }

        /// <summary>
        /// Adds a map with its first playable cell at <paramref name="at"/>. Its ground replaces what is there; objects already
        /// there stay. The open map keeps its settings, and is left as it was when this throws before copying.
        /// </summary>
        public static void Add(EditorSession session, IGamePlugin open, string mapPath, bool playersAreNod, Point at, out string[] notes)
        {
            if (session.GameType != GameType.RedAlert) throw new InvalidOperationException("Maps can be added only to a Red Alert map.");
            if (!File.Exists(mapPath)) throw new FileNotFoundException("Map not found: " + mapPath, mapPath);
            RequireRoom(open.Map.Metrics.Size, PlayableSize(mapPath), at);
            bool tiberianDawn = session.GameOf(mapPath) == GameType.TiberianDawn;
            IGamePlugin source;
            try
            {
                EditorSession sourceSession = tiberianDawn ? new EditorSession(session.GameDir, GameType.TiberianDawn, null) : session;
                TheaterType theater = tiberianDawn ? TiberianDawnImport.RequireTheater(session, sourceSession, mapPath) : session.PeekTheater(mapPath);
                if (!theater.Name.Equals(open.Map.Theater.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"It is a {theater.Name} map and the open one is {open.Map.Theater.Name}. A map has one theatre, so only maps of the same one go together.");
                source = sourceSession.Load(mapPath, out _);
            }
            finally
            {
                session.Claim(open.Map.Theater);
                if (!tiberianDawn)
                {
                    // Maps of one game share their types, which the other map's rules have changed.
                    open.Map.InitTheater(open.GameInfo);
                    open.SetExtraIniText(open.GetExtraIniText(), out _, out _);
                }
            }
            notes = new MapCopy(source, open.Map, playersAreNod, at, true).Run().ToArray();
            open.Dirty = true;
        }
    }
}
