// 포트 알림 파일: 앱이 지금 연 포트를 다른 앱에게 알려 주는 작은 JSON (형식 · 규칙은 NowKit/PORTS.md)
//   쓰는 쪽: PortFile.Write(new PortApp { Id = "myapp", Name = "MyApp", Ports = { new PortInfo { Port = 8080, Purpose = "웹 화면", PurposeEn = "Web page", WebPath = "/" } } });
//            끝낼 때 · 포트를 닫을 때 PortFile.Remove("myapp");
//   읽는 쪽: PortFile.Read()  → 파일 내용은 믿지 않고 프로세스 · 실행 파일 · 포트 주인을 직접 확인한 것만 돌려줌
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace NowKit
{
    /// <summary>앱이 연 포트 하나</summary>
    public sealed class PortInfo
    {
        public int Port;
        public string Proto = "tcp";              // tcp · udp
        public string Scope = "lan";              // pc (이 PC 만) · lan (집 네트워크) · internet : 앱이 바라는 범위
        public string Purpose = "", PurposeEn = "";
        public string WebPath, WebTitle = "";     // 웹 화면이 있으면 "/" 로 시작하는 경로, 없으면 null
        public bool Https;
        public string SetPort;                    // 이 포트를 바꾸는 명령 인자 (없으면 앱 전체 SetPort 를 첫 포트에)
        /// <summary>(읽을 때) 이 포트를 정말 그 프로세스가 갖고 있음. false = 쓰고 싶다고 적었을 뿐 (다른 프로그램이 차지했거나 아직 열지 못함)</summary>
        public bool Owned;
        public string Text(bool en) => en && !string.IsNullOrEmpty(PurposeEn) ? PurposeEn : string.IsNullOrEmpty(Purpose) ? PurposeEn ?? "" : Purpose;
        /// <summary>웹 주소 (웹 화면이 없으면 null)</summary>
        public string Url(string host = "127.0.0.1") => WebPath == null ? null : (Https ? "https://" : "http://") + (host.IndexOf(':') >= 0 && host[0] != '[' ? "[" + host + "]" : host) + ":" + Port + WebPath;
    }

    /// <summary>포트를 연 앱 (파일 하나)</summary>
    public sealed class PortApp
    {
        public string Id = "", Name = "", Version = "", Exe = "";
        public int Pid;
        public string Cli;                        // 명령을 받을 실행 파일 이름 (같은 폴더, 없으면 Exe)
        public string SetPort, Stop;              // 명령 인자. {port} = 새 번호, {old} = 지금 번호
        public List<PortInfo> Ports = new List<PortInfo>();
    }

    public static class PortFile
    {
        public const string Publisher = "NAMU.LABS";
        const int MaxFiles = 200, MaxBytes = 64 * 1024, MaxPorts = 64;

        /// <summary>쓰는 폴더 (사용자마다)</summary>
        public static string Folder => _folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NAMU.LABS", "ports");
        /// <summary>SYSTEM · 서비스로 도는 앱이 쓰는 폴더 (PC 전체)</summary>
        public static string SharedFolder => _folder != null ? null : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NAMU.LABS", "ports");
        static string _folder;
        /// <summary>(시험용) 다른 폴더를 쓰기</summary>
        public static void UseFolder(string dir) => _folder = dir;

        // ── 쓰기 ──
        /// <summary>지금 연 포트를 알림. 실패해도 앱은 그대로 돌아야 하므로 예외를 던지지 않음. shared = 서비스로 도는 앱</summary>
        public static bool Write(PortApp a, bool shared = false)
        {
            try
            {
                if (!GoodId(a.Id)) return false;
                using (var me = Process.GetCurrentProcess())
                {
                    if (a.Pid == 0) a.Pid = me.Id;
                    if (string.IsNullOrEmpty(a.Exe)) a.Exe = me.MainModule.FileName;
                }
                string dir = shared && SharedFolder != null ? SharedFolder : Folder, file = Path.Combine(dir, a.Id + ".json"), tmp = file + "." + a.Pid + ".tmp";
                Directory.CreateDirectory(dir);
                File.WriteAllText(tmp, ToJson(a), new UTF8Encoding(false));
                try { if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file); }
                catch { try { File.Copy(tmp, file, true); } finally { File.Delete(tmp); } }
                return true;
            }
            catch { return false; }
        }

        /// <summary>알림을 거둠 (앱을 끝낼 때 · 포트를 닫았을 때). 다른 실행본이 쓴 파일은 건드리지 않음</summary>
        public static void Remove(string id, bool shared = false)
        {
            try
            {
                if (!GoodId(id)) return;
                string file = Path.Combine(shared && SharedFolder != null ? SharedFolder : Folder, id + ".json");
                if (!File.Exists(file)) return;
                int pid; using (var me = Process.GetCurrentProcess()) pid = me.Id;
                if ((int)MiniJson.Num(MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8)), 0, "pid") == pid) File.Delete(file);
            }
            catch { }
        }

        public static string ToJson(PortApp a)
        {
            var o = MiniJson.O("v", 1.0, "id", a.Id, "name", a.Name, "version", a.Version ?? "", "pid", (double)a.Pid, "exe", a.Exe);
            if (!string.IsNullOrEmpty(a.Cli)) o["cli"] = a.Cli;
            if (!string.IsNullOrEmpty(a.SetPort)) o["setPort"] = a.SetPort;
            if (!string.IsNullOrEmpty(a.Stop)) o["stop"] = a.Stop;
            o["ports"] = a.Ports.Select(p =>
            {
                var x = MiniJson.O("port", (double)p.Port, "proto", p.Proto, "scope", p.Scope, "purpose", p.Purpose ?? "", "purposeEn", p.PurposeEn ?? "");
                if (p.WebPath != null) x["web"] = MiniJson.O("path", p.WebPath, "title", p.WebTitle ?? "", "https", p.Https);
                if (!string.IsNullOrEmpty(p.SetPort)) x["setPort"] = p.SetPort;
                return (object)x;
            }).ToList();
            return MiniJson.Write(o);
        }

        // ── 읽기 (확인한 것만) ──
        /// <summary>
        /// 살아 있는 앱의 알림. 프로세스가 없거나, 실행 파일이 다르거나, 우리 앱이 아니면 버린다.
        /// 포트마다 Owned 를 직접 확인해 채운다. exeOf · owned 를 주면 이미 읽어 둔 값을 다시 씀 (owned 의 형식은 Key)
        /// </summary>
        public static List<PortApp> Read(Func<int, string> exeOf = null, ICollection<string> owned = null)
        {
            var list = new List<PortApp>();
            exeOf = exeOf ?? ExeOf;
            foreach (var dir in new[] { Folder, SharedFolder })
            {
                string[] files;
                try { if (dir == null || !Directory.Exists(dir)) continue; files = Directory.GetFiles(dir, "*.json"); } catch { continue; }
                foreach (var f in files.Take(MaxFiles))
                {
                    var a = Load(f);
                    if (a == null) continue;
                    string real; try { real = exeOf(a.Pid); } catch { real = null; }
                    if (string.IsNullOrEmpty(real) || !string.Equals(real, a.Exe, StringComparison.OrdinalIgnoreCase) || !IsOurs(real)) continue;
                    owned = owned ?? OwnedPorts();
                    foreach (var p in a.Ports) p.Owned = owned.Contains(Key(p.Proto, p.Port, a.Pid));
                    if (!list.Any(x => x.Id == a.Id && x.Pid == a.Pid)) list.Add(a);
                }
            }
            return list;
        }

        /// <summary>파일 하나를 형식만 검사해 읽음 (프로세스 확인 전). 틀리면 null</summary>
        public static PortApp Load(string file)
        {
            try
            {
                string id = Path.GetFileNameWithoutExtension(file);
                if (!GoodId(id)) return null;
                string text;
                using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (s.Length > MaxBytes) return null;
                    using (var r = new StreamReader(s, Encoding.UTF8)) text = r.ReadToEnd();
                }
                var o = MiniJson.Parse(text);
                if (MiniJson.Num(o, 0, "v") != 1 || MiniJson.Str(o, "id") != id) return null;
                var a = new PortApp
                {
                    Id = id, Name = Clean(MiniJson.Str(o, "name"), 40), Version = Clean(MiniJson.Str(o, "version"), 20), Exe = Full(MiniJson.Str(o, "exe")),
                    Pid = Int(o, "pid"), Cli = MiniJson.Str(o, "cli"), SetPort = Template(MiniJson.Str(o, "setPort"), true), Stop = Template(MiniJson.Str(o, "stop"), false),
                };
                if (a.Pid <= 4 || a.Exe == "") return null;
                if (a.Name == "") a.Name = id;
                foreach (var x in (MiniJson.Arr(MiniJson.Get(o, "ports")) ?? new List<object>()).Take(MaxPorts))
                {
                    int port = Int(x, "port"); string proto = MiniJson.Str(x, "proto") ?? "tcp", scope = MiniJson.Str(x, "scope") ?? "lan", path = MiniJson.Str(x, "web", "path");
                    if (port < 1 || port > 65535 || proto != "tcp" && proto != "udp") continue;
                    a.Ports.Add(new PortInfo
                    {
                        Port = port, Proto = proto, Scope = scope == "pc" || scope == "internet" ? scope : "lan",
                        Purpose = Clean(MiniJson.Str(x, "purpose"), 60), PurposeEn = Clean(MiniJson.Str(x, "purposeEn"), 60),
                        WebPath = proto == "tcp" && GoodPath(path) ? path : null, WebTitle = Clean(MiniJson.Str(x, "web", "title"), 60), Https = MiniJson.Bool(x, false, "web", "https"),
                        SetPort = Template(MiniJson.Str(x, "setPort"), true),
                    });
                }
                return a;
            }
            catch { return null; }
        }

        /// <summary>명령을 보낼 실행 파일: 알림을 쓴 프로세스와 같은 폴더에 있는 우리 앱만. 없으면 null</summary>
        public static string CliExe(PortApp a)
        {
            try
            {
                if (string.IsNullOrEmpty(a.Cli)) return IsOurs(a.Exe) ? a.Exe : null;
                if (a.Cli.Length > 60 || a.Cli.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !a.Cli.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
                string f = Path.Combine(Path.GetDirectoryName(a.Exe), a.Cli);
                return IsOurs(f) ? f : null;
            }
            catch { return null; }
        }
        /// <summary>포트를 바꾸는 명령 인자 (지원하지 않으면 null)</summary>
        public static string SetPortArgs(PortApp a, PortInfo p, int port)
        {
            string t = p.SetPort ?? (a.Ports.Count > 0 && a.Ports[0] == p ? a.SetPort : null);
            return t == null || port < 1 || port > 65535 ? null : t.Replace("{port}", port.ToString(CultureInfo.InvariantCulture)).Replace("{old}", p.Port.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>실행 파일의 회사 이름이 NAMU.LABS 인지. 서명이 아니라 꾸밀 수 있는 값이므로, 이것만 믿고 관리자 권한으로 실행하지 말 것</summary>
        public static bool IsOurs(string exe)
        {
            try { return !string.IsNullOrEmpty(exe) && File.Exists(exe) && (FileVersionInfo.GetVersionInfo(exe).CompanyName ?? "").Trim() == Publisher; } catch { return false; }
        }

        // ── 검사 ──
        /// <summary>영문 소문자 · 숫자로 시작, 그 뒤 - . 까지 40자. 한 앱의 프로세스가 여럿이면 app.core 처럼</summary>
        public static bool GoodId(string s) => !string.IsNullOrEmpty(s) && s.Length <= 40 && char.IsLetterOrDigit(s[0]) && s[s.Length - 1] != '.' && s.IndexOf("..", StringComparison.Ordinal) < 0 && s.All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '.');
        static bool GoodPath(string s) => s != null && s.Length > 0 && s.Length <= 200 && s[0] == '/' && !s.StartsWith("//") && s.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || "/-_.~?=&%#".IndexOf(c) >= 0);
        static string Template(string s, bool port)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 120 || port && s.IndexOf("{port}", StringComparison.Ordinal) < 0) return null;
            string bare = s.Replace("{port}", "").Replace("{old}", "");
            return bare.All(c => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || " -_.=:/".IndexOf(c) >= 0) ? s.Trim() : null;
        }
        static int Int(object o, string k) { double d = MiniJson.Num(o, 0, k); return d >= 0 && d <= int.MaxValue && d == Math.Floor(d) ? (int)d : 0; }
        static string Full(string s) { try { return string.IsNullOrEmpty(s) || s.Length > 1000 || !Path.IsPathRooted(s) || s.StartsWith(@"\\") ? "" : Path.GetFullPath(s); } catch { return ""; } }
        /// <summary>보여 줄 글: 제어 문자 · 글 방향을 바꾸는 문자를 빼고 길이를 자름</summary>
        public static string Clean(string s, int max)
        {
            var b = new StringBuilder();
            foreach (char c in s ?? "")
            {
                var k = CharUnicodeInfo.GetUnicodeCategory(c);
                if (char.IsWhiteSpace(c) || k == UnicodeCategory.Control) { if (b.Length > 0 && b[b.Length - 1] != ' ') b.Append(' '); }
                else if (k != UnicodeCategory.Format) b.Append(c);
                if (b.Length > max) break;
            }
            if (b.Length > max) { b.Length = max - 1; if (char.IsHighSurrogate(b[b.Length - 1])) b.Length--; b.Append('…'); }
            return b.ToString().Trim();
        }

        // ── Windows 에서 확인 ──
        public static string Key(string proto, int port, int pid) => proto + ":" + port + ":" + pid;

        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder buf, ref int size);
        public static string ExeOf(int pid)
        {
            var h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return "";
            try { var b = new StringBuilder(1024); int n = b.Capacity; return QueryFullProcessImageNameW(h, 0, b, ref n) ? b.ToString() : ""; } finally { CloseHandle(h); }
        }

        [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr t, ref int size, bool order, int af, int cls, uint r);
        [DllImport("iphlpapi.dll")] static extern uint GetExtendedUdpTable(IntPtr t, ref int size, bool order, int af, int cls, uint r);
        /// <summary>지금 받는 중인 포트의 주인 (Key 형식)</summary>
        public static HashSet<string> OwnedPorts()
        {
            var set = new HashSet<string>();
            // (tcp?, IPv6?, 한 줄 크기, 포트 자리, PID 자리) — TCP 는 받는 중인 것만 (TCP_TABLE_OWNER_PID_LISTENER = 3)
            foreach (var (tcp, v6, row, at, pid) in new[] { (true, false, 24, 8, 20), (true, true, 56, 20, 52), (false, false, 12, 4, 8), (false, true, 28, 20, 24) })
            {
                int size = 0, af = v6 ? 23 : 2; uint r = 122; IntPtr buf = IntPtr.Zero;
                uint Get() => tcp ? GetExtendedTcpTable(buf, ref size, false, af, 3, 0) : GetExtendedUdpTable(buf, ref size, false, af, 1, 0);
                Get();
                for (int i = 0; i < 4 && r == 122; i++)
                {
                    if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                    buf = Marshal.AllocHGlobal(size += 4096); r = Get();
                }
                if (r == 0) for (int i = 0, n = Marshal.ReadInt32(buf); i < n; i++)
                    { int p = Marshal.ReadInt32(buf, 4 + i * row + at); set.Add(Key(tcp ? "tcp" : "udp", (p & 0xFF) << 8 | (p >> 8) & 0xFF, Marshal.ReadInt32(buf, 4 + i * row + pid))); }
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
            return set;
        }
    }
}
