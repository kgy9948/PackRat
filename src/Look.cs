// 모르는 사람에게서 온 압축 파일을 대하는 곳: 어마어마하게 커지는 파일(압축 폭탄) 막기 · 풀기 전에 조심할 것 살펴보기 · 이름 속의 속임수. 디스크에 아무것도 쓰지 않음
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

#if !LINUX   // Windows 의 DLL 은 System32 에서만: 내려받기 폴더에 함께 놓인 같은 이름의 DLL 을 부르지 않게
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
#endif

namespace ZipNow
{
    /// <summary>풀면 지나치게 커지는 압축 파일. 사용자가 그러라고 했을 때만(Arc.BigOk) 풂</summary>
    public sealed class BigException : Exception { public BigException(string m) : base(m) { } }

    /// <summary>살펴본 결과 하나. Level 3 = 위험, 2 = 조심, 1 = 알아 둘 것</summary>
    public sealed class Finding { public int Level; public string Id, Text; public List<string> Names = new List<string>(); public int Count; }

    public static class Look
    {
        const long BigMin = 2L << 30; const int BigTimes = 200;
        /// <summary>넘치지 않는 합계 (크기를 거짓으로 적은 파일)</summary>
        internal static long Total(this IEnumerable<long> l) { long t = 0; foreach (var n in l) { if (n <= 0) continue; t += n; if (t < 0 || t > 1L << 60) return 1L << 60; } return t; }
        /// <summary>적힌 크기를 말이 되는 범위로 (1 PB 까지)</summary>
        internal static long Sane(long n) => n < 0 ? 0 : Math.Min(n, 1L << 50);
        /// <summary>풀면 이만큼까지는 이상하지 않음: 압축 파일의 200배, 적어도 2 GB</summary>
        internal static long Limit(long packed) => Math.Max(BigMin, packed > long.MaxValue / BigTimes ? long.MaxValue : packed * BigTimes);

        /// <summary>풀면 지나치게 커지는지. 괜찮으면 null, 아니면 알릴 말</summary>
        public static string TooBig(Arc a, Func<ZEntry, bool> only = null)
        {
            if (a.BigOk || !File.Exists(a.Path)) return null; long size = a.OnDisk, t = a.Entries.Where(e => !e.IsDir && !e.NoSize && (only == null || only(e))).Select(e => e.USize).Total();
            return t > Limit(size) ? I18n.F("{0} 짜리 압축 파일인데 풀면 {1} 이(가) 됩니다. 디스크를 가득 채우려고 만든 파일일 수 있습니다.", Kit.Size(size), Kit.Size(t)) : null;
        }
        internal static BigException Over(long done) => new BigException(I18n.F("풀린 크기가 {0} 을(를) 넘어 멈췄습니다. 디스크를 가득 채우려고 만든 파일일 수 있습니다.", Kit.Size(done)));

        // ── 이름 ──
        static bool Turn(char c) => c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069' || c == '\u200E' || c == '\u200F' || c == '\u061C';
        /// <summary>글자 방향을 뒤집는 문자: photo‮gpj.exe 가 photoexe.jpg 로 보이게 함. 풀 때는 '_' 로</summary>
        internal static string Flat(string s) { foreach (var c in s) if (Turn(c)) return new string(s.Select(x => Turn(x) ? '_' : x).ToArray()); return s; }
        /// <summary>화면 · 터미널에 보일 이름: 방향 문자 · 제어 문자(터미널을 조종하는 ESC 등)는 보이는 글자로, 너무 길면 줄임</summary>
        public static string Show(string s, int max = 400)
        {
            if (s == null) return ""; if (s.Length > max) { int k = max / 2; s = s.Substring(0, k) + "…" + s.Substring(s.Length - k); }
            foreach (var c in s) if (Turn(c) || c < 32 || c >= 127 && c < 160) return new string(s.Select(x => Turn(x) || x < 32 || x >= 127 && x < 160 ? '\uFFFD' : x).ToArray()); return s;
        }
        /// <summary>폴더가 너무 깊거나 이름이 너무 길어 풀 수 없는 항목 (폴더 트리에도 넣지 않음)</summary>
        public static bool Endless(string name) { if (name.Length < 512) return false; if (name.Length > 30000) return true; int n = 0; foreach (var c in name) if (c == '/' && ++n > 250) return true; return false; }

