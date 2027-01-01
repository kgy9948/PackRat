// NowKit — Now 시리즈(NAMU.LABS) 공용 바탕: 앱 정보 · 설정 저장 · 테마 · 언어 · 로그 · 권한 · 프로세스 · 크기 표시
// 모든 Now 앱이 같은 파일을 그대로 넣어 쓴다 (G:\as\github\NowKit\Kit → 각 앱 src\Kit, sync-kit.ps1).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using NowKit.Themes;
using NowKit.UI;

namespace NowKit
{
    /// <summary>앱 정보 + 9가지 성격 (관리자 · 자동 실행 · 런처 실행 · 런처 관리 · 런처 업데이트 · 자체 업데이트 · 추가 테마 · 클로드 테마 · CLI)</summary>
    public sealed class AppMeta
    {
        public string Name, Repo, DescKo, DescEn;
        /// <summary>화면에 보이는 이름 (띄어쓰기가 있는 앱. 기본 = Name) · 라이선스</summary>
        public string Title { get => _title ?? Name; set => _title = value; } string _title;
        public string License = "MIT";
        public Color Brand;
        /// <summary>어두운 테마의 포인트 색 (정하면 Brand = 밝은 테마, 둘 다 섞지 않고 그대로 씀)</summary>
        public Color BrandDark;
        public bool NeedsAdmin, ExtraThemes, Cli, SelfUpdate = true;
        /// <summary>업데이트 창에 나오는 이 앱만의 안내 (업데이트하는 동안 무엇이 멈추는지 · 언제 하면 좋은지)</summary>
        public string UpdateKo, UpdateEn;
        /// <summary>릴리스 자산 중 설치 파일 이름 앞부분 (기본 = 이름)</summary>
        public string AssetPrefix;
        /// <summary>Windows 와 함께 시작하는 방식 (없으면 자동 실행이 없는 앱)</summary>
        public AutoStartSpec Auto;
        /// <summary>창 없이 알림 영역으로 켜는 인자 (예: "--tray"). 알림 영역에 있을 때 업데이트하면 이것으로 다시 켬</summary>
        public string TrayArg;
        /// <summary>이 앱의 옛 이름들 (최근 것부터). 설정 · 자동 실행 · 업데이트를 이어받음 (TakeOver.cs). 이름을 바꾼 적이 없으면 비워 둠</summary>
        public string[] OldNames = new string[0];
    }

    public static class Kit
    {
        public static AppMeta Meta;
        public static string Version => _ver ?? (_ver = ReadVersion());
        static string _ver;
        static string ReadVersion()
        {
            var a = Assembly.GetEntryAssembly() ?? typeof(Kit).Assembly;
            var iv = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(iv)) { int p = iv.IndexOf('+'); return p > 0 ? iv.Substring(0, p) : iv; }
            var v = a.GetName().Version; return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
        }

