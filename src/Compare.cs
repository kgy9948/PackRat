// 비교: 압축 파일끼리, 또는 압축 파일과 폴더에서 무엇이 다른지. 이름 · 크기 · 내용의 확인 값(CRC-32)으로 봄. 아무것도 고치지 않음
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public enum DiffKind { Differ, OnlyA, OnlyB, Unsure, Same }
    public sealed class DiffRow { public string Name; public DiffKind Kind; public long SizeA = -1, SizeB = -1; public DateTime TimeA, TimeB; }
    public sealed class DiffResult { public List<DiffRow> Rows = new List<DiffRow>(); public List<string> Errors = new List<string>(); public string NoteA, NoteB; public int Count(DiffKind k) => Rows.Count(r => r.Kind == k); public bool Equal => Errors.Count == 0 && Rows.All(r => r.Kind == DiffKind.Same); }

    public static class Compare
    {
        sealed class One { public string Name; public long Size; public DateTime Time; public uint? Sum; public Func<uint?> Read; }
        sealed class Sum32 : Stream
        {
            public uint Crc; public long N; public override void Write(byte[] b, int o, int c) { Crc = Crc32.Update(Crc, b, o, c); N += c; }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => N; public override long Position { get => N; set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }

        /// <summary>한쪽의 파일들: ZIP 은 목록에 적힌 확인 값, 다른 형식은 읽어서, 폴더는 크기가 같을 때만 읽음</summary>
        static List<One> Side(Arc a, string folder, DiffResult res, Prog prog, CancellationToken ct)
        {
            var l = new List<One>();
            if (a == null)
            {
                string root = Zip.NoSlash(Path.GetFullPath(folder)); var st = new Stack<string>(); st.Push(root);
                while (st.Count > 0)
                {
                    ct.ThrowIfCancellationRequested(); string d = st.Pop();
                    try
                    {
                        foreach (var f in new DirectoryInfo(Disk.L(d)).GetFileSystemInfos())
                        {
                            string full = Disk.S(f.FullName); if ((f.Attributes & FileAttributes.ReparsePoint) != 0 && Disk.IsLink(full)) continue; if (f is DirectoryInfo) { st.Push(full); continue; }
                            l.Add(new One { Name = full.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/'), Size = ((FileInfo)f).Length, Time = f.LastWriteTime, Read = () => Hash(full, res, prog, ct) });
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { res.Errors.Add(d + ": " + ex.Message); }
                }
                return l;
            }
            if (a.Broken != null) res.Errors.Add(Path.GetFileName(a.Path) + ": " + I18n.T(a.Broken));
            if (a.Kind == ArcKind.Zip) { foreach (var e in a.Entries.Where(x => !x.IsDir)) l.Add(new One { Name = e.Name, Size = e.USize, Time = e.Time, Sum = e.Encrypted && e.Ae2 ? (uint?)null : e.Crc }); return l; }
            long total = Math.Max(1, a.Total), done = 0;
            try
            {
                Tar.Each(a, (e, copy) =>
                {
                    if (e.IsDir) return; if (e.Link != null) { var b = Encoding.UTF8.GetBytes(e.Link); l.Add(new One { Name = e.Name, Size = b.Length, Time = e.Time, Sum = Crc32.Update(0, b, 0, b.Length) }); return; }
                    var s = new Sum32(); string name = a.Kind == ArcKind.Gz1 ? a.Entries[0].Name : e.Name; try { copy(s); l.Add(new One { Name = name, Size = s.N, Time = e.Time, Sum = s.Crc }); } catch (Exception ex) when (ex is InvalidDataException || ex is LaException) { l.Add(new One { Name = name, Size = e.USize, Time = e.Time }); res.Errors.Add(Look.Show(name) + ": " + I18n.T(ex.Message)); }
                    prog?.Invoke(Math.Min(total, done += s.N), total, name);
                }, ct);
            }
            catch (LaException ex) { res.Errors.Add(Path.GetFileName(a.Path) + ": " + I18n.T(ex.Message)); }
            return l;
        }
        static uint? Hash(string f, DiffResult res, Prog prog, CancellationToken ct)
        {
            try { using (var s = new FileStream(Disk.L(f), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan)) { var b = new byte[1 << 20]; uint c = 0; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { ct.ThrowIfCancellationRequested(); c = Crc32.Update(c, b, 0, n); } prog?.Invoke(0, 0, Path.GetFileName(f)); return c; } }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { lock (res) res.Errors.Add(f + ": " + ex.Message); return null; }
        }
        static string Key(string n) { try { n = n.Normalize(NormalizationForm.FormC); } catch (ArgumentException) { } return n.TrimStart('/'); }
        /// <summary>모든 파일이 한 폴더 안에 있으면 그 폴더 이름 + "/", 아니면 null</summary>
        static string Root(List<One> l) { if (l.Count == 0) return null; int i = l[0].Name.IndexOf('/'); if (i <= 0) return null; string r = l[0].Name.Substring(0, i + 1); return l.All(x => x.Name.StartsWith(r, StringComparison.Ordinal)) ? r : null; }

        /// <summary>a 와 b (폴더면 Arc 대신 경로)를 견줌. 맨 위 폴더 하나의 차이는 저절로 맞춤 (프로젝트/a.txt 와 a.txt)</summary>
        public static DiffResult Run(Arc a, string folderA, Arc b, string folderB, Prog prog, CancellationToken ct)
        {
            var res = new DiffResult(); var x = Side(a, folderA, res, prog, ct); var y = Side(b, folderB, res, prog, ct); string rx = Root(x), ry = Root(y); int best = -1; string ux = null, uy = null;
            foreach (var p in new[] { (string)null, rx }.Distinct()) foreach (var q in new[] { (string)null, ry }.Distinct()) { var set = new HashSet<string>(x.Select(o => Key(o.Name.Substring(p?.Length ?? 0))), Zip.Names); int n = y.Count(o => set.Contains(Key(o.Name.Substring(q?.Length ?? 0)))); if (n > best) { best = n; ux = p; uy = q; } }
            res.NoteA = ux; res.NoteB = uy; Dictionary<string, One> Map(List<One> l, string cut) { var d = new Dictionary<string, One>(Zip.Names); foreach (var o in l) { string k = Key(o.Name.Substring(cut?.Length ?? 0)), u = k; for (int i = 2; d.ContainsKey(u); i++) u = k + " (" + i + ")"; d[u] = o; } return d; }
            var da = Map(x, ux); var db = Map(y, uy); var both = new List<(string n, One a, One b)>();
            foreach (var k in da) if (db.TryGetValue(k.Key, out var o)) both.Add((k.Key, k.Value, o)); else res.Rows.Add(new DiffRow { Name = k.Key, Kind = DiffKind.OnlyA, SizeA = k.Value.Size, TimeA = k.Value.Time });
            foreach (var k in db) if (!da.ContainsKey(k.Key)) res.Rows.Add(new DiffRow { Name = k.Key, Kind = DiffKind.OnlyB, SizeB = k.Value.Size, TimeB = k.Value.Time });
            var rows = new DiffRow[both.Count]; long total = Math.Max(1, both.Where(t => t.a.Size == t.b.Size && (t.a.Read != null || t.b.Read != null)).Select(t => t.a.Size).Total()), done = 0;
            System.Threading.Tasks.Parallel.For(0, both.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Zip.Threads), CancellationToken = ct }, i =>
            {
                var (n, p, q) = both[i]; var r = new DiffRow { Name = n, SizeA = p.Size, SizeB = q.Size, TimeA = p.Time, TimeB = q.Time }; if (p.Size != q.Size) r.Kind = DiffKind.Differ;
                else { uint? s = p.Sum ?? p.Read?.Invoke(), t = s == null ? null : q.Sum ?? q.Read?.Invoke(); r.Kind = s == null || t == null ? p.Size == 0 ? DiffKind.Same : DiffKind.Unsure : s == t ? DiffKind.Same : DiffKind.Differ; if (p.Read != null || q.Read != null) prog?.Invoke(Interlocked.Add(ref done, p.Size), total, n); }
                rows[i] = r;
            });
            res.Rows.AddRange(rows); res.Rows = res.Rows.OrderBy(r => r.Kind).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); return res;
        }
        public static string Word(DiffKind k) => I18n.T(k == DiffKind.Same ? "같음" : k == DiffKind.Differ ? "다름" : k == DiffKind.OnlyA ? "왼쪽에만" : k == DiffKind.OnlyB ? "오른쪽에만" : "내용은 모름");
        public static string Summary(DiffResult r) => r.Equal ? I18n.F("모두 같습니다. 파일 {0}개", r.Rows.Count.ToString("N0")) : I18n.F("다름 {0} · 왼쪽에만 {1} · 오른쪽에만 {2} · 같음 {3}", r.Count(DiffKind.Differ), r.Count(DiffKind.OnlyA), r.Count(DiffKind.OnlyB), r.Count(DiffKind.Same)) + (r.Count(DiffKind.Unsure) > 0 ? " · " + I18n.F("내용은 모름 {0}", r.Count(DiffKind.Unsure)) : "");
    }

    /// <summary>미리 재 보기: 고른 것에서 고르게 뽑은 조각(많아야 24 MB)을 형식 · 세기마다 정말로 압축해 보고 크기 · 시간을 어림함</summary>
    public static class Guess
    {
        public sealed class Row { public string Ext, Name, Why = ""; public long Size; public double Seconds; public Preset Kind = Preset.Own; }
        public sealed class Result { public long Files, Bytes, Sampled; public bool Whole; public List<Row> Rows = new List<Row>(); }
        const int Chunk = 256 << 10;

        /// <summary>모두 이어 붙였다고 보고 고른 간격으로 뽑아 src 에: 큰 파일은 여러 군데, 작은 파일은 통째로. 반환 = 뽑은 바이트</summary>
        internal static long Sample(IList<string> inputs, Excl excl, string src, int chunks, CancellationToken ct, out long files, out long bytes)
        {
            var all = Presets.List(inputs, excl, ct); files = all.Count; bytes = all.Select(i => i.Item2).Total(); if (bytes == 0) return 0; Directory.CreateDirectory(src);
            bool whole = bytes <= (long)Chunk * chunks; long step = whole ? Chunk : bytes / chunks, at = 0, next = 0, left = Chunk, took = 0; var buf = new byte[1 << 16]; int k = 0;
            foreach (var (full, size) in all)
            {
                ct.ThrowIfCancellationRequested(); long end = at + size; if (end <= next) { at = end; continue; }
                try
                {
                    using (var s = new FileStream(Disk.L(full), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        while (next < end)
                        {
                            long from = Math.Max(0, next - at), n = Math.Min(left, size - from); s.Position = from; string to = Path.Combine(src, (k / 500).ToString(), k++ + Path.GetExtension(full)); Directory.CreateDirectory(Path.GetDirectoryName(to));
                            using (var o = File.Create(to)) for (long g = n; g > 0;) { int r = s.Read(buf, 0, (int)Math.Min(buf.Length, g)); if (r <= 0) break; o.Write(buf, 0, r); g -= r; took += r; }
                            next += n; left -= n; if (left == 0) { left = Chunk; if (!whole) next += step - Chunk; }
                        }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { next = Math.Max(next, end); }
                at = end;
            }
            return took;
        }
        /// <summary>형식마다, 고른 세기로</summary>
        public static Result Run(IList<string> inputs, Plan plan, Excl excl, Action<double, string> say, CancellationToken ct) => Run(inputs, Tar.Formats().Where(x => x.ext != ".rar").Select(x => (x.ext, plan.Kind, plan.Level)).ToList(), excl, say, null, ct);
        /// <summary>한 형식을 세 가지 세기로</summary>
        public static Result Three(IList<string> inputs, string ext, Excl excl, Action<double, string> say, Action<Row, Result> got, CancellationToken ct) => Run(inputs, Presets.Three.Select(p => (ext, p, 5)).ToList(), excl, say, got, ct, 48);
        public static Result Run(IList<string> inputs, List<(string ext, Preset kind, int level)> what, Excl excl, Action<double, string> say, Action<Row, Result> got, CancellationToken ct, int chunks = 96)
        {
            var res = new Result(); string tmp = Path.Combine(Path.GetTempPath(), "packrat-guess-" + Guid.NewGuid().ToString("N").Substring(0, 8)), src = Path.Combine(tmp, "s");
            try
            {
                long took = res.Sampled = Sample(inputs, excl, src, chunks, ct, out res.Files, out res.Bytes); res.Whole = took >= res.Bytes; if (took == 0) return res; double times = res.Bytes / (double)took; int done = 0; var names = Tar.Formats(); var list = Presets.List(inputs, excl, ct);
                foreach (var (ext, kind, level) in what)
                {
                    ct.ThrowIfCancellationRequested(); string name = names.Where(x => x.ext == ext).Select(x => x.name).FirstOrDefault() ?? ext; say?.Invoke(done++ / (double)what.Count, kind == Preset.Own ? name : name + " · " + Presets.Name(kind)); string o = Path.Combine(tmp, "g" + ext); var plan = kind == Preset.Auto ? Presets.Auto(ext, list, ct) : Presets.Of(kind, ext, level); var sw = System.Diagnostics.Stopwatch.StartNew(); Archive.Create(o, new[] { src }, plan, null, null, ct);
                    double s = sw.Elapsed.TotalSeconds * times; if (ext == ".7z" || ext == ".tar.xz") { double seg = ext == ".7z" ? plan.Seg : plan.Level >= 9 ? 192 << 20 : plan.Level == 8 ? 96 << 20 : plan.Level == 7 ? 48 << 20 : 24 << 20, a = Math.Min(plan.Lzma, Math.Ceiling(took / seg)), b = Math.Min(plan.Lzma, Math.Ceiling(res.Bytes / seg)); s *= a / Math.Max(1, b * (b > 4 ? .8 : .95)); }   // 표본은 몇 조각뿐이라 한두 코어만 쓰지만, 실제로는 여러 코어가 나눠 함
                    var r = new Row { Ext = ext, Name = name, Kind = kind, Why = plan.Why, Size = (long)(new FileInfo(o).Length * times), Seconds = s }; res.Rows.Add(r); File.Delete(o); got?.Invoke(r, res);
                }
                return res;
            }
            finally { Disk.Wipe(tmp); }
        }
        public static string Span(double s) => s < 1 ? I18n.T("1초 안팎") : s < 90 ? I18n.F("약 {0}초", Math.Ceiling(s).ToString("0")) : s < 5400 ? I18n.F("약 {0}분", Math.Ceiling(s / 60).ToString("0")) : I18n.F("약 {0}시간", (s / 3600).ToString("0.0"));
    }
}
