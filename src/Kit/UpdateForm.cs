// 업데이트 창 (모든 Now 앱 공용 틀, 글은 앱마다 다름): 새 버전 확인 → 이 앱의 달라진 점 → 받기 → 설치 → 다시 열기.
// 브라우저를 열지 않고 앱 안에서 끝낸다. 앱별 안내 한 줄은 AppMeta.UpdateKo / UpdateEn, 작업 중이라 지금 하면 안 될 때는 KitForm.UpdateBlock.
using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit.UI;

namespace NowKit
{
    /// <summary>업데이트 창이 메인 창에 묻는 것 (KitForm 이 아닌 창도 이것만 있으면 됨)</summary>
    public interface IUpdateHost { string UpdateBlock { get; } void QuitForUpdate(); }

    public sealed class UpdateForm : ThemedForm
    {
        readonly ThemedForm _main;
        readonly Label _head, _sub, _note, _status;
        readonly RichTextBox _notes;
        readonly TProgress _bar;
        readonly TButton _go, _later, _skip, _close;
        readonly CancellationTokenSource _cts = new CancellationTokenSource();
        ReleaseInfo _r; bool _working, _demo;

        static UpdateForm _open;
        /// <summary>창 열기 (이미 열려 있으면 앞으로)</summary>
        public static void Open(ThemedForm main)
        {
            if (_open != null && !_open.IsDisposed) { _open.Activate(); return; }
            using (var f = new UpdateForm(main, null)) { _open = f; try { f.ShowDialog(main); } finally { _open = null; } }
        }

        /// <param name="demo">화면 확인용 (--shot --dlg): 네트워크 없이 이 릴리스를 보여 줌</param>
        public UpdateForm(ThemedForm main, ReleaseInfo demo)
        {
            _main = main; _r = demo; _demo = demo != null;
            var t = T.Cur; string app = Kit.Meta.Title;
            Text = I18n.F("{0} 업데이트", app);
            ShowMinMax = false; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(T.Dpi(580), T.Dpi(480)); MinimumSize = new Size(T.Dpi(440), T.Dpi(320));
            try { Icon = Icon.ExtractAssociatedIcon(Kit.ExePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = t.Window, Padding = new Padding(T.Dpi(24), T.Dpi(14), T.Dpi(24), T.Dpi(16)) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var st in new[] { SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize }) root.RowStyles.Add(new RowStyle(st, 100));

            // 머리: 앱 아이콘 · 상태 · 버전
            var top = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, AutoSize = true, Dock = DockStyle.Top, BackColor = t.Window, Margin = new Padding(0, 0, 0, T.Dpi(10)) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var pic = new PictureBox { Size = new Size(T.Dpi(48), T.Dpi(48)), SizeMode = PictureBoxSizeMode.Zoom, BackColor = t.Window, Margin = new Padding(0, T.Dpi(2), T.Dpi(14), 0) };
            pic.Image = BigIcon(T.Dpi(48));
            _head = new Label { AutoSize = true, Font = t.Claude ? t.CardTitle : t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(2)) };
            _sub = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = Padding.Empty };
            var tx = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill, BackColor = t.Window, Margin = Padding.Empty };
            tx.Controls.Add(_head); tx.Controls.Add(_sub);
            top.Controls.Add(pic, 0, 0); top.Controls.Add(tx, 1, 0);

