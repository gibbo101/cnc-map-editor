using System.IO;
using System.Linq;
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

        [Fact]
        public void StitchLaysAMapOverTheGroundItSharesOrPutsItWhereTold()
        {
            string first = TestPaths.Output("cli-stitch-first.mpr"), both = TestPaths.Output("cli-stitch-both.mpr");
            File.Delete(first);
            File.Delete(both);
            string[] with = { "--game", TestPaths.GameDir, "--mod", TestPaths.ModDir };
            (int code, _, string stderr) = Run(with.Prepend(first).Prepend("--out").Prepend("1,1").Prepend("--at").Prepend(TiberianDawnSessionTests.CommunityMap).Prepend("convert-td").ToArray());
            Assert.True(code == 0, stderr);
            string stdout;
            (code, stdout, stderr) = Run(with.Prepend(both).Prepend("--out").Prepend(TiberianDawnSessionTests.CommunityMap).Prepend(first).Prepend("stitch").ToArray());
            Assert.True(code == 0, stderr);
            Assert.Contains("same ground", stdout);
            Assert.Contains("at 1,1", stdout);
            File.Delete(both);
            (code, stdout, stderr) = Run(with.Prepend("53,1").Prepend("--at").Prepend(both).Prepend("--out").Prepend(TiberianDawnSessionTests.CommunityMap).Prepend(first).Prepend("stitch").ToArray());
            Assert.True(code == 0, stderr);
            System.Drawing.Size size = MobiusEditor.Headless.MapStitch.PlayableSize(TiberianDawnSessionTests.CommunityMap);
            Assert.Contains($"at {1 + size.Width},1", stdout);
            // A console that isn't set to Unicode turns an arrow into a control character.
            Assert.Contains("0->", stdout);
            Assert.DoesNotContain(stdout, c => c > 127);
            Assert.Contains("experimental", stdout);
            Assert.Equal(new System.Drawing.Size(size.Width * 2, size.Height), MobiusEditor.Headless.MapStitch.PlayableSize(both));
        }
    }
}
