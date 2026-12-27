// 테마: 심플 라이트 · 심플 다크 (+ 추가 테마). 색은 Windows 판 Theme.cs 와 같고 포인트 색만 앱 색.
// 컨트롤은 T.Text 같은 붓 하나를 같이 쓰고, 테마가 바뀌면 그 붓의 색만 바꿈 → 화면을 다시 만들지 않아도 바로 바뀜.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace NowKit.UI
{
    /// <summary>테마 하나 = 색 역할 + 모양(Shape). 앱 · 컨트롤은 T 만 보므로 여기 한 곳만 바꾸면 됨 (규격: NowKit/Themes/THEMES.md)</summary>
    public sealed class Theme
    {
        public string Id, Name; public bool Dark, Simple; public Shape Shape = new();
        public Color Window, Surface, Surface2, Border, Text, SubText, Accent, AccentText, AccentHover, Accent2, Marker, Sidebar, SidebarText, SidebarSel, SidebarSelText, Input, InputBorder, Hover, Pressed, Danger, Good, Warn;
        public static Color C(uint rgb) => Color.FromUInt32(0xFF000000 | rgb);
        static Theme New(string id, string name, bool dark, bool simple, params uint[] c) { var t = new Theme
        {
            Id = id, Name = name, Dark = dark, Simple = simple, Window = C(c[0]), Surface = C(c[1]), Surface2 = C(c[2]), Border = C(c[3]), Text = C(c[4]), SubText = C(c[5]), Accent = C(c[6]), AccentText = C(c[7]), AccentHover = C(c[8]), Sidebar = C(c[9]), SidebarText = C(c[10]),
            SidebarSel = C(c[11]), SidebarSelText = C(c[12]), Input = C(c[13]), InputBorder = C(c[14]), Hover = C(c[15]), Pressed = C(c[16]), Danger = C(c[17]), Good = C(c[18]), Warn = C(c[19]),
        }; t.Accent2 = t.Accent; t.Marker = T.Mix(t.Window, t.Accent, dark ? 0.22 : 0.12); return t; }
        /// <summary>규격의 역할 색으로 만들기 (플러스 팔레트 · 클로드 에디션). ctl = 컨트롤 테두리, marker = 고른 줄의 바탕</summary>
        public static Theme Roles(string id, string name, bool dark, Color window, Color surface, Color surface2, Color line, Color text, Color sub, Color accent, Color onAccent, Color accent2, Color good, Color warn, Color danger, Color? ctl = null, Color? marker = null, Shape shape = null) => new()
        {
            Id = id, Name = name, Dark = dark, Window = window, Surface = surface, Surface2 = surface2, Border = line, Text = text, SubText = sub, Accent = accent, AccentText = onAccent, AccentHover = T.Mix(accent, dark ? Colors.White : text, 0.12), Accent2 = accent2, Good = good, Warn = warn, Danger = danger, InputBorder = ctl ?? T.Mix(line, sub, 0.45),
            Marker = marker ?? T.Mix(window, accent, dark ? 0.24 : 0.14), Sidebar = T.Mix(window, surface, 0.5), SidebarText = sub, SidebarSel = marker ?? T.Mix(window, accent, dark ? 0.24 : 0.14), SidebarSelText = text, Input = surface, Hover = surface2, Pressed = T.Mix(surface2, text, 0.08), Shape = shape ?? new Shape(),
        };
        /// <summary>고정 테마. 플러스 · 클로드 에디션은 Provider 가 줌</summary>
        public static readonly List<Theme> All = new()
        {
            New("light", "심플 라이트", false, true, 0xF5F6FA, 0xFFFFFF, 0xF0F1F6, 0xE3E5EC, 0x15171C, 0x646A79, 0x5B5BF0, 0xFFFFFF, 0x6D6DF4, 0xFFFFFF, 0x4B5060, 0xEEEEFD, 0x3F3FD8, 0xFFFFFF, 0xCFD3DE, 0xF0F1F6, 0xE6E8EF, 0xDC3545, 0x1F8F45, 0xA86A00),
            New("dark", "심플 다크", true, true, 0x111215, 0x1B1C21, 0x24262D, 0x2E3038, 0xECECF1, 0xA0A2B0, 0x7C5CFF, 0xFFFFFF, 0x8F74FF, 0x0C0D10, 0xA9ABB8, 0x1F2027, 0xFFFFFF, 0x24262D, 0x3E414E, 0x2A2C34, 0x32343D, 0xFF5D6C, 0x46D17E, 0xFFC14D),
        };
        /// <summary>더 있는 테마 (id, 이름, 만드는 법). 만들 때마다 부르므로 사용자가 고친 팔레트가 바로 반영됨</summary>
        public static readonly List<(string id, string name, bool dark, Func<Theme> make)> More = new();
        public static string Canon(string id) => id == "simple-light" ? "light" : id == "simple-dark" ? "dark" : string.IsNullOrEmpty(id) ? "auto" : id;
        public static Theme Find(string id) { id = Canon(id); var f = All.FirstOrDefault(t => t.Id == id); if (f != null) return f; var m = More.FirstOrDefault(t => t.id == id); try { return m.make?.Invoke(); } catch (Exception ex) { Kit.Log("테마 만들기 실패 " + id + ": " + ex.Message); return null; } }
        public static string NameOf(string id) { id = Canon(id); return id == "auto" ? "자동 (시스템 따라감)" : All.FirstOrDefault(t => t.Id == id)?.Name ?? More.FirstOrDefault(t => t.id == id).name ?? id; }
        public static bool? IsDark(string id) { id = Canon(id); return All.FirstOrDefault(t => t.Id == id)?.Dark ?? (More.Any(t => t.id == id) ? More.First(t => t.id == id).dark : null); }
    }

    /// <summary>모양과 배치. Notebook = 클로드 에디션 배치 (여백 메뉴 · 상자 없는 묶음 · 아래쪽 동작 막대)</summary>
    public sealed class Shape { public bool Notebook, Gradient; public double Radius = 8, CardRadius = 12, ButtonHeight = 34, Gap = 12, FontScale = 1, Density = 1; }

    /// <summary>지금 테마의 붓 · 크기 · 글꼴</summary>
    public static class T
    {
        public static readonly SolidColorBrush Window = new(), Surface = new(), Surface2 = new(), Border = new(), Text = new(), SubText = new(), Accent = new(), AccentText = new(), AccentHover = new(), Accent2 = new(), Marker = new(), Sidebar = new(), SidebarText = new(), SidebarSel = new(), SidebarSelText = new(),
            Input = new(), InputBorder = new(), Hover = new(), Pressed = new(), Danger = new(), Good = new(), Warn = new(), AccentSoft = new(), BtnLine = new(), Clear = new(Colors.Transparent), Shade = new();
        /// <summary>주 단추 · 켜진 항목의 바탕. 보통은 Accent 와 같고, 그러데이션 테마면 accent → accent2</summary>
        public static readonly LinearGradientBrush AccentFill = new() { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, .21, RelativeUnit.Relative), GradientStops = { new GradientStop(Colors.Gray, 0), new GradientStop(Colors.Gray, 1) } };
        public static Theme Cur = Theme.All[0]; public static bool Dark => Cur.Dark; public static Shape Shape => Cur.Shape; public static bool Notebook => Cur.Shape.Notebook;
        public static double Radius => Shape.Radius; public static double CardRadius => Shape.CardRadius; public static double Gap => Shape.Gap;
        public static double FontSize => Math.Round((Notebook ? 15 : 14) * Shape.FontScale, 1); public static double Small => Math.Round(13 * Shape.FontScale, 1); public static double CardTitle => Math.Round((Notebook ? 20 : 15.5) * Shape.FontScale, 1); public static double Header => Math.Round((Notebook ? 28 : 23) * Shape.FontScale, 1);
        /// <summary>제목 글꼴 (클로드 에디션은 명조, 없으면 보통 글꼴)</summary>
        public static FontFamily HeadFont => Notebook ? NowApp.Serif ?? NowApp.Font : NowApp.Font;
        /// <summary>색이 바뀐 뒤 (직접 그리는 컨트롤이 다시 그리게)</summary>
        public static event Action Changed;

        public static Color Mix(Color a, Color b, double k) => Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        public static Color From(System.Drawing.Color c) => Color.FromRgb(c.R, c.G, c.B);
        public static SolidColorBrush Brush(System.Drawing.Color c) => new(From(c));
        public static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

        /// <summary>고를 수 있는 테마 id (자동 먼저)</summary>
        public static List<string> Choices => new[] { "auto" }.Concat(Theme.All.Select(t => t.Id)).Concat(Theme.More.Select(t => t.id)).ToList();
        /// <summary>고른 테마 id. 자동이면 밝을 때 · 어두울 때 각각 무엇을 쓸지</summary>
        public static string Chosen => Theme.Canon(Kit.Get("theme", "auto")); public static string AutoOf(bool dark) => Sides(dark).Contains(Theme.Canon(Kit.Get(SideKey(dark), ""))) ? Theme.Canon(Kit.Get(SideKey(dark))) : dark ? "dark" : "light"; public static string SideKey(bool dark) => dark ? "theme.auto.dark" : "theme.auto.light"; public static List<string> Sides(bool dark) => Choices.Where(id => Theme.IsDark(id) == dark).ToList();
        /// <summary>테마를 바꾸고 바로 적용 (배치까지 다르면 화면을 다시 만듦)</summary>
        public static void Pick(string id) { Kit.Set("theme", id); Apply(); }

        internal static void Apply()
        {
            string id = Chosen; if (id == "auto") id = AutoOf(SystemTheme.Dark); var b = Theme.Find(id) ?? Theme.All[SystemTheme.Dark ? 1 : 0]; bool layout = !Equals2(Cur.Shape, b.Shape);
            Color accent = b.Accent, hover = b.AccentHover, at = b.AccentText, sel = b.SidebarSel, selText = b.SidebarSelText, mark = b.Marker;
            if (b.Simple)
            {
                bool own = !Kit.Meta.BrandDark.IsEmpty; var c = From(own && b.Dark ? Kit.Meta.BrandDark : Kit.Meta.Brand); accent = own ? c : b.Dark ? Mix(c, Colors.White, 0.08) : Mix(c, Colors.Black, 0.06); mark = Mix(b.Window, accent, b.Dark ? 0.22 : 0.12);
                // 밝은 앱 색 위의 흰 글자가 읽히게: 대비가 모자라면 검은 글자
                at = own ? b.Dark ? Color.FromRgb(0x10, 0x11, 0x14) : Colors.White : Luma(accent) > 0.62 ? Color.FromRgb(20, 20, 24) : Colors.White; hover = Mix(accent, Colors.White, 0.12); if (!b.Dark) { sel = Mix(c, Colors.White, 0.88); selText = Mix(c, Colors.Black, 0.35); }
            }
            Cur = b; void S(SolidColorBrush q, Color c) { if (q.Color != c) q.Color = c; } var acc2 = b.Simple ? accent : b.Accent2;
            S(Window, b.Window); S(Surface, b.Surface); S(Surface2, b.Surface2); S(Border, b.Border); S(Text, b.Text); S(SubText, b.SubText); S(Accent, accent); S(AccentText, at); S(AccentHover, hover); S(Accent2, acc2); S(Marker, mark); S(Sidebar, b.Sidebar); S(SidebarText, b.SidebarText); S(SidebarSel, sel); S(SidebarSelText, selText);
            S(Input, b.Input); S(InputBorder, b.InputBorder); S(Hover, b.Hover); S(Pressed, b.Pressed); S(Danger, b.Danger); S(Good, b.Good); S(Warn, b.Warn); S(AccentSoft, Mix(b.Window, accent, b.Dark ? 0.22 : 0.12)); S(BtnLine, b.Shape.Notebook ? Mix(b.Border, b.InputBorder, .45) : b.InputBorder); S(Shade, Color.FromArgb(b.Dark ? (byte)150 : (byte)90, 0, 0, 0));
            AccentFill.GradientStops[0].Color = accent; AccentFill.GradientStops[1].Color = b.Shape.Gradient ? acc2 : accent;
            if (Application.Current != null) { Application.Current.RequestedThemeVariant = b.Dark ? ThemeVariant.Dark : ThemeVariant.Light; var rs = Application.Current.Resources; rs["ControlCornerRadius"] = new CornerRadius(b.Shape.Radius); rs["TextControlBorderThemeThickness"] = b.Shape.Notebook ? new Thickness(0, 0, 0, 1) : new Thickness(1); rs["TextControlBorderThemeThicknessFocused"] = b.Shape.Notebook ? new Thickness(0, 0, 0, 2) : new Thickness(2); } Changed?.Invoke(); if (layout) Kit.RequestRebuild();
        }
        static bool Equals2(Shape a, Shape b) => a.Notebook == b.Notebook && a.Radius == b.Radius && a.CardRadius == b.CardRadius && a.ButtonHeight == b.ButtonHeight && a.Gap == b.Gap && a.FontScale == b.FontScale;

        /// <summary>Fluent 기본 컨트롤(글 칸 · 고르기 · 메뉴 · 말풍선)이 우리 색을 쓰게</summary>
        internal static void Resources(IResourceDictionary r)
        {
            void B(IBrush b, params string[] keys) { foreach (var k in keys) r[k] = b; }
            foreach (var s in new[] { "", "PointerOver", "Focused" }) { r["TextControlBackground" + s] = Input; r["TextControlForeground" + s] = Text; r["TextControlPlaceholderForeground" + s] = SubText; }
            B(Accent2, "SystemControlFocusVisualPrimaryBrush"); B(Clear, "SystemControlFocusVisualSecondaryBrush"); B(InputBorder, "TextControlBorderBrush"); B(SubText, "TextControlBorderBrushPointerOver"); B(Accent, "TextControlBorderBrushFocused", "TextControlSelectionHighlightColor"); B(Surface2, "TextControlBackgroundDisabled"); B(Border, "TextControlBorderBrushDisabled"); B(SubText, "TextControlForegroundDisabled");
            foreach (var s in new[] { "", "PointerOver", "Pressed", "Unfocused" }) { r["ComboBoxBackground" + s] = s == "PointerOver" ? Hover : Input; r["ComboBoxForeground" + s] = Text; r["ComboBoxBorderBrush" + s] = s == "PointerOver" ? SubText : InputBorder; r["ComboBoxPlaceHolderForeground" + s] = SubText; }
            B(Surface2, "ComboBoxBackgroundDisabled"); B(SubText, "ComboBoxForegroundDisabled", "ComboBoxDropDownGlyphForeground", "ComboBoxDropDownGlyphForegroundDisabled"); B(Border, "ComboBoxBorderBrushDisabled");
            B(Surface, "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground", "ToolTipBackground", "FlyoutPresenterBackground"); B(Border, "ComboBoxDropDownBorderBrush", "MenuFlyoutPresenterBorderBrush", "ToolTipBorderBrush", "FlyoutBorderThemeBrush", "SystemControlForegroundBaseMediumLowBrush");
            B(Hover, "ComboBoxItemBackgroundPointerOver", "ComboBoxItemBackgroundPressed", "MenuFlyoutItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPressed", "MenuFlyoutSubItemBackgroundPointerOver", "MenuFlyoutSubItemBackgroundSubMenuOpened");
            B(Marker, "ComboBoxItemBackgroundSelected", "ComboBoxItemBackgroundSelectedPointerOver", "ComboBoxItemBackgroundSelectedPressed", "ComboBoxItemBackgroundSelectedUnfocused");
            B(Text, "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed", "ComboBoxItemForegroundSelected", "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed", "ComboBoxItemForegroundSelectedUnfocused", "MenuFlyoutItemForeground", "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed", "MenuFlyoutSubItemForeground", "MenuFlyoutSubItemForegroundPointerOver", "ToolTipForeground");
            B(SubText, "MenuFlyoutItemForegroundDisabled", "MenuFlyoutItemKeyboardAcceleratorTextForeground", "MenuFlyoutSubItemChevron"); B(Accent, "SliderTrackValueFill", "SliderTrackValueFillPointerOver", "SliderTrackValueFillPressed", "SliderThumbBackground"); B(AccentHover, "SliderThumbBackgroundPointerOver", "SliderThumbBackgroundPressed"); B(InputBorder, "SliderTrackFill", "SliderTrackFillPointerOver", "SliderTrackFillPressed");
            r["OverlayCornerRadius"] = new CornerRadius(10); r["ToolTipBorderThemeThickness"] = new Thickness(1);
        }
    }

    /// <summary>시스템이 어두운 모드인가: 켤 때는 설정 파일로 바로 짐작하고, 데스크톱 포털이 답하면 그 값으로 (바꾸면 바로 따라감)</summary>
    static class SystemTheme
    {
        public static bool Dark; public static bool Motion = true; static bool _portal; static long _last;
        static string Ini(string file, string section, string key)
        {
            try { string cur = ""; foreach (var raw in File.ReadLines(file)) { var l = raw.Trim(); if (l.StartsWith('[')) cur = l.Trim('[', ']'); else if (cur == section && l.StartsWith(key + "=", StringComparison.Ordinal)) return l.Substring(key.Length + 1).Trim(); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return null;
        }
        /// <summary>GSettings (GNOME · Cinnamon · GTK 앱) → KDE → GTK 설정 파일</summary>
        internal static bool Guess()
        {
            string de = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").ToUpperInvariant(), gt = Environment.GetEnvironmentVariable("GTK_THEME"); if (!string.IsNullOrEmpty(gt)) return gt.EndsWith(":dark", StringComparison.OrdinalIgnoreCase) || gt.EndsWith("-dark", StringComparison.OrdinalIgnoreCase);
            if (de.Contains("KDE"))
            {
                // Plasma: 직접 고른 색은 ~/.config/kdeglobals, 전체 테마가 정한 것은 kdedefaults, 한 번도 바꾸지 않았으면 배포판의 기본값(Fedora 등)에
                var files = new List<string> { Path.Combine(Kit.ConfigHome, "kdeglobals"), Path.Combine(Kit.ConfigHome, "kdedefaults", "kdeglobals") }; foreach (var d in (Environment.GetEnvironmentVariable("XDG_CONFIG_DIRS") is { Length: > 0 } x ? x : "/etc/xdg").Split(':')) if (d.StartsWith('/')) files.Add(Path.Combine(d, "kdeglobals")); files.Add("/usr/share/kde-settings/kde-profile/default/xdg/kdeglobals");
                foreach (var f in files) if (File.Exists(f) && Ini(f, "KDE", "AnimationDurationFactor") is { } an) { if (an == "0") Motion = false; break; }
                foreach (var f in files)
                {
                    if (!File.Exists(f)) continue; var c = Ini(f, "Colors:Window", "BackgroundNormal")?.Split(','); if (c?.Length >= 3 && byte.TryParse(c[0], out var r) && byte.TryParse(c[1], out var g) && byte.TryParse(c[2], out var b)) return T.Luma(Color.FromRgb(r, g, b)) < 0.5;
                    if (Ini(f, "General", "ColorScheme") is { Length: > 0 } cs) return cs.Contains("Dark", StringComparison.OrdinalIgnoreCase); if (Ini(f, "KDE", "LookAndFeelPackage") is { Length: > 0 } lf) return lf.Contains("dark", StringComparison.OrdinalIgnoreCase);
                }
                return false;
            }
            if (!OperatingSystem.IsWindows() && Kit.Which("gsettings") is { } gs)
            {
                if (Kit.Run(gs, new[] { "get", "org.gnome.desktop.interface", "enable-animations" }, out string an, 1200) == 0) Motion = !an.Contains("false");
                if (Kit.Run(gs, new[] { "get", "org.gnome.desktop.interface", "color-scheme" }, out string o, 1200) == 0) { if (o.Contains("prefer-dark")) return true; if (o.Contains("prefer-light")) return false; }
                if (Kit.Run(gs, new[] { "get", "org.gnome.desktop.interface", "gtk-theme" }, out o, 1200) == 0 && o.Contains("dark", StringComparison.OrdinalIgnoreCase)) return true;
            }
            foreach (var v in new[] { "gtk-4.0", "gtk-3.0" })
            {
                string f = Path.Combine(Kit.ConfigHome, v, "settings.ini"); if (Ini(f, "Settings", "gtk-application-prefer-dark-theme") is { } p) return p is "1" or "true"; if ((Ini(f, "Settings", "gtk-theme-name") ?? "").Contains("dark", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
        public static void Init()
        {
            _last = Environment.TickCount64; try { Dark = Guess(); } catch (Exception ex) { Kit.Log("시스템 테마 읽기 실패: " + ex.Message); } var ps = Application.Current?.PlatformSettings; if (ps == null || Shot.On) return;
            ps.ColorValuesChanged += (s, e) => { _portal = true; Set(e.ThemeVariant == Avalonia.Platform.PlatformThemeVariant.Dark); };
        }
        /// <summary>포털이 없는 데스크톱: 창을 다시 볼 때 확인</summary>
        public static async void Recheck() { if (_portal || Shot.On || T.Chosen != "auto" || Environment.TickCount64 - _last < 10000) return; _last = Environment.TickCount64; bool d = Dark; try { d = await System.Threading.Tasks.Task.Run(Guess); } catch (Exception) { return; } Set(d); }
        static void Set(bool dark) { if (dark == Dark) return; Dark = dark; if (T.Chosen == "auto") T.Apply(); Changed?.Invoke(); }
        /// <summary>시스템의 밝음 · 어두움이 바뀌었을 때 (킷의 창이 아닌 창이 스스로 다시 그리도록)</summary>
        public static Action Changed;
    }
}
