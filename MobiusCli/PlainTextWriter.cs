using System.IO;
using System.Text;

namespace MobiusCli
{
    /// <summary>Writes the core's symbols as plain letters, which every console and every captured output keeps.</summary>
    internal sealed class PlainTextWriter : TextWriter
    {
        private readonly TextWriter inner;

        public PlainTextWriter(TextWriter inner) => this.inner = inner;

        public override Encoding Encoding => inner.Encoding;
        public override void Write(char value) => inner.Write(Plain(value.ToString()));
        public override void Write(string value) => inner.Write(Plain(value));
        public override void WriteLine(string value) => inner.WriteLine(Plain(value));
        public override void WriteLine() => inner.WriteLine();
        public override void Flush() => inner.Flush();

        private static string Plain(string text) => text?.Replace("→", "->").Replace("×", "x").Replace("•", "*").Replace("’", "'");
    }
}
