// 알림 영역 아이콘 (StatusNotifierItem). KDE · Cinnamon · XFCE · Ubuntu 는 바로, GNOME 은 AppIndicator 확장이 있을 때만 보임 → Available 로 먼저 확인.
using System;
using Avalonia;
using Avalonia.Controls;

namespace NowKit.UI
{
    public static class Tray
    {
        static TrayIcon _t; static bool? _ok;
        /// <summary>아이콘을 보여 줄 곳이 있나 (없으면 창을 숨기지 말 것)</summary>
        public static bool Available
        {
            get
            {
                if (_ok != null) return _ok.Value; if (Shot.On || OperatingSystem.IsWindows()) { _ok = false; return false; } const string N = "org.kde.StatusNotifierWatcher"; string o = "";
                if (Kit.Which("gdbus") is { } g) Kit.Run(g, new[] { "call", "--session", "--dest", "org.freedesktop.DBus", "--object-path", "/org/freedesktop/DBus", "--method", "org.freedesktop.DBus.NameHasOwner", N }, out o, 3000);
                else if (Kit.Which("busctl") is { } b) Kit.Run(b, new[] { "--user", "call", "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s", N }, out o, 3000);
                else if (Kit.Which("dbus-send") is { } d) Kit.Run(d, new[] { "--session", "--print-reply", "--dest=org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus.NameHasOwner", "string:" + N }, out o, 3000);
                _ok = o.Contains("true"); return _ok.Value;
            }
        }
        /// <summary>아이콘 보이기. 누르면 click (기본 = 창 열기). items: (글자, 동작), 글자가 null 이면 구분선</summary>
        public static bool Show(string tip, Action click, params (string text, Action act)[] items)
        {
            if (!Available) return false; Hide(); _t = new TrayIcon { Icon = NowApp.Icon, ToolTipText = I18n.T(tip), IsVisible = true }; _t.Clicked += (s, e) => (click ?? NowApp.ShowMain)(); Menu(items); TrayIcon.SetIcons(Application.Current, new TrayIcons { _t }); return true;
        }
        public static void Menu(params (string text, Action act)[] items) { if (_t == null) return; var m = new NativeMenu(); foreach (var (text, act) in items) { if (text == null) { m.Items.Add(new NativeMenuItemSeparator()); continue; } var a = act; var i = new NativeMenuItem(I18n.T(text)) { IsEnabled = act != null }; i.Click += (s, e) => a?.Invoke(); m.Items.Add(i); } _t.Menu = m; }
        public static void Tip(string tip) { if (_t != null) _t.ToolTipText = I18n.T(tip); }
        public static void Hide() { if (_t == null) return; _t.IsVisible = false; _t.Dispose(); _t = null; }
    }
}
