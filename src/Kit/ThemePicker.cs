// 설정 › 화면 › 테마: 테마 고르기 + 자동일 때 밝은/어두운 쪽 + 플러스 팔레트 + 언제나 보이는 '심플 테마로 돌아가기'.
// 앱이 자기 설정 화면을 직접 만들면 ThemePicker.AddRows(카드, 창, 바뀐 뒤 할 일) 하나만 부르면 된다.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using NowKit.Themes;
using NowKit.UI;

namespace NowKit
{
    public static class ThemePicker
    {
        /// <param name="changed">설정을 저장한 뒤 창을 새 테마로 다시 만드는 일 (보통 Kit.RequestRebuild)</param>
        public static void AddRows(TCard card, ThemedForm owner, Action changed)
        {
            var choices = Kit.ThemeChoices; string cur = ThemeIds.Canon(Kit.Get("theme", "auto")); if (!choices.Contains(cur)) cur = "auto";
            var th = new TCombo(260, choices.Select(Kit.ThemeLabel).Cast<object>().ToArray()) { SelectedIndex = Array.IndexOf(choices, cur) };
            th.SelectedIndexChanged += (s, e) => { Kit.Set("theme", choices[th.SelectedIndex]); changed(); };
            KitForm.Row(card, "테마", th);
            if (cur == "auto")
                foreach (bool dark in new[] { false, true })
                {
                    var d = dark; var side = Kit.SideChoices(d); int at = Math.Max(0, Array.IndexOf(side, ThemeIds.Canon(Kit.Get(Kit.SideKey(d), ""))));
                    var cb = new TCombo(260, side.Select(Kit.ThemeLabel).Cast<object>().ToArray()) { SelectedIndex = at };
                    cb.SelectedIndexChanged += (s, e) => { Kit.Set(Kit.SideKey(d), cb.SelectedIndex == 0 ? null : side[cb.SelectedIndex]); if (Kit.SystemDark == d || ThemeIds.IsPlus(side[cb.SelectedIndex]) || ThemeIds.IsPlus(side[at])) changed(); };
                    KitForm.Row(card, d ? "어두울 때" : "밝을 때", cb);
                    if (ThemeIds.IsPlus(side[at])) KitForm.Row(card, d ? "어두운 팔레트" : "밝은 팔레트", Swatch(owner, d, changed));
                }
            else if (ThemeIds.IsPlus(cur)) KitForm.Row(card, "팔레트", Swatch(owner, cur == "dark-plus", changed));
            KitForm.Full(card, KitForm.Sub(Note(cur)));
            if (T.Cur.Pal != null || T.Cur.Claude)
            {
                var b = new SafeButton("심플 테마로 돌아가기"); b.Click += (s, e) => { Kit.Set("theme", "auto"); Kit.Set(Kit.SideKey(false), null); Kit.Set(Kit.SideKey(true), null); changed(); };
                KitForm.Full(card, b);
            }
        }
        static string Note(string cur) =>
            cur == "auto" ? "Windows 의 밝은/어두운 모드를 따라 위에서 고른 두 테마를 오갑니다." :
            ThemeIds.IsPlus(cur) ? "내가 고르거나 만든 팔레트로 칠합니다. 팔레트는 공유 코드로 다른 Now 앱과 폰에 옮길 수 있습니다." :
            ThemeIds.IsClaude(cur) ? "공책처럼 읽히는 배치입니다. 메뉴는 왼쪽 여백에, 주 버튼은 아래 가운데에 모입니다." : "언제나 이 테마를 씁니다. '자동' 을 고르면 Windows 밝기를 따라갑니다.";
        static Control Swatch(ThemedForm owner, bool dark, Action changed)
        {
            var b = new PaletteButton(Kit.PlusPalette(dark)); b.Click += (s, e) => { if (PaletteForm.Open(owner, dark)) changed(); }; return b;
        }
    }

