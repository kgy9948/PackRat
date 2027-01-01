// 디스크 다루기의 리눅스 쪽 (Windows: ../src/Disk.cs). ../src/Zip.cs · Archive.cs 가 부르는 것만
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public static class Disk
    {
        public static string L(string p) => p;
        public static string S(string p) => p;
        /// <summary>링크로 이어 둔 파일이면 그 원본의 자리 (고치거나 덮을 때 링크를 파일로 바꾸지 않게)</summary>
        public static string Real(string p) { try { return new FileInfo(p).LinkTarget != null ? File.ResolveLinkTarget(p, true)?.FullName ?? p : p; } catch (IOException) { return p; } }
        /// <summary>다 쓴 임시 파일을 제 이름으로 (rename: 있던 파일은 이 순간에만 바뀜)</summary>
        public static void Put(string tmp, string to, bool replace) { if (replace && File.Exists(to)) Swap(tmp, to); else File.Move(tmp, to, replace); }
        /// <summary>고친 압축 파일로 바꿔 넣기: 권한과 (할 수 있으면) 주인을 이어받음</summary>
        public static void Swap(string tmp, string to)
        {
            if (Nix.Stat(to) is { } s) { if (Nix.Stat(tmp) is { } t && (t.Uid != s.Uid || t.Gid != s.Gid)) Nix.Chown(tmp, s.Uid, s.Gid); try { File.SetUnixFileMode(tmp, (UnixFileMode)(s.Mode & 0x1FF)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { } }
            File.Move(tmp, to, true);
        }
        public static string Temp(string path, string ext = ".part") { string n = Path.GetFileName(path); while (Encoding.UTF8.GetByteCount(n) > 200) n = n.Substring(0, n.Length - 1); return Path.Combine(Path.GetDirectoryName(path), n + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ext); }
        /// <summary>쓸 수 있는 공간 (모르면 -1)</summary>
        public static long Free(string dir) { try { return new DriveInfo(Real(dir)).AvailableFreeSpace; } catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { return -1; } }
        public static bool Full(Exception e) => Nix.Fatal(e);
        public static bool IsLink(string path) => new FileInfo(path).LinkTarget != null;
        public static void Wipe(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }

        /// <summary>전에 이 ZIP 을 고치다 꺼져서 남은 조각 치우기 (잠근 채 부르므로 지금 쓰는 사람은 없음). 이름이 우리 규칙과 꼭 같은 것만</summary>
        static void Sweep(string zip)
        {
            try
            {
                string dir = Path.GetDirectoryName(zip), name = Path.GetFileName(Temp(zip, "")); name = name.Substring(0, name.Length - 9); var now = DateTime.UtcNow;
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles(".zipnow-????????.zip").Concat(new DirectoryInfo(dir).EnumerateFiles("*.part"))) { bool mine = f.Name.StartsWith(name + ".", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(f.Name.Substring(name.Length), @"^\.[0-9a-f]{8}\.part$"); if (mine && now - f.LastWriteTimeUtc > TimeSpan.FromMinutes(1) || f.Name[0] == '.' && f.Name.EndsWith(".zip") && now - f.LastWriteTimeUtc > TimeSpan.FromDays(1)) f.Delete(); }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        /// <summary>같은 ZIP 을 여러 PackRat 이 한꺼번에 고치면 차례로: 내 실행 폴더의 잠금 파일 (이름 붙은 Mutex 는 리눅스에서 터미널마다 따로라 쓸 수 없음). 앱이 죽어도 저절로 풀림</summary>
        public static IDisposable Lock(string full, CancellationToken ct)
        {
            var b = Encoding.UTF8.GetBytes(full); string f = Path.Combine(Kit.RuntimeDir, "packrat-" + Environment.UserName + "-" + Crc32.Update(0, b, 0, b.Length).ToString("x8") + "-" + b.Length + ".lock");
            while (true) { ct.ThrowIfCancellationRequested(); try { var k = new FileStream(f, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); Sweep(full); return k; } catch (UnauthorizedAccessException) { return new MemoryStream(); } catch (IOException) { Thread.Sleep(80); } }
        }
    }
}
