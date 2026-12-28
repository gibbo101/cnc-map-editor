using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Shell
{
    /// <summary>What stands on a map and where, its ground, waypoints, cell triggers and playable area: enough to put it back after a change to all of it.</summary>
    internal sealed class MapContents
    {
        private readonly Rectangle bounds;
        private readonly int?[] waypoints;
        private readonly Template[] templates;
        private readonly Overlay[] overlay;
        private readonly Smudge[] smudge;
        private readonly CellTrigger[] cellTriggers;
        private readonly List<(Point Location, Building Building)> buildings;
        private readonly List<(Point Location, ICellOccupier Techno)> technos;

        public MapContents(Map map)
        {
            bounds = map.Bounds;
            waypoints = map.Waypoints.Select(w => w.Cell).ToArray();
            templates = Cells(map.Templates);
            overlay = Cells(map.Overlay);
            smudge = Cells(map.Smudge);
            cellTriggers = Cells(map.CellTriggers);
            buildings = map.Buildings.OfType<Building>().ToList();
            technos = map.Technos.ToList();
        }

        private static T[] Cells<T>(CellGrid<T> grid) where T : class => Enumerable.Range(0, grid.Length).Select(cell => grid[cell]).ToArray();

        /// <summary>Puts the map back to this; objects that stay on it are not touched.</summary>
        public void Restore(Map map)
        {
            HashSet<(Point, object)> kept = new HashSet<(Point, object)>(buildings.Select(b => (b.Location, (object)b.Building)).Concat(technos.Select(t => (t.Location, (object)t.Techno))));
            map.BeginUpdate();
            foreach ((_, Building building) in map.Buildings.OfType<Building>().Where(b => !kept.Contains((b.Location, b.Occupier))).ToList()) map.Buildings.Remove(building);
            foreach ((_, ICellOccupier techno) in map.Technos.Where(t => !kept.Contains((t.Location, t.Occupier))).ToList()) map.Technos.Remove(techno);
            Restore(map.Templates, templates);
            Restore(map.Overlay, overlay);
            Restore(map.CellTriggers, cellTriggers);
            foreach ((Point location, Building building) in buildings.Where(b => !map.Buildings.Contains(b.Building))) map.Buildings.Add(location, building);
            foreach ((Point location, ICellOccupier techno) in technos.Where(t => !map.Technos.Contains(t.Techno))) map.Technos.Add(location, techno);
            // A building lays its bib when it is added, so the smudge comes last.
            Restore(map.Smudge, smudge);
            map.Bounds = bounds;
            map.EndUpdate();
            for (int i = 0; i < waypoints.Length; ++i) map.Waypoints[i].Cell = waypoints[i];
        }

        private static void Restore<T>(CellGrid<T> grid, T[] cells) where T : class
        {
            for (int cell = 0; cell < cells.Length; ++cell)
            {
                if (!ReferenceEquals(grid[cell], cells[cell])) grid[cell] = cells[cell];
            }
        }
    }
}
