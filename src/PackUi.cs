// 압축 세기를 고르는 곳: 세 가지 카드(크기 · 시간 어림) · 자세히 · 성능 테스트 창 (값은 Preset.cs · Bench.cs)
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
    /// <summary>세기 하나를 나타내는 카드. 누르거나 ← → 로 고름</summary>
    sealed class PresetCard : Control
    {
        public readonly Preset Kind; public string Size_ = "", Time = "", Why = ""; bool _on, _hot; public event Action Picked; public bool On { get => _on; set { _on = value; TabStop = value; Invalidate(); } }
        public PresetCard(Preset k, int w, int h) { Kind = k; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true); BackColor = Color.Transparent; base.Size = new Size(w, h); Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.RadioButton; AccessibleName = Presets.Name(k); Margin = new Padding(0, 0, T.Dpi(10), 0); }
        public void Set(string size, string time, string why) { Size_ = size; Time = time; Why = why ?? ""; AccessibleDescription = size + " " + time + " " + why; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hot = true; Invalidate(); base.OnMouseEnter(e); } protected override void OnMouseLeave(EventArgs e) { _hot = false; Invalidate(); base.OnMouseLeave(e); } protected override void OnMouseDown(MouseEventArgs e) { Focus(); Picked?.Invoke(); base.OnMouseDown(e); } protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); } protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); int d = e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Right ? 1 : 0; if (d == 0 || Parent == null) { if (e.KeyCode == Keys.Space) Picked?.Invoke(); return; } var all = Parent.Controls.OfType<PresetCard>().ToList(); int i = all.IndexOf(this) + d; if (i >= 0 && i < all.Count) { all[i].Focus(); all[i].Picked?.Invoke(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var t = T.Cur; var g = e.Graphics; Theme.HQ(g); var r = new RectangleF(1, 1, Width - 3, Height - 3); using (var p = Theme.RoundRect(r, T.Dpi(10))) { using (var b = new SolidBrush(_on ? Color.FromArgb(t.Dark ? 46 : 26, t.Accent) : _hot ? t.Hover : t.Surface)) g.FillPath(b, p); using (var pen = new Pen(_on ? t.Accent : t.Border, _on ? T.Dpi(2) : 1)) g.DrawPath(pen, p); if (Focused) using (var pen = new Pen(t.Accent, 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) using (var q = Theme.RoundRect(new RectangleF(4, 4, Width - 9, Height - 9), T.Dpi(7))) g.DrawPath(pen, q); }
            int x = T.Dpi(14), y = T.Dpi(12), w = Width - T.Dpi(26); var f = TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis; void D(string s, Font font, Color c, ref int at, int lines) { if (s.Length == 0) return; int line = TextRenderer.MeasureText("가g", font).Height, h = Math.Min(lines * line, TextRenderer.MeasureText(g, s, font, new Size(w, 2000), f).Height); TextRenderer.DrawText(g, s, font, new Rectangle(x, at, w, h), c, f); at += h; }
            D(Presets.Name(Kind), t.Header, t.Text, ref y, 1); y += T.Dpi(4); D(Size_, t.Bold, t.Text, ref y, 1); D(Time, t.Font, t.SubText, ref y, 1); y += T.Dpi(5); D(Why.Length > 0 ? Why : Presets.Say(Kind), t.Small, t.SubText, ref y, Math.Max(1, (Height - y - T.Dpi(6)) / Math.Max(1, TextRenderer.MeasureText("가g", t.Small).Height)));
        }
    }

    sealed class PackChoice { public string Ext; public Preset Kind; public int Level; }

    static class PackUi
    {
        internal static readonly string[] LevelNames = { "저장", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        public static bool Ask { get => Kit.GetBool("compress.ask", true); set => Kit.Set("compress.ask", value ? null : (object)false); } public static bool AskMenu { get => Kit.GetBool("compress.ask.menu", false); set => Kit.Set("compress.ask.menu", value ? (object)true : null); }

        /// <summary>'자세히': 고른 세기가 정한 값. 하나라도 바꾸면 '직접 고름'</summary>
        public static Panel Details(Func<string> ext, Func<Preset> kind, Func<int> level, Action<int> own)
        {
            var box = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) }; var c = new TCombo(T.Dpi(110), LevelNames.Cast<object>().ToArray()); var say = L.Text("", true, 560); bool busy = false; c.SelectedIndexChanged += (s, e) => { if (!busy) own(c.SelectedIndex); }; box.Controls.Add(L.Row(L.Text(I18n.T("단계")), c, L.Text(I18n.T("0 은 묶기만, 9 는 가장 세게. 바꾸면 '직접 고름' 이 됩니다"), true, 420))); box.Controls.Add(say);
            void Show() { busy = true; var p = Presets.Of(kind(), ext(), level()); c.SelectedIndex = Math.Max(0, Math.Min(9, p.Level)); busy = false; say.Text = Say(p, ext(), kind()); } box.Tag = (Action)Show; Show(); return box;
        }
        public static string Say(Plan p, string ext, Preset kind)
        {
            var l = new List<string>(); if (kind == Preset.Auto) l.Add(I18n.T(ext == ".zip" ? "파일마다: 이미 압축된 것은 저장, 글은 세게, 나머지는 보통" : "내용을 보고 1~7 사이에서 고름")); if (ext == ".zip") l.Add(I18n.T(p.Level == 0 ? "묶기만" : p.Level <= 2 ? "deflate 빠르게" : p.Kind == Preset.Auto || p.Level <= 6 ? "보통 deflate" : "deflate 를 가장 작게 (어디서나 열림)")); else if (ext == ".7z") l.Add(p.Level == 0 ? I18n.T("묶기만") : I18n.F("LZMA2 · 사전 {0} · 조각 {1}", Kit.Size((p.Level <= 1 ? 1L : p.Level == 2 ? 2 : p.Level <= 4 ? 4 : p.Level <= 6 ? 8 : p.Level == 7 ? 16 : p.Level == 8 ? 32 : 64) << 20), Kit.Size(p.Seg))); else if (ext == ".tar.zst") l.Add(I18n.F("zstd {0}단계", p.Zstd > 0 ? p.Zstd : p.Level <= 1 ? 1 : p.Level >= 9 ? 19 : p.Level * 2) + (p.Long ? " · " + I18n.T("멀리 떨어진 같은 내용까지") : ""));
            int th = ext == ".7z" || ext == ".tar.xz" ? p.Lzma : ext == ".tar.zst" ? p.Zs : ext == ".tar" ? 1 : p.Cores; l.Add(I18n.F("코어 {0}개", th)); if (ext == ".7z" || ext == ".tar.xz") l.Add(I18n.F("메모리 {0} 까지", Kit.Size(th * Plan.Memory(p.Level, p.Seg)))); return string.Join(" · ", l);
        }

        /// <summary>시작하기 전에: 세 가지를 나란히 놓고 크기 · 시간을 어림해 보여 줌. 그만두면 null</summary>
        public static PackChoice Choose(IWin32Window owner, IList<string> files, string ext, Preset kind, int level, Guess.Result demo = null)
        {
            Task work = null; var fm = Tar.Formats(); var pick = new PackChoice { Ext = fm.Any(f => f.ext == ext) ? ext : ".zip", Kind = kind, Level = level }; var cts = new CancellationTokenSource(); var excl = Excl.Parse(Ops.ExcludeText); int k = Dialogs.Custom(owner, I18n.T("압축"), files.Count == 1 ? Look.Show(files[0], 90) : I18n.F("{0}개 항목 · {1}", files.Count, Look.Show(Path.GetDirectoryName(files[0]) ?? "", 70)), new[] { "압축하기", "취소" }, b =>
            {
                var fc = new TCombo(T.Dpi(170), fm.Select(x => (object)x.name).ToArray()) { SelectedIndex = Math.Max(0, fm.FindIndex(x => x.ext == pick.Ext)) }; var total = L.Text(I18n.T("크기를 재는 중…"), true, 400); b.Body.Controls.Add(L.Row(L.Text(I18n.T("형식")), fc, total)); var cards = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, T.Dpi(8), 0, T.Dpi(4)), BackColor = Color.Transparent }; int w = T.Dpi(218), h = T.Fh(166); var l = Presets.Three.Select(p => new PresetCard(p, w, h)).ToList(); foreach (var c in l) cards.Controls.Add(c); b.Body.Controls.Add(cards);
                Panel det = null; Label own = null; det = Details(() => pick.Ext, () => pick.Kind, () => pick.Level, v => { pick.Kind = Preset.Own; pick.Level = v; Mark(); }); det.Visible = pick.Kind == Preset.Own; var more = new TCheck("자세히") { Checked = det.Visible }; own = L.Text("", true, 600); b.Body.Controls.Add(more); b.Body.Controls.Add(det); b.Body.Controls.Add(own); var skip = new TCheck(owner == null ? "다음부터 묻지 않고 바로 (설정에서 다시 켤 수 있음)" : "다음부터 묻지 않고 이대로 바로") { Checked = false }; b.Body.Controls.Add(skip); b.CanClose = r => { if (r == 0 && skip.Checked) { if (owner == null) AskMenu = false; else Ask = false; } return true; };
                void Mark() { foreach (var c in l) c.On = c.Kind == pick.Kind; if (!l.Any(c => c.On)) l[1].TabStop = true; own.Text = pick.Kind == Preset.Own ? I18n.F("직접 고름: {0}단계", pick.Level) : ""; (det.Tag as Action)?.Invoke(); } foreach (var c in l) c.Picked += () => { pick.Kind = c.Kind; Mark(); };
                more.CheckedChanged += (s, e) => { det.Visible = more.Checked; b.FitHeight(); }; void Put(Guess.Row r, Guess.Result res) { var c = l.First(x => x.Kind == r.Kind); c.Set(I18n.F("약 {0}", Kit.Size(r.Size)) + " (" + Math.Min(999, r.Size * 100 / Math.Max(1, res.Bytes)) + "%)", Guess.Span(r.Seconds), r.Why); total.Text = I18n.F("파일 {0}개 · {1}", res.Files.ToString("N0"), Kit.Size(res.Bytes)) + (res.Whole ? "" : " · " + I18n.T("일부를 압축해 보고 어림")); }
                CancellationTokenSource now = null; void Measure() { now?.Cancel(); foreach (var c in l) c.Set(I18n.T("재는 중…"), "", ""); if (demo != null) { foreach (var r in demo.Rows) Put(r, demo); return; } if (pick.Ext == ".rar") { foreach (var c in l) c.Set("", "", ""); total.Text = ""; return; } var mine = now = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); string x = pick.Ext; work = Task.Run(() => { try { var res = Guess.Three(files, x, excl, null, (r, got) => { if (!mine.IsCancellationRequested) try { b.BeginInvoke(new Action(() => { if (!b.IsDisposed && !mine.IsCancellationRequested) Put(r, got); })); } catch (InvalidOperationException) { } }, mine.Token); if (res.Rows.Count == 0 && !mine.IsCancellationRequested) b.BeginInvoke(new Action(() => { foreach (var c in l) c.Set("", "", ""); total.Text = I18n.T("압축할 내용이 없습니다."); })); } catch (OperationCanceledException) { } catch (Exception ex) when (!(ex is OutOfMemoryException)) { Kit.Log("미리 재 보기 실패: " + ex.Message); try { b.BeginInvoke(new Action(() => { foreach (var c in l) if (c.Time.Length == 0) c.Set("", "", ""); total.Text = ""; })); } catch (InvalidOperationException) { } } }); }
                fc.SelectedIndexChanged += (s, e) => { pick.Ext = fm[fc.SelectedIndex].ext; (det.Tag as Action)?.Invoke(); Measure(); }; Mark(); b.Shown += (s, e) => { Measure(); (l.FirstOrDefault(c => c.On) ?? l[1]).Focus(); }; b.FormClosed += (s, e) => cts.Cancel();
            }, 760); cts.Cancel(); try { work?.Wait(5000); } catch (AggregateException) { }   // 임시 파일을 치우고 나서 (그만두면 바로 끝나는 창도 있으므로)
            return k == 0 ? pick : null;
        }

        // ── 성능 테스트 ──
        static BenchResult _last;
        public static void Bench_(Form owner, BenchResult demo = null)
        {
            var cts = new CancellationTokenSource(); bool running = false; CheckOptions gate = null; var res = demo ?? _last; string[] own = null; Dialogs.Custom(owner, I18n.T("성능 테스트"), I18n.T("형식과 세기마다 이 PC 가 얼마나 빨리, 얼마나 작게 압축하는지 재 봅니다. 결과는 '자동' 이 시간을 어림할 때도 씁니다."), new[] { "닫기" }, b =>
            {
                var len = new TSegment(I18n.T("짧게 (15초쯤)"), I18n.T("꼼꼼히 (1분쯤)")); var what = L.Text("", true, 480); void What() => what.Text = own == null ? I18n.T("지어낸 자료로 잽니다 (글 · 소스 · 표 50%, 프로그램 20%, 줄지 않는 것 30%)") : I18n.F("고른 것 {0}개로 잽니다: {1}", own.Length, Look.Show(Path.GetFileName(own[0]), 40)); What(); var files = new TButton("내 파일로…", BtnKind.Normal, ""); files.Click += (s, e) => { var m = new ContextMenuStrip { Renderer = new TMenuRenderer() }; m.Items.Add(I18n.T("파일…"), null, (o, a) => { using (var d = new OpenFileDialog { Multiselect = true }) if (d.ShowDialog(b) == DialogResult.OK) { own = d.FileNames; What(); } }); m.Items.Add(I18n.T("폴더…"), null, (o, a) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(b) == DialogResult.OK) { own = new[] { d.SelectedPath }; What(); } }); m.Items.Add(I18n.T("지어낸 자료"), null, (o, a) => { own = null; What(); }); m.Show(files, new Point(0, files.Height)); };
                b.Body.Controls.Add(L.Row(len, files)); b.Body.Controls.Add(what); var go = new TButton("시작", BtnKind.Primary, ""); var pause = new TButton("잠깐 멈춤", BtnKind.Normal, "") { Enabled = false }; var copy = new TButton("표 복사", BtnKind.Normal, ""); var save = new TButton("저장…", BtnKind.Normal, ""); b.Body.Controls.Add(L.Row(go, pause, copy, save)); var bar = new TProgress(700); var say = L.Text("", true, 700); b.Body.Controls.Add(say); b.Body.Controls.Add(bar);
                var list = new TList { Size = new Size(T.Dpi(790), T.Dpi(318)), Sortable = true, FillLast = true }; list.Col("형식", 90).Col("세기", 110).Col("압축", 110, 1).Col("풀기", 110, 1).Col("크기", 90, 1).Col("코어", 70, 1).Col("메모리", 110, 1); list.SetRowHeight(25); b.Body.Controls.Add(list); var best = L.Text("", false, 790); b.Body.Controls.Add(best);
                void Show() { list.SetRows((res?.Rows ?? new List<BenchRow>()).Select(r => new TRow(r, Bench.Cells(r)) { Fore = res != null && r == res.Fair && !running ? T.Cur.Good : (Color?)null }.K(r.Name, (int)r.Kind, r.Pack, r.Unpack, r.Percent, r.Cores, r.Memory))); copy.Enabled = save.Enabled = !running && res != null && res.Rows.Count > 0; go.Text = I18n.T(running ? "그만" : "시작"); go.Fit(); pause.Enabled = running; files.Enabled = len.Enabled = !running; bar.Visible = running; best.Text = running || res == null || res.Rows.Count == 0 ? "" : Bench.Best(res) + (Bench.Warn(res).Count > 0 ? "\n" + string.Join("\n", Bench.Warn(res)) : ""); }
                go.Click += (s, e) =>
                {
                    if (running) { cts.Cancel(); gate?.Pause(false); return; } double busy = Machine.Busy(300); var w = new List<string>(); if (busy > .35) w.Add(I18n.F("지금 PC 가 바쁩니다 (프로세서 {0}%).", (int)(busy * 100))); if (Machine.OnBattery) w.Add(I18n.T("배터리로 돌고 있습니다.")); if (w.Count > 0 && !Dialogs.Confirm(b, string.Join(" ", w) + " " + I18n.T("실제보다 느리게 나올 수 있습니다. 그래도 잴까요?"), "재기", "나중에")) return; cts = new CancellationTokenSource(); gate = new CheckOptions(); running = true; res = new BenchResult(); bool big = len.SelectedIndex == 1; var files_ = own; var ct = cts.Token; var g = gate; bar.Value = 0; Show(); Interlocked.Increment(ref Ops.Busy); void Ui(Action a) { try { b.BeginInvoke(a); } catch (InvalidOperationException) { } }
                    Ops.Go(() => { BenchResult got = null; string err = null; try { got = Bench.Run(big, files_, g, (p, m, row) => Ui(() => { if (b.IsDisposed || !running) return; bar.Value = p; say.Text = I18n.T(m); if (row != null) { res.Rows.Add(row); Show(); } }), ct); } catch (OperationCanceledException) { } catch (Exception ex) { err = ex.GetBaseException().Message; Kit.Log("성능 테스트 실패: " + ex); } finally { Interlocked.Decrement(ref Ops.Busy); } Ui(() => { running = false; pause.Text = I18n.T("잠깐 멈춤"); say.Text = err != null ? I18n.T(err) : got == null ? I18n.T("그만뒀습니다. 임시 자료는 지웠습니다.") : I18n.F("{0}초 걸렸습니다. 임시 자료는 지웠습니다.", got.Seconds.ToString("0")); if (got != null) { _last = res = got; if (!got.Own) Bench.Keep(got); } if (!b.IsDisposed) Show(); }); });
                };
                pause.Click += (s, e) => { bool on = gate != null && gate.Go.IsSet; gate?.Pause(on); pause.Text = I18n.T(on ? "계속" : "잠깐 멈춤"); pause.Fit(); }; copy.Click += (s, e) => { try { Clipboard.SetText(Bench.Text(res)); say.Text = I18n.T("표를 복사했습니다"); } catch (System.Runtime.InteropServices.ExternalException) { } }; save.Click += (s, e) => { using (var d = new SaveFileDialog { FileName = I18n.T("PackRat 성능 테스트") + " " + DateTime.Now.ToString("yyyy-MM-dd"), Filter = I18n.T("글") + " (*.txt)|*.txt|" + I18n.T("표") + " (*.csv)|*.csv" }) if (d.ShowDialog(b) == DialogResult.OK) try { File.WriteAllText(d.FileName, d.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Bench.Csv(res) : Bench.Text(res)); say.Text = I18n.T("저장했습니다"); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialogs.Error(b, ex.Message); } }; b.FormClosed += (s, e) => { cts.Cancel(); gate?.Pause(false); }; Show();
            }, 850);
        }
    }
}
