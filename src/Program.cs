using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using NowKit;
using NowKit.UI;
#if !LINUX
using System.Windows.Forms;
#endif

namespace ZipNow
{
    static partial class Program
    {
#if LINUX   // 창 · 시작 부분은 linux/Program.cs. 명령줄은 두 판이 같은 코드
        const string MenuName = "파일 관리자 메뉴", MenuHelp = "파일 관리자의 오른쪽 클릭 메뉴";
#else
        const string MenuName = "탐색기 메뉴", MenuHelp = "탐색기 오른쪽 클릭 · 보내기 메뉴";
        [STAThread]
        static int Main(string[] args)
        {
            Kit.Meta = new AppMeta
            {
                Name = "PackRat", OldNames = new[] { "ZipNow" }, Repo = "kgy9948/PackRat", Brand = Color.FromArgb(0x1F, 0x5B, 0xD8), BrandDark = Color.FromArgb(0x69, 0x93, 0xEA),
                DescKo = "가볍고 빠른 압축 · 풀기", DescEn = "Light, fast archiver",
                UpdateKo = "열어 둔 압축 파일 창이 닫힙니다. 탐색기 우클릭 메뉴도 새 버전으로 함께 바뀝니다.",
                UpdateEn = "The open archive window will close. The Explorer right-click menu is updated too.",
                NeedsAdmin = false, ExtraThemes = false, Cli = true,
            };
            if (Updater.HandleApplyUpdate(args)) return 0;
            if (args.Length >= 2 && args[0] == "--shot-setup") { SetupWizard.Shot(args); return 0; }
            if (args.Length >= 2 && args[0] == "--shot") { DevShot.Run(args, () => { MainForm.Demo(); return new MainForm(null); }); return 0; }
            if (args.Length > 0 && args[0] == "--win11-trust") return Win11Menu.TrustCli(true);
            if (args.Length > 0 && args[0] == "--win11-untrust") return Win11Menu.TrustCli(false);
            if (args.Length > 0 && args[0] == "--unregister")
            {
                Shell.RemoveAll();
                try { Win11Menu.Apply(false, false); if (Kit.IsAdmin) Win11Menu.TrustCli(false); } catch { }
                // 제거할 때: 실험실이 바꾼 시스템 값을 원래대로 (관리자가 아니면 UAC 로 한 번 묻기)
                try { if (SysTune.AnyOn) SysTune.Run("restore-all"); } catch (Exception ex) { Kit.Log("제거 중 실험실 되돌리기 실패: " + ex.Message); }
                return 0;
            }
            if (args.Length > 0 && args[0] == "--lab-sys") return SysTune.Cli(args);
            if (args.Length > 0 && (args[0] == "--compress" || args[0].StartsWith("--extract-") || args[0].StartsWith("--convert-"))) return Verb(args[0], args.Skip(1).ToList());
            if (args.Length > 3 && args[0] == "--unpack-at") { Gui(); Ops.ExtractUi(null, args[1], "here", args[2], args.Length > 4 ? args.Skip(4).ToList() : null, true, recycle: args[3].Contains("d"), rule: args[3][0] - '0'); return 0; }   // 관리자 권한으로 다시 (Ops.ExtractUi)
            if (args.Length > 0 && args[0] == "--open") { SetupWizard.MarkExistingUser(); Gui(); Shell.Refresh(); Kit.RunGui(() => new MainForm(args.Length > 1 ? args[1] : null)); return 0; }
            if (args.Length > 0 && (!args[0].StartsWith("--") || new[] { "--json", "--quiet", "--yes", "--version" }.Contains(args[0].ToLowerInvariant()))) return CliMain(args[0] == "--version" ? new[] { "version" } : args);
            if (args.Length > 0 && (args[0] == "--help" || args[0] == "-h" || args[0] == "/?")) return CliMain(new[] { "help" });
            if (!Kit.SingleInstance()) return 0;
            SetupWizard.MarkExistingUser();   // 전부터 쓰던 사람은 업데이트 뒤 처음 설정을 띄우지 않음
            Shell.Refresh();
            System.Threading.Tasks.Task.Run(() => Win11Menu.Sync());   // Windows 11 기본 메뉴: 업데이트로 판이 바뀌었으면 다시 등록 (UAC 없이)
            Shell.Sync();   // 설치판: 탐색기 메뉴 · 보내기 · 연결 프로그램 (기본 켬, 현재 사용자만, 제거할 때 지움 → 다시 설치하면 다시 켬)
            Kit.RunGui(() => new MainForm(null));
            return 0;
        }

