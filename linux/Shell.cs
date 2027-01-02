// 파일 관리자 · 기본 앱 연결, 휴지통, 실험실 (Windows 판의 Shell · Bin · Labs 와 같은 이름)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NowKit;

namespace ZipNow
{
    public static class Shell
    {
        internal static readonly string[] Exts = { ".zip", ".zipx", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".tzst", ".cab", ".iso", ".lzh", ".lha", ".cpio", ".arj", ".001" };
        internal static readonly string[] Mimes = { "application/zip", "application/x-zip-compressed", "application/x-7z-compressed", "application/vnd.rar", "application/x-rar", "application/x-rar-compressed", "application/x-tar", "application/gzip", "application/x-compressed-tar", "application/x-bzip-compressed-tar", "application/x-bzip2-compressed-tar", "application/x-bzip", "application/x-bzip2", "application/x-xz-compressed-tar", "application/x-xz", "application/zstd", "application/x-zstd-compressed-tar", "application/vnd.ms-cab-compressed", "application/x-lha", "application/x-lhz", "application/x-cpio", "application/x-arj" };
        static List<FmItem> Items()
        {
            var l = new List<FmItem>
            {
                new() { Id = "compress", Text = "PackRat 으로 압축", Args = new[] { "--compress" } }, new() { Id = "compressask", Text = "PackRat 으로 압축… (세기 고르기)", Args = new[] { "--compress-ask" }, Main = false }, new() { Id = "test", Text = "PackRat 으로 검사", Args = new[] { "--test" }, Only = true }, new() { Id = "smart", Text = "알아서 압축 해제", Args = new[] { "--extract-smart" }, Only = true }, new() { Id = "here", Text = "압축 해제 (여기에)", Args = new[] { "--extract-here" }, Only = true }, new() { Id = "folder", Text = "파일 이름 폴더로 압축 해제", Args = new[] { "--extract-folder" }, Only = true },
                new() { Id = "smartdel", Text = "알아서 압축 해제 후 삭제", Args = new[] { "--extract-smart-del" }, Only = true, Main = false },
            };
            foreach (var (ext, name) in Tar.Formats()) l.Add(new FmItem { Id = "to" + ext.Replace(".", ""), Text = I18n.F("{0} 로 바꾸기", name), Args = new[] { "--convert-" + ext.TrimStart('.') }, Only = true, Main = false }); return l;
        }
        public static bool MenuOn => FileMenu.On; public static bool OpenWithOn => DefaultApp.On("application/zip");
        public static bool PrefMenu { get => Kit.GetBool("shell.menu", false); set { Kit.Set("shell.menu", value); FileMenu.Set(value, Items(), Exts, Mimes); } }
        public static bool PrefSendTo { get => PrefMenu; set { } }
        public static bool PrefOpenWith { get => OpenWithOn; set => DefaultApp.Set(value, Mimes); }
        /// <summary>켜 두었으면 지금 앱의 자리 · 언어로 다시 씀 (AppImage 를 옮겼을 때 등)</summary>
        public static void Refresh() { string now = Kit.LaunchPath + "|" + I18n.En + "|" + Kit.Version + "|" + string.Join(",", FileMenu.Found); if (!PrefMenu || Kit.Get("shell.at") == now) return; try { FileMenu.Set(true, Items(), Exts, Mimes); Kit.Set("shell.at", now); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Kit.Log("파일 관리자 메뉴 갱신 실패: " + ex.Message); } }
    }

