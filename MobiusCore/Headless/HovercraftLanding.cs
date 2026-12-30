using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;

namespace MobiusEditor.Headless
{
    /// <summary>
    /// Where a hovercraft of a converted map lands: at the beach Tiberian Dawn picks, on water that Red Alert's hovercraft
    /// can reach. Works on the new map's ground, in its cells.
    /// </summary>
    internal sealed class HovercraftLanding
    {
        /// <summary>How much nearer the beach a landing must be, in cells, for the craft to steer to it and not run straight.</summary>
        private const int Detour = 5;

        private readonly Map from, ra;
        private readonly Func<Point, Point> to;
        private readonly Func<Template, LandType> ground;
        private readonly Dictionary<Point, HashSet<Point>> seas = new Dictionary<Point, HashSet<Point>>();
        private readonly Lazy<int?> water;

        public HovercraftLanding(Map from, Map ra, Func<Point, Point> to, Func<Template, LandType> ground)
        {
            this.from = from;
            this.ra = ra;
            this.to = to;
            this.ground = ground;
            water = new Lazy<int?>(() => Beach() is Point beach && Landing(beach) is Point spot && ra.Metrics.GetCell(spot, out int cell) ? cell : (int?)null);
        }

        /// <summary>The cell of water to unload at; null when the map has no shore for it.</summary>
        public int? Water => water.Value;

        private Rectangle Area => ra.Bounds;

        private LandType Land(Point p) => ra.Templates[p] is Template t ? ground(t) : LandType.Clear;
        private bool IsWater(Point p) => ra.Metrics.Contains(p) && Land(p) == LandType.Water;
        private bool IsPassable(Point p) => Area.Contains(p) && Land(p) is LandType.Clear or LandType.Beach or LandType.Road or LandType.Rough;

        /// <summary>The cells Tiberian Dawn's own objects and trees stand on; a building's apron is free.</summary>
        private HashSet<Point> Occupied()
        {
            IEnumerable<Point> objects = new Rectangle(Point.Empty, from.Metrics.Size).Points().Where(p => from.Technos[p] != null);
            IEnumerable<Point> buildings = from.Buildings.OfType<Building>().Where(b => b.Occupier.IsPrebuilt).SelectMany(b =>
            {
                bool[,] mask = b.Occupier.Type.BaseOccupyMask;
                return new Rectangle(0, 0, mask.GetLength(1), mask.GetLength(0)).Points().Where(p => mask[p.Y, p.X]).Select(p => new Point(b.Location.X + p.X, b.Location.Y + p.Y));
            });
            return objects.Concat(buildings).Select(to).ToHashSet();
        }

        /// <summary>The water below the shore Tiberian Dawn lands at: up from the south edge to the first land, on a column with room ahead.</summary>
        private Point? Beach()
        {
            HashSet<Point> occupied = Occupied();
            List<Point> columns = new List<Point>();
            for (int x = Area.Left; x < Area.Right; ++x)
            {
                int y = Area.Bottom;
                if (!IsWater(new Point(x, y)) || !IsWater(new Point(x, y - 1))) continue;
                while (y > Area.Top && IsWater(new Point(x, y)) && !occupied.Contains(new Point(x, y))) --y;
                bool clear = !Enumerable.Range(0, 3).Any(ahead => occupied.Contains(new Point(x, y - ahead)));
                if (clear && Area.Contains(x, y) && Land(new Point(x, y)) is LandType.Beach or LandType.Clear or LandType.Road) columns.Add(new Point(x, y));
            }
            List<Point> inner = Enumerable.Range(1, Math.Max(0, columns.Count - 2)).Where(i => columns[i - 1].X + 1 == columns[i].X && columns[i].X == columns[i + 1].X - 1).Select(i => columns[i]).ToList();
            List<Point> spots = inner.Count > 0 ? inner : columns;
            if (spots.Count == 0) return null;
            Point spot = spots[spots.Count - Math.Max(1, spots.Count / 4)];
            return new Point(spot.X, spot.Y + 1);
        }