        static void Gui()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            I18n.Init(Kit.Get("lang", "auto"));
            Kit.ApplyTheme();
        }

        // ═══════════ 탐색기 메뉴에서 ═══════════
        static int Verb(string verb, List<string> paths)
        {
            paths = Shell.Collect(verb, paths);
            if (paths == null || paths.Count == 0) return 0;   // 다른 ZipNow 가 모아서 처리
            Gui();
            try
            {
                if (verb == "--compress") Ops.CompressUi(null, paths, Kit.Get("format", ".zip"), (int)Kit.GetNum("level", 5), null, null);
                else if (verb.StartsWith("--convert-"))
                {
                    // 오른쪽 클릭 › ZipNow › 형식 바꾸기 › 7z · zip · tar.* · rar: 원본 옆에 새 파일 (원본은 그대로)
                    string ext = "." + verb.Substring("--convert-".Length);
                    foreach (var p in paths.Where(File.Exists))
                    {
                        var arc = Ops.OpenUi(null, p);
                        if (arc != null) Ops.ConvertUi(null, arc, ext, (int)Kit.GetNum("level", 5));
                    }
                }
                else
                {
                    // --extract-here | folder | smart, 뒤에 -del 이면 다 푼 뒤 압축 파일을 휴지통으로
                    bool del = verb.EndsWith("-del");
                    string mode = verb.Contains("-folder") ? "folder" : verb.Contains("-here") ? "here" : "smart";
                    foreach (var p in paths.Where(File.Exists)) Ops.ExtractUi(null, p, mode, null, null, true, recycle: del ? true : (bool?)null);
                }
            }
            catch (Exception ex) { Kit.Log("메뉴 작업 실패: " + ex); Dialogs.Error(null, ex.GetBaseException().Message); return 1; }
            return 0;
        }

#endif
        // ═══════════ CLI ═══════════
        static int CliMain(string[] argv)
        {
            Cli.Begin(); I18n.Init(Kit.Get("lang", "auto"));
            // -p 다음 것은 무엇이든 암호 (-y 나 -q 로 시작해도 옵션으로 보지 않음)
            var raw = argv.ToList(); int pi = raw.FindIndex(1, x => x.Equals("-p", StringComparison.OrdinalIgnoreCase)); if (pi > 0 && pi + 1 < raw.Count) { raw[pi] = "-p=" + raw[pi + 1]; raw.RemoveAt(pi + 1); }
            var a = Cli.Parse(raw.ToArray()); if (a.Count == 0) { Help(); return 2; }
            string cmd = a[0].ToLowerInvariant(); a.RemoveAt(0);
            var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
            try
            {
                switch (cmd)
                {
                    case "a": case "add": case "c": case "create": return Create(a, cts.Token);
                    case "x": case "extract": case "e": return Extract(a, cts.Token, false);
                    case "t": case "test": return Extract(a, cts.Token, true);
                    case "l": case "list": return ListCmd(a);
                    case "cv": case "convert": return ConvertCmd(a, cts.Token);
                    case "u": case "update": return UpdateCmd(a, cts.Token, false);
                    case "d": case "delete": return UpdateCmd(a, cts.Token, true);
                    case "formats": return Formats();
                    case "shell": return ShellCmd(a, "shell");
                    case "assoc": return ShellCmd(a, "assoc");
                    case "version": Cli.Out("PackRat " + Kit.Version); return 0;
                    case "help": case "-h": case "--help": case "/?": Help(); return 0;
                    default: Cli.Err(I18n.F("알 수 없는 명령: {0}", cmd)); Help(); return 2;
                }
            }
            catch (OperationCanceledException) { Cli.ProgressEnd(); Cli.Err(I18n.T("취소했습니다")); return 130; }
            catch (UsageException ex) { Cli.Err(ex.Message); return 2; }
            catch (Exception ex) { Cli.ProgressEnd(); Cli.Err(I18n.T(ex.GetBaseException().Message)); return 1; }
        }

