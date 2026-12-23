using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VailITVoice.Models
{
    /// <summary>
    /// Non-secret settings, stored as JSON in %APPDATA%\VailITVoice\settings.json.
    /// Secrets (the AI API key) are stored inside the encrypted database instead.
    /// </summary>
    public sealed class AppSettings
    {
        // ---- Audio sources -------------------------------------------------------------
        public bool CaptureMicrophone { get; set; } = true;
        public bool CaptureSystem { get; set; } = true;
        public string? MicrophoneDeviceId { get; set; }          // null = Windows default
        public string? SystemDeviceId { get; set; }              // null = Windows default output
        /// <summary>Drop microphone lines that are just your speakers echoing system audio.</summary>
        public bool SuppressEcho { get; set; } = true;

        // ---- Voice detection -----------------------------------------------------------
        public int SilenceMs { get; set; } = 700;                // pause that ends a line
        public int MaxUtteranceSeconds { get; set; } = 25;
        public double VadSensitivityDb { get; set; } = 9.0;      // dB above the noise floor = speech

        // ---- Transcription -------------------------------------------------------------
        public string ModelSize { get; set; } = "base";          // tiny | base | small | medium
        public string Language { get; set; } = "en";             // en | auto | es | fr | de ...
        public int Threads { get; set; } = 0;                    // 0 = automatic (half the cores, max 4)

        // ---- Speakers ------------------------------------------------------------------
        public bool IdentifySystemSpeakers { get; set; } = true; // "Speaker 1, 2, 3" for remote voices
        public bool IdentifyRoomSpeakers { get; set; } = false;  // split microphone into Me / Room 1 / Room 2
        public double SpeakerSimilarity { get; set; } = 0.82;    // higher = more speakers created
        public int MaxSpeakers { get; set; } = 8;

        // ---- Intervals, timestamps, conversations -------------------------------------
        public int IntervalMinutes { get; set; } = 5;            // timestamp marker + interval summaries
        public int AutoNewConversationAfterMinutes { get; set; } = 0;  // 0 = off

        // ---- Capture -------------------------------------------------------------------
        public bool HideWhileCapturing { get; set; } = true;
        public string HotkeyRegion { get; set; } = "Ctrl+Shift+R";
        public string HotkeyWindow { get; set; } = "Ctrl+Shift+W";
        public string HotkeyScreen { get; set; } = "Ctrl+Shift+S";
        public string HotkeyStartStop { get; set; } = "Ctrl+Shift+Space";

        // ---- Retention -----------------------------------------------------------------
        public bool KeepAudio { get; set; } = true;              // needed to re-transcribe later
        public int AudioRetentionDays { get; set; } = 30;        // 0 = keep forever
        public int ConversationRetentionDays { get; set; } = 0;  // 0 = keep forever

        // ---- Consent -------------------------------------------------------------------
        public bool ConsentReminder { get; set; } = true;
        public string ConsentNotice { get; set; } =
            "Heads-up: I'm using VailITVoice to transcribe this conversation for my notes. " +
            "Let me know if you'd prefer I didn't.";

        // ---- AI (optional, off by default) --------------------------------------------
        public bool AiEnabled { get; set; } = false;
        public string AiModel { get; set; } = "claude-opus-5-5";
        public string AiEffort { get; set; } = "medium";         // low | medium | high
        public int AiMaxImages { get; set; } = 20;

        // ---- Window --------------------------------------------------------------------
        public bool MinimizeToTray { get; set; } = true;
        public bool StartMinimized { get; set; } = false;

        // ---- Paths ---------------------------------------------------------------------
        public string? DataFolder { get; set; }                  // null = %LOCALAPPDATA%\VailITVoice

        [JsonIgnore] public string EffectiveDataFolder =>
            string.IsNullOrWhiteSpace(DataFolder)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VailITVoice")
                : DataFolder!;
        [JsonIgnore] public string DatabasePath => Path.Combine(EffectiveDataFolder, "VailITVoice.db");
        [JsonIgnore] public string ModelsFolder => Path.Combine(EffectiveDataFolder, "models");

        // ---- Load / save ---------------------------------------------------------------
        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };

        public static string SettingsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VailITVoice", "settings.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                    return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new AppSettings();
            }
            catch { /* corrupt file -> defaults */ }
            return new AppSettings();
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, Json));
        }

        public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, Json), Json)!;
    }
}
