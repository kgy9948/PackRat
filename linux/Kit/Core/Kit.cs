// NowKit (리눅스): 앱 정보 · 설정 저장 · 기록 · 프로세스 · 폴더 · 크기 표시.
// Windows 판 NowKit/Kit/Kit.cs 와 같은 이름 · 같은 뜻이라, 화면과 상관없는 앱 소스는 그대로 링크해서 쓸 수 있음.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace NowKit
{
    public sealed partial class AppMeta
    {
        public string Name, Repo, DescKo = "", DescEn = "";
        /// <summary>화면에 보이는 이름 (기본 = Name) · 라이선스</summary>
        public string Title { get => _title ?? Name; set => _title = value; } string _title;
        public string License = "MIT";
        public Color Brand = Color.FromArgb(0x5B, 0x5B, 0xF0);
        /// <summary>어두운 테마에서 쓸 앱 색 (비우면 Brand 를 조금 밝게)</summary>
        public Color BrandDark;
        /// <summary>앱의 옛 이름들: 설정 · 기록 폴더, 자동 실행, 앱 메뉴, 명령 링크를 새 이름으로 이어받음 (TakeOver.cs)</summary>
        public string[] OldNames = Array.Empty<string>();
        /// <summary>SelfUpdate = 공개 저장소에서 스스로 업데이트. 런처만 업데이트하는 앱은 false</summary>
        public bool SelfUpdate = true, Cli = true, NeedsAdmin, ExtraThemes;
        /// <summary>업데이트 창에 나오는 이 앱만의 안내</summary>
        public string UpdateKo, UpdateEn;
        /// <summary>릴리스 파일 이름 앞부분 (기본 = 이름)</summary>
        public string AssetPrefix;
        /// <summary>터미널 명령 · 실행 파일 이름 (기본 = 이름을 소문자로)</summary>
        public string Cmd { get => _cmd ?? Name.ToLowerInvariant(); set => _cmd = value; } string _cmd;
        /// <summary>웹사이트 (기본 = kgy9948.github.io/저장소/). "" 로 두면 단추가 숨음</summary>
        public string Site;
        /// <summary>부팅 애니메이션 장면 (BootScene.Light, Dark, Ms, Parts). 없으면 나오지 않음</summary>
        public Func<(int light, int dark, int ms, string[] parts)> Boot;
        /// <summary>설정에 '로그인하면 자동 실행' 을 보일지 · 그때 줄 인자</summary>
        public bool CanAutostart; public string AutostartArgs = "--minimized";
        /// <summary>.desktop 의 Categories · MimeType (세미콜론으로 끝남)</summary>
        public string Categories = "Utility;", Mime = "";
    }

    /// <summary>어떻게 설치됐나: 업데이트 방법이 달라짐 (pack.sh 가 실행 파일 옆 .package 에 적어 둠)</summary>
    public enum PackageKind { Dev, AppImage, Tar, Deb, Rpm, Pacman }

    public static partial class Kit
    {
        /// <summary>앱 정보. 바꾸면(다른 판) 폴더와 설정도 그 앱의 것으로 다시 읽음</summary>
        public static AppMeta Meta { get => _meta; set { lock (SetLock) { _meta = value; _data = _state = _cache = null; _set = null; } } } static AppMeta _meta;
        public static string Version => _ver ??= ReadVersion(); static string _ver;
        /// <summary>같은 버전의 리눅스 파일을 몇 번째로 낸 것인지 (deb · rpm 의 release 와 같음, 처음은 1) · 화면에 보일 버전 (1.11.1 또는 1.11.1-2)</summary>
        public static int Revision { get { _ = Version; return _rev; } } static int _rev = 1;
        public static string VersionText => Revision > 1 ? Version + "-" + _rev : Version;
        static string ReadVersion()
        {
            var a = Assembly.GetEntryAssembly() ?? typeof(Kit).Assembly;
            var iv = a.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrEmpty(iv)) { int p = iv.IndexOf('+'); if (p > 0) iv = iv.Substring(0, p); var m = System.Text.RegularExpressions.Regex.Match(iv, @"^([\d.]+)-(\d+)$"); if (m.Success) { _rev = int.Parse(m.Groups[2].Value); iv = m.Groups[1].Value; } return iv; }
            var v = a.GetName().Version; return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
        }

        public static string ExePath => Environment.ProcessPath;
        public static string ExeDir => AppContext.BaseDirectory;
        public static string Home => Environment.GetEnvironmentVariable("HOME") is { Length: > 1 } h ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        /// <summary>release 파일 이름에 쓰는 이름: x64 · arm64</summary>
        public static string Arch => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "x64";

        /// <summary>AppImage 로 켜졌으면 그 파일 (다른 AppImage 가 물려준 환경 변수는 무시)</summary>
        public static string AppImage
        {
            get
            {
                string f = Environment.GetEnvironmentVariable("APPIMAGE"), d = Environment.GetEnvironmentVariable("APPDIR");
                return !string.IsNullOrEmpty(f) && !string.IsNullOrEmpty(d) && File.Exists(f) && (ExeDir ?? "").StartsWith(Path.GetFullPath(d) + "/", StringComparison.Ordinal) ? f : null;
            }
        }
        public static PackageKind Package
        {
            get
            {
                if (AppImage != null) return PackageKind.AppImage;
                string s = ""; try { s = File.ReadAllText(Path.Combine(ExeDir, ".package")).Trim(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return s switch { "tar" => PackageKind.Tar, "deb" => PackageKind.Deb, "rpm" => PackageKind.Rpm, "pacman" => PackageKind.Pacman, "appimage" => PackageKind.AppImage, _ => PackageKind.Dev };
            }
        }
        /// <summary>다시 켜거나 바로 가기에 적을 실행 파일 (AppImage 면 그 파일)</summary>
        public static string LaunchPath => AppImage ?? ExePath;

        // ── 폴더 (XDG) ──
        static string Xdg(string env, string def) { string v = Environment.GetEnvironmentVariable(env); return !string.IsNullOrEmpty(v) && Path.IsPathRooted(v) ? v : Path.Combine(Home, def); }
        public static string ConfigHome => Xdg("XDG_CONFIG_HOME", ".config");
        public static string DataHome => Xdg("XDG_DATA_HOME", ".local/share");
        public static string StateHome => Xdg("XDG_STATE_HOME", ".local/state");
        public static string CacheHome => Xdg("XDG_CACHE_HOME", ".cache");
        public static string BinHome => Path.Combine(Home, ".local", "bin");
        public static string RuntimeDir { get { string v = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"); return !string.IsNullOrEmpty(v) && Directory.Exists(v) ? v : Path.GetTempPath(); } }
        /// <summary>설정 (~/.config/앱). 나만 읽을 수 있게 만듦</summary>
        public static string DataDir => _data ??= Private(Moved(ConfigHome, Meta.Name)); static string _data;
        /// <summary>기록 (~/.local/state/앱) · 다시 받을 수 있는 것 (~/.cache/앱)</summary>
        public static string StateDir => _state ??= Private(Moved(StateHome, Meta.Name)); static string _state;
        public static string CacheDir => _cache ??= Private(Path.Combine(CacheHome, Meta.Name));
        /// <summary>폴더/이름. 옛 이름의 폴더만 있으면 새 이름으로 바꾼 뒤의 폴더 (~/.local/share 를 쓰는 앱도 이것으로)</summary>
        public static string Moved(string root, string name) { string to = Path.Combine(root, name); foreach (var o in Meta.OldNames) { string from = Path.Combine(root, o); if (Directory.Exists(from)) return TakeOver.Folder(from, to); } return to; } static string _cache;
        public static string Private(string dir)
        {
            try { if (!Directory.Exists(dir)) { if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir); else Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return dir;
        }
        /// <summary>나만 읽고 쓰는 파일(0600)로 저장. 처음부터 그 권한으로 만든 뒤 이름을 바꿈</summary>
        /// <param name="backup">바로 전 것을 .bak 으로 남김</param>
        public static void WritePrivate(string path, byte[] data, bool backup = false)
        {
            path = Real(path); Private(Path.GetDirectoryName(path)); string tmp = path + "." + Environment.ProcessId + ".tmp";
            var o = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None }; if (!OperatingSystem.IsWindows()) o.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            try { using (var f = new FileStream(tmp, o)) { f.Write(data); f.Flush(true); } if (backup && File.Exists(path)) File.Replace(tmp, path, path + ".bak"); else File.Move(tmp, path, true); }
            catch { try { File.Delete(tmp); } catch (IOException) { } throw; }
        }
        public static void WritePrivate(string path, string text, bool backup = false) => WritePrivate(path, new UTF8Encoding(false).GetBytes(text), backup);
        /// <summary>설정 파일을 다른 곳(dotfiles 저장소 등)에 두고 링크한 사람: 링크를 파일로 바꾸지 않고 그 원본에 씀</summary>
        static string Real(string path) { try { return new FileInfo(path).LinkTarget != null ? File.ResolveLinkTarget(path, true)?.FullName ?? path : path; } catch (IOException) { return path; } }

        // ── 설정 (settings.json, 평면 키 → 값). 다른 프로세스(명령 줄)가 바꾼 값도 보이게 파일이 바뀌면 다시 읽음 ──
        static Dictionary<string, object> _set; static readonly object SetLock = new object();
        static string SetPath => Path.Combine(DataDir, "settings.json");
        static DateTime _setTime; static long _setCheck;
        static Dictionary<string, object> S
        {
            get
            {
                if (_set != null && Environment.TickCount64 - _setCheck < 500) return _set;
                _setCheck = Environment.TickCount64; DateTime t = DateTime.MinValue;
                try { if (File.Exists(SetPath)) t = File.GetLastWriteTimeUtc(SetPath); } catch (IOException) { }
                if (_set != null && t == _setTime) return _set;
                Dictionary<string, object> d = null;
                try { d = File.Exists(SetPath) ? MiniJson.Obj(MiniJson.Parse(File.ReadAllText(SetPath, Encoding.UTF8))) : null; } catch { d = null; }
                if (d == null && _set == null && File.Exists(SetPath))
                {
                    // 처음 읽는데 깨져 있음 (쓰는 도중에 전원이 나간 것 등): 깨진 것은 남겨 두고, 바로 전에 저장한 것으로
                    try { File.Copy(SetPath, SetPath + ".broken", true); } catch (Exception) { }
                    try { if (File.Exists(SetPath + ".bak")) d = MiniJson.Obj(MiniJson.Parse(File.ReadAllText(SetPath + ".bak", Encoding.UTF8))); } catch (Exception) { }
                    Log("설정 파일이 깨져 있어 " + (d != null ? "바로 전에 저장한 것으로 이어 갑니다" : "처음 값으로 시작합니다")); if (d != null) try { WritePrivate(SetPath, MiniJson.Write(d)); t = File.GetLastWriteTimeUtc(SetPath); } catch (Exception) { }
                }
                if (d != null || _set == null) _set = d ?? new Dictionary<string, object>();
                _setTime = t; return _set;
            }
        }
        /// <summary>설정 파일이 아직 없음 = 처음 켬</summary>
        public static bool FirstTime => !File.Exists(SetPath);
        public static string Get(string k, string def = "") { lock (SetLock) return S.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : def; }
        public static bool GetBool(string k, bool def) { lock (SetLock) return S.TryGetValue(k, out var v) && v is bool b ? b : def; }
        public static double GetNum(string k, double def) { lock (SetLock) return S.TryGetValue(k, out var v) && v is double d ? d : def; }
        public static object GetRaw(string k) { lock (SetLock) return S.TryGetValue(k, out var v) ? v : null; }
        public static void Set(string k, object v)
        {
            lock (SetLock)
            {
                _setCheck -= 1000; if (v is int i) v = (double)i; else if (v is long l) v = (double)l;
                if (v == null) S.Remove(k); else S[k] = v;
                try { WritePrivate(SetPath, MiniJson.Write(S), true); _setTime = File.GetLastWriteTimeUtc(SetPath); } catch (Exception ex) { Log("설정 저장 실패: " + ex.Message); }
            }
        }

        // ── 기록 (log.txt, 512KB 넘으면 log.old.txt 로) ──
        static readonly object LogLock = new object();
        public static string LogPath => Path.Combine(StateDir, "log.txt");
        public static void Log(string s)
        {
            try
            {
                lock (LogLock)
                {
                    if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512 * 1024) File.Move(LogPath, Path.Combine(StateDir, "log.old.txt"), true);
                    File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\n", new UTF8Encoding(false));
                }
            }
            catch { }
        }

        // ── 프로세스 ──
        public static bool IsAdmin => !OperatingSystem.IsWindows() && Environment.UserName == "root";
        /// <summary>PATH 에서 프로그램 찾기 (없으면 null)</summary>
        public static string Which(string name)
        {
            if (name.Contains('/')) return File.Exists(name) ? name : null;
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Concat(new[] { "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin" }))
                if (d.Length > 0) { string f = Path.Combine(d, name); if (File.Exists(f)) return f; }
            return null;
        }
        /// <summary>다른 프로그램에 물려주지 않을 것: AppImage 가 넣은 것 · 이 앱을 켠 신호</summary>
        static readonly string[] NotForOthers = { "APPIMAGE", "APPDIR", "OWD", "ARGV0", "DESKTOP_STARTUP_ID", "XDG_ACTIVATION_TOKEN" };
        /// <summary>AppImage 가 넣은 환경 변수를 빼고 실행 정보 만들기 (다른 프로그램이 제 것으로 착각하지 않게)</summary>
        public static ProcessStartInfo Psi(string file, IEnumerable<string> args = null)
        {
            var p = new ProcessStartInfo(file) { UseShellExecute = false }; foreach (var a in args ?? Array.Empty<string>()) p.ArgumentList.Add(a);
            foreach (var k in NotForOthers) p.Environment.Remove(k);
            return p;
        }
        /// <summary>명령줄 글의 인자 하나 (.NET 이 Arguments 를 나누는 규칙: 따옴표 앞과 맨 끝의 \\ 는 두 배로). 무엇이 들어 있어도 인자 하나로 남음</summary>
        public static string Quote(string a)
        {
            if (string.IsNullOrEmpty(a)) return "\"\""; if (a.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return a;
            var b = new StringBuilder("\""); int n = 0;
            foreach (char c in a) { if (c == '\\') { n++; continue; } b.Append('\\', c == '"' ? n * 2 + 1 : n); n = 0; b.Append(c); }
            return b.Append('\\', n * 2).Append('"').ToString();
        }
        public static string JoinArgs(IEnumerable<string> args) => string.Join(" ", args.Select(Quote));
        /// <summary>sh 에 넣을 때의 따옴표</summary>
        public static string ShQuote(string a) => "'" + (a ?? "").Replace("'", "'\\''") + "'";

        /// <summary>프로그램 실행 후 출력 받기. 시간 초과면 끝내고 -1, 실행하지 못하면 -2</summary>
        public static int Run(string file, string args, out string output, int timeoutMs = 120000, Encoding enc = null) { var p = new ProcessStartInfo(file, args) { UseShellExecute = false }; foreach (var k in NotForOthers) p.Environment.Remove(k); return Run(p, out output, timeoutMs, enc); }
        public static int Run(string file, IEnumerable<string> args, out string output, int timeoutMs = 120000, Encoding enc = null) => Run(Psi(file, args), out output, timeoutMs, enc);
        public static int Run(string file, string args, int timeoutMs = 120000) => Run(file, args, out _, timeoutMs);
        static int Run(ProcessStartInfo psi, out string output, int timeoutMs, Encoding enc)
        {
            var sb = new StringBuilder(); psi.CreateNoWindow = true; psi.RedirectStandardOutput = psi.RedirectStandardError = true; psi.StandardOutputEncoding = psi.StandardErrorEncoding = enc ?? new UTF8Encoding(false);
            try
            {
                using var p = new Process { StartInfo = psi };
                int open = 2; var end = new System.Threading.ManualResetEventSlim(false); DataReceivedEventHandler got = (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); else if (System.Threading.Interlocked.Decrement(ref open) == 0) end.Set(); }; p.OutputDataReceived += got; p.ErrorDataReceived += got;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } lock (sb) output = sb.ToString(); return -1; }
                end.Wait(1500); lock (sb) output = sb.ToString(); return p.ExitCode;   // 남은 글 받기. 시간 제한 없는 WaitForExit 는 안 됨: 이 프로그램이 뒤에 남긴 것이 출력을 물고 있으면 영영 안 돌아옴
            }
            catch (Exception ex) { output = ex.Message; return -2; }
        }
        /// <summary>이 앱과 상관없이 따로 도는 프로그램으로 실행 (앱을 닫아도 꺼지지 않음)</summary>
        public static bool Spawn(string file, params string[] args)
        {
            try
            {
                string sid = Which("setsid"); var p = sid != null ? Psi(sid, new[] { file }.Concat(args)) : Psi(file, args);
                p.RedirectStandardInput = p.RedirectStandardOutput = p.RedirectStandardError = true; p.WorkingDirectory = Home;
                using var x = Process.Start(p); x.StandardInput.Close(); return true;
            }
            catch (Exception ex) { Log("실행 실패 " + file + ": " + ex.Message); return false; }
        }
        /// <summary>지금 프로세스가 끝나길 기다렸다가 다시 켬 (업데이트 뒤). 이어서 앱을 끝낼 것</summary>
        public static bool RelaunchAfterExit(string file, params string[] args) =>
            Spawn("/bin/sh", new[] { "-c", "p=$1; shift; i=0; while kill -0 \"$p\" 2>/dev/null && [ $i -lt 150 ]; do sleep 0.2; i=$((i+1)); done; exec \"$@\"", "sh", Environment.ProcessId.ToString() }.Concat(file.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase) && !DesktopEntry.FuseOk ? new[] { "env", "APPIMAGE_EXTRACT_AND_RUN=1", file } : new[] { file }).Concat(args).ToArray());

        /// <summary>주소 · 파일 · 폴더를 기본 프로그램으로 열기</summary>
        public static void Open(string target)
        {
            foreach (var t in new[] { "xdg-open", "gio", "kde-open", "exo-open", "wslview" }) if (Which(t) is { } f) { if (Spawn(f, t == "gio" ? new[] { "open", target } : new[] { target })) return; }
            Log("열기 실패 (xdg-open 없음): " + target); OpenFailed?.Invoke(target);
        }
        /// <summary>열 프로그램이 없을 때 (화면이 주소를 보여 주고 복사하게 함)</summary>
        public static Action<string> OpenFailed;
        /// <summary>파일 관리자에서 그 파일을 고른 채로 열기 (안 되면 폴더만)</summary>
        public static void Reveal(string path)
        {
            string g = Which("gdbus");
            if (g != null && Run(g, new[] { "call", "--session", "--dest", "org.freedesktop.FileManager1", "--object-path", "/org/freedesktop/FileManager1", "--method", "org.freedesktop.FileManager1.ShowItems", "['" + new Uri(path).AbsoluteUri.Replace("'", "%27") + "']", "" }, out _, 5000) == 0) return;
            Open(Path.GetDirectoryName(path));
        }

        /// <summary>오류를 사람이 읽는 한 문장으로 (흔한 것만 우리말, 나머지는 원래 글)</summary>
        public static string Why(Exception ex)
        {
            while (ex is AggregateException or TypeInitializationException && ex.InnerException != null) ex = ex.InnerException;
            switch (ex)
            {
                case System.Net.Http.HttpRequestException h: return h.StatusCode is { } c ? "HTTP " + (int)c : h.HttpRequestError switch { System.Net.Http.HttpRequestError.NameResolutionError or System.Net.Http.HttpRequestError.ConnectionError => I18n.T("인터넷에 연결하지 못했습니다"), System.Net.Http.HttpRequestError.SecureConnectionError => I18n.T("안전한 연결(TLS)을 맺지 못했습니다. 컴퓨터 시계와 ca-certificates 를 확인하세요"), _ => I18n.T("받는 중에 연결이 끊겼습니다") };
                case System.Net.Http.HttpIOException: return I18n.T("받는 중에 연결이 끊겼습니다"); case TimeoutException or OperationCanceledException: return I18n.T("응답 시간 초과");
                case FileNotFoundException f: return I18n.F("파일이 없습니다: {0}", f.FileName ?? ""); case DirectoryNotFoundException: return I18n.T("폴더가 없습니다");
                case UnauthorizedAccessException: return I18n.T("이 파일이나 폴더를 쓸 권한이 없습니다"); case IOException i when (i.HResult & 0xFFFF) == 28: return I18n.T("저장 공간이 모자랍니다");
                case System.ComponentModel.Win32Exception w when w.NativeErrorCode == 2: return I18n.T("필요한 프로그램이 이 시스템에 없습니다"); default: return I18n.T(ex.Message);
            }
        }

        // ── 표시 ──
        public static string Size(double b)
        {
            string[] u = { "B", "KB", "MB", "GB", "TB", "PB" }; int i = 0; bool neg = b < 0; b = Math.Abs(b);
            while (b >= 1024 && i < u.Length - 1) { b /= 1024; i++; }
            return (neg ? "-" : "") + (i == 0 ? b.ToString("0") : b < 10 ? b.ToString("0.00") : b < 100 ? b.ToString("0.0") : b.ToString("0")) + " " + u[i];
        }
        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t; if (d.TotalDays >= 365) return (int)(d.TotalDays / 365) + "년 전"; if (d.TotalDays >= 30) return (int)(d.TotalDays / 30) + "개월 전";
            if (d.TotalDays >= 1) return (int)d.TotalDays + "일 전"; if (d.TotalHours >= 1) return (int)d.TotalHours + "시간 전"; return Math.Max(0, (int)d.TotalMinutes) + "분 전";
        }
        public static Color Mix(Color a, Color b, double k) => Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        public static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

        // ── 화면 다시 그리기 (테마 · 언어 바뀜) ──
        public static event Action RebuildRequested;
        public static void RequestRebuild() => RebuildRequested?.Invoke();
    }
}
