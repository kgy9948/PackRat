// 1.12.0 의 창: 나눠 두기 · 조각 모으기 · 비교 · 미리 재 보기 · 메모 · 이름 바꾸기 (Windows 판: ../src/Tools.cs, 하는 일은 ../src/Stash.cs · Compare.cs · Zip.cs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    static class Tools
    {
        static Prog Say(Action<double, string> pr) { long last = 0; return (d, t, cur) => { long n = Environment.TickCount64; if (n - Interlocked.Read(ref last) < 80) return; Interlocked.Exchange(ref last, n); pr(t > 0 ? Math.Min(1, d / (double)t) : -1, Look.Show(cur, 90)); }; }
        /// <summary>진행 창과 함께. 취소 · 실패(알림은 이미 함) = false</summary>
        internal static async Task<bool> Work(Visual owner, string title, Action<Prog, CancellationToken> f) { Interlocked.Increment(ref Ops.Busy); try { return await Dialogs.Progress(owner, title, async (pr, ct) => await Task.Run(() => f(Say(pr), ct))); } finally { Interlocked.Decrement(ref Ops.Busy); } }

        // ── 나눠 두기 ──
        public static async Task Split(Visual owner, string file)
        {
            file ??= (await Files.Open(owner, "나눌 파일 (폴더는 먼저 압축하세요)"))?.FirstOrDefault(); if (file == null) return; long size = new FileInfo(file).Length; if (size == 0) { await Dialogs.Info(owner, "빈 파일은 나눌 수 없습니다."); return; }
            var dirs = new List<string> { Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFileName(file) + " " + I18n.T("조각")) }; bool own = false; var opts = Enumerable.Range(2, 11).Concat(new[] { 16, 24, 32 }).ToArray(); int all = 5, lost = 2;
            int k = await Dialogs.Custom(owner, "나눠 두기", I18n.F("'{0}' 을(를) 조각으로 나눠 여러 곳에 둡니다. 조각 몇 개를 잃거나 상해도 나머지로 똑같이 되살립니다.", Path.GetFileName(file)), new[] { "나누기", "취소" }, b =>
            {
                TCombo Lose() { var c = new TCombo(110, Enumerable.Range(0, all).Select(i => (object)I18n.F("{0}개", i)).ToArray()) { SelectedIndex = lost = Math.Min(lost, all - 1) }; return c; }
                var n = new TCombo(110, opts.Select(x => (object)I18n.F("{0}개", x)).ToArray()) { SelectedIndex = Array.IndexOf(opts, all) }; var hold = new Border(); var sum = L.Text(""); var list = L.Text("", true);
                void Show() { sum.Text = I18n.F("{0}개 가운데 아무거나 {1}개만 있으면 됩니다 · 조각 하나 {2} · 모두 {3}", all, all - lost, Kit.Size(size / (all - lost)), Kit.Size(size / (all - lost) * all)) + (lost == 0 ? "\n" + I18n.T("하나라도 잃으면 되살릴 수 없습니다.") : ""); list.Text = I18n.T("둘 곳") + ": " + string.Join("  ·  ", dirs.Select(KitWindow.Tilde)); }
                void Fresh() { var c = Lose(); c.SelectedIndexChanged += (s, e) => { if (c.SelectedIndex >= 0) lost = c.SelectedIndex; Show(); }; hold.Child = c; Show(); } n.SelectedIndexChanged += (s, e) => { if (n.SelectedIndex < 0) return; all = opts[n.SelectedIndex]; Fresh(); }; Fresh();
                var add = new TButton("둘 곳 고르기…", BtnKind.Normal, "folder", async () => { var d = await Files.Folder(owner, "조각을 둘 폴더. 여러 번 고르면 조각을 차례로 나눠 놓습니다"); if (d == null) return; if (!own) dirs.Clear(); own = true; if (!dirs.Contains(d)) dirs.Add(d); Show(); });
                foreach (var c in new Control[] { L.Row(L.Text("조각 수"), n, L.Text("잃어도 되는 수"), hold), sum, list, add, L.Text("USB · 다른 드라이브 · 클라우드 폴더를 여러 개 더할 수 있습니다", true), L.Text("조각은 암호가 아닙니다. 조각 하나에서도 내용 일부가 보일 수 있으니, 비밀은 암호 ZIP 으로 만든 뒤 나누세요.", true) }) b.Body.Children.Add(c);
            });
            if (k != 0 || !await Work(owner, I18n.F("나누기: {0}", Path.GetFileName(file)), (p, ct) => Stash.Split(file, dirs, all - lost, lost, p, ct))) return;
            if (await Dialogs.Choose(owner, I18n.F("조각 {0}개를 만들고 모두 다시 읽어 확인했습니다. {1}개만 있으면 되살립니다.\n\n서로 다른 곳(USB · 다른 PC · 클라우드)에 옮겨 두세요. 되살릴 때는 조각 하나를 PackRat 에 끌어다 놓으면 됩니다.", all, all - lost), "폴더 열기", "닫기") == 0) foreach (var d in dirs.Take(4)) Kit.Open(d);
        }

        // ── 조각 모으기 ──
        public static async Task<string> Gather(Visual owner, IList<string> files)
        {
            files ??= await Files.Open(owner, "조각 고르기 (같은 폴더의 조각은 저절로 찾음)", true, null, ("PackRat 조각", new[] { "*" + Stash.Ext }), ("모든 파일", new[] { "*" })); if (files == null || files.Count == 0) return null; var places = files.ToList();
            while (true)
            {
                var ps = await Task.Run(() => Stash.Find(places)); if (ps.Count == 0) { await Dialogs.Error(owner, "PackRat 조각이 아니거나 머리가 상한 파일입니다."); return null; } var z = ps[0]; int all = z.K + z.M; bool enough = ps.Count >= z.K; string name = Look.Show(z.Name, 120), dir = Path.GetDirectoryName(Path.GetFullPath(z.File));
                string text = I18n.F("'{0}' · {1} · {2}", name, Kit.Size(z.Size), z.Time.ToString("yyyy-MM-dd HH:mm")) + "\n\n" + I18n.F("조각 {0}개 가운데 {1}개를 찾았습니다 (번호 {2}). {3}개가 있으면 됩니다.", all, ps.Count, string.Join(" · ", ps.Select(p => p.Index + 1)), z.K) + (enough ? "" : "\n" + I18n.F("{0}개를 더 찾아야 합니다.", z.K - ps.Count));
                var bs = new List<string>(); if (enough) bs.Add("되살리기"); bs.Add("더 찾기…"); if (enough) bs.Add("검사 · 채우기"); bs.Add("취소"); int k = await Dialogs.Choose(owner, text, bs.ToArray()); string what = k < 0 ? "취소" : bs[k]; if (what == "취소") return null;
                if (what == "더 찾기…") { if (await Files.Folder(owner, "조각이 있는 폴더") is { } d) places.Add(d); continue; } if (!Ops.CanWrite(dir)) { dir = await Files.Folder(owner, "풀 폴더", Kit.Home); if (dir == null) continue; }
                if (what == "되살리기") { OpResult r = null; if (!await Work(owner, I18n.F("되살리기: {0}", name), (p, ct) => r = Stash.Join(ps, dir, p, ct)) || r == null) continue; if (r.Notes.Count > 0) await Dialogs.Info(owner, string.Join("\n", r.Notes) + "\n\n" + I18n.T("상한 조각은 '검사 · 채우기' 로 다시 만들 수 있습니다."), "조각 모으기"); return r.Output; }
                if (!await Work(owner, I18n.F("검사: {0}", name), (p, ct) => Stash.Check(ps, p, ct))) continue; int bad = ps.Count(p => p.Bad > 0); if (ps.Count == all && bad == 0) { await Dialogs.Info(owner, I18n.F("조각 {0}개가 모두 온전합니다.", all), "검사"); continue; }
                if (!await Dialogs.Confirm(owner, I18n.F("없는 조각 {0}개, 상한 조각 {1}개입니다. 나머지로 다시 만들까요? 만든 조각은 {2} 에 둡니다.", all - ps.Count, bad, KitWindow.Tilde(dir)), "다시 만들기")) continue; List<string> made = null; if (await Work(owner, I18n.F("조각 만들기: {0}", name), (p, ct) => made = Stash.Refill(ps, dir, p, ct)) && made != null) await Dialogs.Info(owner, I18n.F("조각 {0}개를 다시 만들었습니다.", made.Count), "조각 모으기");
            }
        }

        // ── 비교 ──
        static async Task<string> PickSide(Visual owner, string title, string have)
        {
            int k = await Dialogs.Choose(owner, (have != null ? I18n.F("'{0}' 을(를) 무엇과 비교할까요?", Path.GetFileName(have)) : I18n.T(title)) + "\n\n" + I18n.T("이름 · 크기 · 내용을 견주기만 하고 아무것도 고치지 않습니다."), "압축 파일…", "폴더…", "취소");
            if (k == 0) return (await Files.Open(owner, "비교할 압축 파일", false, null, ("압축 파일", Archive.OpenExts.SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToArray()), ("모든 파일", new[] { "*" })))?.FirstOrDefault(); return k == 1 ? await Files.Folder(owner, "비교할 폴더") : null;
        }
        public static async Task CompareUi(Visual owner, Arc a)
        {
            string left = a?.Path ?? await PickSide(owner, "비교할 첫 번째를 고르세요 (왼쪽)", null); if (left == null) return; string right = await PickSide(owner, null, left); if (right == null) return;
            if (a == null && !Directory.Exists(left) && (a = await Ops.Open(owner, left)) == null) return; Arc b = null; if (!Directory.Exists(right) && (b = await Ops.Open(owner, right)) == null) return; DiffResult r = null; if (await Work(owner, I18n.T("비교"), (p, ct) => r = Compare.Run(a, left, b, right, p, ct)) && r != null) await Result(owner, left, right, r);
        }
        internal static Task Result(Visual owner, string left, string right, DiffResult r)
        {
            string head = I18n.F("왼쪽: {0}\n오른쪽: {1}", KitWindow.Tilde(left), KitWindow.Tilde(right)) + "\n\n" + Compare.Summary(r) + (r.Errors.Count > 0 ? "\n" + string.Join("\n", r.Errors.Take(4).Select(e => "! " + Look.Show(e, 200))) : ""); if (r.Equal) return Dialogs.Info(owner, head, "비교");
            return Dialogs.Custom(owner, "비교", head, new[] { "닫기" }, b =>
            {
                var list = new TList { Height = 330 }; list.Col("결과", 90).Col("이름", 270).Col("왼쪽", 84, 1).Col("오른쪽", 84, 1).Col("수정한 날짜", 130); bool same = false;
                void Fill() => list.SetRows(r.Rows.Where(x => same || x.Kind != DiffKind.Same).Take(20000).Select(x => new TRow(x, Compare.Word(x.Kind), Look.Show(x.Name), x.SizeA < 0 ? "–" : Kit.Size(x.SizeA), x.SizeB < 0 ? "–" : Kit.Size(x.SizeB), When(x)).K((int)x.Kind, x.Name.ToLowerInvariant(), x.SizeA, x.SizeB, x.TimeA)));
                Fill(); b.Body.Children.Add(list); var c = new TCheck("같은 파일도 보기"); c.CheckedChanged += (s, e) => { same = c.Checked; Fill(); }; b.Body.Children.Add(c);
            }, 760);
        }
        static string When(DiffRow x) { string D(DateTime d) => d == default ? "–" : d.ToString("yy-MM-dd HH:mm"); return x.SizeA < 0 ? D(x.TimeB) : x.SizeB < 0 || x.Kind == DiffKind.Same ? D(x.TimeA) : x.TimeA > x.TimeB ? I18n.T("왼쪽이 새것") : x.TimeB > x.TimeA ? I18n.T("오른쪽이 새것") : D(x.TimeA); }

        // ── 미리 재 보기 ──
        public static async Task<string> GuessUi(Visual owner, IList<string> paths, Plan level) { Guess.Result r = null; return await Work(owner, I18n.T("미리 재 보기"), (p, ct) => r = Guess.Run(paths, level, Excl.Parse(Ops.ExcludeText), (d, n) => p((long)(d * 1000), 1000, I18n.F("{0} (으)로 압축해 보는 중…", n)), ct)) && r != null ? await Pick(owner, r) : null; }
        internal static async Task<string> Pick(Visual owner, Guess.Result r)
        {
            if (r.Rows.Count == 0) { await Dialogs.Info(owner, "압축할 내용이 없습니다."); return null; } var checks = new List<(TCheck c, string ext)>(); long min = r.Rows.Min(x => x.Size); string cur = Kit.Get("format", ".zip");
            int k = await Dialogs.Custom(owner, "미리 재 보기", I18n.F("파일 {0}개 · {1} 가운데 {2} 을(를) 압축해 보고 어림했습니다. 실제와 다를 수 있습니다.", r.Files.ToString("N0"), Kit.Size(r.Bytes), Kit.Size(r.Sampled)), new[] { "이 형식으로 압축", "닫기" }, b =>
            {
                foreach (var x in r.Rows) { var c = new TCheck(I18n.F("{0} — {1} ({2}% 줄어듦) · {3}", x.Name, Kit.Size(x.Size), Math.Max(0, 100 - x.Size * 100 / Math.Max(1, r.Bytes)), Guess.Span(x.Seconds)) + (x.Size == min ? "  ·  " + I18n.T("가장 작음") : ""), true, "guess") { Checked = x.Ext == cur }; checks.Add((c, x.Ext)); b.Body.Children.Add(c); } if (!checks.Any(c => c.c.Checked)) checks[0].c.Checked = true;
            });
            return k == 0 ? checks.FirstOrDefault(c => c.c.Checked).ext : null;
        }

        // ── 메모 · 이름 ──
        public static async Task<bool> NoteUi(Visual owner, string zip, bool can)
        {
            string was = (await Task.Run(() => Zip.Note(zip))).Replace("\r\n", "\n"); var t = new TInput(480, null, was, 7) { IsReadOnly = !can, AcceptsReturn = true, MaxLength = 20000 }; int k = await Dialogs.Custom(owner, "메모", can ? "ZIP 안에 함께 적히는 글입니다. 다른 압축 프로그램에서도 보입니다. 암호가 걸리지 않으니 비밀은 적지 마세요." : "이 압축 파일의 메모는 볼 수만 있습니다.", can ? new[] { "메모 저장", "취소" } : new[] { "닫기" }, b => { b.Body.Children.Add(t); b.FirstFocus = t; });
            string now = t.Text ?? ""; return can && k == 0 && now != was && await Work(owner, I18n.T("메모"), (p, ct) => Zip.Update(zip, null, null, null, Level.Normal, p, ct, 0, null, null, null, now));
        }
        /// <summary>새 이름을 물어 ZIP 안에서 바꿈. 바꾼 이름 (취소 · 실패 = null)</summary>
        public static async Task<string> RenameUi(Visual owner, string zip, string entry)
        {
            entry = entry.TrimEnd('/'); int i = entry.LastIndexOf('/'); string dir = entry.Substring(0, i + 1), leaf = entry.Substring(i + 1), to = leaf, say = "새 이름을 적어 주세요. 앞에 폴더를 적으면 그 폴더로 옮깁니다 (예: 문서/새 이름.txt).";
            while (true)
            {
                to = await Dialogs.Input(owner, say, to, I18n.F("이름 바꾸기: {0}", Look.Show(leaf, 60))); if (to == null) return null; to = to.Trim(); if (to == leaf) return null; if (Zip.GoodName(to) is { } why) { say = why; continue; } string full = to.Contains('/') ? to.Trim('/') : dir + to;
                return await Work(owner, I18n.F("이름 바꾸기: {0}", Path.GetFileName(zip)), (p, ct) => Zip.Update(zip, null, null, null, Level.Normal, p, ct, 0, null, null, new Dictionary<string, string> { [entry] = full })) ? full : null;
            }
        }
    }
}
