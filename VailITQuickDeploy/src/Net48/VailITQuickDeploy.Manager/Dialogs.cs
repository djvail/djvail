using System.Drawing;
using System.Windows.Forms;
using VailITQuickDeploy.Core.Crypto;

namespace VailITQuickDeploy.Manager
{
    /// <summary>Small dialogs, built in code (no designer files).</summary>
    internal static class Dialogs
    {
        public static string AskPassword(IWin32Window owner, string title, string prompt, bool confirm)
        {
            using (var form = NewDialog(title, 420, confirm ? 210 : 160))
            {
                var label = new Label { Text = prompt, AutoSize = false, Left = 12, Top = 12, Width = 390, Height = 34 };
                var box1 = new TextBox { Left = 12, Top = 50, Width = 390, UseSystemPasswordChar = true };
                var label2 = new Label { Text = "Type it again:", Left = 12, Top = 82, AutoSize = true, Visible = confirm };
                var box2 = new TextBox { Left = 12, Top = 102, Width = 390, UseSystemPasswordChar = true, Visible = confirm };
                form.Controls.AddRange(new Control[] { label, box1, label2, box2 });
                AddButtons(form);
                while (form.ShowDialog(owner) == DialogResult.OK)
                {
                    if (box1.Text.Length < VaultCrypto.MinimumPasswordLength)
                        MessageBox.Show(form, "Use at least " + VaultCrypto.MinimumPasswordLength + " characters.", title);
                    else if (confirm && box1.Text != box2.Text)
                        MessageBox.Show(form, "The two passwords are different.", title);
                    else
                        return box1.Text;
                }
                return null;
            }
        }

        public static string AskText(IWin32Window owner, string title, string prompt, string initial = "", bool multiline = false)
        {
            using (var form = NewDialog(title, 460, multiline ? 360 : 160))
            {
                var label = new Label { Text = prompt, AutoSize = false, Left = 12, Top = 12, Width = 430, Height = 34 };
                var box = new TextBox
                {
                    Left = 12, Top = 50, Width = 430, Text = initial, Multiline = multiline,
                    Height = multiline ? 220 : 23, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None, AcceptsReturn = multiline,
                };
                form.Controls.AddRange(new Control[] { label, box });
                AddButtons(form);
                return form.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }

        public static bool EditObject(IWin32Window owner, string title, object target)
        {
            using (var form = NewDialog(title, 560, 420))
            {
                var grid = new PropertyGrid { Left = 12, Top = 12, Width = 520, Height = 320, SelectedObject = target, ToolbarVisible = false };
                form.Controls.Add(grid);
                AddButtons(form);
                return form.ShowDialog(owner) == DialogResult.OK;
            }
        }

        private static Form NewDialog(string title, int width, int height)
        {
            return new Form
            {
                Text = title, ClientSize = new Size(width, height), FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            };
        }

        private static void AddButtons(Form form)
        {
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90, Top = form.ClientSize.Height - 40, Left = form.ClientSize.Width - 200 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90, Top = ok.Top, Left = form.ClientSize.Width - 102 };
            form.Controls.AddRange(new Control[] { ok, cancel });
            form.AcceptButton = ok;
            form.CancelButton = cancel;
        }
    }
}
