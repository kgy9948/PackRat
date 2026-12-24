// Windows 와 함께 시작: 끄기 · 로그인하면(일반 / 관리자 조용히 / 관리자 + 알림 / 켤 때마다 UAC) · 컴퓨터가 켜지면(로그인하기 전, 뒤에서 도는 부분만)
//   일반 · UAC  → HKCU Run          관리자 · 부팅 → 작업 스케줄러 \NAMU.LABS\<앱>
//   · 상태는 설정 파일이 아니라 진짜 Run 값 · 작업에서 읽는다
//   · 관리자 권한 작업은 보호된 파일만 실행한다 (Protected.cs). 앱이 일반 프로그램도 바꿀 수 있는 폴더에 있으면 거절하고, 복사본을 만들지 물어본다
//   · 작업 → NowStart.exe (깨끗한 환경 변수, 비정상 종료하면 다시 켜기) → 앱.  인자는 고정이고 환경 변수 · 스크립트를 쓰지 않는다
//   앱에서 할 일: Kit.Meta.Auto = new AutoStartSpec{…} · Main 첫머리에 if (AutoStart.Handle(args, out code)) return code; · AutoStart.Begin(args) · 설정에 AutoStart.Card(…)
//                · 명령줄 autostart → AutoStart.Cli(a) · 제거 명령(cleanup.exec)에서 AutoStart.RemoveAll() · Main 끝에 return Kit.ExitCode
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml;
using Microsoft.Win32;
using NowKit.UI;

namespace NowKit
{
    /// <summary>이 앱에서 고를 수 있는 것과 앱에 맞춘 설명</summary>
    public sealed class AutoStartSpec
    {
        /// <summary>보여 줄 방식 (off 는 늘 있음)</summary>
        public string[] Modes = { "normal", "admin-quiet", "admin-notify", "admin-uac" };
        /// <summary>알림 영역으로만 켤 수 있음</summary>
        public bool Tray = true;
        /// <summary>이 앱만의 한 줄 설명 (방식 → 글). 없으면 공통 글</summary>
        public Dictionary<string, string> Notes = new Dictionary<string, string>();
        /// <summary>로그인 전 시작을 못 고르는 까닭 (Modes 에 boot 가 없을 때)</summary>
        public string NoBoot;
        /// <summary>관리자 방식 가운데 일부러 넣지 않은 것이 있을 때 그 까닭</summary>
        public string NoAdmin;
        /// <summary>로그인 전에는 내 계정의 보통 권한으로만 돔 (네트워크에서 접속을 받는 앱). 아니면 관리자 권한</summary>
        public bool BootLimited;
        /// <summary>예전 관리자 작업을 바꿀 방식</summary>
        public string OldTask = "admin-quiet";
        /// <summary>(관리자 쪽) 작업을 만든 뒤 · 치운 뒤 앱이 할 일 (예: 방화벽 규칙에 켜질 exe 를 더함)</summary>
        public Action<string> Installed; public Action Removed;
        /// <summary>예전 버전이 만든 작업 이름 (\NAMU.LABS\<앱> 말고 다른 것) · 예전 Run 값의 뜻 (인자 → 방식)</summary>
        public string[] OldTasks = new string[0];
        public Func<string, string> OldRun = a => "normal";
    }

    /// <summary>지금 상태 (진짜 Windows 에서 읽은 것)</summary>
    public sealed class AutoState
    {
        public string Mode = "off";
        public int Delay;
        public bool Window;              // 창을 엶 (아니면 알림 영역으로만)
        public bool Visible;             // boot: 로그인하면 알림 영역 아이콘도 켬
        public string Target = "";       // 실제로 켜지는 exe
        public bool Copy;                // 보호된 복사본을 씀
        public bool Paused;              // 작업 관리자 · 작업 스케줄러에서 꺼 둠
        /// <summary>null = 괜찮음. old = 예전 방식의 관리자 작업, unsafe = 바꿔치기할 수 있는 파일, missing = 파일이 없음, version = 복사본이 옛 버전, moved = 다른 곳을 가리킴</summary>
        public string Problem;
        public bool Task => Mode == "boot" || Mode == "admin-quiet" || Mode == "admin-notify";
    }

    /// <summary>저절로 켜졌을 때 앱이 볼 것</summary>
    public sealed class AutoLaunch { public string Mode = ""; public bool Window; public bool Boot => Mode == "boot"; public bool Notify => Mode == "admin-notify"; }

    /// <summary>Run 값 · 작업 스케줄러. 시험에서는 가짜 (파일)</summary>
    interface IAutoSys
    {
        bool Elevated { get; }
        string Task(string path); void Register(string path, string xml, bool s4u, string sddl); void Delete(string path); void Start(string path); void Stop(string path);
        string Run(string name); bool RunOff(string name); void SetRun(string name, string cmd);
        int Elevate(string args);
    }

    public static class AutoStart
    {
        public static readonly string[] All = { "off", "normal", "admin-quiet", "admin-notify", "admin-uac", "boot" };
        public const int Ok = 0, Failed = 1, Usage = 2, NeedCopy = 3, NotAdminAccount = 4, Canceled = 5;
        const string AdminArg = "--autostart-admin";
        static AutoStartSpec Spec => Kit.Meta.Auto;
        static string App => Kit.Meta.Name;
        public static string TaskPath => "NAMU.LABS\\" + App;
        /// <summary>예전 작업 이름들: 앱이 따로 적은 것 + 앱의 옛 이름으로 만든 것</summary>
        static IEnumerable<string> Olds => Spec.OldTasks.Concat(Kit.Meta.OldNames.Select(n => "NAMU.LABS\\" + n));
        static string OldNameOf(string task) => Kit.Meta.OldNames.FirstOrDefault(n => task == "NAMU.LABS\\" + n);
        public static string UserSid { get { using (var id = WindowsIdentity.GetCurrent()) return id.User.Value; } }
        /// <summary>창이 있는 exe (터미널에서는 콘솔용 사본 .com 이 돌고 있을 수 있음)</summary>
        static string GuiExe { get { var e = Path.ChangeExtension(Kit.ExePath, ".exe"); return File.Exists(e) ? e : Kit.ExePath; } }

