using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VailITNetInfo.Gui
{
    /// <summary>
    /// Remembers the window's choices between runs, in a small "key=value" text file:
    /// %LOCALAPPDATA%\VailITNetInfo\window.settings. Command-line runs never read it.
    /// </summary>
    /// <remarks>
    /// The classic Framework way is Properties.Settings (a designer-generated class saved to user.config).
    /// A plain text file is used instead so both editions share the same, readable file.
    /// </remarks>
    public sealed class GuiSettings
    {
        private static readonly string FilePath =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VailITNetInfo", "window.settings");

        public GuiSettings()
        {
            ChangesOnly = true;
            ChangeLog = true;
        }

        public string LastFolder { get; set; }
        public string Name { get; set; }
        public int FormatIndex { get; set; }
        public bool ChangesOnly { get; set; }
        public bool History { get; set; }
        public bool ChangeLog { get; set; }

        public static GuiSettings Load()
        {
            var settings = new GuiSettings();
            try
            {
                if (!File.Exists(FilePath))
                    return settings;
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var parts in File.ReadAllLines(FilePath).Select(line => line.Split(new[] { '=' }, 2)).Where(p => p.Length == 2))
                    values[parts[0].Trim()] = parts[1].Trim();

                settings.LastFolder = Get(values, "LastFolder");
                settings.Name = Get(values, "Name");
                int i;
                settings.FormatIndex = int.TryParse(Get(values, "FormatIndex"), out i) ? i : 0;
                settings.ChangesOnly = Get(values, "ChangesOnly") != "False";
                settings.History = Get(values, "History") == "True";
                settings.ChangeLog = Get(values, "ChangeLog") != "False";
            }
            catch (Exception)
            {
                // A damaged settings file just means defaults.
            }
            return settings;
        }

        private static string Get(Dictionary<string, string> values, string key)
        {
            string value;
            return values.TryGetValue(key, out value) ? value : null;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllLines(FilePath, new[]
                {
                    "LastFolder=" + LastFolder,
                    "Name=" + Name,
                    "FormatIndex=" + FormatIndex,
                    "ChangesOnly=" + ChangesOnly,
                    "History=" + History,
                    "ChangeLog=" + ChangeLog,
                });
            }
            catch (Exception)
            {
                // Not being able to remember settings is not worth an error message.
            }
        }
    }
}
