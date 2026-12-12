using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Interop;

namespace VailITVoice.Capture
{
    /// <summary>System-wide hotkeys (work even when VailITVoice is minimized or in the tray).</summary>
    public sealed class HotkeyManager : IDisposable
    {
        readonly IntPtr _hwnd;
        readonly HwndSource _src;
        readonly Dictionary<int, Action> _actions = new Dictionary<int, Action>();
        int _next = 0xB000;

        public HotkeyManager(IntPtr hwnd)
        {
            _hwnd = hwnd;
            _src = HwndSource.FromHwnd(hwnd);
            _src.AddHook(Hook);
        }

        /// <summary>Registers e.g. "Ctrl+Shift+R". Returns false if the text is invalid or another app owns the combination.</summary>
        public bool Register(string? combo, Action action)
        {
            if (!TryParse(combo, out uint mods, out uint vk)) return false;
            int id = _next++;
            if (!Native.RegisterHotKey(_hwnd, id, mods | Native.MOD_NOREPEAT, vk)) return false;
            _actions[id] = action;
            return true;
        }

        public void UnregisterAll()
        {
            foreach (var id in _actions.Keys) Native.UnregisterHotKey(_hwnd, id);
            _actions.Clear();
        }

        public static bool TryParse(string? combo, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            if (string.IsNullOrWhiteSpace(combo)) return false;
            foreach (var raw in combo!.Split('+'))
            {
                string p = raw.Trim();
                switch (p.ToLowerInvariant())
                {
                    case "ctrl": case "control": mods |= Native.MOD_CONTROL; continue;
                    case "shift": mods |= Native.MOD_SHIFT; continue;
                    case "alt": mods |= Native.MOD_ALT; continue;
                    case "win": mods |= Native.MOD_WIN; continue;
                }
                var conv = new KeyConverter();
                try
                {
                    var key = (Key)conv.ConvertFromInvariantString(p)!;
                    vk = (uint)KeyInterop.VirtualKeyFromKey(key);
                }
                catch { return false; }
            }
            return vk != 0 && mods != 0;
        }

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a))
            {
                handled = true;
                a();
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            UnregisterAll();
            _src.RemoveHook(Hook);
        }
    }
}
