// 앱이 지금 어떻게 켜져 있는지(창 · 최소화 · 알림 영역 · 인자) 보고, 나중에 같은 모습으로 다시 켜기. 업데이트한 뒤 다시 켤 때 씀 (Updater · LauncherNow).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace NowKit
{
    public sealed class RunState
    {
        public bool Running, Window, Min;
        /// <summary>시작 방식을 정하는 인자만 (예: --tray · --autostart normal). 연 파일 이름 같은 것은 넣지 않음</summary>
        public string Args = "";
        /// <summary>창 없이(알림 영역에서) 돌고 있었음</summary>
        public bool Hidden => Running && !Window;

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int n);
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr h, int what, IntPtr buf, int len, out int need);
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);

        static string PathOf(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return null;
            try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; } finally { CloseHandle(h); }
        }
        /// <summary>프로세스의 명령줄 (못 읽으면 "")</summary>
        static string CommandLine(int pid)
        {
            var h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return ""; var b = IntPtr.Zero;
            try
            {
                NtQueryInformationProcess(h, 60, IntPtr.Zero, 0, out int n); if (n <= 0 || n > 1 << 20) return "";
                b = Marshal.AllocHGlobal(n); if (NtQueryInformationProcess(h, 60, b, n, out _) != 0) return "";
                return Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, IntPtr.Size), (ushort)Marshal.ReadInt16(b) / 2) ?? "";
            }
            catch { return ""; }
            finally { if (b != IntPtr.Zero) Marshal.FreeHGlobal(b); CloseHandle(h); }
        }

        static readonly HashSet<string> Start = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tray", "min", "minimized", "minimize", "hidden", "hide", "background", "bg", "startup", "silent", "window" };
        /// <summary>명령줄에서 시작 방식을 정하는 인자만 남김</summary>
        public static string KeepArgs(string line)
        {
            var w = new List<string>(); var sb = new StringBuilder(); bool q = false, any = false;
            foreach (char c in line ?? "") if (c == '"') { q = !q; any = true; } else if (c == ' ' && !q) { if (any || sb.Length > 0) w.Add(sb.ToString()); sb.Clear(); any = false; } else sb.Append(c);
            if (any || sb.Length > 0) w.Add(sb.ToString());
            var keep = new List<string>();
            for (int i = 1; i < w.Count; i++)
            {
                if (!w[i].StartsWith("-") && !w[i].StartsWith("/")) continue; string n = w[i].TrimStart('-', '/');
                if (Start.Contains(n)) keep.Add(w[i]);
                else if (n.Equals("autostart", StringComparison.OrdinalIgnoreCase) && i + 1 < w.Count && w[i + 1].All(c => char.IsLetter(c) || c == '-')) { keep.Add(w[i]); keep.Add(w[++i]); }
            }
            return string.Join(" ", keep);
        }

        /// <summary>이 exe 가 지금 내 로그인 화면에서 켜져 있는가, 어떤 모습인가 (except: 세지 않을 프로세스)</summary>
        public static RunState Of(string exe, int except = 0)
        {
            var r = new RunState(); if (string.IsNullOrEmpty(exe)) return r; var pids = new List<int>(); int ses = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe))) using (p) try { if (p.Id != except && p.SessionId == ses && string.Equals(PathOf(p.Id), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) pids.Add(p.Id); } catch { }
            if (pids.Count == 0) return r; r.Running = true; int win = 0;
            EnumWindows((h, l) =>
            {
                GetWindowThreadProcessId(h, out int pid); if (!pids.Contains(pid) || !IsWindowVisible(h) || GetWindowTextLength(h) == 0 || (GetWindowLong(h, -20) & 0x80) != 0) return true;   // 0x80: 도구 창
                if (DwmGetWindowAttribute(h, 14, out int cloak, 4) == 0 && cloak != 0) return true;
                bool min = IsIconic(h); r.Min = r.Window ? r.Min && min : min; r.Window = true; win = pid; r._wins.Add(h); return true;
            }, IntPtr.Zero);
            // 여러 프로세스면 창이 있는 것, 없으면 시작 인자가 있는 것
            r.Args = win != 0 ? KeepArgs(CommandLine(win)) : pids.Select(p => KeepArgs(CommandLine(p))).OrderByDescending(a => a.Length).First();
            return r;
        }

        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        /// <summary>방금 켠 앱의 창이 뜨면 작업 표시줄로 내림 (시작할 때 준 '최소화'를 따르지 않는 앱이 많음)</summary>
        public static async System.Threading.Tasks.Task MinimizeAsync(string exe, int ms = 8000)
        {
            for (int t = 0; t < ms; t += 100) { var s = Of(exe); if (s.Window) { if (!s.Min) foreach (var h in s._wins) ShowWindowAsync(h, 7); return; } await System.Threading.Tasks.Task.Delay(100).ConfigureAwait(false); }
        }
        readonly List<IntPtr> _wins = new List<IntPtr>();

        // ── 켜기 ──
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SI { public int cb; public string r, desk, title; public int x, y, w, h, cx, cy, fill, flags; public short show, r2; public IntPtr r3, i, o, e; }
        [StructLayout(LayoutKind.Sequential)] struct PI { public IntPtr p, t; public int pid, tid; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, int flags, IntPtr env, string dir, ref SI si, out PI pi);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool CreateProcessWithTokenW(IntPtr token, int logon, string app, StringBuilder cmd, int flags, IntPtr env, string dir, ref SI si, out PI pi);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, int access, out IntPtr t);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool DuplicateTokenEx(IntPtr t, int access, IntPtr sa, int level, int type, out IntPtr n);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();

        public enum Result { Ok, NeedsAdmin, Failed }
        /// <summary>
        /// 앱을 사용자의 보통 권한으로 켬. 내가 관리자 권한이면 탐색기의 권한을 빌려, 새 앱이 관리자 권한을 물려받지 않게 함.
        /// quiet = 창을 앞으로 가져오지 않음, min = 작업 표시줄로 내린 채. NeedsAdmin = 앱이 관리자 권한을 요구함 (켜지 않음)
        /// </summary>
        public static Result Launch(string exe, string args, bool quiet, bool min)
        {
            var si = new SI { flags = 1, show = (short)(min ? 7 : quiet ? 4 : 1) }; si.cb = Marshal.SizeOf(si); PI pi; var cmd = new StringBuilder(("\"" + exe + "\" " + args).TrimEnd()); string dir = Path.GetDirectoryName(exe); bool ok;
            if (Kit.IsAdmin)
            {
                IntPtr proc = IntPtr.Zero, t = IntPtr.Zero, n = IntPtr.Zero;
                try
                {
                    GetWindowThreadProcessId(GetShellWindow(), out int pid); proc = pid == 0 ? IntPtr.Zero : OpenProcess(0x1000, false, pid);
                    if (proc == IntPtr.Zero || !OpenProcessToken(proc, 0x2 | 0x8, out t) || !DuplicateTokenEx(t, 0x18B, IntPtr.Zero, 2, 1, out n)) return Result.Failed;
                    ok = CreateProcessWithTokenW(n, 0, null, cmd, 0, IntPtr.Zero, dir, ref si, out pi);
                }
                finally { foreach (var h in new[] { n, t, proc }) if (h != IntPtr.Zero) CloseHandle(h); }
            }
            else ok = CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero, dir, ref si, out pi);
            if (!ok) { int e = Marshal.GetLastWin32Error(); Kit.Log("켜기 실패 " + exe + ": " + e); return e == 740 ? Result.NeedsAdmin : Result.Failed; }
            CloseHandle(pi.p); CloseHandle(pi.t); return Result.Ok;
        }
    }
}
