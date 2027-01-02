// 확인 값(SHA-256 · SHA-1 · MD5 · CRC32 …): 옆에 있거나 붙여 넣은 것과 견주고, 새로 만듦. 파일을 읽기만 함
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public enum SumKind { Crc32, Md5, Sha1, Sha256, Sha512 }
    /// <summary>적힌 확인 값 하나 (Name = null 이면 파일 이름 없이 값만)</summary>
    public sealed class SumLine { public string Name, Hex; public SumKind Kind; }
    /// <summary>견준 결과. Same = null 이면 견주지 못함</summary>
    public sealed class SumHit { public string File, From, Want, Got; public SumKind Kind; public bool? Same; }

    public static class Sums
    {
        static readonly Regex Gnu = new Regex(@"^\\?([0-9A-Fa-f]{8}|[0-9A-Fa-f]{32}|[0-9A-Fa-f]{40}|[0-9A-Fa-f]{64}|[0-9A-Fa-f]{128})(?:\s+[*]?(.+))?$", RegexOptions.CultureInvariant), Bsd = new Regex(@"^(CRC32|MD5|SHA-?1|SHA-?256|SHA-?512)\s*\((.+)\)\s*=\s*([0-9A-Fa-f]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Sfv = new Regex(@"^(.+?)\s+([0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant), Said = new Regex(@"(?:^|[^0-9A-Za-z])([0-9A-Fa-f]{128}|[0-9A-Fa-f]{64}|[0-9A-Fa-f]{40}|[0-9A-Fa-f]{32})(?:$|[^0-9A-Za-z])", RegexOptions.CultureInvariant);
        static SumKind? ByLength(int n) => n == 8 ? SumKind.Crc32 : n == 32 ? SumKind.Md5 : n == 40 ? SumKind.Sha1 : n == 64 ? SumKind.Sha256 : n == 128 ? SumKind.Sha512 : (SumKind?)null;
        public static string Title(SumKind k) => k == SumKind.Crc32 ? "CRC32" : k == SumKind.Md5 ? "MD5" : k == SumKind.Sha1 ? "SHA-1" : k == SumKind.Sha256 ? "SHA-256" : "SHA-512";

        /// <summary>글에서 확인 값 찾기: SHA256SUMS · .sfv · "SHA256 (이름) = 값" · 값만 · 웹에서 복사한 글 속의 값</summary>
        public static List<SumLine> Parse(string text)
        {
            var l = new List<SumLine>(); foreach (var raw in (text ?? "").Split('\n').Take(200000))
            {
                string s = raw.Trim('\r', ' ', '\t', '\uFEFF'); if (s.Length < 8 || s.Length > 4000 || s[0] == ';' || s[0] == '#') continue; Match m;
                if ((m = Bsd.Match(s)).Success) { var k = ByLength(m.Groups[3].Length); if (k != null) l.Add(new SumLine { Name = Clean(m.Groups[2].Value), Hex = m.Groups[3].Value.ToLowerInvariant(), Kind = k.Value }); }
                else if ((m = Gnu.Match(s)).Success) l.Add(new SumLine { Name = m.Groups[2].Success ? Clean(m.Groups[2].Value) : null, Hex = m.Groups[1].Value.ToLowerInvariant(), Kind = ByLength(m.Groups[1].Length).Value });
                else if ((m = Sfv.Match(s)).Success) l.Add(new SumLine { Name = Clean(m.Groups[1].Value), Hex = m.Groups[2].Value.ToLowerInvariant(), Kind = SumKind.Crc32 });
                else foreach (Match x in Said.Matches(s)) l.Add(new SumLine { Hex = x.Groups[1].Value.ToLowerInvariant(), Kind = ByLength(x.Groups[1].Length).Value });
            }
            return l;
        }
        static string Clean(string n) => n.Trim().Trim('"').Replace('\\', '/').TrimStart('*');
        static string Leaf(string n) => n == null ? null : n.Substring(n.LastIndexOf('/') + 1);

        static readonly string[] Ends = { ".sha256", ".sha256sum", ".sha1", ".sha512", ".md5", ".sfv", ".crc32", ".sha1sum", ".md5sum" }, Lists = { "sha256sums", "sha256sums.txt", "sha1sums", "sha1sums.txt", "md5sums", "md5sums.txt", "sha512sums", "checksums.txt", "checksum.txt", "sha256.txt", "sha256sum.txt", "md5.txt" };
        /// <summary>이 파일의 확인 값을 옆에서 찾음: 이름.sha256 처럼 짝인 파일, 여러 파일의 값을 적은 목록</summary>
        public static List<(SumLine line, string from)> For(string file)
        {
            var r = new List<(SumLine, string)>(); string dir = Path.GetDirectoryName(Path.GetFullPath(file)), n = Path.GetFileName(file), stem = Path.GetFileNameWithoutExtension(n); if (dir == null || !Directory.Exists(dir)) return r; int seen = 0;
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles())
                {
                    string x = f.Name.ToLowerInvariant(), ext = Ends.FirstOrDefault(e => x.EndsWith(e, StringComparison.Ordinal)); bool list = Lists.Contains(x) || x.EndsWith("sha256sums", StringComparison.Ordinal); if (ext == null && !list || f.Length > 4 << 20 || ++seen > 60) continue; bool own = ext != null && (f.Name.Substring(0, f.Name.Length - ext.Length).Equals(n, Zip.Cmp) || f.Name.Substring(0, f.Name.Length - ext.Length).Equals(stem, Zip.Cmp));
                    var l = Parse(Read(f.FullName)); var hit = l.Where(s => s.Name != null && string.Equals(Leaf(s.Name), n, Zip.Cmp)).ToList(); if (hit.Count == 0 && own && l.Count == 1 && l[0].Name == null) hit = l; foreach (var s in hit.GroupBy(s => s.Kind).Select(g => g.First())) r.Add((s, f.Name));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            return r.OrderByDescending(x => x.Item1.Kind).GroupBy(x => x.Item1.Kind).Select(g => g.First()).Take(2).ToList();   // 센 것 둘이면 넉넉
        }
        static string Read(string f) { var b = File.ReadAllBytes(f); if (b.Length > 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2); try { return new UTF8Encoding(false, true).GetString(b); } catch (DecoderFallbackException) { return Encoding.GetEncoding(949).GetString(b); } }

        static HashAlgorithm Make(SumKind k)
        {
#if LINUX
            return k == SumKind.Md5 ? MD5.Create() : k == SumKind.Sha1 ? SHA1.Create() : k == SumKind.Sha256 ? SHA256.Create() : SHA512.Create();
#else
            return k == SumKind.Md5 ? new MD5Cng() : k == SumKind.Sha1 ? new SHA1Cng() : k == SumKind.Sha256 ? (HashAlgorithm)new SHA256Cng() : new SHA512Cng();
#endif
        }
        /// <summary>한 번 읽어 여러 가지를 함께 계산 (종류마다 다른 코어에서)</summary>
        public static Dictionary<SumKind, string> Compute(string file, IEnumerable<SumKind> kinds, Prog p, CancellationToken ct)
        {
            var ks = kinds.Distinct().ToList(); var hs = ks.Where(k => k != SumKind.Crc32).ToDictionary(k => k, Make); uint crc = 0; bool want = ks.Contains(SumKind.Crc32); byte[] a = new byte[1 << 20], b = new byte[1 << 20];
            try
            {
                using (var f = new FileStream(Disk.L(Path.GetFullPath(file)), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                {
                    long len = f.Length, done = 0; string n = Path.GetFileName(file); int k = f.Read(a, 0, a.Length); while (k > 0) { ct.ThrowIfCancellationRequested(); var now = a; int got = k; var next = f.ReadAsync(b, 0, b.Length); System.Threading.Tasks.Parallel.Invoke(hs.Values.Select(h => (Action)(() => h.TransformBlock(now, 0, got, null, 0))).Concat(want ? new Action[] { () => crc = Crc32.Update(crc, now, 0, got) } : new Action[0]).ToArray()); k = next.Result; var t = a; a = b; b = t; p?.Invoke(done += got, len, n); }
                }
                var r = new Dictionary<SumKind, string>(); foreach (var h in hs) { h.Value.TransformFinalBlock(new byte[0], 0, 0); r[h.Key] = string.Concat(h.Value.Hash.Select(x => x.ToString("x2"))); } if (want) r[SumKind.Crc32] = crc.ToString("x8"); return r;
            }
            catch (AggregateException ex) { throw ex.GetBaseException(); }
            finally { foreach (var h in hs.Values) h.Dispose(); }
        }
        public static List<SumHit> Compare(string file, List<(SumLine line, string from)> want, Prog p, CancellationToken ct)
        {
            if (want.Count == 0) return new List<SumHit>(); var got = Compute(file, want.Select(w => w.line.Kind), p, ct); return want.Select(w => new SumHit { File = file, From = w.from, Kind = w.line.Kind, Want = w.line.Hex, Got = got[w.line.Kind], Same = got[w.line.Kind] == w.line.Hex }).ToList();
        }
        /// <summary>붙여 넣은 글과 견줌. 이름이 적힌 값은 그 파일에, 값만 있으면 파일이 하나일 때 그 파일에</summary>
        public static List<SumHit> Paste(IList<string> files, string text, Prog p, CancellationToken ct)
        {
            var l = Parse(text); var r = new List<SumHit>(); foreach (var f in files) { string n = Path.GetFileName(f); var w = l.Where(s => s.Name != null && string.Equals(Leaf(s.Name), n, Zip.Cmp)).ToList(); if (w.Count == 0 && files.Count == 1) w = l.Where(s => s.Name == null || l.Count == 1).ToList(); else if (w.Count == 0) { var kinds = l.Where(s => s.Name == null).Select(s => s.Kind).Distinct().ToList(); if (kinds.Count > 0) { var g = Compute(f, kinds, p, ct); var hit = l.FirstOrDefault(s => s.Name == null && g[s.Kind] == s.Hex); if (hit != null) r.Add(new SumHit { File = f, From = I18n.T("붙여 넣은 값"), Kind = hit.Kind, Want = hit.Hex, Got = hit.Hex, Same = true }); } continue; }
                if (w.Count > 0) { var g = Compute(f, w.Select(s => s.Kind), p, ct); foreach (var k in w.GroupBy(s => s.Kind)) { var ok = k.FirstOrDefault(s => s.Hex == g[k.Key]); r.Add(new SumHit { File = f, From = I18n.T("붙여 넣은 값"), Kind = k.Key, Want = (ok ?? k.First()).Hex, Got = g[k.Key], Same = ok != null }); } } } return r;
        }
        public static string Say(SumHit h) => Title(h.Kind) + " " + (h.Same == true ? I18n.T("같음") : h.Same == false ? I18n.T("다름") : "?") + " · " + Path.GetFileName(h.File) + " · " + h.From + (h.Same == false ? "\n    " + I18n.F("적힌 값 {0}", h.Want) + "\n    " + I18n.F("이 파일 {0}", h.Got) : "");

        /// <summary>확인 값 파일의 글: .sfv 는 CRC32, 나머지는 sha256sum -c 로도 볼 수 있는 꼴</summary>
        public static string Text(IList<(string file, string hex)> l, SumKind k, string at)
        {
            string Rel(string f) { string full = Path.GetFullPath(f), root = Zip.NoSlash(Path.GetFullPath(at)) + Path.DirectorySeparatorChar; return (full.StartsWith(root, Zip.Cmp) ? full.Substring(root.Length) : Path.GetFileName(full)).Replace(Path.DirectorySeparatorChar, '/'); }
            return string.Concat(l.Select(x => k == SumKind.Crc32 ? Rel(x.file) + " " + x.hex.ToUpperInvariant() + "\n" : x.hex + "  " + Rel(x.file) + "\n"));
        }
        public static string FileName(IList<string> files, SumKind k) { string ext = k == SumKind.Crc32 ? ".sfv" : k == SumKind.Md5 ? ".md5" : k == SumKind.Sha1 ? ".sha1" : k == SumKind.Sha256 ? ".sha256" : ".sha512"; return files.Count == 1 ? Path.GetFileName(files[0]) + ext : k == SumKind.Crc32 ? "checksums.sfv" : Title(k).Replace("-", "") + "SUMS"; }
        /// <summary>확인 값 파일 만들기. 있던 파일은 덮어쓰지 않고 (2) 를 붙임. 반환 = 만든 파일</summary>
        public static string Write(IList<string> files, SumKind k, string output, Prog p, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(files[0])), to = output ?? Zip.Unique(Path.Combine(dir, FileName(files, k))); var l = new List<(string, string)>(); foreach (var f in files) l.Add((f, Compute(f, new[] { k }, p, ct)[k])); string part = Disk.Temp(Path.GetFullPath(to)); File.WriteAllText(part, Text(l, k, Path.GetDirectoryName(Path.GetFullPath(to))), new UTF8Encoding(false)); Disk.Put(part, Path.GetFullPath(to), output != null); return to;
        }
    }
}
