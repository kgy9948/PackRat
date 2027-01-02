// ZIP 엔진: 여러 코어로 동시에 압축하는 쓰기 + 여러 스트림으로 동시에 푸는 읽기 (ZIP64 · UTF-8 · CP949 이름 · CRC 검사)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZipNow
{
    /// <summary>CRC-32 (slicing-by-8)</summary>
    public static class Crc32
    {
        static readonly uint[] T = Make();
        static uint[] Make()
        {
            var t = new uint[8 * 256];
            for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; }
            for (int i = 0; i < 256; i++) for (int s = 1; s < 8; s++) t[s * 256 + i] = (t[(s - 1) * 256 + i] >> 8) ^ t[t[(s - 1) * 256 + i] & 0xFF];
            return t;
        }
        public static uint Update(uint crc, byte[] b, int off, int len)
        {
            uint c = ~crc;
            while (len >= 8)
            {
                uint a = c ^ (uint)(b[off] | b[off + 1] << 8 | b[off + 2] << 16 | b[off + 3] << 24);
                uint d = (uint)(b[off + 4] | b[off + 5] << 8 | b[off + 6] << 16 | b[off + 7] << 24);
                c = T[7 * 256 + (a & 0xFF)] ^ T[6 * 256 + ((a >> 8) & 0xFF)] ^ T[5 * 256 + ((a >> 16) & 0xFF)] ^ T[4 * 256 + (a >> 24)]
                  ^ T[3 * 256 + (d & 0xFF)] ^ T[2 * 256 + ((d >> 8) & 0xFF)] ^ T[256 + ((d >> 16) & 0xFF)] ^ T[d >> 24];
                off += 8; len -= 8;
            }
            while (len-- > 0) c = T[(c ^ b[off++]) & 0xFF] ^ (c >> 8);
            return ~c;
        }
    }

    public enum Level { Store, Fast, Normal, Strong, Max }   // Strong · Max = Squeeze.cs (나온 것은 보통 deflate)
    public enum Conflict { Overwrite, Skip, Rename }

    public sealed partial class ZEntry
    {
        public string Name;            // '/' 구분
        public bool IsDir, Encrypted;
        public int Method, Flags;
        public uint Crc;
        public long CSize, USize, Offset;
        public DateTime Time;
        public uint Attr, Mode;        // Mode = 유닉스 권한 · 종류 (유닉스에서 만든 것만)
        public string Link; public bool Hard;   // 링크가 가리키는 곳 · 하드 링크인지
        public bool Ae2, Cut, NoSize;  // Cut = 끝이 잘려 크기를 모르는 항목, NoSize = 크기가 적혀 있지 않은 형식
        public int Real, Aes, Eng, DosTime, Host = -1;   // Real = 암호를 푼 뒤의 압축 방식, Host = 만든 시스템
        public byte[] Ext, Note;       // 고칠 때 그대로 옮길 추가 정보 · 설명
        public string Out;             // 풀어 놓은 자리
        public string Path => Name.TrimEnd('/');
        public bool IsLink => (Mode & 0xF000) == 0xA000 || Link != null;
        public uint DosAttr => Attr & 0xFF;
    }

    public sealed class OpResult
    {
        public long Files, Bytes, Skipped, Removed, Left;   // Left = 뺄 이름 · 링크라서 넣지 않은 것
        public List<string> Errors = new List<string>(), Notes = new List<string>();   // Notes = 오류는 아니지만 알릴 것
        public List<KeyValuePair<string, string>> Bad = new List<KeyValuePair<string, string>>();   // 문제가 있는 항목: 이름 → 까닭 (옮기지 않은 말)
        /// <summary>압축 파일에 실제로 넣은 원본 (경로 → 크기 · 고친 때). 원본을 치우기 전에 견줌</summary>
        public Dictionary<string, KeyValuePair<long, DateTime>> Packed;
        public readonly List<string> Hurt = new List<string>();   // 읽은 데까지만 남긴 깨진 파일 '이름 (손상)'
        public string Output;
        public TimeSpan Time;
        public string Why;       // 자동이 무엇을 왜 골랐는지
        public bool? Verified;   // 압축 후 검사 결과 (null = 안 함)
    }

    /// <summary>진행 보고: (처리한 바이트, 전체 바이트, 지금 파일)</summary>
    public delegate void Prog(long done, long total, string current);

    public static partial class Zip   // 리눅스 판의 나머지 반쪽: linux/Zip.Linux.cs (권한 · 심볼릭 링크 · AES)
    {
#if LINUX
        internal static readonly StringComparer Names = StringComparer.Ordinal; internal const StringComparison Cmp = StringComparison.Ordinal;   // 대소문자가 다르면 다른 파일
        internal const bool OwnAes = true;
#else
        internal static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase; internal const StringComparison Cmp = StringComparison.OrdinalIgnoreCase;
        internal const bool OwnAes = true;
#endif
        /// <summary>끝의 폴더 구분 글자 떼기</summary>
        internal static string NoSlash(string p) => p.TrimEnd(System.IO.Path.DirectorySeparatorChar);
        // 리눅스 판에서만 채워지는 자리 (Windows 에서는 호출째로 사라짐)
        static partial void Pack(Done d, string password, Level level, Func<string> temp, Action<long> step, CancellationToken ct, ref bool made);
        static partial void ExtraSize(Done d, ref int n);
        static partial void WriteExtra(BinaryWriter w, Done d);
        static partial void HostAttr(Done d, ref int host, ref uint attr);
        static partial void ReadMore(ZEntry z, byte[] cd, int p);

        public static int ThreadOverride; [ThreadStatic] internal static int Here;   // Here = 이 스레드가 부르는 작업에만 (여러 파일을 나란히 검사할 때)
        public static int Threads { get { int n = Here > 0 ? Here : ThreadOverride > 0 ? ThreadOverride : (int)NowKit.Kit.GetNum("threads", 0); return Math.Max(1, Math.Min(64, n > 0 ? n : Environment.ProcessorCount)); } }

        static readonly HashSet<string> Packed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".zip", ".7z", ".rar", ".gz", ".tgz", ".xz", ".txz", ".bz2", ".zst", ".lz4", ".cab", ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".avif", ".jxl",
          ".mp3", ".aac", ".m4a", ".ogg", ".opus", ".flac", ".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".docx", ".xlsx", ".pptx", ".hwpx", ".apk", ".jar", ".msi", ".pdf", ".woff2" };

        /// <summary>이름으로 보아 이미 압축된 것</summary>
        internal static bool Named(string name) => Packed.Contains(System.IO.Path.GetExtension(name));

        // ═══════════════ 쓰기 ═══════════════
        internal sealed partial class Item { public string Full, Name; public bool Dir; public long Size; public DateTime Time; public FileAttributes Attr; public ZEntry Was; }   // Was = 고치기에서 그대로 옮기는 항목
        sealed partial class Done { public Item It; public int Method; public uint Crc; public long CSize; public MemoryStream Mem; public string Temp; public long Offset; public bool Zip64Local; }

        /// <summary>입력(파일 · 폴더)을 압축할 항목 목록으로. 서로 다른 폴더에서 고른 같은 이름은 (2) 를 붙여 모두 넣음. 만들 파일 자신은 뺌</summary>
        internal static List<Item> Gather(IEnumerable<string> inputs, string output, OpResult res, CancellationToken ct, Excl excl)
        {
            var all = new List<Item>(); var roots = new HashSet<string>(Names); string self = Disk.L(System.IO.Path.GetFullPath(output));
            var full = inputs.Select(p => { var f = NoSlash(System.IO.Path.GetFullPath(p)); return f.Length == 0 || f.EndsWith(":") ? f + System.IO.Path.DirectorySeparatorChar : f; }).Distinct(Names).ToList();
            foreach (var p in full)
            {
                var l = Collect(p, res, ct, excl); if (l.Count == 0) continue;
                string root = l[0].Name.TrimEnd('/'), now = root;
                if (!roots.Add(root))
                {
                    string ext = l[0].Dir ? "" : System.IO.Path.GetExtension(root), stem = root.Substring(0, root.Length - ext.Length);
                    for (int i = 2; !roots.Add(now = stem + " (" + i + ")" + ext); i++) { }
                    foreach (var it in l) it.Name = now + it.Name.Substring(root.Length);
                    res.Notes.Add(NowKit.I18n.F("{0}: 같은 이름이 또 있어 '{1}' (으)로 넣었습니다", p, now));
                }
                foreach (var it in l) if (string.Equals(Disk.L(it.Full), self, Cmp)) { res.Left++; res.Notes.Add(NowKit.I18n.F("{0}: 만들고 있는 압축 파일 자신이라 뺐습니다", Disk.S(it.Full))); } else all.Add(it);
            }
            return all;
        }

        sealed class SourceException : IOException { public SourceException(Exception e) : base(e.Message, e) { } }
        internal static bool IsSource(Exception e) => e is SourceException;
        /// <summary>원본 열기 · 읽기: 여기서 난 오류는 그 파일만 건너뛰고, 쓰는 쪽 오류(디스크 가득 등)는 전체를 멈춤</summary>
        internal static FileStream Open(Item it) { try { return new FileStream(it.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw new SourceException(ex); } }
        internal static int Get(Stream s, byte[] b, int n) { try { return s.Read(b, 0, n); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw new SourceException(ex); } }
        /// <summary>다 읽은 뒤: 넣은 것으로 적고, 읽는 동안 바뀌었으면 알림</summary>
        internal static void Took(Item it, long read, long planned, OpResult res)
        {
            string p = Disk.S(it.Full); bool same = read == planned; try { var f = new FileInfo(it.Full); f.Refresh(); same &= f.LastWriteTime == it.Time; } catch (IOException) { same = false; }
            lock (res) { res.Files++; res.Bytes += read; if (same) res.Packed[p] = new KeyValuePair<long, DateTime>(read, it.Time); else res.Notes.Add(NowKit.I18n.F("{0}: 압축하는 동안 바뀌었습니다 (읽은 때의 내용으로 넣음)", p)); }
        }

        /// <summary>ZIP 만들기 (파일마다 다른 코어에서 동시에 압축)</summary>
        public static OpResult Create(string output, IList<string> inputs, Level level, Prog prog, CancellationToken ct, int threads = 0, Excl excl = null, string password = null, bool mix = false)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new OpResult { Output = output };
            res.Packed = new Dictionary<string, KeyValuePair<long, DateTime>>(Names);
#if !LINUX
            Disk.Sweep(System.IO.Path.GetFullPath(output));
#endif
            var items = Gather(inputs, output, res, ct, excl);
            bool sniff = Labs.On("sniff");   // 실험실: 내용을 보고 저장만
            long total = Math.Max(1, items.Sum(i => i.Size));
            long done = 0;
            threads = threads > 0 ? threads : Threads;
            string part = Disk.Temp(System.IO.Path.GetFullPath(output));
            string tmpDir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(output)), ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var central = new List<Done>();
            var wlock = new object();
            long memBudget = Environment.Is64BitProcess ? 768L << 20 : 256L << 20;
            var budget = new Budget(memBudget); var slots = new SemaphoreSlim(threads);
            const long MemMax = 64L << 20;
            try
            {
                using (var outFs = new FileStream(Disk.L(part), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 22, FileOptions.SequentialScan))
                {
                    var w = new BinaryWriter(outFs);
                    // 폴더 먼저
                    foreach (var d in items.Where(i => i.Dir)) { var dn = new Done { It = d, Method = 0 }; WriteLocal(w, dn); central.Add(dn); }
                    var files = new ConcurrentQueue<Item>(items.Where(i => !i.Dir).OrderByDescending(i => i.Size)); // 큰 파일부터 → 끝에 한 코어만 일하는 시간 줄임
                    Exception fatal = null;
                    var workers = Enumerable.Range(0, Math.Max(1, Math.Min(threads, files.Count))).Select(_ => Task.Factory.StartNew(() =>
                    {
                        var buf = new byte[1 << 20];
                        while (fatal == null && files.TryDequeue(out var it))
                        {
                            ct.ThrowIfCancellationRequested();
                            var dn = new Done { It = it }; bool made = false; long planned = it.Size;
                            bool named = Packed.Contains(System.IO.Path.GetExtension(it.Name)); var lv = mix && it.Full != null ? Presets.Each(it.Name, it.Full, it.Size, level, named, level == Level.Max) : level == Level.Store || it.Size < 64 || named ? Level.Store : level; bool store = lv == Level.Store;
                            if (!store && !mix && sniff && it.Size >= 256 << 10 && Labs.LooksPacked(it.Full)) store = true;
                            bool inMem = it.Size <= MemMax;
                            long reserve = inMem && !store ? it.Size : 0;
                            if (reserve > 0) budget.Acquire(reserve, ct);
                            try
                            {
                                Pack(dn, password, store ? Level.Store : lv, () => NewTemp(tmpDir), n => { Interlocked.Add(ref done, n); prog?.Invoke(Interlocked.Read(ref done), total, it.Name); }, ct, ref made);
                                if (!store && !made)
                                {
                                    Stream dst = inMem ? (Stream)(dn.Mem = new MemoryStream((int)Math.Min(it.Size / 2 + 1024, int.MaxValue))) : File.Create(dn.Temp = NewTemp(tmpDir));
                                    uint crc = 0; long rd = 0;
                                    try {
                                    using (var src = Open(it))
                                    using (var z = Deflater(dst, lv, it.Size, slots, threads, ct))
                                    {
                                        int n;
                                        while ((n = Get(src, buf, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); crc = Crc32.Update(crc, buf, 0, n); z.Write(buf, 0, n); rd += n; Interlocked.Add(ref done, n); prog?.Invoke(Interlocked.Read(ref done), total, it.Name); }
                                        (z as Line)?.Finish();
                                    }
                                    it.Size = rd; // 압축하는 동안 크기가 바뀐 파일도 실제로 읽은 만큼으로
                                    dn.Crc = crc; dn.CSize = dst.Length; dn.Method = 8;
                                    } finally { if (!inMem) dst.Dispose(); }
                                    if (dn.CSize >= it.Size) { dn.Method = 0; dn.Mem?.Dispose(); dn.Mem = null; if (dn.Temp != null) { File.Delete(dn.Temp); dn.Temp = null; } Interlocked.Add(ref done, -it.Size); }
                                }
                                // 저장할 파일은 잠그기 전에 열어 봄 (다른 프로그램이 쓰는 중이면 건너뜀)
                                FileStream raw = dn.Method == 0 && !made ? Open(it) : null;
                                lock (wlock)
                                {
                                    if (fatal != null) { raw?.Dispose(); break; }
                                    try
                                    {
                                        if (dn.Method == 0 && !made)
                                        {
                                            // 저장: 바로 출력으로 복사 (크기 · CRC 는 복사하면서 → 헤더를 나중에 고침). 읽다가 실패하면 쓴 만큼 되감고 이 파일만 건너뜀
                                            long hdr = outFs.Position; planned = it.Size;
                                            try
                                            {
                                                uint crc = 0; long copied = 0; int n;
                                                using (raw)
                                                {
                                                    try { it.Size = raw.Length; } catch (IOException ex) { throw new SourceException(ex); }
                                                    planned = Math.Max(planned, 0); WriteLocal(w, dn); w.Flush(); long room = dn.Zip64Local ? long.MaxValue : 0xFFFFFFFE;
                                                    while (copied < room && (n = Get(raw, buf, (int)Math.Min(buf.Length, room - copied))) > 0) { ct.ThrowIfCancellationRequested(); crc = Crc32.Update(crc, buf, 0, n); outFs.Write(buf, 0, n); copied += n; Interlocked.Add(ref done, n); prog?.Invoke(Interlocked.Read(ref done), total, it.Name); }
                                                }
                                                it.Size = dn.CSize = copied; dn.Crc = crc; bool wide = dn.Zip64Local;
                                                long end = outFs.Position; outFs.Position = hdr; WriteLocal(w, dn, wide); w.Flush(); outFs.Position = end;
                                            }
                                            catch (SourceException) { w.Flush(); outFs.SetLength(hdr); outFs.Position = hdr; throw; }
                                        }
                                        else
                                        {
                                            WriteLocal(w, dn); w.Flush();
                                            if (dn.Mem != null) dn.Mem.WriteTo(outFs);
                                            else using (var t = new FileStream(dn.Temp, FileMode.Open, FileAccess.Read, FileShare.None, 1 << 20, FileOptions.SequentialScan)) t.CopyTo(outFs, 1 << 20);
                                        }
                                        central.Add(dn);
                                    }
                                    catch (SourceException) { throw; }
                                    catch (Exception ex) when (!(ex is OperationCanceledException)) { fatal = ex; throw; }   // 출력 쓰기 실패 (디스크 가득 등) → 전체 중단
                                }
                                if (it.Full != null) Took(it, it.Size, planned, res);
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (SourceException ex) { lock (res) { res.Errors.Add(Disk.S(it.Full) + ": " + ex.Message); res.Skipped++; } }
                            catch (Exception ex) { if (fatal == null) fatal = ex; throw; }
                            finally { dn.Mem?.Dispose(); dn.Mem = null; if (reserve > 0) budget.Release(reserve); if (dn.Temp != null) try { File.Delete(dn.Temp); } catch { } }
                        }
                    }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
                    try { Task.WaitAll(workers); } catch (AggregateException ae) { if (fatal != null && Disk.Full(fatal)) throw new IOException(NowKit.I18n.T("디스크가 가득 차 압축을 멈췄습니다. 만들던 파일은 지웠습니다."), fatal); throw fatal ?? ae.InnerExceptions.FirstOrDefault(e => e is OperationCanceledException) ?? ae.InnerException; }
                    if (fatal != null) throw fatal;
                    WriteCentral(w, central);
                    w.Flush(); outFs.Flush(true);
                }
                var made_ = Whole(part, central.Count);
                if (File.Exists(output)) { var t = Extract(part, null, made_, null, Conflict.Skip, null, ct, true, threads, password); if (t.Errors.Count > 0 || t.Files != res.Files) throw new IOException(NowKit.I18n.F("만든 압축 파일을 다시 읽어 보니 문제가 있어, 있던 파일을 그대로 두었습니다: {0}", t.Errors.FirstOrDefault() ?? "")); }
                Disk.Put(part, System.IO.Path.GetFullPath(output), true);
            }
            catch
            {
                try { File.Delete(Disk.L(part)); } catch { }
                throw;
            }
            finally { Disk.Wipe(tmpDir); Squeeze.Free(); }
            res.Time = sw.Elapsed;
            return res;
        }
#if LINUX
        const bool Quick = true;    // .NET 의 '가장 빠르게' 는 크기가 훨씬 커서 (72% 대 60%) 우리 것을 씀
#else
        const bool Quick = false;
#endif
        /// <summary>이 파일에 쓸 deflate. 큰 파일은 조각으로 나눠 여러 코어로 (다 쓰면 Line.Finish)</summary>
        static Stream Deflater(Stream to, Level lv, long size, SemaphoreSlim slots, int threads, CancellationToken ct) => lv >= Level.Strong ? Squeeze.Out(to, lv == Level.Max ? 2 : 1, threads, slots, ct) : lv == Level.Normal && threads > 1 && size >= 8 << 20 || Quick && lv == Level.Fast ? Squeeze.Out(to, 0, threads, slots, ct) : (Stream)new DeflateStream(to, lv == Level.Fast ? CompressionLevel.Fastest : CompressionLevel.Optimal, true);

        /// <summary>
        /// ZIP 고치기: remove 에 든 이름(폴더면 그 안 전부)을 빼고, inputs 를 압축해 folder 아래에 넣음 (같은 이름은 바꿔 넣음).
        /// 남는 항목은 압축을 풀지 않고 데이터를 그대로 옮김 → 큰 ZIP 도 빠름. 원본은 끝까지 성공해야 바뀜.
        /// </summary>
        public static OpResult Update(string path, IList<string> inputs, string folder, IList<string> remove, Level level, Prog prog, CancellationToken ct, int threads = 0, Excl excl = null, string rename = null, IDictionary<string, string> moves = null, string note = null)
        {
            // 같은 ZIP 을 여러 PackRat 이 한꺼번에 고치면 차례로 (나중에 끝난 것이 먼저 넣은 것을 지우지 않게)
#if LINUX
            path = Disk.Real(System.IO.Path.GetFullPath(path)); using (Disk.Lock(path, ct)) return Update_(path, inputs, folder, remove, level, prog, ct, threads, excl, rename, moves, note);
#else
            string full = System.IO.Path.GetFullPath(path), key = Names == StringComparer.Ordinal ? full : full.ToUpperInvariant(); var kb = Encoding.UTF8.GetBytes(key);
            using (var mx = new Mutex(false, "NAMU.LABS.PackRat.zip." + Crc32.Update(0, kb, 0, kb.Length).ToString("x8") + "." + kb.Length))
            {
                bool mine = false;
                try
                {
                    while (!mine) { ct.ThrowIfCancellationRequested(); try { mine = mx.WaitOne(200); } catch (AbandonedMutexException) { mine = true; } } Disk.Sweep(full);
                    return Update_(path, inputs, folder, remove, level, prog, ct, threads, excl, rename, moves, note);
                }
                finally { if (mine) mx.ReleaseMutex(); }
            }
#endif
        }
        static OpResult Update_(string path, IList<string> inputs, string folder, IList<string> remove, Level level, Prog prog, CancellationToken ct, int threads = 0, Excl excl = null, string rename = null, IDictionary<string, string> moves = null, string note = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var res = new OpResult { Output = path };
            if (Parts.All(path).Count > 1) throw new IOException(NowKit.I18n.T("여러 조각으로 나뉜 ZIP 은 고칠 수 없습니다.")); var was = new FileInfo(path); long size0 = was.Length; var time0 = was.LastWriteTimeUtc; var old = List(path, out byte[] about);
            if (old.Any(e => e.Encrypted)) throw new IOException(NowKit.I18n.T("암호가 걸린 ZIP 은 고칠 수 없습니다."));
            if (!CanNative(old)) throw new IOException(NowKit.I18n.T("이 ZIP 은 PackRat 이 고칠 수 없는 압축 방식을 씁니다."));
            folder = (folder ?? "").Replace('\\', '/').Trim('/');
            string pre = folder.Length > 0 ? folder + "/" : "";
            string dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            path = System.IO.Path.GetFullPath(path); string tmpZip = null, part = Disk.Temp(path);
            try
            {
                List<ZEntry> added = new List<ZEntry>();
                if (inputs != null && inputs.Count > 0)
                {
                    tmpZip = System.IO.Path.Combine(dir, ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".zip");
                    var own = new HashSet<string>(Names) { path };
                    var r = Create(tmpZip, inputs.Where(p => !own.Contains(System.IO.Path.GetFullPath(p))).ToList(), level, prog, ct, threads, excl);
                    res.Errors.AddRange(r.Errors); res.Notes.AddRange(r.Notes); res.Skipped += r.Skipped; res.Packed = r.Packed; res.Files += r.Files; res.Bytes += r.Bytes;
                    try { File.SetAttributes(tmpZip, FileAttributes.Hidden); } catch { }
                    added = List(tmpZip); if (rename != null && added.Count == 1) added[0].Name = rename.Substring(rename.LastIndexOf('/') + 1);   // 안에서 연 파일을 되돌려 넣기: 원래 항목 이름으로
                }
                var addNames = new HashSet<string>(added.Select(e => pre + e.Name), Names);
                bool Gone(ZEntry e)
                {
                    if (addNames.Contains(e.Name)) return !e.IsDir;   // 같은 이름 파일 → 새 것으로
                    if (remove == null) return false;
                    foreach (var x in remove)
                    {
                        var n = x.Replace('\\', '/').Trim('/');
                        if (n.Length == 0) continue;
                        if (string.Equals(e.Path, n, Cmp) || e.Name.StartsWith(n + "/", Cmp)) return true;
                    }
                    return false;
                }
                var keep = old.Where(e => !Gone(e)).ToList();
                long removed = old.Count - keep.Count - old.Count(e => !e.IsDir && addNames.Contains(e.Name));
                // 새 폴더의 부모 폴더 항목 (탐색기 등이 폴더를 보여 주게)
                var dirs = new List<ZEntry>();
                if (pre.Length > 0 && added.Count > 0)
                {
                    var parts = folder.Split('/'); string acc = "";
                    foreach (var p in parts) { acc += p + "/"; if (!keep.Any(e => e.IsDir && string.Equals(e.Name, acc, Cmp))) dirs.Add(new ZEntry { Name = acc, IsDir = true, Time = DateTime.Now, Attr = 0x10 }); }
                }
                // 이름 바꾸기: 파일 하나 또는 폴더째. 바꾼 이름이 이미 있는 것과 겹치면 하지 않음
                var named = keep.Select(e => Moved(e, moves)).ToList();
                if (moves != null)
                {
                    foreach (var m in moves) { if (GoodName(m.Value) is string why) throw new IOException(why); if (!keep.Any(e => Under(e, m.Key))) throw new FileNotFoundException(NowKit.I18n.F("압축 파일에 없는 항목: {0}", m.Key)); if (m.Value.StartsWith(m.Key.TrimEnd('/') + "/", Cmp)) throw new IOException(NowKit.I18n.T("폴더를 그 폴더 안으로 옮길 수 없습니다.")); }
                    var taken = new Dictionary<string, int>(Names); foreach (var n in named) { taken.TryGetValue(n.TrimEnd('/'), out int c); taken[n.TrimEnd('/')] = c + 1; } for (int i = 0; i < keep.Count; i++) if (named[i] != keep[i].Name && taken[named[i].TrimEnd('/')] > 1) throw new IOException(NowKit.I18n.F("같은 이름이 이미 있습니다: {0}", named[i].TrimEnd('/')));
                    res.Files = Enumerable.Range(0, keep.Count).Count(i => !keep[i].IsDir && named[i] != keep[i].Name);
                }
                if (note != null) { about = Encoding.UTF8.GetBytes(note); if (about.Length > 65535) throw new IOException(NowKit.I18n.T("메모가 너무 깁니다 (65,535바이트까지).")); }
                long front = old.Count > 0 ? old.Min(e => e.Offset) : 0; uint frontSum = 0;
                var central = new List<Done>(); var keptSums = new List<uint>();
                long total = Math.Max(1, keep.Concat(added).Select(e => e.CSize).Total()), done = 0;
                using (var outFs = new FileStream(Disk.L(part), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 22, FileOptions.SequentialScan))
                {
                    var w = new BinaryWriter(outFs);
                    var buf = new byte[1 << 20];
                    void Copy(string src, List<ZEntry> list, string prefix, List<uint> sums, List<string> called = null)
                    {
                        using (var fs = new FileStream(Disk.L(src), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess))
                        {
                            var rd = new BinaryReader(fs);
                            for (int at = 0; at < list.Count; at++)
                            {
                                ct.ThrowIfCancellationRequested(); var e = list[at]; string nm = called?[at] ?? prefix + e.Name;
                                var dn = new Done { It = new Item { Name = e.IsDir ? nm.TrimEnd('/') + "/" : nm, Dir = e.IsDir, Size = e.IsDir ? 0 : e.USize, Time = e.Time, Attr = (FileAttributes)(e.Attr & 0x37), Was = e }, Method = e.IsDir ? 0 : e.Method, Crc = e.IsDir ? 0 : e.Crc, CSize = e.IsDir ? 0 : e.CSize };
                                WriteLocal(w, dn);
                                if (!e.IsDir && e.CSize > 0)
                                {
                                    fs.Position = e.Offset; if (rd.ReadUInt32() != 0x04034b50) throw new InvalidDataException(e.Name + ": " + NowKit.I18n.T("로컬 헤더가 손상되었습니다"));
                                    fs.Position = e.Offset + 26;
                                    int n = rd.ReadUInt16(), m = rd.ReadUInt16();
                                    fs.Position = e.Offset + 30 + n + m;
                                    long left = e.CSize; uint sum = 0;
                                    while (left > 0)
                                    {
                                        int k = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                                        if (k <= 0) throw new IOException(e.Name + ": " + NowKit.I18n.T("ZIP 이 잘려 있습니다"));
                                        if (sums != null) sum = Crc32.Update(sum, buf, 0, k); outFs.Write(buf, 0, k); left -= k; done += k;
                                        prog?.Invoke(done, total, e.Name);
                                    }
                                    sums?.Add(sum);
                                }
                                else sums?.Add(0);
                                central.Add(dn);
                            }
                        }
                    }
                    if (front > 0)   // ZIP 앞에 붙은 것(자동 풀림 프로그램 등)도 그대로 옮김
                        using (var fs = new FileStream(Disk.L(path), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                            for (long left = front; left > 0;) { int k = fs.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (k <= 0) throw new IOException(NowKit.I18n.T("ZIP 이 잘려 있습니다")); frontSum = Crc32.Update(frontSum, buf, 0, k); outFs.Write(buf, 0, k); left -= k; }
                    Copy(path, keep, "", keptSums, named);
                    foreach (var d in dirs) { var dn = new Done { It = new Item { Name = d.Name, Dir = true, Time = d.Time, Attr = FileAttributes.Directory } }; WriteLocal(w, dn); central.Add(dn); }
                    if (tmpZip != null) Copy(tmpZip, added, pre, null);
                    WriteCentral(w, central, about);
                    w.Flush(); outFs.Flush(true);
                }
                // 바꾸기 전에 새 파일을 처음부터 끝까지 다시 읽음: 옮긴 항목은 옮길 때의 바이트와 같은지, 새로 넣은 항목은 풀어서 크기 · CRC 가 맞는지
                var fresh = Whole(part, central.Count); prog?.Invoke(0, total, NowKit.I18n.T("다시 읽어 확인하는 중…")); done = 0;
                using (var fs = new FileStream(Disk.L(part), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                {
                    var rd = new BinaryReader(fs); var buf = new byte[1 << 20];
                    uint sumF = 0; for (long left = front; left > 0;) { int k = fs.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (k <= 0) break; sumF = Crc32.Update(sumF, buf, 0, k); left -= k; }
                    if (sumF != frontSum) throw new IOException(NowKit.I18n.F("고친 압축 파일을 다시 읽어 보니 달라서 원본을 그대로 두었습니다: {0}", System.IO.Path.GetFileName(path)));
                    for (int i = 0; i < keep.Count; i++)
                    {
                        ct.ThrowIfCancellationRequested(); var e = fresh[i]; bool ok = e.IsDir == keep[i].IsDir && (e.IsDir || e.Name == named[i] && e.USize == keep[i].USize && e.CSize == keep[i].CSize && e.Crc == keep[i].Crc); uint sum = 0;
                        if (ok && !e.IsDir && e.CSize > 0)
                        {
                            fs.Position = e.Offset; ok = rd.ReadUInt32() == 0x04034b50; fs.Position = e.Offset + 26; int n = rd.ReadUInt16(), m = rd.ReadUInt16(); fs.Position = e.Offset + 30 + n + m; long left = e.CSize;
                            while (ok && left > 0) { int k = fs.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (k <= 0) { ok = false; break; } sum = Crc32.Update(sum, buf, 0, k); left -= k; done += k; prog?.Invoke(done, total, e.Name); }
                        }
                        if (!ok || sum != keptSums[i]) throw new IOException(NowKit.I18n.F("고친 압축 파일을 다시 읽어 보니 달라서 원본을 그대로 두었습니다: {0}", e.Name));
                    }
                }
                if (added.Count > 0) { var mine = fresh.Skip(fresh.Count - added.Count).ToList(); var t = Extract(part, null, mine, null, Conflict.Skip, null, ct, true, threads); if (t.Errors.Count > 0 || t.Files != mine.Count(e => !e.IsDir)) throw new IOException(NowKit.I18n.F("고친 압축 파일을 다시 읽어 보니 달라서 원본을 그대로 두었습니다: {0}", t.Errors.FirstOrDefault() ?? "")); }
                // 읽은 뒤에 다른 프로그램이 이 ZIP 을 바꿨으면 덮지 않음
                var now = new FileInfo(path); if (!now.Exists || now.Length != size0 || now.LastWriteTimeUtc != time0) throw new IOException(NowKit.I18n.T("고치는 동안 다른 프로그램이 이 압축 파일을 바꿨습니다. 그대로 두었으니 다시 해 주세요."));
                Disk.Swap(part, path);
                res.Removed = removed;
            }
            catch
            {
                try { File.Delete(Disk.L(part)); } catch { }
                throw;
            }
            finally { if (tmpZip != null) try { File.Delete(tmpZip); } catch { } }
            res.Time = sw.Elapsed;
            return res;
        }

        static bool Under(ZEntry e, string from) { from = from.TrimEnd('/'); return string.Equals(e.Path, from, Cmp) || e.Name.StartsWith(from + "/", Cmp); }
        static string Moved(ZEntry e, IDictionary<string, string> moves) { if (moves != null) foreach (var m in moves) { string from = m.Key.TrimEnd('/'); if (Under(e, from)) return m.Value.Trim('/') + e.Name.Substring(Math.Min(e.Name.Length, from.Length)); } return e.Name; }
        /// <summary>압축 파일 안에 새로 붙일 이름으로 쓸 수 있는지. 반환 = 안 되는 까닭 (null = 됨)</summary>
        public static string GoodName(string n)
        {
            n = n?.Trim('/') ?? ""; if (n.Length == 0) return NowKit.I18n.T("이름이 비어 있습니다."); if (Encoding.UTF8.GetByteCount(n) > 2000) return NowKit.I18n.T("이름이 너무 깁니다.");
            foreach (var p in n.Split('/')) if (p.Length == 0 || p == "." || p == ".." || p != p.Trim() || p.EndsWith(".") || p.Any(c => c < 32 || "<>:\"|?*\\".IndexOf(c) >= 0) || Look.Flat(p) != p) return NowKit.I18n.F("쓸 수 없는 이름입니다: {0}", Look.Show(p)) + "\n" + NowKit.I18n.T("< > : \" | ? * \\ 와 맨 끝의 점 · 띄어쓰기는 다른 컴퓨터에서 열리지 않습니다."); return null;
        }
        /// <summary>압축 파일에 적힌 메모 (없으면 "")</summary>
        public static string Note(string path) { List(path, out string _, out byte[] b); return b == null ? "" : Decode(b, false).TrimEnd('\0'); }

        /// <summary>고른 항목의 내용을 하나씩 (쓰지 않고 읽기만)</summary>
        internal static void Each(Arc a, List<ZEntry> want, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct) { var buf = new byte[1 << 20]; using (var fs = Parts.Open(a.Path, FileOptions.RandomAccess)) { var r = new BinaryReader(fs); foreach (var e in want) { ct.ThrowIfCancellationRequested(); each(e, o => Unpack(fs, r, e, a.Password, buf, o, ct, null)); } } }

        /// <summary>만든 ZIP 을 다시 열어 항목 수가 맞는지</summary>
        static List<ZEntry> Whole(string zip, int count) { var l = List(zip); if (l.Count != count) throw new IOException(NowKit.I18n.F("만든 압축 파일을 확인하지 못했습니다 (항목 {0}개 중 {1}개).", count, l.Count)); return l; }

        static string NewTemp(string dir) { Directory.CreateDirectory(dir); try { File.SetAttributes(dir, FileAttributes.Hidden | FileAttributes.Directory); } catch { } return System.IO.Path.Combine(dir, Guid.NewGuid().ToString("N")); }

        sealed class Budget
        {
            long _left; readonly long _cap; readonly object _l = new object();
            public Budget(long cap) { _left = _cap = cap; }
            public void Acquire(long n, CancellationToken ct) { lock (_l) { while (_left < n && _left < _cap) { ct.ThrowIfCancellationRequested(); Monitor.Wait(_l, 200); } _left -= n; } }
            public void Release(long n) { lock (_l) { _left += n; Monitor.PulseAll(_l); } }
        }

        static (ushort time, ushort date) Dos(DateTime t)
        {
            if (t.Year < 1980) t = new DateTime(1980, 1, 1);
            if (t.Year > 2107) t = new DateTime(2107, 12, 31);
            return ((ushort)(t.Hour << 11 | t.Minute << 5 | t.Second / 2), (ushort)((t.Year - 1980) << 9 | t.Month << 5 | t.Day));
        }
        static long Unix(DateTime t) => (long)Math.Floor((t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
        /// <summary>1901 ~ 2038 년 밖이면 유닉스 시각을 적지 않음 (틀린 날짜 대신 DOS 날짜만)</summary>
        static bool HasUnix(DateTime t) { long s = Unix(t); return s >= int.MinValue && s <= int.MaxValue; }

        static void WriteLocal(BinaryWriter w, Done d, bool wide = false)
        {
            var it = d.It;
            d.Offset = w.BaseStream.Position;
            var name = Encoding.UTF8.GetBytes(it.Name);
            long usize = it.Dir ? 0 : it.Size, csize = it.Dir ? 0 : d.Method == 0 ? it.Size : d.CSize;
            d.Zip64Local = wide || usize >= 0xFFFFFFFF || csize >= 0xFFFFFFFF; bool ux = HasUnix(it.Time);
            var (tm, dt) = Dos(it.Time); int more = 0; ExtraSize(d, ref more);
            w.Write(0x04034b50u); w.Write((ushort)(d.Zip64Local ? 45 : 20)); w.Write((ushort)(more > 0 ? 0x0801 : 0x0800)); w.Write((ushort)d.Method);
            w.Write(tm); w.Write(dt); w.Write(d.Crc);
            w.Write(d.Zip64Local ? 0xFFFFFFFFu : (uint)csize); w.Write(d.Zip64Local ? 0xFFFFFFFFu : (uint)usize);
            w.Write((ushort)name.Length); w.Write((ushort)((ux ? 9 : 0) + (d.Zip64Local ? 20 : 0) + more));
            w.Write(name);
            if (ux) { w.Write((ushort)0x5455); w.Write((ushort)5); w.Write((byte)1); w.Write((int)Unix(it.Time)); }
            if (d.Zip64Local) { w.Write((ushort)1); w.Write((ushort)16); w.Write(usize); w.Write(csize); }
            WriteExtra(w, d);
        }

        static void WriteCentral(BinaryWriter w, List<Done> list, byte[] about = null)
        {
            long cdStart = w.BaseStream.Position;
            foreach (var d in list)
            {
                var it = d.It;
                var name = Encoding.UTF8.GetBytes(it.Name);
                long usize = it.Dir ? 0 : it.Size, csize = it.Dir ? 0 : d.Method == 0 ? it.Size : d.CSize;
                bool zu = usize >= 0xFFFFFFFF, zc = csize >= 0xFFFFFFFF, zo = d.Offset >= 0xFFFFFFFF;
                int z64 = (zu ? 8 : 0) + (zc ? 8 : 0) + (zo ? 8 : 0);
                var (tm, dt) = Dos(it.Time); int more = 0, host = 0; uint attr = (uint)it.Attr & 0x37u | (it.Dir ? 0x10u : 0u); ExtraSize(d, ref more); HostAttr(d, ref host, ref attr); int made = 45; bool ux = HasUnix(it.Time);
                // 고치기에서 옮기는 항목: 만든 시스템 · 권한 · 추가 정보 · 설명을 그대로
                byte[] ext = it.Was?.Ext, note = it.Was?.Note; if (it.Was != null && it.Was.Host >= 0) { host = it.Was.Host & 0xFF00; made = Math.Max(45, it.Was.Host & 0xFF); attr = it.Was.Attr; }
                if (ext != null && ext.Length + more + 45 > 0xFFFF) ext = null;
                w.Write(0x02014b50u); w.Write((ushort)(host | made)); w.Write((ushort)(z64 > 0 || d.Zip64Local ? 45 : 20)); w.Write((ushort)(more > 0 ? 0x0801 : 0x0800)); w.Write((ushort)d.Method);
                w.Write(tm); w.Write(dt); w.Write(d.Crc);
                w.Write(zc ? 0xFFFFFFFFu : (uint)csize); w.Write(zu ? 0xFFFFFFFFu : (uint)usize);
                w.Write((ushort)name.Length); w.Write((ushort)((ux ? 9 : 0) + (z64 > 0 ? 4 + z64 : 0) + more + (ext?.Length ?? 0))); w.Write((ushort)(note?.Length ?? 0));
                w.Write((ushort)0); w.Write((ushort)0); w.Write(attr);
                w.Write(zo ? 0xFFFFFFFFu : (uint)d.Offset);
                w.Write(name);
                if (ux) { w.Write((ushort)0x5455); w.Write((ushort)5); w.Write((byte)1); w.Write((int)Unix(it.Time)); }
                if (z64 > 0) { w.Write((ushort)1); w.Write((ushort)z64); if (zu) w.Write(usize); if (zc) w.Write(csize); if (zo) w.Write(d.Offset); }
                WriteExtra(w, d); if (ext != null) w.Write(ext); if (note != null) w.Write(note);
            }
            long cdEnd = w.BaseStream.Position, cdSize = cdEnd - cdStart;
            bool z = list.Count >= 0xFFFF || cdStart >= 0xFFFFFFFF || cdSize >= 0xFFFFFFFF;
            if (z)
            {
                w.Write(0x06064b50u); w.Write(44L); w.Write((ushort)45); w.Write((ushort)45); w.Write(0u); w.Write(0u);
                w.Write((long)list.Count); w.Write((long)list.Count); w.Write(cdSize); w.Write(cdStart);
                w.Write(0x07064b50u); w.Write(0u); w.Write(cdEnd); w.Write(1u);
            }
            w.Write(0x06054b50u); w.Write((ushort)0); w.Write((ushort)0);
            ushort cnt = (ushort)Math.Min(list.Count, 0xFFFF); w.Write(cnt); w.Write(cnt);
            w.Write(cdSize >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)cdSize); w.Write(cdStart >= 0xFFFFFFFF ? 0xFFFFFFFFu : (uint)cdStart);
            w.Write((ushort)(about?.Length ?? 0)); if (about != null) w.Write(about);
        }

        // ═══════════════ 읽기 ═══════════════
        static Encoding _oem;
        static Encoding Oem { get { if (_oem == null) { try { _oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch { _oem = Encoding.GetEncoding(437); } } return _oem; } }
        static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        internal static string Decode(byte[] b, bool utf8) => Name(b, utf8);
        static string Name(byte[] b, bool utf8)
        {
            if (utf8) return Encoding.UTF8.GetString(b);
            if (b.All(x => x < 0x80)) return Encoding.ASCII.GetString(b);
            try { return StrictUtf8.GetString(b); } catch { }      // 플래그 없이 UTF-8 로 쓴 도구 (macOS 등)
            // 한국어 Windows 의 옛 압축 프로그램 → CP949
            try { return Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(b); } catch { }
            return Oem.GetString(b);
        }

        /// <summary>ZIP 인지 (서명으로)</summary>
        public static bool IsZip(string path)
        {
            try { using (var f = Parts.Open(path)) { var b = new byte[4]; return f.Read(b, 0, 4) == 4 && b[0] == 0x50 && b[1] == 0x4B && (b[2] == 3 || b[2] == 5 || b[2] == 7) ; } } catch { return false; }
        }

        /// <summary>항목 목록. 다 읽지 못하면 예외 (고치기 · 확인처럼 하나라도 빠지면 안 되는 곳)</summary>
        public static List<ZEntry> List(string path) => List(path, out byte[] _);
        internal static List<ZEntry> List(string path, out byte[] about) { var l = List(path, out string broken, out about); if (broken != null) throw new InvalidDataException(NowKit.I18n.T(broken)); return l; }

        const string CutMsg = "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)", DirMsg = "압축 파일의 목록이 손상되었습니다. 찾아낸 항목만 보입니다";
        /// <summary>항목 목록. 끝이 잘렸거나 목록이 깨졌으면 broken 에 까닭을 적고, 앞에서부터 훑어 찾은 항목까지 돌려줌. about = 압축 파일 설명</summary>
        public static List<ZEntry> List(string path, out string broken, out byte[] about)
        {
            broken = null; about = null;
            using (var fs = Parts.Open(path, out long[] starts))
            {
                var r = new BinaryReader(fs); long len = fs.Length; int tail = (int)Math.Min(len, 65557); fs.Position = len - tail; var buf = r.ReadBytes(tail); int e = -1;
                for (int pass = 0; pass < 2 && e < 0; pass++)   // 설명 길이가 끝과 딱 맞는 것 먼저
                    for (int i = tail - 22; i >= 0; i--) if (buf[i] == 0x50 && buf[i + 1] == 0x4B && buf[i + 2] == 5 && buf[i + 3] == 6 && (pass == 1 || i + 22 + BitConverter.ToUInt16(buf, i + 20) == tail)) { e = i; break; }
                var list = new List<ZEntry>();
                if (e < 0) { broken = CutMsg; Scan(fs, list, len); if (list.Count == 0) throw new InvalidDataException("ZIP 파일이 아니거나 손상되었습니다 (끝 레코드 없음)"); return list; }
                long eocd = len - tail + e, end = eocd, count = BitConverter.ToUInt16(buf, e + 10), cdSize = BitConverter.ToUInt32(buf, e + 12), cdOff = BitConverter.ToUInt32(buf, e + 16); bool wide = false;
                int cl0 = Math.Min(BitConverter.ToUInt16(buf, e + 20), tail - e - 22); if (cl0 > 0) { about = new byte[cl0]; Array.Copy(buf, e + 22, about, 0, cl0); }
                int disk = BitConverter.ToUInt16(buf, e + 4), cdDisk = BitConverter.ToUInt16(buf, e + 6);
                // ZIP64: 끝 레코드 앞에 위치 레코드(20바이트)와 큰 끝 레코드가 더 있음 → 목록의 끝은 큰 끝 레코드의 자리
                if (eocd >= 76)
                {
                    fs.Position = eocd - 20;
                    if (r.ReadUInt32() == 0x07064b50)
                    {
                        int zd = r.ReadInt32(); long z = r.ReadInt64(); if (starts != null && zd >= 0 && zd < starts.Length) z += starts[zd];
                        foreach (long at in new[] { z, eocd - 76 })
                        {
                            if (at < 0 || at > eocd - 76) continue; fs.Position = at; if (r.ReadUInt32() != 0x06064b50) continue;
                            r.ReadInt64(); r.ReadInt32(); disk = (int)Math.Min(int.MaxValue, r.ReadUInt32()); cdDisk = (int)Math.Min(int.MaxValue, r.ReadUInt32()); r.ReadInt64(); count = r.ReadInt64(); cdSize = r.ReadInt64(); cdOff = r.ReadInt64(); end = at; wide = true; break;
                        }
                    }
                }
                if (starts == null && disk != 0 && disk != 0xFFFF) throw new NotSupportedException("여러 조각으로 나뉜 ZIP 의 한 조각입니다. 나머지 조각(.z01 · .z02 …)을 같은 폴더에 두고 .zip 을 여세요.");
                if (starts != null && cdDisk < starts.Length) cdOff += starts[cdDisk];
                // 앞에 다른 데이터가 붙은 ZIP (자동 풀림 exe 등) 보정. 맞지 않으면 적힌 자리 그대로
                long shift = 0; bool ok = cdSize >= 0 && cdSize <= end && cdOff >= 0;
                if (ok)
                {
                    bool At(long p) { if (count == 0) return true; if (p < 0 || p + 4 > len) return false; fs.Position = p; return r.ReadUInt32() == 0x02014b50; }
                    if (starts != null) ok = At(cdOff); else if (At(end - cdSize)) shift = end - cdSize - cdOff; else if (!At(cdOff)) ok = false;
                }
                if (ok)
                {
                    fs.Position = cdOff + shift; var cd = r.ReadBytes((int)Math.Min(Math.Min(cdSize, len - fs.Position), int.MaxValue - 64)); int p = 0;
                    try { while (p + 46 <= cd.Length && BitConverter.ToUInt32(cd, p) == 0x02014b50) { var z = Entry(cd, ref p, shift, starts); if (z == null) break; list.Add(z); } } catch (ArgumentException) { }
                    ok = (wide ? list.Count == count : (list.Count & 0xFFFF) == count) && (list.Count > 0 || end == 0);   // 비었다고 적혀 있는데 앞에 무언가 있으면 믿지 않음
                }
                if (!ok) { broken = DirMsg; Scan(fs, list, end); if (list.Count == 0) throw new InvalidDataException("ZIP 파일이 아니거나 손상되었습니다 (끝 레코드 없음)"); }
                return list;
            }
        }

        /// <summary>목록의 항목 하나. 끝을 넘으면 null</summary>
        static ZEntry Entry(byte[] cd, ref int p, long shift, long[] starts = null)
        {
            var z = new ZEntry
            {
                Host = BitConverter.ToUInt16(cd, p + 4), Flags = BitConverter.ToUInt16(cd, p + 8), Method = BitConverter.ToUInt16(cd, p + 10), DosTime = BitConverter.ToUInt16(cd, p + 12),
                Crc = BitConverter.ToUInt32(cd, p + 16), CSize = BitConverter.ToUInt32(cd, p + 20), USize = BitConverter.ToUInt32(cd, p + 24),
                Attr = BitConverter.ToUInt32(cd, p + 38), Offset = BitConverter.ToUInt32(cd, p + 42),
            };
            int nl = BitConverter.ToUInt16(cd, p + 28), xl = BitConverter.ToUInt16(cd, p + 30), cl = BitConverter.ToUInt16(cd, p + 32), x = p + 46 + nl; if (x + xl + cl > cd.Length) return null;
            var nb = new byte[nl]; Array.Copy(cd, p + 46, nb, 0, nl); string name = Extra(z, cd, x, x + xl, nb); z.Real = z.Real == 0 ? z.Method : z.Real - 1;
            int host = z.Host >> 8; if (host == 3 || host == 19) z.Mode = z.Attr >> 16;
            Fill(z, nb, name, BitConverter.ToUInt16(cd, p + 14)); if (cl > 0) { z.Note = new byte[cl]; Array.Copy(cd, x + xl, z.Note, 0, cl); }
            if (starts != null) { int dk = BitConverter.ToUInt16(cd, p + 34); if (dk < starts.Length) z.Offset += starts[dk]; } z.Offset += shift; ReadMore(z, cd, p); p = x + xl + cl; return z;
        }
        static void Fill(ZEntry z, byte[] nb, string name, int date)
        {
            if (z.Time == default) try { z.Time = new DateTime(1980 + (date >> 9), Math.Max(1, (date >> 5) & 15), Math.Max(1, date & 31), (z.DosTime >> 11) & 31, (z.DosTime >> 5) & 63, Math.Min(58, (z.DosTime & 31) * 2), DateTimeKind.Local); } catch (ArgumentOutOfRangeException) { z.Time = new DateTime(1980, 1, 1); }
            z.Name = (name ?? Name(nb, (z.Flags & 0x800) != 0)).Replace('\\', '/'); z.IsDir = z.Name.EndsWith("/") || ((z.Attr & 0x10) != 0 && z.USize == 0) || (z.Mode & 0xF000) == 0x4000; z.Encrypted = (z.Flags & 1) != 0;
        }
        /// <summary>추가 정보 읽기: ZIP64 크기 · 유닉스 시각 · UTF-8 이름 · AES. 나머지는 고칠 때 옮기게 모아 둠. 반환 = UTF-8 이름 (없으면 null)</summary>
        static string Extra(ZEntry z, byte[] b, int x, int xe, byte[] raw)
        {
            string name = null; MemoryStream rest = null; DateTime nt = default;
            while (x + 4 <= xe)
            {
                int id = BitConverter.ToUInt16(b, x), sz = BitConverter.ToUInt16(b, x + 2), q = x + 4, qe = q + sz; if (qe > xe) break;
                if (id == 1)
                {
                    if (z.USize == 0xFFFFFFFF && q + 8 <= qe) { z.USize = BitConverter.ToInt64(b, q); q += 8; }
                    if (z.CSize == 0xFFFFFFFF && q + 8 <= qe) { z.CSize = BitConverter.ToInt64(b, q); q += 8; }
                    if (z.Offset == 0xFFFFFFFF && q + 8 <= qe) z.Offset = BitConverter.ToInt64(b, q);
                }
                else if (id == 0x5455 && sz >= 5 && (b[q] & 1) != 0) z.Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(BitConverter.ToInt32(b, q + 1)).ToLocalTime();
                else if (id == 0x7075 && sz > 5) { if (BitConverter.ToUInt32(b, q + 1) == Crc32.Update(0, raw, 0, raw.Length)) name = Encoding.UTF8.GetString(b, q + 5, sz - 5); }
                else if (id == 0x9901 && sz >= 7) { z.Ae2 = b[q] == 2; z.Aes = b[q + 4]; z.Real = BitConverter.ToUInt16(b, q + 5) + 1; }
                else if (id == 0x000A && sz >= 32 && b[q + 4] == 1 && b[q + 5] == 0) { long t = BitConverter.ToInt64(b, q + 8); if (t > 0 && t < DateTime.MaxValue.ToFileTimeUtc()) nt = DateTime.FromFileTimeUtc(t).ToLocalTime(); rest = rest ?? new MemoryStream(); rest.Write(b, x, 4 + sz); }   // NTFS 의 정확한 시각
                else if (id != 0x5455) { rest = rest ?? new MemoryStream(); rest.Write(b, x, 4 + sz); }
                x = qe;
            }
            if (nt != default) z.Time = nt; z.USize = Look.Sane(z.USize); z.CSize = Look.Sane(z.CSize); if (rest != null) z.Ext = rest.ToArray(); return name;
        }

        /// <summary>목록이 없거나 깨진 ZIP: 앞에서부터 로컬 헤더를 훑어 항목을 찾음 (list 에 없는 것만 더함)</summary>
        static void Scan(Stream fs, List<ZEntry> list, long end)
        {
            var have = new HashSet<long>(list.Select(z => z.Offset)); var r = new BinaryReader(fs); long at = 0;
            while (at + 30 <= end)
            {
                fs.Position = at; uint sig = r.ReadUInt32();
                if (sig == 0x02014b50 || sig == 0x06054b50 || sig == 0x06064b50) return;
                if (sig != 0x04034b50) { at = Find(fs, at + 1, end, 0, null); if (at < 0) return; continue; }
                fs.Position = at; var h = r.ReadBytes(30); int nl = BitConverter.ToUInt16(h, 26), xl = BitConverter.ToUInt16(h, 28); long data = at + 30 + nl + xl; if (data > end) return;
                var z = new ZEntry { Flags = BitConverter.ToUInt16(h, 6), Method = BitConverter.ToUInt16(h, 8), DosTime = BitConverter.ToUInt16(h, 10), Crc = BitConverter.ToUInt32(h, 14), CSize = BitConverter.ToUInt32(h, 18), USize = BitConverter.ToUInt32(h, 22), Offset = at };
                var nb = r.ReadBytes(nl); var xb = r.ReadBytes(xl); string name = Extra(z, xb, 0, xb.Length, nb); z.Real = z.Real == 0 ? z.Method : z.Real - 1; z.Offset = at; long next;
                if ((z.Flags & 8) != 0 && z.CSize == 0)   // 크기가 내용 뒤에 적힌 항목
                {
                    long d = Find(fs, data, end, data, z); if (d < 0) { z.Cut = true; z.CSize = end - data; next = end; } else next = d;
                }
                else { next = data + z.CSize; if (next > end || next < data) { z.Cut = true; z.CSize = end - data; next = end; } }
                Fill(z, nb, name, BitConverter.ToUInt16(h, 12)); if (z.Name.Length > 0 && have.Add(at)) list.Add(z); at = next;
            }
        }
        /// <summary>z == null: 다음 로컬 헤더의 자리. 아니면 내용(data 부터) 뒤의 크기 레코드를 찾아 z 를 채우고 그 뒤의 자리. 없으면 -1</summary>
        static long Find(Stream fs, long from, long end, long data, ZEntry z)
        {
            var b = new byte[1 << 20]; int keep = 0; fs.Position = from; long pos = from;   // pos = b[0] 의 자리
            while (true)
            {
                int n = fs.Read(b, keep, (int)Math.Min(b.Length - keep, Math.Max(0, end - pos - keep))); int have = keep + n; if (have < 4) return -1;
                for (int i = 0; i + 4 <= have; i++)
                {
                    if (b[i] != 0x50 || b[i + 1] != 0x4B) continue;
                    if (z == null) { if (b[i + 2] == 3 && b[i + 3] == 4 || b[i + 2] == 1 && b[i + 3] == 2) return pos + i; continue; }
                    if (b[i + 2] != 7 || b[i + 3] != 8) continue; if (i + 24 > have && n > 0 && i > 0) { have = i; break; }
                    long len = pos + i - data; if (i + 16 <= keep + n && BitConverter.ToUInt32(b, i + 8) == len) { z.Crc = BitConverter.ToUInt32(b, i + 4); z.CSize = len; z.USize = BitConverter.ToUInt32(b, i + 12); return pos + i + 16; }
                    if (i + 24 <= keep + n && BitConverter.ToInt64(b, i + 8) == len) { z.Crc = BitConverter.ToUInt32(b, i + 4); z.CSize = len; z.USize = BitConverter.ToInt64(b, i + 16); return pos + i + 24; }
                }
                if (n == 0) return -1; int total = keep + n, left = have < total ? total - have : Math.Min(3, total); Buffer.BlockCopy(b, total - left, b, 0, left); pos += total - left; keep = left;
            }
        }

        public static string Unique(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = System.IO.Path.GetDirectoryName(path), name = System.IO.Path.GetFileNameWithoutExtension(path), ext = System.IO.Path.GetExtension(path);
            for (int i = 2; ; i++) { var p = System.IO.Path.Combine(dir, name + " (" + i + ")" + ext); if (!File.Exists(p) && !Directory.Exists(p)) return p; }
        }


        /// <summary>길이가 정해진 읽기 전용 구간</summary>
        sealed class Bounded : Stream
        {
            readonly Stream _s; long _left;
            public Bounded(Stream s, long len) { _s = s; _left = len; }
            public override int Read(byte[] b, int o, int c) { if (_left <= 0) return 0; int n = _s.Read(b, o, (int)Math.Min(c, _left)); _left -= n; return n; }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin so) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }
}
