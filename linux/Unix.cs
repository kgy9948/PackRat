// 리눅스 호출 몇 가지: 파일 종류 · 권한 읽기(statx), 하드 링크, 스레드 우선순위. 그리고 오류 문장
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ZipNow
{
    /// <summary>링크를 따라가지 않고 읽은 파일 정보</summary>
    struct St
    {
        public const uint Fmt = 0xF000, Reg = 0x8000, Dir = 0x4000, Lnk = 0xA000;
        public uint Mode, Links, Uid, Gid; public long Size, Dev; public ulong Ino; public DateTime Time;
        public bool IsReg => (Mode & Fmt) == Reg; public bool IsDir => (Mode & Fmt) == Dir; public bool IsLink => (Mode & Fmt) == Lnk;
    }

    static unsafe class Nix
    {
        [DllImport("libc", SetLastError = true)] static extern int statx(int dir, byte* path, int flags, uint mask, byte* buf);
        [DllImport("libc", SetLastError = true)] static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
        [DllImport("libc", SetLastError = true)] static extern int setpriority(int which, uint who, int prio);
        [DllImport("libc", SetLastError = true)] static extern long syscall(long n, long a, long b, long c);
        [DllImport("libc")] public static extern IntPtr newlocale(int mask, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, IntPtr b);
        [DllImport("libc")] public static extern IntPtr uselocale(IntPtr l);
        static bool _noStatx;

        /// <summary>파일 정보. 없으면 null</summary>
        public static St? Stat(string path, bool follow = false)
        {
            if (!_noStatx && OperatingSystem.IsLinux())
                try
                {
                    var n = Encoding.UTF8.GetBytes(path + "\0"); byte* b = stackalloc byte[256]; int r; fixed (byte* p = n) r = statx(-100, p, follow ? 0 : 0x100, 0x7ff, b);
                    if (r != 0) return Marshal.GetLastPInvokeError() == 38 ? Slow(path, follow) : null;
                    return new St { Links = *(uint*)(b + 16), Uid = *(uint*)(b + 20), Gid = *(uint*)(b + 24), Mode = *(ushort*)(b + 28), Ino = *(ulong*)(b + 32), Size = *(long*)(b + 40), Time = At(*(long*)(b + 112), *(uint*)(b + 120)), Dev = (long)*(uint*)(b + 136) << 32 | *(uint*)(b + 140) };
                }
                catch (EntryPointNotFoundException) { _noStatx = true; }
            return Slow(path, follow);
        }
        static DateTime At(long s, uint ns) { try { return DateTime.UnixEpoch.AddSeconds(s).AddTicks(ns / 100).ToLocalTime(); } catch (ArgumentOutOfRangeException) { return DateTime.UnixEpoch; } }
        static St? Slow(string path, bool follow)
        {
            FileSystemInfo f = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path); if (follow && f.LinkTarget != null) f = f.ResolveLinkTarget(true) ?? f; if (!f.Exists && f.LinkTarget == null) return null;
            uint m = OperatingSystem.IsWindows() ? (f is DirectoryInfo ? 0x1EDu : 0x1A4u) : (uint)f.UnixFileMode; bool l = f.LinkTarget != null; return new St { Mode = m & 0xFFF | (l ? St.Lnk : f is DirectoryInfo ? St.Dir : St.Reg), Size = f is FileInfo i && !l ? i.Length : 0, Time = f.LastWriteTime, Links = 1 };
        }
        public static bool HardLink(string from, string to) { try { return link(from, to) == 0; } catch (EntryPointNotFoundException) { return false; } catch (DllNotFoundException) { return false; } }

        /// <summary>새 파일 권한에서 빠지는 비트 (umask)</summary>
        public static readonly uint Umask = ReadUmask();
        static uint ReadUmask() { try { foreach (var l in File.ReadLines("/proc/self/status")) if (l.StartsWith("Umask:")) return Convert.ToUInt32(l.Substring(6).Trim(), 8); } catch (Exception) { } return 0x12; }
        /// <summary>권한 적용 (setuid 등은 빼고 umask 를 지킴)</summary>
        public static void Chmod(string path, uint mode) { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, (UnixFileMode)(mode & 0x1FF & ~Umask)); }
        public static void Chmod(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint mode) { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(h, (UnixFileMode)(mode & 0x1FF & ~Umask)); }

        [ThreadStatic] static bool _low;
        /// <summary>지금 스레드의 CPU · 디스크 우선순위를 낮춤 (작업 스레드에서만: 되돌리지 않음)</summary>
        public static void LowerThread()
        {
            if (_low || !OperatingSystem.IsLinux()) return; _low = true;
            try { setpriority(0, 0, 15); syscall(RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? 30 : 251, 1, 0, 3 << 13); } catch (EntryPointNotFoundException) { }   // ioprio_set(이 스레드, idle)
        }

        /// <summary>오류를 사람이 읽을 한 문장으로</summary>
        public static string Say(Exception e)
        {
            e = e.GetBaseException(); if (e is UnauthorizedAccessException) return "권한이 없습니다"; int n = e is IOException ? e.HResult & 0xFFFF : 0;
            return e is FileNotFoundException or DirectoryNotFoundException ? "찾을 수 없음" : e.GetType() == typeof(IOException) || e is PathTooLongException ? n switch { 28 or 122 => "디스크에 남은 공간이 없습니다", 30 => "읽기 전용인 곳입니다", 36 => "이름이 너무 깁니다", 40 => "심볼릭 링크가 서로를 가리킵니다", 5 => "디스크를 읽거나 쓰지 못했습니다", 27 => "이 디스크 형식에 담기에는 파일이 너무 큽니다", _ => e.Message } : e.Message;
        }
        /// <summary>더 해 봐야 소용없는 오류 (디스크 가득 등)</summary>
        public static bool Fatal(Exception e) => e is IOException && (e.HResult & 0xFFFF) is 28 or 122 or 30;
    }

    /// <summary>자모로 풀어 쓴 한글 이름(macOS 에서 만든 압축 파일)을 완성형으로</summary>
    static class Hangul
    {
        public static string Compose(string s)
        {
            bool any = false; foreach (char c in s) if (c >= 0x1100 && c <= 0x11FF) { any = true; break; } if (!any) return s; var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                int l = s[i] - 0x1100, v = i + 1 < s.Length ? s[i + 1] - 0x1161 : -1; if (l is < 0 or > 18 || v is < 0 or > 20) { b.Append(s[i]); continue; }
                int t = i + 2 < s.Length ? s[i + 2] - 0x11A7 : 0; if (t is < 1 or > 27) t = 0; b.Append((char)(0xAC00 + (l * 21 + v) * 28 + t)); i += t > 0 ? 2 : 1;
            }
            return b.ToString();
        }
    }
}
