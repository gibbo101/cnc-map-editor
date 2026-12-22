using System.Collections.Generic;
using System.IO;
using MobiusEditor.Interface;
using MobiusEditor.Model;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>Several editors, or an editor and the game, read the same mod files at once.</summary>
    public class SharedReadTests
    {
        private static string Dir(string name, string file)
        {
            string dir = Path.GetFullPath(TestPaths.Output(Path.Combine("shared-read", name)));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, file)));
            File.WriteAllText(Path.Combine(dir, file), "x");
            return dir;
        }

        private static void OpensTwice(IArchiveManager manager, string file)
        {
            using (Stream first = manager.OpenFile(file))
            using (Stream second = manager.OpenFile(file))
            {
                Assert.Equal('x', first.ReadByte());
                Assert.Equal('x', second.ReadByte());
            }
        }

        private static Dictionary<GameType, string[]> Mod(string dir) => new Dictionary<GameType, string[]> { { GameType.RedAlert, new[] { dir } } };

        [Fact]
        public void ALooseFileOpensWhileAnotherReaderHasIt()
        {
            string dir = Dir("loose", "LOOSE.TXT");
            using (MegafileManager manager = new MegafileManager(dir, dir, null, null, null)) OpensTwice(manager, "LOOSE.TXT");
        }

        [Fact]
        public void AModFileOpensWhileAnotherReaderHasIt()
        {
            string root = Dir("game", "OTHER.TXT"), mod = Dir("mod", "MODFILE.TXT");
            using (MegafileManager manager = new MegafileManager(root, root, Mod(mod), null, null))
            {
                manager.Reset(GameType.RedAlert, null);
                OpensTwice(manager, "MODFILE.TXT");
            }
        }

        [Theory]
        [InlineData("ROOT.TXT")]
        [InlineData("GAME.TXT")]
        [InlineData("CLASSIC.TXT")]
        public void AClassicFileOpensWhileAnotherReaderHasIt(string file)
        {
            string root = Dir("classic-root", "ROOT.TXT"), game = Dir("classic-game", "GAME.TXT"), mod = Dir("classic-mod", Path.Combine("ccdata", "CLASSIC.TXT"));
            Dictionary<GameType, string> folders = new Dictionary<GameType, string> { { GameType.RedAlert, game } };
            using (MixfileManager manager = new MixfileManager(root, null, folders, Mod(mod)))
            {
                manager.Reset(GameType.RedAlert, null);
                OpensTwice(manager, file);
            }
        }
    }
}
