using System.IO;
using MobiusCli;
using MobiusCore.Tests;
using Xunit;

namespace MobiusCli.Tests
{
    /// <summary>`convert-td` writes a Red Alert map from a Tiberian Dawn one and never over a file that is there.</summary>
    public class ConvertTiberianDawnCommandTests
    {
        private static (int code, string stdout, string stderr) Run(params string[] args)
        {
            StringWriter o = new StringWriter(), e = new StringWriter();
            int code = Cli.Run(args, o, e);
            return (code, o.ToString(), e.ToString());
        }

        [Fact]
        public void ConvertsForTheChosenSideAndRefusesToOverwrite()
        {
            string outPath = TestPaths.Output("cli-convert.mpr");
            File.Delete(outPath);
            string[] args = { "convert-td", TiberianDawnSessionTests.CommunityMap, "--out", outPath, "--side", "nod", "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir };
            (int code, string stdout, string stderr) = Run(args);
            Assert.True(code == 0, stderr);
            Assert.Contains("to theater Desert", stdout);
            Assert.True(File.Exists(outPath));
            (code, _, stderr) = Run(args);
            Assert.Equal(1, code);
            Assert.Contains("refusing to overwrite", stderr);
        }
    }
}
