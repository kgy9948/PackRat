// 화면의 뼈대 (메뉴 · 머리글 · 묶음 · 주요 동작)를 한곳에 모음: 테마가 색뿐 아니라 배치까지 바꿀 수 있게.
//  CardShell = 왼쪽 메뉴 + 카드 (심플 · 플러스) · NotebookShell = 여백 메뉴 + 한 줄 본문 + 아래 동작 막대 (클로드 에디션, Notebook.cs)
// 앱은 KitWindow 의 Header · TCard · Actions 만 쓰면 되고 여기를 직접 부르지 않음.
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

namespace NowKit.UI
{
    /// <summary>페이지의 주요 동작 하나 (심플: 머리글 오른쪽 단추 · 클로드 에디션: 아래 막대)</summary>
    public sealed class PageAction { public string Text, Icon; public Action Act; public bool Primary, Enabled = true; public PageAction(string text, Action act, bool primary = false, string icon = null, bool enabled = true) { Text = text; Act = act; Primary = primary; Icon = icon; Enabled = enabled; } }

    sealed class NavPage { public string Key, Text, Icon, Badge; public Action<StackPanel> Cards; public Func<Control> Fill; public bool Sep; }

    abstract class Shell
    {
        protected readonly KitWindow W; protected Shell(KitWindow w) { W = w; }
        public static Shell For(KitWindow w) => T.Notebook ? new NotebookShell(w) : new CardShell(w);
        /// <summary>메뉴 + 알림 띠 + 내용을 배치한 전체</summary>
        public abstract Control Build(Control banner, Control content); public abstract void Nav(); public virtual void Resize(double width) { }
        /// <summary>카드 페이지의 안쪽 여백 · 가장 넓은 폭</summary>
        public abstract Thickness Pad { get; } public virtual double Max => 1080;
        /// <summary>채움 페이지: 아래 여백 · 머리글의 가장 넓은 폭 (0 = 제한 없음)</summary>
        public virtual double FillBottom => 16; public virtual double HeadMax => 0;
        /// <summary>새 페이지가 놓일 때의 움직임 (없을 수 있음)</summary>
        public virtual void Settle(Control c) { }
        /// <summary>이 페이지의 주요 동작을 놓음 (없으면 빈 목록)</summary>
        public abstract void Place(string status, IReadOnlyList<PageAction> actions, Panel header);
        public static Control Header(string title, string desc, Control[] right)
        {
            if (T.Notebook) return NotebookShell.Head(title, desc, right);
            var t = new TextBlock { Text = I18n.T(title), FontSize = T.Header, FontWeight = FontWeight.SemiBold, Foreground = T.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }; var slot = L.Row(right); slot.Margin = new Thickness(12, 0, 0, 0); slot.HorizontalAlignment = HorizontalAlignment.Right; slot.Name = "actions"; DockPanel.SetDock(slot, Dock.Right); var top = new DockPanel { Children = { slot, t } }; return string.IsNullOrEmpty(desc) ? top : L.Stack(top, L.Text(desc, true));
        }
        public static void Section(TCard c, string title, string sub, bool obj)
        {
            if (T.Notebook) { NotebookShell.Sect(c, title, sub, obj); return; }
            c.Background = T.Surface; c.BorderBrush = T.Border; c.BorderThickness = new Thickness(1); c.CornerRadius = new CornerRadius(T.CardRadius); double k = T.Shape.Density; c.Padding = new Thickness(18 * k, 15 * k, 18 * k, 16 * k); c.Body.Spacing = 8 * k; var p = new StackPanel { Spacing = 10 };
            if (title != null) p.Children.Add(new TextBlock { Text = I18n.T(title), FontSize = T.CardTitle, FontWeight = FontWeight.SemiBold, Foreground = T.Text, TextWrapping = TextWrapping.Wrap }); if (sub != null) p.Children.Add(L.Text(sub, true)); p.Children.Add(c.Body); c.Child = p;
        }
    }

