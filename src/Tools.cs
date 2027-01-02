// 1.12.0 의 창: 나눠 두기 · 조각 모으기 · 비교 · 미리 재 보기 · 메모 · 이름 바꾸기 (하는 일은 Stash.cs · Compare.cs · Zip.cs)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    static class Tools
    {
        static Prog Say(Action<double, string> pr) { var last = DateTime.MinValue; return (d, t, cur) => { var n = DateTime.Now; if ((n - last).TotalMilliseconds < 80) return; last = n; pr(t > 0 ? Math.Min(1, d / (double)t) : -1, Look.Show(cur, 90)); }; }
        /// <summary>진행 창과 함께. 취소 · 실패(알림은 이미 함) = false</summary>
        internal static bool Work(IWin32Window owner, string title, Action<Prog, System.Threading.CancellationToken> f)
        {
            System.Threading.Interlocked.Increment(ref Ops.Busy); try { using (Labs.Quiet()) return Dialogs.Progress(owner, title, async (pr, ct) => { pr(0, "준비 중…"); await Ops.Go(() => f(Say(pr), ct)); }); } finally { System.Threading.Interlocked.Decrement(ref Ops.Busy); }
        }
        static Label Line(string s, bool sub = false) => L.Text(s, sub, 600);

        // ── 나눠 두기 ──
        public static void Split(Form owner, string file, string place = null)
        {
            if (file == null) using (var d = new OpenFileDialog { Title = I18n.T("나눌 파일 (폴더는 먼저 압축하세요)") }) { if (d.ShowDialog(owner) != DialogResult.OK) return; file = d.FileName; }
            long size = new FileInfo(file).Length; if (size == 0) { Dialogs.Info(owner, "빈 파일은 나눌 수 없습니다."); return; } var dirs = new List<string> { place ?? Path.Combine(Path.GetDirectoryName(file), Path.GetFileName(file) + " " + I18n.T("조각")) }; bool own = false; var opts = Enumerable.Range(2, 11).Concat(new[] { 16, 24, 32 }).ToArray(); TCombo n = null, lose = null; int N() => opts[Math.Max(0, n.SelectedIndex)]; int M() => Math.Max(0, lose.SelectedIndex);
            int k = Dialogs.Custom(owner, I18n.T("나눠 두기"), I18n.F("'{0}' 을(를) 조각으로 나눠 여러 곳에 둡니다. 조각 몇 개를 잃거나 상해도 나머지로 똑같이 되살립니다.", Path.GetFileName(file)), new[] { "나누기", "취소" }, b =>
            {
                n = new TCombo(T.Dpi(120), opts.Select(x => (object)I18n.F("{0}개", x)).ToArray()) { SelectedIndex = 3 }; lose = new TCombo(T.Dpi(120), Lose(5)) { SelectedIndex = 2 }; var sum = Line(""); var list = Line("", true);
                void Show() { int a = N(), m = M(); sum.Text = I18n.F("{0}개 가운데 아무거나 {1}개만 있으면 됩니다 · 조각 하나 {2} · 모두 {3}", a, a - m, Kit.Size(size / (a - m)), Kit.Size(size / (a - m) * a)) + (m == 0 ? "\n" + I18n.T("하나라도 잃으면 되살릴 수 없습니다.") : ""); list.Text = I18n.T("둘 곳") + ": " + string.Join("  ·  ", dirs); }
                n.SelectedIndexChanged += (s, e) => { int m = M(); lose.Items.Clear(); lose.Items.AddRange(Lose(N())); lose.SelectedIndex = Math.Min(m, N() - 1); lose.Invalidate(); Show(); }; lose.SelectedIndexChanged += (s, e) => Show();
                b.Body.Controls.Add(L.Row(Line("조각 수"), n, Line("   " + I18n.T("잃어도 되는 수")), lose)); b.Body.Controls.Add(sum); b.Body.Controls.Add(list);
                var add = new TButton("둘 곳 고르기…", BtnKind.Normal, ""); add.Click += (s, e) => { using (var d = new FolderBrowserDialog { Description = I18n.T("조각을 둘 폴더. 여러 번 고르면 조각을 차례로 나눠 놓습니다") }) if (d.ShowDialog(b) == DialogResult.OK) { if (!own) dirs.Clear(); own = true; if (!dirs.Contains(d.SelectedPath, StringComparer.OrdinalIgnoreCase)) dirs.Add(d.SelectedPath); Show(); } };
                b.Body.Controls.Add(L.Row(add, Line("USB · 다른 드라이브 · 클라우드 폴더를 여러 개 더할 수 있습니다", true))); b.Body.Controls.Add(Line("조각은 암호가 아닙니다. 조각 하나에서도 내용 일부가 보일 수 있으니, 비밀은 암호 ZIP 으로 만든 뒤 나누세요.", true)); Show();
            }, 640);
            if (k != 0) return; int all = N(), lost = M(); List<Piece> ps = null; if (!Work(owner, I18n.F("나누기: {0}", Path.GetFileName(file)), (p, ct) => ps = Stash.Split(file, dirs, all - lost, lost, p, ct)) || ps == null) return;
            if (Dialogs.Choose(owner, I18n.F("조각 {0}개를 만들고 모두 다시 읽어 확인했습니다. {1}개만 있으면 되살립니다.\n\n서로 다른 곳(USB · 다른 PC · 클라우드)에 옮겨 두세요. 되살릴 때는 조각 하나를 PackRat 에 끌어다 놓으면 됩니다.", all, all - lost), "폴더 열기", "닫기") == 0) foreach (var d in dirs.Take(4)) Shell.Show(d);
        }
        static object[] Lose(int n) => Enumerable.Range(0, n).Select(i => (object)I18n.F("{0}개", i)).ToArray();

        // ── 조각 모으기 ──
        public static string Gather(Form owner, IList<string> files)
        {
            if (files == null) using (var d = new OpenFileDialog { Multiselect = true, Title = I18n.T("조각 고르기 (같은 폴더의 조각은 저절로 찾음)"), Filter = I18n.T("PackRat 조각") + "|*" + Stash.Ext + "|" + I18n.T("모든 파일") + "|*.*" }) { if (d.ShowDialog(owner) != DialogResult.OK) return null; files = d.FileNames; }
            var places = files.ToList();
            while (true)
            {
                var ps = Stash.Find(places); if (ps.Count == 0) { Dialogs.Error(owner, "PackRat 조각이 아니거나 머리가 상한 파일입니다."); return null; } var z = ps[0]; int all = z.K + z.M; bool enough = ps.Count >= z.K; string name = Look.Show(z.Name, 120), dir = Path.GetDirectoryName(Path.GetFullPath(z.File));
                string text = I18n.F("'{0}' · {1} · {2}", name, Kit.Size(z.Size), z.Time.ToString("yyyy-MM-dd HH:mm")) + "\n\n" + I18n.F("조각 {0}개 가운데 {1}개를 찾았습니다 (번호 {2}). {3}개가 있으면 됩니다.", all, ps.Count, string.Join(" · ", ps.Select(p => p.Index + 1)), z.K) + (enough ? "" : "\n" + I18n.F("{0}개를 더 찾아야 합니다.", z.K - ps.Count));
                var bs = new List<string>(); if (enough) bs.Add("되살리기"); bs.Add("더 찾기…"); if (enough) bs.Add("검사 · 채우기"); bs.Add("취소"); int k = Dialogs.Custom(owner, I18n.T("조각 모으기"), text, bs.ToArray(), b => { }, 560); string what = k < 0 ? "취소" : bs[k];
                if (what == "취소") return null;
                if (what == "더 찾기…") { using (var d = new FolderBrowserDialog { Description = I18n.T("조각이 있는 폴더") }) if (d.ShowDialog(owner) == DialogResult.OK) places.Add(d.SelectedPath); continue; }
                if (what == "되살리기") { OpResult r = null; if (!Work(owner, I18n.F("되살리기: {0}", name), (p, ct) => r = Stash.Join(ps, dir, p, ct)) || r == null) continue; if (r.Notes.Count > 0) Dialogs.Info(owner, string.Join("\n", r.Notes) + "\n\n" + I18n.T("상한 조각은 '검사 · 채우기' 로 다시 만들 수 있습니다."), I18n.T("조각 모으기")); return r.Output; }
                if (!Work(owner, I18n.F("검사: {0}", name), (p, ct) => Stash.Check(ps, p, ct))) continue; int bad = ps.Count(p => p.Bad > 0), need = all - ps.Count + bad; if (need == 0) { Dialogs.Info(owner, I18n.F("조각 {0}개가 모두 온전합니다.", all), I18n.T("검사")); continue; }
                if (!Dialogs.Confirm(owner, I18n.F("없는 조각 {0}개, 상한 조각 {1}개입니다. 나머지로 다시 만들까요? 만든 조각은 {2} 에 둡니다.", all - ps.Count, bad, dir), "다시 만들기", "취소")) continue; List<string> made = null; if (Work(owner, I18n.F("조각 만들기: {0}", name), (p, ct) => made = Stash.Refill(ps, dir, p, ct)) && made != null) Dialogs.Info(owner, I18n.F("조각 {0}개를 다시 만들었습니다.", made.Count), I18n.T("조각 모으기"));
            }
        }

        // ── 비교 ──
        static string PickSide(Form owner, string title, string have)
        {
            int k = Dialogs.Choose(owner, (have != null ? I18n.F("'{0}' 을(를) 무엇과 비교할까요?", Path.GetFileName(have)) : I18n.T(title)) + "\n\n" + I18n.T("이름 · 크기 · 내용을 견주기만 하고 아무것도 고치지 않습니다."), "압축 파일…", "폴더…", "취소");
            if (k == 0) using (var d = new OpenFileDialog { Title = I18n.T("비교할 압축 파일"), Filter = I18n.T("압축 파일") + "|" + string.Join(";", Archive.OpenExts.Select(e => "*" + e)) + "|" + I18n.T("모든 파일") + "|*.*" }) return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            if (k == 1) using (var d = new FolderBrowserDialog { Description = I18n.T("비교할 폴더") }) return d.ShowDialog(owner) == DialogResult.OK ? d.SelectedPath : null; return null;
        }
        public static void CompareUi(Form owner, Arc a)
        {
            string left = a?.Path ?? PickSide(owner, "비교할 첫 번째를 고르세요 (왼쪽)", null); if (left == null) return; string right = PickSide(owner, null, left); if (right == null) return;
            if (a == null && !Directory.Exists(left) && (a = Ops.OpenUi(owner, left)) == null) return; Arc b = null; if (!Directory.Exists(right) && (b = Ops.OpenUi(owner, right)) == null) return; DiffResult r = null;
            if (!Work(owner, I18n.T("비교"), (p, ct) => r = Compare.Run(a, left, b, right, p, ct)) || r == null) return; Result(owner, left, right, r);
        }
        internal static void Result(Form owner, string left, string right, DiffResult r)
        {
            string head = I18n.F("왼쪽: {0}\n오른쪽: {1}", left, right) + "\n\n" + Compare.Summary(r) + (r.Errors.Count > 0 ? "\n" + string.Join("\n", r.Errors.Take(4).Select(e => "! " + Look.Show(e, 200))) : ""); if (r.Equal) { Dialogs.Info(owner, head, I18n.T("비교")); return; }
            Dialogs.Custom(owner, I18n.T("비교"), head, new[] { "닫기" }, b =>
            {
                var list = new TList { Sortable = true, Size = new Size(T.Dpi(790), T.Dpi(340)) }; list.Col("결과", 90).Col("이름", 300).Col("왼쪽", 90, 1).Col("오른쪽", 90, 1).Col("수정한 날짜", 150); list.SetRowHeight(26); var t = T.Cur; bool same = false;
                void Fill() => list.SetRows(r.Rows.Where(x => same || x.Kind != DiffKind.Same).Take(20000).Select(x => new TRow(x, Compare.Word(x.Kind), Look.Show(x.Name), x.SizeA < 0 ? "–" : Kit.Size(x.SizeA), x.SizeB < 0 ? "–" : Kit.Size(x.SizeB), When(x)) { Fore = x.Kind == DiffKind.Same ? t.SubText : (Color?)null }.K((int)x.Kind, x.Name.ToLowerInvariant(), x.SizeA, x.SizeB, x.TimeA)));
                Fill(); b.Body.Controls.Add(list); var c = new TCheck("같은 파일도 보기"); c.CheckedChanged += (s, e) => { same = c.Checked; Fill(); }; b.Body.Controls.Add(c);
            }, 850);
        }
        static string When(DiffRow x) { string D(DateTime d) => d == default ? "–" : d.ToString("yy-MM-dd HH:mm"); return x.SizeA < 0 ? D(x.TimeB) : x.SizeB < 0 || x.Kind == DiffKind.Same ? D(x.TimeA) : x.TimeA > x.TimeB ? I18n.T("왼쪽이 새것") : x.TimeB > x.TimeA ? I18n.T("오른쪽이 새것") : D(x.TimeA); }

        // ── 미리 재 보기 ──
        /// <summary>형식을 골라 압축하겠다고 하면 그 확장자, 아니면 null</summary>
        public static string GuessUi(Form owner, IList<string> paths, Plan level)
        {
            Guess.Result r = null; if (!Work(owner, I18n.T("미리 재 보기"), (p, ct) => r = Guess.Run(paths, level, Excl.Parse(Ops.ExcludeText), (d, n) => p((long)(d * 1000), 1000, I18n.F("{0} (으)로 압축해 보는 중…", n)), ct)) || r == null) return null; return Pick(owner, r);
        }
        internal static string Pick(Form owner, Guess.Result r)
        {
            if (r.Rows.Count == 0) { Dialogs.Info(owner, "압축할 내용이 없습니다."); return null; } var checks = new List<TCheck>(); long min = r.Rows.Min(x => x.Size); string cur = Kit.Get("format", ".zip");
            int k = Dialogs.Custom(owner, I18n.T("미리 재 보기"), I18n.F("파일 {0}개 · {1} 가운데 {2} 을(를) 압축해 보고 어림했습니다. 실제와 다를 수 있습니다.", r.Files.ToString("N0"), Kit.Size(r.Bytes), Kit.Size(r.Sampled)), new[] { "이 형식으로 압축", "닫기" }, b =>
            {
                foreach (var x in r.Rows) { var c = new TCheck(I18n.F("{0} — {1} ({2}% 줄어듦) · {3}", x.Name, Kit.Size(x.Size), Math.Max(0, 100 - x.Size * 100 / Math.Max(1, r.Bytes)), Guess.Span(x.Seconds)) + (x.Size == min ? "  ·  " + I18n.T("가장 작음") : ""), true, "guess") { Checked = x.Ext == cur, Tag = x.Ext }; checks.Add(c); b.Body.Controls.Add(c); } if (!checks.Any(c => c.Checked)) checks[0].Checked = true;
            });
            return k == 0 ? checks.FirstOrDefault(c => c.Checked)?.Tag as string : null;
        }

        /// <summary>여러 줄 글 칸</summary>
        internal static TextBox Area(Dialogs.Box b, string text, bool read, int h)
        {
            var c = T.Cur; var box = new Panel { Size = new Size(T.Dpi(510), T.Dpi(h)), BackColor = c.InputBorder, Padding = new Padding(1) }; var t = new TextBox { Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = c.Surface, ForeColor = c.Text, Font = c.Font, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Text = text, ReadOnly = read, MaxLength = 400000 }; box.Controls.Add(t); t.HandleCreated += (s, e) => { try { MainForm.SetWindowTheme(t.Handle, c.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch (EntryPointNotFoundException) { } }; b.Body.Controls.Add(box); b.Shown += (s, e) => t.Focus(); return t;
        }

        // ── 메모 · 이름 ──
        public static bool NoteUi(Form owner, string zip, bool can)
        {
            string was; try { was = Zip.Note(zip); } catch (Exception ex) { Dialogs.Error(owner, ex.GetBaseException().Message); return false; } was = was.Replace("\r\n", "\n").Replace("\n", "\r\n"); TextBox t = null;
            int k = Dialogs.Custom(owner, I18n.T("메모"), I18n.T(can ? "ZIP 안에 함께 적히는 글입니다. 다른 압축 프로그램에서도 보입니다. 암호가 걸리지 않으니 비밀은 적지 마세요." : "이 압축 파일의 메모는 볼 수만 있습니다."), can ? new[] { "메모 저장", "취소" } : new[] { "닫기" }, b => { var c = T.Cur; var box = new Panel { Size = new Size(T.Dpi(510), T.Dpi(170)), BackColor = c.InputBorder, Padding = new Padding(1) }; t = new TextBox { Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = c.Surface, ForeColor = c.Text, Font = c.Font, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Text = was, ReadOnly = !can, MaxLength = 20000 }; box.Controls.Add(t); t.HandleCreated += (s, e) => { try { MainForm.SetWindowTheme(t.Handle, c.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch (EntryPointNotFoundException) { } }; b.Body.Controls.Add(box); b.Shown += (s, e) => { t.Focus(); t.Select(t.TextLength, 0); }; });
            if (!can || k != 0 || t.Text == was) return false; string now = t.Text; return Work(owner, I18n.T("메모"), (p, ct) => Zip.Update(zip, null, null, null, Level.Normal, p, ct, 0, null, null, null, now));
        }
        /// <summary>새 이름을 물어 ZIP 안에서 바꿈. 바꾼 이름 (취소 · 실패 = null)</summary>
        public static string RenameUi(Form owner, string zip, string entry)
        {
            entry = entry.TrimEnd('/'); int i = entry.LastIndexOf('/'); string dir = entry.Substring(0, i + 1), leaf = entry.Substring(i + 1), to = leaf, say = I18n.T("새 이름을 적어 주세요. 앞에 폴더를 적으면 그 폴더로 옮깁니다 (예: 문서/새 이름.txt).");
            while (true)
            {
                to = Dialogs.Input(owner, say, to, I18n.F("이름 바꾸기: {0}", Look.Show(leaf, 60))); if (to == null) return null; to = to.Trim().Replace('\\', '/'); if (to == leaf) return null; if (Zip.GoodName(to) is string why) { say = why; continue; } string full = to.Contains("/") ? to.Trim('/') : dir + to;
                return Work(owner, I18n.F("이름 바꾸기: {0}", Path.GetFileName(zip)), (p, ct) => Zip.Update(zip, null, null, null, Level.Normal, p, ct, 0, null, null, new Dictionary<string, string> { [entry] = full })) ? full : null;
            }
        }
    }
}
