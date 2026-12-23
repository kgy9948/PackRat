// 테마 고르기 · 플러스 팔레트(고르기 · 만들기 · 공유). 색 계산 · 저장 · 공유 코드는 Core/NowPalette.cs (모든 Now 앱 공용).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NowKit.Themes;

namespace NowKit.UI
{
    public static class ThemeUi
    {
        /// <summary>모든 Now 앱이 같이 쓰는 팔레트 파일 (~/.config/NAMU.LABS/palettes.json)</summary>
        public static PaletteBook Book => _book ??= new PaletteBook(Path.Combine(Kit.ConfigHome, "NAMU.LABS", "palettes.json")); static PaletteBook _book;
        static string PlusKey(bool dark) => dark ? "theme.plus.dark" : "theme.plus.light"; static string Def(bool dark) => dark ? "d3" : "l3";
        /// <summary>이 앱의 플러스 테마가 쓰는 팔레트 (다른 앱에서 지웠으면 이 앱이 기억해 둔 것)</summary>
        public static Palette Plus(bool dark) { var p = Book.Find(Kit.Get(PlusKey(dark), Def(dark))); if (p != null && p.Dark == dark) return p; p = Palette.FromCode(Kit.Get(PlusKey(dark) + ".code")); return p != null && p.Dark == dark ? p : Palette.Preset(Def(dark)); }
        public static void SetPlus(Palette p) { Kit.Set(PlusKey(p.Dark), p.Id); Kit.Set(PlusKey(p.Dark) + ".code", p.BuiltIn ? null : p.ToCode()); }

        /// <summary>팔레트 고르기 · 만들기 창 열기</summary>
        public static Task EditPalette(Visual owner, bool dark) => PaletteDialog.Run(owner, dark);
        internal static Color Col(int c) => Color.FromUInt32(0xFF000000 | (uint)c); internal static SolidColorBrush Br(int c) => new(Col(c));
        static Theme FromPalette(Palette p0, string id)
        {
            // 파생 색은 Windows 판 Theme.FromPalette 와 같은 식
            var p = p0.Safe(); Color C(Role r) => Col(p[r]); bool d = p.Dark; double k = p.Density == 0 ? .86 : p.Density == 2 ? 1.16 : 1; Color win = C(Role.Window), sur = C(Role.Surface), s2 = C(Role.Surface2), line = C(Role.Line), text = C(Role.Text), sub = C(Role.Sub), acc = C(Role.Accent), side = d ? T.Mix(win, Colors.Black, .22) : sur;
            var t = Theme.Roles(id, "", d, win, sur, s2, line, text, sub, acc, C(Role.OnAccent), C(Role.Accent2), C(Role.Good), C(Role.Warn), C(Role.Danger), T.Mix(line, sub, .3), T.Mix(sur, acc, d ? .30 : .16), new Shape { Radius = p.Radius, CardRadius = p.Radius == 0 ? 0 : Math.Min(22, p.Radius * 1.5), Gradient = p.Gradient, FontScale = p.FontScale / 100.0, Density = k, ButtonHeight = Math.Round(34 * k), Gap = Math.Round(12 * k) });
            t.AccentHover = T.Mix(acc, Clr.IsLight(p[Role.OnAccent]) ? Colors.Black : Colors.White, .13); t.Sidebar = side; t.SidebarSel = p.Gradient ? acc : T.Mix(side, acc, d ? .20 : .13); t.SidebarSelText = p.Gradient ? C(Role.OnAccent) : text; t.Input = d ? s2 : sur; t.Hover = T.Mix(s2, text, .05); t.Pressed = T.Mix(s2, text, .11); return t;
        }
        static Theme Claude(bool dark) { var c = ClaudeLook.Get(dark); return Theme.Roles(dark ? "claude-dark" : "claude-light", "", dark, Col(c.Window), Col(c.Surface), Col(c.Surface2), Col(c.Line), Col(c.Text), Col(c.Sub), Col(c.Accent), Col(c.OnAccent), Col(c.Accent2), Col(c.Good), Col(c.Warn), Col(c.Danger), Col(c.Ctl), Col(c.Marker), new Shape { Notebook = true, Radius = ClaudeLook.ControlRadius, CardRadius = ClaudeLook.ObjectRadius, ButtonHeight = ClaudeLook.ControlHeight, Gap = 14 }); }
        internal static void Register()
        {
            if (Theme.More.Count > 0) return; Theme.More.Add(("light-plus", "라이트 플러스", false, () => FromPalette(Plus(false), "light-plus"))); Theme.More.Add(("dark-plus", "다크 플러스", true, () => FromPalette(Plus(true), "dark-plus"))); Theme.More.Add(("claude-light", "클로드 에디션 라이트", false, () => Claude(false))); Theme.More.Add(("claude-dark", "클로드 에디션 다크", true, () => Claude(true)));
        }

