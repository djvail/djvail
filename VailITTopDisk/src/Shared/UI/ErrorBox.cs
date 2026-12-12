using System;
using System.Windows.Forms;

namespace VailITTopDisk.UI
{
    /// <summary>Last-resort message for an unexpected error, so the app reports it instead of closing.</summary>
    public static class ErrorBox
    {
        public static void Show(Exception ex)
        {
            try
            {
                MessageBox.Show(
                    "Something went wrong:\n\n" + ex.Message + "\n\nThe app will keep running. Details (Ctrl+C copies this message):\n\n" +
                    ex.GetType().Name + "\n" + Trim(ex.StackTrace, 1500),
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch { }
        }

        private static string Trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}