        sealed class UsageException : Exception { public UsageException(string m) : base(m) { } }
        static int Num(string s, string opt, int min, int max) { if (s == null) return min; if (!int.TryParse(s, out int n) || n < min || n > max) throw new UsageException(I18n.F("{0} 뒤에는 {1}~{2} 사이의 숫자를 주세요: {3}", opt, min, max, s)); return n; }
        /// <summary>남은 것 가운데 모르는 옵션이 있으면 알림 (그런 이름의 파일이 있으면 파일로)</summary>
        static void Unknown(List<string> a, bool files) { foreach (var x in a) if (x.Length > 1 && x[0] == '-' && !(files && (File.Exists(x) || Directory.Exists(x)))) throw new UsageException(I18n.F(x.Length <= 3 && "-p-o-t-l-x".Contains(x.ToLowerInvariant()) ? "{0} 뒤에 값이 없습니다" : "모르는 옵션입니다: {0}", x)); }

        /// <summary>탐색기 연결 (LauncherNow '수정' 이 씀): shell = 오른쪽 클릭 · 보내기 메뉴, assoc = 연결 프로그램. status 는 종료 코드 0 = 켜짐, 1 = 꺼짐</summary>
        static int ShellCmd(List<string> a, string what)
        {
            string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "status";
            bool cur = what == "shell" ? Shell.MenuOn : Shell.OpenWithOn;
            if (sub == "status") { Cli.Out((what == "shell" ? I18n.T(MenuName) : I18n.T("연결 프로그램")) + ": " + (cur ? I18n.T("켜짐") : I18n.T("꺼짐"))); return cur ? 0 : 1; }
            if (sub != "on" && sub != "off") { Cli.Err(I18n.F("알 수 없는 명령: {0}", a[0])); return 2; }
            bool on = sub == "on";
            if (what == "shell") { Shell.PrefMenu = on; Shell.PrefSendTo = on; } else Shell.PrefOpenWith = on;
            Shell.Refresh();
            Cli.Out((what == "shell" ? I18n.T(MenuName) : I18n.T("연결 프로그램")) + ": " + (on ? I18n.T("켜짐") : I18n.T("꺼짐")));
            return 0;
        }