        /// <summary>설정 카드에 테마 줄 넣기: 테마 · (자동이면) 밝을 때/어두울 때 · (플러스면) 팔레트</summary>
        internal static void Rows(TCard card, bool wizard)
        {
            var box = new StackPanel { Spacing = 8 }; void Fill()
            {
                box.Children.Clear(); string cur = T.Chosen; box.Children.Add(new TRowPanel("테마", Combo(T.Choices, cur, id => { T.Pick(id); Fill(); })));
                if (cur == "auto") foreach (bool d in new[] { false, true }) { bool dark = d; if (!wizard) { box.Children.Add(new TRowPanel(d ? "어두울 때" : "밝을 때", Combo(T.Sides(d), T.AutoOf(d), id => { Kit.Set(T.SideKey(dark), id is "light" or "dark" ? null : id); T.Apply(); Fill(); }))); if (T.AutoOf(d).EndsWith("-plus")) box.Children.Add(new TRowPanel(d ? "어두운 팔레트" : "밝은 팔레트", Swatch(dark, Fill))); } }
                else if (cur.EndsWith("-plus")) box.Children.Add(new TRowPanel("팔레트", Swatch(cur == "dark-plus", Fill)));
                if (T.Cur.Id.EndsWith("-plus") || T.Notebook) box.Children.Add(SafeButton(() => { T.Apply(); Fill(); }));
                box.Children.Add(L.Text(cur == "auto" ? "데스크톱의 밝은 · 어두운 모드를 따라 두 테마를 오갑니다." : cur.EndsWith("-plus") ? "내가 고르거나 만든 팔레트로 칠합니다. 팔레트는 공유 코드로 다른 Now 앱과 폰에 옮길 수 있습니다." : cur.StartsWith("claude") ? "공책처럼 읽히는 배치입니다. 메뉴는 왼쪽 여백에, 주 버튼은 아래 가운데에 모입니다." : "언제나 이 테마를 씁니다.", true));
            }
            Fill(); card.Full(box);
        }
        /// <summary>어떤 팔레트에서도 보이는 고정 색 단추: 심플 테마로 돌아가기</summary>
        internal static Control SafeButton(Action after)
        {
            var t = new Border { Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7), HorizontalAlignment = HorizontalAlignment.Left, Cursor = new Cursor(StandardCursorType.Hand), Focusable = true, Child = new TextBlock { Text = I18n.T("심플 테마로 돌아가기"), Foreground = Brushes.Black, FontSize = 13 } }; AutomationProperties.SetName(t, I18n.T("심플 테마로 돌아가기"));
            void Go() { Kit.Set("theme", "auto"); Kit.Set(T.SideKey(false), null); Kit.Set(T.SideKey(true), null); after(); } t.PointerPressed += (s, e) => { e.Handled = true; Avalonia.Threading.Dispatcher.UIThread.Post(Go); }; t.KeyDown += (s, e) => { if (e.Key is Key.Enter or Key.Space) { e.Handled = true; Go(); } }; return t;
        }
        static TCombo Combo(List<string> ids, string cur, Action<string> pick) { var c = new TCombo(280, ids.Select(Theme.NameOf).Cast<object>().ToArray()) { SelectedIndex = Math.Max(0, ids.IndexOf(cur)) }; c.SelectedIndexChanged += (s, e) => { if (c.SelectedIndex >= 0) { string id = ids[c.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(() => pick(id)); } }; return c; }
        static Control Swatch(bool dark, Action changed) { var p = Plus(dark); return L.Row(new PaletteChip(p) { Width = 120, Height = 30 }, L.Text(p.Title(I18n.En)), new TButton("고르기 · 만들기…", BtnKind.Normal, "edit", async () => { await PaletteDialog.Run(NowApp.Main, dark); T.Apply(); changed(); })); }
    }

