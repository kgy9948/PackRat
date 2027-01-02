using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    /// <summary>끌어다 놓는 곳</summary>
    sealed class DropZone : Control
    {
        bool _over;
        public string Title = "", Hint = "";
        public event Action<string[]> Dropped;
        public DropZone(int w, int h)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; Size = new Size(w, h); AllowDrop = true; Cursor = Cursors.Hand;
        }
        protected override void OnDragEnter(DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.Copy; _over = true; Invalidate(); } base.OnDragEnter(e); }
        protected override void OnDragLeave(EventArgs e) { _over = false; Invalidate(); base.OnDragLeave(e); }
        protected override void OnDragDrop(DragEventArgs e) { _over = false; Invalidate(); if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) BeginInvoke(new Action(() => Dropped?.Invoke(f))); base.OnDragDrop(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g);
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            using (var p = Theme.RoundRect(r, T.Dpi(14)))
            {
                using (var b = new SolidBrush(_over ? Color.FromArgb(t.Dark ? 50 : 30, t.Accent) : t.Surface)) g.FillPath(b, p);
                using (var pen = new Pen(_over ? t.Accent : t.Border, T.Dpi(2)) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, p);
            }
            // 상자 + 화살표 그림
            int cx = Width / 2, top = Height / 2 - T.Dpi(58), s = T.Dpi(40);
            using (var pen = new Pen(_over ? t.Accent : t.SubText, T.Dpi(24) / 10f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawRectangle(pen, cx - s / 2, top + s / 3, s, s * 2 / 3);
                g.DrawLine(pen, cx - s / 2, top + s / 3, cx, top + s / 3 + s / 5); g.DrawLine(pen, cx, top + s / 3 + s / 5, cx + s / 2, top + s / 3);
                g.DrawLine(pen, cx, top - s / 6, cx, top + s / 2); g.DrawLine(pen, cx - s / 6, top + s / 3, cx, top + s / 2); g.DrawLine(pen, cx + s / 6, top + s / 3, cx, top + s / 2);
            }
            var tr = new Rectangle(0, top + s + T.Dpi(18), Width, Math.Max(T.Dpi(30), t.Header.Height + T.Dpi(2)));
            TextRenderer.DrawText(g, I18n.T(Title), t.Header, tr, t.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, I18n.T(Hint), t.Font, new Rectangle(T.Dpi(20), tr.Bottom + T.Dpi(4), Width - T.Dpi(40), T.Dpi(44)), t.SubText, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        }
    }

    public sealed class MainForm : KitForm
    {
        static Arc _arc;
        static string _pendingOpen;
        static readonly List<(string text, string path)> _recent = new List<(string, string)>();

        public MainForm(string open) : base(1060, 720)
        {
            if (open != null) _pendingOpen = open;
            AddFillPage("browse", "압축 파일", "\uF012", BuildBrowse);
            AddPage("home", "압축 · 풀기", "\uE7B8", BuildHome);
            AddFillPage("check", "검사", "\uE73E", () => new CheckPage(this, p => Gather(new[] { p }), OpenArchive));
            ExtraSettings = BuildMore;
            AddSettingsPage();
            AllowDrop = true;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] f) BeginInvoke(new Action(() => HandleDrop(f))); };
            Shown += (s, e) =>
            {
                bool first = _pendingOpen == null && Testing == null && !SetupWizard.Done && !DevShot.On;   // 파일을 열려고 켠 때는 다음에 (그 파일부터)
                if (_pendingOpen != null) { var p = _pendingOpen; _pendingOpen = null; OpenArchive(p); } if (Testing != null) { first = false; TestThese(Testing); Testing = null; }
                SyncWatch(); _ready = true; BeginInvoke(new Action(() => AskEdits(false)));   // 지난번에 열어 고친 채 남은 파일도
                if (first) BeginInvoke(new Action(RunSetup));
            };
            Activated += (s, e) => { if (_ready) BeginInvoke(new Action(() => AskEdits(false))); };
            FormClosed += (s, e) => { _fsw?.Dispose(); _fsw = null; _wt?.Dispose(); _wt = null; };
        }

        bool _ready; internal List<string> Testing;   // 켜자마자 검사할 것 (탐색기 메뉴)
        internal void TestThese(IList<string> files) { CheckJob.Start(files, Kit.GetBool("check.nested", false), Kit.GetBool("check.gentle", false)); ShowPage("check"); }
        protected override void OnFormClosing(FormClosingEventArgs e)   // 업데이트를 설치하기 전에 먼저 물음
        {
            if (!e.Cancel && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing && _ready && !Rebuilding && !AskEdits(true)) e.Cancel = true;
            base.OnFormClosing(e);
        }
        /// <summary>안에서 연 파일을 고쳤으면 다시 넣을지 물음. 반환: 창을 닫아도 되는지</summary>
        bool AskEdits(bool closing)
        {
            if (IsDisposed || DevShot.On || !closing && (Ops.Busy > 0 || Application.OpenForms.Count > 1)) return true;
            string mine = null; bool ok = Edits.Ask(this, closing, z => mine = z); if (mine != null && !closing && _arc != null && string.Equals(_arc.Path, mine, StringComparison.OrdinalIgnoreCase)) Reopen(); return ok;
        }

        // ── 실험실: Ctrl+V 로 바로 압축 ──
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.V) && Labs.On("paste") && !(Focused() is TextBoxBase))
            {
                try
                {
                    if (Clipboard.ContainsFileDropList())
                    {
                        var fs = Clipboard.GetFileDropList().Cast<string>().Where(x => File.Exists(x) || Directory.Exists(x)).ToArray();
                        if (fs.Length > 0) { BeginInvoke(new Action(() => HandleDrop(fs))); return true; }
                    }
                }
                catch (Exception ex) { Kit.Log("붙여넣기 실패: " + ex.Message); }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        Control Focused() { Control c = this; while (c is ContainerControl cc && cc.ActiveControl != null) c = cc.ActiveControl; return c; }

        // ── 실험실: 받은 압축 파일 자동으로 풀기 ──
        static FileSystemWatcher _fsw;
        static Timer _wt;
        static readonly Dictionary<string, (long size, int stable)> _pend = new Dictionary<string, (long, int)>(StringComparer.OrdinalIgnoreCase);
        bool _watching;

        void SyncWatch()
        {
            bool on = Labs.On("watch");
            string dir = Labs.WatchDir;
            if (_fsw != null && (!on || !string.Equals(_fsw.Path, dir, StringComparison.OrdinalIgnoreCase))) { _fsw.Dispose(); _fsw = null; }
            if (!on) { lock (_pend) _pend.Clear(); return; }
            if (_fsw == null && Directory.Exists(dir))
            {
                try
                {
                    _fsw = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
                    FileSystemEventHandler h = (s, e) => Queue(e.FullPath);
                    _fsw.Created += h; _fsw.Changed += h; _fsw.Renamed += (s, e) => Queue(e.FullPath);
                    _fsw.EnableRaisingEvents = true;
                }
                catch (Exception ex) { Kit.Log("폴더 감시 실패: " + ex.Message); _fsw = null; }
            }
            if (_wt == null) { _wt = new Timer { Interval = 1500 }; _wt.Tick += (s, e) => WatchTick(); _wt.Start(); }
        }

        static void Queue(string p)
        {
            string n = Path.GetFileName(p);
            if (n.StartsWith(".zipnow", StringComparison.OrdinalIgnoreCase) || !Labs.ArchiveName(n)) return;
            lock (Ops.Made) if (Ops.Made.Contains(p)) return;
            lock (_pend) if (!_pend.ContainsKey(p)) _pend[p] = (-1, 0);
        }

        void WatchTick()
        {
            if (_watching || Ops.Busy > 0 || !Labs.On("watch") || Application.OpenForms.Count > 1) return;
            string ready = null;
            lock (_pend)
            {
                foreach (var k in _pend.Keys.ToList())
                {
                    long size;
                    try { var fi = new FileInfo(k); if (!fi.Exists) { _pend.Remove(k); continue; } size = fi.Length; if (fi.LastWriteTime < DateTime.Now.AddMinutes(-10)) { _pend.Remove(k); continue; } } catch { _pend.Remove(k); continue; }
                    var (old, st) = _pend[k];
                    st = size > 0 && size == old ? st + 1 : 0;
                    _pend[k] = (size, st);
                    if (ready == null && st >= 1 && Unlocked(k)) ready = k;
                }
                if (ready != null) _pend.Remove(ready);
            }
            if (ready == null) return;
            lock (Ops.Made) if (Ops.Made.Contains(ready)) return;
            _watching = true;
            try
            {
                var r = Ops.ExtractUi(this, ready, null, null, null, false);
                if (r != null && r.Errors.Count == 0)
                {
                    string msg = I18n.F("🧪 받은 {0} 을(를) 자동으로 풀었습니다 — {1}", Path.GetFileName(ready), Ops.Summary(r));
                    _recent.Add((msg, r.Output));
                    Banner(msg, ("열기", () => Shell.Show(r.Output), true), ("닫기", () => Banner(null), false));
                }
            }
            finally { _watching = false; }
        }

        static bool Unlocked(string p) { try { using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.None)) return true; } catch { return false; } }

        internal static string Fmt { get => Kit.Get("format", ".zip"); set => Kit.Set("format", value); }
        internal static int Lv { get => (int)Kit.GetNum("level", 5); set => Kit.Set("level", value); }

        // ── 압축 · 풀기 ──
        void BuildHome(FlowLayoutPanel f)
        {
            var t = T.Cur;
            Header(f, "압축 · 풀기", "파일이나 폴더를 놓으면 압축하고, 압축 파일을 놓으면 풉니다. 모든 코어를 써서 빠르게.");
            var dz = new DropZone(T.Dpi(720), T.Dpi(250)) { Title = "여기에 끌어다 놓으세요", Hint = "파일 · 폴더 → 아래 설정대로 압축   ·   압축 파일 → 똑똑하게 풀기" };
            dz.Dropped += HandleDrop;
            dz.Click += (s, e) => PickFiles();
            dz.Margin = new Padding(0, 0, 0, T.Dpi(12));
            f.Controls.Add(dz);
            // 창이 좁으면 놓는 곳도 좁아짐 (오른쪽이 잘리지 않게)
            void Fit() { if (!dz.IsDisposed && f.ClientSize.Width > 0) dz.Width = Math.Max(T.Dpi(260), Math.Min(T.Dpi(720), f.ClientSize.Width - f.Padding.Horizontal - dz.Margin.Horizontal - T.Dpi(24))); }
            f.SizeChanged += (s, e) => Fit(); dz.HandleCreated += (s, e) => Fit(); Fit();
            var b1 = new TButton("파일 고르기…", BtnKind.Normal, ""); b1.Click += (s, e) => PickFiles();
            var b2 = new TButton("폴더 고르기…", BtnKind.Normal, ""); b2.Click += (s, e) => PickFolder();
            var b3 = new TButton("압축 파일 열기…", BtnKind.Primary, ""); b3.Click += (s, e) => PickArchive();
            var b4 = new TButton("압축 파일 검사…", BtnKind.Normal, ""); b4.Click += (s, e) => ShowPage("check");
            var row = Actions(b3, b1, b2, b4); row.Margin = new Padding(0, 0, 0, T.Dpi(12));
            f.Controls.Add(row);

            var c = new TCard("압축 설정", "끌어다 놓거나 탐색기 메뉴로 압축할 때 씁니다");
            var fmts = Tar.Formats();
            var fc = new TCombo(T.Dpi(200), fmts.Select(x => x.name).ToArray());
            fc.SelectedIndex = Math.Max(0, fmts.FindIndex(x => x.ext == Fmt));
            var names = Presets.Three.Concat(new[] { Preset.Own }).ToArray(); var lv = new TSegment(names.Select(Presets.Name).ToArray()) { SelectedIndex = (int)Presets.Saved };
            var pw = new TInput(T.Dpi(200)); pw.Box.UseSystemPasswordChar = true; pw.Box.ImeMode = ImeMode.Disable;
            var note = Sub("");
            // 쓸 수 없는 글자는 치거나 붙여 넣어도 들어가지 않음
            pw.Box.TextChanged += (s, e) =>
            {
                if (Archive.PasswordOk(pw.Box.Text)) return;
                int at = pw.Box.SelectionStart, before = pw.Box.Text.Take(at).Count(ch => !Archive.PasswordChar(ch));
                pw.Box.Text = new string(pw.Box.Text.Where(Archive.PasswordChar).ToArray()); pw.Box.SelectionStart = Math.Max(0, at - before);
                note.Text = I18n.T(Archive.PasswordRule); System.Media.SystemSounds.Beep.Play();
            };
            void Note()
            {
                string e = fmts[Math.Max(0, fc.SelectedIndex)].ext;
                note.Text = I18n.T(e == ".zip" ? "ZIP: 어디서나 열림. 파일마다 다른 코어에서 동시에 압축합니다. 암호를 넣으면 AES-256 (Windows 탐색기로는 못 엶)." :
                    e == ".7z" ? "7z: 압축률이 가장 좋지만 느립니다. 암호는 지원하지 않습니다 (ZIP 으로 만듦)." :
                    e == ".tar.zst" ? "tar.zst: 빠르고 압축률도 좋음. 여러 코어 사용." : e == ".tar.xz" ? "tar.xz: 압축률이 좋고 여러 코어 사용." :
                    "tar 계열: 리눅스 · macOS 와 주고받을 때.");
            }
            Label say = Sub(""); Panel det = null; void Note2() { Note(); say.Text = Presets.Say(Presets.Saved); (det?.Tag as Action)?.Invoke(); }
            det = PackUi.Details(() => Fmt, () => Presets.Saved, () => Lv, v => { Lv = v; Presets.Saved = Preset.Own; if (lv.SelectedIndex != 3) lv.SelectedIndex = 3; else Note2(); });
            fc.SelectedIndexChanged += (s, e) => { Fmt = fmts[fc.SelectedIndex].ext; Note2(); };
            lv.SelectedIndexChanged += (s, e) => { Presets.Saved = names[Math.Max(0, lv.SelectedIndex)]; Note2(); };
            var more = new TCheck("자세히") { Checked = Presets.Saved == Preset.Own }; det.Visible = more.Checked; more.CheckedChanged += (s, e) => { det.Visible = more.Checked; c.PerformLayout(); }; lv.SelectedIndexChanged += (s, e) => { if (Presets.Saved == Preset.Own) more.Checked = true; }; var askB = new TCheck("압축하기 전에 크기와 시간을 보고 고르기") { Checked = PackUi.Ask }; askB.CheckedChanged += (s, e) => PackUi.Ask = askB.Checked;
            Note2();
            var each = new TSegment(new[] { I18n.T("하나로 묶기"), I18n.T("각각 따로") }) { SelectedIndex = Ops.Each ? 1 : 0 };
            each.SelectedIndexChanged += (s, e) => Kit.Set("compress.each", each.SelectedIndex == 1 ? (object)true : null);
            Row(c, "형식", fc); Row(c, "세기", lv); Full(c, say); Full(c, more); Full(c, det); Full(c, askB); Row(c, "여러 개를 놓으면", each); Row(c, "암호 (선택)", pw);
            Full(c, note);
            _pw = pw;
            f.Controls.Add(c);

            var mc = new TCard("더 할 수 있는 것");
            void More(string name, string say, Action act) { var b = new TButton(name, BtnKind.Normal, ""); b.Click += (s, e) => act(); Full(mc, L.Row(b, L.Text(I18n.T(say), true, 520))); }
            More("압축 파일 검사…", "깨지거나 잘린 파일, 빠진 조각을 찾습니다. 여러 개도 폴더째도", () => ShowPage("check"));
            More("성능 테스트…", "이 PC 가 형식마다 얼마나 빨리, 작게 압축하는지 잽니다", () => PackUi.Bench_(this));
            More("미리 재 보기…", "압축하기 전에 형식마다 크기와 시간을 어림합니다", () => { var m = new ContextMenuStrip { Renderer = new TMenuRenderer() }; m.Items.Add(I18n.T("파일…"), null, (o, a) => GuessFirst(false)); m.Items.Add(I18n.T("폴더…"), null, (o, a) => GuessFirst(true)); m.Show(Cursor.Position); });
            More("비교…", "압축 파일이나 폴더 둘에서 다르거나 빠진 파일을 찾습니다", () => Tools.CompareUi(this, null));
            More("나눠 두기…", "조각으로 나눠 여러 곳에 두고, 몇 개를 잃어도 되살립니다", () => Tools.Split(this, null));
            More("조각 모으기…", "나눠 둔 조각(.stash)으로 원본을 되살립니다", () => Gather(null));
            f.Controls.Add(mc);

            if (_recent.Count > 0)
            {
                var rc = new TCard("최근 작업");
                foreach (var (text, path) in _recent.AsEnumerable().Reverse().Take(6))
                {
                    var open = new TButton("열기", BtnKind.Normal, ""); var p = path;
                    open.Click += (s, e) => { if (File.Exists(p)) Shell.Reveal(p); else Shell.Show(p); };
                    Full(rc, L.Row(open, L.Text(text, false, 620)));
                }
                f.Controls.Add(rc);
            }
        }
        TInput _pw;
        Action _rename;
        void GuessFirst(bool folder)
        {
            string[] fs = null; if (folder) { using (var d = new FolderBrowserDialog { Description = I18n.T("재 볼 폴더") }) if (d.ShowDialog(this) == DialogResult.OK) fs = new[] { d.SelectedPath }; } else using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("재 볼 파일") }) if (d.ShowDialog(this) == DialogResult.OK) fs = d.FileNames;
            if (fs == null) return; var ext = Tools.GuessUi(this, fs, Presets.Of(Presets.Saved, Fmt, Lv)); if (ext != null) Compress(fs, ext, false);
        }
        void Gather(IList<string> files)
        {
            var r = Tools.Gather(this, files); if (r == null) return; _recent.Add((I18n.F("{0} 되살림", Path.GetFileName(r)), r)); if (Page == "home") RefreshPage();
            if (Labs.ArchiveName(r)) Banner(I18n.F("{0} 되살림 — 원본과 똑같은지 확인했습니다", Path.GetFileName(r)), ("열기", () => OpenArchive(r), true), ("폴더에서 보기", () => Shell.Reveal(r), false), ("닫기", () => Banner(null), false)); else Banner(I18n.F("{0} 되살림 — 원본과 똑같은지 확인했습니다", Path.GetFileName(r)), ("폴더에서 보기", () => Shell.Reveal(r), true), ("닫기", () => Banner(null), false));
        }
        static bool Pieces(string[] fs) => fs.Length > 0 && fs.All(f => f.EndsWith(Stash.Ext, StringComparison.OrdinalIgnoreCase) && File.Exists(f));
        void EditNote() { if (_arc != null && Tools.NoteUi(this, _arc.Path, Editable)) { Reopen(); Banner("메모를 적었습니다", ("닫기", () => Banner(null), false)); } }

        void PickFiles() { using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("압축할 파일") }) if (d.ShowDialog(this) == DialogResult.OK) Compress(d.FileNames); }
        void PickFolder() { using (var d = new FolderBrowserDialog { Description = I18n.T("압축할 폴더") }) if (d.ShowDialog(this) == DialogResult.OK) Compress(new[] { d.SelectedPath }); }
        void PickArchive()
        {
            using (var d = new OpenFileDialog { Title = I18n.T("압축 파일 열기"), Filter = I18n.T("압축 파일") + "|" + string.Join(";", Archive.OpenExts.Select(e => "*" + e)) + "|" + I18n.T("모든 파일") + "|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) OpenArchive(d.FileName);
        }

        void HandleDrop(string[] files)
        {
            if (Pieces(files)) { Gather(files); return; }
            if (files.All(f => File.Exists(f) && Labs.ArchiveName(f))) { foreach (var p in files) Extract(p); return; }
            Compress(files);
        }

        void Compress(IList<string> files, string ext = null, bool? ask = null)
        {
            var rs = Ops.CompressUi(this, files, ext ?? Fmt, Presets.Saved, Lv, _pw != null && !_pw.IsDisposed ? _pw.Box.Text : null, null, ask ?? PackUi.Ask);
            if (rs == null) return;
            string msg = null;
            foreach (var r in rs.Where(x => File.Exists(x.Output)))
            {
                long size = new FileInfo(r.Output).Length;
                msg = I18n.F("{0} 만듦 — {1} → {2} · {3}초", Path.GetFileName(r.Output), Kit.Size(r.Bytes), Kit.Size(size), r.Time.TotalSeconds.ToString("0.0")) + (r.Verified == true ? "  ·  " + I18n.T("검사 통과") : "") + (string.IsNullOrEmpty(r.Why) ? "" : "  ·  " + Presets.Name(Preset.Auto) + ": " + r.Why);
                _recent.Add((msg, r.Output));
            }
            if (msg == null) return;
            if (rs.Count > 1) msg = I18n.F("압축 파일 {0}개를 만들었습니다 — 각각 따로", rs.Count);
            var last = rs.Last().Output;
            Banner(msg, ("폴더에서 보기", () => Shell.Reveal(last), true), ("닫기", () => Banner(null), false));
            if (Page == "home") RefreshPage();
        }

        void Extract(string path)
        {
            var r = Ops.ExtractUi(this, path, null, null, null, false);
            if (r == null || r.Files == 0) return;
            string msg = I18n.F("{0} 풀었음 — {1}", Path.GetFileName(path), Ops.Summary(r));
            _recent.Add((msg, r.Output));
            Banner(msg, ("열기", () => Shell.Show(r.Output), true), ("닫기", () => Banner(null), false));
            if (Page == "home") RefreshPage();
        }

        void OpenArchive(string path)
        {
            if (Pieces(new[] { path })) { Gather(new[] { path }); return; }
            var a = Ops.OpenUi(this, path);
            if (a == null) return;
            _arc = a;
            ShowPage("browse"); Warn();
        }

        /// <summary>풀기 전에 조심할 것이 있으면 위에 한 줄로</summary>
        void Warn() { var f = _arc?.Finds; string s = f == null ? null : Look.Short(f); if (s != null) Banner(s, ("자세히", () => Dialogs.Info(this, Look.Text(f) + "\n\n" + I18n.T("이름과 목록만 본 것입니다. 바이러스 검사는 아닙니다."), I18n.T("조심할 것")), true), ("닫기", () => Banner(null), false)); else Banner(null); }

        // ── 압축 파일 (도구 모음 · 폴더 트리 · 파일 목록) ──
        static string _dir = "";   // 압축 파일 안에서 지금 보는 폴더 ("" = 맨 위)
        sealed class DirTag { public string Path; public long Size; public int Files; }
        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] internal static extern int SetWindowTheme(IntPtr h, string app, string id);

        static string Parent(string n) { n = n.TrimEnd('/'); int i = n.LastIndexOf('/'); return i < 0 ? "" : n.Substring(0, i); }
        static string Leaf(string n) { n = n.TrimEnd('/'); int i = n.LastIndexOf('/'); return i < 0 ? n : n.Substring(i + 1); }

        Control BuildBrowse()
        {
            var t = T.Cur;
            var p = new Panel { BackColor = t.Window, AllowDrop = true };
            bool has = _arc != null;
            if (!has) _dir = "";

            // ── 도구 모음 ──
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = t.Surface, Padding = new Padding(T.Dpi(12), T.Dpi(6), T.Dpi(12), T.Dpi(6)) };
            IconTool B(string icon, string text) { var b = new IconTool(icon, text); bar.Controls.Add(b); return b; }
            void Sep() => bar.Controls.Add(new Panel { Width = 1, Height = T.Dpi(46), BackColor = t.Border, Margin = new Padding(T.Dpi(6), T.Dpi(10), T.Dpi(8), 0) });
            var newB = B("new", "새로 압축"); var openB = B("open", "열기");
            Sep();
            var allB = B("extract", "풀기"); var selB = B("extractsel", "골라 풀기");
            Sep();
            var addB = B("add", "넣기"); var delB = B("delete", "지우기"); var testB = B("test", "검사"); var convB = B("convert", "변환");
            Sep();
            var infoB = B("info", "정보"); var toolB = B("tools", "도구");   // 설정은 왼쪽 메뉴에
            var line = new Panel { Dock = DockStyle.Top, Height = Math.Max(1, T.Dpi(1)), BackColor = t.Border };

            // ── 경로 줄 ──
            var pathRow = new Panel { Dock = DockStyle.Top, Height = T.Dpi(50), BackColor = t.Window, Padding = new Padding(T.Dpi(14), T.Dpi(9), T.Dpi(14), T.Dpi(7)) };
            var upB = new TButton("↑", BtnKind.Normal, "") { AutoWidth = false, Width = T.Dpi(36), Dock = DockStyle.Left };
            var crumb = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = t.Text, Font = t.Bold, BackColor = t.Window, Padding = new Padding(T.Dpi(8), 0, 0, 0) };
            var search = new TInput(T.Dpi(220)) { Dock = DockStyle.Right };
            pathRow.Controls.Add(crumb); pathRow.Controls.Add(upB); pathRow.Controls.Add(search);
            try { SendMessage(search.Box.Handle, 0x1501, (IntPtr)1, I18n.T("이름으로 찾기")); } catch { }

            var status = new Label { Dock = DockStyle.Bottom, Height = T.Fh(30), ForeColor = t.SubText, BackColor = t.Window, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new Padding(T.Dpi(14), 0, 0, 0) };

            // 도구 단추 동작
            newB.Click += (s, e) =>
            {
                var m = new ContextMenuStrip { Renderer = new TMenuRenderer() };
                m.Items.Add(I18n.T("파일 압축…"), null, (o, a) => PickFiles());
                m.Items.Add(I18n.T("폴더 압축…"), null, (o, a) => PickFolder());
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(I18n.T("압축 설정…"), null, (o, a) => ShowPage("home"));
                I18n.HookStrip(m);
                m.Show(newB, new Point(0, newB.Height));
            };
            openB.Click += (s, e) => PickArchive();
            toolB.Click += (s, e) =>
            {
                var m = new ContextMenuStrip { Renderer = new TMenuRenderer() }; void I(string text, Action act, bool on = true) => m.Items.Add(new ToolStripMenuItem(I18n.T(text), null, (o, a) => act()) { Enabled = on });
                if (_arc != null) { I("위치 보기", () => Shell.Reveal(_arc.Path)); I("이름 바꾸기…  (F2)", () => _rename?.Invoke(), Editable); I("메모…", EditNote, _arc.Kind == ArcKind.Zip); I("이 압축 파일과 비교…", () => Tools.CompareUi(this, _arc)); I("이 압축 파일 나눠 두기…", () => Tools.Split(this, _arc.Path)); m.Items.Add(new ToolStripSeparator()); }
                else { I("비교…", () => Tools.CompareUi(this, null)); I("파일 나눠 두기…", () => Tools.Split(this, null)); }
                m.Items.Add(new ToolStripSeparator()); I("여러 압축 파일 검사…", () => ShowPage("check")); I("성능 테스트…", () => PackUi.Bench_(this)); m.Items.Add(new ToolStripSeparator()); I("조각 모으기…", () => Gather(null)); I("미리 재 보기: 파일…", () => GuessFirst(false)); I("미리 재 보기: 폴더…", () => GuessFirst(true)); m.Show(toolB, new Point(0, toolB.Height));
            };
            foreach (var b in new Control[] { allB, selB, testB, convB, infoB, upB, search }) b.Enabled = has;
            addB.Enabled = delB.Enabled = Editable;

            p.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            p.DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] fs && fs.Length > 0) BeginInvoke(new Action(() => DropOnBrowse(fs))); };

            if (!has)
            {
                // 빈 화면: 끌어다 놓는 곳
                var host = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(24)) };
                var dz = new DropZone(T.Dpi(640), T.Dpi(260)) { Title = "압축 파일을 열거나 여기에 끌어다 놓으세요", Hint = "압축 파일 → 안을 보고 골라서 풀기   ·   파일 · 폴더 → 새로 압축" };
                dz.Dropped += fs => DropOnBrowse(fs);
                dz.Click += (s, e) => PickArchive();
                host.Controls.Add(dz);
                host.Resize += (s, e) => dz.Location = new Point(Math.Max(0, (host.ClientSize.Width - dz.Width) / 2), Math.Max(T.Dpi(10), (host.ClientSize.Height - dz.Height) / 2 - T.Dpi(20)));
                crumb.Text = I18n.T("열린 압축 파일이 없습니다");
                status.Text = "";
                p.Controls.Add(host); p.Controls.Add(status); p.Controls.Add(pathRow); p.Controls.Add(line); p.Controls.Add(bar);
                return p;
            }

            // ── 폴더 트리 · 파일 목록 ──
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = T.Dpi(6), BackColor = t.Window };
            var body = new Panel { Dock = DockStyle.Fill, BackColor = t.Window, Padding = new Padding(T.Dpi(14), 0, T.Dpi(14), 0) }; body.Controls.Add(split);
            split.Panel1.BackColor = split.Panel2.BackColor = t.Window;
            int isz = T.Dpi(18);
            var il = new ImageList { ImageSize = new Size(isz, isz), ColorDepth = ColorDepth.Depth32Bit };
            il.Images.Add("arc", Glyph.ArchiveBitmap(isz)); il.Images.Add("dir", Glyph.FolderBitmap(isz));
            var tree = new TreeView { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = t.Surface, ForeColor = t.Text, Font = t.Font, HideSelection = false, ShowLines = false, FullRowSelect = true, ItemHeight = T.Dpi(26), ImageList = il, Indent = T.Dpi(16) };
            tree.HandleCreated += (s, e) => { try { SetWindowTheme(tree.Handle, t.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } };
            var tframe = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) };
            tframe.Controls.Add(tree); split.Panel1.Controls.Add(tframe);

            var list = new TList { Sortable = true, AllowDrop = true };
            list.Col("이름", 226).Col("크기", 84, 1).Col("압축 크기", 84, 1).Col("비율", 60, 1).Col("수정한 날짜", 130);
            list.SetRowHeight(28);
            list.IconPainter = (g, r, row) => { if (row.Tag is DirTag) Glyph.Folder(g, r); else if (row.Tag is ZEntry z) Glyph.File(g, r, z.Name); };
            var frame = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) };
            list.Dock = DockStyle.Fill; frame.Controls.Add(list); split.Panel2.Controls.Add(frame);
            split.HandleCreated += (s, e) => BeginInvoke(new Action(() => { try { split.Panel1MinSize = T.Dpi(120); split.SplitterDistance = T.Dpi(230); } catch { } }));
            list.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            list.DragDrop += (s, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] fs && fs.Length > 0) BeginInvoke(new Action(() => DropOnBrowse(fs))); };

            p.Controls.Add(body); p.Controls.Add(status); p.Controls.Add(pathRow); p.Controls.Add(line); p.Controls.Add(bar);

            // 폴더 모으기 (항목 이름의 앞부분 + 폴더 항목)
            var dirs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase); var sums = new Dictionary<string, (long us, long cs, int n)>(StringComparer.OrdinalIgnoreCase);   // 폴더마다 합계를 한 번만 셈 (수만 개짜리도 바로 열리게)
            foreach (var en in _arc.Entries)
            {
                if (Look.Endless(en.Name)) continue; string d = en.IsDir ? en.Name.TrimEnd('/') : Parent(en.Name);
                for (string x = d; x.Length > 0 && dirs.Add(x); x = Parent(x)) { }
                if (!en.IsDir) for (string x = d; x.Length > 0; x = Parent(x)) { sums.TryGetValue(x, out var v); sums[x] = (v.us + en.USize, v.cs + Math.Max(0, en.CSize), v.n + 1); }
            }
            if (_dir.Length > 0 && !dirs.Contains(_dir)) _dir = "";
            var nodes = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
            var rootN = new TreeNode(Path.GetFileName(_arc.Path)) { Tag = "", ImageKey = "arc", SelectedImageKey = "arc" };
            nodes[""] = rootN;
            foreach (var d in dirs)
            {
                var n = new TreeNode(Look.Show(Leaf(d), 120)) { Tag = d, ImageKey = "dir", SelectedImageKey = "dir" };
                nodes[d] = n; (nodes.TryGetValue(Parent(d), out var par) ? par : rootN).Nodes.Add(n);
            }
            tree.Nodes.Add(rootN); rootN.Expand();
            bool syncing = false;

            void Fill()
            {
                string q = search.Box.Text.Trim();
                var rows = new List<TRow>();
                if (q.Length > 0)
                {
                    foreach (var en in _arc.Entries.Where(x => !x.IsDir && x.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) rows.Add(FileRow(en, en.Name));
                    crumb.Text = I18n.F("'{0}' 찾은 결과", q);
                }
                else
                {
                    foreach (var d in dirs.Where(x => string.Equals(Parent(x), _dir, StringComparison.OrdinalIgnoreCase)))
                    {
                        sums.TryGetValue(d, out var sum); long us = sum.us, cs = sum.cs;
                        var tag = new DirTag { Path = d, Size = us, Files = sum.n };
                        rows.Add(new TRow(tag, Look.Show(Leaf(d)), Kit.Size(us), cs > 0 ? Kit.Size(cs) : "", us > 0 && cs > 0 ? (cs * 100 / us) + "%" : "", "")
                            .K("0" + Leaf(d).ToLowerInvariant(), -1L, -1L, -1L, DateTime.MinValue));
                    }
                    foreach (var en in _arc.Entries.Where(x => !x.IsDir && (Look.Endless(x.Name) ? _dir.Length == 0 : string.Equals(Parent(x.Name), _dir, StringComparison.OrdinalIgnoreCase)))) rows.Add(FileRow(en, Leaf(en.Name)));
                    crumb.Text = Path.GetFileName(_arc.Path) + (_dir.Length > 0 ? "  ›  " + _dir.Replace("/", "  ›  ") : "");
                }
                list.SetRows(rows);
                upB.Enabled = _dir.Length > 0 && q.Length == 0;
                if (nodes.TryGetValue(_dir, out var node) && tree.SelectedNode != node) { syncing = true; tree.SelectedNode = node; node.EnsureVisible(); syncing = false; }
            }
            TRow FileRow(ZEntry e, string shown) =>
                new TRow(e, Look.Show(shown) + (e.Encrypted ? "  🔒" : ""), Kit.Size(e.USize), e.CSize >= 0 ? Kit.Size(e.CSize) : "", e.CSize >= 0 && e.USize > 0 ? (e.CSize * 100 / e.USize) + "%" : "", e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm"))
                    .K("1" + shown.ToLowerInvariant(), e.USize, e.CSize, e.USize > 0 ? e.CSize * 100 / e.USize : 0, e.Time);
            void Go(string d) { _dir = d; search.Box.Text = ""; Fill(); }

            tree.AfterSelect += (s, e) => { if (!syncing && e.Node?.Tag is string d && d != _dir) Go(d); };
            upB.Click += (s, e) => { if (_dir.Length > 0) Go(Parent(_dir)); };
            search.Box.TextChanged += (s, e) => Fill();
            Fill();

            string kind = _arc.Kind == ArcKind.Zip ? (_arc.Native ? "ZIP" : I18n.T("ZIP (tar 로 풂)")) : Path.GetExtension(_arc.Path).TrimStart('.').ToUpperInvariant();
            long packed = _arc.Packed;
            status.Text = I18n.F("{0} · 파일 {1}개 · {2} → {3} ({4}%)", kind, _arc.FileCount.ToString("N0"), Kit.Size(_arc.Total), Kit.Size(packed), _arc.Total > 0 ? packed * 100 / _arc.Total : 100);

            allB.Click += (s, e) =>
            {
                var r = Ops.ExtractUi(this, _arc.Path, null, null, null, true, _arc);
                if (r == null || r.Files == 0) return;
                if (!File.Exists(_arc.Path)) { _arc = null; RefreshPage(); }   // '다 푼 뒤 휴지통으로' 가 켜져 있으면 원본이 없어짐
                Banner(I18n.F("풀었음 — {0}", Ops.Summary(r)), ("열기", () => Shell.Show(r.Output), true), ("닫기", () => Banner(null), false));
            };
            convB.Click += (s, e) =>
            {
                var m = new ContextMenuStrip { Renderer = new TMenuRenderer() };
                string cur = _arc.Path.ToLowerInvariant();
                foreach (var (ext, name) in Tar.Formats())
                {
                    if (cur.EndsWith(ext)) continue;
                    var x = ext;
                    m.Items.Add(I18n.F("{0} 로 바꾸기", name), null, (o, a) => ConvertTo(x));
                }
                m.Show(convB, new Point(0, convB.Height));
            };
            selB.Click += (s, e) => ExtractSelected(list);
            testB.Click += (s, e) => { if (_arc.Password != null) { CheckJob.Start(new[] { _arc.Path }, Kit.GetBool("check.nested", false), false).Opt.Passwords.Add(_arc.Password); ShowPage("check"); } else TestThese(new[] { _arc.Path }); };
            infoB.Click += (s, e) =>
            {
                int enc = _arc.Entries.Count(x => x.Encrypted);
                string nt = ""; if (_arc.Kind == ArcKind.Zip && File.Exists(_arc.Path)) try { nt = Zip.Note(_arc.Path); } catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { }
                string more = (nt.Length > 0 ? "\n\n" + I18n.T("메모") + ": " + (nt.Length > 600 ? nt.Substring(0, 600) + "…" : nt).Replace("\r", "").Replace("\n\n", "\n") : "") + "\n\n" + (_arc.Finds?.Count > 0 ? I18n.T("살펴본 결과") + "\n" + Look.Text(_arc.Finds) : I18n.T("살펴본 결과: 눈에 띄는 것이 없습니다 (바이러스 검사는 아님)"));
                Dialogs.Info(this, I18n.F("형식: {0}\n파일 {1}개 · 폴더 {2}개\n원래 크기 {3} → 압축 {4} ({5}%)\n암호 걸린 파일 {6}개\n\n{7}", kind, _arc.FileCount.ToString("N0"), dirs.Count, Kit.Size(_arc.Total), Kit.Size(packed), _arc.Total > 0 ? packed * 100 / _arc.Total : 100, enc, _arc.Path) + more, Path.GetFileName(_arc.Path));
            };
            addB.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.F("{0} 에 넣을 파일", Path.GetFileName(_arc.Path)) })
                    if (d.ShowDialog(this) == DialogResult.OK) AddToZip(d.FileNames);
            };
            delB.Click += (s, e) => DeleteFromZip(list);
            _rename = () =>
            {
                if (!Editable) return; var row = list.SelectedRows.FirstOrDefault(); string from = row?.Tag is ZEntry z ? z.Name : row?.Tag is DirTag g ? g.Path : null; if (from == null) { Dialogs.Info(this, "이름을 바꿀 파일이나 폴더를 하나 고르세요."); return; }
                string to = Tools.RenameUi(this, _arc.Path, from); if (to == null) return; Reopen(); Banner(I18n.F("이름을 바꿨습니다: {0}", to), ("닫기", () => Banner(null), false));
            };
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Delete && Editable) DeleteFromZip(list);
                else if (e.KeyCode == Keys.F2 && Editable) { e.Handled = true; _rename(); }
                else if (e.KeyCode == Keys.Back && _dir.Length > 0) { Go(Parent(_dir)); e.Handled = true; }
            };
            list.RowActivated += r => { if (r.Tag is DirTag d) Go(d.Path); else if (r.Tag is ZEntry z) OpenEntry(z); };
            list.RowMenu = r =>
            {
                var m = new ContextMenuStrip();
                if (r.Tag is DirTag d) m.Items.Add(I18n.T("열기"), null, (s2, e2) => Go(d.Path));
                else m.Items.Add(I18n.T("열기"), null, (s2, e2) => OpenEntry((ZEntry)r.Tag));
                m.Items.Add(I18n.T("고른 항목 풀기…"), null, (s2, e2) => ExtractSelected(list));
                if (Editable) { m.Items.Add(new ToolStripSeparator()); m.Items.Add(I18n.T("이름 바꾸기…  (F2)"), null, (s2, e2) => _rename()); m.Items.Add(I18n.T("ZIP 에서 지우기"), null, (s2, e2) => DeleteFromZip(list)); }
                return m;
            };
            return p;
        }

        void ConvertTo(string ext)
        {
            var r = Ops.ConvertUi(this, _arc, ext, Presets.Saved, Lv);
            if (r == null || !File.Exists(r.Output)) return;
            long size = new FileInfo(r.Output).Length, old = File.Exists(_arc.Path) ? new FileInfo(_arc.Path).Length : 0;
            string msg = I18n.F("{0} 만듦 — {1} → {2} · {3}초", Path.GetFileName(r.Output), Kit.Size(old), Kit.Size(size), r.Time.TotalSeconds.ToString("0.0")) + (r.Verified == true ? "  ·  " + I18n.T("검사 통과") : "");
            _recent.Add((msg, r.Output));
            var outp = r.Output;
            Banner(msg, ("열기", () => OpenArchive(outp), true), ("폴더에서 보기", () => Shell.Reveal(outp), false), ("닫기", () => Banner(null), false));
        }

        void DropOnBrowse(string[] fs)
        {
            if (Pieces(fs)) { Gather(fs); return; }
            bool Arcs(string f) => File.Exists(f) && Labs.ArchiveName(f);   // .docx · .apk 처럼 속이 ZIP 인 문서 · 앱은 압축할 파일로 봄
            if (Editable && (fs.Length > 1 || !Arcs(fs[0])) && Dialogs.Choose(this, I18n.F("{0}개 항목을 {1} 에 넣을까요, 새 압축 파일로 만들까요?", fs.Length, Path.GetFileName(_arc.Path) + (_dir.Length > 0 ? " › " + _dir.Replace("/", " › ") : "")), "이 ZIP 에 넣기", "새로 압축") == 0) AddToZip(fs);
            else if (fs.Length == 1 && Arcs(fs[0])) OpenArchive(fs[0]);
            else if (fs.All(Arcs)) foreach (var f in fs) Extract(f);
            else Compress(fs);
        }

        /// <summary>고른 줄의 항목 이름 (폴더는 안의 파일 전부)</summary>
        List<string> SelNames(TList list, bool folders = false)
        {
            var r = new List<string>();
            foreach (var row in list.SelectedRows)
            {
                if (row.Tag is ZEntry z) r.Add(z.Name);
                else if (row.Tag is DirTag g && folders) r.Add(g.Path + "/");
                else if (row.Tag is DirTag d) r.AddRange(_arc.Entries.Where(x => x.Name.StartsWith(d.Path + "/", StringComparison.OrdinalIgnoreCase)).Select(x => x.Name));
            }
            return r.Distinct().ToList();
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        /// <summary>열린 ZIP 을 고칠 수 있는지 (ZipNow 엔진으로 읽는 암호 없는 ZIP)</summary>
        bool Editable => _arc != null && _arc.Kind == ArcKind.Zip && _arc.Native && !_arc.Split && !_arc.Entries.Any(e => e.Encrypted);

        void Reopen()
        {
            try { _arc = Archive.Open(_arc.Path); _arc.Finds = Look.Scan(_arc); } catch (Exception ex) { Dialogs.Error(this, ex.GetBaseException().Message); _arc = null; }
            RefreshPage();
        }

        void AddToZip(IList<string> files)
        {
            if (!Editable) return;
            var path = _arc.Path;
            var done = Ops.UpdateUi(this, path, files, _dir.Length > 0 ? _dir : null, null); if (done == null) return;
            Reopen();
            Banner(I18n.F("{0}개 항목을 {1} 에 넣었습니다", done.Files, Path.GetFileName(path)), ("닫기", () => Banner(null), false));
        }

        void DeleteFromZip(TList list)
        {
            if (!Editable) return;
            var names = SelNames(list);
            if (names.Count == 0) { Dialogs.Info(this, "지울 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; }
            if (!Dialogs.Confirm(this, I18n.F("{0} 에서 {1}개 항목을 지울까요? 되돌릴 수 없습니다.", Path.GetFileName(_arc.Path), names.Count), "지우기", "취소", true)) return;
            var path = _arc.Path;
            if (Ops.UpdateUi(this, path, null, null, names) == null) return;
            Reopen();
            Banner(I18n.F("{0} 에서 {1}개 항목을 지웠습니다", Path.GetFileName(path), names.Count), ("닫기", () => Banner(null), false));
        }

        void ExtractSelected(TList list)
        {
            var names = SelNames(list, true);
            if (names.Count == 0) { Dialogs.Info(this, "풀 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; }
            using (var d = new FolderBrowserDialog { Description = I18n.F("{0}개 항목을 풀 폴더", names.Count), SelectedPath = Path.GetDirectoryName(_arc.Path) })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var r = Ops.ExtractUi(this, _arc.Path, "here", d.SelectedPath, names, true, _arc);
                if (r != null && r.Files > 0) Banner(I18n.F("풀었음 — {0}", Ops.Summary(r)), ("닫기", () => Banner(null), false));
            }
        }

        /// <summary>항목 하나를 임시 폴더에 풀어서 연결된 프로그램으로 열기</summary>
        void OpenEntry(ZEntry e)
        {
            string tmp = Edits.NewDir();
            var r = Ops.ExtractUi(this, _arc.Path, "here", tmp, new[] { e.Name }, false, _arc, 1);
            var f = e.Out; if (r == null || f == null || !File.Exists(f)) { Disk.Wipe(tmp); return; }
            if (!Labs.PassZone) Labs.CopyZone(_arc.Path, new[] { f });   // 바로 여는 것은 설정과 상관없이: 인터넷에서 받은 것이면 Windows 가 실행 전에 알리게
            Edits.Track(tmp, _arc.Path, e.Name, f, Editable, e.NoSize ? -1 : e.USize, e.Time);
            if (!DevShot.On) Shell.Show(f);
        }

        /// <summary>처음 설정 마법사 (처음 켤 때 · 설정 › 처음 설정 다시)</summary>
        void RunSetup()
        {
            if (IsDisposed) return;
            SetupWizard.Open(this, () => { if (IsDisposed) return; SyncWatch(); BeginInvoke(new Action(RefreshPage)); });
        }

        // ── 설정 ──
        void BuildMore(FlowLayoutPanel f)
        {
            var su = new TCard("처음 설정", "처음 실행할 때 본 설정 마법사를 다시 엽니다");
            var sb = new TButton("처음 설정 다시…", BtnKind.Normal, "");
            sb.Click += (s, e) => BeginInvoke(new Action(RunSetup));
            Full(su, L.Row(sb, L.Text(I18n.T("모양 · 탐색기 연결 · 압축 · 풀기 · 실험실을 한 단계씩 (건너뛰어도 됨)"), true, 620)));
            f.Controls.Add(su);

            var c = new TCard("탐색기 연결", "현재 사용자에게만 등록합니다 (관리자 권한 필요 없음)");
            var m = new TCheck("오른쪽 클릭 메뉴 (압축 · PackRat › 풀기 · 풀고 삭제 · 형식 바꾸기 · 검사)") { Checked = Shell.MenuOn };
            var w11 = new TCheck("Windows 11 기본 오른쪽 클릭 메뉴에도 (처음 한 번 관리자 권한)") { Checked = Win11Menu.Supported && Win11Menu.Pref && Win11Menu.Trusted, Enabled = Win11Menu.Supported };
            var st = new TCheck("보내기 메뉴에 'PackRat 으로 압축'") { Checked = Shell.SendToOn };
            var ow = new TCheck("'연결 프로그램' 목록에 PackRat 추가 (.zip · .7z · .rar …)") { Checked = Shell.OpenWithOn };
            m.CheckedChanged += (s, e) => Shell.PrefMenu = m.Checked;
            st.CheckedChanged += (s, e) => Shell.PrefSendTo = st.Checked;
            ow.CheckedChanged += (s, e) => Shell.PrefOpenWith = ow.Checked;
            w11.CheckedChanged += (s, e) =>
            {
                Kit.Set("shell.win11", w11.Checked);
                var err = Win11Menu.Apply(w11.Checked, true);
                if (err != null) { Dialogs.Error(this, err); if (w11.Checked) { w11.Checked = false; } }
            };
            Full(c, m); Full(c, w11); Full(c, st); Full(c, ow);
            Full(c, Sub("Windows 11 은 위의 '기본 오른쪽 클릭 메뉴에도' 를 켜면 첫 메뉴에도, 아니면 '더 많은 옵션 표시' 안에 나타납니다. 기본 앱으로 정하려면 Windows 설정 → 기본 앱에서 PackRat 을 고르세요."));
            f.Controls.Add(c);

            var x = new TCard("풀기");
            var mode = new TCombo(T.Dpi(320), I18n.T("똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"), I18n.T("항상 새 폴더에"), I18n.T("항상 압축 파일이 있는 곳에"));
            mode.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "smart", "folder", "here" }, Ops.ExtractMode));
            mode.SelectedIndexChanged += (s, e) => Kit.Set("extract.mode", new[] { "smart", "folder", "here" }[mode.SelectedIndex]);
            var cf = new TCombo(T.Dpi(320), I18n.T("물어보기"), I18n.T("덮어쓰기"), I18n.T("건너뛰기"), I18n.T("이름 바꾸기"));
            cf.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { "ask", "overwrite", "skip", "rename" }, Ops.ConflictMode));
            cf.SelectedIndexChanged += (s, e) => Kit.Set("conflict", new[] { "ask", "overwrite", "skip", "rename" }[cf.SelectedIndex]);
            var oa = new TCheck("탐색기 메뉴로 푼 뒤 폴더 열기") { Checked = Ops.OpenAfter };
            oa.CheckedChanged += (s, e) => Kit.Set("open.after", oa.Checked);
            var rx = new TCheck("다 푼 뒤 압축 파일을 휴지통으로 (오류 없이 다 풀었을 때만)") { Checked = Ops.RecycleArchive };
            rx.CheckedChanged += (s, e) => Kit.Set("after.extract.recycle", rx.Checked ? (object)true : null);
            var zn = new TCheck("인터넷에서 받은 표시를 푼 파일에도 남기기") { Checked = Labs.PassZone };
            zn.CheckedChanged += (s, e) => Labs.PassZone = zn.Checked;
            Row(x, "풀 위치", mode); Row(x, "같은 이름이 있으면", cf); Full(x, zn); Full(x, Sub("표시가 있으면 Windows 가 실행하기 전에 한 번 더 알려 줍니다.")); Full(x, oa); Full(x, rx);
            f.Controls.Add(x);

            var z = new TCard("압축", "끌어다 놓기 · 탐색기 메뉴 · 보내기로 압축할 때");
            var ex = new TInput(T.Dpi(420)); ex.Box.Text = Ops.ExcludeText;
            // 적은 것은 칸을 떠나지 않고 창을 닫아도 남게
            string typed = null; void SaveEx() { if (typed == null) return; var v = typed.Trim(); typed = null; Kit.Set("exclude", v == Ops.DefaultExclude ? null : (object)v); }
            ex.Box.TextChanged += (s, e) => typed = ex.Box.Text; ex.Box.Leave += (s, e) => SaveEx(); ex.Box.HandleDestroyed += (s, e) => SaveEx();
            var exReset = new TButton("기본값", BtnKind.Normal, ""); exReset.Click += (s, e) => { ex.Box.Text = Ops.DefaultExclude; typed = null; Kit.Set("exclude", null); };
            Row(z, "빼고 압축할 이름", L.Row(ex, exReset));
            Full(z, Sub("; 로 구분, * ? 를 쓸 수 있습니다. 예: *.tmp; node_modules; .git; build/*.obj — 폴더 안에서 찾은 항목에만 적용 (직접 고른 파일은 그대로)."));
            var vf = new TCheck("압축한 뒤 바로 검사 (다시 읽어 CRC 확인)") { Checked = Ops.VerifyAfter };
            vf.CheckedChanged += (s, e) => Kit.Set("verify.after", vf.Checked ? (object)true : null);
            var rc = new TCheck("압축한 뒤 원본을 휴지통으로 (오류 없이 끝났을 때만, 검사를 켰으면 통과했을 때만)") { Checked = Ops.RecycleInputs };
            rc.CheckedChanged += (s, e) =>
            {
                if (rc.Checked && !Ops.RecycleInputs && !Dialogs.Confirm(this, I18n.T("압축이 끝나면 원본 파일 · 폴더를 휴지통으로 보냅니다. 휴지통에서 되살릴 수 있지만, 휴지통을 비우면 되돌릴 수 없습니다. 켤까요?"), "켜기", "취소", true)) { rc.Checked = false; return; }
                Kit.Set("after.compress.recycle", rc.Checked ? (object)true : null);
            };
            var am = new TCheck("탐색기 메뉴로 압축할 때도 크기와 시간을 보고 고르기") { Checked = PackUi.AskMenu }; am.CheckedChanged += (s, e) => PackUi.AskMenu = am.Checked; var wishes = new[] { 0, 10, 30, 60, 300, 1800 }; var wish = new TCombo(T.Dpi(200), wishes.Select(v => (object)(v == 0 ? I18n.T("정하지 않음") : I18n.F("{0} 안에", Presets.Long(v)))).ToArray()) { SelectedIndex = Math.Max(0, Array.IndexOf(wishes, Presets.Wish)) }; wish.SelectedIndexChanged += (s, e) => Presets.Wish = wishes[wish.SelectedIndex];
            Row(z, "자동일 때 바라는 시간", wish); Full(z, Sub("어림한 시간이 이보다 길면 '자동' 이 더 가볍게 압축합니다. 어림이라 조금 넘을 수 있습니다.")); Full(z, am); Full(z, vf); Full(z, rc);
            f.Controls.Add(z);

            var p = new TCard("성능");
            int cores = Environment.ProcessorCount;
            var opts = new List<int> { 0 }; for (int n = 1; n <= cores; n *= 2) opts.Add(n); if (!opts.Contains(cores)) opts.Add(cores);
            var th = new TCombo(T.Dpi(200), opts.Select(n => n == 0 ? I18n.F("자동 ({0}개)", cores) : I18n.F("{0}개", n)).ToArray());
            th.SelectedIndex = Math.Max(0, opts.IndexOf((int)Kit.GetNum("threads", 0)));
            th.SelectedIndexChanged += (s, e) => Kit.Set("threads", opts[th.SelectedIndex] == 0 ? null : (object)opts[th.SelectedIndex]);
            Row(p, "동시에 쓸 코어", th); var bn = new TButton("성능 테스트…", BtnKind.Normal, ""); bn.Click += (s, e) => PackUi.Bench_(this); string bw = Kit.Get("bench.when", ""); Full(p, L.Row(bn, L.Text(I18n.T("형식과 세기마다 빠르기를 잽니다") + (bw.Length > 0 ? " · " + I18n.F("마지막 {0}", bw) : ""), true, 560)));
            string libs = string.Join(" · ", new[] { (Tar.Lzma, "7z · xz"), (Tar.Zstd, "zstd"), (Tar.Bz2, "bz2") }.Where(x => x.Item1).Select(x => x.Item2));
            var lib = System.Text.RegularExpressions.Regex.Match(Tar.Version, @"libarchive [\d.]+").Value;
            Full(p, Sub(Tar.Available ? I18n.F("ZIP 은 PackRat 자체 엔진, 그 밖의 형식은 Windows 에 들어 있는 {0} ({1})", lib, libs) : I18n.T("Windows 의 tar 를 찾지 못해 ZIP · gz 만 다룹니다.")));
            f.Controls.Add(p);

            // ── 실험실 ──
            var lab = new TCard("실험실", Labs.Warning);
            var checks = new List<(Labs.Lab, TCheck)>();
            foreach (var lb in Labs.All)
            {
                var it = lb;
                var cb = new TCheck("🧪 " + I18n.T(it.Name)) { Checked = Labs.On(it.Id) };
                checks.Add((it, cb));
                cb.CheckedChanged += (s, e) =>
                {
                    if (cb.Checked == Labs.On(it.Id)) return;
                    if (it.System) { cb.Checked = SysToggle(this, it, cb.Checked); return; }
                    if (cb.Checked && it.Risky && !Dialogs.Confirm(this, I18n.T(it.Desc) + "\n\n" + I18n.T(Labs.Warning), "켜기", "취소", true, "🧪 " + I18n.T(it.Name))) { cb.Checked = false; return; }
                    Labs.Set(it.Id, cb.Checked);
                    if (it.Id == "watch") SyncWatch();
                };
                Full(lab, L.Stack(cb, L.Text(I18n.T(it.Desc) + (it.System ? "\n" + I18n.T("⚠ 시스템 설정을 바꿉니다 · 켤 때 경고와 관리자 권한(UAC)을 묻습니다") : ""), true, 860)));
                if (it.Id == "watch")
                {
                    var wd = L.Text(I18n.F("감시할 폴더: {0}", Labs.WatchDir), true, 700);
                    var wb = new TButton("폴더 바꾸기…", BtnKind.Normal, "");
                    wb.Click += (s, e) =>
                    {
                        using (var d = new FolderBrowserDialog { Description = I18n.T("새로 생긴 압축 파일을 자동으로 풀 폴더"), SelectedPath = Labs.WatchDir })
                            if (d.ShowDialog(this) == DialogResult.OK) { Labs.WatchDir = d.SelectedPath; wd.Text = I18n.F("감시할 폴더: {0}", d.SelectedPath); SyncWatch(); }
                    };
                    Full(lab, L.Row(wb, wd));
                }
            }
            var undo = new TButton("모두 되돌리기", BtnKind.Normal, "");
            undo.Click += (s, e) =>
            {
                if (!Dialogs.Confirm(this, I18n.T("모든 실험 기능을 끄고, 실험실이 바꾼 시스템 값을 원래대로 되돌립니다. 계속할까요?"), "되돌리기", "취소")) return;
                bool sysOk = !SysTune.AnyOn || SysTune.Run("restore-all");
                foreach (var x in Labs.All) if (!x.System) Labs.Set(x.Id, false);
                SyncWatch();
                foreach (var (x, c) in checks) c.Checked = Labs.On(x.Id);
                if (sysOk) Dialogs.Info(this, I18n.T("모두 되돌렸습니다."), I18n.T("실험실"));
                else Dialogs.Error(this, I18n.T("시스템 값을 되돌리지 못했습니다 (관리자 권한을 취소했거나 오류). 다시 눌러 주세요."));
            };
            Full(lab, L.Row(undo, L.Text(I18n.T("실험 기능을 모두 끄고 바꾼 시스템 값을 원래대로 (PackRat 을 제거할 때도 자동으로 되돌림)"), true, 640)));
            f.Controls.Add(lab);
        }

        /// <summary>시스템 튜닝 켜기/끄기: 켤 때 경고(무엇을 · 문제 · 되돌리는 법) → 관리자 권한으로 실행. 결과 상태</summary>
        internal static bool SysToggle(IWin32Window owner, Labs.Lab it, bool on)
        {
            var t = SysTune.Find(it.Id);
            if (!on) { if (!SysTune.Run("off " + t.Id)) Dialogs.Error(owner, I18n.T("원래 값으로 되돌리지 못했습니다 (관리자 권한을 취소했거나 오류). 다시 해 주세요.")); return SysTune.IsOn(t); }
            string what = I18n.F("바꾸는 값: {0}\n지금: {1} → 켜면: dword:{2}", SysTune.FullName(t), SysTune.Current(t), t.On);
            string body = t.Id == "longpaths"
                ? I18n.T("좋아지는 점: 경로가 260자를 넘는 파일(폴더가 깊은 압축 파일)을 PackRat 과 긴 경로를 지원하는 다른 프로그램이 풀고 만들 수 있습니다. 새로 시작한 프로그램부터 적용됩니다.\n\n생길 수 있는 문제: Windows 전체 설정입니다. 긴 경로를 모르는 옛 프로그램은 그런 파일을 여전히 열지 못하거나 이상하게 다룰 수 있습니다.")
                : I18n.T("좋아지는 점: 새 파일을 만들 때 NTFS 가 8.3 짧은 이름(PROGRA~1 같은)을 같이 만들지 않아, 파일이 아주 많은 압축 파일을 더 빨리 풉니다. 이미 있는 파일은 그대로이고, 다시 시작한 뒤부터 확실히 적용됩니다.\n\n생길 수 있는 문제: Windows 전체 설정입니다. 8.3 이름에 기대는 아주 옛 프로그램 · 설치 프로그램이 새로 만든 폴더에서 제대로 동작하지 않을 수 있습니다.");
            string undo = I18n.F("되돌리는 법: 이 항목을 끄거나 실험실 › 모두 되돌리기 → 저장해 둔 원래 값으로 정확히 돌아갑니다 (원래 값은 {0} 에 저장). PackRat 을 제거할 때도 되돌립니다.\n\n관리자 권한(UAC)이 필요합니다.", @"HKLM\" + SysTune.BackupKey);
            if (!Dialogs.Confirm(owner, what + "\n\n" + body + "\n\n" + undo, "이해했고 켭니다", "취소", true, "🧪 " + I18n.T(it.Name))) return false;
            // 위험이 더 큰 것은 문구 입력으로 한 번 더
            if (t.Id == "no8dot3")
            {
                string word = I18n.T("켭니다");
                var typed = Dialogs.Input(owner, I18n.F("확인을 위해 '{0}' 를 입력하세요.", word), "", "🧪 " + I18n.T(it.Name));
                if (typed == null || typed.Trim() != word) return false;
            }
            if (!SysTune.Run("on " + t.Id)) Dialogs.Error(owner, I18n.T("켜지 못했습니다 (관리자 권한을 취소했거나 오류)."));
            return SysTune.IsOn(t);
        }

        // DevShot 용
        public static void Demo()
        {
            _dir = "프로젝트"; CheckJob.Demo();
            _recent.Clear();
            _recent.Add(("사진 2026.zip 만듦 — 3.8 GB → 3.6 GB · 4.1초", @"C:\Users\Public\사진 2026.zip"));
            _recent.Add(("project-src.tar.zst 만듦 — 812 MB → 96.4 MB · 1.3초", @"C:\Users\Public\project-src.tar.zst"));
            _recent.Add(("드라이버.7z 풀었음 — 214개 · 1.21 GB · 2.2초", @"C:\Users\Public\드라이버"));
            var now = DateTime.Now;
            var es = new List<ZEntry>();
            var rnd = new Random(5);
            foreach (var n in new[] { "프로젝트/README.md", "프로젝트/src/Main.cs", "프로젝트/src/Engine.cs", "프로젝트/src/Ui/Window.cs", "프로젝트/assets/logo.png", "프로젝트/assets/intro.mp4", "프로젝트/docs/설계.pdf", "프로젝트/docs/회의록 2026-11.docx", "프로젝트/build/app.exe", "프로젝트/build/app.dll", "프로젝트/data/sample.csv", "프로젝트/data/large.log" })
            {
                long u = (long)(rnd.NextDouble() * 40_000_000) + 4000;
                bool packed = n.EndsWith(".png") || n.EndsWith(".mp4") || n.EndsWith(".pdf") || n.EndsWith(".docx");
                es.Add(new ZEntry { Name = n, USize = u, CSize = packed ? u : u / (3 + rnd.Next(6)), Time = now.AddDays(-rnd.Next(60)).AddMinutes(-rnd.Next(1000)) });
            }
            // 화면용 가짜 경로 (사용자 이름이 찍히지 않게)
            _arc = new Arc { Path = @"D:\Backup\프로젝트 백업.zip", Kind = ArcKind.Zip, Native = true, Entries = es };
        }

        static Guess.Result Three() => new Guess.Result { Files = 2008, Bytes = 657L << 20, Sampled = 12L << 20, Rows = { new Guess.Row { Ext = ".zip", Name = "ZIP", Kind = Preset.Loose, Size = 421L << 20, Seconds = 1.8 }, new Guess.Row { Ext = ".zip", Name = "ZIP", Kind = Preset.Auto, Size = 402L << 20, Seconds = 3.4, Why = I18n.T("사진 · 동영상은 저장만, 글은 세게") }, new Guess.Row { Ext = ".zip", Name = "ZIP", Kind = Preset.Tight, Size = 391L << 20, Seconds = 14 } } };
        static BenchResult Table() { var r = new BenchResult { Seconds = 15, Cores = 12, Memory = 32L << 30 }; double[] v = { 610, 1900, 41.2, 5.8, 240, 1850, 38.6, 10.4, 52, 1900, 36.9, 11.6, 130, 620, 37.5, 5.9, 38, 640, 33.1, 10.9, 9.5, 600, 31.8, 7.2, 940, 1400, 38.9, 5.1, 420, 1350, 35.8, 9.7, 22, 1100, 32.9, 9.1 }; int i = 0; foreach (var x in new[] { ".zip", ".7z", ".tar.zst" }) foreach (var k in Presets.Three) { r.Rows.Add(new BenchRow { Ext = x, Name = x == ".zip" ? "ZIP" : x.TrimStart('.'), Kind = k, Pack = v[i], Unpack = v[i + 1], Percent = v[i + 2], Cores = v[i + 3], Memory = (80L + i * 20) << 20 }); i += 4; } return r; }

        // --shot … --dlg : 대화 상자 (지어낸 내용)
        public override IEnumerable<KeyValuePair<string, Action>> DevDialogs(string page)
        {
            DateTime D(int d) => new DateTime(2026, 12, d, 14, 30, 0); if (page != "home") return new Dictionary<string, Action>(); string dir = Path.Combine(Kit.DataDir, "demo"), zip = Path.Combine(dir, "프로젝트 백업.zip"); Disk.Wipe(dir); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "a.txt"), "a"); Zip.Create(zip, new[] { Path.Combine(dir, "a.txt") }, Level.Normal, null, default); Zip.Update(zip, null, null, null, Level.Normal, null, default, 0, null, null, null, "2026년 마지막 백업\n사진은 따로 나눠 둠"); var ps = Stash.Split(zip, new[] { dir }, 3, 2, null, default); File.Delete(ps[1].File);
            return new Dictionary<string, Action>
            {
                ["compare"] = () => Tools.Result(this, @"D:\Backup\프로젝트 백업.zip", @"D:\프로젝트", new DiffResult { Rows = { new DiffRow { Name = "docs/설계.pdf", Kind = DiffKind.Differ, SizeA = 1200000, SizeB = 1250400, TimeA = D(3), TimeB = D(20) }, new DiffRow { Name = "src/Engine.cs", Kind = DiffKind.Differ, SizeA = 48210, SizeB = 49100, TimeA = D(3), TimeB = D(19) }, new DiffRow { Name = "build/옛 파일.dll", Kind = DiffKind.OnlyA, SizeA = 220160, TimeA = D(1) }, new DiffRow { Name = "assets/새 로고.png", Kind = DiffKind.OnlyB, SizeB = 88123, TimeB = D(21) }, new DiffRow { Name = "README.md", Kind = DiffKind.Same, SizeA = 2100, SizeB = 2100, TimeA = D(2), TimeB = D(2) } } }),
                ["guess"] = () => Tools.Pick(this, new Guess.Result { Files = 2008, Bytes = 657L << 20, Sampled = 24L << 20, Rows = { new Guess.Row { Ext = ".zip", Name = "ZIP", Size = 402L << 20, Seconds = 2.7 }, new Guess.Row { Ext = ".7z", Name = "7z", Size = 331L << 20, Seconds = 96 }, new Guess.Row { Ext = ".tar.gz", Name = "tar.gz", Size = 399L << 20, Seconds = 14 }, new Guess.Row { Ext = ".tar.zst", Name = "tar.zst", Size = 361L << 20, Seconds = 3.2 }, new Guess.Row { Ext = ".tar.xz", Name = "tar.xz", Size = 328L << 20, Seconds = 41 } } }),
                ["split"] = () => { string f = Path.Combine(dir, "사진 2026.zip"); using (var s = File.Create(f)) s.SetLength(741L << 20); try { Tools.Split(this, f, @"D:\조각  ·  E:\조각"); } finally { File.Delete(f); } }, ["gather"] = () => Tools.Gather(this, new[] { ps[0].File }), ["note"] = () => Tools.NoteUi(this, zip, true), ["rename"] = () => Tools.RenameUi(this, zip, "a.txt"),
                ["preset"] = () => PackUi.Choose(this, new[] { @"D:\프로젝트", @"D:\사진" }, ".zip", Preset.Auto, 5, Three()), ["bench"] = () => PackUi.Bench_(this, Table()),
                ["warn"] = () => Dialogs.Info(this, Look.Text(new List<Finding> { new Finding { Level = 3, Text = "다른 종류로 보이게 꾸민 이름입니다. 열면 프로그램이 실행될 수 있습니다", Count = 1, Names = { "영수증/영수증.pdf.exe" } }, new Finding { Level = 1, Text = "실행되는 파일이 들어 있습니다. 보낸 사람을 아는지 확인하세요", Count = 1, Names = { "영수증/설치.bat" } } }), I18n.T("조심할 것")),
            };
        }
    }
}