        static void Help()
        {
            Cli.Out("PackRat " + Kit.Version + " — " + I18n.T("가볍고 빠른 압축 · 풀기"));
            Cli.Out("");
            Cli.Out(I18n.T("사용법: packrat <명령> [옵션] [--json] [-q] [-y]"));
            Cli.Out("");
            foreach (var (u, d) in new[] {
                ("a <압축 파일> <파일|폴더>... [--store|--fast|--max|-l 0-9] [-p 암호] [-t 코어 수] [-x 패턴]... [--verify]", "만들기 — 확장자로 형식 결정: .zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar · -x 는 뺄 이름 (* ? 사용, 여러 번)"),
                ("cv <압축 파일> <새 압축 파일> [-p 암호] [--fast|--max|-l 0-9] [--verify]", "형식 바꾸기 — 예: packrat cv 받은파일.rar 받은파일.zip (원본은 그대로)"),
                ("x <압축 파일> [-o 폴더] [--here|--folder] [-y|--skip|--rename] [-p 암호] [-t 코어 수] [항목...]", "풀기 — 기본은 똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"),
                ("l <압축 파일>", "목록"),
                ("u <압축 파일.zip> <파일|폴더>... [--in 폴더] [--store|--fast]", "ZIP 에 넣기 (같은 이름은 바꿈, 나머지는 다시 압축하지 않음)"),
                ("d <압축 파일.zip> <항목>...", "ZIP 에서 항목 지우기 (폴더면 안의 것까지)"),
                ("t <압축 파일>", "검사 (CRC 확인, 쓰지 않음)"),
                ("shell on|off|status", MenuHelp),
                ("assoc on|off|status", "'연결 프로그램' 목록 (.zip .7z .rar …)"),
                ("formats", "이 PC 에서 만들고 풀 수 있는 형식") })
            { Cli.Out("  " + I18n.T(u)); Cli.Out("      " + I18n.T(d)); }
        }

        static Prog CliProg(string verb)
        {
            var last = DateTime.MinValue;
            return (d, t, cur) =>
            {
                if ((DateTime.Now - last).TotalMilliseconds < 150) return;
                last = DateTime.Now;
                Cli.Progress(I18n.F("{0} {1}%  {2}", I18n.T(verb), (int)(d * 100.0 / Math.Max(1, t)), cur));
            };
        }

        static void Report(OpResult r, string verb)
        {
            Cli.ProgressEnd();
            if (Cli.Json) { Cli.JsonOut(new Dictionary<string, object> { ["output"] = r.Output, ["files"] = r.Files, ["bytes"] = r.Bytes, ["skipped"] = r.Skipped, ["seconds"] = Math.Round(r.Time.TotalSeconds, 3), ["errors"] = r.Errors.Cast<object>().ToList(), ["notes"] = r.Notes.Cast<object>().ToList(), ["verified"] = r.Verified });  return; }
            foreach (var e in r.Errors.Take(30)) Cli.Err("! " + I18n.T(e));
            if (r.Errors.Count > 30) Cli.Err(I18n.F("… 오류 {0}개 더", r.Errors.Count - 30));
            foreach (var n in r.Notes.Take(30)) Cli.Err("· " + n);
            double mbs = r.Bytes / 1048576.0 / Math.Max(0.001, r.Time.TotalSeconds);
            Cli.Out(I18n.F("{0}: 파일 {1}개 · {2} · {3}초 ({4} MB/s){5}", I18n.T(verb), r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Time.TotalSeconds.ToString("0.00"), mbs.ToString("0"), r.Skipped > 0 ? I18n.F(" · 건너뜀 {0}개", r.Skipped) : ""));
            if (r.Output != null) Cli.Out("→ " + r.Output);
        }

