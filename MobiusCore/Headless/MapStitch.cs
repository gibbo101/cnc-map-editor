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

        /// <summary>Says how the open map moves.</summary>
        public static string Describe(Size move)
        {
            string[] ways = { move.Width == 0 ? null : Math.Abs(move.Width) + (move.Width > 0 ? " right" : " left"), move.Height == 0 ? null : Math.Abs(move.Height) + (move.Height > 0 ? " down" : " up") };
            return $"The open map is moved {string.Join(" and ", ways.Where(w => w != null))} to make room.";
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
        /// Where two maps of one battlefield meet: the added map's first playable cell goes to <paramref name="Corner"/> once
        /// the open map has moved by <paramref name="Move"/>. The landmark is null when they show the same ground.
        /// </summary>
        public readonly record struct Meeting(Point Corner, Size Move, string Landmark);

        /// <summary>Buildings a battlefield has one of, by Tiberian Dawn's and Red Alert's names.</summary>
        private static readonly string[] Landmarks = { "tmpl", "eye", "mslo", "iron", "pdox" };

        /// <summary>
        /// Where the added map's ground lies on the same ground of the open one, else where a superweapon building that each has
        /// one of stands on itself. Null when there is neither, or the two together are too large for a map.
        /// </summary>
        public static Meeting? FindMeeting(EditorSession session, IGamePlugin open, string mapPath)
        {
            IGamePlugin source = LoadSource(session, open, mapPath);
            string prefix = source.GameInfo.GameType == GameType.TiberianDawn ? TiberianDawnImport.TilePrefix : "";
            foreach (Size shift in SharedGround(source.Map, open.Map, prefix))
            {
                if (RoomFor(open.Map, source.Map.Bounds.Location + shift, source.Map.Bounds.Size) is Size move)
                    return new Meeting(source.Map.Bounds.Location + shift + move, move, null);
            }
            foreach (string landmark in Landmarks)
            {
                if (!(Only(source.Map, landmark, "") is (Point there, _) && Only(open.Map, landmark, TiberianDawnImport.TilePrefix) is (Point here, Building building))) continue;
                Point corner = source.Map.Bounds.Location + new Size(here.X - there.X, here.Y - there.Y);
                if (RoomFor(open.Map, corner, source.Map.Bounds.Size) is Size move) return new Meeting(corner + move, move, building.Type.DisplayName);
            }
            return null;
        }

        /// <summary>The one building of that type at the start of a map, under its own name or a mod's; null when there are none or several.</summary>
        private static (Point, Building)? Only(Map map, string type, string prefix)
        {
            (Point Location, Building Building)[] all = map.Buildings.OfType<Building>().Where(b => b.Occupier.IsPrebuilt
                && (b.Occupier.Type.Name.Equals(type, StringComparison.OrdinalIgnoreCase) || b.Occupier.Type.Name.Equals(prefix + type, StringComparison.OrdinalIgnoreCase)))
                .Select(b => (b.Location, b.Occupier)).ToArray();
            return all.Length == 1 ? all[0] : null;
        }

        /// <summary>How far the open map has to move for an area at that corner of it to lie on the map too; null when the two are too large.</summary>
        private static Size? RoomFor(Map open, Point corner, Size size)
        {
            Rectangle usable = Usable(open.Metrics.Size), both = Rectangle.Union(open.Bounds, new Rectangle(corner, size));
            if (both.Width > usable.Width || both.Height > usable.Height) return null;
            int Into(int low, int high, int first, int last) => low < first ? first - low : high > last ? last - high : 0;
            Size move = new Size(Into(both.Left, both.Right, usable.Left, usable.Right), Into(both.Top, both.Bottom, usable.Top, usable.Bottom));
            return CanMove(open, move) ? move : null;
        }

        /// <summary>
        /// The steps from the added map's cells to the open one's that lay the same ground on itself, best first. Missions of
        /// one battlefield match by two thirds or more there, others by a quarter at the very most.
        /// </summary>
        private static IEnumerable<Size> SharedGround(Map from, Map to, string prefix)
        {
            const int fewestCells = 100, fewestKinds = 40;
            const double fewestShare = 0.4;
            Dictionary<Point, (string, int)> here = Tiles(to, new Rectangle(Point.Empty, to.Metrics.Size), ""), there = Tiles(from, from.Bounds, prefix);
            ILookup<(string, int), Point> places = here.ToLookup(t => t.Value, t => t.Key);
            Dictionary<Size, int> matches = new Dictionary<Size, int>();
            foreach ((Point p, (string, int) tile) in there)
            {
                foreach (Point q in places[tile])
                {
                    Size shift = new Size(q.X - p.X, q.Y - p.Y);
                    matches[shift] = matches.TryGetValue(shift, out int n) ? n + 1 : 1;
                }
            }
            return matches.Where(m => m.Value >= fewestCells).OrderByDescending(m => m.Value).ThenBy(m => m.Key.Height).ThenBy(m => m.Key.Width).Take(20)
                .Select(m => (Shift: m.Key, Share: m.Value / (double)here.Keys.Count(q => from.Bounds.Contains(q - m.Key)),
                    Kinds: there.Where(t => here.TryGetValue(t.Key + m.Key, out (string, int) tile) && tile == t.Value).Select(t => t.Value).Distinct().Count()))
                .Where(m => m.Share >= fewestShare && m.Kinds >= fewestKinds)
                .OrderByDescending(m => m.Share).Select(m => m.Shift);
        }

        /// <summary>Whether everything on a map stays on it when it moves; entries that are kept but not shown can't move.</summary>
        private static bool CanMove(Map map, Size by)
        {
            if (by.IsEmpty) return true;
            Rectangle grid = new Rectangle(Point.Empty, map.Metrics.Size);
            bool Stays(int cell) => map.Metrics.GetLocation(cell, out Point p) && grid.Contains(p + by);
            return map.UnknownEntries.Count == 0 && Usable(map.Metrics.Size).Contains(new Rectangle(map.Bounds.Location + by, map.Bounds.Size))
                && map.Templates.Where(t => t.Value != null && !t.Value.Type.Flags.HasFlag(TemplateTypeFlag.Clear)).All(t => Stays(t.Cell))
                && map.Overlay.Where(t => t.Value != null).All(t => Stays(t.Cell)) && map.Smudge.Where(t => t.Value != null).All(t => Stays(t.Cell))
                && map.CellTriggers.Where(t => t.Value != null).All(t => Stays(t.Cell)) && map.Waypoints.Where(w => w.Cell.HasValue).All(w => Stays(w.Cell.Value))
                && map.Buildings.Concat(map.Technos).All(o => grid.Contains(o.Location + by));
        }

        /// <summary>Moves everything on a map, its playable area included; throws when that would push something off it.</summary>
        public static void Move(Map map, Size by)
        {
            if (by.IsEmpty) return;
            if (!CanMove(map, by)) throw new InvalidOperationException("The open map has no room to move that far.");
            (Point Location, Building Building)[] buildings = map.Buildings.OfType<Building>().Select(b => (b.Location, b.Occupier)).ToArray();
            (Point Location, ICellOccupier Techno)[] technos = map.Technos.Select(t => (t.Location, t.Occupier)).ToArray();
            map.BeginUpdate();
            foreach ((_, Building building) in buildings) map.Buildings.Remove(building);
            foreach ((_, ICellOccupier techno) in technos) map.Technos.Remove(techno);
            Move(map.Templates, by);
            Move(map.Overlay, by);
            Move(map.CellTriggers, by);
            foreach ((Point location, Building building) in buildings) map.Buildings.Add(location + by, building);
            foreach ((Point location, ICellOccupier techno) in technos) map.Technos.Add(location + by, techno);
            Move(map.Smudge, by, s => !s.IsAutoBib);
            map.Bounds = new Rectangle(map.Bounds.Location + by, map.Bounds.Size);
            map.EndUpdate();
            foreach (Waypoint waypoint in map.Waypoints.Where(w => w.Cell.HasValue))
            {
                if (map.Metrics.GetLocation(waypoint.Cell.Value, out Point p) && map.Metrics.GetCell(p + by, out int cell)) waypoint.Cell = cell;
            }
        }

        /// <summary>Moves a layer's cells; the ones that <paramref name="own"/> turns down belong to something else and stay.</summary>
        private static void Move<T>(CellGrid<T> grid, Size by, Func<T, bool> own = null) where T : class
        {
            (int Cell, T Value)[] cells = grid.Where(c => c.Value != null && (own == null || own(c.Value))).ToArray();
            foreach ((int cell, _) in cells) grid[cell] = null;
            foreach ((int cell, T value) in cells)
            {
                if (grid.Metrics.GetLocation(cell, out Point p)) grid[p + by] = value;
            }
        }

        private static Dictionary<Point, (string, int)> Tiles(Map map, Rectangle area, string prefix) =>
            map.Templates.FromPoints().Where(t => t.Value != null && !t.Value.Type.Flags.HasFlag(TemplateTypeFlag.Clear) && area.Contains(t.Point))
                .ToDictionary(t => t.Point, t => (prefix + t.Value.Type.Name.ToLowerInvariant(), t.Value.Icon));

        /// <summary>Loads a map to add, leaving the shared managers and types with the open one; throws when it is of another theatre.</summary>
        private static IGamePlugin LoadSource(EditorSession session, IGamePlugin open, string mapPath)
        {
            if (session.GameType != GameType.RedAlert) throw new InvalidOperationException("Maps can be added only to a Red Alert map.");
            if (!File.Exists(mapPath)) throw new FileNotFoundException("Map not found: " + mapPath, mapPath);
            bool tiberianDawn = session.GameOf(mapPath) == GameType.TiberianDawn;
            try
            {
                EditorSession sourceSession = tiberianDawn ? new EditorSession(session.GameDir, GameType.TiberianDawn, null) : session;
                TheaterType theater = tiberianDawn ? TiberianDawnImport.RequireTheater(session, sourceSession, mapPath) : session.PeekTheater(mapPath);
                if (!theater.Name.Equals(open.Map.Theater.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"It is a {theater.Name} map and the open one is {open.Map.Theater.Name}. A map has one theatre, so only maps of the same one go together.");
                return sourceSession.Load(mapPath, out _);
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
        }

        /// <summary>
        /// Adds a map with its first playable cell at <paramref name="at"/>, in place of the ground and objects there. The open
        /// map keeps its settings, first moves by <paramref name="move"/>, and is left as it was when this throws before copying.
        /// </summary>
        public static void Add(EditorSession session, IGamePlugin open, string mapPath, bool playersAreNod, Point at, out string[] notes, Size move = default)
        {
            if (File.Exists(mapPath)) RequireRoom(open.Map.Metrics.Size, PlayableSize(mapPath), at);
            IGamePlugin source = LoadSource(session, open, mapPath);
            Move(open.Map, move);
            notes = new MapCopy(source, open, session.ModDirs, playersAreNod, at, true).Run().ToArray();
            if (!move.IsEmpty) notes = notes.Prepend(Describe(move)).ToArray();
            open.Dirty = true;
        }
    }
}