        static IAutoSys _sys;
        internal static IAutoSys Sys => _sys ?? (_sys = !Kit.IsAdmin && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM")) ? new SimSys(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM")) : (IAutoSys)new RealSys());
        public static bool Simulated => Sys is SimSys;

        // ═══════════ 작업 XML ═══════════
        /// <summary>작업 정의. 경로 · 인자는 모두 고정된 글자이고, 사용자는 SID 로 적음</summary>
        public static string Xml(string mode, int delay, bool window, string sid, string launcher, string target, bool limited = false)
        {
            string E(string s) => SecurityElement.Escape(s); bool boot = mode == "boot";
            string wait = delay > 0 ? "<Delay>PT" + delay + "S</Delay>" : "";
            string trig = boot ? "<BootTrigger><Enabled>true</Enabled>" + wait + "</BootTrigger>" : "<LogonTrigger><Enabled>true</Enabled>" + wait + "<UserId>" + E(sid) + "</UserId></LogonTrigger>";
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Author>NAMU.LABS</Author><Description>" + E(App + (boot ? " — start when the computer starts" : " — start when you sign in")) + "</Description></RegistrationInfo>\r\n" +
                "  <Triggers>" + trig + "</Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + E(sid) + "</UserId><LogonType>" + (boot ? "S4U" : "InteractiveToken") + "</LogonType><RunLevel>" + (limited ? "LeastPrivilege" : "HighestAvailable") + "</RunLevel></Principal></Principals>\r\n" +
                "  <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>" +
                "<AllowHardTerminate>true</AllowHardTerminate><StartWhenAvailable>false</StartWhenAvailable><RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable><IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>" +
                "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><Hidden>false</Hidden><RunOnlyIfIdle>false</RunOnlyIfIdle><WakeToRun>false</WakeToRun><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority>" +
                "<RestartOnFailure><Interval>PT1M</Interval><Count>3</Count></RestartOnFailure></Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>" + E(launcher) + "</Command><Arguments>" + E("\"" + target + "\" --autostart " + mode + (window ? " --window" : "")) + "</Arguments><WorkingDirectory>" + E(Path.GetDirectoryName(launcher)) + "</WorkingDirectory></Exec></Actions>\r\n</Task>\r\n";
        }
        /// <summary>작업을 고칠 수 있는 것은 관리자 · SYSTEM 뿐, 사용자는 보기 · 켜기만</summary>
        internal static string Sddl(string sid) => "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;" + sid + ")";

        static List<string> Words(string s)
        {
            var r = new List<string>(); var b = new StringBuilder(); bool q = false, any = false;
            foreach (char c in s ?? "") { if (c == '"') { q = !q; any = true; } else if (c == ' ' && !q) { if (any || b.Length > 0) r.Add(b.ToString()); b.Clear(); any = false; } else b.Append(c); }
            if (any || b.Length > 0) r.Add(b.ToString()); return r;
        }
        static int DelayOf(List<string> w) { int i = w.IndexOf("--delay"); return i >= 0 && i + 1 < w.Count && int.TryParse(w[i + 1], out var n) ? Math.Max(0, Math.Min(300, n)) : 0; }
        static string ModeOf(List<string> w) { int i = w.IndexOf("--autostart"); return i >= 0 && i + 1 < w.Count && All.Contains(w[i + 1]) ? w[i + 1] : null; }

        sealed class TaskInfo { public string Command = "", Args = "", Run = "", Logon = "", User = ""; public bool Enabled = true, Boot, Logon_; public int Delay; }
        static TaskInfo ParseTask(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            var d = new XmlDocument { XmlResolver = null }; d.LoadXml(xml.TrimStart('\uFEFF'));
            string V(string n) => d.SelectSingleNode("//*[local-name()='" + n + "']")?.InnerText.Trim() ?? "";
            var t = new TaskInfo { Command = V("Command").Trim('"'), Args = V("Arguments"), Run = V("RunLevel") == "" ? "LeastPrivilege" : V("RunLevel") /* Windows 는 기본값을 적지 않음 */, Logon = V("LogonType"), User = d.SelectSingleNode("//*[local-name()='Principal']/*[local-name()='UserId']")?.InnerText.Trim() ?? "" };
            t.Enabled = !string.Equals(d.SelectSingleNode("//*[local-name()='Settings']/*[local-name()='Enabled']")?.InnerText, "false", StringComparison.OrdinalIgnoreCase);
            t.Boot = d.SelectSingleNode("//*[local-name()='BootTrigger']") != null; t.Logon_ = d.SelectSingleNode("//*[local-name()='LogonTrigger']") != null;
            try { var dl = V("Delay"); if (dl.Length > 0) t.Delay = (int)XmlConvert.ToTimeSpan(dl).TotalSeconds; } catch { }
            return t;
        }

        // ═══════════ 읽기 ═══════════
        public static AutoState Demo;
        /// <summary>지금 상태. deep = 파일 권한까지 확인 (조금 걸림)</summary>
        public static AutoState Read(bool deep = false)
        {
            if (Demo != null) return Demo;
            var s = new AutoState();
            string run = Sys.Run(App); var rw = Words(run); string rmode = run == null ? null : ModeOf(rw) ?? Spec.OldRun(string.Join(" ", rw.Skip(1)));
            TaskInfo t = null; string at = null;
            foreach (var p in new[] { TaskPath }.Concat(Olds)) { try { t = ParseTask(Sys.Task(p)); } catch (Exception ex) { Kit.Log("작업 읽기 실패: " + ex.Message); } if (t != null) { at = p; break; } }
            if (t != null)
            {
                var w = Words(t.Args); var m = ModeOf(w); bool ours = m != null && Protected.Same(t.Command, Protected.Launcher) && w.Count > 0 && at == TaskPath;
                s.Mode = m ?? (t.Boot ? "boot" : t.Run == "HighestAvailable" ? "admin-quiet" : "normal");
                s.Delay = t.Delay; s.Window = m != null ? w.Contains("--window") : !w.Contains("--tray"); s.Paused = !t.Enabled; s.Visible = s.Mode == "boot" && run != null && !Sys.RunOff(App);
                s.Target = ours ? w[0] : t.Command; s.Copy = ours && Protected.Same(s.Target, Protected.CopyExe);
                if (OldNameOf(at) is string on && m != null && Protected.Same(t.Command, Path.Combine(Protected.HomeOf(on), "NowStart.exe"))) s.Problem = "renamed";   // 앱의 옛 이름으로 만든 작업: 방식은 그대로, 새 이름으로 다시 만들면 됨
                else if (!File.Exists(s.Target) || ours && !File.Exists(Protected.Launcher)) s.Problem = "missing";
                else if (!ours) s.Problem = "old";
                else if (Protected.Sha(Protected.Launcher) != NowStart.Sha256 || deep && (!Protected.Check(Protected.Home, true, out _) || !s.Copy && !Protected.Check(Path.GetDirectoryName(s.Target), true, out _))) s.Problem = "unsafe";
                else if (s.Copy && Protected.CopyVersion is Version cv && cv < Updater.Current) s.Problem = "version";
                else if (!s.Copy && !Protected.IsCopy && !Protected.Same(s.Target, GuiExe)) s.Problem = "moved";
                return s;
            }
            if (run == null) return s;
            s.Mode = rmode; s.Delay = DelayOf(rw); s.Window = ModeOf(rw) != null ? rw.Contains("--window") : !rw.Contains("--tray"); s.Paused = Sys.RunOff(App);
            s.Target = rw.Count > 0 ? rw[0] : "";
            if (!File.Exists(s.Target)) s.Problem = "missing"; else if (!Protected.Same(s.Target, GuiExe) && !Protected.IsCopy) s.Problem = "moved";
            return s;
        }

        /// <summary>앱이 지금 자리에 있는 채로 관리자 권한 · 부팅 시작에 쓸 수 있는가 (일반 프로그램이 바꿀 수 없는 폴더)</summary>
        public static bool InPlace(out string why) { why = null; return !Protected.IsCopy && Protected.Check(Path.GetDirectoryName(GuiExe), true, out why); }

        // ═══════════ 바꾸기 (사용자 쪽) ═══════════
        /// <summary>바꾸고 진짜로 그렇게 됐는지 다시 읽어 확인. copy = 보호된 복사본을 만들어도 됨. 관리자 확인(UAC)은 필요할 때 한 번만</summary>
        public static int Set(string mode, int delay, bool window, bool visible, bool copy, out string err)
        {
            err = null; delay = Math.Max(0, Math.Min(300, delay));
            if (mode != "off" && !Spec.Modes.Contains(mode) || !All.Contains(mode)) { err = Why(Usage); return Usage; }
            if (!Spec.Tray) window = true; if (mode == "boot") window = false;
            bool task = mode == "boot" || mode == "admin-quiet" || mode == "admin-notify";
            if (mode.StartsWith("admin") || mode == "boot") if (!AdminAccount) { err = Why(NotAdminAccount); return NotAdminAccount; }
            if (task && !copy && !Protected.IsCopy && !InPlace(out _)) { err = Why(NeedCopy); return NeedCopy; }
            // Run 값은 먼저 만들어 둠 (복사본이 스스로를 치우고 나면 원래 앱의 자리를 알 수 없음)
            string run = mode == "boot" ? visible && Spec.Modes.Contains("normal") ? Cmd("normal", 0, false) : null : task || mode == "off" ? null : Cmd(mode, delay, window);
            try
            {
                bool had = new[] { TaskPath }.Concat(Olds).Any(p => Sys.Task(p) != null);
                if (task || had || Directory.Exists(Protected.Home) && !Protected.IsCopy)
                {
                    // 작업이 없는데 폴더만 남은 경우(끈 뒤 쓰고 있어 못 지운 것)는 관리자 확인을 띄우지 않고 그대로 둠
                    if (task || had || Sys.Elevated)
                    {
                        int c = Admin(task ? "set " + mode + " " + delay + " " + (window ? "window" : "tray") + " " + (copy ? "copy" : "inplace") + " " + UserSid : "remove " + UserSid);
                        if (c != Ok) { err = Why(c); return c; }
                    }
                }
                if (run != Sys.Run(App) || run != null && Sys.RunOff(App)) Sys.SetRun(App, run);
                var now = Read();
                bool good = now.Mode == mode && !now.Paused && (mode == "off" || now.Delay == delay && now.Window == window && now.Problem == null);
                if (!good) { err = I18n.T("Windows 에 바뀐 값이 남지 않았습니다. 회사 정책이나 보안 프로그램이 막았을 수 있습니다."); return Failed; }
                Kit.Log("자동 실행: " + mode + (delay > 0 ? " " + delay + "초 뒤" : "") + (now.Copy ? " (보호된 복사본)" : ""));
                return Ok;
            }
            catch (Exception ex) { err = (ex.InnerException ?? ex).Message; Kit.Log("자동 실행 바꾸기 실패: " + ex); return Failed; }
        }
        // Run 값은 설치한 앱(복사본이면 원래 앱)을 가리킴
        static string Cmd(string mode, int delay, bool window) => "\"" + (Protected.IsCopy ? Protected.CopySource ?? GuiExe : GuiExe) + "\" --autostart " + mode + (delay > 0 ? " --delay " + delay : "") + (window ? " --window" : "");

        /// <summary>(시험) 가짜 관리자 확인을 거쳐 불린 쪽</summary>
        public static void SimElevate() { if (Sys is SimSys s) s.Up = true; }
        /// <summary>지금 등록된 것이 이 설치본(또는 그 복사본)의 것인가</summary>
        public static bool IsMine()
        {
            foreach (var p in new[] { TaskPath }.Concat(Olds)) { var t = ParseTask(Sys.Task(p)); if (t != null) return Mine(t); }
            var w = Words(Sys.Run(App)); return MyRun(w);
        }
        public static bool NeedsAdminToRemove { get { try { return Directory.Exists(Protected.Home) || new[] { TaskPath }.Concat(Olds).Any(p => { var t = ParseTask(Sys.Task(p)); return t != null && Mine(t); }); } catch { return false; } } }
        static int Admin(string args) => Sys.Elevated ? Serve(args.Split(' ')) : Sys.Elevate(AdminArg + " " + args);

        public static string Why(int code)
        {
            switch (code)
            {
                case NeedCopy: return I18n.F("{0} 이(가) 있는 폴더는 다른 프로그램도 파일을 바꿀 수 있어서, 그대로는 이 방식으로 켤 수 없습니다. 관리자만 바꿀 수 있는 폴더에 복사본을 두면 쓸 수 있습니다.", Kit.Meta.Title);
                case NotAdminAccount: return I18n.T("지금 Windows 계정은 관리자 계정이 아니어서 이 방식을 쓸 수 없습니다. '일반 실행' 을 고르세요.");
                case Canceled: return I18n.T("관리자 확인을 취소해서 바꾸지 않았습니다.");
                case Usage: return I18n.T("이 앱에서는 고를 수 없는 방식입니다.");
                default: return I18n.T("바꾸지 못했습니다. 자세한 까닭은 로그에 적었습니다.");
            }
        }

        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int cls, out int v, int len, out int ret);
        /// <summary>UAC 에서 자기 계정으로 관리자 권한을 받을 수 있는 계정인가</summary>
        static bool AdminAccount { get { if (Simulated || Kit.IsAdmin) return true; using (var id = WindowsIdentity.GetCurrent()) return GetTokenInformation(id.Token, 18, out int v, 4, out _) && v == 3; } }

        // ═══════════ 관리자 쪽 ═══════════
        /// <summary>Main 의 첫머리: 관리자 권한으로 불린 자동 실행 명령이면 처리하고 true</summary>
        public static bool Handle(string[] args, out int code)
        {
            code = 0;
            int af = Array.IndexOf(args, "--after");   // 스스로 업데이트하고 다시 켤 때: 옛 프로세스가 끝나길 기다림
            if (af >= 0 && af + 1 < args.Length && int.TryParse(args[af + 1], out int old)) try { using (var p = Process.GetProcessById(old)) p.WaitForExit(30000); } catch { }
            if (Kit.Meta.OldNames.Length > 0 && Sys.Elevated && (Protected.OldCopy != null || args.Length == 1 && args[0] == "--take-over"))
            {
                try { code = Rename(); } catch (Exception ex) { Kit.Log("자동 실행 이름 바꾸기 실패: " + ex.Message); code = Failed; }
                if (code == Ok || args.Length == 1 && args[0] == "--take-over") return true;
                code = 0;   // 못 바꿨으면 이번에는 옛 자리에서 그대로 돎
            }
            else if (args.Length == 1 && args[0] == "--take-over") return true;
            if (args.Length < 2 || args[0] != AdminArg) return false;
            if (Sys is SimSys sim) sim.Up = true;
            code = Sys.Elevated ? Serve(args.Skip(1).ToArray()) : Failed;
            return true;
        }
        static int Serve(string[] a)
        {
            try
            {
                if (a[a.Length - 1] != UserSid) return NotAdminAccount;   // UAC 에서 다른 관리자 계정을 넣었음 → 그 계정 것을 만들면 안 됨
                if (a[0] == "remove") { RemoveTasks(); return Ok; }
                if (a[0] != "set" || a.Length != 6 || !Spec.Modes.Contains(a[1]) || !int.TryParse(a[2], out int delay) || delay < 0 || delay > 300) return Usage;
                return Install(a[1], delay, a[3] == "window", a[4] == "copy");
            }
            catch (Exception ex) { Kit.Log("자동 실행 (관리자) 실패: " + ex); return Failed; }
        }
        static int Install(string mode, int delay, bool window, bool copy)
        {
            string target;
            if (Protected.IsCopy) { target = Protected.CopyExe; Protected.Prepare(null, null, null); }
            else if (Protected.OldCopy == null && InPlace(out _)) { target = GuiExe; Protected.Prepare(null, null, null); }
            else if (copy) { StopOthers(); target = Protected.CopyExe; Protected.Prepare(Protected.SelfBytes(), _source ?? GuiExe, _dataDir ?? Kit.DataDir); }
            else return NeedCopy;
            // 마지막으로 진짜 권한을 읽어 확인한 다음에만 등록
            if (!Protected.Check(Protected.Home, true, out var why) || !Protected.Check(target, false, out why)) { Kit.Log("자동 실행: 보호된 폴더의 권한 확인 실패 — " + why); return Failed; }
            string xml = Xml(mode, delay, window, UserSid, Protected.Launcher, target, mode == "boot" && Spec.BootLimited);
            try { Sys.Stop(TaskPath); } catch { }
            Sys.Register(TaskPath, xml, mode == "boot", Sddl(UserSid));
            TaskInfo got = ParseTask(Sys.Task(TaskPath)), want = ParseTask(xml);
            if (got == null || got.Command != want.Command || got.Args != want.Args || got.Run != want.Run || got.Logon != want.Logon || got.Boot != want.Boot || got.Logon_ != want.Logon_) { Kit.Log("자동 실행: 등록한 작업이 다르게 저장됨"); try { Sys.Delete(TaskPath); } catch { } return Failed; }
            foreach (var o in Olds) if (Sys.Task(o) != null) { if (OldNameOf(o) != null && Protected.OldCopy == null) try { Sys.Stop(o); } catch { } Sys.Delete(o); }
            if (Protected.OldCopy == null) { StopOld(); foreach (var n in Kit.Meta.OldNames) try { Protected.Wipe(Protected.HomeOf(n)); } catch (Exception ex) { Kit.Log("옛 이름의 보호된 폴더: " + ex.Message); } }
            if (target == GuiExe && File.Exists(Protected.CopyExe)) Protected.DropCopy();
            try { Spec.Installed?.Invoke(target); } catch (Exception ex) { Kit.Log("자동 실행: 뒤처리 실패 — " + ex.Message); }
            if (mode == "boot") try { Sys.Start(TaskPath); } catch (Exception ex) { Kit.Log("자동 실행: 바로 켜기 실패 (다음 부팅부터 켜짐) — " + ex.Message); }
            return Ok;
        }
        static void RemoveTasks()
        {
            foreach (var p in new[] { TaskPath }.Concat(Olds)) if (Sys.Task(p) != null) { try { Sys.Stop(p); } catch { } Sys.Delete(p); }
            StopOthers(); StopOld(); Protected.Wipe();
            try { Spec.Removed?.Invoke(); } catch (Exception ex) { Kit.Log("자동 실행: 치운 뒤 할 일 실패 — " + ex.Message); }
        }
        /// <summary>보호된 폴더에서 돌고 있는 것 끝내기 (나와 나를 켠 NowStart 는 빼고)</summary>
        static void StopOthers()
        {
            if (Protected.IsCopy) return;
            foreach (var n in new[] { "NowStart", App })
                foreach (var p in Process.GetProcessesByName(n))
                    using (p) try { if (p.Id != Process.GetCurrentProcess().Id && Protected.Under(p.MainModule.FileName, Protected.Home)) { p.Kill(); p.WaitForExit(8000); } } catch { }
        }

        /// <summary>옛 이름의 보호된 폴더에서 돌고 있는 것 끝내기</summary>
        static void StopOld()
        {
            foreach (var o in Kit.Meta.OldNames)
                foreach (var n in new[] { "NowStart", o })
                    foreach (var p in Process.GetProcessesByName(n))
                        using (p) try { if (p.Id != Process.GetCurrentProcess().Id && Protected.Under(p.MainModule.FileName, Protected.HomeOf(o))) { p.Kill(); p.WaitForExit(8000); } } catch { }
        }

        /// <summary>(관리자) 옛 이름의 작업을 같은 방식 그대로 새 이름으로. 옛 이름의 보호된 복사본이 스스로 새 버전이 된 직후 · 모든 사용자용 설치 프로그램이 부름 (--take-over). 사용자가 다르면 건드리지 않음</summary>
        static int Rename()
        {
            var s = Read(); if (s.Problem != "renamed") return Ok;
            string old = Olds.FirstOrDefault(o => Sys.Task(o) != null); if (old == null || Sys.Task(old).IndexOf(UserSid, StringComparison.OrdinalIgnoreCase) < 0) return NotAdminAccount;
            if (Sys.Task(TaskPath) != null) { Sys.Delete(old); return Ok; }
            string from = Protected.OldCopy; if (from == null) return Install(s.Mode, s.Delay, s.Window, true);
            // 원래 앱의 자리 · 설정 폴더: 옛 복사본 옆의 기록(관리자만 쓸 수 있음)에서. 이름이 바뀐 것만 새 이름으로
            string src = Protected.OldMeta(from, "source") ?? "", data = Protected.OldMeta(from, "data") ?? "", b = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NAMU.LABS");
            if (src.Length > 0 && !File.Exists(src)) { string to = Path.Combine(Path.GetDirectoryName(src), App + ".exe"); if (File.Exists(to)) src = to; }
            if (data.Length == 0 || Protected.Same(data, Path.Combine(b, from))) data = Kit.DataDir;
            _source = src; _dataDir = data;
            int c = Install(s.Mode, s.Delay, s.Window, true); if (c == Ok) try { Sys.Start(TaskPath); } catch (Exception ex) { Kit.Log("자동 실행: 새 이름으로 켜기 실패 (다음 로그인부터) — " + ex.Message); }
            return c;
        }
        static string _source, _dataDir;

        /// <summary>Run 값만 치움 (이 설치본을 가리킬 때만)</summary>
        public static void RemoveRun() { if (MyRun(Words(Sys.Run(App)))) Sys.SetRun(App, null); }
        static bool MyRun(List<string> w) => w.Count > 0 && (Protected.Same(w[0], GuiExe) || Protected.IsCopy && Protected.Same(w[0], Protected.CopySource ?? ""));
        /// <summary>제거할 때: Run 값 · 작업 · 보호된 폴더를 모두 치움. 관리자 권한이 필요하면 한 번 물음</summary>
        public static bool RemoveAll()
        {
            try
            {
                RemoveRun();
                bool task = new[] { TaskPath }.Concat(Olds).Any(p => { var t = ParseTask(Sys.Task(p)); return t != null && Mine(t); });
                if (!task && !Directory.Exists(Protected.Home)) return true;
                return Admin("remove " + UserSid) == Ok;
            }
            catch (Exception ex) { Kit.Log("자동 실행 치우기 실패: " + ex.Message); return false; }
        }
        /// <summary>이 설치본의 작업인가 (다른 폴더에 따로 둔 같은 앱의 것은 건드리지 않음)</summary>
        static bool Mine(TaskInfo t)
        {
            var w = Words(t.Args); string exe = Protected.Same(t.Command, Protected.Launcher) && w.Count > 0 ? w[0] : t.Command;
            return Protected.Same(exe, GuiExe) || Protected.Under(exe, Protected.Home) && (Protected.CopySource == null || Protected.Same(Protected.CopySource, GuiExe));
        }

        // ═══════════ 켜질 때 ═══════════
        /// <summary>저절로 켜진 것이면 그 방식 (Run 값의 기다리기는 여기서). 아니면 null</summary>
        public static AutoLaunch Begin(string[] args)
        {
            var w = args.ToList(); var m = ModeOf(w); if (m == null || m == "off") return null;
            int d = DelayOf(w); if (d > 0) Thread.Sleep(d * 1000);
            return new AutoLaunch { Mode = m, Window = w.Contains("--window") || !Spec.Tray };
        }

        /// <summary>창을 만들기 전 · 한 번: 관리자 확인 없이 고칠 수 있는 것은 조용히 고침. 사용자가 눌러야 하는 것만 남은 상태를 돌려줌 (문제가 없으면 null)</summary>
        public static AutoState Repair()
        {
            try
            {
                var s = Read(Sys.Elevated); if (s.Mode == "off") return null;
                if (s.Task && Sys.Run(App) != null && s.Mode != "boot") Sys.SetRun(App, null);   // 설치 프로그램의 '자동 실행' 과 겹친 것 → 두 번 켜지지 않게
                if (s.Problem == null) return null;
                if (Protected.IsCopy && s.Problem != "unsafe") return null;
                if (!s.Task)
                {
                    // 포터블 폴더를 옮겼거나 다시 설치한 경우: 옛 파일이 없을 때만 지금 자리로 (다른 폴더의 같은 앱은 그대로 둠)
                    if (s.Problem == "missing") { bool off = s.Paused; if (!off) Sys.SetRun(App, Cmd(s.Mode, s.Delay, s.Window)); }
                    return null;
                }
                if (s.Problem == "moved") return null;
                if (s.Paused || !Sys.Elevated) return s.Paused ? null : s;
                int c = Fix(s); if (c == Ok) { Kit.Log("자동 실행 고침: " + s.Problem); return null; }
                return s;
            }
            catch (Exception ex) { Kit.Log("자동 실행 확인 실패: " + ex.Message); return null; }
        }
        /// <summary>같은 방식 그대로 다시 만들기 (예전 방식 → 새 방식, 복사본 새 버전으로)</summary>
        public static int Fix(AutoState s) => Set(s.Problem != "old" && Spec.Modes.Contains(s.Mode) ? s.Mode : Spec.OldTask, s.Delay, s.Window, s.Visible, true, out _);

        /// <summary>창을 만들기 전에: 저절로 켜졌으면 방식에 맞게, 사용자가 열었으면 이미 켜져 있는 창을 불러냄. true = 이 프로세스는 끝낼 것. needAdmin = 이 앱은 원래 관리자 권한으로 켜짐</summary>
        public static bool Gate(string[] args, AutoLaunch auto, bool needAdmin)
        {
            if (auto == null)
            {
                bool newer = !Protected.IsCopy && Protected.CopyVersion is Version v && v < Updater.Current;   // 복사본보다 새 버전을 열었음 → 아래에서 바꿔 줌
                if (!newer && Kit.ShowOther()) return true;
                if (needAdmin && Kit.ElevateIfNeeded(args)) return true;
                Handover(); return false;
            }
            if (auto.Mode != "admin-uac" || Kit.IsAdmin || Simulated) return false;
            var w = args.ToList(); int i = w.IndexOf("--delay"); if (i >= 0) w.RemoveRange(i, Math.Min(2, w.Count - i));   // 이미 기다렸음
            Kit.RelaunchElevated(Kit.JoinArgs(w)); return true;   // 취소하면 조용히 끝
        }
        static bool _checked;
        /// <summary>창이 뜬 뒤 한 번: 고칠 것이 있으면 조용히 고치고, 관리자 확인이 필요하면 띠로 알림</summary>
        public static void Check(KitForm f)
        {
            if (_checked || Demo != null || DevShot.On) return; _checked = true;
            Task.Run(() => Repair()).ContinueWith(x =>
            {
                if (x.IsFaulted || x.Result == null || f.IsDisposed || !f.IsHandleCreated) return; var s = x.Result;
                try
                {
                    f.BeginInvoke(new Action(() => f.Banner(I18n.T("자동 실행") + ": " + I18n.T(ProblemText(s.Problem)),
                        ("고치기", () => { f.Banner(null); int c = Fix(s); if (c != Ok) Dialogs.Error(f, Why(c)); }, true), ("닫기", () => f.Banner(null), false))));
                }
                catch { }
            });
        }

        /// <summary>새로 연 앱이 저절로 켜져 있던 복사본보다 새 버전이면: 복사본을 새 버전으로 바꾸고 옛것을 끝냄 (한 번 확인). 앱이 '이미 켜져 있음' 을 보기 전에 부름</summary>
        public static void Handover()
        {
            try
            {
                if (Protected.IsCopy || !File.Exists(Protected.CopyExe) && !Kit.Meta.OldNames.Any(n => Directory.Exists(Protected.HomeOf(n)))) return;
                var s = Read(); if (!s.Copy && s.Problem != "renamed" || s.Problem != "version" && s.Problem != "renamed") return;
                if (Kit.Get("autostart.asked") == Kit.Version && !Sys.Elevated) return;   // 이 버전에서 이미 취소했음 → 창 안의 띠로만 알림
                int c = Fix(s); if (c == Ok) Kit.Log("자동 실행 복사본을 " + Kit.Version + " 로 바꿈"); else if (c == Canceled) Kit.Set("autostart.asked", Kit.Version);
            }
            catch (Exception ex) { Kit.Log("자동 실행 복사본 바꾸기 실패: " + ex.Message); }
        }

        // ═══════════ 쉬운 말 ═══════════
        public static string Label(string m)
        {
            switch (m)
            {
                case "normal": return "로그인하면 일반 실행";
                case "admin-quiet": return "로그인하면 관리자 권한으로 조용히";
                case "admin-notify": return "로그인하면 관리자 권한으로 켜고 알림 표시";
                case "admin-uac": return "로그인할 때마다 관리자 확인 창(UAC)을 보고 켜기";
                case "boot": return "컴퓨터가 켜지면 (로그인하기 전에)";
                default: return "자동으로 켜지 않음";
            }
        }
        static string Note(string m)
        {
            if (Spec.Notes.TryGetValue(m, out var n)) return n;
            switch (m)
            {
                case "normal": return "관리자 권한 없이 켭니다.";
                case "admin-quiet": return "확인 창 없이 켭니다. 지금 한 번만 관리자 확인을 받습니다.";
                case "admin-notify": return "확인 창 없이 켜고, 켜졌다고 알림을 한 번 보여 줍니다.";
                case "admin-uac": return "취소하면 켜지지 않습니다.";
                case "boot": return "아무도 로그인하지 않아도 뒤에서 돕니다.";
                default: return "";
            }
        }
        static string ProblemText(string p) => p == "old" ? "예전 방식으로 등록되어 있어, 다른 프로그램이 파일을 바꿔치기하면 관리자 권한으로 실행될 수 있습니다." : p == "unsafe" ? "저절로 켜지는 파일을 다른 프로그램이 바꿀 수 있는 상태입니다."
            : p == "missing" ? "켜야 할 파일이 없어졌습니다. 다음에는 켜지지 않습니다." : p == "version" ? "저절로 켜지는 복사본이 아직 이전 버전입니다." : p == "moved" ? "다른 폴더에 있는 같은 앱이 켜지도록 되어 있습니다." : p == "renamed" ? "앱 이름이 바뀌어 자동 실행을 새 이름으로 다시 등록해야 합니다. 고른 방식은 그대로입니다." : null;
        public static string Describe(AutoState s) => I18n.T(Label(s.Mode)) + (s.Mode == "off" ? "" : (s.Mode == "boot" || !Spec.Tray ? "" : " · " + I18n.T(s.Window ? "창 열기" : "알림 영역으로만")) + (s.Delay > 0 ? " · " + I18n.F("{0}초 뒤", s.Delay) : "") + (s.Paused ? " · " + I18n.T("Windows 설정에서 꺼 둠") : ""));

        // ═══════════ 화면 ═══════════
        /// <summary>설정 화면의 카드: 지금 상태 + 바꾸기. changed = 바뀐 뒤 할 일 (없으면 아무것도 안 함)</summary>
        public static TCard Card(IWin32Window owner, Action changed = null)
        {
            var c = new TCard("Windows 와 함께 시작"); var st = L.Text("…", false, 560); var pr = L.Text("", true, 620); pr.ForeColor = T.Cur.Warn; pr.Visible = false;
            var go = new TButton("바꾸기…", BtnKind.Normal); var fix = new TButton("고치기", BtnKind.Primary) { Visible = false };
            AutoState s = null;
            void Load()
            {
                Task.Run(() => Read(true)).ContinueWith(x =>
                {
                    if (c.IsDisposed || !c.IsHandleCreated || x.IsFaulted) return;
                    try
                    {
                        c.BeginInvoke(new Action(() =>
                        {
                            if (c.IsDisposed) return; s = x.Result; st.Text = Describe(s);
                            var p = ProblemText(s.Problem); pr.Text = p == null ? "" : I18n.T(p); pr.Visible = p != null; fix.Visible = p != null && s.Problem != "moved" && !s.Paused;
                        }));
                    }
                    catch { }
                });
            }
            go.Click += (o, e) => { if (Edit(owner, s ?? Read())) { Load(); changed?.Invoke(); } };
            fix.Click += (o, e) => { int r = Fix(s); if (r != Ok) Dialogs.Error(owner, Why(r)); Load(); if (r == Ok) changed?.Invoke(); };
            KitForm.Row(c, "지금", st); KitForm.Full(c, pr); KitForm.Full(c, L.Row(go, fix));
            if (c.IsHandleCreated) Load(); else c.HandleCreated += (o, e) => { if (s == null) Load(); };
            return c;
        }

        /// <summary>고르는 창. 바꿨으면 true</summary>
        public static bool Edit(IWin32Window owner, AutoState cur)
        {
            string why = null; bool place = Demo != null ? false : Protected.IsCopy || InPlace(out why);
            var rs = new Dictionary<string, TCheck>(); TCheck tray = null, vis = null, copy = null; TNumber delay = null; Label safe = null; FlowLayoutPanel opt = null, safeBox = null; string err = null;
            string Sel() => rs.First(x => x.Value.Checked).Key;
            bool IsTask(string m) => m == "boot" || m == "admin-quiet" || m == "admin-notify";
            int r = Dialogs.Custom(owner, I18n.F("{0} 자동으로 켜기", Kit.Meta.Title), "", new[] { "적용", "취소" }, b =>
            {
                b.Body.Controls.Clear(); var t = T.Cur;
                void Add(Control x, int left, int top) { x.Margin = new Padding(T.Dpi(left), T.Dpi(top), 0, 0); b.Body.Controls.Add(x); }
                void Head(string s) => Add(new Label { Text = I18n.T(s), AutoSize = true, Font = t.Bold, ForeColor = t.Text, BackColor = Color.Transparent }, 0, 10);
                void Sub(string s, int left, int top = 0) { var l = L.Text(I18n.T(s), true, 580 - left); if (left == 0) Add(l, 0, top); else Add(L.Stack(l), left, top); }   // 들여 쓴 글은 감싸서 창 폭을 넘지 않게
                void Radio(string m, string text) { var c = new TCheck(text, true, "auto") { TabStop = true }; rs[m] = c; Add(c, 0, 5); var n = Note(m); if (n.Length > 0) Sub(n, 28); }
                Radio("off", "끄기");
                Head("로그인하면");
                foreach (var m in Spec.Modes.Where(x => x != "boot")) Radio(m, m == "normal" ? "일반 실행" : m == "admin-quiet" ? "관리자 권한으로 조용히" : m == "admin-notify" ? "관리자 권한으로 켜고 알림 표시" : "켤 때마다 관리자 확인 창(UAC) 표시");
                if (Spec.NoAdmin != null) Sub(Spec.NoAdmin, 0, 6);
                Head("컴퓨터가 켜지면");
                if (Spec.Modes.Contains("boot")) Radio("boot", "로그인하기 전에 켜기"); else Sub(Spec.NoBoot ?? "이 앱은 로그인하기 전에 할 일이 없어 고를 수 없습니다.", 0);
                // 자세히
                delay = new TNumber(0, 300, T.Dpi(84)) { Value = cur.Delay };
                opt = L.Row(L.Text(I18n.T("기다렸다가 켜기"), false), delay, L.Text(I18n.T("초 (0 – 300)"), true)); Add(opt, 0, 14);
                tray = new TCheck("창을 열지 않고 알림 영역으로만") { Checked = !cur.Window || cur.Mode == "off" }; Add(tray, 0, 4); tray.Visible = Spec.Tray;
                vis = new TCheck("로그인하면 알림 영역 아이콘도 켜기") { Checked = cur.Mode != "boot" || cur.Visible }; Add(vis, 0, 4);
                safeBox = L.Stack(safe = L.Text(I18n.F("{0} 이(가) 있는 폴더는 다른 프로그램도 파일을 바꿀 수 있습니다. 이 방식으로 켜려면 관리자만 바꿀 수 있는 폴더(Program Files)에 복사본을 두어야 합니다. 업데이트하면 복사본도 함께 바뀌고, 끄면 지워집니다.", Kit.Meta.Title), true, 560), copy = new TCheck("보호된 폴더에 복사본 두기") { Checked = cur.Copy });
                Add(safeBox, 0, 8);
                Add(new Label { Text = "", AutoSize = false, Height = 1, Width = T.Dpi(560) }, 0, 0);
                var ok = b.Controls.Cast<Control>().SelectMany(Deep).OfType<TButton>().ToList();
                void Sync()
                {
                    string m = Sel(); opt.Enabled = delay.Enabled = m != "off"; tray.Enabled = m != "off" && m != "boot"; vis.Visible = m == "boot"; tray.Visible = Spec.Tray && m != "boot";
                    safeBox.Visible = IsTask(m) && !place;
                }
                rs[rs.ContainsKey(cur.Mode) ? cur.Mode : cur.Mode != "off" && rs.ContainsKey(Spec.OldTask) ? Spec.OldTask : "off"].Checked = true;
                foreach (var c in rs.Values) c.CheckedChanged += (o, e) => { if (((TCheck)o).Checked) Sync(); };
                // 높이는 안내가 다 보이는 상태로 잡고, 그다음 지금 고른 것에 맞춤
                safeBox.Visible = !place; vis.Visible = false; b.Load += (o, e) => Sync();
                b.CanClose = i =>
                {
                    if (i != 0) return true;
                    string m = Sel(); if (IsTask(m) && !place && !copy.Checked) { Dialogs.Info(b, I18n.F("'{0}' 를 켜거나 다른 방식을 고르세요.", I18n.T("보호된 폴더에 복사본 두기"))); return false; }
                    if (Demo != null) return true;
                    b.UseWaitCursor = true; b.Enabled = false; int code = Failed;
                    try { code = Set(m, (int)delay.Value, !tray.Checked, vis.Checked, copy.Checked, out err); } finally { b.Enabled = true; b.UseWaitCursor = false; }
                    if (code != Ok) { Dialogs.Error(b, err); return false; }
                    return true;
                };
            }, 640);
            return r == 0;
        }
        static IEnumerable<Control> Deep(Control c) => new[] { c }.Concat(c.Controls.Cast<Control>().SelectMany(Deep));

        // ═══════════ 명령줄 ═══════════
        public static string CliHelp => "autostart status | off | " + string.Join(" | ", Spec.Modes) + " [--delay 0-300]" + (Spec.Tray ? " [--window]" : "") + " [--protected-copy]";
        /// <summary>autostart status|off|normal|admin-quiet|admin-notify|admin-uac|boot. status 의 종료 코드: 0 = 켜짐, 1 = 꺼짐. 3 = 보호된 복사본이 필요, 5 = 관리자 확인 취소</summary>
        public static int Cli(List<string> a)
        {
            string sub = a.Count > 0 ? a[0].ToLowerInvariant() : "status"; if (a.Count > 0) a.RemoveAt(0);
            sub = sub == "on" ? Spec.Modes.Contains("admin-quiet") && Kit.Meta.NeedsAdmin ? "admin-quiet" : "normal" : sub == "quiet" || sub == "task" ? Spec.Modes.Contains("admin-quiet") ? "admin-quiet" : Spec.OldTask : sub == "uac" || sub == "prompt" ? "admin-uac" : sub;
            if (sub == "status")
            {
                var s = Read(true);
                if (NowKit.Cli.Json) NowKit.Cli.JsonOut(Json(s)); else { NowKit.Cli.Out(I18n.T("자동 실행") + ": " + Describe(s)); if (s.Problem != null) NowKit.Cli.Out("! " + I18n.T(ProblemText(s.Problem))); }
                return s.Mode != "off" && !s.Paused ? 0 : 1;
            }
            if (!All.Contains(sub)) { NowKit.Cli.Err(I18n.F("알 수 없는 명령: {0}", sub)); NowKit.Cli.Err(CliHelp); return Usage; }
            var dl = NowKit.Cli.Opt(a, "--delay"); int delay = 0;
            if (dl != null && (!int.TryParse(dl, out delay) || delay < 0 || delay > 300)) { NowKit.Cli.Err("--delay 0-300"); return Usage; }
            var cur = Read(); bool win = NowKit.Cli.Flag(a, "--window"), copy = NowKit.Cli.Flag(a, "--protected-copy") || cur.Copy, quiet = NowKit.Cli.Flag(a, "--no-tray");
            if (a.Count > 0) { NowKit.Cli.Err(I18n.F("알 수 없는 명령: {0}", a[0])); NowKit.Cli.Err(CliHelp); return Usage; }
            int c = Set(sub, delay, win, !quiet, copy, out var err);
            if (NowKit.Cli.Json) { var o = Json(Read(true)); o["ok"] = c == Ok; if (c != Ok) { o["error"] = c == NeedCopy ? "needs-protected-copy" : c == Canceled ? "canceled" : c == NotAdminAccount ? "not-admin-account" : c == Usage ? "not-available" : "failed"; o["message"] = err; } NowKit.Cli.JsonOut(o); return c; }
            if (c != Ok) { NowKit.Cli.Err(err); if (c == NeedCopy) NowKit.Cli.Err("  " + App.ToLowerInvariant() + " autostart " + sub + " --protected-copy"); return c; }
            NowKit.Cli.Out(I18n.T("자동 실행") + ": " + Describe(Read())); return Ok;
        }
        public static Dictionary<string, object> Json(AutoState s) => MiniJson.O("on", s.Mode != "off" && !s.Paused, "mode", s.Mode, "delay", (double)s.Delay, "window", s.Window, "tray", s.Visible || s.Mode != "boot" && s.Mode != "off" && !s.Window, "protectedCopy", s.Copy, "pausedByWindows", s.Paused, "problem", s.Problem, "available", Spec.Modes.Select(x => (object)x).ToList());

        // ═══════════ 진짜 Windows ═══════════
        sealed class RealSys : IAutoSys
        {
            const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
            public bool Elevated => Kit.IsAdmin;
            static object Call(object o, string m, params object[] a) { try { return o.GetType().InvokeMember(m, BindingFlags.InvokeMethod, null, o, a); } catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; } }
            static object Get(object o, string p) { try { return o.GetType().InvokeMember(p, BindingFlags.GetProperty, null, o, null); } catch (TargetInvocationException ex) { throw ex.InnerException ?? ex; } }
            static object Root()
            {
                var s = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0f87369f-a4e5-4cfc-bd3e-73e6154572dd")));   // Schedule.Service
                Call(s, "Connect"); return Call(s, "GetFolder", "\\");
            }
            static bool Missing(Exception ex) => ex is FileNotFoundException || ex is DirectoryNotFoundException || ex.HResult == unchecked((int)0x80070002) || ex.HResult == unchecked((int)0x80070003);
            static object Find(string path) { try { return Call(Root(), "GetTask", path); } catch (Exception ex) when (Missing(ex)) { return null; } }
            public string Task(string path) { var t = Find(path); return t == null ? null : (string)Get(t, "Xml"); }
            public void Register(string path, string xml, bool s4u, string sddl)
            {
                var root = Root(); int i = path.LastIndexOf('\\');
                object dir = root; if (i > 0) try { dir = Call(root, "GetFolder", path.Substring(0, i)); } catch (Exception ex) when (Missing(ex)) { dir = Call(root, "CreateFolder", path.Substring(0, i), Type.Missing); }
                Call(dir, "RegisterTask", path.Substring(i + 1), xml, 6, null, null, s4u ? 2 : 3, sddl);
            }
            public void Delete(string path) => Call(Root(), "DeleteTask", path, 0);
            public void Start(string path) => Call(Find(path), "Run", new object[] { null });
            public void Stop(string path) { var t = Find(path); if (t != null) Call(t, "Stop", 0); }
            public string Run(string name) { try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(name) as string; } catch { return null; } }
            // 작업 관리자 · 설정 앱의 '시작 앱' 에서 끈 표시: 첫 바이트가 홀수
            public bool RunOff(string name) { try { using (var k = Registry.CurrentUser.OpenSubKey(Approved)) return k?.GetValue(name) is byte[] b && b.Length > 0 && (b[0] & 1) == 1; } catch { return false; } }
            public void SetRun(string name, string cmd)
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (cmd == null) k.DeleteValue(name, false); else k.SetValue(name, cmd);
                if (cmd != null && RunOff(name)) using (var k = Registry.CurrentUser.OpenSubKey(Approved, true)) k?.DeleteValue(name, false);
            }
            public int Elevate(string args)
            {
                try { using (var p = Process.Start(new ProcessStartInfo(GuiExe, args) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory })) { p.WaitForExit(); return p.ExitCode; } }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return Canceled; }
            }
        }

        /// <summary>시험용 가짜 Windows (NOWKIT_AUTOSTART_SIM=파일): 작업 · Run 값 · 관리자 확인을 그 JSON 에서만. 진짜 관리자 권한일 때는 쓰이지 않음</summary>
        internal sealed class SimSys : IAutoSys
        {
            readonly string _f; public bool Up;
            public SimSys(string f) { _f = f; Protected.SimBase = Protected.SimDir(f); Directory.CreateDirectory(Protected.SimBase); }
            Dictionary<string, object> D() { try { return MiniJson.Obj(MiniJson.Parse(File.ReadAllText(_f, Encoding.UTF8))) ?? new Dictionary<string, object>(); } catch { return new Dictionary<string, object>(); } }
            void Put(string k, object v) { var d = D(); if (v == null) d.Remove(k); else d[k] = v; File.WriteAllText(_f, MiniJson.Write(d), new UTF8Encoding(false)); }
            string S(string k) => D().TryGetValue(k, out var v) ? v as string : null;
            void Log(string s) => Put("log", (S("log") ?? "") + s + "\n");
            void Need(string what) { if (!Elevated) throw new UnauthorizedAccessException(what); Log(what); }
            public bool Elevated => Up || S("elevated") == "1";
            public string Task(string p) => S("task:" + p);
            public void Register(string p, string xml, bool s4u, string sddl) { Need("register " + p + " " + sddl); if (S("fail") == "register") throw new IOException("fail"); Put("task:" + p, xml); }
            public void Delete(string p) { Need("delete " + p); Put("task:" + p, null); }
            public void Start(string p) => Need("start " + p);
            public void Stop(string p) { if (Task(p) != null) Need("stop " + p); }
            public string Run(string n) => S("run:" + n);
            public bool RunOff(string n) => S("runoff:" + n) == "1";
            public void SetRun(string n, string c) { Put("run:" + n, c); Put("runoff:" + n, null); Log("run " + (c ?? "-")); }
            public int Elevate(string args)
            {
                Log("uac " + args); if (S("uac") == "deny") return Canceled;
                using (var p = Process.Start(new ProcessStartInfo(GuiExe, args) { UseShellExecute = false })) { p.WaitForExit(); return p.ExitCode; }
            }
        }
    }
}
