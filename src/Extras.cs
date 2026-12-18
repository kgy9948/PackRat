// 1.2.0 에 더한 것: 빼고 압축할 패턴 · 휴지통으로 보내기 · 실험실 (Labs)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using NowKit;

namespace ZipNow
{
    /// <summary>압축할 때 뺄 이름 패턴 (* ? 와일드카드, ; 로 구분). '/' 가 없으면 이름만, 있으면 상대 경로 끝부분과 비교</summary>
    public sealed class Excl
    {
        readonly List<Regex> _name = new List<Regex>(), _path = new List<Regex>();
        public readonly List<string> Raw = new List<string>();

        public static Excl Parse(IEnumerable<string> patterns)
        {
            var e = new Excl();
            foreach (var p0 in patterns ?? Enumerable.Empty<string>())
                foreach (var p1 in (p0 ?? "").Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string p = p1.Trim().Replace('\\', '/').Trim('/');
                    if (p.Length == 0) continue;
                    e.Raw.Add(p);
                    string rx = Regex.Escape(p).Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
                    if (p.Contains("/")) e._path.Add(new Regex("^(.*/)?" + rx + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                    else e._name.Add(new Regex("^" + rx + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                }
            return e.Raw.Count > 0 ? e : null;
        }
        public static Excl Parse(string text) => Parse(new[] { text });

        /// <summary>rel: '/' 로 구분한 상대 경로 (폴더는 끝 '/' 있어도 됨)</summary>
        public bool Skip(string rel)
        {
            rel = rel.TrimEnd('/');
            int i = rel.LastIndexOf('/');
            string leaf = i < 0 ? rel : rel.Substring(i + 1);
            foreach (var r in _name) if (r.IsMatch(leaf)) return true;
            foreach (var r in _path) if (r.IsMatch(rel)) return true;
            return false;
        }
    }

    public static class Bin
    {
        /// <summary>파일 · 폴더를 휴지통으로 (되살릴 수 있음). 실패한 것의 오류 목록</summary>
        public static List<string> Recycle(IEnumerable<string> paths)
        {
            var errs = new List<string>();
            foreach (var p in paths)
            {
                try
                {
                    if (File.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else if (Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (OperationCanceledException) { errs.Add(p + ": " + I18n.T("취소했습니다")); }
                catch (Exception ex) { errs.Add(p + ": " + ex.Message); Kit.Log("휴지통으로 못 보냄: " + p + " — " + ex.Message); }
            }
            return errs;
        }
    }

    /// <summary>실험실: 기본 꺼짐. 꺼져 있으면 앱 동작에 영향이 없다</summary>
    public static class Labs
    {
        public const string Warning = "실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.";
        public sealed class Lab { public string Id, Name, Desc; public bool Risky; }
        public static readonly Lab[] All =
        {
            new Lab { Id = "watch", Name = "받은 압축 파일 자동으로 풀기", Risky = true,
                Desc = "ZipNow 창이 열려 있는 동안 고른 폴더(기본: 다운로드)에 새로 생긴 압축 파일을 풀기 설정대로 바로 풉니다." },
            new Lab { Id = "sniff", Name = "내용을 보고 저장만 하기",
                Desc = "ZIP 을 만들 때 파일 앞부분을 시험 삼아 압축해 보고, 거의 줄지 않는 파일(확장자로는 모르는 동영상 · 암호화된 파일 등)은 저장만 해서 더 빠르게 만듭니다." },
            new Lab { Id = "nested", Name = "안에 든 압축 파일도 풀기",
                Desc = "압축 파일을 모두 푼 뒤, 거기서 나온 압축 파일(최대 20개)도 각각 새 폴더에 한 번 더 풉니다." },
            new Lab { Id = "paste", Name = "Ctrl+V 로 바로 압축",
                Desc = "탐색기에서 복사한 파일 · 폴더를 ZipNow 창에서 Ctrl+V 하면 압축 설정대로 바로 압축합니다 (압축 파일만 복사했으면 풉니다)." },
        };
        public static bool On(string id) => Kit.GetBool("lab." + id, false);
        public static void Set(string id, bool on) => Kit.Set("lab." + id, on ? (object)true : null);

        public static string WatchDir
        {
            get { var d = Kit.Get("lab.watch.dir", ""); return d.Length > 0 ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
            set => Kit.Set("lab.watch.dir", value);
        }

        /// <summary>sniff: 앞 128 KB 를 빠르게 압축해 봐서 98% 넘게 남으면 '이미 압축된 내용'</summary>
        public static bool LooksPacked(string path)
        {
            try
            {
                var buf = new byte[128 << 10];
                int n = 0, r;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                    while (n < buf.Length && (r = f.Read(buf, n, buf.Length - n)) > 0) n += r;
                if (n < 4096) return false;
                using (var ms = new MemoryStream(n))
                {
                    using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(buf, 0, n);
                    return ms.Length >= n * 0.98;
                }
            }
            catch { return false; }
        }

        /// <summary>이름만 보고 압축 파일인지 (nested · watch 용)</summary>
        public static bool ArchiveName(string name) =>
            new[] { ".zip" }.Concat(Tar.OpenExts).Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
    }
}
