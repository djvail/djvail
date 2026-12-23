using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VailITVoice.Views
{
    /// <summary>Tiny helpers so small dialogs can be built in code without lots of XAML.</summary>
    internal static class Ui
    {
        public static Window Dialog(string title, double width, Window? owner)
        {
            var w = new Window
            {
                Title = title, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ShowInTaskbar = owner == null, Background = Brushes.White, FontFamily = new FontFamily("Segoe UI"), FontSize = 13
            };
            if (owner != null && owner.IsVisible) w.Owner = owner;
            try { w.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/VailITVoice.ico")); } catch { }
            return w;
        }

        public static TextBlock Text(string t, double size = 13, bool bold = false, Brush? color = null) => new TextBlock
        {
            Text = t, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Foreground = color ?? Brushes.Black
        };

        public static StackPanel Buttons(params Button[] buttons)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var b in buttons) { b.MinWidth = 90; p.Children.Add(b); }
            return p;
        }

        public static Button Button(string text, Action onClick, bool primary = false, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel };
            if (primary) b.Style = (Style)Application.Current.FindResource("Primary");
            b.Click += (s, e) => onClick();
            return b;
        }

        public static SolidColorBrush Brush(string hex)
        {
            try { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
            catch { return Brushes.SlateGray; }
        }

        /// <summary>Two-column settings row: label on the left, control on the right.</summary>
        public static Grid Row(string label, UIElement control, string? hint = null)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
            if (hint != null) l.ToolTip = hint;
            g.Children.Add(l);
            Grid.SetColumn(control, 1);
            if (hint != null && control is FrameworkElement fe) fe.ToolTip = hint;
            g.Children.Add(control);
            return g;
        }

        public static string? Ask(Window? owner, string title, string prompt, string initial = "", bool password = false)
        {
            var w = Dialog(title, 420, owner);
            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(Text(prompt));
            Control box = password ? new PasswordBox { Padding = new Thickness(4, 3, 4, 3) } : (Control)new TextBox { Text = initial };
            sp.Children.Add(box);
            string? result = null;
            sp.Children.Add(Buttons(
                Button("OK", () => { result = box is PasswordBox pb ? pb.Password : ((TextBox)box).Text; w.DialogResult = true; }, true, isDefault: true),
                Button("Cancel", () => w.DialogResult = false, isCancel: true)));
            w.Content = sp;
            w.Loaded += (s, e) => { box.Focus(); if (box is TextBox tb) tb.SelectAll(); };
            return w.ShowDialog() == true ? result : null;
        }
    }
}