        public static string ExePath => _exe ?? (_exe = Path.GetFullPath(Process.GetCurrentProcess().MainModule.FileName));
        static string _exe;
        public static string ExeDir => Path.GetDirectoryName(ExePath);
        /// <summary>exe 옆에 portable(.txt) 파일이 있으면 포터블: 설정 · 기록을 exe 폴더에</summary>
        public static bool Portable => File.Exists(Path.Combine(ExeDir, "portable")) || File.Exists(Path.Combine(ExeDir, "portable.txt"));
        public static string DataDir
        {
            get
            {
                if (_data != null) return _data;
                _data = Meta.Auto != null && Protected.CopyData is string cd ? cd : Portable ? Path.Combine(ExeDir, "data") : Moved(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Meta.Name);
                try { Directory.CreateDirectory(_data); } catch { }
                return _data;
            }
        }
        static string _data;
        /// <summary>폴더\NAMU.LABS\이름. 옛 이름의 폴더만 있으면 새 이름으로 옮긴 뒤의 폴더 (%LOCALAPPDATA% 를 따로 쓰는 앱도 이것으로)</summary>
        public static string Moved(string root, string name)
        {
            string b = Path.Combine(root, "NAMU.LABS"), to = Path.Combine(b, name);
            foreach (var o in Meta.OldNames)
            {
                string from = Path.Combine(b, o); if (!Directory.Exists(from)) continue;
                string use = TakeOver.Folder(from, to); lock (_taken) if (!_taken.Any(x => x.Key == from)) _taken.Add(new KeyValuePair<string, string>(from, to));
                return use;
            }
            return to;
        }
        static readonly List<KeyValuePair<string, string>> _taken = new List<KeyValuePair<string, string>>();
        static System.Threading.Timer _takeTimer;
        /// <summary>창이 뜬 뒤: 30초 동안 잘 돌면 옛 이름의 남은 것을 치움</summary>
        static void TakeOverDone(int ms = 30000)
        {
            if (Meta.OldNames.Length == 0) return;
            _takeTimer = new System.Threading.Timer(_ =>
            {
                bool busy = Meta.OldNames.Any(n => { var ps = Process.GetProcessesByName(n); foreach (var p in ps) p.Dispose(); return ps.Length > 0; }) || Meta.Auto != null && Meta.OldNames.Any(n => Directory.Exists(Protected.HomeOf(n)));
                lock (_taken) foreach (var t in _taken) TakeOver.Done(t.Key, t.Value, busy);
                foreach (var n in Meta.OldNames) TakeOver.Port(PortFile.Folder, n);
                lock (TakeOver.Notes) { foreach (var n in TakeOver.Notes) Log(n); TakeOver.Notes.Clear(); }
            }, null, ms, Timeout.Infinite);
        }

