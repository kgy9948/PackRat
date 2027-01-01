// 디스크 다루기 (Windows): 긴 경로 · 링크 판별 · 안전하게 바꿔 넣기 · 남은 공간 · 임시 폴더 지우기
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ZipNow
{
    public static class Disk
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attr; public System.Runtime.InteropServices.ComTypes.FILETIME C, A, W; public uint SizeHi, SizeLo, Tag, R1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Alt;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool MoveFileExW(string from, string to, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ReplaceFileW(string to, string from, string bak, uint flags, IntPtr a, IntPtr b);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFileW(string p, out FindData d);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetDiskFreeSpaceExW(string dir, out long free, out long total, out long all);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetFileAttributesW(string p, uint a);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern uint GetFileAttributesW(string p);

        /// <summary>\\?\ 를 붙인 경로: 260자를 넘거나 끝이 점 · 띄어쓰기인 이름도 그대로 다룸</summary>
        public static string L(string p)
        {
            if (p.StartsWith(@"\\?\") || p.StartsWith(@"\\.\")) return p;
            p = p.Replace('/', '\\');
            return p.StartsWith(@"\\") ? @"\\?\UNC\" + p.Substring(2) : p.Length > 2 && p[1] == ':' ? @"\\?\" + p : p;
        }
        /// <summary>\\?\ 를 뗀 경로 (화면 · 다른 프로그램에 줄 때)</summary>
        public static string S(string p) => p.StartsWith(@"\\?\UNC\") ? @"\\" + p.Substring(8) : p.StartsWith(@"\\?\") ? p.Substring(4) : p;

        static IOException Err(string path) { int c = Marshal.GetLastWin32Error(); return new IOException(S(path) + ": " + new Win32Exception(c).Message, unchecked((int)0x80070000) | c); }

        /// <summary>폴더를 가리키는 링크 · 정션인지. OneDrive 처럼 자리만 표시한 폴더는 링크가 아님</summary>
        public static bool IsLink(string path)
        {
            uint a = GetFileAttributesW(L(path)); if (a == 0xFFFFFFFF || (a & 0x400) == 0) return false;
            var h = FindFirstFileW(L(path.TrimEnd('\\')), out var d); if (h == new IntPtr(-1)) return true; FindClose(h);
            return d.Tag == 0xA000000C || d.Tag == 0xA0000003;   // 심볼릭 링크 · 정션
        }

        /// <summary>0 = 없음, 1 = 파일, 2 = 폴더</summary>
        public static int Kind(string path) { uint a = GetFileAttributesW(L(path)); return a == 0xFFFFFFFF ? 0 : (a & 0x10) != 0 ? 2 : 1; }
        public static uint Attr(string path) => GetFileAttributesW(L(path));
        public static bool SetAttr(string path, uint a) => SetFileAttributesW(L(path), a == 0 ? 0x80 : a);

        /// <summary>다 쓴 임시 파일을 제 이름으로. 있던 파일은 이 순간에만 바뀌고, 실패하면 그대로 남음</summary>
        public static void Put(string tmp, string to, bool replace)
        {
            uint old = replace ? Attr(to) : 0xFFFFFFFF; bool ro = old != 0xFFFFFFFF && (old & 1) != 0; if (ro) SetAttr(to, old & ~1u & 0x7FFF);
            if (MoveFileExW(L(tmp), L(to), replace ? 1u : 0u)) return;
            var e = Err(to); if (ro) SetAttr(to, old & 0x7FFF); throw e;
        }

        /// <summary>고친 압축 파일로 바꿔 넣기: 있던 파일의 권한 · 표시(인터넷에서 받음 등)를 이어받음</summary>
        public static void Swap(string tmp, string to)
        {
            if (Kind(to) == 1 && ReplaceFileW(L(to), L(tmp), null, 2, IntPtr.Zero, IntPtr.Zero)) return;
            if (Kind(tmp) == 1) Put(tmp, to, true);   // ReplaceFile 을 모르는 드라이브
        }

        /// <summary>path 옆의 새 임시 이름 (사용자의 .part 같은 파일을 건드리지 않게)</summary>
        public static string Temp(string path, string ext = ".part")
        {
            string n = Path.GetFileName(path); if (n.Length > 200) n = n.Substring(0, 200);
            return Path.Combine(Path.GetDirectoryName(path), n + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ext);
        }

        /// <summary>전에 이 압축 파일을 만들거나 고치다 꺼져서 남은 것 치우기: 이름이 우리 규칙과 꼭 같고 지금 아무도 열고 있지 않은 것만 (남의 것과 섞일 수 있는 것은 하루가 지난 것만)</summary>
        public static void Sweep(string zip)
        {
            try
            {
                string dir = Path.GetDirectoryName(zip), name = Path.GetFileName(Temp(zip, "")); name = name.Substring(0, name.Length - 9); var old = DateTime.UtcNow.AddDays(-1); bool Hex(string s) { foreach (var c in s) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false; return s.Length == 8; }
                foreach (var f in new DirectoryInfo(L(dir)).GetFileSystemInfos(name + ".????????.part")) if (f is FileInfo && f.Name.Length == name.Length + 14 && Hex(f.Name.Substring(name.Length + 1, 8)) && f.LastWriteTimeUtc < DateTime.UtcNow.AddSeconds(-2)) Gone(f);
                foreach (var f in new DirectoryInfo(L(dir)).GetFileSystemInfos(".zipnow-????????*")) if (f.LastWriteTimeUtc < old && Hex(f.Name.Substring(8, 8))) { if (f is FileInfo && f.Name.Length == 20 && f.Name.EndsWith(".zip")) Gone(f); else if (f is DirectoryInfo && f.Name.Length == 16 && (f.Attributes & FileAttributes.ReparsePoint) == 0) Wipe(f.FullName); }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { }
            void Gone(FileSystemInfo f) { try { using (new FileStream(f.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } f.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { } }   // 쓰는 중이면 열리지 않음
        }

        /// <summary>쓸 수 있는 공간 (모르면 -1). 압축된 폴더면 셈이 맞지 않으므로 모름으로</summary>
        public static long Free(string dir)
        {
            uint a = Attr(dir); if (a != 0xFFFFFFFF && (a & 0x800) != 0) return -1;
            return GetDiskFreeSpaceExW(L(dir.TrimEnd('\\') + "\\"), out long f, out _, out _) ? f : -1;
        }

        public static bool Full(Exception e) { int c = e.HResult & 0xFFFF; return e is IOException && (e.HResult >> 16 & 0x7FF) == 7 && (c == 112 || c == 39); }

        /// <summary>우리가 만든 임시 폴더를 통째로 지움: 읽기 전용도 지우고, 링크는 따라가지 않고 링크만 지움</summary>
        public static void Wipe(string dir)
        {
            try
            {
                if (Kind(dir) != 2) return;
                foreach (var f in new DirectoryInfo(L(dir)).GetFileSystemInfos())
                {
                    try
                    {
                        if (f is DirectoryInfo && (f.Attributes & FileAttributes.ReparsePoint) == 0) { Wipe(f.FullName); continue; }
                        if ((f.Attributes & FileAttributes.ReadOnly) != 0) SetAttr(f.FullName, 0x80); f.Delete();
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                SetAttr(dir, 0x80); Directory.Delete(L(dir), false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