        /// <summary>u: ZIP 에 넣기 · d: ZIP 에서 지우기 — 남는 항목은 다시 압축하지 않고 그대로 옮김</summary>
        static int UpdateCmd(List<string> a, CancellationToken ct, bool delete)
        {
            string folder = Cli.Opt(a, "--in"), th = Cli.Opt(a, "-t");
            var level = Cli.Flag(a, "--store") ? Level.Store : Cli.Flag(a, "--fast") ? Level.Fast : Level.Normal;
            int cores = Num(th, "-t", 0, 64); Unknown(a, true);
            if (a.Count < 2) { Cli.Err(delete ? I18n.T("ZIP 과 지울 항목을 주세요. 예: packrat d 백업.zip 임시/로그.txt") : I18n.T("ZIP 과 넣을 파일을 주세요. 예: packrat u 백업.zip 새문서.docx")); return 2; }
            string zip = Path.GetFullPath(a[0]);
            if (!File.Exists(zip) || !Zip.IsZip(zip)) { Cli.Err(I18n.F("ZIP 파일이 아닙니다: {0}", a[0])); return 2; }
            List<string> inputs = null, remove = null;
            if (delete)
            {
                remove = a.Skip(1).ToList();
                var names = Zip.List(zip);
                var miss = remove.Where(r => { var n = r.Replace('\\', '/').Trim('/'); return !names.Any(e => string.Equals(e.Path, n, StringComparison.OrdinalIgnoreCase) || e.Name.StartsWith(n + "/", StringComparison.OrdinalIgnoreCase)); }).ToList();
                if (miss.Count > 0) { Cli.Err(I18n.F("ZIP 에 없는 항목: {0}", string.Join(", ", miss))); return 1; }
            }
            else
            {
                inputs = a.Skip(1).Select(Path.GetFullPath).ToList();
                var missing = inputs.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
                if (missing.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", missing))); return 2; }
            }
            var r = Zip.Update(zip, inputs, folder, remove, level, Cli.Quiet ? null : CliProg(delete ? "지우기" : "넣기"), ct, cores);
            if (delete && !Cli.Json) { Cli.ProgressEnd(); Cli.Out(I18n.F("{0}개 지움", r.Removed) + " → " + zip); return 0; }
            Report(r, delete ? "지우기" : "넣기");
            return r.Errors.Count > 0 ? 1 : 0;
        }

        static int Create(List<string> a, CancellationToken ct)
        {
            string pw = Cli.Opt(a, "-p"), th = Cli.Opt(a, "-t"), lv = Cli.Opt(a, "-l");
            if (pw == "") { Cli.Err(I18n.T("암호가 비어 있습니다. 암호 없이 만들려면 -p 를 빼세요.")); return 2; }
            if (!Archive.PasswordOk(pw)) { Cli.Err(I18n.T(Archive.PasswordRule)); return 2; }
            int level = Cli.Flag(a, "--store") ? 0 : Cli.Flag(a, "--fast") ? 1 : Cli.Flag(a, "--max") ? 9 : lv != null ? Num(lv, "-l", 0, 9) : 5;
            bool verify = Cli.Flag(a, "--verify");
            var pats = new List<string>(); for (string x; (x = Cli.Opt(a, "-x")) != null;) pats.Add(x);
            var excl = Excl.Parse(pats);
            int cores = Num(th, "-t", 0, 64); Unknown(a, true);
            if (a.Count < 2) { Cli.Err(I18n.T("압축 파일 이름과 넣을 파일을 주세요. 예: packrat a 백업.zip 문서 사진")); return 2; }
            string output = Path.GetFullPath(a[0]);
            var inputs = a.Skip(1).Select(Path.GetFullPath).ToList();
            var missing = inputs.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList();
            if (missing.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", missing))); return 2; }
            string kind = Archive.MakeExt(output); if (kind == null) { Cli.Err(I18n.F("만들 수 없는 형식입니다: {0} (.zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar)", Path.GetFileName(output))); return 2; }
            if (pw != null && kind != ".zip" && kind != ".rar") { Cli.Err(I18n.T("이 형식은 암호를 걸 수 없습니다. ZIP 을 쓰세요.")); return 2; }
            if (File.Exists(output) && !Cli.Confirm(I18n.F("{0} 이(가) 이미 있습니다. 덮어쓸까요?", output))) return 1;
            Zip.ThreadOverride = cores;
            {
                var r = Archive.Create(output, inputs, level, pw, CliProg("압축"), ct, excl);
                if (verify && File.Exists(output)) Archive.Verify(r, pw, Cli.Quiet ? null : CliProg("검사"), ct);
                Report(r, "압축");
                if (r.Verified == true && !Cli.Json) Cli.Out(I18n.T("검사 통과"));
                if (!Cli.Json && File.Exists(output)) { long sz = new FileInfo(output).Length; Cli.Out(I18n.F("{0} → {1} ({2}%)", Kit.Size(r.Bytes), Kit.Size(sz), r.Bytes > 0 ? (sz * 100 / r.Bytes) : 100)); }
                return r.Errors.Count > 0 ? 3 : 0;
            }
        }

        /// <summary>cv: 형식 바꾸기 (임시 폴더에 풀고 → 새 형식으로 압축)</summary>
        static int ConvertCmd(List<string> a, CancellationToken ct)
        {
            string pw = Cli.Opt(a, "-p"), th = Cli.Opt(a, "-t"), lv = Cli.Opt(a, "-l");
            int level = Cli.Flag(a, "--store") ? 0 : Cli.Flag(a, "--fast") ? 1 : Cli.Flag(a, "--max") ? 9 : lv != null ? Num(lv, "-l", 0, 9) : 5;
            bool verify = Cli.Flag(a, "--verify");
            Zip.ThreadOverride = Num(th, "-t", 0, 64); Unknown(a, true);
            if (a.Count < 2) { Cli.Err(I18n.T("바꿀 압축 파일과 새 이름을 주세요. 예: packrat cv 받은파일.rar 받은파일.zip")); return 2; }
            string src = Path.GetFullPath(a[0]), output = Path.GetFullPath(a[1]);
            if (!File.Exists(src)) { Cli.Err(I18n.F("찾을 수 없음: {0}", src)); return 2; }
            if (string.Equals(src, output, StringComparison.OrdinalIgnoreCase)) { Cli.Err(I18n.T("새 압축 파일 이름이 원본과 같습니다.")); return 2; }
            if (Archive.MakeExt(output) == null) { Cli.Err(I18n.F("만들 수 없는 형식입니다: {0} (.zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar)", Path.GetFileName(output))); return 2; }
            var arc = Archive.Open(src, pw);
            if (arc.Kind == ArcKind.Zip && arc.Encrypted && pw == null) { Cli.Err(I18n.T("암호가 걸린 압축 파일입니다. -p 암호 로 알려 주세요.")); return 2; }
            if (File.Exists(output) && !Cli.Confirm(I18n.F("{0} 이(가) 이미 있습니다. 덮어쓸까요?", output))) return 1;
            string outPw = output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? pw : null;
            if (!Archive.PasswordOk(outPw)) { Cli.Err(I18n.T(Archive.PasswordRule)); return 2; }
            if (pw != null && outPw == null) Cli.Err(I18n.T("이 형식은 암호를 걸 수 없어 암호 없이 만듭니다."));
            var r = Archive.Convert(arc, output, level, outPw, Cli.Quiet ? null : CliProg("변환"), ct);
            if (verify && File.Exists(output)) Archive.Verify(r, outPw, Cli.Quiet ? null : CliProg("검사"), ct);
            Report(r, "변환");
            if (r.Verified == true && !Cli.Json) Cli.Out(I18n.T("검사 통과"));
            return r.Errors.Count > 0 ? 3 : 0;
        }

        static int Extract(List<string> a, CancellationToken ct, bool test)
        {
            string pw = Cli.Opt(a, "-p"), outDir = Cli.Opt(a, "-o"), th = Cli.Opt(a, "-t");
            Zip.ThreadOverride = Num(th, "-t", 0, 64);
            bool here = Cli.Flag(a, "--here"), folder = Cli.Flag(a, "--folder"), skip = Cli.Flag(a, "--skip"), ren = Cli.Flag(a, "--rename"); if (a.Count > 0) Unknown(a.Take(1).ToList(), true); Unknown(a.Skip(1).Where(x => x.StartsWith("--")).ToList(), false);
            if (a.Count < 1) { Cli.Err(I18n.T("압축 파일을 주세요.")); return 2; }
            string path = Path.GetFullPath(a[0]);
            if (!File.Exists(path)) { Cli.Err(I18n.F("찾을 수 없음: {0}", path)); return 2; }
            var names = a.Count > 1 ? a.Skip(1).ToList() : null;
            var arc = Archive.Open(path, pw);
            if (arc.Kind == ArcKind.Zip && arc.Encrypted && string.IsNullOrEmpty(pw)) { Cli.Err(I18n.T("암호가 걸린 압축 파일입니다. -p 암호 로 알려 주세요.")); return 2; }
#if !LINUX
            if (arc.Kind == ArcKind.Zip && arc.Native && arc.Encrypted && !Zip.TryPassword(arc.Path, arc.Entries, pw)) { Cli.Err(I18n.T("암호가 틀렸습니다")); return 3; }
#endif
            string dest = test ? null : outDir != null ? Path.GetFullPath(outDir) : Archive.Dest(arc, here ? "here" : folder ? "folder" : "smart", Environment.CurrentDirectory);
            var conflict = Cli.Yes ? Conflict.Overwrite : skip ? Conflict.Skip : ren ? Conflict.Rename : Conflict.Skip;
            if (!test && !Cli.Yes && !skip && !ren)
            {
                int c = Archive.Conflicts(arc, dest, Archive.Selector(names));
                if (c > 0) conflict = Cli.Confirm(I18n.F("이미 있는 파일 {0}개를 덮어쓸까요? (아니요 = 건너뛰기)", c)) ? Conflict.Overwrite : Conflict.Skip;
            }
            var r = Archive.Extract(arc, dest, names, conflict, CliProg(test ? "검사" : "풀기"), ct, test);
            if (test) r.Output = null;
            Report(r, test ? "검사" : "풀기");
            if (test && r.Errors.Count == 0 && !Cli.Json) Cli.Out(I18n.T("이상 없음"));
            return r.Errors.Count > 0 ? 3 : 0;
        }

        static int ListCmd(List<string> a)
        {
            string pw = Cli.Opt(a, "-p");
            if (a.Count < 1) { Cli.Err(I18n.T("압축 파일을 주세요.")); return 2; }
            Unknown(a, true); var arc = Archive.Open(a[0], pw); if (arc.Broken != null) Cli.Err("! " + I18n.T(arc.Broken));
            if (Cli.Json) { Cli.JsonOut(arc.Entries.Select(e => (object)new Dictionary<string, object> { ["name"] = e.Name, ["dir"] = e.IsDir, ["size"] = e.USize, ["packed"] = e.CSize, ["time"] = e.Time.ToString("s"), ["encrypted"] = e.Encrypted }).ToList()); return arc.Broken != null ? 3 : 0; }
            Cli.Table(new[] { I18n.T("크기"), I18n.T("압축 크기"), I18n.T("수정한 날짜"), I18n.T("이름") },
                arc.Entries.Select(e => (IList<string>)new[] { e.IsDir ? "" : Kit.Size(e.USize), e.IsDir || e.CSize < 0 ? "" : Kit.Size(e.CSize), e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm"), e.Name + (e.Encrypted ? " *" : "") }));
            Cli.Out(I18n.F("파일 {0}개 · {1} → {2}", arc.FileCount.ToString("N0"), Kit.Size(arc.Total), Kit.Size(new FileInfo(arc.Path).Length)));
            return arc.Broken != null ? 3 : 0;
        }

        static int Formats()
        {
            Cli.Out(I18n.T("만들기") + ": " + string.Join("  ", Tar.Formats().Select(f => f.name)) + "  " + (Tar.Available ? I18n.T("(ZIP 암호는 AES-256)") : ""));
            Cli.Out(I18n.T("풀기") + ": zip" + (Tar.Available ? " 7z rar tar gz tgz xz bz2 zst cab iso cpio lzh" : " gz"));
            Cli.Out("tar: " + (Tar.Available ? Tar.Version.Split('\n')[0] : I18n.T("없음 (Windows 10 1803 이상에 들어 있음)")));
            Cli.Out(I18n.F("스레드: {0}", Zip.Threads));
            return 0;
        }
    }
}
