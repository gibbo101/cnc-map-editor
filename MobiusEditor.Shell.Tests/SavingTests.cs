using System.IO;
using MobiusCore.Tests;
using MobiusEditor.Model;
using Xunit;

namespace MobiusEditor.Shell.Tests
{
    /// <summary>Saving over a map keeps what the file held, and the document knows whether closing would lose work.</summary>
    public class SavingTests
    {
        private static string Copy(string name)
        {
            string path = TestPaths.Output(name);
            File.Copy(Path.Combine(TestPaths.OfficialMapsDir, "scm05ea.ini"), path, true);
            File.Delete(path + ".bak");
            return path;
        }

        [Fact]
        public void TheFirstSaveOverAMapKeepsTheOriginalBesideIt()
        {
            string path = Copy("save-over.mpr");
            byte[] original = File.ReadAllBytes(path);
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(path);
                doc.EditMapSettings(() => doc.Map.BasicSection.Name = "First");
                doc.Save(path);
                Assert.Equal(original, File.ReadAllBytes(path + ".bak"));
                doc.EditMapSettings(() => doc.Map.BasicSection.Name = "Second");
                doc.Save(path);
                Assert.Equal(original, File.ReadAllBytes(path + ".bak"));
                Assert.Contains("Name=Second", File.ReadAllText(path));
            }
        }

        [Fact]
        public void ANewFileHasNoBackup()
        {
            string path = TestPaths.Output("save-new.mpr");
            File.Delete(path);
            File.Delete(path + ".bak");
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Copy("save-new-source.mpr"));
                doc.Save(path);
                doc.Save(path);
                Assert.False(File.Exists(path + ".bak"));
            }
        }

        [Fact]
        public void EditsAreUnsavedUntilSaved()
        {
            string path = Copy("save-dirty.mpr");
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                Assert.False(doc.HasUnsavedChanges);
                doc.Open(path);
                Assert.False(doc.HasUnsavedChanges);
                doc.EditMapSettings(() => doc.Map.BasicSection.Name = "Changed");
                Assert.True(doc.HasUnsavedChanges);
                doc.Save(path);
                Assert.False(doc.HasUnsavedChanges);
                doc.Undo();
                Assert.True(doc.HasUnsavedChanges);
            }
        }

        [Fact]
        public void AConvertedTiberianDawnMapIsNewAndUnsaved()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.ImportTiberianDawn(TiberianDawnSessionTests.CommunityMap, false);
                Assert.Null(doc.Path);
                Assert.True(doc.HasUnsavedChanges);
                Assert.False(doc.CanUndo);
                Assert.NotNull(doc.Render());
            }
        }

        [Fact]
        public void RulesOnlyTheMapUsesUndoWithTheOtherSettings()
        {
            using (MapDocument doc = new MapDocument(EditorHost.Shared))
            {
                doc.Open(Copy("save-rules.mpr"));
                string before = doc.Plugin.GetExtraIniText();
                doc.EditMapSettings(() => doc.Plugin.SetExtraIniText("[TDOBLI]\nTechLevel=-1\n", out _, out _));
                Assert.Contains("TechLevel=-1", doc.Plugin.GetExtraIniText());
                doc.Undo();
                Assert.Equal(before, doc.Plugin.GetExtraIniText());
                doc.Redo();
                Assert.Contains("[TDOBLI]", doc.Plugin.GetExtraIniText());
            }
        }
    }
}
