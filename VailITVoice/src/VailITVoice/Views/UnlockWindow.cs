using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VailITVoice.Storage;

namespace VailITVoice.Views
{
    /// <summary>First run: choose a password. Later runs: enter it to decrypt the database.</summary>
    public sealed class UnlockWindow : Window
    {
        public Database? Database { get; private set; }
        readonly string _path;
        readonly bool _create;
        readonly PasswordBox _pw = new PasswordBox { Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 0, 0, 8) };
        readonly PasswordBox _pw2 = new PasswordBox { Padding = new Thickness(4, 3, 4, 3), Margin = new Thickness(0, 0, 0, 8) };
        readonly TextBlock _err = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
        readonly Button _ok;

        public UnlockWindow(string dbPath)
        {
            _path = dbPath; _create = !Database.Exists(dbPath);
            Title = "VailITVoice"; Width = 440; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; FontFamily = new FontFamily("Segoe UI"); FontSize = 13;
            try { Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/VailITVoice.ico")); } catch { }

            var sp = new StackPanel { Margin = new Thickness(20) };
            sp.Children.Add(Ui.Text("🔒 VailITVoice", 20, true, (Brush)Application.Current.FindResource("Accent")));
            if (_create)
            {
                sp.Children.Add(Ui.Text("Choose a password. Everything VailITVoice saves (transcripts, audio, screen captures, summaries " +
                                        "and your AI key) is encrypted with it using AES-256 (SQLCipher)."));
                sp.Children.Add(Ui.Text("There is no way to recover your data if you forget this password.", 12, true, Brushes.Firebrick));
                sp.Children.Add(Ui.Text("Password (at least 8 characters)", 12));
                sp.Children.Add(_pw);
                sp.Children.Add(Ui.Text("Confirm password", 12));
                sp.Children.Add(_pw2);
            }
            else
            {
                sp.Children.Add(Ui.Text("Enter your password to unlock your conversations."));
                sp.Children.Add(_pw);
            }
            sp.Children.Add(_err);
            _ok = Ui.Button(_create ? "Create" : "Unlock", async () => await OkAsync(), true, isDefault: true);
            sp.Children.Add(Ui.Buttons(_ok, Ui.Button("Exit", () => DialogResult = false, isCancel: true)));
            Content = sp;
            Loaded += (s, e) => _pw.Focus();
        }

        async Task OkAsync()
        {
            _err.Text = "";
            string pw = _pw.Password;
            if (_create)
            {
                if (pw.Length < 8) { _err.Text = "Use at least 8 characters."; return; }
                if (pw != _pw2.Password) { _err.Text = "The passwords do not match."; return; }
            }
            _ok.IsEnabled = false; _err.Foreground = Brushes.SlateGray; _err.Text = "Unlocking…";
            try
            {
                Database = await Task.Run(() => Database.Open(_path, pw));   // key derivation is deliberately slow (~0.5 s)
                DialogResult = true;
            }
            catch (WrongPasswordException ex) { _err.Foreground = Brushes.Firebrick; _err.Text = ex.Message; _pw.Clear(); _pw.Focus(); }
            catch (Exception ex) { _err.Foreground = Brushes.Firebrick; _err.Text = "Could not open the database: " + ex.Message; }
            finally { _ok.IsEnabled = true; }
        }
    }
}
