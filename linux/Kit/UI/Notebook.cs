// 클로드 에디션 '책상 위의 공책' 의 배치 (규격: NowKit/Themes/THEMES.md 2장): 왼쪽 여백 메뉴와 책갈피 · 760 폭 한 줄 본문 · 상자 없는 구역 · 아래 동작 막대.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NowKit.Themes;

namespace NowKit.UI
{
    /// <summary>짧은 움직임. 시스템이 움직임을 껐거나 검수 중이면 바로 끝값</summary>
    static class Anim { public static void Run(Visual v, double ms, Action<double> step) { var top = TopLevel.GetTopLevel(v); if (Shot.On || !SystemTheme.Motion || top == null) { step(1); return; } TimeSpan? t0 = null; step(0); void F(TimeSpan t) { t0 ??= t; double k = Math.Min(1, (t - t0.Value).TotalMilliseconds / ms); step(1 - (1 - k) * (1 - k) * (1 - k)); if (k < 1) top.RequestAnimationFrame(F); } top.RequestAnimationFrame(F); } }

    sealed class NotebookShell : Shell
    {
        const double Over = ClaudeLook.TabOver; double M = ClaudeLook.Margin; bool _narrow = true; readonly StackPanel _nav = new() { Spacing = 2 }; Panel _root; Border _line, _dock; Grid _host; ScrollViewer _sv; Control _content; Panel _bar; Image _logo; TextBlock _ver; bool _bottom; int _last = -1; double _tw = ClaudeLook.Margin;
        public NotebookShell(KitWindow w) : base(w) { }
        public override Thickness Pad => new(_bottom ? 18 : 28 + Over, ClaudeLook.PageTop, _bottom ? 18 : 28, 104); public override double Max => _narrow ? ClaudeLook.Column : 1016; public override double FillBottom => _dock?.IsVisible == true || Will ? 92 : 22; public override double HeadMax => Max;
        bool Will => true;
        public override Control Build(Control banner, Control content)
        {
            _content = content; _logo = new Image { Source = NowApp.Logo, Width = 34, Height = 34, Margin = new Thickness((M - 34) / 2, 16, 0, 12), HorizontalAlignment = HorizontalAlignment.Left }; ToolTip.SetTip(_logo, Kit.Meta.Title); _ver = new TextBlock { Text = "v" + Kit.VersionText, FontSize = 10.5, Foreground = T.SubText, Width = M, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 10) };
            _bar = new DockPanel(); _dock = new Border { Background = T.Surface, BorderBrush = T.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(ClaudeLook.DockRadius), Padding = new Thickness(18, 9, 9, 9), BoxShadow = BoxShadows.Parse("0 6 22 0 #1F000000"), MaxWidth = ClaudeLook.Column, Margin = new Thickness(28 + Over, 0, 28, 16), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Child = _bar, IsVisible = false };
            DockPanel.SetDock(banner, Dock.Top); _host = new Grid { Children = { new DockPanel { Children = { banner, content } }, _dock } }; _line = new Border { Background = T.Border }; _sv = new ScrollViewer { Content = _nav, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden }; _root = new Panel(); Arrange(); return _root;
        }
        void Arrange()
        {
            foreach (var c in new Control[] { _host, _line, _sv, _logo, _ver }) (c.Parent as Panel)?.Children.Remove(c); _root.Children.Clear();
            _dock.Margin = _bottom ? new Thickness(18, 0, 18, 16) : new Thickness(28 + Over, 0, 28, 16); if (_bottom)
            {
                // 좁은 창: 여백이 아래 막대가 되고 책갈피는 윗선을 넘어 섬
                _nav.Orientation = Orientation.Horizontal; _nav.HorizontalAlignment = HorizontalAlignment.Center; _sv.Width = double.NaN; _sv.Height = 66; _sv.HorizontalAlignment = HorizontalAlignment.Stretch; _sv.VerticalAlignment = VerticalAlignment.Bottom; _line.Width = double.NaN; _line.Height = 1; _line.HorizontalAlignment = HorizontalAlignment.Stretch; _line.VerticalAlignment = VerticalAlignment.Bottom; _line.Margin = new Thickness(0, 0, 0, 56); _host.Margin = new Thickness(0, 0, 0, 57); _root.Children.Add(_host); _root.Children.Add(_line); _root.Children.Add(_sv);
            }
            else
            {
                _nav.Orientation = Orientation.Vertical; _nav.HorizontalAlignment = HorizontalAlignment.Left; _sv.Height = double.NaN; _sv.Width = double.NaN; _sv.HorizontalAlignment = HorizontalAlignment.Stretch; _sv.VerticalAlignment = VerticalAlignment.Stretch; _line.Height = double.NaN; _line.Width = 1; _line.HorizontalAlignment = HorizontalAlignment.Left; _line.VerticalAlignment = VerticalAlignment.Stretch; _line.Margin = new Thickness(M, 0, 0, 0); _host.Margin = new Thickness(M + 1, 0, 0, 0);
                DockPanel.SetDock(_logo, Dock.Top); DockPanel.SetDock(_ver, Dock.Bottom); var side = new DockPanel { Width = M + Over, HorizontalAlignment = HorizontalAlignment.Left, Children = { _logo, _ver, _sv } }; _root.Children.Add(_host); _root.Children.Add(_line); _root.Children.Add(side);
            }
        }
        public override void Resize(double width) { bool b = width < 560; double tw = b ? Math.Clamp((width - 6) / Math.Max(1, W.Pages.Count(p => !p.Sep)) - 2, 54, M) : M; bool nav = tw != _tw, nar = width - (b ? 0 : M) < 900, col = nar != _narrow; _tw = tw; _narrow = nar; if (_bottom != b) { _bottom = b; Arrange(); Nav(); W.RefreshPage(); } else { if (nav) Nav(); if (col) W.RefreshPage(); } }
        public override void Nav()
        {
            // 여백의 폭: 가장 긴 낱말이 들어가게 (72 ~ 96)
            double need = ClaudeLook.Margin; foreach (var p in W.Pages) if (!p.Sep) foreach (var w in I18n.T(p.Text).Split(' ')) need = Math.Max(need, new FormattedText(w, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(NowApp.Font, FontStyle.Normal, FontWeight.SemiBold), 12, null).Width + 20);
            need = Math.Min(ClaudeLook.MarginMax, Math.Ceiling(need)); if (need != M) { M = need; if (!_bottom) _tw = M; _logo.Margin = new Thickness((M - 34) / 2, 16, 0, 12); _ver.Width = M; Arrange(); }
            _nav.Children.Clear(); int i = 0, now = -1; foreach (var p in W.Pages)
            {
                if (p.Sep) { if (!_bottom) _nav.Children.Add(new Border { Height = 10 }); continue; } string key = p.Key, text = I18n.T(p.Text); bool on = key == W.Page; if (on) now = i; i++;
                var fore = on ? T.AccentText : T.SubText; var ic = new Panel { Children = { new TIcon(p.Icon, 21, fore) { HorizontalAlignment = HorizontalAlignment.Center } }, HorizontalAlignment = HorizontalAlignment.Center, Width = 40 }; if (p.Badge != null) ic.Children.Add(new Border { Background = on ? T.AccentText : T.Accent, Width = 7, Height = 7, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 4, 0) });
                var s = new StackPanel { Spacing = 3, Width = _tw - 8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { ic, new TextBlock { Text = text, FontSize = 12, LineHeight = 14, Foreground = fore, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal } } };
                var b = new Tab(on) { Content = s, Width = _bottom ? _tw : on ? M + Over - 6 : M - 6, Margin = _bottom ? new Thickness(1, on ? 0 : Over + 1, 1, on ? 6 : 0) : new Thickness(6, 0, 0, 0), MinHeight = _bottom ? 54 : 58, HorizontalAlignment = HorizontalAlignment.Left }; if (on && !_bottom) s.Margin = new Thickness(0, 0, Over, 0); b.Click += (x, e) => W.ShowPage(key); AutomationProperties.SetName(b, text + (p.Badge != null ? " " + p.Badge : "")); _nav.Children.Add(b);
                if (on && _last >= 0 && _last != now) { double from = (_last - now) * (_bottom ? _tw + 2 : 60); var tr = new TranslateTransform(); b.RenderTransform = tr; bool bt = _bottom; Avalonia.Threading.Dispatcher.UIThread.Post(() => Anim.Run(b, ClaudeLook.TabMs, k => { if (bt) tr.X = from * (1 - k); else tr.Y = from * (1 - k); }), Avalonia.Threading.DispatcherPriority.Loaded); }
            }
            _last = now;
        }
        public override void Settle(Control c) { var tr = new TranslateTransform(); c.RenderTransform = tr; Avalonia.Threading.Dispatcher.UIThread.Post(() => Anim.Run(c, ClaudeLook.SettleMs, k => { tr.Y = ClaudeLook.SettlePx * (1 - k); c.Opacity = k; }), Avalonia.Threading.DispatcherPriority.Loaded); }
        public override void Place(string status, IReadOnlyList<PageAction> actions, Panel header)
        {
            _bar.Children.Clear(); var main = actions.FirstOrDefault(a => a.Primary); TButton B(PageAction a, BtnKind k) => new(a.Text, k, k == BtnKind.Primary ? a.Icon : null, a.Act) { IsEnabled = a.Enabled };
            if (main == null) { _dock.IsVisible = false; if (header == null) return; if (status != null) header.Children.Add(L.Text(status, true)); foreach (var a in actions) header.Children.Add(B(a, BtnKind.Ghost)); return; }
            var r = L.Row(actions.Where(a => a != main).Select(a => (Control)B(a, BtnKind.Ghost)).Append(B(main, BtnKind.Primary)).ToArray()); r.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(r, Dock.Right); _bar.Children.Add(r); var t = L.Text(status ?? W.HeadLine ?? "", true); t.VerticalAlignment = VerticalAlignment.Center; t.MaxLines = 2; t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 14, 0); _bar.Children.Add(t); _dock.IsVisible = true;
        }

        public static Control Head(string title, string desc, Control[] right)
        {
            var t = new TextBlock { Text = I18n.T(title), FontFamily = T.HeadFont, FontSize = T.Header, FontWeight = FontWeight.SemiBold, Foreground = T.Text, TextWrapping = TextWrapping.Wrap }; var slot = L.Row(right); slot.Margin = new Thickness(14, 0, 0, 0); slot.HorizontalAlignment = HorizontalAlignment.Right; slot.VerticalAlignment = VerticalAlignment.Center; slot.Name = "actions"; DockPanel.SetDock(slot, Dock.Right); var top = new DockPanel { Children = { slot, t } }; var d = string.IsNullOrEmpty(desc) ? null : L.Text(desc); if (d != null) { d.Foreground = T.SubText; d.LineHeight = 22; } return new StackPanel { Spacing = 7, Margin = new Thickness(0, 0, 0, 10), Children = { top, d ?? new TextBlock { IsVisible = false } } };
        }
        public static void Sect(TCard c, string title, string sub, bool obj)
        {
            var head = title == null && sub == null ? null : new StackPanel { Spacing = 5 }; if (title != null) head.Children.Add(new TextBlock { Text = I18n.T(title), FontFamily = T.HeadFont, FontSize = obj ? 17 : T.CardTitle, FontWeight = FontWeight.SemiBold, Foreground = T.Text, TextWrapping = TextWrapping.Wrap }); if (sub != null) head.Children.Add(L.Text(sub, true));
            if (obj) { c.Background = T.Surface; c.BorderBrush = T.Border; c.BorderThickness = new Thickness(1); c.CornerRadius = new CornerRadius(ClaudeLook.ObjectRadius); c.Padding = new Thickness(18, 15, 18, 16); if (head == null) c.Child = c.Body; else { head.Margin = new Thickness(0, 0, 0, 10); c.Child = new StackPanel { Children = { head, c.Body } }; } return; }
            c.Background = T.Clear; c.BorderBrush = T.Border; c.BorderThickness = new Thickness(0, head == null ? 0 : 1, 0, 0); c.Padding = new Thickness(0, head == null ? 0 : 18, 0, head == null ? 8 : 24); if (head == null) c.Child = c.Body; else c.Child = new Hang(head, c.Body);
        }
        /// <summary>넓으면 제목과 설명을 왼쪽 1/3 에 걸고 내용은 오른쪽에, 좁으면 위아래로</summary>
        sealed class Hang : Panel
        {
            const double HeadW = ClaudeLook.HangHead, Gap = ClaudeLook.HangGap; public Hang(Control h, Control b) { Children.Add(h); Children.Add(b); } static bool Side(double w) => w >= 800;
            protected override Size MeasureOverride(Size a) { double w = double.IsInfinity(a.Width) ? ClaudeLook.Column : a.Width; var h = Children[0]; var b = Children[1]; if (Side(w)) { h.Measure(new Size(HeadW, double.PositiveInfinity)); b.Measure(new Size(w - HeadW - Gap, double.PositiveInfinity)); return new Size(w, Math.Max(h.DesiredSize.Height, b.DesiredSize.Height)); } h.Measure(new Size(w, double.PositiveInfinity)); b.Measure(new Size(w, double.PositiveInfinity)); return new Size(w, h.DesiredSize.Height + 12 + b.DesiredSize.Height); }
            protected override Size ArrangeOverride(Size s) { var h = Children[0]; var b = Children[1]; if (Side(s.Width)) { h.Arrange(new Rect(0, 0, HeadW, h.DesiredSize.Height)); b.Arrange(new Rect(HeadW + Gap, 0, s.Width - HeadW - Gap, s.Height)); } else { h.Arrange(new Rect(0, 0, s.Width, h.DesiredSize.Height)); b.Arrange(new Rect(0, h.DesiredSize.Height + 12, s.Width, b.DesiredSize.Height)); } return s; }
        }
        sealed class Tab : Button
        {
            readonly bool _on; public Tab(bool on) { _on = on; Cursor = new Cursor(StandardCursorType.Hand); Template = new FuncControlTemplate<Tab>((o, s) => new ContentPresenter { Name = "PART_ContentPresenter", [!ContentPresenter.BackgroundProperty] = o[!BackgroundProperty], [!ContentPresenter.ContentProperty] = o[!ContentProperty], CornerRadius = new CornerRadius(ClaudeLook.TabRadius), Padding = new Thickness(0, 7), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center }.RegisterInNameScope(s)); Paint(); }
            protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsPointerOverProperty) Paint(); } void Paint() => Background = _on ? T.Accent : IsPointerOver ? T.Surface2 : T.Clear;
        }
    }
}
