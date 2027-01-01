// 화면에서 쓰는 압축 · 풀기 (진행 창 · 충돌 질문 · 암호). Windows 판 Ops 와 같은 차례, 대화 상자만 await
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    public static class Ops
    {
        public static string ExtractMode => Kit.Get("extract.mode", "smart"); public static string ConflictMode => Kit.Get("conflict", "ask"); public static bool OpenAfter => Kit.GetBool("open.after", true);
        public const string DefaultExclude = "Thumbs.db; desktop.ini; .DS_Store; .Trash-*"; public static string ExcludeText => Kit.Get("exclude", DefaultExclude);
        public static bool Each => Kit.GetBool("compress.each", false); public static bool VerifyAfter => Kit.GetBool("verify.after", false); public static bool RecycleInputs => Kit.GetBool("after.compress.recycle", false); public static bool RecycleArchive => Kit.GetBool("after.extract.recycle", false);
        /// <summary>지금 진행 중인 작업 수 · ZipNow 가 만든 압축 파일 (실험실 '자동으로 풀기' 가 끼어들지 않게)</summary>
        public static int Busy; public static readonly HashSet<string> Made = new(); static void Mark(string p) { lock (Made) Made.Add(Path.GetFullPath(p)); }
        /// <summary>진행을 보여 줄 곳을 바꿈 (파일 관리자 메뉴에서는 작은 창 하나)</summary>
        internal static Func<string, Func<Action<double, string>, CancellationToken, Task>, Task<bool>> Host;
        static async Task<bool> Run(Visual owner, string title, Func<Action<double, string>, CancellationToken, Task> work) { Interlocked.Increment(ref Busy); try { return Host != null ? await Host(title, work) : await Dialogs.Progress(owner, title, work); } finally { Interlocked.Decrement(ref Busy); } }

        static Prog UiProg(Action<double, string> pr) { long last = 0; return (d, t, cur) => { long n = Environment.TickCount64; if (n - Interlocked.Read(ref last) < 80) return; Interlocked.Exchange(ref last, n); pr(Math.Min(1, d / (double)Math.Max(1, t)), cur); }; }
        public static string Summary(OpResult r) => I18n.F("{0}개 · {1} · {2}초", r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Time.TotalSeconds.ToString("0.0"));
        static string Lines(IEnumerable<string> l, int n = 15) => string.Join("\n", l.Take(n).Select(I18n.T));

        /// <summary>압축. '각각 압축' 이 켜져 있고 여럿이면 항목마다 하나씩. 결과 목록 (취소 = null)</summary>
        public static async Task<List<OpResult>> Compress(Visual owner, IList<string> paths, string ext, int level, string password, string output = null)
        {
            if (string.IsNullOrEmpty(password)) password = null; if (!Archive.PasswordOk(password)) { await Dialogs.Error(owner, I18n.T(Archive.PasswordRule)); return null; } if (password != null && !Tar.CanLock(ext)) ext = ".zip"; if (output == null && !CanWrite(Path.GetDirectoryName(Path.GetFullPath(paths[0])) ?? "/")) { string d = await Dialogs.Confirm(owner, I18n.F("{0} 에 쓸 수 없습니다. 압축 파일을 둘 다른 폴더를 고를까요?", KitWindow.Tilde(Path.GetDirectoryName(Path.GetFullPath(paths[0])))), "폴더 고르기…") ? await Files.Folder(owner, "압축 파일을 둘 폴더", Kit.Home) : null; if (d == null) return null; output = Zip.Unique(Path.Combine(d, Path.GetFileName(Archive.DefaultOutput(paths, ext)))); }
            var groups = output == null && Each && paths.Count > 1 ? paths.Select(p => (IList<string>)new[] { p }).ToList() : new List<IList<string>> { paths }; if (groups.Count == 1) output ??= Archive.DefaultOutput(paths, ext);
            var excl = Excl.Parse(ExcludeText); bool verify = VerifyAfter || RecycleInputs;   // 원본을 치우려면 반드시 다시 읽어 확인
            var res = new List<OpResult>();
            bool ok = await Run(owner, groups.Count == 1 ? I18n.F("압축: {0}", Path.GetFileName(output)) : I18n.F("압축: {0}개 각각", groups.Count), async (pr, ct) =>
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i]; double b0 = i / (double)groups.Count, span = 1.0 / groups.Count; void Sub(double p, string m) => pr(p < 0 ? p : b0 + p * span, m); Sub(0, "파일 목록을 만드는 중…"); string o = output ?? Archive.DefaultOutput(g, ext); Mark(o);
                    var r = await Task.Run(() => Archive.Create(o, g, level, password, UiProg(Sub), ct, excl)); if (verify && File.Exists(o)) { Sub(-1, "검사하는 중…"); await Task.Run(() => Archive.Verify(r, password, UiProg((p, m) => Sub(-1, m)), ct)); } res.Add(r);
                }
            });
            if (!ok || res.Count == 0) return null; var bad = res.Where(r => r.Errors.Count > 0).ToList();
            foreach (var r in bad) await Dialogs.Info(owner, I18n.F(r.Verified == false ? "{0} 을(를) 만들었지만 검사에서 문제가 나왔습니다:\n\n{2}" : "{0} 을(를) 만들었지만 {1}개 항목을 넣지 못했습니다:\n\n{2}", Path.GetFileName(r.Output), r.Errors.Count, Lines(r.Errors)), "압축");
            await Tell(owner, "압축은 끝났지만 알아 둘 것이 있습니다:", res.SelectMany(r => r.Notes).ToList(), "압축");
            if (RecycleInputs)
            {
                var gone = new List<string>(); var stay = new List<string>(); var junk = DefaultExclude.Split(';').Select(x => x.Trim()).ToArray();
                for (int i = 0; i < res.Count; i++)
                {
                    var r = res[i]; if (r.Errors.Count > 0 || r.Verified != true || !File.Exists(r.Output)) continue; string f = Path.GetFullPath(r.Output);
                    foreach (var p in groups[i].Select(Path.GetFullPath).Distinct())
                    {
                        if (p == f || f.StartsWith(Zip.NoSlash(p) + "/", StringComparison.Ordinal)) { stay.Add(p + ": " + I18n.T("만든 압축 파일이 이 안에 있습니다")); continue; }
                        var why = await Task.Run(() => Archive.Unsafe(r, p, junk) ?? Bin.Cannot(p)); if (why != null) stay.Add(p + ": " + why); else gone.Add(p);
                    }
                }
                var errs = await Task.Run(() => Bin.Recycle(gone)); if (errs.Count > 0) await Dialogs.Error(owner, I18n.F("원본 {0}개를 휴지통으로 보내지 못했습니다:\n\n{1}", errs.Count, string.Join("\n", errs.Take(10)))); if (stay.Count > 0) await Dialogs.Info(owner, I18n.F("원본 {0}개는 휴지통으로 보내지 않고 그대로 두었습니다:\n\n{1}", stay.Count, string.Join("\n", stay.Take(10))), "압축"); if (bad.Count > 0) await Dialogs.Info(owner, "오류가 있었던 압축 파일의 원본은 휴지통으로 보내지 않았습니다.", "압축");
            }
            return res;
        }

        /// <summary>끝나기는 했지만 알릴 것 (같은 이름에 (2) 를 붙인 것 등)</summary>
        static async Task Tell(Visual owner, string head, List<string> notes, string title) { if (notes.Count > 0) await Dialogs.Info(owner, I18n.T(head) + "\n\n" + string.Join("\n", notes.Take(12)) + (notes.Count > 12 ? "\n" + I18n.F("… {0}개 더", notes.Count - 12) : ""), title); }

        /// <summary>압축 파일 열기 (암호가 필요하면 물어봄). 실패 = null</summary>
        public static async Task<Arc> Open(Visual owner, string path)
        {
            Arc a = null; string err = null; string name = Path.GetFileName(path); async Task Try(string pw) { err = null; await Run(owner, I18n.F("여는 중: {0}", name), async (pr, ct) => { pr(-1, "목록을 읽는 중…"); await Task.Run(() => { try { a = Archive.Open(path, pw, ct); a.Finds = Look.Scan(a, ct); } catch (OperationCanceledException) { } catch (Exception ex) { Kit.Log("열기 실패: " + ex.GetBaseException().Message); err = Nix.Say(ex); } }).WaitAsync(ct); }); }
            await Try(null); if (a == null && err == Zip.Wrong) { var pw = await Dialogs.Input(owner, "목록까지 암호가 걸린 압축 파일입니다. 암호를 입력하세요.", "", name, true); if (string.IsNullOrEmpty(pw)) return null; await Try(pw); }
            if (a == null) { if (err != null) await Dialogs.Error(owner, name + "\n\n" + I18n.T(err)); return null; } string say = "암호가 걸린 압축 파일입니다. 암호를 입력하세요.";
            while (a.Encrypted && a.Password == null)
            {
                var pw = await Dialogs.Input(owner, say, "", name, true); if (string.IsNullOrEmpty(pw)) return null; bool good = true; var arc = a;
                if (a.Kind == ArcKind.Zip && a.Native && !await Run(owner, name, async (pr, ct) => { pr(-1, "암호를 확인하는 중…"); good = await Task.Run(() => Zip.TryPassword(path, arc.Entries, pw)).WaitAsync(ct); })) return null; if (good) a.Password = pw; else say = "암호가 틀렸습니다. 다시 입력하세요.";
            }
            if (a.Broken != null) await Dialogs.Info(owner, I18n.T(a.Broken) + "\n\n" + I18n.F("찾아낸 항목 {0}개만 보입니다. 푼 파일이 온전한지 확인해 주세요.", a.Entries.Count), name); return a;
        }

        /// <summary>풀기. mode = smart · here · folder. names = 고른 항목 (null = 전부)</summary>
        public static async Task<OpResult> Extract(Visual owner, string path, string mode, string dest, IList<string> names, bool openAfter, Arc arc = null, int depth = 0, bool? recycle = null)
        {
            arc ??= await Open(owner, path); if (arc == null) return null; dest ??= Archive.Dest(arc, mode ?? ExtractMode); var only = Archive.Selector(names); string shown = KitWindow.Tilde(dest);
            if (!CanWrite(dest)) { if (!await Dialogs.Confirm(owner, I18n.F("{0} 에 쓸 수 없습니다. 다른 폴더에 풀까요?", shown), "폴더 고르기…")) return null; var d = await Files.Folder(owner, "풀 폴더", Kit.Home); if (d == null) return null; dest = Archive.Dest(arc, mode ?? ExtractMode, d); }
            Conflict conflict = ConflictMode switch { "skip" => Conflict.Skip, "rename" => Conflict.Rename, _ => Conflict.Overwrite };
            if (ConflictMode == "ask") { int c = await Task.Run(() => Archive.Conflicts(arc, dest, only)); if (c > 0) { int k = await Dialogs.Choose(owner, I18n.F("{0} 에 같은 이름의 파일이 {1}개 있습니다.", shown, c), "덮어쓰기", "건너뛰기", "이름 바꾸기", "취소"); if (k < 0 || k == 3) return null; conflict = (Conflict)k; } }
            if (!await Allow(owner, arc, Look.TooBig(arc, only))) return null;
            OpResult res = null; again: string big = null; bool ok = await Run(owner, I18n.F("풀기: {0}", Path.GetFileName(path)), async (pr, ct) => { pr(0, "푸는 중…"); try { res = await Task.Run(() => Archive.Extract(arc, dest, names, conflict, UiProg(pr), ct)); } catch (BigException ex) { big = ex.Message; } }); if (big != null) { if (await Allow(owner, arc, big)) goto again; return null; } if (!ok || res == null) return null;
            if (res.Errors.Any(e => e.EndsWith(I18n.T(Zip.Wrong)) || e.EndsWith(Zip.Wrong)) && res.Files == 0 && arc.Encrypted) { var pw = await Dialogs.Input(owner, "암호가 맞지 않습니다. 다시 입력하세요.", "", Path.GetFileName(path), true); if (string.IsNullOrEmpty(pw)) { try { if (!Directory.EnumerateFileSystemEntries(dest).Any()) Directory.Delete(dest); } catch (IOException) { } arc.Password = null; return null; } arc.Password = pw; goto again; }
            if (res.Errors.Count > 0) { await Dialogs.Error(owner, I18n.F("{0}개 항목을 풀지 못했습니다:\n\n{1}", res.Errors.Count, Lines(res.Errors))); return res; }
            await Tell(owner, "다 풀었지만 알아 둘 것이 있습니다:", res.Notes, "풀기");
            if (depth == 0 && names == null)
            {
                if (Labs.On("nested")) foreach (var p in arc.Entries.Where(e => !e.IsDir && Labs.ArchiveName(e.Name)).Select(e => e.Out ?? Zip.SafeJoin(dest, e.Name)).Where(p => p != null && File.Exists(p)).Distinct().Take(20).ToList()) await Extract(owner, p, "folder", null, null, false, null, depth + 1);
                if ((recycle ?? RecycleArchive) && File.Exists(arc.Path) && (res.Skipped > 0 || arc.Broken != null || res.Files < arc.FileCount ? I18n.F("풀지 않은 항목이 {0}개 있습니다", Math.Max(res.Skipped, arc.FileCount - res.Files)) : Tar.Parts(arc.Path).Select(Bin.Cannot).FirstOrDefault(x => x != null)) is { } stay) await Dialogs.Info(owner, I18n.F("압축 파일은 휴지통으로 보내지 않고 그대로 두었습니다: {0}", stay), "풀기");
                else if ((recycle ?? RecycleArchive) && File.Exists(arc.Path)) { var errs = await Task.Run(() => Bin.Recycle(Tar.Parts(arc.Path))); if (errs.Count > 0) await Dialogs.Error(owner, I18n.F("압축 파일을 휴지통으로 보내지 못했습니다:\n\n{0}", string.Join("\n", errs))); }
            }
            if (openAfter && OpenAfter) Kit.Open(dest); return res;
        }

        /// <summary>풀면 지나치게 커지는 파일이면 물어봄. 풀어도 되면 true</summary>
        static async Task<bool> Allow(Visual owner, Arc arc, string big) { if (big == null) return true; if (!await Dialogs.Confirm(owner, big + "\n\n" + I18n.T("이 파일을 어디서 받았는지 알고 있을 때만 푸세요."), "그래도 풀기", "풀지 않기", true)) return false; return arc.BigOk = true; }

        /// <summary>ZIP 고치기 (넣기 · 지우기). 성공 = true</summary>
        public static async Task<bool> Update(Visual owner, string zip, IList<string> inputs, string folder, IList<string> remove, string rename = null)
        {
            OpResult res = null; bool ok = await Run(owner, I18n.F(remove != null ? "지우기: {0}" : "넣기: {0}", Path.GetFileName(zip)), async (pr, ct) => { pr(0, remove != null ? "다시 쓰는 중…" : "압축하는 중…"); res = await Task.Run(() => Zip.Update(zip, inputs, folder, remove, Level.Normal, UiProg(pr), ct, 0, null, rename)); });
            if (!ok || res == null) return false; if (res.Errors.Count > 0) { await Dialogs.Info(owner, I18n.F("{0}개 항목을 넣지 못했습니다:\n\n{1}", res.Errors.Count, Lines(res.Errors)), "넣기"); if (rename != null) return false; } await Tell(owner, "압축은 끝났지만 알아 둘 것이 있습니다:", res.Notes, "넣기"); return true;
        }

        /// <summary>형식 바꾸기 (새 파일을 원본 옆에, 원본은 그대로). 취소 · 실패 = null</summary>
        public static async Task<OpResult> Convert(Visual owner, Arc arc, string ext, int level)
        {
            string pw = Tar.CanLock(ext) ? arc.Password : null;
            while (!Archive.PasswordOk(pw)) { pw = await Dialogs.Input(owner, I18n.T("새 파일에 걸 암호를 정해 주세요.") + "\n" + I18n.T(Archive.PasswordRule), "", Path.GetFileName(arc.Path), true); if (pw == null) return null; } if (pw == "") pw = null;   // 옛 암호에 한글 등이 있으면 새 파일의 암호를 새로 정함
            if (arc.Encrypted && pw == null && !await Dialogs.Confirm(owner, "암호가 걸린 압축 파일입니다. 고른 형식은 암호를 걸 수 없어 암호 없이 만들어집니다. 계속할까요?", "계속", danger: true)) return null;
            string dir = Path.GetDirectoryName(arc.Path); if (!CanWrite(dir)) { if (!await Dialogs.Confirm(owner, I18n.F("{0} 에 쓸 수 없습니다. 압축 파일을 둘 다른 폴더를 고를까요?", KitWindow.Tilde(dir)), "폴더 고르기…")) return null; dir = await Files.Folder(owner, "압축 파일을 둘 폴더", Kit.Home); if (dir == null) return null; } string output = Zip.Unique(Path.Combine(dir, Archive.BaseName(arc.Path) + ext)); Mark(output); OpResult res = null; bool verify = VerifyAfter;
            bool ok = await Run(owner, I18n.F("변환: {0} → {1}", Path.GetFileName(arc.Path), Path.GetFileName(output)), async (pr, ct) => { pr(0, "푸는 중…"); res = await Task.Run(() => Archive.Convert(arc, output, level, pw, UiProg(pr), ct)); if (verify) { pr(-1, "검사하는 중…"); await Task.Run(() => Archive.Verify(res, pw, UiProg((p, m) => pr(-1, m)), ct)); } });
            if (!ok || res == null) return null; if (res.Errors.Count > 0) await Dialogs.Info(owner, I18n.F("{0} 을(를) 만들었지만 문제가 있었습니다:\n\n{1}", Path.GetFileName(output), Lines(res.Errors)), "변환"); return res;
        }

        public static async Task Test(Visual owner, Arc arc)
        {
            OpResult res = null; if (!await Run(owner, I18n.F("검사: {0}", Path.GetFileName(arc.Path)), async (pr, ct) => { pr(0, "검사하는 중…"); res = await Task.Run(() => Archive.Extract(arc, null, null, Conflict.Skip, UiProg(pr), ct, true)); }) || res == null) return;
            if (res.Errors.Count == 0) await Dialogs.Info(owner, I18n.F("이상 없습니다. {0}", Summary(res)), "검사"); else await Dialogs.Error(owner, I18n.F("문제가 있는 항목 {0}개:\n\n{1}", res.Errors.Count, Lines(res.Errors, 20)));
        }

        internal static bool CanWrite(string dir) { try { string d = dir; while (!Directory.Exists(d)) { d = Path.GetDirectoryName(d); if (d == null) return false; } string t = Path.Combine(d, ".zipnow-w" + Guid.NewGuid().ToString("N").Substring(0, 6)); File.WriteAllText(t, ""); File.Delete(t); return true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } }
    }
}