    /// <summary>팔레트 색 띠 (바탕 · 칸 · 글자 · 포인트 · 두 번째)</summary>
    sealed class PaletteChip : Control
    {
        readonly Palette _p; public PaletteChip(Palette p) { _p = p; IsHitTestVisible = false; }
        public override void Render(DrawingContext c)
        {
            var r = new Rect(Bounds.Size); double rad = Math.Min(8, r.Height / 2); using var _ = c.PushClip(new RoundedRect(r, rad)); c.FillRectangle(ThemeUi.Br(_p[Role.Window]), r); double w = r.Width, h = r.Height; c.DrawRectangle(ThemeUi.Br(_p[Role.Surface]), new Pen(ThemeUi.Br(_p[Role.Line])), new Rect(w * .08, h * .2, w * .5, h * .6), 4, 4);
            c.FillRectangle(ThemeUi.Br(_p[Role.Text]), new Rect(w * .14, h * .36, w * .3, Math.Max(2, h * .09))); c.FillRectangle(ThemeUi.Br(_p[Role.Sub]), new Rect(w * .14, h * .56, w * .2, Math.Max(2, h * .08))); c.DrawEllipse(ThemeUi.Br(_p[Role.Accent]), null, new Point(w * .71, h / 2), h * .24, h * .24); c.DrawEllipse(ThemeUi.Br(_p[Role.Accent2]), null, new Point(w * .88, h / 2), h * .17, h * .17); c.DrawRectangle(null, new Pen(ThemeUi.Br(_p[Role.Line])), r.Deflate(.5), rad, rad);
        }
    }