    /// <summary>실험실: 기본 꺼짐. 꺼져 있으면 앱 동작에 영향이 없다</summary>
    public static class Labs
    {
        public const string Warning = "실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.";
        public sealed class Lab { public string Id, Name, Desc; public bool Risky; }
        public static readonly Lab[] All =
        {
            new() { Id = "watch", Name = "받은 압축 파일 자동으로 풀기", Risky = true, Desc = "PackRat 창이 열려 있는 동안 고른 폴더(기본: 다운로드)에 새로 생긴 압축 파일을 풀기 설정대로 바로 풉니다." },
            new() { Id = "sniff", Name = "내용을 보고 저장만 하기", Desc = "ZIP 을 만들 때 파일 앞부분을 시험 삼아 압축해 보고, 거의 줄지 않는 파일(확장자로는 모르는 동영상 · 암호화된 파일 등)은 저장만 해서 더 빠르게 만듭니다." },
            new() { Id = "nested", Name = "안에 든 압축 파일도 풀기", Desc = "압축 파일을 모두 푼 뒤, 거기서 나온 압축 파일(최대 20개)도 각각 새 폴더에 한 번 더 풉니다." },
            new() { Id = "paste", Name = "Ctrl+V 로 바로 압축", Desc = "파일 관리자에서 복사한 파일 · 폴더를 PackRat 창에서 Ctrl+V 하면 압축 설정대로 바로 압축합니다 (압축 파일만 복사했으면 풉니다)." },
            new() { Id = "alike", Name = "비슷한 파일끼리 모아 압축", Desc = "tar.gz · tar.zst 를 만들 때 같은 종류의 파일을 붙여 놓아 더 작게 만듭니다. 글 · 코드가 많은 폴더에서 5~9% 줄었고, 7z · tar.xz 는 거의 그대로입니다. 사진 · 동영상과 ZIP 에는 효과가 없습니다." },
            new() { Id = "quiet", Name = "뒤에서 조용히 작업", Desc = "압축 · 풀기 · 변환을 가장 낮은 CPU · 디스크 우선순위로 돌려, 큰 작업 중에도 다른 프로그램이 버벅이지 않게 합니다. 작업은 조금 느려질 수 있습니다." },
        };
        /// <summary>alike: 폴더 먼저, 파일은 종류(확장자) → 이름 → 차례로 (Windows 판: ../src/Extras.cs)</summary>
        internal static List<TI> Alike<TI>(List<TI> items, Func<TI, bool> dir, Func<TI, string> name) { string Leaf(string n) { n = n.TrimEnd('/'); return n.Substring(n.LastIndexOf('/') + 1); } return items.Where(dir).Concat(items.Where(i => !dir(i)).OrderBy(i => Path.GetExtension(name(i)).ToLowerInvariant(), StringComparer.Ordinal).ThenBy(i => Leaf(name(i)), StringComparer.OrdinalIgnoreCase).ThenBy(name, StringComparer.Ordinal)).ToList(); }
        public static bool On(string id) => Kit.GetBool("lab." + id, false); public static void Set(string id, bool on) => Kit.Set("lab." + id, on ? true : null);
        public static string WatchDir { get { var d = Kit.Get("lab.watch.dir"); return d.Length > 0 ? d : Downloads; } set => Kit.Set("lab.watch.dir", value); }
        static string Downloads { get { try { string f = Path.Combine(Kit.ConfigHome, "user-dirs.dirs"); if (File.Exists(f)) foreach (var l in File.ReadLines(f)) if (l.StartsWith("XDG_DOWNLOAD_DIR=")) return l.Substring(17).Trim('"').Replace("$HOME", Kit.Home); } catch (IOException) { } return Path.Combine(Kit.Home, "Downloads"); } }
        /// <summary>sniff: 앞 128 KB 를 빠르게 압축해 봐서 98% 넘게 남으면 '이미 압축된 내용'</summary>
        public static bool LooksPacked(string path)
        {
            try { var b = new byte[128 << 10]; int n; using (var f = File.OpenRead(path)) n = f.ReadAtLeast(b, b.Length, false); if (n < 4096) return false; using var ms = new MemoryStream(n); using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(b, 0, n); return ms.Length >= n * 0.98; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        public static bool ArchiveName(string name) => new[] { ".zip" }.Concat(Tar.OpenExts).Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
    }
}
