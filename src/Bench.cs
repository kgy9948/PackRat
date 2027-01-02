// 성능 테스트: 지어낸 자료(또는 고른 파일)를 형식 · 세기마다 정말로 압축하고 다시 읽어 재 봄. 임시 자료는 자리가 가장 많은 드라이브에 두고 끝나면 지움
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public sealed class BenchRow { public string Ext, Name; public Preset Kind; public long Bytes; public double Pack, Unpack, Percent, Cores; public long Memory; }
    public sealed class BenchResult
    {
        public List<BenchRow> Rows = new List<BenchRow>(); public double Seconds, Busy; public bool Battery, Own; public DateTime When = DateTime.Now; public long Bytes; public int Cores = Environment.ProcessorCount; public long Memory;
        static double Score(BenchRow r, double weight) => Math.Log(Math.Max(.01, r.Percent)) * weight - Math.Log(Math.Max(.1, r.Pack));
        public BenchRow Fast => Rows.OrderByDescending(r => r.Pack).FirstOrDefault(); public BenchRow Small => Rows.OrderBy(r => r.Percent).ThenByDescending(r => r.Pack).FirstOrDefault();
        /// <summary>크기와 빠르기를 함께 본 것: 10% 작아지는 것을 두 배쯤 느려지는 것과 맞바꿈</summary>
        public BenchRow Fair => Rows.OrderBy(r => Score(r, 6.6)).FirstOrDefault();
    }

    public static class Bench
    {
        const int Unit = 1 << 20;
        /// <summary>지어낸 1 MB: 0 글 · 1 프로그램 소스 · 2 표 · 3 프로그램 같은 것 · 4 사진 같은 것(줄지 않음)</summary>
        internal static byte[] Made(int kind, int seed)
        {
            var r = new Random(seed * 31 + kind); var b = new byte[Unit]; if (kind == 4) { r.NextBytes(b); return b; }
            if (kind == 3) { int reg = 0; for (int i = 0; i < Unit;) { int op = r.Next(100); if (op < 30) { b[i++] = 0x8B; if (i < Unit) b[i++] = (byte)(0x40 + r.Next(8) * 8 + reg); if (i < Unit) b[i++] = (byte)(r.Next(24) * 4); reg = r.Next(8); } else if (op < 45) { b[i++] = 0xE8; for (int k = 0, v = r.Next(4000) * 16; k < 4 && i < Unit; k++, v >>= 8) b[i++] = (byte)v; } else if (op < 60) { b[i++] = 0; if (i < Unit) b[i++] = 0; } else if (op < 75) { b[i++] = 0x48; if (i < Unit) b[i++] = (byte)(0x80 + r.Next(16)); } else b[i++] = (byte)r.Next(256); } return b; }
            var words = new string[1800]; var w = new Random(77); string syl = "ka lo mi re su ta no vi er an in or es de li co po ra te ing ment tion ly the and for"; var sy = syl.Split(' '); for (int i = 0; i < words.Length; i++) { var x = new StringBuilder(); for (int k = 1 + w.Next(3); k > 0; k--) x.Append(sy[w.Next(sy.Length)]); words[i] = x.ToString(); } string W() { double d = r.NextDouble(); return words[(int)(d * d * d * words.Length)]; }
            var s = new StringBuilder(Unit + 400); int line = 0; while (s.Length < Unit) { line++; if (kind == 0) { s.Append(W()).Append(r.Next(9) == 0 ? ".\n" : r.Next(7) == 0 ? ", " : " "); } else if (kind == 1) { string ind = new string(' ', 4 * r.Next(4)); int t = r.Next(5); s.Append(ind).Append(t == 0 ? "if (" + W() + " == null) return " + W() + "." + W() + ";" : t == 1 ? "var " + W() + " = new " + W() + "(" + W() + ", " + r.Next(100) + ");" : t == 2 ? "// " + W() + " " + W() + " " + W() : t == 3 ? "public static void " + W() + "(" + W() + " " + W() + ")" : "{ " + W() + "." + W() + "(\"" + W() + "\"); }").Append('\n'); } else s.Append(line).Append(',').Append("2026-").Append((1 + r.Next(12)).ToString("00")).Append('-').Append((1 + r.Next(28)).ToString("00")).Append(',').Append(W()).Append(',').Append(r.Next(100000) / 100.0).Append(',').Append(r.Next(3) == 0 ? "ok" : "wait").Append('\n'); }
            return Encoding.ASCII.GetBytes(s.ToString(0, Unit));
        }
        static readonly int[] Order = { 0, 1, 4, 3, 2, 1, 4, 0, 3, 4 };   // 글 · 소스 · 표 50%, 프로그램 20%, 줄지 않는 것 30% 쯤

        public static BenchResult Run(bool thorough, IList<string> own, CheckOptions gate, Action<double, string, BenchRow> say, CancellationToken ct)
        {
            var all = Stopwatch.StartNew(); double off = 0; gate = gate ?? new CheckOptions(); var res = new BenchResult { Busy = Machine.Busy(), Battery = Machine.OnBattery, Own = own != null && own.Count > 0, Memory = Machine.AllMemory }; string dir = Path.Combine(Machine.Roomiest(1L << 30), ".packrat-bench-" + Guid.NewGuid().ToString("N").Substring(0, 8)), src = Path.Combine(dir, "s");
            var exts = new[] { ".zip", ".7z", ".tar.zst", ".tar.gz", ".tar.xz", ".tar.bz2" }.Where(e => Tar.Formats().Any(f => f.ext == e)).ToList(); if (!thorough) exts = exts.Take(4).ToList(); int turns = exts.Count * 3, turn = 0; double budget = thorough ? 54 : 12, slot = budget / turns; long most = (thorough ? 256L : 64L) << 20;
            try
            {
                say?.Invoke(0, "자료를 만드는 중…", null); Directory.CreateDirectory(src);
#if !LINUX
                try { File.SetAttributes(dir, FileAttributes.Hidden | FileAttributes.Directory); } catch (IOException) { }
#endif
                GC.Collect(); Trim(); var self = Process.GetCurrentProcess(); long memory0 = self.WorkingSet64; var files = new List<string>(); int ready = 0; if (res.Own) Guess.Sample(own, null, src, thorough ? 384 : 96, ct, out _, out _); void Need(int mb) { for (; ready < mb; ready++) { ct.ThrowIfCancellationRequested(); string f = Path.Combine(src, (ready / 100).ToString(), ready + ".bin"); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f, Made(Order[ready % 10], ready % 40)); files.Add(f); } }
                if (res.Own) { files = Directory.GetFiles(src, "*", SearchOption.AllDirectories).ToList(); if (files.Count == 0) return res; } else Need(10);
                foreach (var ext in exts) foreach (var kind in Presets.Three)
                {
                    ct.ThrowIfCancellationRequested(); string name = Tar.Formats().First(f => f.ext == ext).name; double at = turn++ / (double)turns; say?.Invoke(at, name + " · " + Presets.Name(kind), null);
                    var r = new BenchRow { Ext = ext, Name = name, Kind = kind }; List<string> now = files; if (!res.Own) { Need(10); now = files.Take(10).ToList(); double first = Once(r, ext, kind, now, dir, gate, ct, ref off, memory0); double percent = r.Percent; long want = (long)(r.Bytes * slot * .7 / Math.Max(.02, first)); if (want > r.Bytes * 5 / 4) { int mb = (int)Math.Max(10, Math.Min(most, want) >> 20); Need(mb); now = files.Take(mb).ToList(); Once(r, ext, kind, now, dir, gate, ct, ref off, memory0); r.Percent = percent; } } else Once(r, ext, kind, now, dir, gate, ct, ref off, memory0);   // 크기는 세 가지 모두 같은 자료로 잰 것, 빠르기는 넉넉한 양으로
                    res.Rows.Add(r); res.Bytes += r.Bytes; say?.Invoke(turn / (double)turns, name + " · " + Presets.Name(kind), r);
                }
                res.Seconds = all.Elapsed.TotalSeconds - off; return res;
            }
            finally { Disk.Wipe(dir); }
        }
        /// <summary>지난번에 쓰고 놓아둔 메모리를 돌려줘, 이번에 쓴 것만 재게</summary>
        static void Trim()
        {
#if !LINUX
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
#endif
        }