    sealed class CardShell : Shell
    {
        readonly StackPanel _nav = new() { Spacing = 2, Margin = new Thickness(8, 6) }; Border _side; TextBlock _title, _ver; StackPanel _head; bool _rail; public CardShell(KitWindow w) : base(w) { }
        public override Thickness Pad => new(_rail ? 16 : 28, 20, _rail ? 16 : 28, 24);
        public override Control Build(Control banner, Control content)
        {
            var logo = new Image { Source = NowApp.Logo, Width = 30, Height = 30 }; _title = new TextBlock { Text = Kit.Meta.Title, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = T.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; _ver = new TextBlock { Text = "v" + Kit.VersionText, FontSize = 12, Foreground = T.SubText, Margin = new Thickness(18, 6, 8, 12) };
            _head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(16, 16, 8, 10), Children = { logo, _title } }; DockPanel.SetDock(_head, Dock.Top); DockPanel.SetDock(_ver, Dock.Bottom);
            _side = new Border { Background = T.Sidebar, BorderBrush = T.Border, BorderThickness = new Thickness(0, 0, 1, 0), Width = 212, Child = new DockPanel { Children = { _head, _ver, new ScrollViewer { Content = _nav, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } } } }; DockPanel.SetDock(_side, Dock.Left); DockPanel.SetDock(banner, Dock.Top);
            return new DockPanel { Children = { _side, new DockPanel { Children = { banner, content } } } };
        }
        public override void Resize(double width) { bool on = width < 720; if (_rail == on) return; _rail = on; _side.Width = on ? 58 : 212; _title.IsVisible = _ver.IsVisible = !on; _head.Margin = on ? new Thickness(14, 14, 4, 8) : new Thickness(16, 16, 8, 10); Nav(); W.RefreshPage(); }
        public override void Nav()
        {
            _nav.Children.Clear();
            foreach (var p in W.Pages)
            {
                if (p.Sep) { _nav.Children.Add(new Border { Height = 1, Background = T.Border, Margin = new Thickness(8, 8) }); continue; }
                string key = p.Key, text = I18n.T(p.Text); bool sel = key == W.Page; var fore = sel ? T.SidebarSelText : T.SidebarText; var d = new DockPanel(); var ic = new TIcon(p.Icon, 19, fore); DockPanel.SetDock(ic, Dock.Left); d.Children.Add(ic);
                if (p.Badge != null && !_rail) { var b = new Border { Background = T.Accent, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = p.Badge, FontSize = 11.5, Foreground = T.AccentText } }; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
                if (!_rail) d.Children.Add(new TextBlock { Text = text, Foreground = fore, FontSize = T.FontSize, FontWeight = sel ? FontWeight.SemiBold : FontWeight.Normal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                var btn = new NavButton(sel) { Content = d, Padding = new Thickness(_rail ? 11 : 12, 0), MinHeight = 40 }; btn.Click += (s, e) => W.ShowPage(key); AutomationProperties.SetName(btn, text + (p.Badge != null ? " " + p.Badge : "")); if (_rail) ToolTip.SetTip(btn, text); _nav.Children.Add(btn);
            }
        }
        public override void Place(string status, IReadOnlyList<PageAction> actions, Panel header)
        {
            if (header == null) return; if (status != null) header.Children.Add(new TextBlock { Text = I18n.T(status), Foreground = T.SubText, FontSize = T.Small, VerticalAlignment = VerticalAlignment.Center });
            foreach (var a in actions) header.Children.Add(new TButton(a.Text, a.Primary ? BtnKind.Primary : BtnKind.Normal, a.Icon, a.Act) { IsEnabled = a.Enabled });
        }
        sealed class NavButton : Button
        {
            readonly bool _sel; public NavButton(bool sel) { _sel = sel; HorizontalAlignment = HorizontalAlignment.Stretch; Cursor = new Cursor(StandardCursorType.Hand); Template = new FuncControlTemplate<NavButton>((o, s) => new ContentPresenter { Name = "PART_ContentPresenter", [!ContentPresenter.BackgroundProperty] = o[!BackgroundProperty], [!ContentPresenter.ContentProperty] = o[!ContentProperty], [!ContentPresenter.PaddingProperty] = o[!PaddingProperty], CornerRadius = new CornerRadius(T.Radius), VerticalContentAlignment = VerticalAlignment.Center }.RegisterInNameScope(s)); Paint(); }
            protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsPointerOverProperty) Paint(); } void Paint() => Background = _sel ? T.Shape.Gradient ? T.AccentFill : T.SidebarSel : IsPointerOver ? T.Hover : T.Clear;
        }
    }
}
