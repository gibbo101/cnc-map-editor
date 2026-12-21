using System.IO;

namespace MobiusCore.Tests
{
    /// <summary>A mod that names GoodGuy "GDI", BadGuy "Nod" and Ukraine "Cossacks", and adds no types.</summary>
    public static class NamingMod
    {
        private const string Manifest = @"{ ""format"": 1, ""game_type"": ""RA"", ""houses"": [
            { ""name"": ""GoodGuy"", ""display_name"": ""GDI"", ""unit_color"": ""BAD"", ""file_prefix"": ""ZZ"", ""solo_only"": true },
            { ""name"": ""BadGuy"", ""display_name"": ""Nod"" },
            { ""name"": ""Ukraine"", ""display_name"": ""Cossacks"" },
            { ""name"": ""Turkey"", ""display_name"": ""Turkey"" },
            { ""name"": ""USSR"", ""unit_color"": ""BAD"" } ] }";

        public static string Dir() => Write("NamingMod", Manifest);

        /// <summary>A mod folder holding just this manifest.</summary>
        public static string Write(string name, string manifest)
        {
            string mod = TestPaths.Output(Path.Combine("fake-mods-house-names", name));
            Directory.CreateDirectory(mod);
            File.WriteAllText(Path.Combine(mod, "ccmod.json"), "{ \"name\": \"" + name + "\", \"game_type\": \"RA\", \"version_high\": 1, \"version_low\": 0 }");
            File.WriteAllText(Path.Combine(mod, "mapeditor.json"), manifest);
            return mod;
        }
    }
}
