using System.IO;
using MobiusEditor.Utility;
using Xunit;

namespace MobiusCore.Tests
{
    /// <summary>Several editors, or an editor and the game, read the same mod files at once.</summary>
    public class SharedReadTests
    {
        [Fact]
        public void ALooseModFileOpensWhileAnotherReaderHasIt()
        {
            string dir = TestPaths.Output("shared-read");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "LOOSE.TXT"), "x");
            using (MegafileManager manager = new MegafileManager(dir, dir, null, null, null))
            using (Stream first = manager.OpenFile("LOOSE.TXT"))
            using (Stream second = manager.OpenFile("LOOSE.TXT"))
            {
                Assert.Equal('x', second.ReadByte());
            }
        }
    }
}