#if !LINUX
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);
#endif
        static double Once(BenchRow r, string ext, Preset kind, List<string> files, string dir, CheckOptions gate, CancellationToken ct, ref double off, long base_)
        {
            string o = Path.Combine(dir, "x" + ext); var me = Process.GetCurrentProcess(); double held = 0; Prog p = (d, t, c) => { if (gate.Go.IsSet) return; var w = Stopwatch.StartNew(); gate.Go.Wait(ct); lock (gate) held += w.Elapsed.TotalSeconds; }; long size = files.Sum(f => new FileInfo(f).Length); var plan = Presets.Choose(kind, ext, files, null, ct); if (ext == ".7z" && plan.Seg * (long)plan.Lzma > size) plan.Seg = (int)Math.Max(4 << 20, size / plan.Lzma);
            GC.Collect(); Trim();
#if LINUX
            me.Refresh(); base_ = me.WorkingSet64;
#endif
            long peak = base_; bool stop = false; var watch = new Thread(() => { var q = Process.GetCurrentProcess(); while (!stop) { q.Refresh(); peak = Math.Max(peak, q.WorkingSet64); Thread.Sleep(30); } }) { IsBackground = true }; watch.Start(); var cpu = me.TotalProcessorTime; var sw = Stopwatch.StartNew(); OpResult made;
            try { made = Archive.Create(o, files, plan, null, p, ct); } finally { stop = true; watch.Join(); } double s = Math.Max(.001, sw.Elapsed.TotalSeconds - held); me.Refresh(); r.Cores = Math.Min(Environment.ProcessorCount, (me.TotalProcessorTime - cpu).TotalSeconds / s); r.Bytes = size; r.Pack = size / 1048576.0 / s; r.Percent = new FileInfo(o).Length * 100.0 / size; r.Memory = Math.Max(0, peak - base_); off += held; held = 0;
            var a = Archive.Open(o, null, ct); sw.Restart(); var t_ = ext == ".7z" && Lzma2.Worth(o, a.OnDisk) ? Lzma2.Test(a, p, ct, Zip.Threads) : null; if (t_ == null) t_ = Archive.Extract(a, null, null, Conflict.Skip, p, ct, true); double u = Math.Max(.001, sw.Elapsed.TotalSeconds - held); off += held; if (t_.Errors.Count > 0 || made.Errors.Count > 0) throw new IOException(name_(o) + ": " + (t_.Errors.Concat(made.Errors).First())); r.Unpack = size / 1048576.0 / u; File.Delete(o); return s + u; string name_(string x) => Path.GetFileName(x);
        }

        // ── 이 PC 의 빠르기를 기억 (자동이 바라는 시간에 맞출 때 씀) ──
        static double Known(string ext, Preset k) => k == Preset.Loose ? ext == ".zip" ? 400 : ext == ".7z" ? 110 : ext == ".tar.zst" ? 900 : 300 : k == Preset.Auto ? ext == ".zip" ? 200 : ext == ".7z" ? 35 : ext == ".tar.zst" ? 350 : ext == ".tar.xz" ? 30 : 250 : ext == ".zip" || ext == ".tar.gz" ? 40 : ext == ".tar.zst" ? 20 : 8;
        public static void Keep(BenchResult r) { foreach (var x in r.Rows) Kit.Set("bench." + x.Ext.TrimStart('.') + "." + Presets.Key(x.Kind), Math.Round(x.Pack, 1)); var f = r.Fair; if (f != null) Kit.Set("bench.best", f.Ext + " " + Presets.Key(f.Kind)); Kit.Set("bench.when", r.When.ToString("yyyy-MM-dd")); }
        public static double Rate(string ext, Preset k) { double v = Kit.GetNum("bench." + ext.TrimStart('.') + "." + Presets.Key(k), 0); return v > 0 ? v : Known(ext, k) * Zip.Threads / 12.0; }
        /// <summary>이 값으로 압축하면 몇 초쯤일지: 재 본 세 가지 사이를 단계로 이어 어림</summary>
        internal static double Seconds(Plan p, string ext, Presets.Look k)
        {
            double lo = Rate(ext, Preset.Loose), mid = Rate(ext, Preset.Auto), hi = Rate(ext, Preset.Tight); int l = Math.Max(1, p.Level); double v = l <= 6 ? Math.Exp(Math.Log(lo) + (Math.Log(mid) - Math.Log(lo)) * (l - 1) / 5.0) : Math.Exp(Math.Log(mid) + (Math.Log(hi) - Math.Log(mid)) * (l - 6) / 3.0); double packed = ext == ".zip" ? k.Packed * .8 : 0; return k.Bytes / 1048576.0 * (1 - packed) / Math.Max(.5, v * p.Cores / Math.Max(1.0, Zip.Threads));
        }

        // ── 글 ──
        public static string[] Head => new[] { "형식", "세기", "압축", "풀기", "크기", "코어", "메모리" }.Select(I18n.T).ToArray();
        static string Rate_(double v) => (v < 10 ? v.ToString("0.0") : v.ToString("N0")) + " MB/s";
        public static string[] Cells(BenchRow r) => new[] { r.Name, Presets.Name(r.Kind), Rate_(r.Pack), Rate_(r.Unpack), r.Percent.ToString("0.0") + "%", r.Cores < .05 ? "–" : r.Cores.ToString("0.0"), r.Memory < 1 << 20 ? "–" : Kit.Size(r.Memory) };   // 바깥 프로그램(xz)이 한 일은 셀 수 없음
        public static string Best(BenchResult r) { string N(BenchRow x) => x.Name + " " + Presets.Name(x.Kind); return r.Rows.Count == 0 ? "" : I18n.F("빨리: {0} · 고르게: {1} · 가장 작게: {2}", N(r.Fast), N(r.Fair), N(r.Small)); }
        public static string Text(BenchResult r)
        {
            var l = new List<string[]> { Head }; l.AddRange(r.Rows.Select(Cells)); var w = Enumerable.Range(0, Head.Length).Select(i => l.Max(x => Wide(x[i]))).ToArray(); var b = new StringBuilder(); b.AppendLine(I18n.F("PackRat {0} 성능 테스트 — {1}", Kit.Version, r.When.ToString("yyyy-MM-dd HH:mm"))); b.AppendLine(I18n.F("코어 {0}개 · 메모리 {1} · {2}", r.Cores, Kit.Size(r.Memory), I18n.T(r.Own ? "고른 파일" : "지어낸 자료 (글 · 소스 · 표 50%, 프로그램 20%, 줄지 않는 것 30%)"))); foreach (var x in Warn(r)) b.AppendLine("! " + x); b.AppendLine();
            foreach (var x in l) { for (int i = 0; i < x.Length; i++) { int pad = w[i] - Wide(x[i]); b.Append(i < 2 ? x[i] + new string(' ', pad + 2) : new string(' ', pad) + x[i] + "  "); } b.AppendLine(); } b.AppendLine(); b.AppendLine(Best(r)); return b.ToString();
        }
        static int Wide(string s) => s.Sum(c => c >= 0x1100 && (c <= 0x115F || c >= 0x2E80 && c <= 0xD7A3 || c >= 0xFF00 && c <= 0xFF60) ? 2 : 1);
        public static List<string> Warn(BenchResult r) { var l = new List<string>(); if (r.Busy > .25) l.Add(I18n.F("재기 전부터 PC 가 바빴습니다 (프로세서 {0}%). 실제보다 느리게 나왔을 수 있습니다", (int)(r.Busy * 100))); if (r.Battery) l.Add(I18n.T("배터리로 돌고 있어 실제보다 느리게 나왔을 수 있습니다")); return l; }
        public static string Csv(BenchResult r) => "\uFEFF" + string.Join("\r\n", new[] { string.Join(",", Head) }.Concat(r.Rows.Select(x => string.Join(",", new[] { x.Name, Presets.Name(x.Kind), N(x.Pack), N(x.Unpack), N(x.Percent), N(x.Cores), (x.Memory >> 20).ToString() })))) + "\r\n"; static string N(double v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        public static Dictionary<string, object> Json(BenchResult r) => new Dictionary<string, object> { ["cores"] = r.Cores, ["busy"] = Math.Round(r.Busy, 2), ["battery"] = r.Battery, ["own"] = r.Own, ["seconds"] = Math.Round(r.Seconds, 1), ["rows"] = r.Rows.Select(x => (object)new Dictionary<string, object> { ["ext"] = x.Ext, ["preset"] = Presets.Key(x.Kind), ["pack"] = Math.Round(x.Pack, 1), ["unpack"] = Math.Round(x.Unpack, 1), ["percent"] = Math.Round(x.Percent, 2), ["cores"] = Math.Round(x.Cores, 1), ["memory"] = x.Memory }).ToList(), ["best"] = r.Fair == null ? null : new Dictionary<string, object> { ["ext"] = r.Fair.Ext, ["preset"] = Presets.Key(r.Fair.Kind) } };
    }
}
