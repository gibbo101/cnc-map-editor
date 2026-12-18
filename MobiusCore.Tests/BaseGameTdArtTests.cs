using System.IO;
using MobiusEditor;
using MobiusEditor.Interface;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>
    /// A Red Alert mod can draw its objects from the base game's TD art, as the launcher does:
    /// its tileset frames name paths under Tiberian_Dawn\ inside TEXTURES_TD_SRGB.MEG.
    /// </summary>
    public class BaseGameTdArtTests
    {
        [Theory]
        [InlineData("tdjeep")]
        [InlineData("tde1")]
        public void AModTypeWhoseFramesAreTdArtDrawsFromTheBaseGame(string name)
        {
            EditorHost.Shared.Load(Path.Combine(TestPaths.OfficialMapsDir, "scm01ea.ini"), out _);
            Assert.True(Globals.TheTilesetManager.GetTileData(name, 0, out Tile tile, false, false), name + " has no art");
            Assert.NotNull(tile.Image);
        }
    }
}
