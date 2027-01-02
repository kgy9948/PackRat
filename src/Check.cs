// 압축 파일 검사: 여러 개를 한꺼번에, 읽기만 함 (임시 파일도 만들지 않음). 결과는 파일마다 한마디 + 문제가 있는 항목 · 없는 조각 · 살펴본 것 · 확인 값 비교
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace ZipNow
{
    /// <summary>Fine = 내용까지 확인, Shape = 구조만 확인 (형식에 확인 값이 없음)</summary>
    public enum Health { Wait, Busy, Fine, Shape, Damaged, Cut, Password, Missing, NotArchive, Unreadable, Empty, Stopped }

    public sealed class CheckRow
    {
        public string Path, Kind = "", Why = "", Proof = ""; public Health State; public long Size, Files, Bytes; public double Seconds, Part; public int Entries;
        /// <summary>문제가 있는 항목: 이름 · 까닭 · 압축 파일 안의 자리(바이트, 모르면 -1)</summary>
        public readonly List<(string Name, string Why, long At)> Bad = new List<(string, string, long)>(); public int BadCount;
        public List<string> Files_ = new List<string>(), Missing = new List<string>(), Stash = new List<string>(); public bool MissingOpen;
        public List<Finding> Finds = new List<Finding>(); public List<CheckRow> Inner = new List<CheckRow>(); public List<SumHit> Sums = new List<SumHit>(); public string Used;   // Used = 맞은 암호
        public bool Done => State > Health.Busy; public string Name => System.IO.Path.GetFileName(Path);
        /// <summary>손상 · 잘림 · 조각 없음 · 확인 값 다름 (안의 압축 파일까지)</summary>
        public bool Broken => State == Health.Damaged || State == Health.Cut || State == Health.Missing || Sums.Any(s => s.Same == false) || Inner.Any(i => i.Broken);
        public int Alarm => Finds.Count == 0 ? 0 : Finds.Max(f => f.Level);
    }

    public sealed class CheckOptions
    {
        public bool Nested, Gentle, Sums = true; public int Threads; public List<string> Passwords = new List<string>(); public readonly ManualResetEventSlim Go = new ManualResetEventSlim(true);
        /// <summary>잠깐 멈춤 · 계속. 멈춘 동안은 걸린 시간에 넣지 않음</summary>
        public void Pause(bool on) { if (on) Go.Reset(); else Go.Set(); }
    }

    /// <summary>모두 얼마나 했는지</summary>
    public sealed class CheckState
    {
        readonly System.Diagnostics.Stopwatch _w = System.Diagnostics.Stopwatch.StartNew(); double _off; public long Total; public List<CheckRow> Rows = new List<CheckRow>();
        internal void Held(double s) { lock (_w) _off += s; }
        public double Seconds { get { lock (_w) return Math.Max(.001, _w.Elapsed.TotalSeconds - _off); } } public double Done => Rows.ToArray().Sum(r => r.Done ? r.Size : r.Size * r.Part); public double Part => Total <= 0 ? 0 : Math.Min(1, Done / Total);
        public double Speed => Done / Seconds; public double Left => Speed < 1 ? -1 : Math.Max(0, (Total - Done) / Speed); internal void Stop() => _w.Stop();
    }

    public static class Check
    {
        const string Cut = "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)";

        /// <summary>고른 파일 · 폴더에서 검사할 것 모으기. 폴더 안은 이름이 압축 파일인 것만, 나뉜 파일은 한 벌을 한 줄로</summary>
        public static List<CheckRow> Collect(IEnumerable<string> inputs, CancellationToken ct)
        {
            var l = new List<CheckRow>(); var have = new HashSet<string>(Zip.Names);
            void Add(string f) { PartSet s; try { s = Parts.Of(f, true); } catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is NotSupportedException || ex is UnauthorizedAccessException) { s = new PartSet { First = f, Files = { f } }; } if (!have.Add(s.First)) return; var r = new CheckRow { Path = s.First, Files_ = s.Files, Missing = s.Missing, MissingOpen = s.Open }; foreach (var x in s.Files) try { r.Size += new FileInfo(Disk.L(x)).Length; } catch (IOException) { } l.Add(r); }
            foreach (var i in inputs)
            {
                ct.ThrowIfCancellationRequested(); string p; try { p = Path.GetFullPath(i); } catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { continue; } if (!Directory.Exists(p)) { Add(p); continue; }
                var st = new Stack<string>(); st.Push(p); while (st.Count > 0)
                {
                    ct.ThrowIfCancellationRequested(); FileSystemInfo[] kids; try { kids = new DirectoryInfo(Disk.L(st.Pop())).GetFileSystemInfos(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                    foreach (var f in kids.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)) { string full = Disk.S(f.FullName); if (f is DirectoryInfo) { if ((f.Attributes & FileAttributes.ReparsePoint) == 0 || !Disk.IsLink(full)) st.Push(full); } else if (Looks(f.Name)) Add(full); }
                }
            }
            return l;
        }
        static readonly System.Text.RegularExpressions.Regex Piece = new System.Text.RegularExpressions.Regex(@"\.(part\d+\.rar|r\d\d|z\d\d+)$|\.(zip|7z|rar|tar|tgz|gz|xz|bz2|zst|iso|cab)\.\d{3,4}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// <summary>이름으로 보아 압축 파일인지 (나뉜 조각도)</summary>
        public static bool Looks(string name) => Piece.IsMatch(name) || Labs.ArchiveName(name) && !name.EndsWith(".001") || name.EndsWith(".zipx", StringComparison.OrdinalIgnoreCase);

        /// <summary>검사. 작은 것 · 한 코어만 쓰는 형식은 나란히, 큰 ZIP 은 모든 코어로 하나씩</summary>
        public static CheckState Run(CheckState st, CheckOptions o, Action<CheckRow> changed, CancellationToken ct)
        {
            int all = Math.Max(1, o.Threads > 0 ? o.Threads : o.Gentle ? Math.Max(1, Zip.Threads / 4) : Zip.Threads); st.Total = st.Rows.Sum(r => r.Size); int free = all, live = 0; var gate = new object(); var jobs = new List<Task>(); var todo = st.Rows.Where(r => !r.Done).ToList();
            try
            {
                foreach (var r in todo)
                {
                    int need = Math.Min(all, Zip.IsZip(r.Path) ? (int)Math.Max(1, Math.Min(64, r.Size >> 23)) : Lzma2.Worth(r.Path, r.Size) ? Math.Min(all, 8) : 1); lock (gate) { while (free < need || live >= 6) { ct.ThrowIfCancellationRequested(); Monitor.Wait(gate, 100); } free -= need; live++; }
                    jobs.Add(Task.Factory.StartNew(() => { try { Zip.Here = need; if (o.Gentle) Gentle(); One(r, o, st, changed, ct); } finally { Zip.Here = 0; lock (gate) { free += need; live--; Monitor.PulseAll(gate); } } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                }
                Task.WaitAll(jobs.ToArray());
            }
            catch (OperationCanceledException) { try { Task.WaitAll(jobs.ToArray()); } catch (AggregateException) { } }
            catch (AggregateException ae) when (ae.Flatten().InnerExceptions.All(e => e is OperationCanceledException)) { }
            foreach (var r in st.Rows) if (!r.Done) { r.State = Health.Stopped; r.Why = "검사하지 않았습니다 (멈춤)"; changed?.Invoke(r); } st.Stop(); return st;
        }
        static void Gentle()
        {
#if LINUX
            Nix.LowerThread();
#else
            Thread.CurrentThread.Priority = ThreadPriority.Lowest;
#endif
        }

        static void One(CheckRow r, CheckOptions o, CheckState st, Action<CheckRow> changed, CancellationToken ct)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); double off = 0; r.State = Health.Busy; r.Bad.Clear(); r.BadCount = 0; r.Inner.Clear(); r.Sums.Clear(); r.Part = 0; changed?.Invoke(r); long last = 0;
            Prog p = (d, t, c) => { if (!o.Go.IsSet) { var w = System.Diagnostics.Stopwatch.StartNew(); o.Go.Wait(ct); st?.Held(w.Elapsed.TotalSeconds); lock (sw) off += w.Elapsed.TotalSeconds; } double v = Math.Min(1, d / (double)Math.Max(1, t)); if (v > r.Part || v < r.Part - .5) r.Part = v; long now = Environment.TickCount; if (Math.Abs(now - last) < 120) return; last = now; changed?.Invoke(r); };
            var state = Health.Unreadable; try { state = Look_(r, o, p, ct); if (r.Files_.Count > 0 && o.Sums) Sum(r, p, ct); }
            catch (OperationCanceledException) { state = Health.Stopped; r.Why = "검사하지 않았습니다 (멈춤)"; r.Seconds = sw.Elapsed.TotalSeconds; r.State = state; changed?.Invoke(r); throw; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { r.Why = ex.Message; } catch (OutOfMemoryException) { r.Why = "메모리가 모자라 검사하지 못했습니다"; }
            r.Seconds = Math.Max(0, sw.Elapsed.TotalSeconds - off); r.Part = 1; r.State = state; changed?.Invoke(r);
        }

        static Health Look_(CheckRow r, CheckOptions o, Prog p, CancellationToken ct)
        {
            string path = r.Path; if (r.Missing.Count > 0) { r.Why = "조각이 빠졌습니다"; r.Kind = "–"; return Health.Missing; } if (!Parts.Exists(path)) { r.Why = "찾을 수 없음"; return Health.Unreadable; }
            byte[] h; using (var f = Parts.Open(path)) { if (f.Length == 0) { r.Why = "빈 파일입니다 (0바이트). 다운로드가 시작하자마자 끊긴 것일 수 있습니다"; return Health.NotArchive; } h = new byte[(int)Math.Min(f.Length, 1 << 16)]; int at = 0, k; while (at < h.Length && (k = f.Read(h, at, h.Length - at)) > 0) at += k; }
            r.Kind = Sniff(h, path); if (r.Kind == "" && h.All(b => b == 0)) { r.Why = Strange(h); return Health.NotArchive; } long want = Parts.SevenSize(path), have = Parts.Size(path);
            if (want > have) { r.Why = I18n.F("전체 {0} 가운데 {1} 까지만 있습니다 (다운로드가 덜 끝남)", Kit.Size(want), Kit.Size(have)); Near(r); return Health.Cut; }
            Arc a; string pw = null;
            bool once = (r.Kind == "tar" || r.Kind.StartsWith("tar.")) && !Zip.IsZip(path) && La.Ok; OpResult t = null;   // tar 계열은 목록을 보려면 끝까지 풀어야 하므로, 한 번에 목록도 검사도
            try { if (once) { a = new Arc { Path = path, Kind = ArcKind.Tar, Entries = new List<ZEntry>() }; t = Once(a, have, p, ct); if (a.Entries.Count == 0) { once = false; t = null; a = Archive.Open(path, null, ct); } } else a = Archive.Open(path, null, ct); }
            catch (Exception ex) when (Locked(ex.GetBaseException().Message) && o.Passwords.Count > 0 && Any(path, o.Passwords, ct) is Arc b) { a = b; pw = b.Password; }
            catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is OutOfMemoryException))
            {
                string m = ex.GetBaseException().Message; if (ex is UnauthorizedAccessException || ex is IOException && !(ex.GetType().Name == "LaException") && !Known(m)) { r.Why = m; return Health.Unreadable; } Near(r); if (Locked(m)) { r.Why = m; return Health.Password; } if (r.Kind == "") { r.Why = Strange(h); return Health.NotArchive; } r.Why = m == Cut ? m : "앞부분(머리)이나 목록이 깨져 열 수 없습니다"; return m == Cut || want == 0 && m.Contains("잘렸") ? Health.Cut : Health.Damaged;
            }
            r.Finds = Look.Scan(a, ct); r.Entries = a.Entries.Count; if (r.Kind == "") r.Kind = a.Kind == ArcKind.Zip ? "ZIP" : Path.GetExtension(Parts.Plain(path)).TrimStart('.').ToUpperInvariant();
            if (a.Encrypted && pw == null) { foreach (var x in o.Passwords) if (a.Kind == ArcKind.Zip && a.Native ? Zip.TryPassword(a.Path, a.Entries, x) : Try(path, x, ct)) { pw = x; break; } if (pw == null) { r.Why = o.Passwords.Count > 0 ? "넣은 암호가 맞지 않습니다" : "암호가 있어야 내용을 확인할 수 있습니다"; r.Files = 0; return Health.Password; } a.Password = pw; }
            r.Used = pw; if (a.FileCount == 0 && a.Broken == null) { r.Why = a.Entries.Count == 0 ? "빈 압축 파일입니다" : "폴더만 들어 있습니다"; return Health.Empty; }
            if (t == null && pw == null && a.Broken == null && a.Kind == ArcKind.Tar && Lzma2.Worth(path, r.Size)) t = Lzma2.Test(a, p, ct, Zip.Threads); if (t == null) t = Archive.Extract(a, null, null, Conflict.Skip, p, ct, true); r.Files = t.Files; r.Bytes = t.Bytes;
            var at_ = new Dictionary<string, long>(); if (a.Kind == ArcKind.Zip) foreach (var e in a.Entries) at_[e.Name] = e.Offset; r.BadCount = t.Bad.Count; foreach (var b in t.Bad.Take(5000)) r.Bad.Add((b.Key, b.Value, at_.TryGetValue(b.Key, out long x) ? x : -1));
            var rest = t.Errors.Where(e => !t.Bad.Any(b => e.EndsWith(": " + I18n.T(b.Value)))).Take(8).ToList(); if (a.Broken != null && !rest.Contains(a.Broken)) rest.Insert(0, a.Broken); r.Proof = t.Notes.Contains("no crc") ? "만들 때 확인 값을 넣지 않은 파일이라 구조만 확인했습니다. 글자 하나가 바뀐 것까지는 알 수 없습니다" : Proof(r.Kind, h, a);
            if (t.Errors.Count == 0) { if (o.Nested) Inside(r, a, o, p, ct); return r.Proof == "" ? Health.Fine : Health.Shape; } Near(r);
            bool cut = a.Broken == Cut || rest.Any(x => x == Cut || x == I18n.T(Cut)) || t.Bad.Count > 0 && t.Bad.All(b => b.Value == Cut); if (t.Bad.Count > 0 && t.Bad.All(b => Locked(b.Value))) { r.Why = "암호가 있어야 하거나 지원하지 않는 암호입니다"; return Health.Password; }
            if (t.Bad.Count > 0 && t.Bad.All(b => b.Value.Contains("이 압축 방식"))) { r.Why = t.Bad[0].Value; r.Proof = "이 압축 방식은 PackRat 이 읽지 못해 확인하지 못했습니다"; return Health.Unreadable; }
            if (r.Kind == "7z" && Lzma2.Shaky(path) is string odd) { r.Why = I18n.F("{0} 방식이 든 7z 는 {1} 이(가) 잘못 읽을 때가 있어, 손상됐는지 알 수 없습니다", odd, La.Version.Split(' ')[0]); r.Proof = "7-Zip 으로 검사해 보세요"; r.Bad.Clear(); r.BadCount = 0; return Health.Unreadable; }
            r.Why = rest.Count > 0 ? string.Join(" · ", rest.Distinct().Take(3).Select(I18n.T)) : I18n.F("{0}개 항목의 내용이 처음과 다릅니다", r.BadCount); if (r.Bad.Count > 0 && rest.Count > 0) r.Why += " · " + I18n.F("문제 있는 항목 {0}개", r.BadCount); return cut ? Health.Cut : Health.Damaged;
        }
        /// <summary>처음부터 끝까지 한 번 읽으며 목록과 내용을 함께 봄</summary>
        static OpResult Once(Arc a, long size, Prog p, CancellationToken ct)
        {
            var res = new OpResult(); try
            {
                Tar.Each(a, (e, copy) => { if (e.Name.Length == 0) return; a.Entries.Add(e); if (e.IsDir) return; if (e.Link != null) { res.Files++; return; } try { long n = copy(new Count(() => p(La.At, size, e.Name))); res.Files++; res.Bytes += n; if (e.NoSize) e.USize = n; } catch (Exception ex) when (ex is InvalidDataException || ex is LaException) { res.Errors.Add(Look.Show(e.Name) + ": " + I18n.T(ex.Message)); res.Bad.Add(new KeyValuePair<string, string>(e.Name, ex.Message)); } }, ct);
            }
            catch (Exception ex) when (ex is LaException || ex is InvalidDataException || ex is EndOfStreamException) { res.Errors.Add(ex is EndOfStreamException ? Cut : ex.Message); } return res;
        }
        sealed class Count : Stream
        {
            readonly Action _f; public Count(Action f) { _f = f; } public override void Write(byte[] b, int o, int c) => _f(); public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }
        static bool Locked(string m) => m == Zip.Wrong || m.Contains("암호") || m == I18n.T(Zip.Wrong);
        static bool Known(string m) => m.Contains("손상") || m.Contains("잘렸") || m.Contains("지원하지 않는") || m.Contains("읽지 못") || m == I18n.T(Cut);
        static Arc Any(string path, List<string> pw, CancellationToken ct) { foreach (var x in pw) try { var a = Archive.Open(path, x, ct); a.Password = x; return a; } catch (Exception ex) when (!(ex is OperationCanceledException)) { } return null; }
        static bool Try(string path, string pw, CancellationToken ct) { try { var a = Archive.Open(path, pw, ct); var e = a.Entries.Where(x => !x.IsDir && x.Encrypted).OrderBy(x => x.USize).FirstOrDefault(); return e == null || Archive.Extract(a, null, new[] { e.Name }, Conflict.Skip, null, ct, true).Errors.Count == 0; } catch (Exception ex) when (!(ex is OperationCanceledException)) { return false; } }

        // ── 안에 든 압축 파일 ──
        /// <summary>안의 압축 파일을 메모리에 꺼내 검사 (디스크에 쓰지 않음). 3단계까지, 메모리의 1/4 까지</summary>
        static void Inside(CheckRow r, Arc a, CheckOptions o, Prog p, CancellationToken ct, int depth = 0)
        {
            var want = a.Entries.Where(e => !e.IsDir && e.Link == null && Looks(e.Name)).ToList(); if (want.Count == 0 || depth > 2) return; long most = Math.Min(1L << 30, Math.Max(64L << 20, Machine.FreeMemory / 4)); var names = new HashSet<string>(want.Select(e => e.Name));
            void Take(ZEntry e, Func<Stream, long> copy)
            {
                if (!names.Contains(e.Name) || e.IsDir || e.Link != null) return; var i = new CheckRow { Path = e.Name, Size = e.USize }; r.Inner.Add(i); if (e.USize > most) { i.State = Health.Unreadable; i.Why = "너무 커서 꺼내지 않고는 검사할 수 없습니다"; return; }
                var ms = new MemoryStream((int)Math.Min(e.USize, 64 << 20)); try { copy(ms); } catch (Exception ex) when (ex is InvalidDataException || ex is LaException || ex is IOException) { i.State = Health.Damaged; i.Why = ex.Message; return; } p(1, 1, e.Name);
                string f = Memory(ms, e.Name); try { i.State = Look_(i, new CheckOptions { Passwords = o.Passwords }, p, ct); i.Size = ms.Length; if (i.State == Health.Fine || i.State == Health.Shape) { var inner = Archive.Open(f, i.Used, ct); Inside(i, inner, o, p, ct, depth + 1); } } catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is LaException || ex is NotSupportedException) { i.State = Health.Damaged; i.Why = ex.Message; } finally { i.Path = e.Name; Forget(f); }
                string Memory(MemoryStream m, string n) { var q = Hold(m, n); i.Path = q; i.Files_.Clear(); return q; }
            }
            try { if (a.Kind == ArcKind.Zip && a.Native) Zip.Each(a, want, Take, ct); else Tar.Each(a, Take, ct); } catch (Exception ex) when (ex is LaException || ex is IOException || ex is InvalidDataException) { }
        }
#if LINUX   // 메모리에만 있는 폴더 (/dev/shm)
        static string Hold(MemoryStream m, string n) { string d = Path.Combine(Directory.Exists("/dev/shm") ? "/dev/shm" : Kit.RuntimeDir, "packrat-" + Guid.NewGuid().ToString("N").Substring(0, 10)); Kit.Private(d); string f = Path.Combine(d, n.Substring(n.LastIndexOf('/') + 1)); using (var s = File.Create(f)) m.WriteTo(s); return f; }
        static void Forget(string f) => Disk.Wipe(Path.GetDirectoryName(f));
#else
        static string Hold(MemoryStream m, string n) => Parts.Hold(m.GetBuffer(), (int)m.Length, n); static void Forget(string f) => Parts.Drop(f);
#endif

        // ── 형식 · 무엇을 증명하는지 ──
        static bool At(byte[] h, int at, params byte[] s) { if (h.Length < at + s.Length) return false; for (int i = 0; i < s.Length; i++) if (h[at + i] != s[i]) return false; return true; }
        static bool At(byte[] h, int at, string s) => At(h, at, Encoding.ASCII.GetBytes(s));
        static string Sniff(byte[] h, string path)
        {
            string n = Parts.Plain(path).ToLowerInvariant(); string T(string one, string tar) => n.EndsWith(tar) || n.Contains(".tar.") || n.EndsWith(".tgz") || n.EndsWith(".txz") || n.EndsWith(".tbz2") || n.EndsWith(".tbz") || n.EndsWith(".tzst") ? "tar." + one : one;
            if (At(h, 0, "PK") && h.Length > 4 && (h[2] == 3 || h[2] == 5 || h[2] == 7)) return "ZIP"; if (At(h, 0, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C)) return "7z"; if (At(h, 0, "Rar!")) return h.Length > 6 && h[6] == 1 ? "RAR5" : "RAR"; if (At(h, 0, 0x1F, 0x8B)) return T("gz", ".tar.gz"); if (At(h, 0, "BZh")) return T("bz2", ".tar.bz2"); if (At(h, 0, 0xFD, 0x37, 0x7A, 0x58, 0x5A)) return T("xz", ".tar.xz"); if (At(h, 0, 0x28, 0xB5, 0x2F, 0xFD)) return T("zst", ".tar.zst"); if (At(h, 0, 4, 0x22, 0x4D, 0x18)) return T("lz4", ".tar.lz4"); if (At(h, 0, "LZIP")) return T("lz", ".tar.lz");
            if (At(h, 257, "ustar")) return "tar"; if (At(h, 0, "MSCF")) return "CAB"; if (At(h, 32769, "CD001")) return "ISO"; if (At(h, 2, "-lh") || At(h, 2, "-lz")) return "LZH"; if (At(h, 0, "07070") || At(h, 0, 0xC7, 0x71)) return "cpio"; if (At(h, 0, "xar!")) return "XAR"; if (At(h, 0, "!<arch>")) return "ar"; if (At(h, 0, 0x60, 0xEA)) return "ARJ"; return "";
        }
        /// <summary>압축 파일이 아닐 때, 그럼 무엇인지</summary>
        static string Strange(byte[] h)
        {
            string s = Encoding.ASCII.GetString(h, 0, Math.Min(h.Length, 512)).TrimStart('\u00EF', '?', ' ', '\r', '\n', '\t').ToLowerInvariant(); if (s.StartsWith("<!doctype") || s.StartsWith("<html")) return "웹 페이지가 압축 파일 이름으로 저장된 것입니다. 로그인이 풀렸거나 주소가 만료됐을 때 이렇게 됩니다"; if (h.All(b => b == 0)) return "내용이 모두 0 입니다. 자리만 잡아 두고 받지 못한 파일입니다";
            if (At(h, 0, "MZ")) return "Windows 프로그램(.exe)입니다"; if (At(h, 0, "%PDF")) return "PDF 문서입니다"; if (At(h, 0, 0xFF, 0xD8, 0xFF) || At(h, 0, 0x89, 0x50, 0x4E, 0x47)) return "그림 파일입니다"; if (At(h, 0, "{") || At(h, 0, "[")) return "압축 파일이 아니라 글(JSON)입니다. 서버의 오류 답일 수 있습니다"; return "압축 파일이 아니거나 앞부분이 완전히 깨졌습니다";
        }
        /// <summary>이 형식의 검사로 무엇을 말할 수 없는지 ("" = 내용까지 확인됨)</summary>
        static string Proof(string kind, byte[] h, Arc a)
        {
            const string No = "이 형식에는 내용의 확인 값이 없어 구조만 확인했습니다. 글자 하나가 바뀐 것까지는 알 수 없습니다"; const string Off = "만들 때 확인 값을 넣지 않은 파일이라 구조만 확인했습니다. 글자 하나가 바뀐 것까지는 알 수 없습니다";
            string k = kind.StartsWith("tar.") ? kind.Substring(4) : kind; if (k == "tar" || k == "ISO" || k == "cpio" || k == "ar" || k == "") return No; if (k == "zst") return h.Length > 4 && (h[4] & 4) != 0 ? "" : Off; if (k == "xz") return h.Length > 7 && (h[7] & 15) != 0 ? "" : Off; if (k == "lz4") return h.Length > 4 && (h[4] & 0x14) != 0 ? "" : Off; return "";
        }

        // ── 확인 값 · 조각 ──
        static void Sum(CheckRow r, Prog p, CancellationToken ct) { foreach (var f in r.Files_) { var w = Sums.For(f); if (w.Count > 0) r.Sums.AddRange(Sums.Compare(f, w, p, ct)); } }
        /// <summary>고칠 수 있는지: 옆에 PackRat 이 나눠 둔 조각(.stash)이 있으면 그것으로 되살림</summary>
        static void Near(CheckRow r)
        {
            try { string dir = Path.GetDirectoryName(r.Path), n = Path.GetFileName(r.Path); if (dir == null || !Directory.Exists(dir)) return; foreach (var d in new[] { dir, Path.Combine(dir, n + " " + I18n.T("조각")) }) if (Directory.Exists(d)) r.Stash.AddRange(Directory.EnumerateFiles(d, "*" + ZipNow.Stash.Ext).Where(f => Path.GetFileName(f).StartsWith(n + ".", Zip.Cmp)).Take(40)); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { }
        }
        /// <summary>온전한 것만 꺼내기: 새 폴더에 풀면서 문제 있는 항목은 남기지 않음</summary>
        public static OpResult Rescue(CheckRow r, string dest, Prog p, CancellationToken ct) { var a = Archive.Open(r.Path, r.Used, ct); var x = Archive.Extract(a, dest, null, Conflict.Rename, p, ct); foreach (var f in x.Hurt) try { File.Delete(Disk.L(f)); } catch (IOException) { } return x; }
        public static string RescueDir(CheckRow r) => Zip.Unique(Path.Combine(Path.GetDirectoryName(r.Path), Archive.BaseName(r.Path) + " " + I18n.T("(구한 파일)")));
        /// <summary>고른 것을 폴더로 옮김 (나뉜 조각은 한 벌 모두). 반환 = 못 옮긴 것과 까닭</summary>
        public static List<string> Move(IEnumerable<CheckRow> rows, string dir)
        {
            var bad = new List<string>(); Directory.CreateDirectory(dir); foreach (var r in rows) { bool all = true; var made = new List<string>(); foreach (var f in r.Files_.Where(File.Exists)) try { string to = Zip.Unique(Path.Combine(dir, Path.GetFileName(f))); File.Move(f, to); made.Add(to); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { bad.Add(f + ": " + ex.Message); all = false; } if (all && made.Count > 0) { r.Files_ = made; r.Path = made[r.Files_.Count > 1 && Path.GetExtension(r.Path).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? made.Count - 1 : 0]; } } return bad;
        }

        // ── 말 ──
        public static string Word(Health s) => I18n.T(new[] { "기다림", "검사 중", "이상 없음", "구조 이상 없음", "손상됨", "잘림", "암호 필요", "조각 없음", "압축 파일 아님", "읽지 못함", "비어 있음", "멈춤" }[(int)s]);
        /// <summary>한 줄 결과 (목록에 보이는 글)</summary>
        public static string Line(CheckRow r)
        {
            var l = new List<string>(); if (r.State == Health.Fine || r.State == Health.Shape) l.Add(I18n.F("파일 {0}개", r.Files.ToString("N0"))); if (r.Why.Length > 0) l.Add(I18n.T(r.Why)); if (r.State == Health.Missing) l.Add(string.Join(", ", r.Missing.Take(4)) + (r.Missing.Count > 4 ? " " + I18n.F("… {0}개 더", r.Missing.Count - 4) : "")); else if (r.State == Health.Damaged && r.Bad.Count > 0) l.Add(Look.Show(r.Bad[0].Name, 60) + (r.BadCount > 1 ? " " + I18n.F("… {0}개 더", r.BadCount - 1) : ""));
            if (r.Sums.Any(s => s.Same == false)) l.Add(I18n.T("확인 값이 다름")); else if (r.Sums.Any(s => s.Same == true)) l.Add(I18n.T("확인 값 같음")); int inner = r.Inner.Count(i => i.Broken); if (inner > 0) l.Add(I18n.F("안의 압축 파일 {0}개에 문제", inner)); else if (r.Inner.Count > 0) l.Add(I18n.F("안의 압축 파일 {0}개도 확인", r.Inner.Count)); if (r.Alarm >= 2) l.Add("⚠ " + I18n.T("조심할 것")); return string.Join(" · ", l);
        }
        /// <summary>무슨 뜻이고 무엇을 하면 되는지</summary>
        public static string Advice(CheckRow r)
        {
            string s; switch (r.State)
            {
                case Health.Fine: s = r.Sums.Any(x => x.Same == false) ? "압축 파일 자체는 온전하지만, 옆에 적힌 확인 값과 다릅니다. 올린 사람이 준 것과 다른 파일이거나 옛 판일 수 있으니 다시 받아 보세요." : r.Inner.Any(i => i.Broken) ? "겉의 압축 파일은 온전하지만 안에 든 압축 파일에 문제가 있습니다. 넣기 전부터 깨져 있던 것이라, 그 파일을 준 곳에서 다시 받아야 합니다." : "모든 파일의 내용이 압축할 때와 똑같습니다. 그대로 쓰면 됩니다."; break;
                case Health.Shape: s = r.Proof.StartsWith("만들 때") ? "열리고 끝까지 읽힙니다. 다만 이 파일에는 내용의 확인 값이 없어, 내용이 그대로인지까지는 증명하지 못합니다. 올린 곳에 SHA-256 이 적혀 있으면 견줘 보세요." : "열리고 끝까지 읽힙니다. 다만 이 형식에는 내용의 확인 값이 없어, 내용이 그대로인지까지는 증명하지 못합니다. 올린 곳에 SHA-256 이 적혀 있으면 견줘 보세요."; break;
                case Health.Damaged: s = r.Stash.Count > 0 ? "내용이 바뀌었습니다. 옆에 나눠 둔 조각(.stash)이 있으니 그것으로 원본을 되살릴 수 있습니다." : "내용이 바뀌었습니다. 다시 받는 것이 가장 확실합니다. 다시 받을 수 없으면 '온전한 것만 꺼내기' 로 멀쩡한 파일을 구하세요."; break;
                case Health.Cut: s = r.Stash.Count > 0 ? "뒷부분이 없습니다. 옆에 나눠 둔 조각(.stash)으로 원본을 되살릴 수 있습니다." : "뒷부분이 없습니다. 다운로드나 복사가 중간에 끊긴 것이니 다시 받으세요. '온전한 것만 꺼내기' 로 앞부분의 파일은 구할 수 있습니다."; break;
                case Health.Password: s = r.Why.Contains("PackRat 이 풀 수 없") ? r.Why : "암호를 넣으면 내용까지 확인합니다. 암호를 모르면 손상됐는지 알 수 없습니다."; break;
                case Health.Missing: s = r.MissingOpen ? "이어지는 조각이 더 있어야 합니다. 아래 이름부터 차례로 모두 받아 같은 폴더에 두고 다시 검사하세요." : "아래 이름의 조각이 없습니다. 받아서 같은 폴더에 두고 다시 검사하세요."; break;
                case Health.NotArchive: s = "이름만 압축 파일입니다. 내려받은 곳에서 다시 받아 보세요."; break;
                case Health.Empty: s = "손상된 것은 아니지만 안에 파일이 없습니다."; break;
                case Health.Unreadable: s = r.Proof == "7-Zip 으로 검사해 보세요" ? "온전한데도 읽지 못한 것일 수 있습니다. 7-Zip 같은 프로그램으로 검사해 보세요." : "파일을 읽지 못했습니다. 다른 프로그램이 쓰고 있거나, 권한이 없거나, 드라이브에 문제가 있을 수 있습니다."; break;
                default: return "";
            }
            return I18n.T(s);
        }
        /// <summary>한 파일의 자세한 글 (창 · 보고서)</summary>
        public static string Detail(CheckRow r, int most = 30, bool head = true)
        {
            var b = new StringBuilder(); if (head) b.AppendLine(Look.Show(r.Path, 300)); b.AppendLine(Word(r.State) + (r.Why.Length > 0 ? " — " + I18n.T(r.Why) : "")); b.AppendLine(Advice(r)); if (r.Kind.Length > 1) b.AppendLine(I18n.F("{0} · {1} · 파일 {2}개 · 풀면 {3} · {4}초", r.Kind, Kit.Size(r.Size), r.Files.ToString("N0"), Kit.Size(r.Bytes), r.Seconds.ToString("0.0")));
            if (r.Files_.Count > 1) b.AppendLine(I18n.F("조각 {0}개를 이어서 봄", r.Files_.Count)); if (r.Missing.Count > 0) { b.AppendLine(); b.AppendLine(I18n.T("없는 조각")); foreach (var x in r.Missing.Take(most)) b.AppendLine("  " + x); if (r.Missing.Count > most) b.AppendLine("  " + I18n.F("… {0}개 더", r.Missing.Count - most)); }
            if (r.Bad.Count > 0) { b.AppendLine(); b.AppendLine(I18n.F("문제 있는 항목 {0}개", r.BadCount)); foreach (var x in r.Bad.Take(most)) b.AppendLine("  " + Look.Show(x.Name, 200) + " — " + I18n.T(x.Why) + (x.At >= 0 ? " " + I18n.F("(자리 {0})", x.At.ToString("N0")) : "")); if (r.BadCount > most) b.AppendLine("  " + I18n.F("… {0}개 더", r.BadCount - most)); }
            if (r.Sums.Count > 0) { b.AppendLine(); b.AppendLine(I18n.T("확인 값")); foreach (var x in r.Sums) b.AppendLine("  " + Sums.Say(x)); } if (r.Inner.Count > 0) { b.AppendLine(); b.AppendLine(I18n.F("안에 든 압축 파일 {0}개", r.Inner.Count)); foreach (var x in r.Inner.Take(most)) { b.AppendLine("  " + Look.Show(x.Path, 200) + " — " + Word(x.State) + (Line(x) is string y && y.Length > 0 ? " · " + y : "")); foreach (var z in x.Inner) b.AppendLine("    " + Look.Show(z.Path, 200) + " — " + Word(z.State) + " · " + Line(z)); } }
            if (r.Finds.Count > 0) { b.AppendLine(); b.AppendLine(I18n.T("조심할 것 (손상과는 다른 이야기)")); b.AppendLine(Look.Text(r.Finds)); b.AppendLine(I18n.T("이름과 목록만 본 것입니다. 바이러스 검사는 아닙니다.")); } return b.ToString().TrimEnd();
        }
        public static string Summary(CheckState s)
        {
            var g = s.Rows; int fine = g.Count(r => (r.State == Health.Fine || r.State == Health.Shape) && !r.Broken), bad = g.Count(r => r.Broken), pw = g.Count(r => r.State == Health.Password), other = g.Count(r => r.Done) - fine - bad - pw; var l = new List<string> { I18n.F("이상 없음 {0}", fine) }; if (bad > 0) l.Add(I18n.F("문제 {0}", bad)); if (pw > 0) l.Add(I18n.F("암호 필요 {0}", pw)); if (other > 0) l.Add(I18n.F("그 밖 {0}", other)); int warn = g.Count(r => r.Alarm >= 2); if (warn > 0) l.Add(I18n.F("조심할 것 {0}", warn)); return string.Join(" · ", l);
        }

        // ── 보고서 ──
        public static string Report(CheckState s)
        {
            var b = new StringBuilder(); b.AppendLine(I18n.F("PackRat {0} 압축 파일 검사 — {1}", Kit.Version, DateTime.Now.ToString("yyyy-MM-dd HH:mm"))); b.AppendLine(I18n.F("{0}개 · {1} · {2}초", s.Rows.Count, Kit.Size(s.Total), s.Seconds.ToString("0.0")) + " · " + Summary(s)); b.AppendLine();
            foreach (var r in s.Rows.OrderBy(r => r.Broken ? 0 : r.State == Health.Fine || r.State == Health.Shape ? 2 : 1)) { b.AppendLine(new string('-', 60)); b.AppendLine(Detail(r, 1000)); b.AppendLine(); } return b.ToString().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
        /// <summary>표 계산 프로그램에서 여는 표. = + - @ 로 시작하는 이름이 식으로 계산되지 않게 앞에 ' 를 붙임</summary>
        public static string Csv(CheckState s)
        {
            string Q(object v) { string x = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""; if (v is string && x.Length > 0 && "=+-@\t\r".IndexOf(x[0]) >= 0) x = "'" + x; return "\"" + x.Replace("\"", "\"\"") + "\""; } var b = new StringBuilder("\uFEFF"); b.Append(string.Join(",", new[] { "파일", "결과", "까닭", "문제 있는 항목", "없는 조각", "형식", "크기", "파일 수", "풀면", "걸린 초", "확인 값", "조심할 것" }.Select(x => Q(I18n.T(x))))).Append("\r\n");
            foreach (var r in s.Rows) b.Append(string.Join(",", new object[] { Look.Show(r.Path, 2000), Word(r.State), I18n.T(r.Why), string.Join(" | ", r.Bad.Take(200).Select(x => Look.Show(x.Name, 300) + ": " + I18n.T(x.Why))), string.Join(" | ", r.Missing.Take(200)), r.Kind, r.Size, r.Files, r.Bytes, Math.Round(r.Seconds, 2), string.Join(" | ", r.Sums.Select(Sums.Say)), string.Join(" | ", r.Finds.Where(f => f.Level >= 2).Select(f => I18n.T(f.Text))) }.Select(Q))).Append("\r\n"); return b.ToString();
        }
        public static Dictionary<string, object> Json(CheckRow r) => new Dictionary<string, object>
        {
            ["file"] = r.Path, ["result"] = r.State.ToString().ToLowerInvariant(), ["why"] = I18n.T(r.Why), ["proven"] = r.State == Health.Fine, ["format"] = r.Kind, ["size"] = r.Size, ["files"] = r.Files, ["bytes"] = r.Bytes, ["seconds"] = Math.Round(r.Seconds, 3), ["bad"] = r.Bad.Select(x => (object)new Dictionary<string, object> { ["name"] = x.Name, ["why"] = I18n.T(x.Why), ["at"] = x.At }).ToList(), ["badCount"] = r.BadCount, ["missing"] = r.Missing.Cast<object>().ToList(), ["parts"] = r.Files_.Count,
            ["checksums"] = r.Sums.Select(x => (object)new Dictionary<string, object> { ["kind"] = x.Kind.ToString().ToLowerInvariant(), ["from"] = x.From, ["want"] = x.Want, ["got"] = x.Got, ["same"] = x.Same }).ToList(), ["inside"] = r.Inner.Select(x => (object)Json(x)).ToList(), ["caution"] = r.Finds.Select(f => (object)new Dictionary<string, object> { ["level"] = f.Level, ["id"] = f.Id, ["text"] = I18n.T(f.Text), ["names"] = f.Names.Cast<object>().ToList() }).ToList(), ["advice"] = Advice(r),
        };
        /// <summary>명령줄의 종료 코드: 0 = 모두 온전, 3 = 손상 · 잘림 · 조각 없음 · 확인 값 다름 · 틀린 암호 · 빈 것, 2 = 암호 필요, 4 = 읽지 못함 · 압축 파일 아님</summary>
        public static int Code(CheckState s) => s.Rows.Any(r => r.State == Health.Stopped) ? 130 : s.Rows.Any(r => r.Broken || r.State == Health.Empty || r.State == Health.Password && r.Why.Contains("맞지 않")) ? 3 : s.Rows.Any(r => r.State == Health.Password) ? 2 : s.Rows.Any(r => r.State == Health.NotArchive || r.State == Health.Unreadable) ? 4 : 0;
    }
}
