// ZipNow 아이콘: 도구 모음 단추 · 파일 종류 아이콘 (모두 코드로 그림)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    /// <summary>큰 아이콘 + 아래 글자 도구 단추</summary>
    sealed class IconTool : Control
    {
        readonly string _icon; bool _hot, _down;
        public IconTool(string icon, string text)
        {
            _icon = icon; Text = I18n.T(text);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, true); TabStop = true; AccessibleRole = AccessibleRole.PushButton; AccessibleName = Text;
            BackColor = Color.Transparent; Cursor = Cursors.Hand;
            var t = T.Cur;
            int w = Math.Max(T.Dpi(64), TextRenderer.MeasureText(Text, t.Small).Width + T.Dpi(16));
            Size = new Size(w, T.Dpi(66)); Margin = new Padding(0, 0, T.Dpi(2), 0);
        }
        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        // 키보드: Tab 으로 오고 Enter · 띄어쓰기로 누름
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Enter || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); } base.OnKeyDown(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            if (Focused && ShowFocusCues) using (var p = Theme.RoundRect(new RectangleF(1, 1, Width - 3, Height - 3), T.Dpi(8))) using (var pen = new Pen(t.Accent, T.Dpi(15) / 10f)) g.DrawPath(pen, p);
            if (Enabled && (_hot || _down))
                using (var p = Theme.RoundRect(new RectangleF(1, 1, Width - 3, Height - 3), T.Dpi(8)))
                using (var b = new SolidBrush(_down ? t.Pressed : t.Hover)) g.FillPath(b, p);
            int s = T.Dpi(28);
            var ir = new Rectangle((Width - s) / 2, T.Dpi(7), s, s);
            Glyph.Tool(g, _icon, ir, Enabled ? t.Accent : Kit.Mix(t.Window, t.SubText, 0.5), Enabled ? t.Text : Kit.Mix(t.Window, t.SubText, 0.5));
            TextRenderer.DrawText(g, Text, t.Small, new Rectangle(0, ir.Bottom + T.Dpi(4), Width, T.Dpi(20)), Enabled ? t.Text : t.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.EndEllipsis);
        }
    }

    static class Glyph
    {
        static Pen P(Color c, float w) => new Pen(c, w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };

        /// <summary>도구 모음 아이콘 (accent = 강조색, ink = 선 색)</summary>
        public static void Tool(Graphics g, string name, Rectangle r, Color accent, Color ink)
        {
            float u = r.Width / 24f, x = r.X, y = r.Y;
            PointF Q(float a, float b) => new PointF(x + a * u, y + b * u);
            float lw = Math.Max(1.4f, 1.7f * u);
            using (var pk = P(ink, lw)) using (var pa = P(accent, lw)) using (var fa = new SolidBrush(Color.FromArgb(48, accent)))
            {
                void Box(bool open)
                {
                    // 상자 (압축 파일)
                    var body = new[] { Q(3, 10), Q(21, 10), Q(21, 21), Q(3, 21) };
                    g.FillPolygon(fa, body); g.DrawPolygon(pk, body);
                    if (open) { g.DrawLine(pk, Q(3, 10), Q(1, 6)); g.DrawLine(pk, Q(21, 10), Q(23, 6)); }
                    else g.DrawLine(pk, Q(2, 10), Q(22, 10));
                    g.DrawLine(pa, Q(10.5f, 10), Q(10.5f, 14)); g.DrawLine(pa, Q(13.5f, 10), Q(13.5f, 14));   // 지퍼 손잡이
                }
                switch (name)
                {
                    case "new":      // 상자 + 더하기
                        Box(false); g.DrawLine(pa, Q(18, 1), Q(18, 7)); g.DrawLine(pa, Q(15, 4), Q(21, 4)); break;
                    case "open":     // 열린 폴더
                        var back = new[] { Q(2, 5), Q(9, 5), Q(11, 7.5f), Q(20, 7.5f), Q(20, 10) };
                        g.DrawLines(pk, back);
                        var front = new[] { Q(2, 5), Q(2, 20), Q(19, 20), Q(23, 11), Q(6, 11), Q(2, 20) };
                        g.FillPolygon(fa, new[] { Q(2, 20), Q(19, 20), Q(23, 11), Q(6, 11) });
                        g.DrawLines(pk, front); break;
                    case "extract":  // 상자에서 위로 나오는 화살표
                        Box(true); g.DrawLine(pa, Q(12, 15), Q(12, 1.5f)); g.DrawLines(pa, new[] { Q(8, 5.5f), Q(12, 1.5f), Q(16, 5.5f) }); break;
                    case "extractsel": // 문서 + 아래 화살표
                        var doc = new[] { Q(4, 2), Q(13, 2), Q(17, 6), Q(17, 21), Q(4, 21) };
                        g.FillPolygon(fa, doc); g.DrawPolygon(pk, doc); g.DrawLines(pk, new[] { Q(13, 2), Q(13, 6), Q(17, 6) });
                        g.DrawLine(pa, Q(20, 9), Q(20, 20)); g.DrawLines(pa, new[] { Q(17, 17), Q(20, 20.5f), Q(23, 17) });
                        g.DrawLine(pk, Q(7, 11), Q(14, 11)); g.DrawLine(pk, Q(7, 15), Q(12, 15)); break;
                    case "add":      // 상자로 들어가는 화살표
                        Box(true); g.DrawLine(pa, Q(12, 1.5f), Q(12, 15)); g.DrawLines(pa, new[] { Q(8, 11), Q(12, 15), Q(16, 11) }); break;
                    case "delete":   // 휴지통
                        g.DrawLine(pk, Q(3, 6), Q(21, 6)); g.DrawLines(pk, new[] { Q(9, 6), Q(9.5f, 3), Q(14.5f, 3), Q(15, 6) });
                        var bin = new[] { Q(5, 6), Q(6.5f, 21), Q(17.5f, 21), Q(19, 6) };
                        g.FillPolygon(fa, bin); g.DrawLines(pk, bin);
                        g.DrawLine(pa, Q(10, 10), Q(10.3f, 17)); g.DrawLine(pa, Q(14, 10), Q(13.7f, 17)); break;
                    case "test":     // 방패 + 체크
                        var sh = new[] { Q(12, 2), Q(20, 5), Q(20, 11), Q(12, 22), Q(4, 11), Q(4, 5) };
                        using (var path = new GraphicsPath())
                        {
                            path.AddLine(Q(12, 2), Q(20, 5)); path.AddLine(Q(20, 5), Q(20, 11));
                            path.AddBezier(Q(20, 11), Q(20, 16), Q(16, 19.5f), Q(12, 22)); path.AddBezier(Q(12, 22), Q(8, 19.5f), Q(4, 16), Q(4, 11));
                            path.AddLine(Q(4, 11), Q(4, 5)); path.CloseFigure();
                            g.FillPath(fa, path); g.DrawPath(pk, path);
                        }
                        g.DrawLines(pa, new[] { Q(8, 12), Q(11, 15), Q(16.5f, 8.5f) }); break;
                    case "reveal":   // 돋보기
                        g.FillEllipse(fa, x + 3 * u, y + 3 * u, 13 * u, 13 * u); g.DrawEllipse(pk, x + 3 * u, y + 3 * u, 13 * u, 13 * u);
                        using (var thick = P(accent, lw * 1.6f)) g.DrawLine(thick, Q(14.5f, 14.5f), Q(21, 21)); break;
                    case "info":     // 원 + i
                        g.FillEllipse(fa, x + 2 * u, y + 2 * u, 20 * u, 20 * u); g.DrawEllipse(pk, x + 2 * u, y + 2 * u, 20 * u, 20 * u);
                        g.DrawLine(pa, Q(12, 11), Q(12, 17)); using (var b = new SolidBrush(accent)) g.FillEllipse(b, x + 10.8f * u, y + 6.2f * u, 2.4f * u, 2.4f * u); break;
                    case "settings": // 톱니
                        using (var path = new GraphicsPath())
                        {
                            for (int i = 0; i < 16; i++)
                            {
                                double a = i * Math.PI / 8; float rr = (i % 2 == 0 ? 10 : 7.5f) * u;
                                double a2 = a + Math.PI / 8 * 0.6;
                                path.AddLine((float)(x + 12 * u + rr * Math.Cos(a)), (float)(y + 12 * u + rr * Math.Sin(a)), (float)(x + 12 * u + rr * Math.Cos(a2)), (float)(y + 12 * u + rr * Math.Sin(a2)));
                            }
                            path.CloseFigure(); g.FillPath(fa, path); g.DrawPath(pk, path);
                        }
                        g.DrawEllipse(pa, x + 8.5f * u, y + 8.5f * u, 7 * u, 7 * u); break;
                    case "convert":  // 상자 + 위 · 아래로 엇갈린 두 화살표 (형식 바꾸기)
                        Box(false);
                        g.DrawLine(pa, Q(7, 1.5f), Q(15, 1.5f)); g.DrawLines(pa, new[] { Q(13, -0.2f), Q(15.5f, 1.5f), Q(13, 3.2f) });
                        g.DrawLine(pa, Q(17, 6.5f), Q(9, 6.5f)); g.DrawLines(pa, new[] { Q(11, 4.8f), Q(8.5f, 6.5f), Q(11, 8.2f) }); break;
                    case "tools":    // 조각 넷, 하나는 떨어져 있음
                        foreach (var (a, b) in new[] { (3f, 3f), (3f, 13f), (13f, 13f) }) { g.FillRectangle(fa, x + a * u, y + b * u, 8 * u, 8 * u); g.DrawRectangle(pk, x + a * u, y + b * u, 8 * u, 8 * u); }
                        g.DrawRectangle(pa, x + 14.5f * u, y + 1.5f * u, 8 * u, 8 * u); break;
                    case "up":       // 위 폴더
                        g.DrawLine(pa, Q(12, 20), Q(12, 5)); g.DrawLines(pa, new[] { Q(6, 11), Q(12, 5), Q(18, 11) }); break;
                }
            }
        }

        // ── 파일 종류 ──
        static readonly Dictionary<string, string> Kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static Glyph()
        {
            void K(string kind, params string[] exts) { foreach (var e in exts) Kinds[e] = kind; }
            K("image", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".svg", ".ico", ".psd", ".avif");
            K("video", ".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".m4v", ".flv", ".ts");
            K("audio", ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma", ".opus");
            K("archive", ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".xz", ".bz2", ".zst", ".cab", ".iso", ".lzh", ".alz", ".egg");
            K("code", ".cs", ".js", ".ts", ".tsx", ".jsx", ".py", ".java", ".c", ".cpp", ".h", ".hpp", ".go", ".rs", ".kt", ".swift", ".php", ".rb", ".html", ".css", ".json", ".xml", ".yml", ".yaml", ".sh", ".ps1", ".bat", ".sql", ".lua");
            K("pdf", ".pdf");
            K("word", ".doc", ".docx", ".hwp", ".hwpx", ".rtf", ".odt");
            K("sheet", ".xls", ".xlsx", ".csv", ".ods");
            K("slide", ".ppt", ".pptx", ".odp", ".key");
            K("exe", ".exe", ".msi", ".dll", ".sys", ".com", ".appx", ".msix", ".apk");
            K("text", ".txt", ".md", ".log", ".ini", ".cfg", ".conf");
            K("font", ".ttf", ".otf", ".woff", ".woff2");
        }
        static Color KindColor(string k)
        {
            switch (k)
            {
                case "image": return Color.FromArgb(46, 160, 98);
                case "video": return Color.FromArgb(132, 84, 214);
                case "audio": return Color.FromArgb(222, 72, 140);
                case "archive": return Color.FromArgb(222, 150, 20);
                case "code": return Color.FromArgb(40, 130, 220);
                case "pdf": return Color.FromArgb(214, 56, 56);
                case "word": return Color.FromArgb(46, 100, 200);
                case "sheet": return Color.FromArgb(30, 140, 80);
                case "slide": return Color.FromArgb(226, 104, 40);
                case "exe": return Color.FromArgb(90, 100, 120);
                case "font": return Color.FromArgb(150, 110, 70);
                default: return Color.FromArgb(130, 136, 146);
            }
        }

        /// <summary>폴더 아이콘</summary>
        public static void Folder(Graphics g, Rectangle r)
        {
            Theme.HQ(g);
            float u = r.Width / 20f, x = r.X, y = r.Y;
            var gold = Color.FromArgb(238, 178, 52); var dark = Color.FromArgb(206, 146, 30);
            using (var b = new SolidBrush(dark)) g.FillPolygon(b, new[] { new PointF(x + 1 * u, y + 3 * u), new PointF(x + 7.5f * u, y + 3 * u), new PointF(x + 9.5f * u, y + 5.5f * u), new PointF(x + 19 * u, y + 5.5f * u), new PointF(x + 19 * u, y + 17 * u), new PointF(x + 1 * u, y + 17 * u) });
            using (var p = Theme.RoundRect(new RectangleF(x + 1 * u, y + 7 * u, 18 * u, 10.5f * u), 1.5f * u)) using (var b = new SolidBrush(gold)) g.FillPath(b, p);
        }

        /// <summary>파일 아이콘: 접힌 모서리 문서 + 종류 색 띠</summary>
        public static void File(Graphics g, Rectangle r, string name)
        {
            Theme.HQ(g);
            var t = T.Cur;
            string ext = Path.GetExtension(name ?? "");
            string kind = Kinds.TryGetValue(ext, out var k) ? k : "other";
            var col = KindColor(kind);
            float u = r.Width / 20f, x = r.X, y = r.Y;
            var page = new[] { new PointF(x + 3.5f * u, y + 1 * u), new PointF(x + 12.5f * u, y + 1 * u), new PointF(x + 17 * u, y + 5.5f * u), new PointF(x + 17 * u, y + 19 * u), new PointF(x + 3.5f * u, y + 19 * u) };
            using (var b = new SolidBrush(t.Dark ? Color.FromArgb(236, 238, 242) : Color.White)) g.FillPolygon(b, page);
            using (var pen = new Pen(t.Dark ? Color.FromArgb(150, 156, 166) : Color.FromArgb(170, 176, 186), Math.Max(1f, 0.9f * u))) g.DrawPolygon(pen, page);
            using (var b = new SolidBrush(Kit.Mix(Color.White, col, 0.35))) g.FillPolygon(b, new[] { new PointF(x + 12.5f * u, y + 1 * u), new PointF(x + 12.5f * u, y + 5.5f * u), new PointF(x + 17 * u, y + 5.5f * u) });
            // 종류 띠 + 무늬
            using (var b = new SolidBrush(col)) g.FillRectangle(b, x + 3.5f * u, y + 11.5f * u, 13.5f * u, 5.5f * u);
            using (var w = new Pen(Color.White, Math.Max(1f, 1.1f * u)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                float cy = y + 14.25f * u;
                switch (kind)
                {
                    case "image": g.DrawLines(w, new[] { new PointF(x + 6 * u, cy + 1.6f * u), new PointF(x + 8.5f * u, cy - 1.2f * u), new PointF(x + 10.5f * u, cy + 0.6f * u), new PointF(x + 12 * u, cy - 0.6f * u), new PointF(x + 14.5f * u, cy + 1.6f * u) }); break;
                    case "video": using (var b = new SolidBrush(Color.White)) g.FillPolygon(b, new[] { new PointF(x + 8.5f * u, cy - 1.8f * u), new PointF(x + 12.5f * u, cy), new PointF(x + 8.5f * u, cy + 1.8f * u) }); break;
                    case "audio": g.DrawLine(w, x + 11.5f * u, cy - 1.8f * u, x + 11.5f * u, cy + 1.2f * u); g.FillEllipse(Brushes.White, x + 9 * u, cy + 0.2f * u, 2.8f * u, 2 * u); break;
                    case "archive": for (int i = 0; i < 3; i++) g.DrawLine(w, x + (9.2f + i * 0) * u, cy - 1.6f * u + i * 1.6f * u, x + 11.2f * u, cy - 1.6f * u + i * 1.6f * u); break;
                    case "code": g.DrawLines(w, new[] { new PointF(x + 8 * u, cy - 1.5f * u), new PointF(x + 6.5f * u, cy), new PointF(x + 8 * u, cy + 1.5f * u) }); g.DrawLines(w, new[] { new PointF(x + 12.5f * u, cy - 1.5f * u), new PointF(x + 14 * u, cy), new PointF(x + 12.5f * u, cy + 1.5f * u) }); break;
                    case "exe": g.DrawRectangle(w, x + 7.5f * u, cy - 1.6f * u, 5.5f * u, 3.2f * u); break;
                    default: g.DrawLine(w, x + 6.5f * u, cy, x + 14 * u, cy); break;
                }
            }
        }

        /// <summary>트리 · 목록용 작은 그림 (ImageList)</summary>
        public static Bitmap FolderBitmap(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp)) Folder(g, new Rectangle(0, 0, size, size));
            return bmp;
        }
        public static Bitmap ArchiveBitmap(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp)) File(g, new Rectangle(0, 0, size, size), "x.zip");
            return bmp;
        }
    }
}
