using System;
using System.IO;
using System.Text.Json;
using VailITTopDisk.Core;

namespace VailITTopDisk
{
    /// <summary>Reads and writes the settings file with System.Text.Json (built into modern .NET).</summary>
    internal sealed class JsonSettingsStore : ISettingsStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        public JsonSettingsStore(string path) { FilePath = path; }

        public string FilePath { get; private set; }

        public AppSettings Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Options);
                    if (s != null) { s.Normalise(); return s; }
                }
            }
            catch (Exception) { /* a damaged file falls back to the defaults */ }
            return new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }
    }
}
