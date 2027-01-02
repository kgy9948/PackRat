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
            if (args.Length > 0 && (args[0] == "--compress" || args[0] == "--compress-ask" || args[0].StartsWith("--extract-") || args[0].StartsWith("--convert-"))) return Verb(args[0], args.Skip(1).ToList());
            if (args.Length > 1 && args[0] == "--test") { var l = Shell.Collect("--test", args.Skip(1)); if (l == null || l.Count == 0) return 0; SetupWizard.MarkExistingUser(); Gui(); Kit.RunGui(() => new MainForm(null) { Testing = l }); return 0; }   // 탐색기 › 검사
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
                if (verb == "--compress" || verb == "--compress-ask") Ops.CompressUi(null, paths, Kit.Get("format", ".zip"), Presets.Saved, (int)Kit.GetNum("level", 5), null, null, verb == "--compress-ask" || PackUi.AskMenu);
                else if (verb.StartsWith("--convert-"))
                {
                    // 오른쪽 클릭 › ZipNow › 형식 바꾸기 › 7z · zip · tar.* · rar: 원본 옆에 새 파일 (원본은 그대로)
                    string ext = "." + verb.Substring("--convert-".Length);
                    foreach (var p in paths.Where(File.Exists))
                    {
                        var arc = Ops.OpenUi(null, p);
                        if (arc != null) Ops.ConvertUi(null, arc, ext, Presets.Saved, (int)Kit.GetNum("level", 5));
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
            var raw = argv.ToList(); for (int pi = 1; (pi = raw.FindIndex(pi, x => x.Equals("-p", StringComparison.OrdinalIgnoreCase))) > 0 && pi + 1 < raw.Count; pi++) { raw[pi] = "-p=" + raw[pi + 1]; raw.RemoveAt(pi + 1); if (pi + 1 >= raw.Count) break; }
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
                    case "t": case "test": case "check": return TestCmd(a, cts.Token);
                    case "sum": case "sums": case "hash": return SumCmd(a, cts.Token);
                    case "bench": return BenchCmd(a, cts.Token);
                    case "l": case "list": return ListCmd(a);
                    case "cv": case "convert": return ConvertCmd(a, cts.Token);
                    case "u": case "update": return UpdateCmd(a, cts.Token, false);
                    case "d": case "delete": return UpdateCmd(a, cts.Token, true);
                    case "rn": case "rename": return RenameCmd(a, cts.Token);
                    case "note": return NoteCmd(a, cts.Token);
                    case "look": return LookCmd(a, cts.Token);
                    case "cmp": case "compare": return CompareCmd(a, cts.Token);
                    case "guess": return GuessCmd(a, cts.Token);
                    case "stash": return StashCmd(a, cts.Token);
                    case "gather": return GatherCmd(a, cts.Token);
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

        /// <summary>-p 암호 또는 --ask (화면에 보이지 않게 물음. 파이프로 넘기면 한 줄)</summary>
        static string Pw(List<string> a)
        {
            string pw = Cli.Opt(a, "-p"); if (!Cli.Flag(a, "--ask")) return pw; if (pw != null) throw new UsageException(I18n.T("-p 와 --ask 는 함께 쓸 수 없습니다"));
            Console.Error.Write(I18n.T("암호: ")); if (Console.IsInputRedirected) { string l = Console.In.ReadLine(); Console.Error.WriteLine(); if (string.IsNullOrEmpty(l)) throw new UsageException(I18n.T("암호가 비어 있습니다")); return l; }
            var sb = new System.Text.StringBuilder(); while (true) { var k = Console.ReadKey(true); if (k.Key == ConsoleKey.Enter) break; if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) sb.Length--; } else if (k.KeyChar >= ' ') sb.Append(k.KeyChar); } Console.Error.WriteLine(); if (sb.Length == 0) throw new UsageException(I18n.T("암호가 비어 있습니다")); return sb.ToString();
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
                ("a <압축 파일> <파일|폴더>... [--preset loose|auto|tight | -l 0-9] [-p 암호] [-t 코어 수] [-x 패턴]... [--verify]", "만들기 — 확장자로 형식 결정: .zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar · 세기는 넉넉하게(loose) · 자동(auto, 기본) · 빡빡하게(tight) 또는 0~9 · -x 는 뺄 이름 (* ? 사용, 여러 번)"),
                ("cv <압축 파일> <새 압축 파일> [-p 암호] [--preset loose|auto|tight | -l 0-9] [--verify]", "형식 바꾸기 — 예: packrat cv 받은파일.rar 받은파일.zip (원본은 그대로)"),
                ("x <압축 파일> [-o 폴더] [--here|--folder] [-y|--skip|--rename] [-p 암호] [-t 코어 수] [항목...]", "풀기 — 기본은 똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"),
                ("l <압축 파일>", "목록"),
                ("u <압축 파일.zip> <파일|폴더>... [--in 폴더] [--store|--fast]", "ZIP 에 넣기 (같은 이름은 바꿈, 나머지는 다시 압축하지 않음)"),
                ("d <압축 파일.zip> <항목>...", "ZIP 에서 항목 지우기 (폴더면 안의 것까지)"),
                ("rn <압축 파일.zip> <항목> <새 이름>", "ZIP 안에서 이름 바꾸기 · 다른 폴더로 옮기기 (다시 압축하지 않음)"),
                ("note <압축 파일.zip> [글 | --clear]", "ZIP 에 적힌 메모 보기 · 바꾸기 · 지우기"),
                ("t <압축 파일|폴더>... [-p 암호]... [--nested] [--slow] [--report 파일.txt|.csv] [--rescue] [--move 폴더]", "검사 — 여러 개 · 폴더째. 읽기만 함. 모두 온전하면 0, 손상 3, 암호 필요 2, 압축 파일 아님 4. --nested 는 안에 든 압축 파일도, --rescue 는 손상된 것에서 온전한 파일만 꺼냄, --move 는 손상된 것을 그 폴더로 옮김"),
                ("sum <파일>... [--sha256|--sha512|--sha1|--md5|--crc32] [-o 파일] | --check <목록>... | --is <값>", "확인 값 — 계산 · 파일로 저장(.sha256 · .sfv) · 목록이나 받은 값과 견주기"),
                ("bench [--long] [파일|폴더...]", "성능 테스트 — 형식 · 세기마다 MB/s · 크기 · 코어 · 메모리 (15초쯤, --long 은 1분쯤)"),
                ("look <압축 파일>", "풀기 전에 살펴보기 — 꾸민 이름 · 폴더 밖을 노리는 이름 · 지나치게 커지는 파일. 위험한 것이 있으면 종료 코드 4"),
                ("cmp <압축 파일|폴더> <압축 파일|폴더> [--all]", "비교 — 다르거나 한쪽에만 있는 파일. 모두 같으면 0, 다르면 1"),
                ("guess <파일|폴더>... [--preset loose|auto|tight | --presets | -l 0-9]", "미리 재 보기 — 형식마다 어림한 크기와 시간 (--presets 는 세 가지 세기를 나란히)"),
                ("stash <파일> [-n 조각 수] [--lose 잃어도 되는 수] [-o 폴더]...", "나눠 두기 — 조각 몇 개를 잃거나 상해도 되살림 (기본 5개, 2개까지). 조각은 암호가 아닙니다"),
                ("gather <조각|폴더>... [-o 폴더] [--check | --refill]", "조각 모으기 — 원본 되살리기 · 조각 검사 · 없는 조각 다시 만들기"),
                ("shell on|off|status", MenuHelp),
                ("assoc on|off|status", "'연결 프로그램' 목록 (.zip .7z .rar …)"),
                ("formats", "이 PC 에서 만들고 풀 수 있는 형식") })
            { Cli.Out("  " + I18n.T(u)); Cli.Out("      " + I18n.T(d)); }
            Cli.Out(""); Cli.Out(I18n.T("-p 대신 --ask 를 쓰면 암호를 물어봅니다 (명령 기록 · 작업 관리자에 암호가 남지 않음)"));
        }

        static Prog CliProg(string verb)
        {
            var last = DateTime.MinValue;
            return (d, t, cur) =>
            {
                if ((DateTime.Now - last).TotalMilliseconds < 150) return;
                last = DateTime.Now;
                Cli.Progress(I18n.F("{0} {1}%  {2}", I18n.T(verb), (int)(d * 100.0 / Math.Max(1, t)), Look.Show(cur)));
            };
        }

        static void Report(OpResult r, string verb)
        {
            Cli.ProgressEnd();
            if (Cli.Json) { Cli.JsonOut(new Dictionary<string, object> { ["output"] = r.Output, ["files"] = r.Files, ["bytes"] = r.Bytes, ["skipped"] = r.Skipped, ["seconds"] = Math.Round(r.Time.TotalSeconds, 3), ["errors"] = r.Errors.Cast<object>().ToList(), ["notes"] = r.Notes.Cast<object>().ToList(), ["verified"] = r.Verified });  return; }
            foreach (var e in r.Errors.Take(30)) Cli.Err("! " + Look.Show(I18n.T(e), 2000));
            if (r.Errors.Count > 30) Cli.Err(I18n.F("… 오류 {0}개 더", r.Errors.Count - 30));
            foreach (var n in r.Notes.Take(30)) Cli.Err("· " + Look.Show(n, 2000));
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
            string pw = Pw(a), th = Cli.Opt(a, "-t"); var (kind_, level) = Strength(a);
            if (pw == "") { Cli.Err(I18n.T("암호가 비어 있습니다. 암호 없이 만들려면 -p 를 빼세요.")); return 2; }
            if (!Archive.PasswordOk(pw)) { Cli.Err(I18n.T(Archive.PasswordRule)); return 2; }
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
                var plan = Presets.Choose(kind_, kind, inputs, excl, ct, level); var r = Archive.Create(output, inputs, plan, pw, CliProg("압축"), ct, excl); if (plan.Why.Length > 0 && !Cli.Json) { Cli.ProgressEnd(); Cli.Out(Presets.Name(plan.Kind) + ": " + plan.Why); }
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
            string pw = Pw(a), th = Cli.Opt(a, "-t"); var (kind, level) = Strength(a);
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
            var r = Archive.Convert(arc, output, Presets.Of(kind, Archive.MakeExt(output), level), outPw, Cli.Quiet ? null : CliProg("변환"), ct);
            if (verify && File.Exists(output)) Archive.Verify(r, outPw, Cli.Quiet ? null : CliProg("검사"), ct);
            Report(r, "변환");
            if (r.Verified == true && !Cli.Json) Cli.Out(I18n.T("검사 통과"));
            return r.Errors.Count > 0 ? 3 : 0;
        }

        /// <summary>--preset 이름, 또는 직접 고른 단계 (--store · --fast · --max · -l). 없으면 자동</summary>
        static (Preset, int) Strength(List<string> a)
        {
            string p = Cli.Opt(a, "--preset"), lv = Cli.Opt(a, "-l"); int level = Cli.Flag(a, "--store") ? 0 : Cli.Flag(a, "--fast") ? 1 : Cli.Flag(a, "--max") ? 9 : lv != null ? Num(lv, "-l", 0, 9) : -1; if (p == null) return level < 0 ? (Preset.Auto, 5) : (Preset.Own, level);
            var k = Presets.Parse(p); if (k == null || k == Preset.Own) throw new UsageException(I18n.F("--preset 뒤에는 loose · auto · tight 가운데 하나를 주세요: {0}", p)); if (level >= 0) throw new UsageException(I18n.T("--preset 과 단계(-l · --fast · --max · --store)는 함께 쓸 수 없습니다")); return (k.Value, 5);
        }

        /// <summary>t: 검사. 압축 파일 하나와 그 안의 항목 이름을 주면 예전처럼 그 항목만</summary>
        static int TestCmd(List<string> a, CancellationToken ct)
        {
            var o = new CheckOptions(); if (Cli.Flag(a, "--ask")) { a.Add("--ask"); o.Passwords.Add(Pw(a)); } for (string x; (x = Cli.Opt(a, "-p")) != null;) o.Passwords.Add(x); string report = Cli.Opt(a, "--report"), move = Cli.Opt(a, "--move"); Zip.ThreadOverride = Num(Cli.Opt(a, "-t"), "-t", 0, 64); o.Nested = Cli.Flag(a, "--nested"); o.Gentle = Cli.Flag(a, "--slow"); o.Sums = !Cli.Flag(a, "--no-sums"); bool rescue = Cli.Flag(a, "--rescue"); Unknown(a, true);
            if (a.Count < 1) { Cli.Err(I18n.T("검사할 압축 파일이나 폴더를 주세요.")); return 2; }
            if (a.Count > 1 && report == null && move == null && !rescue && File.Exists(a[0]) && a.Skip(1).All(x => !File.Exists(x) || !Check.Looks(x))) { Arc first = null; try { first = Archive.Open(a[0], o.Passwords.FirstOrDefault(), ct); } catch (Exception ex) when (!(ex is OperationCanceledException)) { } if (a.Skip(1).All(x => !File.Exists(x) && !Directory.Exists(x)) || first != null && a.Skip(1).All(x => { var s = Archive.Selector(new[] { x }); return first.Entries.Any(s); })) { if (o.Passwords.Count > 0) a.Add("-p=" + o.Passwords[0]); return Extract(a, ct, true); } }
            var miss = a.Where(p => !File.Exists(p) && !Directory.Exists(p) && Parts.Of(p, true).Files.Count(File.Exists) == 0).ToList(); if (miss.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", miss))); return 2; }
            var st = new CheckState { Rows = Check.Collect(a, ct) }; if (st.Rows.Count == 0) { Cli.Err(I18n.T("폴더 안에 압축 파일이 없습니다.")); return 2; } var last = DateTime.MinValue;
            Check.Run(st, o, r => { if (Cli.Quiet || Cli.Json) return; lock (o) { if (r.Done) { Cli.ProgressEnd(); string line = Check.Line(r); Cli.Out((r.Broken ? "! " : r.State == Health.Fine || r.State == Health.Shape ? "  " : "? ") + Check.Word(r.State) + "  " + Look.Show(r.Path) + (line.Length > 0 ? "  (" + line + ")" : "")); return; } if ((DateTime.Now - last).TotalMilliseconds < 200) return; last = DateTime.Now; Cli.Progress(I18n.F("검사 {0}% · {1}/s · {2} 남음  {3}", (int)(st.Part * 100), Kit.Size((long)st.Speed), st.Left < 0 ? "?" : Guess.Span(st.Left), Look.Show(r.Name, 50))); } }, ct); Cli.ProgressEnd();
            if (report != null) File.WriteAllText(report, report.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Check.Csv(st) : Check.Report(st), new System.Text.UTF8Encoding(false)); var saved = new List<object>(); if (rescue && !ct.IsCancellationRequested) foreach (var r in st.Rows.Where(r => r.State == Health.Damaged || r.State == Health.Cut)) try { string d = Check.RescueDir(r); var x = Check.Rescue(r, d, Cli.Quiet || Cli.Json ? null : CliProg("꺼내기"), ct); Cli.ProgressEnd(); saved.Add(new Dictionary<string, object> { ["from"] = r.Path, ["to"] = d, ["files"] = x.Files }); if (!Cli.Json) Cli.Out(I18n.F("{0}: 온전한 파일 {1}개를 꺼냈습니다", r.Name, x.Files) + " → " + d); } catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is LaException || ex is NotSupportedException || ex is UnauthorizedAccessException) { Cli.ProgressEnd(); Cli.Err(r.Name + ": " + I18n.T(ex.Message)); }
            int code = Check.Code(st); if (move != null && !ct.IsCancellationRequested) { var bad = st.Rows.Where(r => r.State == Health.Damaged || r.State == Health.Cut).ToList(); var errs = Check.Move(bad, Path.GetFullPath(move)); foreach (var e in errs) Cli.Err("! " + e); if (!Cli.Json && bad.Count > 0) Cli.Out(I18n.F("손상된 {0}개를 {1} (으)로 옮겼습니다", bad.Count - errs.Count, Path.GetFullPath(move))); }
            if (Cli.Json) { var one = st.Rows.Count == 1 ? Check.Json(st.Rows[0]) : new Dictionary<string, object>(); if (st.Rows.Count == 1) one["errors"] = (code == 0 ? new List<string>() : st.Rows[0].Bad.Select(b => b.Name + ": " + I18n.T(b.Why)).DefaultIfEmpty(I18n.T(st.Rows[0].Why)).ToList()).Cast<object>().ToList(); one["code"] = code; one["seconds"] = Math.Round(st.Seconds, 3); if (rescue) one["rescued"] = saved; one["archives"] = st.Rows.Select(r => (object)Check.Json(r)).ToList(); Cli.JsonOut(one); return code; }
            if (st.Rows.Count == 1) { var r = st.Rows[0]; if (r.Bad.Count > 1) foreach (var b in r.Bad.Take(30)) Cli.Err("! " + Look.Show(b.Name) + ": " + I18n.T(b.Why)); if (r.State == Health.Shape) Cli.Out(I18n.T(r.Proof)); Cli.Out(I18n.F("파일 {0}개 · {1} · {2}초 ({3} MB/s)", r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Seconds.ToString("0.00"), (r.Bytes / 1048576.0 / Math.Max(.001, r.Seconds)).ToString("0"))); string ad = Check.Advice(r); if (r.State != Health.Fine && ad.Length > 0) Cli.Out(ad); } else { Cli.Out(""); Cli.Out(I18n.F("{0}개 · {1} · {2}초", st.Rows.Count, Kit.Size(st.Total), st.Seconds.ToString("0.0")) + " · " + Check.Summary(st)); } foreach (var r in st.Rows.Where(r => r.Alarm >= 2).Take(20)) { Cli.Out(Look.Show(r.Name) + ":"); Cli.Out(Look.Text(r.Finds.Where(f => f.Level >= 2).ToList())); } return code;
        }
        static int SumCmd(List<string> a, CancellationToken ct)
        {
            var kinds = new List<SumKind>(); foreach (var (f, k) in new[] { ("--sha256", SumKind.Sha256), ("--sha512", SumKind.Sha512), ("--sha1", SumKind.Sha1), ("--md5", SumKind.Md5), ("--crc32", SumKind.Crc32), ("--sfv", SumKind.Crc32) }) if (Cli.Flag(a, f) && !kinds.Contains(k)) kinds.Add(k); string output = Cli.Opt(a, "-o"), value = Cli.Opt(a, "--is"); bool check = Cli.Flag(a, "--check"); Unknown(a, true); if (a.Count < 1) { Cli.Err(I18n.T("파일을 주세요. 예: packrat sum 백업.zip · packrat sum --check SHA256SUMS")); return 2; } var miss = a.Where(p => !File.Exists(p)).ToList(); if (miss.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", miss))); return 2; } var pr = Cli.Quiet || Cli.Json ? null : CliProg("계산"); var hits = new List<SumHit>(); int gone = 0;
            if (check || value != null)
            {
                if (value != null) { if (Sums.Parse(value).Count == 0) { Cli.Err(I18n.T("확인 값이 아닙니다 (CRC32 8자 · MD5 32자 · SHA-1 40자 · SHA-256 64자)")); return 2; } hits = Sums.Paste(a, value, pr, ct); } else foreach (var l in a) { string dir = Path.GetDirectoryName(Path.GetFullPath(l)); var w = Sums.Parse(File.ReadAllText(l)); foreach (var g in w.GroupBy(x => x.Name ?? Path.GetFileNameWithoutExtension(l))) { string f = Path.GetFullPath(Path.Combine(dir, g.Key.Replace('/', Path.DirectorySeparatorChar))); if (!File.Exists(f)) { gone++; if (!Cli.Json) { Cli.ProgressEnd(); Cli.Err(I18n.F("찾을 수 없음: {0}", Look.Show(g.Key))); } continue; } hits.AddRange(Sums.Compare(f, g.Select(x => (x, Path.GetFileName(l))).ToList(), pr, ct)); } }
                Cli.ProgressEnd(); bool ok = hits.Count > 0 && gone == 0 && hits.All(h => h.Same == true); if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["same"] = ok, ["missing"] = gone, ["files"] = hits.Select(h => (object)new Dictionary<string, object> { ["file"] = h.File, ["kind"] = Sums.Title(h.Kind), ["want"] = h.Want, ["got"] = h.Got, ["same"] = h.Same }).ToList() }); else foreach (var h in hits) Cli.Out((h.Same == true ? "  " : "! ") + Sums.Say(h)); if (hits.Count == 0 && gone == 0) Cli.Err(I18n.T("견줄 확인 값을 찾지 못했습니다")); return ok ? 0 : hits.Count == 0 && gone == 0 ? 2 : 3;
            }
            if (kinds.Count == 0) kinds.Add(SumKind.Sha256); if (output != null) { if (kinds.Count > 1) { Cli.Err(I18n.T("파일로 저장할 때는 한 가지만 고르세요.")); return 2; } if (File.Exists(output) && !Cli.Confirm(I18n.F("{0} 이(가) 이미 있습니다. 덮어쓸까요?", output))) return 1; string made = Sums.Write(a, kinds[0], output, pr, ct); Cli.ProgressEnd(); Cli.Out("→ " + made); return 0; }
            var res = a.Select(f => (f, Sums.Compute(f, kinds, pr, ct))).ToList(); Cli.ProgressEnd(); if (Cli.Json) Cli.JsonOut(res.Select(x => (object)new Dictionary<string, object>(x.Item2.ToDictionary(k => k.Key.ToString().ToLowerInvariant(), k => (object)k.Value)) { ["file"] = x.f }).ToList()); else foreach (var (f, h) in res) foreach (var k in kinds) Console.WriteLine(k == SumKind.Crc32 ? f + " " + h[k].ToUpperInvariant() : h[k] + "  " + f); return 0;
        }
        static int BenchCmd(List<string> a, CancellationToken ct)
        {
            bool big = Cli.Flag(a, "--long"); Cli.Flag(a, "--short"); Zip.ThreadOverride = Num(Cli.Opt(a, "-t"), "-t", 0, 64); bool keep = !Cli.Flag(a, "--no-keep"); Unknown(a, true); var miss = a.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList(); if (miss.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", miss))); return 2; }
            if (!Cli.Json && !Cli.Quiet) Cli.Err(I18n.T(big ? "1분쯤 걸립니다. 그동안 다른 무거운 작업은 쉬게 두면 정확합니다 (Ctrl+C 로 그만두기)" : "15초쯤 걸립니다. 그동안 다른 무거운 작업은 쉬게 두면 정확합니다 (Ctrl+C 로 그만두기)")); var r = Bench.Run(big, a.Select(Path.GetFullPath).ToList(), null, (p, s, row) => { if (!Cli.Quiet && !Cli.Json) Cli.Progress(I18n.F("재는 중 {0}%  {1}", (int)(p * 100), I18n.T(s))); }, ct); Cli.ProgressEnd(); if (r.Rows.Count == 0) { Cli.Err(I18n.T("압축할 내용이 없습니다.")); return 1; } if (keep && !r.Own) Bench.Keep(r);
            if (Cli.Json) { Cli.JsonOut(Bench.Json(r)); return 0; } Cli.Table(Bench.Head, r.Rows.Select(x => (IList<string>)Bench.Cells(x))); Cli.Out(Bench.Best(r)); foreach (var w in Bench.Warn(r)) Cli.Out("! " + w); return 0;
        }

        static int Extract(List<string> a, CancellationToken ct, bool test)
        {
            string pw = Pw(a), outDir = Cli.Opt(a, "-o"), th = Cli.Opt(a, "-t"); bool big = Cli.Flag(a, "--big");
            Zip.ThreadOverride = Num(th, "-t", 0, 64);
            bool here = Cli.Flag(a, "--here"), folder = Cli.Flag(a, "--folder"), skip = Cli.Flag(a, "--skip"), ren = Cli.Flag(a, "--rename"); if (a.Count > 0) Unknown(a.Take(1).ToList(), true); Unknown(a.Skip(1).Where(x => x.StartsWith("--")).ToList(), false);
            if (a.Count < 1) { Cli.Err(I18n.T("압축 파일을 주세요.")); return 2; }
            string path = Path.GetFullPath(a[0]);
            if (!File.Exists(path)) { Cli.Err(I18n.F("찾을 수 없음: {0}", path)); return 2; }
            var names = a.Count > 1 ? a.Skip(1).ToList() : null;
            var arc = Archive.Open(path, pw);
            if (arc.Kind == ArcKind.Zip && arc.Encrypted && string.IsNullOrEmpty(pw)) { Cli.Err(I18n.T("암호가 걸린 압축 파일입니다. -p 암호 로 알려 주세요.")); return 2; }
            if (arc.Kind == ArcKind.Zip && arc.Native && arc.Encrypted && !Zip.TryPassword(arc.Path, arc.Entries, pw)) { Cli.Err(I18n.T("암호가 틀렸습니다")); return 3; }
            string dest = test ? null : outDir != null ? Path.GetFullPath(outDir) : Archive.Dest(arc, here ? "here" : folder ? "folder" : "smart", Environment.CurrentDirectory);
            var conflict = Cli.Yes ? Conflict.Overwrite : skip ? Conflict.Skip : ren ? Conflict.Rename : Conflict.Skip;
            if (!test && !Cli.Yes && !skip && !ren)
            {
                int c = Archive.Conflicts(arc, dest, Archive.Selector(names));
                if (c > 0) conflict = Cli.Confirm(I18n.F("이미 있는 파일 {0}개를 덮어쓸까요? (아니요 = 건너뛰기)", c)) ? Conflict.Overwrite : Conflict.Skip;
            }
            arc.BigOk = big; OpResult r; try { r = Archive.Extract(arc, dest, names, conflict, CliProg(test ? "검사" : "풀기"), ct, test); } catch (BigException ex) { Cli.ProgressEnd(); Cli.Err(ex.Message + " " + I18n.T("그래도 풀려면 --big 을 붙이세요.")); return 4; }
            if (test) r.Output = null;
            Report(r, test ? "검사" : "풀기");
            if (test && r.Errors.Count == 0 && !Cli.Json) Cli.Out(I18n.T("이상 없음"));
            return r.Errors.Count > 0 ? 3 : 0;
        }

        static int ListCmd(List<string> a)
        {
            string pw = Pw(a);
            if (a.Count < 1) { Cli.Err(I18n.T("압축 파일을 주세요.")); return 2; }
            Unknown(a, true); var arc = Archive.Open(a[0], pw); if (arc.Broken != null) Cli.Err("! " + I18n.T(arc.Broken));
            if (Cli.Json) { Cli.JsonOut(arc.Entries.Select(e => (object)new Dictionary<string, object> { ["name"] = e.Name, ["dir"] = e.IsDir, ["size"] = e.USize, ["packed"] = e.CSize, ["time"] = e.Time.ToString("s"), ["encrypted"] = e.Encrypted }).ToList()); return arc.Broken != null ? 3 : 0; }
            Cli.Table(new[] { I18n.T("크기"), I18n.T("압축 크기"), I18n.T("수정한 날짜"), I18n.T("이름") },
                arc.Entries.Select(e => (IList<string>)new[] { e.IsDir ? "" : Kit.Size(e.USize), e.IsDir || e.CSize < 0 ? "" : Kit.Size(e.CSize), e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm"), Look.Show(e.Name) + (e.Encrypted ? " *" : "") }));
            Cli.Out(I18n.F("파일 {0}개 · {1} → {2}", arc.FileCount.ToString("N0"), Kit.Size(arc.Total), Kit.Size(new FileInfo(arc.Path).Length)));
            return arc.Broken != null ? 3 : 0;
        }

        static string NeedZip(string p) { string z = Path.GetFullPath(p); if (!File.Exists(z) || !Zip.IsZip(z)) throw new UsageException(I18n.F("ZIP 파일이 아닙니다: {0}", p)); return z; }

        static int RenameCmd(List<string> a, CancellationToken ct)
        {
            Unknown(a, true); if (a.Count != 3) { Cli.Err(I18n.T("ZIP 과 바꿀 항목, 새 이름을 주세요. 예: packrat rn 백업.zip 문서/옛것.txt 문서/새것.txt")); return 2; }
            string zip = NeedZip(a[0]), from = a[1].Replace('\\', '/').Trim('/'), to = a[2].Replace('\\', '/').Trim('/'); if (!to.Contains("/") && from.Contains("/")) to = from.Substring(0, from.LastIndexOf('/') + 1) + to;
            var r = Zip.Update(zip, null, null, null, Level.Normal, Cli.Quiet ? null : CliProg("이름 바꾸기"), ct, 0, null, null, new Dictionary<string, string> { [from] = to }); if (Cli.Json) Report(r, "이름 바꾸기"); else { Cli.ProgressEnd(); Cli.Out(from + " → " + to); } return 0;
        }
        static int NoteCmd(List<string> a, CancellationToken ct)
        {
            bool clear = Cli.Flag(a, "--clear"); if (a.Count < 1 || a.Count > 2 || clear && a.Count > 1) { Cli.Err(I18n.T("예: packrat note 백업.zip \"2026년 사진\" · 지우기는 --clear")); return 2; } string zip = NeedZip(a[0]);
            if (a.Count == 2 || clear) { Zip.Update(zip, null, null, null, Level.Normal, null, ct, 0, null, null, null, clear ? "" : a[1]); Cli.Out(I18n.T(clear ? "메모를 지웠습니다" : "메모를 적었습니다")); return 0; }
            string n = Zip.Note(zip); if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["note"] = n }); else if (n.Length == 0) Cli.Out(I18n.T("메모가 없습니다")); else foreach (var l in n.Replace("\r", "").Split('\n')) Console.WriteLine(Look.Show(l, 4000)); return 0;
        }
        static int LookCmd(List<string> a, CancellationToken ct)
        {
            string pw = Pw(a); Unknown(a, true); if (a.Count != 1) { Cli.Err(I18n.T("압축 파일을 주세요.")); return 2; } if (!File.Exists(a[0])) { Cli.Err(I18n.F("찾을 수 없음: {0}", a[0])); return 2; } var arc = Archive.Open(a[0], pw, ct); var l = Look.Scan(arc, ct);
            if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["files"] = arc.FileCount, ["size"] = arc.Total, ["broken"] = arc.Broken, ["findings"] = l.Select(f => (object)new Dictionary<string, object> { ["level"] = f.Level, ["id"] = f.Id, ["text"] = I18n.T(f.Text), ["count"] = f.Count, ["names"] = f.Names.Cast<object>().ToList() }).ToList() });
            else { if (arc.Broken != null) Cli.Err("! " + I18n.T(arc.Broken)); Cli.Out(l.Count == 0 ? I18n.T("눈에 띄는 것이 없습니다. 바이러스 검사는 아니니, 모르는 사람이 보낸 파일은 그래도 조심하세요.") : Look.Text(l)); }
            return l.Any(f => f.Level == 3) ? 4 : arc.Broken != null ? 3 : 0;
        }
        static int CompareCmd(List<string> a, CancellationToken ct)
        {
            string pw = Pw(a); bool all = Cli.Flag(a, "--all"); Unknown(a, true); if (a.Count != 2) { Cli.Err(I18n.T("비교할 두 가지(압축 파일 또는 폴더)를 주세요. 예: packrat cmp 백업.zip 문서")); return 2; } foreach (var p in a) if (!File.Exists(p) && !Directory.Exists(p)) { Cli.Err(I18n.F("찾을 수 없음: {0}", p)); return 2; }
            Arc A(string p) => Directory.Exists(p) ? null : Archive.Open(p, pw, ct); var r = Compare.Run(A(a[0]), a[0], A(a[1]), a[1], Cli.Quiet || Cli.Json ? null : CliProg("비교"), ct); Cli.ProgressEnd(); var rows = r.Rows.Where(x => all || x.Kind != DiffKind.Same).ToList();
            if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["equal"] = r.Equal, ["rows"] = rows.Select(x => (object)new Dictionary<string, object> { ["name"] = x.Name, ["kind"] = x.Kind.ToString().ToLowerInvariant(), ["sizeA"] = x.SizeA, ["sizeB"] = x.SizeB }).ToList(), ["errors"] = r.Errors.Cast<object>().ToList() });
            else { foreach (var e in r.Errors.Take(30)) Cli.Err("! " + Look.Show(e, 2000)); if (rows.Count > 0 && !Cli.Quiet) Cli.Table(new[] { I18n.T("결과"), I18n.T("왼쪽"), I18n.T("오른쪽"), I18n.T("이름") }, rows.Select(x => (IList<string>)new[] { Compare.Word(x.Kind), x.SizeA < 0 ? "" : Kit.Size(x.SizeA), x.SizeB < 0 ? "" : Kit.Size(x.SizeB), Look.Show(x.Name) })); Cli.Out(Compare.Summary(r)); }
            return r.Errors.Count > 0 ? 3 : r.Equal ? 0 : 1;
        }
        static int GuessCmd(List<string> a, CancellationToken ct)
        {
            bool three = Cli.Flag(a, "--presets"); var (kind, level) = Strength(a); var pats = new List<string>(); for (string x; (x = Cli.Opt(a, "-x")) != null;) pats.Add(x); Unknown(a, true); if (a.Count < 1) { Cli.Err(I18n.T("재 볼 파일이나 폴더를 주세요. 예: packrat guess 사진")); return 2; }
            var miss = a.Where(p => !File.Exists(p) && !Directory.Exists(p)).ToList(); if (miss.Count > 0) { Cli.Err(I18n.F("찾을 수 없음: {0}", string.Join(", ", miss))); return 2; } var fm = Tar.Formats().Where(f => f.ext != ".rar").ToList(); var r = Guess.Run(a.Select(Path.GetFullPath).ToList(), fm.SelectMany(f => (three ? Presets.Three : new[] { kind }).Select(k => (f.ext, k, level))).ToList(), Excl.Parse(pats), Cli.Quiet || Cli.Json ? null : (Action<double, string>)((p, n) => Cli.Progress(I18n.F("{0} {1}%  {2}", I18n.T("재 보는 중"), (int)(p * 100), n))), null, ct); Cli.ProgressEnd();
            if (Cli.Json) { Cli.JsonOut(new Dictionary<string, object> { ["files"] = r.Files, ["bytes"] = r.Bytes, ["sampled"] = r.Sampled, ["formats"] = r.Rows.Select(x => (object)new Dictionary<string, object> { ["ext"] = x.Ext, ["preset"] = Presets.Key(x.Kind), ["why"] = x.Why, ["size"] = x.Size, ["seconds"] = Math.Round(x.Seconds, 1) }).ToList() }); return 0; }
            Cli.Table(new[] { I18n.T("형식"), I18n.T("세기"), I18n.T("크기"), I18n.T("줄어듦"), I18n.T("시간") }, r.Rows.Select(x => (IList<string>)new[] { x.Name, Presets.Name(x.Kind), Kit.Size(x.Size), Math.Max(0, 100 - x.Size * 100 / Math.Max(1, r.Bytes)) + "%", Guess.Span(x.Seconds) })); Cli.Out(I18n.F("파일 {0}개 · {1} 가운데 {2} 을(를) 압축해 보고 어림했습니다. 실제와 다를 수 있습니다.", r.Files.ToString("N0"), Kit.Size(r.Bytes), Kit.Size(r.Sampled))); return 0;
        }
        static int StashCmd(List<string> a, CancellationToken ct)
        {
            int n = Num(Cli.Opt(a, "-n") ?? "5", "-n", 2, Stash.Most), lose = Num(Cli.Opt(a, "--lose") ?? Math.Min(2, n - 1).ToString(), "--lose", 0, n - 1); var dirs = new List<string>(); for (string x; (x = Cli.Opt(a, "-o")) != null;) dirs.Add(x); Unknown(a, true);
            if (a.Count != 1 || !File.Exists(a[0])) { Cli.Err(I18n.T("나눌 파일 하나를 주세요. 폴더는 먼저 압축하세요. 예: packrat stash 백업.zip -n 5 --lose 2")); return 2; } if (dirs.Count == 0) dirs.Add(Path.GetDirectoryName(Path.GetFullPath(a[0])));
            var ps = Stash.Split(a[0], dirs, n - lose, lose, Cli.Quiet || Cli.Json ? null : CliProg("나누기"), ct); Cli.ProgressEnd(); if (Cli.Json) { Cli.JsonOut(new Dictionary<string, object> { ["need"] = n - lose, ["pieces"] = ps.Select(p => (object)p.File).ToList() }); return 0; } foreach (var p in ps) Cli.Out("→ " + p.File); Cli.Out(I18n.F("조각 {0}개 가운데 {1}개만 있으면 되살립니다. 조각은 암호가 아니니, 비밀은 암호 ZIP 으로 만든 뒤 나누세요.", n, n - lose)); return 0;
        }
        static int GatherCmd(List<string> a, CancellationToken ct)
        {
            string dir = Cli.Opt(a, "-o"); bool check = Cli.Flag(a, "--check"), fill = Cli.Flag(a, "--refill"); Unknown(a, true); if (a.Count < 1) { Cli.Err(I18n.T("조각이나 조각이 있는 폴더를 주세요. 예: packrat gather 백업.zip.1-5.stash D:\\조각")); return 2; }
            var ps = Stash.Find(a); if (ps.Count == 0) { Cli.Err(I18n.T("조각을 찾지 못했습니다.")); return 1; } var z = ps[0]; var pr = Cli.Quiet || Cli.Json ? null : CliProg(check ? "검사" : "조각 모으기");
            if (check)
            {
                Stash.Check(ps, pr, ct); Cli.ProgressEnd(); int good = ps.Count(p => p.Bad == 0); if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["name"] = z.Name, ["need"] = z.K, ["total"] = z.K + z.M, ["pieces"] = ps.Select(p => (object)new Dictionary<string, object> { ["file"] = p.File, ["number"] = p.Index + 1, ["damaged"] = p.Bad }).ToList() });
                else { Cli.Table(new[] { I18n.T("번호"), I18n.T("상태"), I18n.T("파일") }, ps.Select(p => (IList<string>)new[] { (p.Index + 1).ToString(), p.Bad == 0 ? I18n.T("온전함") : I18n.F("상한 곳 {0}", p.Bad), p.File })); Cli.Out(I18n.F("{0}: 온전한 조각 {1}개 · 필요한 조각 {2}개 · 모두 {3}개", Look.Show(z.Name), good, z.K, z.K + z.M)); } return good >= z.K + z.M ? 0 : good >= z.K ? 1 : 3;
            }
            if (fill) { var m = Stash.Refill(ps, dir ?? Path.GetDirectoryName(Path.GetFullPath(z.File)), pr, ct); Cli.ProgressEnd(); if (Cli.Json) Cli.JsonOut(new Dictionary<string, object> { ["made"] = m.Cast<object>().ToList() }); else { foreach (var f in m) Cli.Out("→ " + f); Cli.Out(m.Count == 0 ? I18n.T("모든 조각이 온전합니다") : I18n.F("조각 {0}개를 다시 만들었습니다", m.Count)); } return 0; }
            var r = Stash.Join(ps, dir ?? Path.GetDirectoryName(Path.GetFullPath(z.File)), pr, ct); Report(r, "조각 모으기"); return 0;
        }

        static int Formats()
        {
            Cli.Out(I18n.T("만들기") + ": " + string.Join("  ", Tar.Formats().Select(f => f.name)) + "  " + (Tar.Available ? I18n.T("(ZIP 암호는 AES-256)") : ""));
#if LINUX
            Cli.Out(I18n.T("풀기") + ": zip 7z rar tar gz tgz xz bz2 zst" + (La.Ok ? " cab iso cpio lzh" : "  " + I18n.T("(cab · iso · lzh 는 libarchive 를 설치하면)")));
#else
            Cli.Out(I18n.T("풀기") + ": zip" + (Tar.Available ? " 7z rar tar gz tgz xz bz2 zst cab iso cpio lzh" : " gz"));
#endif
            Cli.Out("tar: " + (Tar.Available ? Tar.Version.Split('\n')[0] : I18n.T("없음 (Windows 10 1803 이상에 들어 있음)")));
            Cli.Out(I18n.F("스레드: {0}", Zip.Threads));
            return 0;
        }
    }
}