        // ── 설정 (data\settings.json, 평면 키 → 값) ──
        static Dictionary<string, object> _set;
        static readonly object SetLock = new object();
        static string SetPath => Path.Combine(DataDir, "settings.json");
        // 다른 프로세스 (명령 줄 · 관리자로 다시 실행 · 스트리밍 서버가 부른 PlayNow) 가 바꾼 값도 보이게:
        // 파일이 바뀌었으면 다시 읽음 (0.5초에 한 번만 확인). 저장 전에도 다시 읽어 남의 값을 덮어쓰지 않음.
        static DateTime _setTime; static int _setCheck;
        static Dictionary<string, object> S
        {
            get
            {
                if (_set != null && Environment.TickCount - _setCheck < 500) return _set;
                _setCheck = Environment.TickCount;
                DateTime t = DateTime.MinValue;
                try { if (File.Exists(SetPath)) t = File.GetLastWriteTimeUtc(SetPath); } catch { }
                if (_set != null && t == _setTime) return _set;
                Dictionary<string, object> d = null;
                for (int i = 0; i < 4 && d == null && File.Exists(SetPath); i++) { if (i > 0) Thread.Sleep(30); try { d = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(SetPath, Encoding.UTF8))); } catch (IOException) { } catch { break; } if (_set != null) break; }
                if (d == null && _set == null && File.Exists(SetPath))
                {
                    // 처음 읽는데 깨져 있음 (쓰는 도중에 PC 가 꺼진 것 등): 깨진 것은 남겨 두고, 바로 전에 저장한 것으로
                    try { File.Copy(SetPath, SetPath + ".broken", true); } catch { }
                    try { if (File.Exists(SetPath + ".bak")) d = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(SetPath + ".bak", Encoding.UTF8))); } catch { }
                    Log("설정 파일이 깨져 있어 " + (d != null ? "바로 전에 저장한 것으로 이어 갑니다" : "처음 값으로 시작합니다"));
                }
                if (d != null || _set == null) _set = d ?? new Dictionary<string, object>();   // 읽다 실패하면 (쓰는 중) 지금 것을 유지
                _setTime = t;
                return _set;
            }
        }
        public static string Get(string k, string def = "") { lock (SetLock) return S.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : def; }
        public static bool GetBool(string k, bool def) { lock (SetLock) return S.TryGetValue(k, out var v) && v is bool b ? b : def; }
        public static double GetNum(string k, double def) { lock (SetLock) return S.TryGetValue(k, out var v) && v is double d ? d : def; }
        public static object GetRaw(string k) { lock (SetLock) return S.TryGetValue(k, out var v) ? v : null; }
        public static void Set(string k, object v) { lock (SetLock) { _setCheck -= 1000; if (v is int i) v = (double)i; else if (v is long l) v = (double)l; if (v == null) S.Remove(k); else S[k] = v; Save(); } }
        static void Save()
        {
            try
            {
                string tmp = SetPath + ".tmp";
                var b = new UTF8Encoding(false).GetBytes(MiniJson.Write(S));
                using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); }      // 바꿔 넣기 전에 디스크까지: 전원이 나가도 빈 파일이 되지 않게
                if (!File.Exists(SetPath)) File.Move(tmp, SetPath);
                else for (int i = 0; ; i++) try { File.Replace(tmp, SetPath, SetPath + ".bak"); break; } catch (IOException) when (i < 5) { Thread.Sleep(30); if (!File.Exists(SetPath)) { File.Move(tmp, SetPath); break; } }      // 백신 · 동기화가 잠깐 붙잡고 있을 때
                try { _setTime = File.GetLastWriteTimeUtc(SetPath); } catch { }   // our own write is not "changed by someone else"
            }
            catch (Exception ex) { Log("설정 저장 실패: " + ex.Message); }
        }

        // ── 로그 (data\log.txt, 512KB 넘으면 log.old.txt 로) ──
        static readonly object LogLock = new object();
        public static void Log(string s)
        {
            try
            {
                lock (LogLock)
                {
                    string p = Path.Combine(DataDir, "log.txt");
                    if (File.Exists(p) && new FileInfo(p).Length > 512 * 1024) { string o = Path.Combine(DataDir, "log.old.txt"); if (File.Exists(o)) File.Delete(o); File.Move(p, o); }
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }

        // ── 권한 ──
        public static bool IsAdmin
        {
            get { try { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } }
        }
        /// <summary>같은 exe 를 관리자 권한으로 다시 실행 (UAC). 취소하면 false</summary>
        public static bool Relaunching;   // 관리자로 다시 실행하고 끝내는 중 (이때는 업데이트를 설치하지 않음)
        public static bool RelaunchElevated(string args, bool wait = false)
        {
            if (Test.Length > 0) { Log("시험: 관리자 확인 창을 띄우지 않음 — " + args); return false; }
            try
            {
                var p = Process.Start(new ProcessStartInfo(ExePath, args ?? "") { UseShellExecute = true, Verb = "runas", WorkingDirectory = ExeDir });
                if (wait) p?.WaitForExit(); else Relaunching = true;
                return true;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }
        public static string JoinArgs(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));
        /// <summary>Windows 명령줄의 인자 하나 (CommandLineToArgvW 규칙: 따옴표 앞과 맨 끝의 \\ 는 두 배로). 무엇이 들어 있어도 인자 하나로 남음</summary>
        public static string Quote(string a)
        {
            if (string.IsNullOrEmpty(a)) return "\"\""; if (a.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return a;
            var b = new StringBuilder("\""); int n = 0;
            foreach (char c in a) { if (c == '\\') { n++; continue; } b.Append('\\', c == '"' ? n * 2 + 1 : n); n = 0; b.Append(c); }
            return b.Append('\\', n * 2).Append('"').ToString();
        }

        /// <summary>프로그램 실행 후 출력 받기 (창 없음). 시간 초과면 종료하고 -1</summary>
        public static int Run(string file, string args, out string output, int timeoutMs = 120000, Encoding enc = null)
        {
            file = SystemExe(file);
            var sb = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo(file, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = enc ?? Encoding.UTF8, StandardErrorEncoding = enc ?? Encoding.UTF8 };
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                    p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = sb.ToString(); return -1; }
                    p.WaitForExit();
                    output = sb.ToString(); return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -2; }
        }
        /// <summary>폴더 없이 적은 Windows 프로그램(schtasks.exe · powershell.exe …)은 System32 의 것으로: PATH 에 끼워 넣은 같은 이름의 파일을 관리자 권한으로 켜지 않게</summary>
        public static string SystemExe(string file)
        {
            if (string.IsNullOrEmpty(file) || file.IndexOfAny(new[] { '\\', '/', ':' }) >= 0) return file;
            string n = file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file : file + ".exe", sys = Environment.SystemDirectory;
            foreach (var d in new[] { sys, Path.Combine(sys, @"WindowsPowerShell\v1.0"), Path.GetDirectoryName(sys) }) { string f = Path.Combine(d, n); if (File.Exists(f)) return f; }
            return file;
        }
        public static int Run(string file, string args, int timeoutMs = 120000) => Run(file, args, out _, timeoutMs);
        static readonly string Explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        /// <summary>주소 · 파일 · 폴더 열기. 관리자 권한으로 돌고 있으면 탐색기에게 맡겨 브라우저 같은 다른 프로그램이 관리자 권한을 물려받지 않게</summary>
        public static void Open(string target)
        {
            if (IsAdmin && !(target ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { try { Process.Start(new ProcessStartInfo(Explorer, "\"" + target.Replace("\"", "%22") + "\"") { UseShellExecute = false }); return; } catch (Exception ex) { Log("열기 실패 " + target + ": " + ex.Message); return; } }
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch (Exception ex) { Log("열기 실패 " + target + ": " + ex.Message); }
        }
        public static void Reveal(string path) { try { Process.Start(new ProcessStartInfo(Explorer, "/select," + Quote(path)) { UseShellExecute = false }); } catch { } }

        // ── 표시 ──
        public static string Size(double b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB", "PB" };
            int i = 0; bool neg = b < 0; b = Math.Abs(b);
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return (neg ? "-" : "") + (i == 0 ? b.ToString("0") : b < 10 ? b.ToString("0.00") : b < 100 ? b.ToString("0.0") : b.ToString("0")) + " " + u[i];
        }
        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalDays >= 365) return (int)(d.TotalDays / 365) + "년 전";
            if (d.TotalDays >= 30) return (int)(d.TotalDays / 30) + "개월 전";
            if (d.TotalDays >= 1) return (int)d.TotalDays + "일 전";
            if (d.TotalHours >= 1) return (int)d.TotalHours + "시간 전";
            return Math.Max(0, (int)d.TotalMinutes) + "분 전";
        }

        // ── 테마 ──
        /// <summary>Windows 앱 모드가 어둡게인가</summary>
        public static bool SystemDark
        {
            get
            {
                try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return k?.GetValue("AppsUseLightTheme") is int v && v == 0; }
                catch { return false; }
            }
        }
        /// <summary>고를 수 있는 테마 이름: auto, light, dark, light-plus, dark-plus, claude-light, claude-dark (+ 추가 테마 이름)</summary>
        public static string[] ThemeChoices => ThemeIds.All.Concat(Meta.ExtraThemes ? Theme.All.Skip(2).Select(t => t.Name) : new string[0]).ToArray();
        public static string ThemeLabel(string k) => k == "auto" ? "자동 (Windows 따라감)" : ThemeIds.Ko(k);
        /// <summary>자동일 때 밝은 쪽 / 어두운 쪽으로 고를 수 있는 테마</summary>
        public static string[] SideChoices(bool dark) => (dark ? ThemeIds.DarkSide : ThemeIds.LightSide).Concat(Meta.ExtraThemes ? Theme.All.Skip(2).Where(t => t.Dark == dark).Select(t => t.Name) : new string[0]).ToArray();
        public static string SideKey(bool dark) => dark ? "theme.auto.dark" : "theme.auto.light";
        /// <summary>지금 실제로 쓸 테마 이름 (자동이면 Windows 밝기에 맞춰 고른 쪽)</summary>
        public static string ThemeNow
        {
            get
            {
                string p = ThemeIds.Canon(Get("theme", "auto")); if (p != "auto" && ThemeChoices.Contains(p)) return p;
                bool d = SystemDark; string s = ThemeIds.Canon(Get(SideKey(d), "")); return SideChoices(d).Contains(s) ? s : d ? "dark" : "light";
            }
        }
        // 플러스 팔레트: 모든 Now 앱이 한 파일을 같이 쓰고 (포터블은 자기 폴더), 무엇을 쓸지는 앱마다 따로
        public static PaletteBook Palettes => _book ?? (_book = new PaletteBook(Portable ? Path.Combine(DataDir, "palettes.json") : PaletteBook.SharedPath)); static PaletteBook _book;
        static string PlusKey(bool dark) => dark ? "theme.plus.dark" : "theme.plus.light";
        /// <summary>이 앱의 라이트/다크 플러스가 쓰는 팔레트 (지워졌으면 이 앱이 기억해 둔 것)</summary>
        public static Palette PlusPalette(bool dark)
        {
            string id = Get(PlusKey(dark), dark ? "d3" : "l3"); var p = Palettes.Find(id); if (p != null && p.Dark == dark) return p;
            p = Palette.FromCode(Get(PlusKey(dark) + ".code")); if (p != null && p.Dark == dark) return p;
            return Palette.Preset(dark ? "d3" : "l3");
        }
        public static void SetPlusPalette(Palette p) { Set(PlusKey(p.Dark), p.Id); Set(PlusKey(p.Dark) + ".code", p.BuiltIn ? null : p.ToCode()); }
        /// <summary>이름으로 테마 만들기 (설정은 바꾸지 않음)</summary>
        public static Theme MakeTheme(string p)
        {
            p = ThemeIds.Canon(p);
            Theme b;
            if (ThemeIds.IsPlus(p)) return Theme.FromPalette(PlusPalette(p == "dark-plus"));
            if (ThemeIds.IsClaude(p)) return Theme.ClaudeEdition(p == "claude-dark");
            if (p == "light") b = Theme.All[0];
            else if (p == "dark") b = Theme.All[1];
            else b = Theme.All.FirstOrDefault(x => x.Name == p) ?? Theme.All[SystemDark ? 1 : 0];
            var t = b.Clone();
            if (t.Chrome == Chrome.Modern)
            {
                // 심플 테마: 포인트 색만 앱 색으로
                bool own = !Meta.BrandDark.IsEmpty; var c = own && t.Dark ? Meta.BrandDark : Meta.Brand;
                t.Accent = own ? c : t.Dark ? Mix(c, Color.White, 0.08) : Mix(c, Color.Black, 0.06);
                t.AccentHover = Mix(t.Accent, Color.White, 0.12);
                t.SidebarSel = t.Dark ? t.SidebarSel : Mix(c, Color.White, 0.88);
                t.SidebarSelText = t.Dark ? Color.White : Mix(c, Color.Black, 0.15);
                t.AccentText = own ? t.Dark ? Color.FromArgb(0x10, 0x11, 0x14) : Color.White : Luma(t.Accent) > 0.62 ? Color.Black : Color.White;
            }
            t.Accent2 = t.Accent; t.Ctl = t.SubText; t.Marker = Mix(t.Surface, t.Accent, t.Dark ? 0.30 : 0.16);
            return t;
        }
        public static void ApplyTheme() => T.Cur = MakeTheme(ThemeNow);
        public static Color Mix(Color a, Color b, double k) => Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        public static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

        // ── 실행 틀 ──
        /// <summary>창을 다시 만들어 달라는 요청 (테마 · 언어 · 배율 바뀜)</summary>
        public static event Action RebuildRequested;
        public static void RequestRebuild() => RebuildRequested?.Invoke();

        /// <summary>Main 이 돌려줄 값: 77 = 스스로 업데이트했으니 다시 켜 달라 (자동 실행을 맡은 NowStart 가 봄)</summary>
        public static int ExitCode;

        /// <summary>다른 곳에서 같은 앱을 또 켰을 때 (창을 보여 줄 것). 뒤 스레드에서 불림</summary>
        public static event Action ShowRequested;
        /// <summary>창을 보여 달라는 말을 들은 적이 있음: 아직 창을 만드는 중이었어도 놓치지 않고, 저절로 켜진 창을 숨기지 않게</summary>
        public static bool ShowAsked;
        static EventWaitHandle _show;
        static string ShowName => @"Local\NAMU.LABS." + Meta.Name + Test + ".show";
        /// <summary>시험(가짜 Windows)에서는 사용자가 켜 둔 진짜 앱과 섞이지 않게 다른 이름을 씀</summary>
        static readonly string Test = string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM")) || IsAdmin ? "" : ".test" + (uint)StringComparer.OrdinalIgnoreCase.GetHashCode(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM"));
        /// <summary>이미 켜져 있으면 (알림 영역에 숨어 있거나 관리자 권한이어도) 창을 열어 달라고 하고 true</summary>
        public static bool ShowOther()
        {
            try
            {
                if (!EventWaitHandle.TryOpenExisting(ShowName, System.Security.AccessControl.EventWaitHandleRights.Modify, out var e)) return false;
                AllowSetForegroundWindow(-1); using (e) e.Set(); return true;
            }
            catch { return false; }
        }
        static void ListenShow()
        {
            try
            {
                // 관리자 권한으로 켜져 있어도 같은 사용자의 보통 권한 프로그램이 '창 열기' 신호만은 보낼 수 있게
                var s = new System.Security.AccessControl.EventWaitHandleSecurity();
                using (var id = WindowsIdentity.GetCurrent()) s.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(id.User, System.Security.AccessControl.EventWaitHandleRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                _show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName, out _, s);
                ThreadPool.RegisterWaitForSingleObject(_show, (o, t) => { ShowAsked = true; try { ShowRequested?.Invoke(); } catch { } }, null, -1, false);
            }
            catch (Exception ex) { Log("창 열기 신호 준비 실패: " + ex.Message); }
        }
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        static Mutex _single;
        /// <summary>이미 켜져 있으면 그 창을 앞으로 가져오고 false</summary>
        public static bool SingleInstance()
        {
            bool first;
            try { _single = new Mutex(true, @"Local\NAMU.LABS." + Meta.Name + Test, out first); } catch (UnauthorizedAccessException) { first = false; }   // 관리자 권한으로 켜져 있음
            if (first) { ListenShow(); return true; }
            if (ShowOther() || Test.Length > 0) return false;
            try
            {
                foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExePath)))
                    if (p.Id != Process.GetCurrentProcess().Id && p.MainWindowHandle != IntPtr.Zero)
                    { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); break; }
            }
            catch { }
            return false;
        }
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        /// <summary>창을 새로 만들어 바꿔 끼운다: 새 창을 안 보이게 다 그린 뒤 보여 주고, 그다음 옛 창을 닫음 (창이 사라지는 틈 없음).
        /// 옛 창을 쓰고 있지 않았으면 포커스를 가져오지 않고 옛 창이 있던 순서에 둠 (게임 · 다른 창을 방해하지 않게)</summary>
        public static void Swap(Form old, Func<Form> make, Action<Form> made)
        {
            if (old is KitForm okf) okf.MarkRebuilding();
            var nf = make();
            if (old != null)
            {
                nf.StartPosition = FormStartPosition.Manual;
                nf.Bounds = old.WindowState == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
                if (old.WindowState == FormWindowState.Maximized) nf.WindowState = FormWindowState.Maximized;
            }
            made?.Invoke(nf);
            if (old == null) { nf.Show(); return; }
            var th = nf as ThemedForm;
            bool active = GetForegroundWindow() == old.Handle;
            if (!active && th != null) th.NoActivateOnShow = true;
            bool closed = false;
            Action close = () => { if (closed) return; closed = true; if (th != null) th.NoActivateOnShow = false; if (!old.IsDisposed) { old.Hide(); old.Close(); old.Dispose(); } };
            if (th != null) NoFlicker.WhenRevealed(nf, close);
            nf.Show();
            if (!active) NoFlicker.PlaceBehind(nf, old.Handle);
            if (th == null || !nf.Visible) close();   // 숨은 채로 시작하는 창은 보여 줄 일이 없으므로 바로
        }

        /// <summary>창이 보일 때 실행. 알림 영역에 숨었거나 최소화돼 있으면 다시 열 때까지 미룸 (저절로 튀어나오지 않게)</summary>
        static void WhenSeen(Form f, Action a)
        {
            bool Seen() => f.Visible && f.WindowState != FormWindowState.Minimized;
            if (Seen()) { f.BeginInvoke(a); return; }
            EventHandler h = null;
            h = (s, e) =>
            {
                if (f.IsDisposed || !Seen()) return;
                f.VisibleChanged -= h; f.Resize -= h;
                NoFlicker.HideForGood(f);   // 옛 모습이 잠깐 보이지 않게
                f.BeginInvoke(a);
            };
            f.VisibleChanged += h; f.Resize += h;
        }

        /// <summary>GUI 실행: 언어 · 테마 · 단일 실행 · 예외 기록 · 창 다시 만들기를 맡는다</summary>
        public static void RunGui(Func<Form> make)
        {
            Application.EnableVisualStyles();
            try { Application.SetCompatibleTextRenderingDefault(false); } catch (InvalidOperationException) { }   // 앱이 창보다 먼저 컨트롤을 만들었으면 이미 정해짐
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); } catch (InvalidOperationException) { }
            NoFlicker.KeepTrayIcon();
            Application.ThreadException += (s, e) => { Log("오류: " + e.Exception); Dialogs.Error(null, "예상하지 못한 오류가 났습니다.\n\n" + e.Exception.Message); };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log("치명적 오류: " + e.ExceptionObject);
            I18n.Init(Get("lang", "auto"));
            ApplyTheme(); TakeOverDone();
            // 첫 창도 화면 배율대로: 창의 위 여백(제목 표시줄 높이)은 창 스스로 배율을 정하기 전에 정해짐
            using (var c = new Control()) T.DpiScale = T.FormScale(c);
            var ctx = new ApplicationContext();
            Form cur = null;
            Action show = null;
            show = () =>
            {
                Swap(cur, make, nf =>
                {
                    cur = nf;
                    ctx.MainForm = nf;
                    nf.FormClosed += (s, e) => { if (cur == nf) ctx.ExitThread(); };
                });
            };
            bool pending = false;
            RebuildRequested += () =>
            {
                if (pending || cur == null) return;
                pending = true;
                WhenSeen(cur, () => { pending = false; I18n.Init(Get("lang", "auto")); ApplyTheme(); show(); });
            };
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (e.Category != UserPreferenceCategory.General || Get("theme", "auto") != "auto") return;
                bool d = SystemDark;
                if (d != T.Cur.Dark) RequestRebuild();
            };
            show();
            // 이미 켜져 있을 때 또 켜면 그 창을 앞으로. 스스로 맡는 앱(알림 영역에서 도는 앱)은 그대로 둠
            if (ShowRequested == null) ShowRequested += () =>
            {
                var f = cur; if (f == null || f.IsDisposed || !f.IsHandleCreated) return;
                try { f.BeginInvoke((Action)(() => { if (f.IsDisposed) return; if (!f.Visible) f.Show(); if (f.WindowState == FormWindowState.Minimized) f.WindowState = FormWindowState.Normal; f.Activate(); })); } catch (InvalidOperationException) { }
            };
            Application.Run(ctx);
        }

        /// <summary>관리자 권한이 꼭 필요한 앱: 일반 권한이면 UAC 로 다시 실행하고 true(= 이 프로세스는 끝낼 것)</summary>
        public static bool ElevateIfNeeded(string[] args)
        {
            if (IsAdmin) return false;
            if (RelaunchElevated(JoinArgs(args))) return true;
            Dialogs.Error(null, Meta.Title + " 은(는) 저장 장치 · 메모리 · 시스템 설정을 다루기 때문에 관리자 권한이 필요합니다.\n권한 요청(UAC)을 허용해야 실행할 수 있습니다.");
            return true;
        }
    }
}
