// ZIP 이 아닌 형식 (7z · tar · gz · xz · bz2 · zst · rar …): Windows 에 들어 있는 libarchive 를 직접 (La). 부를 수 없는 PC 에서만 tar.exe 로
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public static class Tar
    {
        public static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
        static string _ver;
        /// <summary>"bsdtar 3.8.9 - libarchive 3.8.9 zlib/… liblzma/… bz2lib/… libzstd/…" (없으면 "")</summary>
        public static string Version { get { if (_ver == null) { if (La.Ok) return _ver = La.Version; try { _ver = File.Exists(Exe) && Kit.Run(Exe, "--version", out var o, 10000) == 0 ? o.Trim() : ""; } catch { _ver = ""; } } return _ver; } }
        public static bool Available => Version.Length > 0;
        public static bool Lzma => Version.Contains("liblzma");
        public static bool Bz2 => Version.Contains("bz2lib");
        public static bool Zstd => Version.Contains("libzstd");

        /// <summary>만들 수 있는 형식 (확장자, 이름)</summary>
        public static List<(string ext, string name)> Formats()
        {
            var r = new List<(string, string)> { (".zip", "ZIP") };
            if (!Available) { if (Rar.Available) r.Add((".rar", "RAR (WinRAR)")); return r; }
            if (Lzma) r.Add((".7z", "7z"));
            r.Add((".tar.gz", "tar.gz"));
            if (Zstd) r.Add((".tar.zst", "tar.zst"));
            if (Lzma) r.Add((".tar.xz", "tar.xz"));
            if (Bz2) r.Add((".tar.bz2", "tar.bz2"));
            r.Add((".tar", "tar"));
            if (Rar.Available) r.Add((".rar", "RAR (WinRAR)"));   // 만들기는 WinRAR 가 있을 때만
            return r;
        }

        static readonly string[] Exts = { ".7z", ".tar", ".tgz", ".tar.gz", ".tbz", ".tbz2", ".tar.bz2", ".txz", ".tar.xz", ".tzst", ".tar.zst", ".tar.lz4", ".rar", ".cab", ".iso", ".xar", ".cpio", ".lzh", ".lha", ".gz", ".bz2", ".xz", ".zst", ".001" };
        public static bool Handles(string path) => Exts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        public static string[] OpenExts => Exts;

        /// <summary>tar 실행. stderr 의 "x 이름" / "a 이름" 줄로 진행 상황을 알림</summary>
        static int Run(string args, Action<string> line, CancellationToken ct, out string err, string workDir = null)
        {
            var psi = new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.Default, StandardOutputEncoding = Encoding.Default, WorkingDirectory = workDir ?? Environment.CurrentDirectory };
            var sb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data == null) return; if (e.Data.StartsWith("x ") || e.Data.StartsWith("a ")) line?.Invoke(e.Data.Substring(2)); else lock (sb) sb.AppendLine(e.Data); };
                p.Start(); p.BeginErrorReadLine();
                var drain = System.Threading.Tasks.Task.Run(() => { try { p.StandardOutput.BaseStream.CopyTo(Stream.Null, 1 << 20); } catch { } });
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                while (!p.WaitForExit(200))
                    if (ct.IsCancellationRequested) { try { p.Kill(); } catch { } p.WaitForExit(3000); ct.ThrowIfCancellationRequested(); }
                p.WaitForExit();
                err = sb.ToString().Trim();
                return p.ExitCode;
            }
        }

        static string Q(string s) => Kit.Quote(s);
        static readonly string[] Singles = { ".gz", ".bz2", ".xz", ".zst", ".lz4", ".lzma" };
        /// <summary>이름 없는 한 파일 압축일 수 있는 확장자 (a.txt.gz). 안에 tar 가 들었으면 tar 로 봄</summary>
        static bool Single(string p) => Singles.Any(e => p.EndsWith(e, StringComparison.OrdinalIgnoreCase));

        /// <summary>libarchive 로 목록. 한 파일 압축이면 a.Kind = Gz1</summary>
        public static void Open(Arc a, CancellationToken ct = default)
        {
            var l = new List<ZEntry>(); a.Kind = ArcKind.Tar; a.Entries = l; string warn = null; void W(string m) { if (warn == null) warn = m; }
            bool? tar = Single(Parts.Plain(a.Path)) ? La.TarInside(a.Path) : true; if (tar == null) throw new InvalidDataException("지원하지 않는 형식이거나 손상된 압축 파일입니다"); bool one = tar == false;
            if (!one) try { La.Read(a.Path, a.Password, false, (e, _) => { if (e.Name.Length > 0) l.Add(e); }, ct, W); }
            catch (LaException ex) when (l.Count > 0) { warn = ex.Message; }   // 뒤쪽이 깨짐: 읽은 데까지 보여 줌
            if (one)
            {
                l.Add(new ZEntry { NoSize = true });
                string pl = Parts.Plain(a.Path); l[0].Name = Path.GetFileNameWithoutExtension(pl); l[0].CSize = Parts.Size(a.Path); l[0].Time = Parts.Time(a.Path).ToLocalTime(); if (pl.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) l[0].USize = Archive.GzSize(a.Path); a.Kind = ArcKind.Gz1; return;
            }
            if (warn != null) a.Broken = warn;
        }

        /// <summary>libarchive 로 풀기 · 검사: 항목이 나오는 차례대로 Sink 에</summary>
        public static OpResult Extract(Arc a, string dest, Func<ZEntry, bool> only, Conflict conflict, Prog prog, CancellationToken ct, bool test)
        {
            var sw = Stopwatch.StartNew(); var res = new OpResult { Output = dest }; var sink = new Sink(dest, conflict, res, test, a.Path); bool raw = a.Kind == ArcKind.Gz1; var sel = a.Entries.Where(e => !e.IsDir && (only == null || only(e))).ToList(); sink.Room(sel); int seen = 0; long limit = Look.Limit(a.OnDisk);
            long total = Math.Max(1, sel.Select(e => e.USize).Total()), done = 0; var outs = new Dictionary<string, string>(StringComparer.Ordinal); var left = a.Entries.GroupBy(e => e.Name).ToDictionary(g => g.Key, g => new Queue<ZEntry>(g));
            void Each(ZEntry e, Func<Stream, long> copy)
            {
                if (raw) { e.Name = a.Entries[0].Name; e.Time = a.Entries[0].Time; } if (e.Name.Length == 0) return; seen++; if (a.Kind == ArcKind.Zip && left.TryGetValue(e.Name, out var was) && was.Count > 0) { e.Time = was.Peek().Time; e.Attr = was.Peek().Attr; } if (only != null && !only(e)) return; if (e.IsDir) { sink.Dir(e); return; }
                uint k = e.Mode & 0xF000; if (e.Link != null) { sink.Link(e); return; } if (k != 0 && k != 0x8000) { lock (res) res.Notes.Add(e.Name + ": " + I18n.T("장치 파일이라 건너뜀")); sink.Skip(); return; }
                try { if (sink.File_(e, o => copy(new Meter(o, n => { done += n; if (!test && !a.BigOk && done > limit) throw Look.Over(done); prog?.Invoke(Math.Min(done, total), total, e.Name); }))) && e.Out != null) { outs[e.Name] = e.Out; if (left.TryGetValue(e.Name, out var q) && q.Count > 0) q.Dequeue().Out = e.Out; } }
                catch (Exception ex) when (ex is InvalidDataException || ex is LaException) { sink.Error(e.Name, ex.Message); }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && !Disk.Full(ex)) { sink.Error(e.Name, ex.Message); }
            }
            try { La.Read(a.Path, a.Password, raw, Each, ct, m => { if (!res.Errors.Contains(m)) res.Errors.Add(m); }); }
            catch (LaException ex) { if (!res.Errors.Any(x => x.Contains(ex.Message))) res.Errors.Add(ex.Message); if (seen < a.Entries.Count) res.Errors.Add(I18n.F("여기서부터는 읽지 못했습니다: 항목 {0}개 중 {1}개까지", a.Entries.Count, seen)); }
            catch (IOException ex) when (Disk.Full(ex)) { throw new IOException(I18n.F("디스크가 가득 차 멈췄습니다. 파일 {0}개까지 풀었습니다.", res.Files), ex); }
            sink.Finish(outs); res.Time = sw.Elapsed; return res;
        }
        /// <summary>쓰지 않고 항목마다 내용을 읽음 (비교)</summary>
        internal static void Each(Arc a, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            if (!La.Ok) throw new NotSupportedException("이 형식은 Windows 10 1803 이상에서만 비교할 수 있습니다."); string bad = null; La.Read(a.Path, a.Password, a.Kind == ArcKind.Gz1, each, ct, m => bad = bad ?? m); if (bad != null) throw new LaException(bad);
        }
        sealed class Meter : Stream
        {
            readonly Stream _s; readonly Action<int> _n; public Meter(Stream s, Action<int> n) { _s = s; _n = n; } public override void Write(byte[] b, int o, int c) { _s.Write(b, o, c); _n(c); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }

        static string Pass(string pw) => string.IsNullOrEmpty(pw) ? "" : " --passphrase " + Q(pw);

        /// <summary>목록 (tar -tv). 크기는 tar 가 알려 주는 원래 크기</summary>
        public static List<ZEntry> List(string path, string password, out string broken)
        {
            int bad = 0; broken = null;
            var psi = new ProcessStartInfo(Exe, "-tvf " + Q(path) + Pass(password)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.Default, StandardErrorEncoding = Encoding.Default };
            var list = new List<ZEntry>();
            string err;
            using (var p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                string l;
                // -rw-rw-r--  0 0      0     200000 Dec 09 05:31 in/f1.txt
                var rx = new Regex(@"^([\-dlhcbps][\-rwxsStT]{9})\S*\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(\S+)\s+(\d{1,2})\S*\s+([\d:]{4,5})\s+(.*)$");
                while ((l = p.StandardOutput.ReadLine()) != null)
                {
                    var m = rx.Match(l);
                    if (!m.Success) { if (l.Trim().Length > 0) bad++; continue; }
                    string name = m.Groups[6].Value; int arrow = name.IndexOf(" -> ", StringComparison.Ordinal); if (m.Groups[1].Value[0] == 'l' && arrow > 0) name = name.Substring(0, arrow);
                    var e = new ZEntry { Name = name.Replace('\\', '/'), IsDir = m.Groups[1].Value[0] == 'd', USize = long.Parse(m.Groups[2].Value), CSize = -1 };
                    if (e.IsDir && !e.Name.EndsWith("/")) e.Name += "/";
                    e.Time = ParseTime(m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value);
                    list.Add(e);
                }
                p.WaitForExit();
                err = errTask.Result.Trim();
                if (p.ExitCode != 0 && list.Count == 0) throw new InvalidDataException(Friendly(err));
                if (p.ExitCode != 0 || bad > 0) broken = Friendly(err);   // 읽지 못한 줄이 있으면 온전한 목록이 아님
            }
            return list;
        }
        static DateTime ParseTime(string mon, string day, string hm)
        {
            try
            {
                int mo = Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, mon) + 1;
                if (mo == 0) { var dg = new string(mon.Where(char.IsDigit).ToArray()); mo = dg.Length > 0 ? int.Parse(dg) : 1; }
                if (hm.Contains(":")) { var t = hm.Split(':'); var d = new DateTime(DateTime.Now.Year, mo, int.Parse(day), int.Parse(t[0]), int.Parse(t[1]), 0); return d > DateTime.Now.AddDays(1) ? d.AddYears(-1) : d; }
                return new DateTime(int.Parse(hm), mo, int.Parse(day));
            }
            catch { return default; }
        }

        internal const string NoCrypt = "암호가 걸린 7z · RAR 은 PackRat 이 풀 수 없습니다 (암호 ZIP 만 됨). 7-Zip 같은 프로그램으로 풀어 주세요";
        public static string Friendly(string err)
        {
            if (string.IsNullOrWhiteSpace(err)) return "압축 파일을 읽지 못했습니다";
            if (err.IndexOf("Crypto codec", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("encryption support unavailable", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("encrypted data is not", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("ncrypted file is unsupported", StringComparison.OrdinalIgnoreCase) >= 0) return NoCrypt;
            if (err.IndexOf("Unsupported ZIP compression", StringComparison.OrdinalIgnoreCase) >= 0) return "이 압축 방식은 PackRat 이 풀 수 없습니다 (Deflate64 등). 7-Zip 같은 프로그램으로 풀어 주세요";
            if (err.IndexOf("No space left", StringComparison.OrdinalIgnoreCase) >= 0) return "디스크에 남은 공간이 없습니다";
            if (err.IndexOf("passphrase", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("encrypt", StringComparison.OrdinalIgnoreCase) >= 0) return "암호가 필요하거나 틀렸습니다";
            if (err.IndexOf("Unrecognized archive format", StringComparison.OrdinalIgnoreCase) >= 0) return "지원하지 않는 형식이거나 손상된 압축 파일입니다";
            if (err.IndexOf("Truncated", StringComparison.OrdinalIgnoreCase) >= 0) return "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)";
            var l = err.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Last();
            return l.StartsWith("tar.exe: ") ? l.Substring(9) : l;
        }

        /// <summary>gzip 머리 · 꼬리를 붙여 여러 코어로. 나온 것은 조각 하나짜리 보통 gz</summary>
        static Line Gzip(Stream o, int level, int threads, CancellationToken ct, Action<int> done)
        {
            int effort = level <= 2 ? 0 : level >= 9 ? 2 : level >= 6 ? 1 : 0; var head = new byte[] { 0x1F, 0x8B, 8, 0, 0, 0, 0, 0, (byte)(level >= 9 ? 2 : 0), 11 }; o.Write(head, 0, 10); uint crc = 0; long size = 0;
            return new Line(o, Squeeze.Chunk, Squeeze.Win, threads, null, ct, (b, dict, n, last) => Squeeze.Pack(b, dict, n, last, effort), done) { Seen = (b, at, n) => { crc = Crc32.Update(crc, b, at, n); size += n; }, Tail = () => BitConverter.GetBytes(crc).Concat(BitConverter.GetBytes((uint)size)).ToArray() };
        }
        /// <summary>파일 하나를 읽어 to 에. 읽지 못하면 오류를 적고 false (작은 파일은 다 읽은 뒤에 넣으므로 반만 들어가지 않음)</summary>
        static bool Feed(Zip.Item it, Action<byte[], int> to, OpResult res, Action<int> step, CancellationToken ct)
        {
            FileStream f = null; var buf = new byte[1 << 20]; try
            {
                f = Zip.Open(it); long planned = it.Size, size = f.Length, read = 0; int n; if (size <= 16 << 20) { var all = new MemoryStream((int)size); while ((n = Zip.Get(f, buf, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); all.Write(buf, 0, n); } to(all.GetBuffer(), (int)all.Length); step((int)all.Length); Zip.Took(it, all.Length, planned, res); return true; }
                string cut = null; while (true) { ct.ThrowIfCancellationRequested(); try { n = Zip.Get(f, buf, buf.Length); } catch (IOException ex) { cut = ex.Message; break; } if (n == 0) break; to(buf, n); read += n; step(n); }
                if (cut != null) lock (res) { res.Files++; res.Errors.Add(Disk.S(it.Full) + ": " + cut + I18n.T(" — 압축 파일 안의 이 파일은 온전하지 않습니다")); } else Zip.Took(it, read, planned, res); return true;
            }
            catch (IOException ex) when (Zip.IsSource(ex)) { res.Errors.Add(Disk.S(it.Full) + ": " + ex.Message); res.Skipped++; return false; }
            finally { f?.Dispose(); }
        }

        /// <summary>만들기. ext = .7z · .tar.gz … / level 0(저장) ~ 9</summary>
        public static OpResult Create(string output, IList<string> inputs, string ext, Plan plan, string password, Prog prog, CancellationToken ct, int fileCount, long totalBytes, Excl excl = null)
        {
            int level = plan.Level; var sw = Stopwatch.StartNew();
            var res = new OpResult { Output = output };
            int th = plan.Cores;
            string fmt = ext == ".7z" ? "--format 7zip" : ext == ".zip" ? "--format zip" : "--format pax";
            string filt = ext.EndsWith(".gz") ? " --gzip" : ext.EndsWith(".xz") ? " --xz" : ext.EndsWith(".bz2") ? " --bzip2" : ext.EndsWith(".zst") ? " --zstd" : "";
            var opts = new List<string>();
            if (ext == ".7z") { opts.Add("7zip:compression=" + (level == 0 ? "store" : Lzma ? "lzma2" : "deflate")); if (level > 0) opts.Add("7zip:compression-level=" + level); }
            else if (ext == ".zip") { opts.Add("zip:compression=" + (level == 0 ? "store" : "deflate")); if (level > 0) opts.Add("zip:compression-level=" + level); if (!string.IsNullOrEmpty(password)) opts.Add("zip:encryption=aes256"); }
            else if (ext.EndsWith(".gz")) opts.Add("gzip:compression-level=" + Math.Max(1, level));
            else if (ext.EndsWith(".xz")) { opts.Add("xz:compression-level=" + Math.Max(0, level)); opts.Add("xz:threads=" + plan.Lzma); }
            else if (ext.EndsWith(".bz2")) opts.Add("bzip2:compression-level=" + Math.Max(1, level));
            else if (ext.EndsWith(".zst")) { opts.Add("zstd:compression-level=" + (plan.Zstd > 0 ? plan.Zstd : level <= 1 ? 1 : level >= 9 ? 19 : level * 2)); if (plan.Long) opts.Add("zstd:long=27"); opts.Add("zstd:threads=" + plan.Zs); }
            if (!string.IsNullOrEmpty(password)) throw new NotSupportedException("이 형식은 암호를 걸 수 없습니다. ZIP 을 쓰세요.");
            string part = Disk.Temp(Path.GetFullPath(output));
            if (La.Ok)
            {
                string f = ext.EndsWith(".gz") ? "gzip" : ext.EndsWith(".xz") ? "xz" : ext.EndsWith(".bz2") ? "bzip2" : ext.EndsWith(".zst") ? "zstd" : null; string full = Path.GetFullPath(output); res.Packed = new Dictionary<string, KeyValuePair<long, DateTime>>(StringComparer.OrdinalIgnoreCase);
                var items = Zip.Gather(inputs, output, res, ct, excl); if (ext != ".tar" && Labs.On("alike")) items = Labs.Alike(items, i => i.Dir, i => i.Name); long sum = Math.Max(1, items.Where(i => !i.Dir).Sum(i => i.Size)), at = 0; var by = new Dictionary<string, Zip.Item>(StringComparer.Ordinal); foreach (var i in items) by[i.Full] = i;
                try
                {
                    string now = ""; void Half(long k) { long v = Interlocked.Add(ref at, k); prog?.Invoke(Math.Min(v / 2, sum), sum, now); }   // 읽은 것과 압축한 것을 반씩
                    if (ext == ".7z" && level > 0)
                        Lzma2.Write(part, items.Select(i => new SevenItem { Name = i.Name, Full = i.Full, Dir = i.Dir, Time = i.Time, Size = i.Size, Attr = (uint)i.Attr & 0x27 | (i.Dir ? 0x10u : 0x20u) }).ToList(), level, plan.Lzma, plan.Seg, (x, to) => { var it = by[x.Full]; now = it.Name; return Feed(it, to, res, n => Half(n), ct); }, n => Half(n), ct);
                    else if (ext == ".7z") Lzma2.Write(part, items.Select(i => new SevenItem { Name = i.Name, Full = i.Full, Dir = i.Dir, Time = i.Time, Size = i.Size, Attr = (uint)i.Attr & 0x27 | (i.Dir ? 0x10u : 0x20u) }).ToList(), 0, 1, plan.Seg, (x, to) => { var it = by[x.Full]; now = it.Name; return Feed(it, to, res, n => Half(n * 2L), ct); }, null, ct);
                    else
                    {
                        Func<Stream, Line> own = null; if (f == "gzip") own = o => Gzip(o, level, th, ct, n => Half(n)); else if (f == "bzip2") own = o => new Line(o, 9 * 900000, 0, th, null, ct, (b, _, n, last) => n == 0 && !last ? new byte[0] : La.Encode(b, n, "bzip2", "bzip2:compression-level=" + Math.Max(1, level), ct), n => Half(n)); bool two = own != null;
                        La.Write(part, items, own != null ? null : f, own == null && opts.Count > 0 ? string.Join(",", opts) : null, res, (k, name) => { now = name; Half(two ? k : k * 2); }, ct, own);
                    }
                    if (File.Exists(full)) { var a = new Arc { Path = part }; Open(a); var t = Extract(a, null, null, Conflict.Skip, null, ct, true); if (a.Broken != null || t.Errors.Count > 0 || t.Files != res.Files) throw new IOException(I18n.F("만든 압축 파일을 다시 읽어 보니 문제가 있어, 있던 파일을 그대로 두었습니다: {0}", a.Broken ?? t.Errors.FirstOrDefault() ?? "")); }
                    Disk.Put(part, full, true);
                }
                catch { try { File.Delete(part); } catch (IOException) { } throw; } finally { Squeeze.Free(); }
                res.Time = sw.Elapsed; return res;
            }
            var sb = new StringBuilder("-cvf " + Q(part) + " " + fmt + filt);
            if (opts.Count > 0) sb.Append(" --options " + Q(string.Join(",", opts)));
            sb.Append(Pass(password));
            if (excl != null) foreach (var x in excl.Raw) sb.Append(" --exclude " + Q(x));
            foreach (var g in inputs.Select(Path.GetFullPath).GroupBy(p => Path.GetDirectoryName(p.TrimEnd('\\'))))
            {
                sb.Append(" -C " + Q(g.Key));
                foreach (var p in g) sb.Append(" " + Q(Path.GetFileName(p.TrimEnd('\\'))));
            }
            if (sb.Length > 30000) throw new InvalidOperationException("한 번에 고른 항목이 너무 많습니다. 상위 폴더를 골라 압축하세요.");
            long n = 0;
            try
            {
                int code = Run(sb.ToString(), name => { n++; prog?.Invoke(n, Math.Max(1, fileCount), name); }, ct, out var err);
                if (code != 0) { try { File.Delete(part); } catch { } throw new IOException(Friendly(err)); }
                if (err.Length > 0) res.Errors.AddRange(err.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
                Disk.Put(part, Path.GetFullPath(output), true);
            }
            catch { try { File.Delete(part); } catch { } throw; }
            res.Files = fileCount; res.Bytes = totalBytes; res.Time = sw.Elapsed;
            return res;
        }

        /// <summary>풀기 (dest 에 바로). names = 고른 항목만 (null = 전부)</summary>
        public static OpResult Extract(string path, string dest, IList<string> names, string password, long total, Prog prog, CancellationToken ct, bool test = false)
        {
            var sw = Stopwatch.StartNew();
            var res = new OpResult { Output = dest };
            if (!test) Directory.CreateDirectory(dest);
            var sb = new StringBuilder((test ? "-xvOf " : "-xvf ") + Q(path) + Pass(password));
            if (!test) sb.Append(" -C " + Q(dest));
            if (names != null) foreach (var x in names) sb.Append(" " + Q(x));
            long n = 0;
            int code = Run(sb.ToString(), name => { n++; prog?.Invoke(n, Math.Max(1, total), name); }, ct, out var err);
            res.Files = n; res.Time = sw.Elapsed;
            if (code != 0) res.Errors.Add(Friendly(err));
            return res;
        }

        /// <summary>이 이름들을 명령줄로 그대로 넘길 수 있는지 (ANSI 코드 페이지로 표현 가능)</summary>
        public static bool AnsiSafe(IEnumerable<string> names)
        {
            var enc = Encoding.GetEncoding(Encoding.Default.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            try { foreach (var s in names) enc.GetBytes(s); return true; } catch { return false; }
        }
    }
}
