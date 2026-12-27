// 공용 컨트롤. 이름 · 쓰는 법은 Windows 판 Controls.cs 와 같게 (TButton · TCheck · TCombo · TSegment · TInput · TCard · L …). 색은 T 의 붓을 그대로 씀.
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
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace NowKit.UI
{
    public enum BtnKind { Normal, Primary, Danger, Ghost }

    public class TButton : Button
    {
        BtnKind _kind; internal bool Filled; readonly TextBlock _text; TIcon _icon;
        public BtnKind Kind { get => _kind; set { _kind = value; Paint(); } }
        public string Text { get => _text.Text; set { _text.Text = I18n.T(value); _text.IsVisible = !string.IsNullOrEmpty(value); if (Tip == null) AutomationProperties.SetName(this, _text.Text); } }
        public string Icon { get => _icon?.Icon; set { if (_icon != null) _icon.Icon = value; } }
        string _tip; public string Tip { get => _tip; set { _tip = I18n.T(value); ToolTip.SetTip(this, _tip); AutomationProperties.SetName(this, _tip); } }
        /// <param name="icon">Ic 의 이름 (없으면 null). 글자가 없으면 아이콘 단추: tip 을 꼭 줄 것</param>
        public TButton(string text, BtnKind kind = BtnKind.Normal, string icon = null, Action click = null, string tip = null)
        {
            _kind = kind; _text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13.5 }; if (kind == BtnKind.Primary) _text.FontWeight = FontWeight.Medium;
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center }; if (icon != null) p.Children.Add(_icon = new TIcon(icon, 17)); p.Children.Add(_text); Content = p; Text = text; if (tip != null) Tip = tip;
            bool only = string.IsNullOrEmpty(text); Padding = new Thickness(only ? 8 : 14, 0); MinHeight = T.Shape.ButtonHeight; MinWidth = only ? T.Shape.ButtonHeight : 64; CornerRadius = new CornerRadius(T.Radius); BorderThickness = new Thickness(1); Cursor = new Cursor(StandardCursorType.Hand); HorizontalAlignment = HorizontalAlignment.Left; VerticalAlignment = VerticalAlignment.Center;
            Template = new FuncControlTemplate<TButton>((o, s) => new ContentPresenter
            {
                Name = "PART_ContentPresenter", [!ContentPresenter.BackgroundProperty] = o[!BackgroundProperty], [!ContentPresenter.BorderBrushProperty] = o[!BorderBrushProperty], [!ContentPresenter.BorderThicknessProperty] = o[!BorderThicknessProperty], [!ContentPresenter.CornerRadiusProperty] = o[!CornerRadiusProperty],
                [!ContentPresenter.ContentProperty] = o[!ContentProperty], [!ContentPresenter.PaddingProperty] = o[!PaddingProperty], [!ContentPresenter.ForegroundProperty] = o[!ForegroundProperty], HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            }.RegisterInNameScope(s));
            if (click != null) Click += (o, e) => click(); Paint();
        }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsPointerOverProperty || e.Property == IsPressedProperty || e.Property == IsEffectivelyEnabledProperty) Paint(); }
        void Paint()
        {
            bool over = IsPointerOver, down = IsPressed; Opacity = IsEffectivelyEnabled ? 1 : 0.45;
            switch (_kind)
            {
                case BtnKind.Primary: Background = over || down ? T.AccentHover : T.AccentFill; Foreground = T.AccentText; BorderBrush = T.Clear; break;
                case BtnKind.Danger: Background = over || down || Filled ? T.Danger : T.Surface; Foreground = over || down || Filled ? T.Dark && !T.Cur.Simple ? T.Window : White : T.Danger; BorderBrush = T.Danger; break;
                case BtnKind.Ghost when T.Notebook: Background = T.Clear; Foreground = down ? T.SubText : T.Text; BorderBrush = T.Clear; _text.TextDecorations = over ? TextDecorations.Underline : null; break;
                case BtnKind.Ghost: Background = down ? T.Pressed : over ? T.Hover : T.Clear; Foreground = T.Text; BorderBrush = T.Clear; break;
                default: Background = down ? T.Pressed : over ? T.Hover : T.Surface; Foreground = T.Text; BorderBrush = T.BtnLine; break;
            }
        }
        internal static readonly IBrush White = Brushes.White;
    }

    /// <summary>켜고 끄기(스위치) 또는 하나 고르기(radio). 줄 전체를 누를 수 있음</summary>
    public class TCheck : ToggleButton
    {
        readonly Mark _mark; readonly TextBlock _text; public readonly bool Radio; readonly string _group; public event EventHandler CheckedChanged;
        public string Text { get => _text.Text; set { _text.Text = I18n.T(value); AutomationProperties.SetName(this, _text.Text); } }
        public bool Checked { get => IsChecked == true; set => IsChecked = value; }
        public TCheck(string text, bool radio = false, string group = "g")
        {
            Radio = radio; _group = group; _mark = new Mark(this) { Width = radio ? 20 : 38, Height = 20, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0) }; _text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = T.FontSize, Foreground = T.Text }; Text = text;
            Cursor = new Cursor(StandardCursorType.Hand); HorizontalAlignment = HorizontalAlignment.Left; Padding = new Thickness(0, 5); MinHeight = 32;
            Template = new FuncControlTemplate<TCheck>((o, s) => { DockPanel.SetDock(o._mark, Dock.Left); (o._mark.Parent as Panel)?.Children.Remove(o._mark); (o._text.Parent as Panel)?.Children.Remove(o._text); o._text.Margin = new Thickness(10, 0, 0, 0); return new Border { Background = T.Clear, [!Border.PaddingProperty] = o[!PaddingProperty], Child = new DockPanel { Children = { o._mark, o._text } } }; });
        }
        protected override void Toggle() { if (Radio) IsChecked = true; else IsChecked = IsChecked != true; }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e); if (e.Property == IsEffectivelyEnabledProperty) Opacity = IsEffectivelyEnabled ? 1 : 0.45; if (e.Property == IsPointerOverProperty) _mark?.InvalidateVisual(); if (e.Property != IsCheckedProperty) return;
            _mark?.InvalidateVisual(); if (Radio && Checked && this.GetVisualParent() is { } root) foreach (var c in Top(root).GetVisualDescendants().OfType<TCheck>()) if (c != this && c.Radio && c._group == _group) c.IsChecked = false;
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
        static Visual Top(Visual v) { for (int i = 0; i < 4 && v.GetVisualParent() is { } p; i++) v = p; return v; }
        sealed class Mark : Control
        {
            readonly TCheck _o; public Mark(TCheck o) { _o = o; T.Changed += InvalidateVisual; DetachedFromVisualTree += (s, e) => T.Changed -= InvalidateVisual; AttachedToVisualTree += (s, e) => { T.Changed -= InvalidateVisual; T.Changed += InvalidateVisual; }; }
            public override void Render(DrawingContext c)
            {
                bool on = _o.Checked, over = _o.IsPointerOver; double h = Bounds.Height, w = Bounds.Width; var r = new Rect(1, 1, w - 2, h - 2);
                if (_o.Radio && T.Notebook) { c.DrawEllipse(T.Input, new Pen(on ? T.Accent : T.InputBorder, 1.5), r.Center, r.Width / 2 - 0.5, r.Height / 2 - 0.5); if (on) c.DrawEllipse(T.Accent, null, r.Center, 4.5, 4.5); return; }
                if (_o.Radio) { c.DrawEllipse(on ? T.Accent : T.Input, new Pen(on ? T.Accent : over ? T.SubText : T.InputBorder, 1.5), r.Center, r.Width / 2 - 0.5, r.Height / 2 - 0.5); if (on) c.DrawEllipse(T.AccentText, null, r.Center, 4, 4); return; }
                c.DrawRectangle(on ? (over ? T.AccentHover : T.Accent) : over ? T.Hover : T.Input, new Pen(on ? T.Accent : over ? T.SubText : T.InputBorder, 1.5), r, r.Height / 2, r.Height / 2); double k = 5.6; var kc = new Point(on ? r.Right - h / 2 + 1 : r.Left + h / 2 - 1, r.Center.Y); c.DrawEllipse(on ? T.AccentText : T.Notebook ? T.InputBorder : T.SubText, null, kc, k, k);
                if (on && T.Notebook) c.DrawGeometry(null, new Pen(T.Accent, 1.6, null, PenLineCap.Round, PenLineJoin.Round), StreamGeometry.Parse(FormattableString.Invariant($"M{kc.X - 2.4},{kc.Y + 0.2}L{kc.X - 0.6},{kc.Y + 2}L{kc.X + 2.6},{kc.Y - 2}")));   // 색만으로 알리지 않게 손잡이에 표시
            }
        }
    }

    /// <summary>한 줄 (또는 여러 줄) 입력</summary>
    public class TInput : TextBox
    {
        protected override Type StyleKeyOverride => typeof(TextBox);
        /// <summary>Windows 판과 모양을 맞춤: input.Box.Text</summary>
        public TInput Box => this;
        public event Action Enter;
        public TInput(double width = 260, string hint = null, string value = "", int lines = 1, bool password = false)
        { CaretBlinkInterval = TimeSpan.Zero;   // 깜빡이는 커서는 화면 고리를 계속 돌려 초당 50번 넘게 깨어나고 CPU 를 2% 씀 (노트북 배터리)
           
            if (width > 0) { MinWidth = Math.Min(width, 160); MaxWidth = width; Width = double.NaN; HorizontalAlignment = HorizontalAlignment.Left; } PlaceholderText = I18n.T(hint); Text = value; MinHeight = 34; Padding = new Thickness(10, 6); FontSize = T.FontSize; VerticalContentAlignment = VerticalAlignment.Center; CornerRadius = T.Notebook ? new CornerRadius(6, 6, 0, 0) : new CornerRadius(T.Radius);
            if (lines > 1) { AcceptsReturn = true; TextWrapping = TextWrapping.Wrap; Height = 20 * lines + 16; VerticalContentAlignment = VerticalAlignment.Top; } if (password) { PasswordChar = '•'; RevealPassword = false; }
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Enter && !AcceptsReturn && Enter != null) { e.Handled = true; Enter(); return; } base.OnKeyDown(e); }
        protected override Size MeasureOverride(Size a) { double w = !double.IsInfinity(MaxWidth) && !double.IsInfinity(a.Width) ? Math.Min(MaxWidth, a.Width) : !double.IsInfinity(MaxWidth) ? MaxWidth : a.Width; var s = base.MeasureOverride(new Size(w, a.Height)); return double.IsInfinity(w) ? s : new Size(Math.Max(s.Width, w), s.Height); }
    }

    /// <summary>숫자 입력 (− 값 +)</summary>
    public class TNumber : Border
    {
        readonly TextBox _b; readonly decimal _min, _max; decimal _v; public decimal Step = 1; public event EventHandler ValueChanged;
        public decimal Value { get => _v; set { var v = Math.Max(_min, Math.Min(_max, value)); bool ch = v != _v; _v = v; _b.Text = v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); if (ch) ValueChanged?.Invoke(this, EventArgs.Empty); } }
        public TNumber(decimal min, decimal max, decimal value = 0, double width = 130)
        {
            _min = min; _max = max; _b = new TextBox { TextAlignment = TextAlignment.Center, BorderThickness = new Thickness(0), Background = T.Clear, MinWidth = 40, MinHeight = 30, Padding = new Thickness(2, 5), VerticalContentAlignment = VerticalAlignment.Center };
            var m = new TButton("", BtnKind.Ghost, "minus", () => Value -= Step, "줄이기") { MinHeight = 30, MinWidth = 32 }; var p = new TButton("", BtnKind.Ghost, "plus", () => Value += Step, "늘리기") { MinHeight = 30, MinWidth = 32 }; DockPanel.SetDock(m, Dock.Left); DockPanel.SetDock(p, Dock.Right);
            Child = new DockPanel { Children = { m, p, _b } }; Width = width; Background = T.Input; BorderBrush = T.InputBorder; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(T.Radius); HorizontalAlignment = HorizontalAlignment.Left; Value = value; _v = Math.Max(min, Math.Min(max, value));
            void Take() => Value = decimal.TryParse(_b.Text, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : _v; _b.LostFocus += (s, e) => Take(); _b.KeyDown += (s, e) => { if (e.Key == Key.Enter) Take(); else if (e.Key == Key.Up) { Take(); Value += Step; e.Handled = true; } else if (e.Key == Key.Down) { Take(); Value -= Step; e.Handled = true; } };
        }
    }

    /// <summary>목록에서 하나 고르기</summary>
    public class TCombo : ComboBox
    {
        protected override Type StyleKeyOverride => typeof(ComboBox); public event EventHandler SelectedIndexChanged;
        public TCombo(double width = 260, params object[] items) { MinWidth = Math.Min(width, 140); MaxWidth = Math.Max(width, 140); Width = double.NaN; HorizontalAlignment = HorizontalAlignment.Left; MinHeight = 34; FontSize = T.FontSize; CornerRadius = new CornerRadius(T.Radius); SetItems(items); SelectionChanged += (s, e) => { if (e.Source == this || e.Source == null) SelectedIndexChanged?.Invoke(this, EventArgs.Empty); }; }
        public void SetItems(IEnumerable<object> items, int select = 0) { Items.Clear(); foreach (var i in items) Items.Add(new ComboBoxItem { Content = i is string s ? I18n.T(s) : i, Tag = i, FontSize = T.FontSize }); if (Items.Count > 0) SelectedIndex = Math.Min(select, Items.Count - 1); }
        public object Selected => (SelectedItem as ComboBoxItem)?.Tag;
    }

    /// <summary>나란한 단추 중 하나 고르기. 좁으면 아래로 접힘</summary>
    public class TSegment : Border
    {
        readonly List<ToggleButton> _b = new(); int _i; public event EventHandler SelectedIndexChanged;
        public int SelectedIndex { get => _i; set { if (value < 0 || value >= _b.Count) return; bool ch = _i != value; _i = value; Paint(); if (ch) SelectedIndexChanged?.Invoke(this, EventArgs.Empty); } }
        public TSegment(params string[] items)
        {
            var w = new WrapPanel(); Background = T.Notebook ? T.Surface : T.Surface2; BorderBrush = T.Notebook ? T.BtnLine : T.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(T.Radius + 1); Padding = new Thickness(T.Notebook ? 0 : 2); ClipToBounds = T.Notebook; HorizontalAlignment = HorizontalAlignment.Left; Child = w;
            for (int k = 0; k < items.Length; k++)
            {
                int i = k; var t = new TextBlock { Text = I18n.T(items[k]), FontSize = 13.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var b = new ToggleButton { Content = t, MinHeight = 30, Padding = new Thickness(13, 0), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand), Template = new FuncControlTemplate<ToggleButton>((o, s) => new ContentPresenter { Name = "PART_ContentPresenter", [!ContentPresenter.BackgroundProperty] = o[!BackgroundProperty], [!ContentPresenter.ForegroundProperty] = o[!TemplatedControl.ForegroundProperty], [!ContentPresenter.ContentProperty] = o[!ContentControl.ContentProperty], [!ContentPresenter.PaddingProperty] = o[!PaddingProperty], [!ContentPresenter.BorderBrushProperty] = o[!BorderBrushProperty], [!ContentPresenter.BorderThicknessProperty] = o[!BorderThicknessProperty], CornerRadius = new CornerRadius(T.Notebook ? 0 : Math.Max(0, T.Radius - 1)), VerticalContentAlignment = VerticalAlignment.Center }.RegisterInNameScope(s)) };
                AutomationProperties.SetName(b, t.Text); b.Click += (s, e) => { SelectedIndex = i; Paint(); }; b.PointerEntered += (s, e) => Paint(); b.PointerExited += (s, e) => Paint(); b.KeyDown += (s, e) => { if (e.Key is Key.Left or Key.Right) { SelectedIndex = Math.Max(0, Math.Min(_b.Count - 1, _i + (e.Key == Key.Left ? -1 : 1))); _b[_i].Focus(NavigationMethod.Directional); e.Handled = true; } }; _b.Add(b); w.Children.Add(b);
            }
            Paint();
        }
        void Paint() { for (int i = 0; i < _b.Count; i++) { bool on = i == _i; _b[i].IsChecked = on; if (T.Notebook) { _b[i].Background = on ? T.Marker : _b[i].IsPointerOver ? T.Hover : T.Clear; _b[i].Foreground = on ? T.Text : T.SubText; _b[i].BorderThickness = new Thickness(0, 0, 0, 3); _b[i].BorderBrush = on ? T.Accent : T.Clear; ((TextBlock)_b[i].Content).FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; continue; } _b[i].Background = on ? T.Surface : _b[i].IsPointerOver ? T.Hover : T.Clear; _b[i].Foreground = on ? T.Text : T.SubText; _b[i].BorderBrush = on ? T.InputBorder : T.Clear; ((TextBlock)_b[i].Content).FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; } }
    }

    public class TSlider : Slider
    {
        protected override Type StyleKeyOverride => typeof(Slider); public new event EventHandler ValueChanged; public int Int => (int)Math.Round(Value);
        public TSlider(int min, int max, int value = 0, double width = 220) { Minimum = min; Maximum = max; Value = value; Width = width; TickFrequency = 1; IsSnapToTickEnabled = true; HorizontalAlignment = HorizontalAlignment.Left; }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == ValueProperty) ValueChanged?.Invoke(this, EventArgs.Empty); }
    }

    /// <summary>진행 막대 (0~1, 음수면 끝을 모르는 중)</summary>
    public class TProgress : Control
    {
        double _v; public double Value { get => _v; set { value = value < 0 ? -1 : Math.Min(1, value); if (Math.Abs(value - _v) < 0.0005) return; _v = value; InvalidateVisual(); if (value < 0) Tick(); } }
        public IBrush Fill; DateTime _t0 = DateTime.UtcNow;
        public TProgress(double width = 0) { Height = 7; if (width > 0) { MaxWidth = width; } HorizontalAlignment = HorizontalAlignment.Stretch; AttachedToVisualTree += (s, e) => { if (_v < 0) Tick(); }; }
        void Tick() { if (_v < 0 && !Shot.On && TopLevel.GetTopLevel(this) is { } t) t.RequestAnimationFrame(_ => { InvalidateVisual(); Tick(); }); }
        public override void Render(DrawingContext c)
        {
            var r = new Rect(Bounds.Size); if (!T.Notebook) c.DrawRectangle(T.Surface2, null, r, 3.5, 3.5); var f = Fill ?? T.AccentFill;
            if (_v < 0 && T.Notebook) { double t = (DateTime.UtcNow - _t0).TotalSeconds * 2.2; for (int i = 0; i < 3; i++) using (c.PushOpacity(Shot.On ? 1 - i * .3 : .3 + .7 * Math.Max(0, Math.Sin(t - i * .9)))) c.DrawEllipse(T.Text, null, new Point(8 + i * 14, r.Height / 2), 3.2, 3.2); }
            else if (_v < 0) { double k = (DateTime.UtcNow - _t0).TotalSeconds % 1.5 / 1.5, w = r.Width * 0.3, x = -w + (r.Width + w) * k; using (c.PushClip(new RoundedRect(r, 3.5))) c.DrawRectangle(f, null, new Rect(x, 0, w, r.Height), 3.5, 3.5); } else if (T.Notebook) { c.FillRectangle(T.InputBorder, new Rect(0, r.Height / 2 - .5, r.Width, 1)); if (_v > 0) c.DrawRectangle(f, null, new Rect(0, r.Height / 2 - 2, Math.Max(4, r.Width * _v), 4), 2, 2); } else if (_v > 0) using (c.PushClip(new RoundedRect(r, 3.5))) c.DrawRectangle(f, null, new Rect(0, 0, Math.Max(7, r.Width * _v), r.Height), 3.5, 3.5);
        }
    }

    /// <summary>폭에 맞춰 칸 수가 바뀌는 격자 (칸은 모두 같은 폭, 같은 줄은 같은 높이)</summary>
    public sealed class TGrid : Panel
    {
        readonly double _min, _gap; public TGrid(double min = 300, params Control[] cs) { _min = min; _gap = T.Gap; Children.AddRange(cs); }
        int Cols(double w) => Math.Max(1, (int)((w + _gap) / (_min + _gap)));
        protected override Size MeasureOverride(Size a) { double w = double.IsInfinity(a.Width) ? 900 : a.Width; int n = Cols(w); double c = (w - _gap * (n - 1)) / n, h = 0, row = 0; int i = 0; foreach (var k in Children) { if (!k.IsVisible) continue; k.Measure(new Size(c, double.PositiveInfinity)); row = Math.Max(row, k.DesiredSize.Height); if (++i % n == 0) { h += row + _gap; row = 0; } } if (row > 0) h += row + _gap; return new Size(w, Math.Max(0, h - _gap)); }
        protected override Size ArrangeOverride(Size s) { int n = Cols(s.Width); double c = (s.Width - _gap * (n - 1)) / n, y = 0; var l = Children.Where(k => k.IsVisible).ToList(); for (int i = 0; i < l.Count; i += n) { double h = l.Skip(i).Take(n).Max(k => k.DesiredSize.Height); for (int k = i; k < Math.Min(l.Count, i + n); k++) l[k].Arrange(new Rect((k - i) * (c + _gap), y, c, h)); y += h + _gap; } return s; }
    }

    /// <summary>왼쪽 이름 · 오른쪽 내용 한 줄. 좁으면 위아래로</summary>
    public sealed class TRowPanel : Panel
    {
        public TRowPanel(string label, Control v) { Children.Add(new TextBlock { Text = I18n.T(label), Foreground = T.Text, FontSize = T.FontSize, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left }); v.VerticalAlignment = VerticalAlignment.Center; Children.Add(v); }
        const double Label = 190, Gap = 12; bool _stack;
        protected override Size MeasureOverride(Size a)
        {
            var l = Children[0]; var v = Children[1]; double w = double.IsInfinity(a.Width) ? 700 : a.Width; _stack = w < 440; if (_stack) { l.Measure(new Size(w, a.Height)); v.Measure(new Size(w, a.Height)); return new Size(Math.Min(w, Math.Max(l.DesiredSize.Width, v.DesiredSize.Width)), l.DesiredSize.Height + 5 + v.DesiredSize.Height); }
            l.Measure(new Size(Label, a.Height)); v.Measure(new Size(w - Label - Gap, a.Height)); return new Size(Math.Min(w, Label + Gap + v.DesiredSize.Width), Math.Max(l.DesiredSize.Height, v.DesiredSize.Height));
        }
        protected override Size ArrangeOverride(Size s)
        {
            var l = Children[0]; var v = Children[1]; if (_stack) { l.Arrange(new Rect(0, 0, s.Width, l.DesiredSize.Height)); v.Arrange(new Rect(0, l.DesiredSize.Height + 5, s.Width, v.DesiredSize.Height)); } else { l.Arrange(new Rect(0, 0, Label, s.Height)); v.Arrange(new Rect(Label + Gap, 0, Math.Max(0, s.Width - Label - Gap), s.Height)); } return s;
        }
    }

    /// <summary>제목이 있는 묶음. 모양은 테마가 정함: 카드(기본) 또는 선과 제목만 있는 구역(클로드 에디션). 앱 · 기기 · 파일 하나를 나타내면 Object = true (언제나 상자)</summary>
    public class TCard : Border
    {
        public readonly StackPanel Body = new() { Spacing = 8 };
        public TCard(string title = null, string subtitle = null, bool obj = false) { Shell.Section(this, title, subtitle, obj); }
        /// <summary>한 줄 전체</summary>
        public TCard Full(params Control[] cs) { foreach (var c in cs) if (c != null) Body.Children.Add(c); return this; }
        /// <summary>왼쪽 이름 · 오른쪽 컨트롤</summary>
        public TCard Row(string label, Control v) { Body.Children.Add(new TRowPanel(label, v)); return this; }
    }

    /// <summary>글 · 줄 · 쌓기 도우미</summary>
    public static class L
    {
        public static TextBlock Text(string s, bool sub = false, double maxWidth = 0) { var t = new TextBlock { Text = I18n.T(s), TextWrapping = TextWrapping.Wrap, FontSize = sub ? T.Small : T.FontSize, Foreground = sub ? T.SubText : T.Text, LineHeight = sub ? 19 : 21 }; if (maxWidth > 0) t.MaxWidth = maxWidth; if (maxWidth > 0) t.HorizontalAlignment = HorizontalAlignment.Left; return t; }
        public static TextBlock Color_(string s, IBrush c, bool bold = false) => new() { Text = I18n.T(s), TextWrapping = TextWrapping.Wrap, FontSize = T.FontSize, Foreground = c, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal };
        public static TextBlock Bold(string s, double size = 0) => new() { Text = I18n.T(s), TextWrapping = TextWrapping.Wrap, FontSize = size > 0 ? size : T.FontSize, Foreground = T.Text, FontWeight = FontWeight.SemiBold };
        /// <summary>고를 수 있는 글 (경로 · 명령)</summary>
        public static SelectableTextBlock Mono(string s) => new() { Text = s, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = T.Text, FontFamily = new FontFamily("monospace"), SelectionBrush = T.Accent };
        /// <summary>가로로 나란히 (좁으면 다음 줄로)</summary>
        public static WrapPanel Row(params Control[] cs) { var w = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 }; foreach (var c in cs) if (c != null) { c.VerticalAlignment = VerticalAlignment.Center; w.Children.Add(c); } return w; }
        public static StackPanel Stack(params Control[] cs) { var p = new StackPanel { Spacing = 3 }; foreach (var c in cs) if (c != null) p.Children.Add(c); return p; }
        /// <summary>왼쪽이 남는 자리를 다 쓰고 오른쪽 것들은 제 크기로</summary>
        public static DockPanel Split(Control left, params Control[] right) { var d = new DockPanel(); var r = Row(right); r.Margin = new Thickness(12, 0, 0, 0); r.HorizontalAlignment = HorizontalAlignment.Right; DockPanel.SetDock(r, Dock.Right); d.Children.Add(r); d.Children.Add(left); return d; }
        public static Border Line() => new() { Height = 1, Background = T.Border, Margin = new Thickness(0, 4) };
        /// <summary>색 칩 (버전 · 상태)</summary>
        public static Border Chip(string s, IBrush fore = null, IBrush back = null) => new() { Background = back ?? T.Surface2, CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = I18n.T(s), FontSize = 12, Foreground = fore ?? T.SubText, TextTrimming = TextTrimming.CharacterEllipsis } };
        /// <summary>색 띠 안내 (정보 · 주의)</summary>
        public static Border Note(string s, bool warn = false) { var t = Text(s); var d = new DockPanel(); var i = new TIcon(warn ? "warn" : "info", 18, warn ? T.Warn : T.Accent) { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 9, 0) }; DockPanel.SetDock(i, Dock.Left); d.Children.Add(i); d.Children.Add(t); return new() { Background = T.Notebook ? T.Surface2 : T.AccentSoft, CornerRadius = new CornerRadius(T.Radius), Padding = new Thickness(12, 9), Child = d }; }
    }

    /// <summary>메뉴 만들기: Menus.Show(단추, ("열기", "folder", () => …), (null, null, null) = 구분선)</summary>
    public static class Menus
    {
        public static MenuFlyout Make(params (string text, string icon, Action act)[] items)
        {
            var m = new MenuFlyout(); foreach (var (text, icon, act) in items) { if (text == null) { if (m.Items.Count > 0 && m.Items[^1] is not Separator) m.Items.Add(new Separator()); continue; } var a = act; var i = new MenuItem { Header = new TextBlock { Text = I18n.T(text) }, IsEnabled = act != null, FontSize = T.FontSize }; if (icon != null) i.Icon = new TIcon(icon, 16); if (a != null) i.Click += (s, e) => a(); m.Items.Add(i); } return m;
        }
        public static void Show(Control at, params (string text, string icon, Action act)[] items) { var m = Make(items); m.Placement = PlacementMode.BottomEdgeAlignedRight; m.ShowAt(at); }
        /// <summary>오른쪽 클릭 메뉴 (열 때마다 새로 만듦)</summary>
        public static void Context(Control c, Func<(string, string, Action)[]> items) => c.ContextRequested += (s, e) => { var l = items(); if (l == null || l.Length == 0) return; Make(l).ShowAt(c, true); e.Handled = true; };
    }
}