        /// <summary>The water nearest the beach with ground beside it that a craft runs straight to, or steers to where that is much nearer.</summary>
        private Point? Landing(Point beach)
        {
            double Distance(Point p) => Math.Sqrt((p.X - beach.X) * (p.X - beach.X) + (p.Y - beach.Y) * (p.Y - beach.Y));
            List<Point> shore = Area.Points().OrderBy(p => p.Y).ThenBy(p => p.X)
                .Where(p => IsWater(p) && new Rectangle(p.X - 1, p.Y - 1, 3, 3).Points().Any(IsPassable)).OrderBy(Distance).ToList();
            Point? straight = shore.Where(RunsOut).Select(p => (Point?)p).FirstOrDefault(), steered = shore.Where(SteersTo).Select(p => (Point?)p).FirstOrDefault();
            if (straight is Point a && steered is Point b && Distance(a) - Distance(b) > Detour) return b;
            return straight ?? steered;
        }

        /// <summary>Whether open water runs straight off the map on any side.</summary>
        private bool RunsOut(Point p)
        {
            return Lane(p, 0, 1).All(IsWater) || Lane(p, 0, -1).All(IsWater) || Lane(p, 1, 0).All(IsWater) || Lane(p, -1, 0).All(IsWater);
        }

        /// <summary>The cells from a place to just past the edge of the map.</summary>
        private IEnumerable<Point> Lane(Point p, int dx, int dy)
        {
            do
            {
                p.Offset(dx, dy);
                yield return p;
            }
            while (Area.Contains(p));
        }

        private bool SteersTo(Point spot)
        {
            if (!(Entry(spot) is Point entry)) return false;
            if (!seas.TryGetValue(entry, out HashSet<Point> sea)) seas[entry] = sea = SeaFrom(entry);
            return sea.Contains(spot);
        }

        /// <summary>The water a ship sent to a place enters by, as Red Alert picks it for reinforcements; null when that is dry.</summary>
        private Point? Entry(Point spot)
        {
            int rx = spot.X - Area.X, ry = spot.Y - Area.Y;
            Point punt;
            if (Math.Min(rx, Area.Width - rx) < Math.Min(ry, Area.Height - ry))
            {
                int ex = rx < Area.Width / 2 ? -1 : Area.Width, step = ex > Area.X ? -1 : 1;
                for (int i = 0; i < Area.Height; ++i)
                {
                    int y = Area.Y + (ry + i) % Area.Height;
                    if (IsWater(new Point(Area.X + ex, y)) && IsWater(new Point(Area.X + ex + step, y))) return new Point(Area.X + ex + step, y);
                }
                punt = new Point(Area.X + ex, spot.Y);
            }
            else
            {
                int ey = ry < Area.Height / 2 ? -1 : Area.Height, step = ey > Area.Y ? -1 : 1;
                for (int i = 0; i < Area.Width; ++i)
                {
                    int x = Area.X + (rx + i) % Area.Width;
                    if (IsWater(new Point(x, Area.Y + ey)) && IsWater(new Point(x, Area.Y + ey + step))) return new Point(x, Area.Y + ey + step);
                }
                punt = new Point(spot.X, Area.Y + ey);
            }
            return IsWater(punt) ? punt : (Point?)null;
        }

        private HashSet<Point> SeaFrom(Point start)
        {
            HashSet<Point> seen = new HashSet<Point> { start };
            Stack<Point> todo = new Stack<Point>(seen);
            while (todo.Count > 0)
            {
                Point p = todo.Pop();
                foreach (Point next in new Rectangle(p.X - 1, p.Y - 1, 3, 3).Points().Where(n => IsWater(n) && seen.Add(n))) todo.Push(next);
            }
            return seen;
        }
    }
}
