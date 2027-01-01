// 화면에서 쓰는 압축 · 풀기 (진행 창 · 충돌 질문 · 암호 · 관리자 권한으로 다시 시도)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    public static class Ops
    {
        public static string ExtractMode => Kit.Get("extract.mode", "smart");
        public static string ConflictMode => Kit.Get("conflict", "ask");
        public static bool OpenAfter => Kit.GetBool("open.after", true);
        public const string DefaultExclude = "Thumbs.db; desktop.ini; .DS_Store";
        public static string ExcludeText => Kit.Get("exclude", DefaultExclude);
        public static bool Each => Kit.GetBool("compress.each", false);
        public static bool VerifyAfter => Kit.GetBool("verify.after", false);
        public static bool RecycleInputs => Kit.GetBool("after.compress.recycle", false);
        public static bool RecycleArchive => Kit.GetBool("after.extract.recycle", false);

        /// <summary>지금 진행 중인 압축 · 풀기 수 (실험실 '자동으로 풀기' 가 끼어들지 않게)</summary>
        public static int Busy;
        /// <summary>ZipNow 가 만든 압축 파일 (자동으로 풀기가 다시 풀지 않게)</summary>
        public static readonly HashSet<string> Made = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static void Mark(string p) { lock (Made) Made.Add(Path.GetFullPath(p)); }

        // 창이 강제로 닫힐 때(Windows 종료) 만들던 파일을 치울 때까지 잠깐 기다림
        static int _live;
        static Task<T> Go<T>(Func<T> f) => Task.Run(() => { System.Threading.Interlocked.Increment(ref _live); try { return f(); } finally { System.Threading.Interlocked.Decrement(ref _live); } });
        internal static Task Go(Action f) => Go(() => { f(); return 0; });
        static Ops() { Dialogs.Interrupted = () => { for (int i = 0; i < 80 && _live > 0; i++) System.Threading.Thread.Sleep(50); }; }

        static Prog UiProg(Action<double, string> pr)
        {
            var last = DateTime.MinValue;
            return (d, t, cur) =>
            {
                if ((DateTime.Now - last).TotalMilliseconds < 80) return;
                last = DateTime.Now;
                pr(Math.Min(1, d / (double)Math.Max(1, t)), cur);
            };
        }

        static string Speed(OpResult r) => I18n.F("{0}개 · {1} · {2}초", r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Time.TotalSeconds.ToString("0.0"));

        /// <summary>압축. '각각 압축' 이 켜져 있고 여럿이면 항목마다 압축 파일 하나씩. 결과 목록 (취소 = null)</summary>
        public static List<OpResult> CompressUi(IWin32Window owner, IList<string> paths, string ext, int level, string password, string output)
        {
            if (password != null && password.Length == 0) password = null;
            if (password != null && ext != ".zip" && ext != ".7z") ext = ".zip";
            if (password != null && ext == ".7z") ext = ".zip";   // libarchive 는 7z 암호를 만들 수 없음 → ZIP(AES-256)
            var groups = output == null && Each && paths.Count > 1 ? paths.Select(p => (IList<string>)new[] { p }).ToList() : new List<IList<string>> { paths };
            if (groups.Count == 1) output = output ?? Archive.DefaultOutput(paths, ext);
            var excl = Excl.Parse(ExcludeText);
            bool verify = VerifyAfter || RecycleInputs;   // 원본을 치우려면 반드시 다시 읽어 확인
            var res = new List<OpResult>();
            string title = groups.Count == 1 ? I18n.F("압축: {0}", Path.GetFileName(output)) : I18n.F("압축: {0}개 각각", groups.Count);
            System.Threading.Interlocked.Increment(ref Busy);
            bool ok;
            try
            {
                using (Labs.Quiet())
                ok = Dialogs.Progress(owner, title, async (pr, ct) =>
                {
                    for (int i = 0; i < groups.Count; i++)
                    {
                        var g = groups[i];
                        double b0 = i / (double)groups.Count, span = 1.0 / groups.Count;
                        Action<double, string> sub = (p, m) => pr(p < 0 ? p : b0 + p * span, m);
                        sub(0, "파일 목록을 만드는 중…");
                        string o = output ?? Archive.DefaultOutput(g, ext);
                        Mark(o);
                        var r = await Go(() => Archive.Create(o, g, level, password, UiProg(sub), ct, excl));
                        if (verify && File.Exists(o)) { sub(-1, "검사하는 중…"); await Go(() => Archive.Verify(r, password, UiProg((p, m) => sub(-1, m)), ct)); }
                        res.Add(r);
                    }
                });
            }
            finally { System.Threading.Interlocked.Decrement(ref Busy); }
            if (!ok || res.Count == 0) return null;
            var bad = res.Where(r => r.Errors.Count > 0).ToList();
            foreach (var r in bad)
                Dialogs.Info(owner, I18n.F(r.Verified == false ? "{0} 을(를) 만들었지만 검사에서 문제가 나왔습니다:\n\n{2}" : "{0} 을(를) 만들었지만 {1}개 항목을 넣지 못했습니다:\n\n{2}", Path.GetFileName(r.Output), r.Errors.Count, string.Join("\n", r.Errors.Take(15).Select(I18n.T))), I18n.T("압축"));
            var notes = res.SelectMany(r => r.Notes).ToList(); if (notes.Count > 0) Dialogs.Info(owner, I18n.T("압축은 끝났지만 알아 둘 것이 있습니다:") + "\n\n" + string.Join("\n", notes.Take(12)) + (notes.Count > 12 ? "\n" + I18n.F("… {0}개 더", notes.Count - 12) : ""), I18n.T("압축"));
            // 작업 후 원본을 휴지통으로 (오류 없이 끝난 묶음만, 검사를 켰으면 검사를 통과한 것만)
            if (RecycleInputs)
            {
                var gone = new List<string>(); var stay = new List<string>(); var junk = DefaultExclude.Split(';').Select(x => x.Trim()).ToArray();
                for (int i = 0; i < res.Count; i++)
                {
                    var r = res[i];
                    if (r.Errors.Count > 0 || r.Verified != true || !File.Exists(r.Output)) continue;
                    string outFull = Path.GetFullPath(r.Output);
                    foreach (var p in groups[i].Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (outFull.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) || p.Equals(outFull, StringComparison.OrdinalIgnoreCase)) { stay.Add(p + ": " + I18n.T("만든 압축 파일이 이 안에 있습니다")); continue; }
                        var why = Archive.Unsafe(r, p, junk) ?? Bin.Cannot(p); if (why != null) stay.Add(p + ": " + why); else gone.Add(p);
                    }
                }
                var errs = Bin.Recycle(gone);
                if (errs.Count > 0) Dialogs.Error(owner, I18n.F("원본 {0}개를 휴지통으로 보내지 못했습니다:\n\n{1}", errs.Count, string.Join("\n", errs.Take(10))));
                if (stay.Count > 0) Dialogs.Info(owner, I18n.F("원본 {0}개는 휴지통으로 보내지 않고 그대로 두었습니다:\n\n{1}", stay.Count, string.Join("\n", stay.Take(10))), I18n.T("압축"));
                if (bad.Count > 0) Dialogs.Info(owner, I18n.T("오류가 있었던 압축 파일의 원본은 휴지통으로 보내지 않았습니다."), I18n.T("압축"));
            }
            return res;
        }

        /// <summary>압축 파일 열기 (암호가 필요하면 물어봄). 실패 = null</summary>
        public static Arc OpenUi(IWin32Window owner, string path)
        {
            Arc a = null; string err = null; List<Finding> finds = null;
            Dialogs.Progress(owner, I18n.F("여는 중: {0}", Path.GetFileName(path)), async (pr, ct) =>
            {
                pr(-1, "목록을 읽는 중…");
                var t = Task.Run(() => { try { a = Archive.Open(path, null, ct); finds = Look.Scan(a, ct); } catch (OperationCanceledException) { } catch (Exception ex) { err = ex.GetBaseException().Message; } });
                await Task.WhenAny(t, Task.Delay(-1, ct)); ct.ThrowIfCancellationRequested();   // 큰 항목 하나를 지나가는 동안은 멈출 수 없어, 취소하면 기다리지 않고 닫음
            });
            if (a == null && err == Zip.Wrong)
            {
                var pw = Dialogs.Input(owner, I18n.T("암호를 입력하세요"), "", Path.GetFileName(path), true);
                if (string.IsNullOrEmpty(pw)) return null;
                try { a = Archive.Open(path, pw); } catch (Exception ex) { err = ex.GetBaseException().Message; }
            }
            if (a == null) { if (err != null) Dialogs.Error(owner, I18n.F("{0}\n\n{1}", Path.GetFileName(path), I18n.T(err))); return null; }
            if (a.Kind == ArcKind.Zip && a.Encrypted && a.Password == null)
            {
                string say = I18n.T("암호가 걸린 압축 파일입니다. 암호를 입력하세요.");
                while (true)
                {
                    var pw = Dialogs.Input(owner, say, "", Path.GetFileName(path), true); if (string.IsNullOrEmpty(pw)) return null; bool ok = true;
                    if (a.Native && !Dialogs.Progress(owner, Path.GetFileName(path), async (pr, ct) => { pr(-1, "암호를 확인하는 중…"); ok = await Task.Run(() => Zip.TryPassword(path, a.Entries, pw)); }, false)) return null;
                    if (ok) { a.Password = pw; break; } say = I18n.T("암호가 틀렸습니다. 다시 입력하세요.");
                }
            }
            a.Finds = finds ?? Look.Scan(a);
            if (a.Broken != null) Dialogs.Info(owner, I18n.T(a.Broken) + "\n\n" + I18n.F("찾아낸 항목 {0}개만 보입니다. 푼 파일이 온전한지 확인해 주세요.", a.Entries.Count), Path.GetFileName(path));
            return a;
        }

        /// <summary>풀기. mode = smart · here · folder. names = 고른 항목 (null = 전부)</summary>
        public static OpResult ExtractUi(IWin32Window owner, string path, string mode, string dest, IList<string> names, bool openAfter, Arc arc = null, int depth = 0, bool? recycle = null, int rule = -1)
        {
            arc = arc ?? OpenUi(owner, path);
            if (arc == null) return null;
            dest = dest ?? Archive.Dest(arc, mode ?? ExtractMode);
            var only = Archive.Selector(names);
            Conflict conflict = ConflictMode == "overwrite" ? Conflict.Overwrite : ConflictMode == "skip" ? Conflict.Skip : ConflictMode == "rename" ? Conflict.Rename : Conflict.Overwrite;
            if (rule >= 0 && rule <= 2) conflict = (Conflict)rule;
            else if (ConflictMode == "ask")
            {
                int c = Archive.Conflicts(arc, dest, only);
                if (c > 0)
                {
                    int k = Dialogs.Choose(owner, I18n.F("{0} 에 같은 이름의 파일이 {1}개 있습니다.", dest, c), "덮어쓰기", "건너뛰기", "이름 바꾸기", "취소");
                    if (k < 0 || k == 3) return null;
                    conflict = (Conflict)k;
                }
            }
            // 쓸 수 없는 위치 (Program Files 등) → 관리자 권한으로 다시 (ZipNow 의 관리자 권한은 이때만)
            if (!CanWrite(dest))
            {
                if (Kit.IsAdmin) { Dialogs.Error(owner, I18n.F("{0} 에 쓸 수 없습니다.", dest)); return null; }
                if (Dialogs.Confirm(owner, I18n.F("{0} 에 쓰려면 관리자 권한이 필요합니다. 관리자 권한으로 다시 풀까요?", dest), "관리자 권한으로", "취소"))
                {
                    // 고른 폴더 · 항목 · 같은 이름 규칙을 그대로 넘김 (암호는 넘기지 않고 그 창에서 다시 물음)
                    string args = Kit.JoinArgs(new[] { "--unpack-at", Path.GetFullPath(path), dest, (int)conflict + ((recycle ?? RecycleArchive) && names == null ? "d" : "") }.Concat(names ?? new string[0]));
                    if (args.Length > 30000) Dialogs.Error(owner, I18n.T("고른 항목이 너무 많아 관리자 권한으로 넘길 수 없습니다. 다른 폴더에 푼 뒤 옮겨 주세요.")); else Kit.RelaunchElevated(args);
                }
                return null;
            }
            if (!Allow(owner, arc, Look.TooBig(arc, only))) return null;
            OpResult res = null; string big;
            System.Threading.Interlocked.Increment(ref Busy);
            bool ok;
            try
            {
                do
                {
                    big = null;
                    using (Labs.Quiet())
                    ok = Dialogs.Progress(owner, I18n.F("풀기: {0}", Path.GetFileName(path)), async (pr, ct) =>
                    {
                        pr(0, "푸는 중…");
                        try { res = await Go(() => Archive.Extract(arc, dest, names, conflict, UiProg(pr), ct)); } catch (BigException ex) { big = ex.Message; }
                    });
                }
                while (big != null && Allow(owner, arc, big));   // 크기가 적혀 있지 않던 것: 풀다가 알게 됨
            }
            finally { System.Threading.Interlocked.Decrement(ref Busy); }
            if (!ok || res == null) return null;
            if (res.Errors.Count > 0) { Dialogs.Error(owner, I18n.F("{0}개 항목을 풀지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15).Select(I18n.T)))); return res; }
            if (res.Notes.Count > 0) Dialogs.Info(owner, I18n.T("다 풀었지만 알아 둘 것이 있습니다:") + "\n\n" + string.Join("\n", res.Notes.Take(12)) + (res.Notes.Count > 12 ? "\n" + I18n.F("… {0}개 더", res.Notes.Count - 12) : ""), I18n.T("풀기"));
            if (depth == 0 && names == null)
            {
                // 실험실: 안에서 나온 압축 파일도 한 번 더 풀기 (한 단계만)
                if (Labs.On("nested"))
                    foreach (var p in arc.Entries.Where(e => e.Out != null && Labs.ArchiveName(e.Name)).Select(e => e.Out).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList())
                        ExtractUi(owner, p, "folder", null, null, false, null, depth + 1);
                // 다 푼 압축 파일을 휴지통으로
                if ((recycle ?? RecycleArchive) && File.Exists(arc.Path))
                {
                    // 건너뛴 파일이 있으면 그 내용은 압축 파일에만 있음
                    string why = res.Skipped > 0 || arc.Broken != null ? I18n.F("풀지 않은 항목이 {0}개 있습니다", res.Skipped) : res.Files < arc.FileCount ? I18n.F("풀지 않은 항목이 {0}개 있습니다", arc.FileCount - res.Files) : Bin.Cannot(arc.Path);
                    if (why != null) Dialogs.Info(owner, I18n.F("압축 파일은 휴지통으로 보내지 않고 그대로 두었습니다: {0}", why), I18n.T("풀기"));
                    var errs = why != null ? new List<string>() : Bin.Recycle(new[] { arc.Path });
                    if (errs.Count > 0) Dialogs.Error(owner, I18n.F("압축 파일을 휴지통으로 보내지 못했습니다:\n\n{0}", string.Join("\n", errs)));
                }
            }
            if (openAfter && OpenAfter) Shell.Show(dest);
            return res;
        }

        /// <summary>풀면 지나치게 커지는 파일이면 물어봄. 풀어도 되면 true</summary>
        static bool Allow(IWin32Window owner, Arc arc, string big)
        {
            if (big == null) return true; if (!Dialogs.Confirm(owner, big + "\n\n" + I18n.T("이 파일을 어디서 받았는지 알고 있을 때만 푸세요."), "그래도 풀기", "풀지 않기", true)) return false; arc.BigOk = true; return true;
        }

        /// <summary>ZIP 고치기 (넣기 · 지우기). 성공 = true</summary>
        public static OpResult UpdateUi(IWin32Window owner, string zip, IList<string> inputs, string folder, IList<string> remove, string rename = null)
        {
            OpResult res = null; string err = null;
            bool ok = Dialogs.Progress(owner, I18n.F(remove != null ? "지우기: {0}" : "넣기: {0}", Path.GetFileName(zip)), async (pr, ct) =>
            {
                pr(0, remove != null ? "다시 쓰는 중…" : "압축하는 중…");
                await Go(() => { try { res = Zip.Update(zip, inputs, folder, remove, Level.Normal, UiProg(pr), ct, 0, null, rename); } catch (OperationCanceledException) { } catch (Exception ex) { err = ex.GetBaseException().Message; } });
            });
            if (err != null) { Dialogs.Error(owner, I18n.T(err)); return null; }
            if (!ok || res == null) return null;
            if (res.Errors.Count > 0) Dialogs.Info(owner, I18n.F("{0}개 항목을 넣지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15))), I18n.T("넣기"));
            return res;
        }

        /// <summary>형식 바꾸기 (새 파일을 원본 옆에 만듦, 원본은 그대로). 취소 · 실패 = null</summary>
        public static OpResult ConvertUi(IWin32Window owner, Arc arc, string ext, int level)
        {
            string pw = ext == ".zip" ? arc.Password : null;
            while (!Archive.PasswordOk(pw))   // 옛 암호에 한글 등이 있으면 새 파일의 암호를 새로 정함
            {
                pw = Dialogs.Input(owner, I18n.T("새 파일에 걸 암호를 정해 주세요.") + "\n" + I18n.T(Archive.PasswordRule), "", Path.GetFileName(arc.Path), true);
                if (pw == null) return null;
            }
            if (pw == "") pw = null;
            if (arc.Encrypted && pw == null && !Dialogs.Confirm(owner, I18n.T("암호가 걸린 압축 파일입니다. 고른 형식은 PackRat 이 암호를 걸 수 없어 암호 없이 만들어집니다. 계속할까요?"), "계속", "취소", true)) return null;
            string dir = Path.GetDirectoryName(arc.Path);
            if (!CanWrite(dir)) { Dialogs.Error(owner, I18n.F("{0} 에 쓸 수 없습니다.", dir)); return null; }
            string output = Zip.Unique(Path.Combine(dir, Archive.BaseName(arc.Path) + ext));
            Mark(output);
            OpResult res = null;
            bool verify = VerifyAfter;
            System.Threading.Interlocked.Increment(ref Busy);
            bool ok;
            try
            {
                using (Labs.Quiet())
                ok = Dialogs.Progress(owner, I18n.F("변환: {0} → {1}", Path.GetFileName(arc.Path), Path.GetFileName(output)), async (pr, ct) =>
                {
                    pr(0, "푸는 중…");
                    res = await Go(() => Archive.Convert(arc, output, level, pw, UiProg(pr), ct));
                    if (verify) { pr(-1, "검사하는 중…"); await Go(() => Archive.Verify(res, pw, UiProg((p, m) => pr(-1, m)), ct)); }
                });
            }
            finally { System.Threading.Interlocked.Decrement(ref Busy); }
            if (!ok || res == null) return null;
            if (res.Errors.Count > 0) Dialogs.Info(owner, I18n.F("{0} 을(를) 만들었지만 문제가 있었습니다:\n\n{1}", Path.GetFileName(output), string.Join("\n", res.Errors.Take(15).Select(I18n.T))), I18n.T("변환"));
            return res;
        }

        public static OpResult TestUi(IWin32Window owner, Arc arc)
        {
            OpResult res = null;
            if (!Dialogs.Progress(owner, I18n.F("검사: {0}", Path.GetFileName(arc.Path)), async (pr, ct) => { pr(0, "검사하는 중…"); res = await Go(() => Archive.Extract(arc, null, null, Conflict.Skip, UiProg(pr), ct, true)); }) || res == null) return null;
            if (res.Errors.Count == 0) Dialogs.Info(owner, I18n.F("이상 없습니다. {0}", Speed(res)), I18n.T("검사"));
            else Dialogs.Error(owner, I18n.F("문제가 있는 항목 {0}개:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(20).Select(I18n.T))));
            return res;
        }

        static bool CanWrite(string dir)
        {
            try
            {
                string d = dir; while (!Directory.Exists(d)) { d = Path.GetDirectoryName(d); if (d == null) return false; }
                string t = Path.Combine(d, ".zipnow-w" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(t, ""); File.Delete(t); return true;
            }
            catch { return false; }
        }

        public static string Summary(OpResult r) => Speed(r);
    }
}
