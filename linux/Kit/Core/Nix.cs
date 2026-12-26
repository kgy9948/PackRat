// 리눅스 호출 몇 가지: 파일 종류 · 권한 읽기(statx), 이름 바꾸기, 하드 링크, 스레드 우선순위. 그리고 오류 문장
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace NowKit
{
    /// <summary>링크를 따라가지 않고 읽은 파일 정보</summary>
    public struct St
    {
        public const uint Fmt = 0xF000, Reg = 0x8000, Dir = 0x4000, Lnk = 0xA000;
        public uint Mode, Links, Uid, Gid; public long Size, Dev; public ulong Ino; public DateTime Time; /// <summary>1970년부터의 나노초: 고친 때 · 읽은 때 · 상태가 바뀐 때 · 만든 때(모르면 0), 실제로 차지하는 512바이트 칸 수</summary>
        public long Mns, Ans, Cns, Bns, Blocks;
        public bool IsReg => (Mode & Fmt) == Reg; public bool IsDir => (Mode & Fmt) == Dir; public bool IsLink => (Mode & Fmt) == Lnk;
    }

    public static unsafe class Nix
    {
        [DllImport("libc", SetLastError = true)] static extern int statx(int dir, byte* path, int flags, uint mask, byte* buf);
        [DllImport("libc", SetLastError = true)] static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
        [DllImport("libc", SetLastError = true)] static extern int lchown([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint uid, uint gid);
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
                    var n = Encoding.UTF8.GetBytes(path + "\0"); byte* b = stackalloc byte[256]; int r; fixed (byte* p = n) r = statx(-100, p, follow ? 0 : 0x100, 0xfff, b);
                    if (r != 0) return Marshal.GetLastPInvokeError() == 38 ? Slow(path, follow) : null;
                    return new St { Links = *(uint*)(b + 16), Uid = *(uint*)(b + 20), Gid = *(uint*)(b + 24), Mode = *(ushort*)(b + 28), Ino = *(ulong*)(b + 32), Size = *(long*)(b + 40), Time = At(*(long*)(b + 112), *(uint*)(b + 120)), Mns = *(long*)(b + 112) * 1000000000 + *(uint*)(b + 120), Ans = *(long*)(b + 64) * 1000000000 + *(uint*)(b + 72), Cns = *(long*)(b + 96) * 1000000000 + *(uint*)(b + 104), Bns = (*(uint*)b & 0x800) != 0 ? *(long*)(b + 80) * 1000000000 + *(uint*)(b + 88) : 0, Blocks = *(long*)(b + 48), Dev = (long)*(uint*)(b + 136) << 32 | *(uint*)(b + 140) };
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
        [DllImport("libc", SetLastError = true)] static extern int rename([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);
        /// <summary>이름만 바꿈: 다른 디스크면 복사하지 않고 실패</summary>
        public static void Rename(string from, string to) { if (rename(from, to) != 0) { int e = Marshal.GetLastPInvokeError(); if (e is 1 or 13) throw new UnauthorizedAccessException(); throw new IOException(Marshal.GetPInvokeErrorMessage(e), e); } }
        [DllImport("libc", SetLastError = true)] static extern int renameat2(int d1, [MarshalAs(UnmanagedType.LPUTF8Str)] string from, int d2, [MarshalAs(UnmanagedType.LPUTF8Str)] string to, uint flags); static readonly object One = new();
        /// <summary>그 자리가 비어 있을 때만 이름을 바꿈 (차 있으면 false). .NET 의 File.Move 는 vfat 등에서 '있는지 보고 바꾸기' 라, 여러 스레드가 한꺼번에 하면 하나가 다른 하나를 덮음</summary>
        public static bool RenameNew(string from, string to)
        {
            try { if (renameat2(-100, from, -100, to, 1) == 0) return true; int e = Marshal.GetLastPInvokeError(); if (e == 17) return false; if (e is not (22 or 38 or 95)) { if (e is 1 or 13) throw new UnauthorizedAccessException(); throw new IOException(Marshal.GetPInvokeErrorMessage(e), e); } } catch (EntryPointNotFoundException) { }
            lock (One) { if (Stat(to) != null) return false; Rename(from, to); return true; }
        }
        /// <summary>주인 바꾸기 (링크면 링크 자신의). 권한이 없으면 그대로</summary>
        public static void Chown(string path, long uid, long gid) { try { lchown(path, (uint)uid, (uint)gid); } catch (EntryPointNotFoundException) { } }
        [DllImport("libc", SetLastError = true)] static extern int utimensat(int dir, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, long* ts, int flags);
        /// <summary>링크 자신의 시간</summary>
        public static void LinkTime(string path, DateTime t) { try { long k = (t.ToUniversalTime() - DateTime.UnixEpoch).Ticks, s = Math.DivRem(k, TimeSpan.TicksPerSecond, out long r); if (r < 0) { s--; r += TimeSpan.TicksPerSecond; } long* v = stackalloc long[4] { s, r * 100, s, r * 100 }; utimensat(-100, path, v, 0x100); } catch (EntryPointNotFoundException) { } }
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

        [DllImport("libc", SetLastError = true)] static extern byte* realpath([MarshalAs(UnmanagedType.LPUTF8Str)] string path, byte* to); [DllImport("libc")] static extern void free(void* p);
        /// <summary>링크를 모두 따라간 경로 (없으면 null)</summary>
        public static string RealPath(string path) { try { byte* b = realpath(path, null); if (b == null) return null; string s = Marshal.PtrToStringUTF8((IntPtr)b); free(b); return s; } catch (EntryPointNotFoundException) { return path; } catch (DllNotFoundException) { return path; } }
        public static string NoSlash(string p) => p.Length > 1 ? p.TrimEnd('/') is { Length: > 0 } s ? s : "/" : p;
        [DllImport("libc")] static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);
        /// <summary>이 폴더(없으면 만들게 될 곳)에 파일을 만들 수 있는지. 아무것도 쓰지 않고 물어봄</summary>
        public static bool CanWrite(string dir) { try { while (!Directory.Exists(dir)) { dir = Path.GetDirectoryName(dir); if (dir == null) return false; } return access(dir, 3) == 0; } catch (EntryPointNotFoundException) { return true; } catch (DllNotFoundException) { return true; } }
        public static bool CanRead(string path) { try { return access(path, 4) == 0; } catch (EntryPointNotFoundException) { return true; } catch (DllNotFoundException) { return true; } }
    }
}
