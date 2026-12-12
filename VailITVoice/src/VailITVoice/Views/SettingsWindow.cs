using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VailITVoice.Audio;
using VailITVoice.Models;
using VailITVoice.Storage;
using VailITVoice.Transcription;

namespace VailITVoice.Views
{
    public sealed class SettingsWindow : Window
    {
        public static readonly string[] Languages =
            { "en - English", "auto - Detect automatically", "es - Spanish", "fr - French", "de - German", "it - Italian",
              "pt - Portuguese", "nl - Dutch", "pl - Polish", "ru - Russian", "uk - Ukrainian", "zh - Chinese", "ja - Japanese",
              "ko - Korean", "hi - Hindi", "ar - Arabic", "tr - Turkish", "sv - Swedish", "vi - Vietnamese" };

        public static string LangCode(string? text)
        {
            var t = (text ?? "en").Trim();
            int i = t.IndexOf(' ');
            return (i > 0 ? t.Substring(0, i) : t).ToLowerInvariant();
        }

        public const string ApiKeySecret = "anthropic_api_key";
        readonly AppSettings _s;
        readonly Database _db;
        public bool Saved { get; private set; }

        public SettingsWindow(Window owner, AppSettings settings, Database db)
        {
            _s = settings.Clone(); _db = db;
            Title = "VailITVoice settings"; Width = 680; Height = 640; Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            Icon = owner.Icon;

            var tabs = new TabControl { Margin = new Thickness(10, 10, 10, 0) };
            StackPanel Tab(string name)
            {
                var sp = new StackPanel { Margin = new Thickness(14) };
                tabs.Items.Add(new TabItem { Header = name, Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
                return sp;
            }
            CheckBox Chk(bool v, string? text = null) => new CheckBox { IsChecked = v, Content = text, VerticalAlignment = VerticalAlignment.Center };
            TextBox Num(double v) => new TextBox { Text = v.ToString(CultureInfo.InvariantCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left };

            // ---------------------------------------------------------------- Audio
            var a = Tab("Audio");
            a.Children.Add(Ui.Text("Choose what to listen to. Any combination works; each source is transcribed separately so lines are labelled by who spoke.", 12, false, Brushes.DimGray));
            var mic = Chk(_s.CaptureMicrophone, "Microphone (you / the room)");
            var micDev = new ComboBox { ItemsSource = AudioDevices.Microphones() };
            micDev.SelectedItem = ((System.Collections.Generic.List<AudioDeviceInfo>)micDev.ItemsSource).FirstOrDefault(d => d.Id == _s.MicrophoneDeviceId) ?? ((System.Collections.Generic.List<AudioDeviceInfo>)micDev.ItemsSource)[0];
            var sys = Chk(_s.CaptureSystem, "System audio (speakers / headset: Teams, Zoom, browser…)");
            var sysDev = new ComboBox { ItemsSource = AudioDevices.Outputs() };
            sysDev.SelectedItem = ((System.Collections.Generic.List<AudioDeviceInfo>)sysDev.ItemsSource).FirstOrDefault(d => d.Id == _s.SystemDeviceId) ?? ((System.Collections.Generic.List<AudioDeviceInfo>)sysDev.ItemsSource)[0];
            var echo = Chk(_s.SuppressEcho, "Remove echo (mic picking up your speakers)");
            a.Children.Add(Ui.Row("Listen to", mic)); a.Children.Add(Ui.Row("Microphone device", micDev));
            a.Children.Add(Ui.Row("", sys)); a.Children.Add(Ui.Row("Output device", sysDev));
            a.Children.Add(Ui.Row("Echo", echo, "Drops microphone lines that repeat what the system audio just said. Headphones avoid echo entirely."));
            var silence = Num(_s.SilenceMs); var sens = Num(_s.VadSensitivityDb); var maxU = Num(_s.MaxUtteranceSeconds);
            a.Children.Add(Ui.Row("Pause that ends a line (ms)", silence));
            a.Children.Add(Ui.Row("Speech sensitivity (dB above noise)", sens, "Lower = picks up quieter speech, higher = ignores more background noise. Default 9."));
            a.Children.Add(Ui.Row("Longest line (seconds)", maxU));

            // ---------------------------------------------------------------- Transcription
            var t = Tab("Transcription");
            t.Children.Add(Ui.Text("Speech recognition runs offline on this PC (Whisper). The model is downloaded once.", 12, false, Brushes.DimGray));
            var size = new ComboBox { ItemsSource = ModelManager.Sizes, SelectedItem = _s.ModelSize, Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
            var lang = new ComboBox { IsEditable = true, ItemsSource = Languages, Text = Languages.FirstOrDefault(l => LangCode(l) == _s.Language) ?? _s.Language };
            var threads = Num(_s.Threads);
            t.Children.Add(Ui.Row("Model size", size, "tiny ≈ 75 MB (fastest) · base ≈ 142 MB (recommended) · small ≈ 466 MB (more accurate) · medium ≈ 1.5 GB"));
            t.Children.Add(Ui.Row("Language", lang, "English uses the smaller English-only model. Other languages or 'auto' use the multilingual model."));
            t.Children.Add(Ui.Row("CPU threads (0 = automatic)", threads));

            // ---------------------------------------------------------------- Speakers
            var sp = Tab("Speakers");
            sp.Children.Add(Ui.Text("Lines are always labelled by source (Me / Others). Speaker identification groups voices into Speaker 1, 2, 3… " +
                                    "using a lightweight offline voice print. Rename speakers by clicking their name chip.", 12, false, Brushes.DimGray));
            var idSys = Chk(_s.IdentifySystemSpeakers, "Identify individual remote speakers (system audio)");
            var idRoom = Chk(_s.IdentifyRoomSpeakers, "Identify individual in-room speakers (microphone)");
            var sim = Num(_s.SpeakerSimilarity); var maxSp = Num(_s.MaxSpeakers);
            sp.Children.Add(Ui.Row("System audio", idSys)); sp.Children.Add(Ui.Row("Microphone", idRoom));
            sp.Children.Add(Ui.Row("Voice match threshold (0.5–0.95)", sim, "Higher = more distinct speakers; lower = voices merge more easily. Default 0.82."));
            sp.Children.Add(Ui.Row("Maximum speakers per source", maxSp));

            // ---------------------------------------------------------------- Conversations
            var c = Tab("Conversations");
            var interval = Num(_s.IntervalMinutes); var auto = Num(_s.AutoNewConversationAfterMinutes);
            c.Children.Add(Ui.Row("Timestamp / summary interval (minutes)", interval, "A time marker is added to the transcript and a summary is produced for every interval."));
            c.Children.Add(Ui.Row("Start a new conversation after silence of (minutes, 0 = off)", auto));

            // ---------------------------------------------------------------- Capture
            var cap = Tab("Capture");
            var hide = Chk(_s.HideWhileCapturing, "Hide VailITVoice while capturing");
            var hkR = new TextBox { Text = _s.HotkeyRegion }; var hkW = new TextBox { Text = _s.HotkeyWindow };
            var hkS = new TextBox { Text = _s.HotkeyScreen }; var hkRec = new TextBox { Text = _s.HotkeyStartStop };
            cap.Children.Add(Ui.Row("", hide));
            cap.Children.Add(Ui.Row("Hotkey: clip a region", hkR)); cap.Children.Add(Ui.Row("Hotkey: active window", hkW));
            cap.Children.Add(Ui.Row("Hotkey: full screen", hkS)); cap.Children.Add(Ui.Row("Hotkey: start / stop recording", hkRec));
            cap.Children.Add(Ui.Text("Format: Ctrl+Shift+R, Alt+F9, Win+Shift+C …", 11, false, Brushes.DimGray));

            // ---------------------------------------------------------------- Privacy
            var p = Tab("Privacy & retention");
            var keep = Chk(_s.KeepAudio, "Keep audio (encrypted) so lines can be re-transcribed");
            var audioDays = Num(_s.AudioRetentionDays); var convDays = Num(_s.ConversationRetentionDays);
            var consent = Chk(_s.ConsentReminder, "Remind me to inform participants when I start recording");
            var notice = new TextBox { Text = _s.ConsentNotice, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 56 };
            p.Children.Add(Ui.Row("Audio", keep));
            p.Children.Add(Ui.Row("Delete audio after (days, 0 = never)", audioDays, "Transcripts are kept; only the audio is removed. 30 days is a good balance."));
            p.Children.Add(Ui.Row("Delete whole conversations after (days, 0 = never)", convDays));
            p.Children.Add(Ui.Row("Consent", consent));
            p.Children.Add(Ui.Row("Notice text", notice));
            var chPw = Ui.Button("Change database password…", ChangePassword);
            chPw.HorizontalAlignment = HorizontalAlignment.Left; chPw.Margin = new Thickness(0, 12, 0, 0);
            p.Children.Add(chPw);
            p.Children.Add(Ui.Text("Database: " + _s.DatabasePath, 11, false, Brushes.DimGray));

            // ---------------------------------------------------------------- AI
            var ai = Tab("AI (optional)");
            ai.Children.Add(Ui.Text("Offline is the default. Optionally, a frontier model (Claude) can write a more detailed summary that also reads your " +
                                    "screen captures. It is only used when you click 'AI summary' on a conversation you've marked 'Allow cloud AI'.", 12, false, Brushes.DimGray));
            var aiOn = Chk(_s.AiEnabled, "Enable AI summaries");
            var key = new PasswordBox { Padding = new Thickness(4, 3, 4, 3) };
            bool hasKey = !string.IsNullOrEmpty(_db.GetSecret(ApiKeySecret));
            var keyHint = Ui.Text(hasKey ? "A key is saved (encrypted). Leave blank to keep it." : "Get a key at console.anthropic.com → API keys.", 11, false, Brushes.DimGray);
            var model = new ComboBox { IsEditable = true, ItemsSource = new[] { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5" }, Text = _s.AiModel };
            var effort = new ComboBox { ItemsSource = new[] { "low", "medium", "high" }, SelectedItem = _s.AiEffort, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
            var maxImg = Num(_s.AiMaxImages);
            var clearKey = Ui.Button("Remove saved key", () => { _db.SetSecret(ApiKeySecret, null); keyHint.Text = "Key removed."; });
            clearKey.HorizontalAlignment = HorizontalAlignment.Left;
            ai.Children.Add(Ui.Row("", aiOn)); ai.Children.Add(Ui.Row("Anthropic API key", key)); ai.Children.Add(Ui.Row("", keyHint));
            ai.Children.Add(Ui.Row("", clearKey));
            ai.Children.Add(Ui.Row("Model", model, "Opus = most detailed · Sonnet = faster, cheaper · Haiku = cheapest"));
            ai.Children.Add(Ui.Row("Effort", effort));
            ai.Children.Add(Ui.Row("Max screen captures per request", maxImg));

            // ---------------------------------------------------------------- Window
            var win = Tab("Window");
            var tray = Chk(_s.MinimizeToTray, "Minimize to the system tray"); var startMin = Chk(_s.StartMinimized, "Start minimized");
            win.Children.Add(Ui.Row("", tray)); win.Children.Add(Ui.Row("", startMin));

            // ---------------------------------------------------------------- buttons
            var root = new DockPanel();
            var buttons = Ui.Buttons(
                Ui.Button("Save", () =>
                {
                    try
                    {
                        _s.CaptureMicrophone = mic.IsChecked == true; _s.MicrophoneDeviceId = (micDev.SelectedItem as AudioDeviceInfo)?.Id;
                        _s.CaptureSystem = sys.IsChecked == true; _s.SystemDeviceId = (sysDev.SelectedItem as AudioDeviceInfo)?.Id;
                        _s.SuppressEcho = echo.IsChecked == true;
                        _s.SilenceMs = Clamp(Int(silence), 200, 5000); _s.VadSensitivityDb = Clamp(Dbl(sens), 3, 30); _s.MaxUtteranceSeconds = Clamp(Int(maxU), 5, 30);
                        _s.ModelSize = (string)size.SelectedItem; _s.Language = LangCode(lang.Text); _s.Threads = Clamp(Int(threads), 0, 32);
                        _s.IdentifySystemSpeakers = idSys.IsChecked == true; _s.IdentifyRoomSpeakers = idRoom.IsChecked == true;
                        _s.SpeakerSimilarity = Clamp(Dbl(sim), 0.5, 0.97); _s.MaxSpeakers = Clamp(Int(maxSp), 1, 20);
                        _s.IntervalMinutes = Clamp(Int(interval), 1, 120); _s.AutoNewConversationAfterMinutes = Clamp(Int(auto), 0, 600);
                        _s.HideWhileCapturing = hide.IsChecked == true;
                        _s.HotkeyRegion = hkR.Text.Trim(); _s.HotkeyWindow = hkW.Text.Trim(); _s.HotkeyScreen = hkS.Text.Trim(); _s.HotkeyStartStop = hkRec.Text.Trim();
                        _s.KeepAudio = keep.IsChecked == true; _s.AudioRetentionDays = Clamp(Int(audioDays), 0, 36500); _s.ConversationRetentionDays = Clamp(Int(convDays), 0, 36500);
                        _s.ConsentReminder = consent.IsChecked == true; _s.ConsentNotice = notice.Text;
                        _s.AiEnabled = aiOn.IsChecked == true; _s.AiModel = model.Text.Trim(); _s.AiEffort = (string)effort.SelectedItem; _s.AiMaxImages = Clamp(Int(maxImg), 0, 100);
                        _s.MinimizeToTray = tray.IsChecked == true; _s.StartMinimized = startMin.IsChecked == true;
                        if (key.Password.Length > 0) _db.SetSecret(ApiKeySecret, key.Password.Trim());
                        CopyInto(_s, settings);
                        settings.Save();
                        Saved = true;
                        DialogResult = true;
                    }
                    catch (FormatException) { MessageBox.Show(this, "Please check the numbers you entered.", "Settings"); }
                }, true, isDefault: true),
                Ui.Button("Cancel", () => DialogResult = false, isCancel: true));
            buttons.Margin = new Thickness(10);
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(tabs);
            Content = root;
        }

        void ChangePassword()
        {
            var p1 = Ui.Ask(this, "Change password", "New password (at least 8 characters):", password: true);
            if (p1 == null) return;
            if (p1.Length < 8) { MessageBox.Show(this, "Use at least 8 characters."); return; }
            var p2 = Ui.Ask(this, "Change password", "Confirm the new password:", password: true);
            if (p2 != p1) { MessageBox.Show(this, "The passwords do not match."); return; }
            _db.ChangePassword(p1);
            MessageBox.Show(this, "Password changed. Use the new password next time you start VailITVoice.", "VailITVoice");
        }

        static int Int(TextBox t) => int.Parse(t.Text.Trim(), CultureInfo.InvariantCulture);
        static double Dbl(TextBox t) => double.Parse(t.Text.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);
        // Math.Clamp does not exist in .NET Framework 4.8
        static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
        static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        static void CopyInto(AppSettings from, AppSettings to)
        {
            foreach (var prop in typeof(AppSettings).GetProperties())
                if (prop.CanWrite && prop.CanRead) prop.SetValue(to, prop.GetValue(from));
        }
    }
}
