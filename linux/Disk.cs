// 디스크 다루기의 리눅스 쪽 (Windows: ../src/Disk.cs). ../src/Zip.cs · Archive.cs 가 부르는 것만
using System;
using System.IO;

namespace ZipNow
{
    public static class Disk
    {
        public static string L(string p) => p;
        public static string S(string p) => p;
        /// <summary>다 쓴 임시 파일을 제 이름으로 (rename: 있던 파일은 이 순간에만 바뀜)</summary>
        public static void Put(string tmp, string to, bool replace) => File.Move(tmp, to, replace);
        /// <summary>고친 압축 파일로 바꿔 넣기: 권한을 이어받음</summary>
        public static void Swap(string tmp, string to) { if (File.Exists(to)) try { File.SetUnixFileMode(tmp, File.GetUnixFileMode(to)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { } File.Move(tmp, to, true); }
        public static string Temp(string path, string ext = ".part") { string n = Path.GetFileName(path); if (n.Length > 70) n = n.Substring(0, 70); return Path.Combine(Path.GetDirectoryName(path), n + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ext); }
        public static bool Full(Exception e) => Nix.Fatal(e);
        public static bool IsLink(string path) => new FileInfo(path).LinkTarget != null;
        public static void Wipe(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }
}
