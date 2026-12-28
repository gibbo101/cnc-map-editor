using System;
using System.Drawing;
using System.Linq;
using MobiusEditor.Interface;
using MobiusEditor.Model;

namespace MobiusEditor.Headless
{
    /// <summary>A map that belongs to the game this session isn't running.</summary>
    public sealed class OtherGameMapException : InvalidOperationException
    {
        public GameType MapGame { get; }
        public OtherGameMapException(string message, GameType mapGame) : base(message) { MapGame = mapGame; }
    }

    /// <summary>
    /// Makes a Red Alert map from a Tiberian Dawn one for a mod that ports Tiberian Dawn's theatres and types: ground,
    /// objects, houses, waypoints and briefing. Triggers and team types stay behind, counted in the notes.
    /// </summary>
    public static class TiberianDawnImport
    {
        /// <summary>What a mod puts before the name of a Tiberian Dawn tile it ports.</summary>
        internal const string TilePrefix = "td";

        /// <summary>The theatre a loaded mod adds for a Tiberian Dawn theatre, or null when none does.</summary>
        public static TheaterType TargetTheater(EditorSession redAlert, string tdTheater) =>
            new[] { "TD" + tdTheater, tdTheater }.Select(name => redAlert.GameInfo.AllTheaters.FirstOrDefault(t => t.IsModTheater && t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(t => t != null && redAlert.ModManifests.Any(m => m.Theaters.Any(mt => mt.Name.Equals(t.Name, StringComparison.OrdinalIgnoreCase))));

        /// <summary>
        /// Converts a Tiberian Dawn map; the players' multiplayer houses get <paramref name="playersAreNod"/>'s buildings.
        /// Its playable area starts at <paramref name="at"/>, or sits in the middle with the ground around it when that is null.
        /// </summary>
        public static IGamePlugin Convert(EditorSession redAlert, string mapPath, bool playersAreNod, out string[] notes, Point? at = null)
        {
            EditorSession tiberianDawn = new EditorSession(redAlert.GameDir, GameType.TiberianDawn, null);
            TheaterType theater = RequireTheater(redAlert, tiberianDawn, mapPath);
            if (at is Point corner) MapStitch.RequireRoom(redAlert.GameInfo.MapSize, MapStitch.PlayableSize(mapPath), corner);
            using (IGamePlugin source = tiberianDawn.Load(mapPath, out _))
            {
                IGamePlugin target = redAlert.New(theater.Name, out _);
                notes = new MapCopy(source, target.Map, playersAreNod, at, false).Run().ToArray();
                target.Dirty = true;
                return target;
            }
        }

        /// <summary>The theatre a Tiberian Dawn map becomes; throws when no loaded mod adds it.</summary>
        internal static TheaterType RequireTheater(EditorSession redAlert, EditorSession tiberianDawn, string mapPath)
        {
            string tdTheater = tiberianDawn.PeekTheater(mapPath).Name;
            return TargetTheater(redAlert, tdTheater)
                ?? throw new InvalidOperationException("No loaded mod adds Tiberian Dawn's " + tdTheater + " theatre to Red Alert. Load one that does: Tiberian Factions has it from the version that plays co-op missions.");
        }
    }
}