    /// <summary>어떤 팔레트에서도 보이는 버튼 (늘 흰 바탕 · 검은 글자)</summary>
    public sealed class SafeButton : Control
    {
        bool _hover;
        public SafeButton(string text)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Text = text; Font = Theme.All[0].Font; Cursor = Cursors.Hand; var z = TextRenderer.MeasureText(I18n.T(text), Font); Size = new Size(z.Width + T.Dpi(28), T.Fh(32));
        }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); if (Font != null) Width = TextRenderer.MeasureText(Text, Font).Width + T.Dpi(28); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.HQ(g); g.Clear(T.BackOf(Parent));
            using (var p = Theme.RoundRect(new RectangleF(1, 1, Width - 2.5f, Height - 2.5f), T.Dpi(6))) { g.FillPath(_hover ? Brushes.Gainsboro : Brushes.White, p); using (var pen = new Pen(Color.FromArgb(0x40, 0x40, 0x40), Focused ? 2.4f : 1.2f)) g.DrawPath(pen, p); }
            TextRenderer.DrawText(g, I18n.T(Text), Font, ClientRectangle, Color.Black, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>팔레트 하나를 작은 그림(창 · 칸 · 글자 · 버튼)으로 보여 주는 그리기</summary>
    static class PaletteArt
    {
        public static Color C(Palette p, Role r) => Theme.C(p[r]);
        public static void Paint(Graphics g, RectangleF r, Palette p)
        {
            Theme.HQ(g); float u = r.Height / 40f, rad = Math.Min(10, p.Radius) * u * 0.7f;
            using (var path = Theme.RoundRect(r, 6 * u))
            {
                using (var b = new SolidBrush(C(p, Role.Window))) g.FillPath(b, path);
                var card = new RectangleF(r.X + 5 * u, r.Y + 5 * u, r.Width - 10 * u, r.Height - 10 * u);
                using (var c = Theme.RoundRect(card, rad)) { using (var b = new SolidBrush(C(p, Role.Surface))) g.FillPath(b, c); using (var pen = new Pen(C(p, Role.Line))) g.DrawPath(pen, c); }
                using (var b = new SolidBrush(C(p, Role.Text))) g.FillRectangle(b, card.X + 5 * u, card.Y + 6 * u, card.Width * 0.38f, 3.2f * u);
                using (var b = new SolidBrush(C(p, Role.Sub))) g.FillRectangle(b, card.X + 5 * u, card.Y + 12 * u, card.Width * 0.28f, 2.4f * u);
                var bt = new RectangleF(card.Right - 5 * u - 18 * u, card.Y + 6 * u, 18 * u, 10 * u);
                using (var c = Theme.RoundRect(bt, rad * 0.7f)) if (p.Gradient) using (var b = new LinearGradientBrush(RectangleF.Inflate(bt, 1, 1), C(p, Role.Accent), C(p, Role.Accent2), 0f)) g.FillPath(b, c); else using (var b = new SolidBrush(C(p, Role.Accent))) g.FillPath(b, c);
                using (var b = new SolidBrush(C(p, Role.OnAccent))) g.FillRectangle(b, bt.X + 5 * u, bt.Y + 4 * u, 8 * u, 2 * u);
                float x = card.X + 5 * u; foreach (var q in new[] { Role.Accent2, Role.Good, Role.Warn, Role.Danger }) { using (var b = new SolidBrush(C(p, q))) g.FillEllipse(b, x, card.Bottom - 9 * u, 5 * u, 5 * u); x += 8 * u; }
                using (var pen = new Pen(Theme.Mix(C(p, Role.Line), C(p, Role.Sub), 0.4f))) g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>지금 팔레트의 그림 + 이름 (누르면 팔레트 창)</summary>
    sealed class PaletteButton : Control
    {
        readonly Palette _p; bool _hover;
        public PaletteButton(Palette p)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            _p = p; Size = new Size(T.Dpi(260), T.Dpi(52)); Cursor = Cursors.Hand; AccessibleName = p.Title(I18n.En); Font = T.Cur.Font;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = T.Cur; Theme.HQ(g); g.Clear(T.BackOf(Parent)); float rad = Math.Max(t.Radius, 2);
            using (var p = Theme.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), rad)) { using (var b = new SolidBrush(_hover ? t.Hover : t.Input)) g.FillPath(b, p); using (var pen = new Pen(t.InputBorder)) g.DrawPath(pen, p); }
            int h = Height - T.Dpi(12); PaletteArt.Paint(g, new RectangleF(T.Dpi(6), T.Dpi(6), h * 1.75f, h), _p); int x = T.Dpi(6) + (int)(h * 1.75f) + T.Dpi(10);
            TextRenderer.DrawText(g, _p.Title(I18n.En), t.Font, new Rectangle(x, 0, Width - x - T.Dpi(26), Height), t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            using (var f = new Font("Segoe MDL2 Assets", T.Pt(8f))) TextRenderer.DrawText(g, "\uE76C", f, new Rectangle(Width - T.Dpi(26), 0, T.Dpi(20), Height), t.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Focused && ShowFocusCues) T.Focus(g, new RectangleF(0, 0, Width, Height), rad);
        }
    }
}
