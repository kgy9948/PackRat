// 클로드 에디션의 '동작 막대': 페이지의 주 동작을 본문 단 아래 가운데에 모은 둥근 막대 (왼쪽 = 상태 글 · 진행, 오른쪽 끝 = 채운 버튼 하나).
// 보일 것이 없으면 자리도 차지하지 않는다. 앱은 KitForm.Actions(...) 로 넣는다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using NowKit.Themes;
using NowKit.UI;

namespace NowKit
{
    public sealed class DockBar : Panel
    {
        readonly List<Control> _left = new List<Control>(), _right = new List<Control>();
        Rectangle _bar; bool _fitting;
        public DockBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Bottom; Height = 0; BackColor = T.Cur.Window;
        }
        public void Clear() { _left.Clear(); _right.Clear(); foreach (var c in Controls.Cast<Control>().ToList()) c.Dispose(); Controls.Clear(); Fit(); }
        public void AddAll(Control[] cs)
        {
            SuspendLayout();
            foreach (var c in cs)
            {
                if (c is TButton b)
                {
                    // 채운 버튼은 하나만, 나머지는 글자로. 위험한 일은 붉은 글자
                    if (b.Kind == BtnKind.Danger) { b.Kind = BtnKind.Ghost; b.DangerText = true; }
                    else if (b.Kind == BtnKind.Normal || (b.Kind == BtnKind.Primary && _right.Any(x => x is TButton q && q.Kind == BtnKind.Primary))) b.Kind = BtnKind.Ghost;
                    if (b.Kind == BtnKind.Ghost) { b.Font = T.Cur.Font; b.Fit(); }
                    _right.Add(b);
                }
                else _left.Add(c);
                c.BackColor = c is TButton || c is Label || c is FlowLayoutPanel || c is TCheck ? Color.Transparent : c.BackColor;
                Controls.Add(c);
                c.VisibleChanged += (s, e) => Fit(); c.SizeChanged += (s, e) => Fit(); c.TextChanged += (s, e) => Fit();
            }
            // 주 버튼이 맨 오른쪽
            var main = _right.FirstOrDefault(x => x is TButton q && q.Kind == BtnKind.Primary); if (main != null) { _right.Remove(main); _right.Add(main); }
            ResumeLayout(false); Fit();
        }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); Fit(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_fitting) Fit(); }

        /// <summary>자리 잡기: 오른쪽부터 버튼, 왼쪽에 글. 폭이 모자라면 줄을 늘림</summary>
        public void Fit()
        {
            if (_fitting || Parent == null) return; _fitting = true;
            try
            {
                var l = _left.Where(c => c.Visible && !(c is Label x && x.Text.Length == 0)).ToList(); var r = _right.Where(c => c.Visible).ToList();
                if (l.Count + r.Count == 0) { if (Height != 0) Height = 0; return; }
                int gap = T.Dpi(8), pad = T.Dpi(12), row = T.Ch(32), inner = Math.Max(T.Dpi(300), Math.Min(Parent.ClientSize.Width - T.Dpi(48), T.Dpi(ClaudeLook.Column)) - pad * 2);
                // 버튼 줄
                var rows = new List<List<Control>> { new List<Control>() }; int used = 0;
                foreach (var b in Enumerable.Reverse(r)) { if (used > 0 && used + gap + b.Width > inner) { rows.Add(new List<Control>()); used = 0; } rows[rows.Count - 1].Add(b); used += (used > 0 ? gap : 0) + b.Width; }
                int first = rows[0].Sum(c => c.Width + gap), lw = l.Sum(c => Math.Min(c is Label q && q.AutoSize ? TextRenderer.MeasureText(q.Text, q.Font).Width : c.Width, inner) + gap);
                bool own = lw > inner - (rows.Count == 1 ? first : 0) && (rows.Count > 1 || r.Count > 0 && lw > inner - first); int n = rows.Count + (own ? 1 : 0);
                int need = own || rows.Count > 1 ? inner : Math.Min(inner, Math.Max(lw + first, T.Dpi(320))), w = need + pad * 2, h = n * row + (n - 1) * T.Dpi(4) + T.Dpi(20);
                Height = h + T.Dpi(22); _bar = new Rectangle((Parent.ClientSize.Width - w) / 2, T.Dpi(6), w, h);
                int y = _bar.Bottom - T.Dpi(10) - row;
                foreach (var line in rows) { int x = _bar.Right - pad; foreach (var b in line) { x -= b.Width; b.Location = new Point(x, y + (row - b.Height) / 2); x -= gap; } y -= row + T.Dpi(4); }
                int lx = _bar.X + pad + T.Dpi(4), ly = own ? _bar.Y + T.Dpi(10) : _bar.Bottom - T.Dpi(10) - row, room = own ? inner : inner - first;
                foreach (var c in l)
                {
                    if (c is Label q) { q.AutoSize = false; q.AutoEllipsis = true; q.TextAlign = ContentAlignment.MiddleLeft; q.Size = new Size(Math.Max(T.Dpi(40), Math.Min(room - (lx - _bar.X - pad), TextRenderer.MeasureText(q.Text, q.Font).Width + T.Dpi(4))), row); }
                    c.Location = new Point(lx, ly + (row - c.Height) / 2); lx += c.Width + gap;
                }
                Invalidate();
            }
            finally { _fitting = false; }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Height == 0) return; var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            // 부드러운 그림자 (12%)
            for (int i = 5; i >= 1; i--) using (var p = Theme.RoundRect(RectangleF.Inflate(new RectangleF(_bar.X, _bar.Y + T.Dpi(3), _bar.Width, _bar.Height), i * T.DpiScale, i * T.DpiScale), T.Dpi(ClaudeLook.DockRadius + i))) using (var b = new SolidBrush(Color.FromArgb(t.Dark ? 14 : 7, 0, 0, 0))) g.FillPath(b, p);
            using (var p = Theme.RoundRect(new RectangleF(_bar.X + 0.5f, _bar.Y + 0.5f, _bar.Width - 1, _bar.Height - 1), T.Dpi(ClaudeLook.DockRadius))) { using (var b = new SolidBrush(t.Surface)) g.FillPath(b, p); using (var pen = new Pen(t.Border)) g.DrawPath(pen, p); }
        }
    }

    /// <summary>기다리는 중: 잉크 점 세 개가 차례로 숨을 쉼 (Windows 에서 애니메이션을 껐으면 멈춘 점)</summary>
    public sealed class TDots : Control
    {
        readonly System.Windows.Forms.Timer _t = new System.Windows.Forms.Timer { Interval = 60 };
        public TDots()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(T.Dpi(34), T.Dpi(16)); BackColor = Color.Transparent; TabStop = false; _t.Tick += (s, e) => { if (Visible) Invalidate(); }; if (T.Motion && !DevShot.On) _t.Start(); Disposed += (s, e) => _t.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.HQ(e.Graphics); float ms = Environment.TickCount & 0xFFFFFF, r = T.Dpi(3);
            for (int i = 0; i < 3; i++) { double k = _t.Enabled ? 0.5 + 0.5 * Math.Sin(ms / 1400.0 * 2 * Math.PI - i * 0.9) : 0.6; float q = r * (float)(0.7 + 0.3 * k); using (var b = new SolidBrush(Color.FromArgb((int)(90 + 150 * k), T.Cur.Claude ? T.Cur.Text : T.Cur.Accent))) e.Graphics.FillEllipse(b, T.Dpi(6) + i * T.Dpi(11) - q, Height / 2f - q, q * 2, q * 2); }
        }
    }
}
