// 압축 세기 세 가지: 넉넉하게 · 자동 · 빡빡하게. 숫자는 재어 보고 정한 것 (README 의 표). 자동은 내용을 조금 눌러 보고, 코어 · 남은 메모리 · 배터리 · 바라는 시간까지 보고 고름
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public enum Preset { Loose, Auto, Tight, Own }

    /// <summary>한 번의 압축에 쓸 값. Level 0(저장) ~ 9, Seg = 7z · bz2 를 나란히 하는 조각 크기, Zstd = zstd 의 단계 (0 = Level 에서)</summary>
    public sealed class Plan
    {
        public Preset Kind = Preset.Own; public int Level = 5, Threads, Seg = 24 << 20, Zstd; public bool Mix, Long; public string Why = "";   // Mix = ZIP 에서 파일마다 알맞은 세기로
        public int Cores => Threads > 0 ? Threads : Zip.Threads;
        public static implicit operator Plan(int level) => Own(level);
        /// <summary>직접 고른 단계 (0 ~ 9)</summary>
        public static Plan Own(int level) => Fit(new Plan { Level = Math.Max(0, Math.Min(9, level)), Seg = level >= 9 ? 128 << 20 : level >= 7 ? 48 << 20 : 24 << 20 });
        /// <summary>LZMA 한 코어가 쓰는 메모리: 사전의 11배쯤 + 조각과 결과</summary>
        internal static long Memory(int level, int seg) => Need(level, seg);
        static long Need(int level, int seg) { long dict = level <= 1 ? 1 : level == 2 ? 2 : level <= 4 ? 4 : level <= 6 ? 8 : level == 7 ? 16 : level == 8 ? 32 : 64; return (dict * 105 / 10 << 20) + seg * 2L; }
        /// <summary>남은 메모리의 반을 넘지 않게: 먼저 나란히 하는 수를, 그래도 모자라면 단계를 낮춤</summary>
        public static Plan Fit(Plan p)
        {
            long room = Math.Max(256L << 20, Machine.FreeMemory / 2); while (p.Level > 1 && Need(p.Level, p.Seg) > room) { p.Level--; p.Seg = Math.Max(8 << 20, p.Seg / 2); } p.Lzma = (int)Math.Max(1, Math.Min(p.Cores, room / Need(p.Level, p.Seg))); return p;
        }
        /// <summary>zstd 에 쓸 코어 수: 센 단계는 코어마다 200 MB 쯤 쓰므로 남은 메모리의 반까지만</summary>
        public int Zs => (Zstd > 0 ? Zstd : Level * 2) < 15 ? Cores : (int)Math.Max(1, Math.Min(Cores, Machine.FreeMemory / 2 / (200L << 20)));
        /// <summary>7z · xz 에 쓸 코어 수 (메모리에 맞춘 것)</summary>
        public int Lzma = 1;
    }

    public static class Presets
    {
        public static readonly Preset[] Three = { Preset.Loose, Preset.Auto, Preset.Tight };
        public static string Name(Preset p) => I18n.T(p == Preset.Loose ? "넉넉하게" : p == Preset.Auto ? "자동" : p == Preset.Tight ? "빡빡하게" : "직접 고름");
        public static string Say(Preset p) => I18n.T(p == Preset.Loose ? "빨리 끝나고 파일은 조금 큼. 코어와 메모리를 다른 일에 남겨 둠" : p == Preset.Auto ? "내용과 이 PC 를 보고 알맞게 고름" : p == Preset.Tight ? "가장 작게. 오래 걸리고 메모리를 더 씀. 어느 프로그램에서나 열리는 것은 그대로" : "아래에서 단계를 직접 고름");
        public static string Key(Preset p) => p.ToString().ToLowerInvariant();
        public static Preset? Parse(string s) { foreach (var p in new[] { Preset.Loose, Preset.Auto, Preset.Tight, Preset.Own }) if (string.Equals(s, Key(p), StringComparison.OrdinalIgnoreCase) || s == new[] { "넉넉하게", "자동", "빡빡하게", "직접" }[(int)p]) return p; return null; }

        /// <summary>고른 것. 전에 단계를 직접 바꿔 둔 사람은 그대로 '직접 고름'</summary>
        public static Preset Saved { get => Parse(Kit.Get("preset", "")) ?? (Kit.GetNum("level", 5) == 5 ? Preset.Auto : Preset.Own); set => Kit.Set("preset", Key(value)); }
        /// <summary>바라는 시간 (초, 0 = 정하지 않음)</summary>
        public static int Wish { get => (int)Math.Max(0, Math.Min(86400, Kit.GetNum("preset.wish", 0))); set => Kit.Set("preset.wish", value <= 0 ? null : (object)value); }

        /// <summary>내용을 보지 않고 정하는 값</summary>
        public static Plan Of(Preset p, string ext, int level = 5)
        {
            int all = Zip.Threads; if (p == Preset.Own) { var o = Plan.Own(level); o.Kind = p; return o; }
            if (p == Preset.Loose) return Plan.Fit(new Plan { Kind = p, Level = 1, Threads = Math.Max(1, all / 2), Seg = 8 << 20, Zstd = 1 });
            if (p == Preset.Tight) return Plan.Fit(new Plan { Kind = p, Level = ext == ".zip" ? 7 : ext == ".tar.xz" ? 8 : 9, Seg = 128 << 20, Zstd = 19, Mix = ext == ".zip", Long = ext == ".tar.zst" && Machine.FreeMemory > 3L << 30 });   // Long: 128 MB 앞까지 같은 내용을 찾음 (zstd 의 기본 한도라 어디서나 풀림)
            return Plan.Fit(new Plan { Kind = Preset.Auto, Level = ext == ".tar.bz2" ? 9 : 6, Seg = 24 << 20, Zstd = ext == ".tar.zst" ? 9 : 0, Mix = true });
        }

        public sealed class Look { public long Files, Bytes; public double Packed, Ratio = 1; public bool Any; }
        /// <summary>고르게 뽑은 32곳(64 KB 씩)을 재빨리 눌러 봄: 이미 압축된 것의 몫과 줄어드는 정도</summary>
        public static Look Peek(IList<(string Full, long Size)> all, CancellationToken ct)
        {
            var r = new Look { Files = all.Count, Bytes = all.Select(f => f.Size).Total() }; if (r.Bytes == 0) return r; const int N = 32, Piece = 64 << 10; long step = Math.Max(1, r.Bytes / N), next = step / 2, at = 0, took = 0, made = 0, packed = 0; var b = new byte[Piece];
            foreach (var f in all)
            {
                long end = at + f.Size; if (end <= next) { at = end; continue; } try { using (var s = new FileStream(Disk.L(f.Full), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1)) while (next < end) { ct.ThrowIfCancellationRequested(); s.Position = Math.Min(next - at, Math.Max(0, f.Size - Piece)); int n = s.Read(b, 0, Piece); next += step; if (n <= 0) continue; int z = Squeeze.Pack(b, 0, n, true, 0).Length; took += n; made += Math.Min(n, z); if (z > n * .96) packed += n; } } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { while (next < end) next += step; } at = end;
            }
            if (took > 0) { r.Any = true; r.Packed = packed / (double)took; r.Ratio = made / (double)took; } return r;
        }
        internal static List<(string, long)> List(IList<string> inputs, Excl excl, CancellationToken ct)
        {
            var l = new List<(string, long)>(); var junk = new OpResult();
#if LINUX
            foreach (var i in Zip.Walk(inputs, junk.Errors, ct, excl)) if (i.Link == null && i.St.IsReg) l.Add((i.Full, i.St.Size));
#else
            foreach (var i in Zip.Gather(inputs, Path.Combine(Path.GetTempPath(), "packrat-none"), junk, ct, excl)) if (!i.Dir) l.Add((i.Full, i.Size));
#endif
            return l;
        }
        /// <summary>압축을 시작할 때 쓸 값. 자동이면 내용과 이 PC 를 보고 고르고, 무엇을 왜 골랐는지 Why 에</summary>
        public static Plan Choose(Preset p, string ext, IList<string> inputs, Excl excl, CancellationToken ct, int level = 5) => p != Preset.Auto ? Of(p, ext, level) : Auto(ext, List(inputs, excl, ct), ct);
        public static Plan Auto(string ext, IList<(string, long)> files, CancellationToken ct, bool? battery = null, int? wish = null)
        {
            var k = Peek(files, ct); var p = Of(Preset.Auto, ext); bool bat = battery ?? Machine.OnBattery; int want = wish ?? Wish; var why = new List<string>(); bool zip = ext == ".zip";
            if (k.Packed > .8) { if (!zip) { p.Level = ext == ".7z" ? 2 : 1; p.Zstd = 1; p.Seg = 8 << 20; } why.Add(I18n.T(zip ? "대부분 이미 압축된 것이라 저장만" : "대부분 이미 압축된 것이라 빠르게")); } else if (k.Packed > .25) why.Add(I18n.T(zip ? "사진 · 동영상은 저장만, 글은 세게" : "섞여 있어 보통으로")); else why.Add(I18n.T(zip ? k.Ratio < .5 ? "글이 많아 세게" : "파일마다 알맞게" : k.Ratio < .5 ? "잘 줄어드는 내용이라 세게" : "보통으로"));
            if (!zip && k.Packed <= .25 && k.Ratio < .5 && k.Bytes < 256L << 20 && !bat) { p.Level = ext == ".7z" || ext == ".tar.xz" ? 7 : 6; p.Seg = 48 << 20; if (p.Zstd > 0) p.Zstd = 12; }
            if (zip && k.Bytes * (1 - k.Packed) > 1L << 30) p.Level = 5;   // 큰 것은 세게 할 만큼 이득이 크지 않음
            if (bat) { p.Threads = Math.Max(1, Zip.Threads / 2); if (p.Level > 5) p.Level = 5; if (p.Zstd > 6) p.Zstd = 6; if (zip) p.Level = 5; why.Add(I18n.T("배터리라 가볍게")); }
            // 바라는 시간이 있으면 어림해서 넘지 않는 데까지 낮춤
            if (want > 0 && k.Bytes > 0) { for (int i = 0; i < 4; i++) { double s = Bench.Seconds(p, ext, k); if (s <= want || p.Level <= 1) break; p.Level = p.Level > 5 ? 5 : p.Level > 3 ? 3 : 1; if (p.Zstd > 0) p.Zstd = p.Level > 3 ? 6 : p.Level > 1 ? 3 : 1; if (p.Level <= 1) p.Seg = 8 << 20; if (i == 0) why.Add(I18n.F("{0} 안에 끝나게", Long(want))); } }
            p = Plan.Fit(p); if (!zip && p.Lzma < p.Cores && (ext == ".7z" || ext == ".tar.xz") && Machine.FreeMemory < 3L << 30) why.Add(I18n.T("남은 메모리에 맞춰")); p.Why = string.Join(" · ", why); return p;
        }

        /// <summary>바라는 시간을 글로 (30초 · 5분)</summary>
        public static string Long(int s) => s < 60 ? I18n.F("{0}초", s) : I18n.F("{0}분", s / 60);

        static readonly HashSet<string> Texts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".log", ".csv", ".tsv", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ts", ".jsx", ".tsx", ".cs", ".c", ".h", ".cpp", ".hpp", ".cc", ".java", ".kt", ".py", ".rs", ".go", ".php", ".rb", ".sh", ".bat", ".ps1", ".sql", ".yml", ".yaml", ".ini", ".toml", ".cfg", ".conf", ".svg", ".tex", ".srt", ".smi", ".vtt", ".rtf", ".eml", ".lua", ".swift", ".vue", ".gradle", ".properties" };
        /// <summary>ZIP 에서 이 파일의 세기 (tight = 이름은 보지 않고, 눌러 봐서 줄지 않는 것만 저장): 이미 압축된 것은 저장, 글은 세게, 나머지는 보통 (Mix)</summary>
        internal static Level Each(string name, string full, long size, Level level, bool packedName, bool tight)
        {
            if (size < 64 || packedName && !tight || size >= 64 << 10 && Labs.LooksPacked(full)) return Level.Store; return tight || Texts.Contains(Path.GetExtension(name)) && level >= Level.Strong ? Level.Strong : Level.Normal;
        }
    }
}