        static readonly HashSet<string> Runs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".exe", ".scr", ".com", ".pif", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".msi", ".msp", ".msix", ".appx", ".lnk", ".url", ".jar", ".cpl", ".reg", ".chm", ".scf", ".library-ms", ".settingcontent-ms", ".xll", ".docm", ".xlsm", ".pptm", ".sh", ".run", ".appimage", ".desktop", ".command", ".apk" };
        static readonly HashSet<string> Calm = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".pdf", ".txt", ".doc", ".docx", ".hwp", ".hwpx", ".xls", ".xlsx", ".ppt", ".pptx", ".mp3", ".mp4", ".avi", ".mkv", ".mov", ".zip", ".rtf", ".csv", ".html", ".htm", ".jfif", ".wav" };
        /// <summary>다른 것처럼 보이게 꾸민 이름인지: 사진.jpg.exe · 빈칸을 길게 넣어 확장자를 밀어낸 이름 · 방향을 뒤집은 이름</summary>
        internal static bool Disguise(string name)
        {
            string n = Leaf(name); foreach (var c in n) if (c >= '\u202A' && c <= '\u202E' || c >= '\u2066' && c <= '\u2069') return true; string t = n.TrimEnd(' ', '.'), x = Ext(t); if (!Runs.Contains(x)) return false;
            string stem = t.Substring(0, t.Length - x.Length); return Calm.Contains(Ext(stem.TrimEnd())) || stem.EndsWith("     ") || stem.EndsWith("\u3000\u3000") || stem.EndsWith("\u2003\u2003");
        }
        static string Leaf(string n) { n = n.TrimEnd('/'); return n.Substring(n.LastIndexOf('/') + 1); }
        static string Ext(string n) { int i = n.LastIndexOf('.'); return i < 0 ? "" : n.Substring(i); }
        static bool Outside(string n) => n.StartsWith("/") || n.Length > 1 && n[1] == ':' || ("/" + n + "/").Contains("/../");

        /// <summary>풀기 전에 조심할 것. 압축을 풀지 않고 목록과 머리말만 봄</summary>
        public static List<Finding> Scan(Arc a, CancellationToken ct = default)
        {
            var r = new List<Finding>(); void Add(int level, string id, string text, IEnumerable<string> names) { var l = names.ToList(); if (l.Count > 0) r.Add(new Finding { Level = level, Id = id, Text = text, Count = l.Count, Names = l.Take(20).Select(x => Show(x, 160)).ToList() }); }
            bool was = a.BigOk; a.BigOk = false; var big = TooBig(a); a.BigOk = was; if (big != null) r.Add(new Finding { Level = 3, Id = "big", Text = big, Count = 1 });
            var files = a.Entries.Where(e => !e.IsDir).ToList();
            Add(3, "disguise", "다른 종류로 보이게 꾸민 이름입니다. 열면 프로그램이 실행될 수 있습니다", files.Where(e => Disguise(e.Name)).Select(e => e.Name));
            Add(3, "outside", "푸는 폴더 밖에 쓰려는 이름입니다. PackRat 은 폴더 안으로 옮겨 풉니다", a.Entries.Where(e => Outside(e.Name)).Select(e => e.Name));
            Add(2, "links", "폴더 밖을 가리키는 링크입니다", a.Entries.Where(e => e.Link != null && !e.Hard && (Outside(e.Link) || Climbs(e.Name, e.Link))).Select(e => e.Name + " → " + e.Link));
            Add(2, "endless", "폴더가 너무 깊거나 이름이 너무 길어 풀지 않습니다", a.Entries.Where(e => Endless(e.Name)).Select(e => e.Name));
            if (a.Kind == ArcKind.Zip)
            {
                Add(3, "overlap", "여러 항목이 같은 자리의 데이터를 함께 씁니다. 보통 프로그램은 이렇게 만들지 않습니다", Overlap(files)); var (two, front) = Heads(a, files, ct);
                Add(3, "names", "목록에 적힌 이름과 내용 앞에 적힌 이름이 다릅니다. 프로그램마다 다른 파일로 보일 수 있습니다", two);
                if (front > 0) r.Add(new Finding { Level = 2, Id = "front", Text = I18n.F("압축 파일 앞에 다른 데이터가 {0} 붙어 있습니다 (스스로 풀리는 프로그램이거나 숨긴 파일)", Kit.Size(front)), Count = 1 });
            }
            Add(1, "programs", "실행되는 파일이 들어 있습니다. 보낸 사람을 아는지 확인하세요", files.Where(e => Runs.Contains(Ext(Leaf(e.Name).TrimEnd(' ', '.'))) && !Disguise(e.Name)).Select(e => e.Name));
            return r.OrderByDescending(f => f.Level).ToList();
        }
        static bool Climbs(string name, string link) { int d = name.TrimEnd('/').Count(c => c == '/'); foreach (var x in link.Replace('\\', '/').Split('/')) { if (x == "..") { if (--d < 0) return true; } else if (x.Length > 0 && x != ".") d++; } return false; }
        static IEnumerable<string> Overlap(List<ZEntry> files) { long end = -1; ZEntry last = null; foreach (var e in files.Where(x => x.CSize > 0 && x.Offset >= 0).OrderBy(x => x.Offset)) { if (e.Offset < end) yield return e.Name + " · " + last.Name; if (e.Offset + 30 + e.CSize > end) { end = e.Offset + 30 + e.CSize; last = e; } } }
        /// <summary>항목마다 내용 앞의 이름을 읽어 목록과 견줌 (3,000개까지) · ZIP 앞에 붙은 데이터의 크기</summary>
        static (List<string>, long) Heads(Arc a, List<ZEntry> files, CancellationToken ct)
        {
            var two = new List<string>(); long front = a.Entries.Count > 0 ? a.Entries.Min(e => e.Offset) : 0;
            try
            {
                using (var fs = new FileStream(Disk.L(a.Path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess)) using (var r = new BinaryReader(fs))
                    foreach (var e in files.Take(3000))
                    {
                        ct.ThrowIfCancellationRequested(); if (e.Offset < 0 || e.Offset > fs.Length - 30) continue; fs.Position = e.Offset; var h = r.ReadBytes(30); if (h.Length < 30 || BitConverter.ToUInt32(h, 0) != 0x04034b50) continue;
                        var n = r.ReadBytes(BitConverter.ToUInt16(h, 26)); string s = Zip.Decode(n, (e.Flags & 0x800) != 0).Replace('\\', '/'); if (s != e.Name && Hangul(s) != Hangul(e.Name)) two.Add(e.Name + " ≠ " + s);
                    }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return (two, front);
        }
        static string Hangul(string s) { try { return s.Normalize(NormalizationForm.FormC).TrimEnd('/'); } catch (ArgumentException) { return s; } }

        /// <summary>한 줄로: "조심할 것 2가지: …". 없으면 null (알아 둘 것만 있을 때도)</summary>
        public static string Short(List<Finding> l) { var w = l.Where(f => f.Level >= 2).ToList(); return w.Count == 0 ? null : I18n.F("조심할 것 {0}가지: {1}", w.Count, I18n.T(w[0].Text)); }
        public static string Text(List<Finding> l) => string.Join("\n", l.Select(f => (f.Level == 3 ? "⚠ " : f.Level == 2 ? "! " : "· ") + I18n.T(f.Text) + (f.Names.Count > 0 ? "\n    " + string.Join("\n    ", f.Names.Take(4)) + (f.Count > 4 ? "\n    " + I18n.F("… {0}개 더", f.Count - 4) : "") : "")));
    }
}