    /// <summary>색 고르기: 채도 · 밝기 네모 + 색상 띠 (끌기 · 화살표 키)</summary>
    sealed class ColorPad : Control
    {
        double _h, _s, _v; public event Action<int, bool> Picked; int _drag;
        public ColorPad() { Height = 170; MinWidth = 200; Focusable = true; Cursor = new Cursor(StandardCursorType.Cross); AutomationProperties.SetName(this, I18n.T("색상환")); }
        public int Color_ { get { var c = HsvColor.ToRgb(_h, _s, _v); return Clr.Rgb(c.R, c.G, c.B); } set { if (value == Color_) return; var h = ThemeUi.Col(value).ToHsv(); if (h.S > .001) _h = h.H; _s = h.S; _v = h.V; InvalidateVisual(); } }
        Rect Sv => new(0, 0, Bounds.Width, Bounds.Height - 30); Rect Hue => new(0, Bounds.Height - 20, Bounds.Width, 16);
        void Take(Point p, bool end) { if (_drag == 1) { _s = Math.Clamp(p.X / Sv.Width, 0, 1); _v = 1 - Math.Clamp(p.Y / Sv.Height, 0, 1); } else if (_drag == 2) _h = Math.Clamp(p.X / Hue.Width, 0, .9999) * 360; InvalidateVisual(); Picked?.Invoke(Color_, end); }
        protected override void OnPointerPressed(PointerPressedEventArgs e) { Focus(); var p = e.GetPosition(this); _drag = p.Y > Bounds.Height - 25 ? 2 : 1; e.Pointer.Capture(this); Take(p, false); e.Handled = true; } protected override void OnPointerMoved(PointerEventArgs e) { if (_drag > 0) Take(e.GetPosition(this), false); } protected override void OnPointerReleased(PointerReleasedEventArgs e) { if (_drag > 0) Take(e.GetPosition(this), true); _drag = 0; e.Pointer.Capture(null); }
        protected override void OnKeyDown(KeyEventArgs e) { double d = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? .1 : .02; switch (e.Key) { case Key.Left: _s = Math.Max(0, _s - d); break; case Key.Right: _s = Math.Min(1, _s + d); break; case Key.Up: _v = Math.Min(1, _v + d); break; case Key.Down: _v = Math.Max(0, _v - d); break; case Key.PageUp: _h = (_h + 5) % 360; break; case Key.PageDown: _h = (_h + 355) % 360; break; default: base.OnKeyDown(e); return; } e.Handled = true; InvalidateVisual(); Picked?.Invoke(Color_, true); }
        public override void Render(DrawingContext c)
        {
            var a = Sv; var hue = HsvColor.ToRgb(_h, 1, 1); LinearGradientBrush G(double x, double y, params (Color c, double o)[] s) { var b = new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(x, y, RelativeUnit.Relative) }; foreach (var q in s) b.GradientStops.Add(new GradientStop(q.c, q.o)); return b; }
            c.DrawRectangle(G(1, 0, (Colors.White, 0), (hue, 1)), null, a, 8, 8); c.DrawRectangle(G(0, 1, (Color.FromArgb(0, 0, 0, 0), 0), (Colors.Black, 1)), null, a, 8, 8); var k = new Point(_s * a.Width, (1 - _v) * a.Height); c.DrawEllipse(ThemeUi.Br(Color_), new Pen(Brushes.White, 2.5), k, 7, 7); c.DrawEllipse(null, new Pen(Brushes.Black, 1), k, 8.5, 8.5);
            c.DrawRectangle(G(1, 0, Enumerable.Range(0, 7).Select(i => (HsvColor.ToRgb(Math.Min(359.9, i * 60), 1, 1), i / 6.0)).ToArray()), null, Hue, 8, 8); double x = _h / 360 * Hue.Width; c.DrawRectangle(ThemeUi.Br(Clr.Rgb(hue.R, hue.G, hue.B)), new Pen(Brushes.White, 2.5), new Rect(Math.Clamp(x - 5, 0, Hue.Width - 10), Hue.Y - 2, 10, Hue.Height + 4), 4, 4);
        }
    }

    /// <summary>팔레트 고르기 · 만들기 창</summary>
    static class PaletteDialog
    {
        static readonly string[] Names = { "창 바탕", "칸 바탕", "칸 바탕 2", "선", "글자", "보조 글자", "포인트", "포인트 위 글자", "두 번째 포인트", "좋음", "주의", "위험" };
        public static async Task Run(Visual owner, bool dark)
        {
            var book = ThemeUi.Book; var p = ThemeUi.Plus(dark).Copy(); var saved = p.Copy(); var undo = new Stack<Palette>(); int role = (int)Role.Accent; var left = new StackPanel { Spacing = 10 }; var right = new StackPanel { Spacing = 10 }; var preview = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch }; var warn = new StackPanel { Spacing = 6 }; var roles = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }; var pad = new ColorPad(); var hex = new TInput(110, "#RRGGBB"); var name = L.Bold("", 16); bool filling = false, dragging = false; TButton undoB = null; var roleT = L.Bold("");
            bool Dirty() => !p.SameLook(saved); void Push() { undo.Push(p.Copy()); if (undo.Count > 60) { var k = undo.ToArray().Take(50).Reverse(); undo = new Stack<Palette>(k); } }
            // 기본 팔레트를 고치기 시작하면 이름 없는 내 팔레트가 됨
            void Own() { if (p.BuiltIn) { p.Name = p.Title(I18n.En); p.NameEn = null; p.Id = ""; } }
            void Edit(Action a) { Push(); Own(); a(); Show(); } void Load(Palette q) { p = q.Copy(); saved = p.Copy(); undo.Clear(); Show(); FillLeft(); }
            async Task<bool> Leave() { if (!Dirty()) return true; int r = await Dialogs.Custom(owner, "팔레트", "저장하지 않은 팔레트가 있습니다.", new[] { "계속 고치기", "버리기" }, b => { }, 420); return r == 1; }
            async void Pick(Palette q) { if (await Leave()) Load(q); }
            TButton Chip(Palette q) { var b = new TButton("", BtnKind.Ghost) { Padding = new Thickness(6, 5), Height = double.NaN, MinHeight = 0, Content = L.Stack(new PaletteChip(q) { Width = 96, Height = 34 }, new TextBlock { Text = q.Title(I18n.En), FontSize = 11.5, Foreground = T.Text, TextAlignment = TextAlignment.Center, Width = 96, TextTrimming = TextTrimming.CharacterEllipsis }) }; AutomationProperties.SetName(b, q.Title(I18n.En)); if (q.Id == p.Id && q.Id != "") b.BorderBrush = T.Accent; b.Click += (s, e) => Pick(q); return b; }
            void FillLeft()
            {
                left.Children.Clear(); var mine = book.List.Where(q => q.Dark == dark).ToList(); left.Children.Add(L.Text(I18n.F("내 팔레트 ({0}/{1})", book.List.Count, PaletteBook.Max), true)); if (mine.Count == 0) left.Children.Add(L.Text("복제하거나 색을 바꾸면 여기에 생깁니다", true)); else left.Children.Add(L.Row(mine.Select(q => (Control)Chip(q)).ToArray()));
                left.Children.Add(L.Text("기본 팔레트", true)); left.Children.Add(L.Row(Palette.Presets(dark).Select(q => (Control)Chip(q)).ToArray()));
                left.Children.Add(L.Row(new TButton("한 가지 색으로…", BtnKind.Normal, "sun", () => _ = One()), new TButton("사진에서…", BtnKind.Normal, "image", () => _ = Picture()), new TButton("무작위", BtnKind.Normal, "star", () => Edit(() => Take(Palette.Random(System.Random.Shared.Next(), dark)))), new TButton("가져오기…", BtnKind.Normal, "download", () => _ = Import())));
            }
            void Take(Palette q) { q.Name = p.Name; q.Id = p.Id; q.NameEn = null; q.Radius = p.Radius; q.Density = p.Density; q.FontScale = p.FontScale; q.Gradient = p.Gradient; p = q; }
            var radius = new TSlider(0, 20, 8, 180); var dens = new TSegment("촘촘", "보통", "넉넉"); var fs = new TSlider(80, 150, 100, 180); var grad = new TCheck("버튼에 두 색 섞기"); var fsT = L.Text("", true); undoB = new TButton("되돌리기", BtnKind.Normal, "history", () => { if (undo.Count > 0) { p = undo.Pop(); Show(); } }); TButton more = null;
            radius.ValueChanged += (s, e) => { if (!filling) Edit(() => p.Radius = radius.Int); }; dens.SelectedIndexChanged += (s, e) => { if (!filling) Edit(() => p.Density = dens.SelectedIndex); }; fs.ValueChanged += (s, e) => { if (!filling) Edit(() => p.FontScale = fs.Int); }; grad.CheckedChanged += (s, e) => { if (!filling) Edit(() => p.Gradient = grad.Checked); };
            pad.Picked += (c, end) => { if (!dragging) { Push(); Own(); dragging = true; } p.C[role] = c; if (end) dragging = false; Show(); }; hex.TextChanged += (s, e) => { if (!filling && Clr.TryHex(hex.Text, out int c) && c != p.C[role] && hex.Text.Trim().TrimStart('#').Length == 6) Edit(() => p.C[role] = c); };
            void Show()
            {
                filling = true; name.Text = (p.Name.Length == 0 && !p.BuiltIn ? I18n.T("내 팔레트") : p.Title(I18n.En)) + (Dirty() ? " *" : ""); roles.Children.Clear(); for (int i = 0; i < Names.Length; i++) { int k = i; var b = new TButton(Names[i], BtnKind.Normal) { MinHeight = 32, Padding = new Thickness(8, 0, 10, 0) }; ((StackPanel)b.Content).Children.Insert(0, new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(5), Background = ThemeUi.Br(p.C[i]), BorderBrush = T.InputBorder, BorderThickness = new Thickness(1) }); if (i == role) b.BorderBrush = T.Accent; b.Click += (s, e) => { role = k; Show(); }; roles.Children.Add(b); }
                roleT.Text = I18n.T(Names[role]); if (!dragging) pad.Color_ = p.C[role]; if (!hex.IsFocused || !Clr.TryHex(hex.Text, out int hx) || hx != p.C[role]) hex.Text = Clr.Hex(p.C[role]); radius.Value = p.Radius; dens.SelectedIndex = p.Density; fs.Value = p.FontScale; fsT.Text = p.FontScale + "%"; grad.Checked = p.Gradient; undoB.IsEnabled = undo.Count > 0; preview.Content = Preview(p);
                warn.Children.Clear(); var bad = p.Issues(); if (bad.Count > 0) { var x = bad[0]; warn.Children.Add(L.Note(I18n.F("'{0}' 이(가) '{1}' 위에서 잘 안 보입니다 (대비 {2}, {3} 이상 필요)", I18n.T(Names[(int)x.Fore]), I18n.T(Names[(int)x.Back]), x.Ratio.ToString("0.0"), x.Need.ToString("0.#")) + (bad.Count > 1 ? " · " + I18n.F("외 {0}곳", bad.Count - 1) : ""), true)); warn.Children.Add(new TButton("읽히게 고치기", BtnKind.Normal, "check", () => Edit(() => { var q = p.Fixed(); p.C = q.C; }))); } filling = false;
            }
            async Task<bool> Save() { if (p.BuiltIn) return true; if (p.Id.Length == 0) { string n = await Dialogs.Input(owner, "팔레트 이름을 정해 주세요.", p.Name, "팔레트 저장"); if (n == null) return false; p.Name = n; } if (!book.Save(p)) { await Dialogs.Error(owner, book.List.Count >= PaletteBook.Max ? I18n.F("팔레트는 {0}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", PaletteBook.Max) : "팔레트를 저장하지 못했습니다. 디스크 공간과 폴더 권한을 확인해 주세요."); return false; } saved = p.Copy(); Show(); FillLeft(); return true; }
            async Task One() { int cur = p[Role.Accent]; var cp = new ColorPad { Color_ = cur }; var tint = new TSlider(0, 100, 35, 200); var cc = cur; cp.Picked += (c, e) => cc = c; if (await Dialogs.Custom(owner, "한 가지 색으로", "색 하나를 고르면 바탕 · 글자 · 버튼 색을 어울리게 만듭니다.", new[] { "만들기", "취소" }, b => { b.Body.Children.Add(cp); b.Body.Children.Add(new TRowPanel("바탕에 색 입히기", tint)); }, 460) == 0) Edit(() => Take(Palette.FromColor(cc, dark, tint.Int / 100.0))); }
            async Task Picture()
            {
                var f = await Files.Open(owner, "사진 고르기", false, null, ("사진", new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif" })); if (f == null || f.Length == 0) return; int[] cols = null; try { cols = await Task.Run(() => { using var s = SkiaSharp.SKBitmap.Decode(f[0]) ?? throw new IOException(); using var m = s.Resize(new SkiaSharp.SKImageInfo(96, 96), new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Linear, SkiaSharp.SKMipmapMode.Linear)); return Palette.Dominant(m.Pixels.Where(q => q.Alpha > 128).Select(q => Clr.Rgb(q.Red, q.Green, q.Blue)).ToArray()); }); } catch (Exception ex) { Kit.Log("사진 색 찾기 실패: " + ex.Message); }
                if (cols == null || cols.Length == 0) { await Dialogs.Error(owner, "이 사진을 열지 못했습니다. PNG 나 JPG 로 바꿔서 다시 해 보세요."); return; } int sel = -1; await Dialogs.Custom(owner, "사진에서", "사진에서 찾은 색입니다. 포인트로 쓸 색을 고르세요.", new[] { "취소" }, b => b.Body.Children.Add(L.Row(cols.Select((c, i) => { var t = new TButton("", BtnKind.Normal, null, null, Clr.Hex(c)) { Width = 56, Height = 56 }; ((StackPanel)t.Content).Children.Insert(0, new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(8), Background = ThemeUi.Br(c) }); t.Click += (s, e) => { sel = i; b.Close(5); }; return (Control)t; }).ToArray())), 480); if (sel >= 0) Edit(() => Take(Palette.FromColor(cols[sel], dark)));
            }
            async Task Import()
            {
                var t = new TInput(0, "NOWP1.…", "", 3); var err = L.Color_("팔레트 코드가 아니거나 중간이 잘렸습니다. 코드를 처음부터 끝까지 다시 복사해 주세요.", T.Danger); err.IsVisible = false; Palette q = null; if (await Dialogs.Custom(owner, "팔레트 가져오기", "NOWP1. 로 시작하는 공유 코드를 붙여 넣거나 .nowpalette 파일을 여세요.", new[] { "가져오기", "파일 열기", "취소" }, b => { b.Body.Children.Add(t); b.Body.Children.Add(err); b.FirstFocus = t; b.CanCloseAsync = async r => { if (r == 1) { var f = await Files.Open(owner, "팔레트 가져오기", false, null, ("Now 팔레트", new[] { "*.nowpalette" })); if (f?.Length > 0) try { if (new FileInfo(f[0]).Length <= 65536) t.Text = File.ReadAllText(f[0]).Trim(); } catch (IOException) { } return false; } if (r != 0) return true; q = Palette.FromCode((t.Text ?? "").Trim()); err.IsVisible = q == null; return q != null; }; }, 520) != 0) return;
                q.Id = ""; if (!book.Save(q)) { await Dialogs.Error(owner, I18n.F("팔레트는 {0}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", PaletteBook.Max)); return; } if (q.Dark != dark) { await Dialogs.Info(owner, q.Dark ? "어두운 팔레트라서 '다크 플러스' 목록에 넣었습니다." : "밝은 팔레트라서 '라이트 플러스' 목록에 넣었습니다."); FillLeft(); return; } Load(q);
            }
            async Task Share() { string code = p.ToCode(); int r = await Dialogs.Custom(owner, "팔레트 공유", "이 코드를 다른 Now 앱(PC · Linux · Android)의 '가져오기' 에 붙여 넣으면 같은 팔레트가 됩니다.", new[] { "코드 복사", "파일로 저장", "닫기" }, b => b.Body.Children.Add(new Border { Background = T.Input, CornerRadius = new CornerRadius(T.Radius), Padding = new Thickness(12, 9), Child = L.Mono(code) }), 560); if (r == 0) await NowApp.Copy(code); else if (r == 1) { string n = string.Concat(p.Title(I18n.En).Split(Path.GetInvalidFileNameChars())), f = await Files.Save(owner, "파일로 저장", (n.Length == 0 ? "palette" : n) + ".nowpalette", null, ("Now 팔레트", new[] { "*.nowpalette" })); if (f != null) try { File.WriteAllText(f, code + "\n"); } catch (Exception ex) { await Dialogs.Error(owner, ex.Message); } } }
            void More() { bool own = !p.BuiltIn && p.Id.Length > 0; Menus.Show(more, ("복제", "copy", () => { var q = p.Copy(); q.Name = p.Title(I18n.En) + " 2"; q.NameEn = null; q.Id = ""; if (book.Save(q)) Load(q); }), ("이름 바꾸기", "edit", own ? async () => { string n = await Dialogs.Input(owner, "새 이름", p.Name, "이름 바꾸기"); if (n == null) return; var q = saved.Copy(); q.Name = n; if (book.Save(q)) { p.Name = q.Name; saved.Name = q.Name; Show(); FillLeft(); } } : null), ("위로", "up", own ? () => { book.Move(p.Id, -1); FillLeft(); } : null), ("아래로", "down", own ? () => { book.Move(p.Id, 1); FillLeft(); } : null), (null, null, null), ("지우기", "trash", own ? async () => { if (!await Dialogs.Confirm(owner, I18n.F("'{0}' 팔레트를 지울까요? 이 팔레트를 쓰는 다른 Now 앱은 지금 색을 그대로 유지합니다.", p.Name), "지우기", danger: true)) return; book.Delete(p.Id); Load(Palette.Preset(dark ? "d3" : "l3")); } : null)); }
            more = new TButton("", BtnKind.Normal, "more", More, "팔레트 관리"); FillLeft(); Show();
            right.Children.Add(L.Split(name, undoB, new TButton("공유…", BtnKind.Normal, "share", () => _ = Share()), more)); right.Children.Add(preview); right.Children.Add(warn); right.Children.Add(roles); right.Children.Add(L.Row(roleT, hex)); right.Children.Add(pad); right.Children.Add(new TRowPanel("모서리", radius)); right.Children.Add(new TRowPanel("간격", dens)); right.Children.Add(new TRowPanel("글자 크기", L.Row(fs, fsT))); right.Children.Add(grad);
            await Dialogs.Custom(owner, dark ? "다크 플러스 팔레트" : "라이트 플러스 팔레트", null, new[] { "이 팔레트 쓰기", "저장", "닫기" }, b =>
            {
                b.Body.Children.Add(new TwoPane(left, right)); b.Body.Children.Add(ThemeUi.SafeButton(() => { T.Apply(); b.Close(-1); })); b.CanCloseAsync = async r => { if (r == 1) { await Save(); return false; } if (r == 2) return await Leave(); if (Dirty() && !await Save()) return false; ThemeUi.SetPlus(p); return true; };
            }, 900);
        }
        /// <summary>팔레트로 그린 작은 앱 화면</summary>
        static Control Preview(Palette p0)
        {
            var p = p0; IBrush B(Role r) => ThemeUi.Br(p[r]); double rd = p.Radius, f = 13.0 * p.FontScale / 100, h = p.Density == 0 ? 26 : p.Density == 2 ? 36 : 31, g = p.Density == 0 ? 6 : p.Density == 2 ? 13 : 9; TextBlock Tx(string s, Role r, bool bold = false, double k = 1) => new() { Text = I18n.T(s), Foreground = B(r), FontSize = f * k, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            Control Btn(string s, bool main) => new Border { Height = h, Padding = new Thickness(13, 0), CornerRadius = new CornerRadius(rd), Background = !main ? B(Role.Surface) : p.Gradient ? new LinearGradientBrush { StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(ThemeUi.Col(p[Role.Accent]), 0), new GradientStop(ThemeUi.Col(p[Role.Accent2]), 1) } } : B(Role.Accent), BorderBrush = B(Role.Line), BorderThickness = new Thickness(main ? 0 : 1), Child = Tx(s, main ? Role.OnAccent : Role.Text, main) }; Control Nav(string s, bool on) => new Border { CornerRadius = new CornerRadius(rd), Background = on ? ThemeUi.Br(Clr.Mix(p[Role.Window], p[Role.Accent], p.Dark ? .24 : .14)) : null, Padding = new Thickness(9, 5), Child = Tx(s, on ? Role.Text : Role.Sub, on) };
            var card = new Border { Background = B(Role.Surface), BorderBrush = B(Role.Line), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(rd == 0 ? 0 : rd + 4), Padding = new Thickness(13, 11), Child = new StackPanel { Spacing = g, Children = { Tx("이 앱의 버튼과 글자가 이렇게 보입니다", Role.Text, true), Tx("보조 글자", Role.Sub, false, .93), new Border { Background = B(Role.Surface2), CornerRadius = new CornerRadius(rd), Padding = new Thickness(9, 6), Child = Tx("입력 칸", Role.Text) }, L.Row(Btn("저장", true), Btn("취소", false)), L.Row(Tx("좋음", Role.Good), Tx("주의", Role.Warn), Tx("위험", Role.Danger), Tx("두 번째 포인트", Role.Accent2)) } } }; var nav = new StackPanel { Width = 92, Spacing = 3, Margin = new Thickness(0, 0, 11, 0), Children = { Nav("홈", true), Nav("목록", false), Nav("설정", false) } }; DockPanel.SetDock(nav, Dock.Left);
            return new Border { Background = B(Role.Window), BorderBrush = T.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Child = new DockPanel { Children = { nav, card } } };
        }
        /// <summary>넓으면 두 단, 좁으면 위아래</summary>
        sealed class TwoPane : Panel
        {
            public TwoPane(Control a, Control b) { Children.Add(a); Children.Add(b); } static bool Two(double w) => w >= 700;
            protected override Size MeasureOverride(Size s) { double w = double.IsInfinity(s.Width) ? 850 : s.Width; var a = Children[0]; var b = Children[1]; if (Two(w)) { a.Measure(new Size(w * .4 - 12, double.PositiveInfinity)); b.Measure(new Size(w * .6 - 12, double.PositiveInfinity)); return new Size(w, Math.Max(a.DesiredSize.Height, b.DesiredSize.Height)); } a.Measure(new Size(w, double.PositiveInfinity)); b.Measure(new Size(w, double.PositiveInfinity)); return new Size(w, a.DesiredSize.Height + b.DesiredSize.Height + 16); }
            protected override Size ArrangeOverride(Size s) { var a = Children[0]; var b = Children[1]; if (Two(s.Width)) { a.Arrange(new Rect(0, 0, s.Width * .4 - 12, s.Height)); b.Arrange(new Rect(s.Width * .4 + 12, 0, s.Width * .6 - 12, s.Height)); } else { b.Arrange(new Rect(0, 0, s.Width, b.DesiredSize.Height)); a.Arrange(new Rect(0, b.DesiredSize.Height + 16, s.Width, a.DesiredSize.Height)); } return s; }
        }
    }
}
