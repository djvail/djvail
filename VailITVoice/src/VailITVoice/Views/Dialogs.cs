using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VailITVoice.Capture;
using VailITVoice.Export;
using VailITVoice.Models;

namespace VailITVoice.Views
{
    internal static class Dialogs
    {
        /// <summary>Reminder shown when recording starts. Returns false to cancel the recording.</summary>
        public static bool Consent(Window owner, AppSettings s, out bool informed)
        {
            informed = false;
            var w = Ui.Dialog("Before you record", 500, owner);
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(Ui.Text("Recording reminder", 16, true));
            sp.Children.Add(Ui.Text("Many places require that everyone in a conversation agrees to it being recorded or transcribed, " +
                                    "and many workplaces have their own policy. A quick heads-up keeps everyone comfortable."));
            var notice = new TextBox { Text = s.ConsentNotice, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Height = 60 };
            sp.Children.Add(Ui.Text("Suggested notice (copy into the meeting chat or say it):", 12));
            sp.Children.Add(notice);
            var copy = Ui.Button("Copy notice", () => { try { Clipboard.SetText(notice.Text); } catch { } });
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            sp.Children.Add(copy);
            var chk = new CheckBox { Content = "All participants have been informed", Margin = new Thickness(0, 10, 0, 0), IsChecked = true };
            var dont = new CheckBox { Content = "Don't show this reminder again (change in Settings)", Margin = new Thickness(0, 6, 0, 0) };
            sp.Children.Add(chk); sp.Children.Add(dont);
            bool ok = false;
            sp.Children.Add(Ui.Buttons(
                Ui.Button("Start recording", () => { ok = true; w.DialogResult = true; }, true, isDefault: true),
                Ui.Button("Cancel", () => w.DialogResult = false, isCancel: true)));
            w.Content = sp;
            w.ShowDialog();
            informed = chk.IsChecked == true;
            if (ok)
            {
                if (dont.IsChecked == true) s.ConsentReminder = false;
                if (notice.Text != s.ConsentNotice) s.ConsentNotice = notice.Text;
                s.Save();
            }
            return ok;
        }

        public static WindowInfo? PickWindow(Window owner, IntPtr exclude)
        {
            var w = Ui.Dialog("Capture a window", 520, owner);
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(Ui.Text("Choose the window to capture (it is captured even if partly covered):"));
            var list = new ListBox { Height = 320, ItemsSource = ScreenCapture.ListWindows(exclude) };
            sp.Children.Add(list);
            WindowInfo? result = null;
            list.MouseDoubleClick += (s, e) => { result = list.SelectedItem as WindowInfo; if (result != null) w.DialogResult = true; };
            sp.Children.Add(Ui.Buttons(
                Ui.Button("Capture", () => { result = list.SelectedItem as WindowInfo; if (result != null) w.DialogResult = true; }, true, isDefault: true),
                Ui.Button("Cancel", () => w.DialogResult = false, isCancel: true)));
            w.Content = sp;
            return w.ShowDialog() == true ? result : null;
        }

        public static PdfExportOptions? Export(Window owner, bool hasAi)
        {
            var w = Ui.Dialog("Export PDF", 440, owner);
            var sp = new StackPanel { Margin = new Thickness(16) };
            CheckBox Chk(string t, bool v) { var c = new CheckBox { Content = t, IsChecked = v, Margin = new Thickness(0, 3, 0, 3) }; sp.Children.Add(c); return c; }
            sp.Children.Add(Ui.Text("Include in the PDF:", 13, true));
            var sum = Chk("Summary", true);
            var ai = Chk("Use the AI summary when available", hasAi);
            ai.IsEnabled = hasAi;
            var isum = Chk("Interval summaries", true);
            var tr = Chk("Full transcript with timestamps", true);
            var img = Chk("Screen captures (inline, at the time they were taken)", true);
            sp.Children.Add(Ui.Text("Password-protect the PDF (optional):", 12));
            var pw = new PasswordBox { Padding = new Thickness(4, 3, 4, 3) };
            sp.Children.Add(pw);
            PdfExportOptions? result = null;
            sp.Children.Add(Ui.Buttons(
                Ui.Button("Export…", () =>
                {
                    result = new PdfExportOptions
                    {
                        IncludeSummary = sum.IsChecked == true, PreferAiSummary = ai.IsChecked == true, IncludeIntervalSummaries = isum.IsChecked == true,
                        IncludeTranscript = tr.IsChecked == true, IncludeImages = img.IsChecked == true,
                        Password = string.IsNullOrEmpty(pw.Password) ? null : pw.Password
                    };
                    w.DialogResult = true;
                }, true, isDefault: true),
                Ui.Button("Cancel", () => w.DialogResult = false, isCancel: true)));
            w.Content = sp;
            return w.ShowDialog() == true ? result : null;
        }

        /// <summary>Asks for model + language for an offline re-transcription.</summary>
        public static (string size, string language)? Retranscribe(Window owner, AppSettings s)
        {
            var w = Ui.Dialog("Re-transcribe from saved audio", 460, owner);
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(Ui.Text("Runs speech recognition again on the saved (encrypted) audio of this conversation, offline. " +
                                    "A bigger model is slower but more accurate. Lines without saved audio are left as they are."));
            var size = new ComboBox { ItemsSource = Transcription.ModelManager.Sizes, SelectedItem = s.ModelSize == "medium" ? "medium" : "small" };
            var lang = new ComboBox { IsEditable = true, ItemsSource = SettingsWindow.Languages, Text = s.Language };
            sp.Children.Add(Ui.Row("Model", size));
            sp.Children.Add(Ui.Row("Language (en, auto, es, fr…)", lang));
            (string, string)? result = null;
            sp.Children.Add(Ui.Buttons(
                Ui.Button("Re-transcribe", () => { result = ((string)size.SelectedItem, SettingsWindow.LangCode(lang.Text)); w.DialogResult = true; }, true, isDefault: true),
                Ui.Button("Cancel", () => w.DialogResult = false, isCancel: true)));
            w.Content = sp;
            return w.ShowDialog() == true ? result : null;
        }

        /// <summary>Shows exactly what will leave the computer before an AI request.</summary>
        public static bool ConfirmCloud(Window owner, AppSettings s, int lines, int images)
        {
            var r = MessageBox.Show(owner,
                $"Send this conversation to {s.AiModel} (Anthropic) for a detailed summary?\n\n" +
                $"• {lines} transcript lines\n• {Math.Min(images, s.AiMaxImages)} of {images} screen captures\n\n" +
                "The data is sent over HTTPS using your API key and the result is stored encrypted here. " +
                "Nothing is sent unless you click Yes.",
                "Send to AI?", MessageBoxButton.YesNo, MessageBoxImage.Question);
            return r == MessageBoxResult.Yes;
        }
    }
}
