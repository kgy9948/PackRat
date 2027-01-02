// 검사 페이지: 여러 압축 파일을 한꺼번에 검사하고, 결과와 그다음에 할 일을 보여 줌 (하는 일은 Check.cs · Sums.cs · Defender.cs)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    sealed class CheckPage : Panel
    {
        readonly MainForm _form; readonly TList _list; readonly TextBox _text; readonly TProgress _bar; readonly Label _say; readonly TButton _pause, _stop, _save, _copy, _move, _pw, _clear; readonly FlowLayoutPanel _acts; readonly System.Windows.Forms.Timer _t; int _seen = -1; string _for; bool _was; readonly Panel _empty, _full; readonly TCheck _nested, _gentle;
        static CheckJob J => CheckJob.Now; readonly Action<string> _gather, _open;

        public CheckPage(MainForm form, Action<string> gather, Action<string> open)
        {
            _form = form; _gather = gather; _open = open; var t = T.Cur; BackColor = t.Window; AllowDrop = true; Padding = new Padding(T.Dpi(24), T.Dpi(16), T.Dpi(24), T.Dpi(12)); DragEnter += Over; DragDrop += Drop;
            var head = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = t.Window }; head.Controls.Add(new Label { Text = I18n.T("압축 파일 검사"), Font = t.Header, ForeColor = t.Text, AutoSize = true, Margin = new Padding(0, 0, 0, T.Dpi(2)) }); var desc = L.Text(I18n.T("깨지거나 잘린 곳, 빠진 조각을 찾습니다. 읽기만 하고 아무것도 고치지 않습니다."), true, 900); head.Controls.Add(desc);
            _nested = new TCheck("안에 든 압축 파일도") { Checked = Kit.GetBool("check.nested", false) }; _gentle = new TCheck("천천히 (다른 작업 먼저)") { Checked = Kit.GetBool("check.gentle", false) }; _nested.CheckedChanged += (s, e) => Kit.Set("check.nested", _nested.Checked ? (object)true : null); _gentle.CheckedChanged += (s, e) => Kit.Set("check.gentle", _gentle.Checked ? (object)true : null);
            TButton B(string text, BtnKind k, Action a) { var b = new TButton(text, k, ""); b.Click += (s, e) => a(); return b; }
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = t.Window, Padding = new Padding(0, T.Dpi(8), 0, T.Dpi(6)) }; foreach (var c in new Control[] { B("파일 고르기…", BtnKind.Primary, PickFiles), B("폴더 고르기…", BtnKind.Normal, PickFolder), _nested, _gentle }) { if (c is TCheck) c.Margin = new Padding(T.Dpi(10), T.Dpi(6), 0, 0); top.Controls.Add(c); }

            // 아직 아무것도 없을 때
            _empty = new Panel { Dock = DockStyle.Fill, BackColor = t.Window }; var dz = new DropZone(T.Dpi(640), T.Dpi(230)) { Title = "압축 파일이나 폴더를 여기에 놓으세요", Hint = "여러 개도, 폴더째도 됩니다 · ZIP · 7z · RAR · tar · gz · xz · zst · ISO · CAB · 나뉜 파일(.001 · .z01 · .part1.rar)" }; dz.Dropped += f => Go(f); dz.Click += (s, e) => PickFiles(); _empty.Controls.Add(dz); _empty.Resize += (s, e) => { dz.Width = Math.Max(T.Dpi(240), Math.Min(T.Dpi(640), _empty.ClientSize.Width - T.Dpi(8))); dz.Location = new Point(Math.Max(0, (_empty.ClientSize.Width - dz.Width) / 2), Math.Max(T.Dpi(8), (_empty.ClientSize.Height - dz.Height) / 2 - T.Dpi(20))); };

            _full = new Panel { Dock = DockStyle.Fill, BackColor = t.Window }; var prog = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, RowCount = 1, BackColor = t.Window, Padding = new Padding(0, 0, 0, T.Dpi(6)) }; prog.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); for (int i = 0; i < 3; i++) prog.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _bar = new TProgress(200) { Dock = DockStyle.Fill }; _say = new Label { AutoSize = true, ForeColor = t.Text, Font = t.Font, Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(4)), BackColor = t.Window, UseMnemonic = false }; var left = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, BackColor = t.Window, Margin = new Padding(0, 0, T.Dpi(10), 0) }; left.Controls.Add(_say); left.Controls.Add(_bar);
            _pause = B("잠깐 멈춤", BtnKind.Normal, () => { J?.Pause(!J.Paused); Show_(true); }); _stop = B("그만", BtnKind.Normal, () => J?.Stop()); _clear = B("새로", BtnKind.Normal, () => { if (J != null && J.Running) return; CheckJob.Now = null; Show_(true); }); prog.Controls.Add(left, 0, 0); prog.Controls.Add(_pause, 1, 0); prog.Controls.Add(_stop, 2, 0); prog.Controls.Add(_clear, 3, 0);
            _list = new TList { Dock = DockStyle.Fill, AllowDrop = true }; _list.Col("결과", 132).Col("파일", 230).Col("크기", 80, 1).Col("형식", 64).Col("설명", 330); _list.SetRowHeight(28); _list.HandleCreated += (s, e) => _list.BeginInvoke(new Action(() => { if (!IsDisposed) Show_(true); })); _list.DragEnter += Over; _list.DragDrop += Drop; _list.SelectedIndexChanged += (s, e) => Detail(); _list.RowActivated += r => { if (r.Tag is CheckRow c && c.State != Health.NotArchive && File.Exists(c.Path)) _open(c.Path); };
            _list.RowMenu = r => { var m = new ContextMenuStrip { Renderer = new TMenuRenderer() }; var c = (CheckRow)r.Tag; m.Items.Add(I18n.T("열기"), null, (s, e) => _open(c.Path)); m.Items.Add(I18n.T("위치 보기"), null, (s, e) => Shell.Reveal(c.Path)); m.Items.Add(I18n.T("이 파일 다시 검사"), null, (s, e) => J.Again(new List<CheckRow> { c })); return m; };
            var lf = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; lf.Controls.Add(_list);
            _text = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = t.Surface, ForeColor = t.Text, Font = t.Font, ScrollBars = ScrollBars.Vertical, TabStop = true }; _text.HandleCreated += (s, e) => { try { MainForm.SetWindowTheme(_text.Handle, t.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch (EntryPointNotFoundException) { } }; var tp = new Panel { Dock = DockStyle.Fill, BackColor = t.Surface, Padding = new Padding(T.Dpi(10), T.Dpi(8), T.Dpi(4), T.Dpi(6)) }; tp.Controls.Add(_text); var tf = new Panel { Dock = DockStyle.Fill, BackColor = t.Border, Padding = new Padding(1) }; tf.Controls.Add(tp);
            _acts = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, BackColor = t.Window, Padding = new Padding(0, T.Dpi(6), 0, 0) }; var low = new Panel { Dock = DockStyle.Fill, BackColor = t.Window }; low.Controls.Add(tf); low.Controls.Add(_acts);
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = T.Dpi(8), BackColor = t.Window }; split.Panel1.Controls.Add(lf); split.Panel2.Controls.Add(low); split.HandleCreated += (s, e) => BeginInvoke(new Action(() => { try { split.Panel1MinSize = T.Dpi(90); split.Panel2MinSize = T.Dpi(110); split.SplitterDistance = Math.Max(T.Dpi(90), split.Height * 46 / 100); } catch (InvalidOperationException) { } }));
            var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, BackColor = t.Window, Padding = new Padding(0, T.Dpi(8), 0, 0) }; _pw = B("암호 넣기…", BtnKind.Primary, Password); _save = B("보고서 저장…", BtnKind.Normal, Save); _copy = B("보고서 복사", BtnKind.Normal, () => { try { Clipboard.SetText(Check.Report(J.St)); _form.Banner("보고서를 복사했습니다", ("닫기", () => _form.Banner(null), false)); } catch (System.Runtime.InteropServices.ExternalException) { } }); _move = B("손상된 것 옮기기…", BtnKind.Normal, MoveBad); foreach (var b in new Control[] { _pw, _save, _copy, _move }) foot.Controls.Add(b);
            _full.Controls.Add(split); _full.Controls.Add(prog); _full.Controls.Add(foot); Controls.Add(_empty); Controls.Add(_full); Controls.Add(top); Controls.Add(head);
            _t = new System.Windows.Forms.Timer { Interval = 150 }; _t.Tick += (s, e) => Show_(false); _t.Start(); Disposed += (s, e) => _t.Dispose(); Show_(true);
        }
        static void Over(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }
        void Drop(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0) BeginInvoke(new Action(() => Go(f))); }
        public void Go(IList<string> files) { if (J != null && J.Running) { if (!Dialogs.Confirm(_form, "아직 검사하는 중입니다. 그만두고 새로 시작할까요?", "새로 시작", "계속 검사")) return; J.Stop(); } CheckJob.Start(files, _nested.Checked, _gentle.Checked); _for = null; Show_(true); }
        void PickFiles() { using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("검사할 압축 파일"), Filter = I18n.T("압축 파일") + "|" + string.Join(";", Archive.OpenExts.Concat(new[] { ".z01", ".r00", ".002" }).Select(e => "*" + e)) + "|" + I18n.T("모든 파일") + "|*.*" }) if (d.ShowDialog(_form) == DialogResult.OK) Go(d.FileNames); }
        void PickFolder() { using (var d = new FolderBrowserDialog { Description = I18n.T("압축 파일이 든 폴더 (아래 폴더까지 찾음)") }) if (d.ShowDialog(_form) == DialogResult.OK) Go(new[] { d.SelectedPath }); }

        static Color? Ink(CheckRow r) { var t = T.Cur; return r.Broken ? t.Danger : r.State == Health.Fine ? t.Good : r.State == Health.Wait || r.State == Health.Stopped ? t.SubText : r.State == Health.Busy || r.State == Health.Shape ? (Color?)null : t.Dark ? t.Warn : Color.FromArgb(150, 92, 0); }
        static string[] Cells(CheckRow r) => new[] { r.State == Health.Busy ? I18n.F("검사 중 {0}%", (int)(r.Part * 100)) : Check.Word(r.State), Look.Show(r.Name, 200), Kit.Size(r.Size), r.Kind, r.Done ? Check.Line(r) : "" };
        void Show_(bool force)
        {
            var j = J; int v = j == null ? -2 : j.Version; if (!force && v == _seen && !(j != null && j.Running)) return; _seen = v; bool any = j != null; if (_full.Visible != any || _empty.Visible == any || force) { _full.Visible = any; _empty.Visible = !any; if (any) _full.BringToFront(); else _empty.BringToFront(); } if (!any) { _list.SetRows(new TRow[0]); return; }
            var rows = j.St.Rows; if (_list.Rows.Count != rows.Count || rows.Count > 0 && _list.Rows[0].Tag is CheckRow f && !rows.Contains(f)) { _list.SetRows(rows.Select(r => new TRow(r, Cells(r)) { Fore = Ink(r) }.K((int)r.State, r.Name.ToLowerInvariant(), r.Size, r.Kind, Check.Line(r)))); } else { foreach (var row in _list.Rows) { var r = (CheckRow)row.Tag; row.Cells = Cells(r); row.Fore = Ink(r); row.Keys = new IComparable[] { r.Broken ? -1 : (int)r.State, r.Name.ToLowerInvariant(), r.Size, r.Kind, row.Cells[4] }; } _list.RefreshRows(); }
            if (!j.Running && (_was || force) && _list.SelectedIndices.Count == 0 && rows.Count > 0 && rows.Any(r => r.Done)) { int at = _list.Rows.ToList().FindIndex(x => ((CheckRow)x.Tag).Broken); _list.SelectedIndices.Add(Math.Max(0, at)); } _was = j.Running;   // 끝나면 문제가 있는 첫 줄을 골라 보여 줌
            var st = j.Part ?? j.St; _bar.Value = j.Running ? st.Part : 1; _bar.Visible = j.Running; _pause.Visible = _stop.Visible = j.Running; _clear.Visible = !j.Running; _pause.Text = I18n.T(j.Paused ? "계속" : "잠깐 멈춤"); _pause.Fit(); int done = st.Rows.Count(r => r.Done);
            _say.Text = j.Listing ? I18n.T("압축 파일을 찾는 중…") : j.Running ? I18n.F("{0} / {1} · {2}%", done, st.Rows.Count, (int)(st.Part * 100)) + (j.Paused ? " · " + I18n.T("멈춤") : " · " + Kit.Size((long)st.Speed) + "/s" + (st.Left >= 0 && st.Seconds > 1 ? " · " + I18n.F("{0} 남음", Guess.Span(st.Left)) : "")) : rows.Count == 0 ? I18n.T("압축 파일을 찾지 못했습니다.") : I18n.F("{0}개 · {1} · {2}초", rows.Count, Kit.Size(j.St.Total), j.St.Seconds.ToString("0.0")) + " · " + Check.Summary(j.St); _say.ForeColor = !j.Running && rows.Any(r => r.Broken) ? T.Cur.Danger : T.Cur.Text;
            bool over = !j.Running && rows.Any(r => r.Done); _save.Enabled = _copy.Enabled = over; _move.Visible = over && rows.Any(r => r.State == Health.Damaged || r.State == Health.Cut); _pw.Visible = over && rows.Any(r => r.State == Health.Password && !r.Why.Contains("PackRat 이 풀 수 없")); Detail();
        }
        CheckRow Sel => _list.SelectedRows.Select(r => r.Tag as CheckRow).FirstOrDefault(r => r != null);
        List<CheckRow> Chosen { get { var l = _list.SelectedRows.Select(r => r.Tag as CheckRow).Where(r => r != null).ToList(); return l.Count > 0 ? l : J.St.Rows; } }
        void Detail()
        {
            var r = Sel; string key = r == null ? "" : r.Path + "|" + r.State + "|" + r.Sums.Count + "|" + (J?.Running == true); if (key == _for) return; _for = key; _text.Text = r == null ? I18n.T("줄을 고르면 무엇이 문제인지, 무엇을 하면 되는지 보여 줍니다.") : r.Done ? Check.Detail(r, 200).Replace("\r\n", "\n").Replace("\n", "\r\n") : r.Path; _acts.SuspendLayout(); foreach (Control c in _acts.Controls.Cast<Control>().ToList()) c.Dispose(); _acts.Controls.Clear();
            void A(string text, Action a, BtnKind k = BtnKind.Normal) { var b = new TButton(text, k, ""); b.Click += (s, e) => a(); _acts.Controls.Add(b); } if (r != null && r.Done && J?.Running != true) { bool here = r.Files_.Any(File.Exists); if (r.Stash.Count > 0) A("조각으로 되살리기…", () => _gather(r.Stash[0]), BtnKind.Primary); if (r.State == Health.Damaged || r.State == Health.Cut || r.State == Health.Fine && r.Inner.Any(i => i.Broken)) A("온전한 것만 꺼내기…", () => Rescue(r), r.Stash.Count > 0 ? BtnKind.Normal : BtnKind.Primary); if (r.State == Health.Missing) A("다시 검사", () => J.Again(new List<CheckRow> { r }), BtnKind.Primary); if (here) { A("확인 값 견주기…", () => Paste(r)); A("확인 값 파일 만들기…", MakeSums); if (Defender.Here) A("Microsoft Defender 로 검사", () => Defend(r)); } } _acts.ResumeLayout();
        }

        // ── 그다음에 할 일 ──
        void Rescue(CheckRow r)
        {
            string dir = Check.RescueDir(r); if (!Ops.CanWrite(Path.GetDirectoryName(dir))) using (var d = new FolderBrowserDialog { Description = I18n.T("꺼낸 파일을 둘 폴더") }) { if (d.ShowDialog(_form) != DialogResult.OK) return; dir = Zip.Unique(Path.Combine(d.SelectedPath, Path.GetFileName(dir))); } OpResult x = null;
            if (!Tools.Work(_form, I18n.F("꺼내기: {0}", r.Name), (p, ct) => x = Check.Rescue(r, dir, p, ct)) || x == null) return; if (x.Files == 0) { Dialogs.Info(_form, "온전한 파일이 하나도 없습니다.", I18n.T("꺼내기")); return; } if (Dialogs.Choose(_form, I18n.F("온전한 파일 {0}개를 새 폴더에 꺼냈습니다.\n{1}", x.Files.ToString("N0"), dir) + (x.Bad.Count > 0 ? "\n\n" + I18n.F("깨진 {0}개는 넣지 않았습니다.", x.Bad.Count) : ""), "폴더 열기", "닫기") == 0) Shell.Show(dir);
        }
        void Password()
        {
            var rows = J.St.Rows.Where(r => r.State == Health.Password && !r.Why.Contains("PackRat 이 풀 수 없")).ToList(); string pw = Dialogs.Input(_form, I18n.F("암호가 필요한 {0}개에 써 볼 암호를 넣으세요. 맞는 파일만 다시 검사합니다. 암호는 저장하지 않습니다.", rows.Count), "", I18n.T("암호 넣기"), true); if (string.IsNullOrEmpty(pw)) return; if (!J.Opt.Passwords.Contains(pw)) J.Opt.Passwords.Insert(0, pw); _for = null; J.Again(rows); Show_(true);
        }
        void Save()
        {
            using (var d = new SaveFileDialog { Title = I18n.T("보고서 저장"), FileName = I18n.T("압축 파일 검사") + " " + DateTime.Now.ToString("yyyy-MM-dd"), Filter = I18n.T("글") + " (*.txt)|*.txt|" + I18n.T("표") + " (*.csv)|*.csv" }) if (d.ShowDialog(_form) == DialogResult.OK) try { File.WriteAllText(d.FileName, d.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Check.Csv(J.St) : Check.Report(J.St), new System.Text.UTF8Encoding(!d.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))); string f = d.FileName; _form.Banner(I18n.T("보고서를 저장했습니다"), ("폴더에서 보기", () => Shell.Reveal(f), true), ("닫기", () => _form.Banner(null), false)); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialogs.Error(_form, ex.Message); }
        }
        void MoveBad()
        {
            var rows = J.St.Rows.Where(r => r.State == Health.Damaged || r.State == Health.Cut).ToList(); using (var d = new FolderBrowserDialog { Description = I18n.F("손상된 {0}개를 옮길 폴더. 지우지는 않습니다", rows.Count) }) { if (d.ShowDialog(_form) != DialogResult.OK) return; var bad = new List<string>(); Tools.Work(_form, I18n.T("옮기기"), (p, ct) => bad = Check.Move(rows, d.SelectedPath)); _for = null; Show_(true); if (bad.Count > 0) Dialogs.Error(_form, I18n.F("{0}개를 옮기지 못했습니다:\n\n{1}", bad.Count, string.Join("\n", bad.Take(8)))); else { string to = d.SelectedPath; _form.Banner(I18n.F("손상된 {0}개를 {1} (으)로 옮겼습니다", rows.Count, to), ("열기", () => Shell.Show(to), true), ("닫기", () => _form.Banner(null), false)); } }
        }
        void Paste(CheckRow r)
        {
            TextBox b = null; int k = Dialogs.Custom(_form, I18n.T("확인 값 견주기"), I18n.T("올린 곳에 적힌 SHA-256 · SHA-1 · MD5 · CRC32 값이나, 확인 값 파일의 글을 그대로 붙여 넣으세요."), new[] { "견주기", "취소" }, d => { b = Tools.Area(d, "", false, 120); d.Body.Controls.Add(L.Text(I18n.T("이름.sha256 · SHA256SUMS · .sfv 가 옆에 있으면 검사할 때 저절로 견줍니다."), true, 510)); }); if (k != 0 || b.Text.Trim().Length == 0) return; if (Sums.Parse(b.Text).Count == 0) { Dialogs.Info(_form, "확인 값을 찾지 못했습니다. CRC32 는 8자, MD5 는 32자, SHA-1 은 40자, SHA-256 은 64자입니다."); return; } string text = b.Text; List<SumHit> h = null; var files = r.Files_.Where(File.Exists).ToList();
            if (!Tools.Work(_form, I18n.T("확인 값 견주기"), (p, ct) => h = Sums.Paste(files, text, p, ct)) || h == null) return; if (h.Count == 0) { Dialogs.Info(_form, "붙여 넣은 값 가운데 이 파일과 맞거나 이름이 같은 것이 없습니다."); return; } r.Sums.RemoveAll(s => s.From == I18n.T("붙여 넣은 값")); r.Sums.AddRange(h); J.Version++; _for = null; Show_(true); bool ok = h.All(s => s.Same == true); if (ok) Dialogs.Info(_form, I18n.T("똑같습니다. 올린 사람이 만든 그 파일입니다.") + "\n\n" + string.Join("\n", h.Select(Sums.Say)), I18n.T("확인 값 견주기")); else Dialogs.Error(_form, I18n.T("다릅니다. 다운로드가 잘못됐거나 다른 파일입니다.") + "\n\n" + string.Join("\n", h.Select(Sums.Say)), I18n.T("확인 값 견주기"));
        }
        void MakeSums()
        {
            var files = Chosen.SelectMany(r => r.Files_).Where(File.Exists).ToList(); if (files.Count == 0) return; int k = Dialogs.Choose(_form, I18n.F("파일 {0}개의 확인 값을 적은 파일을 옆에 만듭니다. 나중에 견주면 한 글자라도 바뀐 것을 알 수 있습니다.", files.Count), "SHA-256", "CRC32 (.sfv)", "MD5", "취소"); if (k < 0 || k > 2) return; var kind = new[] { SumKind.Sha256, SumKind.Crc32, SumKind.Md5 }[k]; string made = null; if (Tools.Work(_form, I18n.T("확인 값 만들기"), (p, ct) => made = Sums.Write(files, kind, null, p, ct)) && made != null) _form.Banner(I18n.F("{0} 만듦", Path.GetFileName(made)), ("폴더에서 보기", () => Shell.Reveal(made), true), ("닫기", () => _form.Banner(null), false));
        }
        void Defend(CheckRow r)
        {
            var s = Defender.Say.Off; string names = ""; if (!Tools.Work(_form, I18n.F("Microsoft Defender: {0}", r.Name), (p, ct) => { p(0, 0, I18n.T("Windows 의 백신으로 살펴보는 중…")); foreach (var f in r.Files_.Where(File.Exists)) { s = Defender.Scan(f, out names, ct); if (s != Defender.Say.Clean) break; } })) return;
            if (s == Defender.Say.Found) Dialogs.Error(_form, I18n.F("Defender 가 위험한 것을 찾았습니다: {0}\n\n이 파일을 열거나 풀지 마세요. PackRat 은 지우거나 옮기지 않았습니다.", names), "Microsoft Defender"); else Dialogs.Info(_form, s == Defender.Say.Clean ? "Defender 가 찾아낸 것이 없습니다. 새로 나온 것은 모를 수 있으니, 보낸 사람을 아는지 함께 확인하세요." : "Defender 로 검사하지 못했습니다. 꺼져 있거나 다른 백신을 쓰는 PC 입니다.", "Microsoft Defender");
        }
    }
}
