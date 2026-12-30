using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MobiusEditor.Shell
{
    /// <summary>
    /// Asks GitHub for the newest version of the editor. It sends nothing about the user or their maps, and installs nothing:
    /// the pages it names are for the browser.
    /// </summary>
    public sealed class UpdateCheck
    {
        private const string Repository = "gibbo101/cnc-map-editor";
        public const string ReleasePage = "https://github.com/" + Repository + "/releases/latest";
        /// <summary>The newest download for this system.</summary>
        public static string Download => ReleasePage + "/download/" + (OperatingSystem.IsWindows() ? "cnc-map-editor-windows-x64.zip" : "cnc-map-editor-linux-x64.tar.gz");
        public static string DefaultFile => Path.Combine(Path.GetDirectoryName(EditorChoice.DefaultFile), "updates.json");

        private sealed class Kept
        {
            public bool CheckAtStart { get; set; } = true;
        }

        private readonly HttpClient http;
        private readonly string file;

        public Version Current { get; }

        /// <param name="file">Keeps whether to check at the start.</param>
        public UpdateCheck(Version current, string file = null, HttpMessageHandler handler = null)
        {
            Current = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            this.file = file ?? DefaultFile;
            http = handler == null ? new HttpClient() : new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(10);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("cnc-map-editor");
        }

        public bool CheckAtStart
        {
            get
            {
                try { return !File.Exists(file) || (JsonConvert.DeserializeObject<Kept>(File.ReadAllText(file))?.CheckAtStart ?? true); }
                catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException) { return true; }
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllText(file, JsonConvert.SerializeObject(new Kept { CheckAtStart = value }));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }

        /// <summary>The newest released version; null when GitHub can't be reached or its answer can't be read.</summary>
        public async Task<Version> LatestAsync()
        {
            try
            {
                string answer = await http.GetStringAsync("https://api.github.com/repos/" + Repository + "/releases/latest").ConfigureAwait(false);
                string tag = (string)(JObject.Parse(answer)["tag_name"] as JValue);
                return Version.TryParse(tag?.TrimStart('v'), out Version latest) ? new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build)) : null;
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException || e is JsonException || e is InvalidCastException || e is ArgumentException) { return null; }
        }
    }
}
