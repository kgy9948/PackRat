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
            bool verify = VerifyAfter;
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
                        var r = await Task.Run(() => Archive.Create(o, g, level, password, UiProg(sub), ct, excl));
                        if (verify && File.Exists(o)) { sub(-1, "검사하는 중…"); await Task.Run(() => Archive.Verify(r, password, UiProg((p, m) => sub(-1, m)), ct)); }
                        res.Add(r);
                    }
                });
            }
            finally { System.Threading.Interlocked.Decrement(ref Busy); }
            if (!ok || res.Count == 0) return null;
            var bad = res.Where(r => r.Errors.Count > 0).ToList();
            foreach (var r in bad)
                Dialogs.Info(owner, I18n.F(r.Verified == false ? "{0} 을(를) 만들었지만 검사에서 문제가 나왔습니다:\n\n{2}" : "{0} 을(를) 만들었지만 {1}개 항목을 넣지 못했습니다:\n\n{2}", Path.GetFileName(r.Output), r.Errors.Count, string.Join("\n", r.Errors.Take(15).Select(I18n.T))), I18n.T("압축"));
            // 작업 후 원본을 휴지통으로 (오류 없이 끝난 묶음만, 검사를 켰으면 검사를 통과한 것만)
            if (RecycleInputs)
            {
                var gone = new List<string>();
                for (int i = 0; i < res.Count; i++)
                {
                    var r = res[i];
                    if (r.Errors.Count > 0 || r.Verified == false || !File.Exists(r.Output)) continue;
                    string outFull = Path.GetFullPath(r.Output);
                    gone.AddRange(groups[i].Select(Path.GetFullPath).Where(p => !outFull.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && !p.Equals(outFull, StringComparison.OrdinalIgnoreCase)));
                }
                var errs = Bin.Recycle(gone);
                if (errs.Count > 0) Dialogs.Error(owner, I18n.F("원본 {0}개를 휴지통으로 보내지 못했습니다:\n\n{1}", errs.Count, string.Join("\n", errs.Take(10))));
                if (bad.Count > 0) Dialogs.Info(owner, I18n.T("오류가 있었던 압축 파일의 원본은 휴지통으로 보내지 않았습니다."), I18n.T("압축"));
            }
            return res;
        }

        /// <summary>압축 파일 열기 (암호가 필요하면 물어봄). 실패 = null</summary>
        public static Arc OpenUi(IWin32Window owner, string path)
        {
            Arc a = null; string err = null;
            Dialogs.Progress(owner, I18n.F("여는 중: {0}", Path.GetFileName(path)), async (pr, ct) =>
            {
                pr(-1, "목록을 읽는 중…");
                var t = Task.Run(() => { try { a = Archive.Open(path); } catch (Exception ex) { err = ex.GetBaseException().Message; } });
                await Task.WhenAny(t, Task.Delay(-1, ct)); ct.ThrowIfCancellationRequested();   // 목록 읽기는 도중에 멈출 수 없어, 취소하면 기다리지 않고 닫음
            });
            if (a == null && err != null && err.Contains("암호"))
            {
                var pw = Dialogs.Input(owner, I18n.T("암호를 입력하세요"), "", Path.GetFileName(path), true);
                if (string.IsNullOrEmpty(pw)) return null;
                try { a = Archive.Open(path, pw); } catch (Exception ex) { err = ex.GetBaseException().Message; }
            }
            if (a == null) { if (err != null) Dialogs.Error(owner, I18n.F("{0}\n\n{1}", Path.GetFileName(path), I18n.T(err))); return null; }
            if (a.Encrypted && a.Password == null)
            {
                var pw = Dialogs.Input(owner, I18n.T("암호가 걸린 압축 파일입니다. 암호를 입력하세요."), "", Path.GetFileName(path), true);
                if (string.IsNullOrEmpty(pw)) return null;
                a.Password = pw;
            }
            return a;
        }

        /// <summary>풀기. mode = smart · here · folder. names = 고른 항목 (null = 전부)</summary>
        public static OpResult ExtractUi(IWin32Window owner, string path, string mode, string dest, IList<string> names, bool openAfter, Arc arc = null, int depth = 0, bool? recycle = null)
        {
            arc = arc ?? OpenUi(owner, path);
            if (arc == null) return null;
            dest = dest ?? Archive.Dest(arc, mode ?? ExtractMode);
            var only = Archive.Selector(names);
            Conflict conflict = ConflictMode == "overwrite" ? Conflict.Overwrite : ConflictMode == "skip" ? Conflict.Skip : ConflictMode == "rename" ? Conflict.Rename : Conflict.Overwrite;
            if (ConflictMode == "ask")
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
                    Kit.RelaunchElevated("--extract-" + (mode == "folder" ? "folder" : mode == "here" ? "here" : "smart") + (recycle == true ? "-del" : "") + " " + Kit.Quote(path));
                return null;
            }
            OpResult res = null;
            System.Threading.Interlocked.Increment(ref Busy);
            bool ok;
            try
            {
                using (Labs.Quiet())
                ok = Dialogs.Progress(owner, I18n.F("풀기: {0}", Path.GetFileName(path)), async (pr, ct) =>
                {
                    pr(0, "푸는 중…");
                    res = await Task.Run(() => Archive.Extract(arc, dest, names, conflict, UiProg(pr), ct));
                });
            }
            finally { System.Threading.Interlocked.Decrement(ref Busy); }
            if (!ok || res == null) return null;
            // 실험실: 인터넷에서 받은 압축 파일이면 풀린 파일에도 그 표시 (Windows 탐색기처럼)
            if (Labs.On("motw") && !string.IsNullOrEmpty(arc.Path))
                Labs.CopyZone(arc.Path, arc.Entries.Where(e => !e.IsDir && (only == null || only(e))).Select(e => Zip.SafeJoin(dest, e.Name)).Where(x => x != null));
            if (res.Errors.Count > 0) { Dialogs.Error(owner, I18n.F("{0}개 항목을 풀지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15).Select(I18n.T)))); return res; }
            if (depth == 0 && names == null)
            {
                // 실험실: 안에서 나온 압축 파일도 한 번 더 풀기 (한 단계만)
                if (Labs.On("nested"))
                    foreach (var p in arc.Entries.Where(e => !e.IsDir && Labs.ArchiveName(e.Name)).Select(e => Zip.SafeJoin(dest, e.Name)).Where(p => p != null && File.Exists(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList())
                        ExtractUi(owner, p, "folder", null, null, false, null, depth + 1);
                // 다 푼 압축 파일을 휴지통으로
                if ((recycle ?? RecycleArchive) && File.Exists(arc.Path))
                {
                    var errs = Bin.Recycle(new[] { arc.Path });
                    if (errs.Count > 0) Dialogs.Error(owner, I18n.F("압축 파일을 휴지통으로 보내지 못했습니다:\n\n{0}", string.Join("\n", errs)));
                }
            }
            if (openAfter && OpenAfter) Kit.Open(dest);
            return res;
        }

        /// <summary>ZIP 고치기 (넣기 · 지우기). 성공 = true</summary>
        public static bool UpdateUi(IWin32Window owner, string zip, IList<string> inputs, string folder, IList<string> remove)
        {
            OpResult res = null; string err = null;
            bool ok = Dialogs.Progress(owner, I18n.F(remove != null ? "지우기: {0}" : "넣기: {0}", Path.GetFileName(zip)), async (pr, ct) =>
            {
                pr(0, remove != null ? "다시 쓰는 중…" : "압축하는 중…");
                await Task.Run(() => { try { res = Zip.Update(zip, inputs, folder, remove, Level.Normal, UiProg(pr), ct); } catch (OperationCanceledException) { } catch (Exception ex) { err = ex.GetBaseException().Message; } });
            });
            if (err != null) { Dialogs.Error(owner, I18n.T(err)); return false; }
            if (!ok || res == null) return false;
            if (res.Errors.Count > 0) Dialogs.Info(owner, I18n.F("{0}개 항목을 넣지 못했습니다:\n\n{1}", res.Errors.Count, string.Join("\n", res.Errors.Take(15))), I18n.T("넣기"));
            return true;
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
                    res = await Task.Run(() => Archive.Convert(arc, output, level, pw, UiProg(pr), ct));
                    if (verify) { pr(-1, "검사하는 중…"); await Task.Run(() => Archive.Verify(res, pw, UiProg((p, m) => pr(-1, m)), ct)); }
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
            if (!Dialogs.Progress(owner, I18n.F("검사: {0}", Path.GetFileName(arc.Path)), async (pr, ct) => { pr(0, "검사하는 중…"); res = await Task.Run(() => Archive.Extract(arc, null, null, Conflict.Skip, UiProg(pr), ct, true)); }) || res == null) return null;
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