            // 이 앱만의 안내 한 줄
            _note = new Label { AutoSize = true, Dock = DockStyle.Top, ForeColor = t.Text, BackColor = t.Claude ? t.Surface2 : Kit.Mix(t.Window, t.Pal != null ? t.Accent : Kit.Meta.Brand, t.Dark ? 0.20 : 0.10), Padding = new Padding(T.Dpi(12), T.Dpi(9), T.Dpi(12), T.Dpi(9)), Margin = new Padding(0, 0, 0, T.Dpi(12)), Visible = false };
            _notes = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = t.Window, ForeColor = t.Text, Font = t.Font, DetectUrls = false, TabStop = false, Margin = Padding.Empty, AccessibleName = I18n.T("달라진 점") };

            _bar = new TProgress(200) { Dock = DockStyle.Top, Visible = false, Margin = new Padding(0, T.Dpi(12), 0, T.Dpi(2)) };
            _status = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), 0, 0) };
            var prog = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Top, BackColor = t.Window, Margin = Padding.Empty };
            prog.Controls.Add(_bar); prog.Controls.Add(_status);
            prog.Resize += (s, e) => { _bar.Width = prog.ClientSize.Width; };

            _go = new TButton("지금 업데이트", BtnKind.Primary) { Visible = false };
            _later = new TButton("끝낼 때 설치", BtnKind.Normal) { Visible = false };
            _skip = new TButton("이 버전 건너뛰기", BtnKind.Normal) { Visible = false };
            _close = new TButton("닫기", BtnKind.Normal);
            var btns = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Top, BackColor = t.Window, Margin = new Padding(0, T.Dpi(12), 0, 0) };
            if (t.Claude) _later.Kind = _skip.Kind = _close.Kind = BtnKind.Ghost;
            foreach (var b in new[] { _go, _later, _skip, _close }) { b.Margin = new Padding(T.Dpi(6), 0, 0, 0); btns.Controls.Add(b); }

            root.Controls.Add(top, 0, 0); root.Controls.Add(_note, 0, 1); root.Controls.Add(_notes, 0, 2); root.Controls.Add(prog, 0, 3); root.Controls.Add(btns, 0, 4);
            Controls.Add(root);
            root.Layout += (s, e) => { int w = root.ClientSize.Width - root.Padding.Horizontal; _note.MaximumSize = new Size(w, 0); _note.MinimumSize = new Size(w, 0); _status.MaximumSize = new Size(w, 0); _head.MaximumSize = _sub.MaximumSize = new Size(Math.Max(50, w - T.Dpi(64)), 0); };

            _go.Click += async (s, e) => { if (_r == null || _r.Ver == null) await Check(); else await Install(); };
            _later.Click += (s, e) => { Kit.Set("update.install", true); Kit.Set("update.skip", null); if (!_demo) Updater.FetchInBackground(_r); Close(); };
            _skip.Click += (s, e) => { Updater.Skip(_r); Close(); };
            _close.Click += (s, e) => Close();
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
            FormClosing += (s, e) => _cts.Cancel();

            if (_r != null) ShowNew();
            else
            {
                Head(I18n.T("새 버전을 확인하는 중…"), I18n.F("지금 버전 v{0}", Kit.Version));
                Shown += async (s, e) => { if (Updater.Pending != null) { _r = Updater.Pending; ShowNew(); } else await Check(); };
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[] ids, uint n, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        /// <summary>이 앱 아이콘을 선명한 크기로 (기본 함수는 32px 만 줌)</summary>
        static Image BigIcon(int px)
        {
            var h = new IntPtr[1];
            try { if (PrivateExtractIcons(Kit.ExePath, 0, px, px, h, new uint[1], 1, 0) == 0 || h[0] == IntPtr.Zero) return null; using (var ic = Icon.FromHandle(h[0])) return ic.ToBitmap(); }
            catch { return null; }
            finally { if (h[0] != IntPtr.Zero) DestroyIcon(h[0]); }
        }

        void Head(string h, string s) { _head.Text = h; _sub.Text = s; }

        async Task Check()
        {
            _go.Visible = false; _status.Text = "";
            Head(I18n.T("새 버전을 확인하는 중…"), I18n.F("지금 버전 v{0}", Kit.Version));
            var r = await Updater.LatestAsync(Kit.Meta.Repo, Kit.Meta.AssetPrefix ?? Kit.Meta.Name);
            if (IsDisposed) return;
            if (r.Error != null || r.Ver == null)
            {
                Head(I18n.F("{0} 의 새 버전을 확인하지 못했습니다", Kit.Meta.Title), I18n.F("지금 버전 v{0}", Kit.Version));
                _status.Text = I18n.T(r.Error ?? "인터넷 연결을 확인하고 다시 해 보세요.");
                _r = null; _go.Text = I18n.T("다시 확인"); _go.Visible = true; return;
            }
            Kit.Set("update.last", (double)DateTime.UtcNow.Ticks);
            _r = r;
            if (r.Ver > Updater.Current) { ShowNew(); return; }
            Head(I18n.F("{0} 최신 버전을 쓰고 있습니다", Kit.Meta.Title), I18n.F("지금 버전 v{0}", Kit.Version));
            Notes(r.Ver == Updater.Current ? r.Notes : "");
        }

        void ShowNew()
        {
            Head(I18n.F("{0} {1} 버전이 나왔습니다", Kit.Meta.Title, _r.VerText), I18n.F("지금 버전 v{0} → 새 버전 v{1}", Kit.Version, _r.VerText) + (Size_() > 0 ? "  ·  " + Mb(Size_()) : ""));
            string note = I18n.En ? Kit.Meta.UpdateEn : Kit.Meta.UpdateKo;
            _note.Text = note ?? ""; _note.Visible = !string.IsNullOrEmpty(note);
            Notes(_r.Notes);
            _go.Text = I18n.T("지금 업데이트"); _close.Text = I18n.T("나중에");
            bool has = (Updater.UseZip ? _r.PortableUrl : _r.SetupUrl) != null || _demo;
            _go.Visible = _later.Visible = _skip.Visible = has;
            if (!has) _status.Text = I18n.T("이 릴리스에 설치 파일이 없습니다");
            Block();
        }

        long Size_() => _r == null ? 0 : Updater.UseZip ? _r.PortableSize : _r.SetupSize;
        static string Mb(long b) => b >= 1 << 20 ? (b / 1048576.0).ToString("0.0") + " MB" : Math.Max(1, b / 1024) + " KB";

        /// <summary>복사 · 전송처럼 끊으면 안 되는 일을 하는 중이면 이유를 보여 주고 시작하지 않음</summary>
        bool Block()
        {
            string why = _demo ? null : (_main as IUpdateHost)?.UpdateBlock;
            _status.ForeColor = why != null ? T.Cur.Accent : T.Cur.SubText;
            if (why != null) _status.Text = I18n.T(why);
            return why != null;
        }

        async Task Install()
        {
            if (_working || _demo || Block()) return;
            _working = true; _go.Enabled = _later.Enabled = _skip.Enabled = false; _close.Text = I18n.T("취소");
            _bar.Value = 0; _bar.Visible = true; _status.Text = I18n.F("{0} {1} 받는 중…", Kit.Meta.Title, _r.VerText);
            try
            {
                long size = Size_();
                await Updater.FetchAsync(_r, new Progress<double>(p =>
                {
                    if (IsDisposed || !_working) return;
                    _bar.Value = p; _status.Text = I18n.F("{0} {1} 받는 중… {2}%", Kit.Meta.Title, _r.VerText, (int)(p * 100)) + (size > 0 ? "  (" + Mb((long)(size * p)) + " / " + Mb(size) + ")" : "");
                }), _cts.Token);
                if (IsDisposed) return;
                if (Block()) { Reset(false); return; }   // 받는 사이에 새 작업이 시작됐으면
                _bar.Value = 1; _close.Enabled = false;
                _status.Text = I18n.F(Updater.Relaunch ? "{0} 새 버전을 설치하는 중… 끝나면 다시 열립니다." : "{0} 새 버전을 설치합니다. 앱은 끝나고 다시 열리지 않습니다.", Kit.Meta.Title);
                string err = await Updater.InstallAsync(() => (_main as IUpdateHost)?.QuitForUpdate());
                if (err == null || IsDisposed) return;
                _status.Text = I18n.T(err); Reset(true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (IsDisposed) return; Kit.Log("업데이트 실패: " + ex.Message); _status.Text = I18n.F("받지 못했습니다: {0}", ex.GetBaseException().Message); Reset(true); }
        }

        void Reset(bool retry)
        {
            _working = false; _bar.Visible = false; _go.Enabled = _later.Enabled = _skip.Enabled = _close.Enabled = true;
            _close.Text = I18n.T("나중에"); _go.Text = I18n.T(retry ? "다시 시도" : "지금 업데이트");
        }

        /// <summary>릴리스 글에서 지금 언어 부분만 (한국어 --- 영어 로 나뉘어 있음)</summary>
        public static string PickLang(string md, bool en)
        {
            md = (md ?? "").Replace("\r", "");
            var parts = Regex.Split(md, @"\n\s*(?:---+|\*\*\*+)\s*\n").Where(p => p.Trim().Length > 0).ToArray();
            if (parts.Length < 2) return md;
            Func<string, bool> ko = p => { int h = p.Count(c => c >= 0xAC00 && c <= 0xD7A3), l = p.Count(c => c < 128 && char.IsLetter(c)); return h * 2 > l; };
            var pick = parts.Where(p => ko(p) != en).ToArray();
            return pick.Length > 0 ? string.Join("\n\n", pick) : md;
        }

        void Notes(string md)
        {
            var t = T.Cur; _notes.Clear();
            md = PickLang(md, I18n.En);
            using (var h = new Font(t.Font.FontFamily, t.Font.Size + 2f, FontStyle.Bold))
                foreach (var raw in md.Split('\n'))
                {
                    string line = raw.TrimEnd(), body = line.TrimStart(); int sp = line.Length - body.Length;
                    bool head = body.StartsWith("#"); if (head) body = body.TrimStart('#', ' ');
                    string lead = "";
                    if (body.StartsWith("- ") || body.StartsWith("* ")) { body = body.Substring(2); lead = new string(' ', sp) + "•  "; }
                    body = Regex.Replace(body, @"!\[[^\]]*\]\([^)]*\)", ""); body = Regex.Replace(body, @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("`", "");
                    if (body.Length == 0 && _notes.TextLength == 0) continue;
                    Put(lead, t.Font, t.Accent);
                    var seg = body.Split(new[] { "**" }, StringSplitOptions.None);
                    for (int i = 0; i < seg.Length; i++) Put(seg[i], head ? h : i % 2 == 1 ? t.Bold : t.Font, t.Text);
                    Put("\n", t.Font, t.Text);
                }
            _notes.SelectionStart = 0; _notes.ScrollToCaret();
        }
        void Put(string s, Font f, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            _notes.SelectionStart = _notes.TextLength; _notes.SelectionLength = 0; _notes.SelectionFont = f; _notes.SelectionColor = c; _notes.AppendText(s);
        }
    }
}
