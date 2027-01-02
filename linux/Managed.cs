// libarchive 가 없거나 못 여는 것 (암호 걸린 7z · RAR, 여러 권으로 나뉜 RAR, ARJ · ACE) 을 앱에 들어 있는 코드로: SharpCompress(MIT) + .NET 의 tar
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NowKit;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using Sc = SharpCompress.Compressors;

namespace ZipNow
{
    static class Managed
    {
        static readonly (string name, byte[] sig, Func<Stream, Stream> open)[] Filters =
        {
            ("gz", new byte[] { 0x1F, 0x8B }, s => new GZipStream(s, CompressionMode.Decompress)), ("bz2", "BZh"u8.ToArray(), s => new Sc.BZip2.BZip2Stream(s, Sc.CompressionMode.Decompress, true)), ("xz", new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0 }, s => new Sc.Xz.XZStream(s)),
            ("zst", new byte[] { 0x28, 0xB5, 0x2F, 0xFD }, s => new Sc.ZStandard.DecompressionStream(s, 0, true, true)), ("lz", "LZIP"u8.ToArray(), s => new Sc.LZMA.LZipStream(s, Sc.CompressionMode.Decompress)),
        };
        static byte[] Head(string f, int n = 512) { using var s = File.OpenRead(f); var b = new byte[n]; int k = s.ReadAtLeast(b, n, false); return b[..k]; }
        static bool Has(byte[] h, byte[] sig, int at = 0) => h.Length >= at + sig.Length && h.AsSpan(at, sig.Length).SequenceEqual(sig);
        static bool TarHead(byte[] b) { if (b.Length < 512) return false; if (b.All(x => x == 0)) return true; int sum = 0; for (int i = 0; i < 512; i++) sum += i is >= 148 and < 156 ? 32 : b[i]; try { return Convert.ToInt32(Encoding.ASCII.GetString(b, 148, 8).Trim('\0', ' '), 8) == sum; } catch (Exception) { return false; } }

        /// <summary>깨진 파일에서 라이브러리가 내는 온갖 예외(숫자 넘침 · 색인 밖 · 메모리)를 '손상된 파일' 하나로</summary>
        public static void Read(IList<string> parts, string password, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            try { Read_(parts, password, each, ct); } catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException) { throw new IOException(Zip.Wrong); }
            catch (Exception ex) when (ex is not (IOException or InvalidDataException or NotSupportedException or OperationCanceledException or UnauthorizedAccessException or BigException)) { Kit.Log("손상된 압축 파일: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException("지원하지 않는 형식이거나 손상된 압축 파일입니다"); }
        }
        static void Read_(IList<string> parts, string password, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            var h = Head(parts[0]); var filter = Filters.FirstOrDefault(f => Has(h, f.sig));
            if (filter.sig != null || TarHead(h)) { Tar_(parts[0], filter.open == null ? null : s => filter.open(new Dry(s)), each, ct); return; }
            if (Has(h, new byte[] { 0x37, 0x7A, 0xBC, 0xAF }) || Has(h, "Rar!"u8.ToArray())) { Arc_(parts, password, each, ct); return; }
            using var fs = new Dry(File.OpenRead(parts[0])); IReader r; try { r = ReaderFactory.Open(fs, new ReaderOptions { Password = password, ArchiveEncoding = Enc() }); } catch (Exception ex) when (ex is InvalidOperationException or ArchiveException or InvalidFormatException) { throw new NotSupportedException(La.Ok ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Need); }
            using (r) while (r.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); each(Of(r.Entry), o => Pump(r.OpenEntryStream(), o, ct)); }
        }
        /// <summary>끝난 뒤에도 끝없이 읽으려는 것을 막음: 잘린 bzip2 등에서 라이브러리가 끝(0)을 모르고 영원히 도는 것을 오류로</summary>
        internal sealed class Dry : Stream
        {
            readonly Stream _s; int _empty; public Dry(Stream s) { _s = s; } int See(int n) { if (n > 0) _empty = 0; else if (++_empty > 5000) throw new EndOfStreamException(); return n; }
            public override int Read(byte[] b, int o, int c) => c == 0 ? 0 : See(_s.Read(b, o, c)); public override int Read(Span<byte> b) => b.Length == 0 ? 0 : See(_s.Read(b)); public override int ReadByte() { int v = _s.ReadByte(); See(v < 0 ? 0 : 1); return v; }
            public override bool CanRead => true; public override bool CanSeek => _s.CanSeek; public override bool CanWrite => false; public override long Length => _s.Length; public override long Position { get => _s.Position; set => _s.Position = value; } public override void Flush() { }
            public override long Seek(long o, SeekOrigin w) => _s.Seek(o, w); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException(); protected override void Dispose(bool d) { if (d) _s.Dispose(); }
        }
        /// <summary>깨진 압축 줄기의 영어 오류를 알아들을 말로</summary>
        public static string Say(Exception ex) => ex is EndOfStreamException ? "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)" : ex is InvalidDataException && !ex.Message.Any(c => c >= 0xAC00) ? "CRC 오류 (손상)" : Nix.Say(ex);
        internal const string Need = "이 형식을 풀려면 libarchive 가 필요합니다. 배포판의 libarchive (Ubuntu · Debian 은 libarchive13) 꾸러미를 설치하세요.";
        static ArchiveEncoding Enc() => new() { CustomDecoder = (b, at, n, _) => Tar.Text(b.AsSpan(at, n).ToArray()) };
        /// <param name="crc">목록에 적힌 확인 값 (0 = 모름). SharpCompress 는 7z 의 확인 값을 보지 않아 여기서 견줌</param>
        static long Pump(Stream s, Stream o, CancellationToken ct, uint crc = 0) { using (s) { var b = new byte[1 << 18]; long t = 0; int n; uint c = 0; while ((n = s.Read(b, 0, b.Length)) > 0) { ct.ThrowIfCancellationRequested(); if (crc != 0) c = Crc32.Update(c, b, 0, n); o.Write(b, 0, n); t += n; } if (crc != 0 && c != crc) throw new InvalidDataException("CRC 오류 (손상)"); return t; } }

        static void Arc_(IList<string> parts, string password, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            var opt = new ReaderOptions { Password = password, ArchiveEncoding = Enc() }; IArchive a = null;
            try
            {
                a = parts.Count > 1 ? ArchiveFactory.Open(parts.Select(p => new FileInfo(p)), opt) : ArchiveFactory.Open(parts[0], opt); var list = a.Entries.ToList();
                if (a.Type == ArchiveType.SevenZip || a.IsSolid) { using var r = a.ExtractAllEntries(); while (r.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); { uint want = a.Type == ArchiveType.SevenZip ? (uint)r.Entry.Crc : 0; each(Of(r.Entry), o => Pump(r.OpenEntryStream(), o, ct, want)); } } foreach (var e in list.Where(e => e.IsDirectory)) each(Of(e), _ => 0); }
                else foreach (var e in list) { ct.ThrowIfCancellationRequested(); each(Of(e), o => Pump(e.OpenEntryStream(), o, ct)); }
            }
            catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException) { throw new IOException(Zip.Wrong); }
            catch (Exception ex) when (ex is not (IOException or OperationCanceledException or UnauthorizedAccessException or OutOfMemoryException or BigException)) { Kit.Log("SharpCompress: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException(string.IsNullOrEmpty(password) ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Zip.Wrong); }
            finally { a?.Dispose(); }
        }
        static ZEntry Of(IEntry e)
        {
            uint m = e.Attrib is { } x && ((uint)x >> 16 & 0x1FF) != 0 && ((uint)x & 0x8000) != 0 ? (uint)x >> 16 : 0; bool dir = e.IsDirectory; string n = Tar.Clean(Encoding.UTF8.GetBytes((e.Key ?? "").Replace('\\', '/')));
            return new ZEntry { Name = dir && !n.EndsWith('/') ? n + "/" : n, IsDir = dir, USize = Look.Sane(e.Size), CSize = e.CompressedSize > 0 ? e.CompressedSize : -1, Time = e.LastModifiedTime ?? default, Encrypted = e.IsEncrypted && e.Size > 0, Mode = m, Link = string.IsNullOrEmpty(e.LinkTarget) ? null : e.LinkTarget, Eng = 2 };
        }
        /// <summary>7z · rar 의 목록만 (풀지 않고)</summary>
        public static void List(IList<string> parts, string password, List<ZEntry> l, CancellationToken ct)
        {
            var h = Head(parts[0]); if (!Has(h, new byte[] { 0x37, 0x7A, 0xBC, 0xAF }) && !Has(h, "Rar!"u8.ToArray())) { Read(parts, password, (e, _) => l.Add(e), ct); return; }
            try { using var a = parts.Count > 1 ? ArchiveFactory.Open(parts.Select(p => new FileInfo(p)), new ReaderOptions { Password = password, ArchiveEncoding = Enc() }) : ArchiveFactory.Open(parts[0], new ReaderOptions { Password = password, ArchiveEncoding = Enc() }); foreach (var e in a.Entries) l.Add(Of(e)); }
            catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException) { throw new IOException(Zip.Wrong); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not FileNotFoundException and not UnauthorizedAccessException) { Kit.Log("SharpCompress: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException(string.IsNullOrEmpty(password) ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Zip.Wrong); }
        }

        // ── tar.* 읽기 ──
        static void Tar_(string path, Func<Stream, Stream> open, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            using var fs = Parts.Open(path, FileOptions.SequentialScan); using var s = new Peek(open == null ? fs : Has(Head(path, 2), new byte[] { 0x1F, 0x8B }) ? new GzIn(path) : new Safe(() => open(fs))); var fi = new FileInfo(path);
            if (!TarHead(s.Head)) { if (TarName(path)) throw new InvalidDataException("압축 파일이 손상되었습니다 (안의 tar 를 읽을 수 없음)"); each(new ZEntry { Name = Path.GetFileNameWithoutExtension(path), Time = fi.LastWriteTime, CSize = fi.Length, Eng = 2 }, o => Pump(s, o, ct)); return; }
            using var t = new TarReader(s, true); TarEntry e;
            try
            {
                while ((e = t.GetNextEntry()) != null)
                {
                    ct.ThrowIfCancellationRequested(); if (e.EntryType is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue; uint k = e.EntryType switch { TarEntryType.Directory or TarEntryType.DirectoryList => St.Dir, TarEntryType.SymbolicLink => St.Lnk, TarEntryType.CharacterDevice => 0x2000, TarEntryType.BlockDevice => 0x6000, TarEntryType.Fifo => 0x1000, _ => St.Reg };
                    string n = Tar.Clean(Encoding.UTF8.GetBytes(e.Name)); each(new ZEntry { Name = k == St.Dir && !n.EndsWith('/') ? n + "/" : n, IsDir = k == St.Dir, Mode = (uint)e.Mode & 0xFFF | k, USize = k == St.Reg && e.EntryType != TarEntryType.HardLink ? Look.Sane(e.Length) : 0, CSize = -1, Time = e.ModificationTime.LocalDateTime, Hard = e.EntryType == TarEntryType.HardLink, Link = e.EntryType == TarEntryType.HardLink ? Tar.Clean(Encoding.UTF8.GetBytes(e.LinkName)) : k == St.Lnk ? e.LinkName : null, Uid = e.Uid, Gid = e.Gid, Eng = 2 }, o => e.DataStream == null ? 0 : Pump(e.DataStream, o, ct));
                }
            }
            catch (EndOfStreamException) { throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)"); }
            var rest = new byte[1 << 16]; while (s.Read(rest, 0, rest.Length) > 0) ct.ThrowIfCancellationRequested();   // 끝의 확인 값(gzip 의 CRC 등)까지 보게 마저 읽음
        }
        /// <summary>이름으로는 tar 인데 안이 tar 가 아니면 깨진 것: 푼 덩어리를 멀쩡한 파일처럼 내놓지 않음</summary>
        static bool TarName(string p) => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p), @"\.(tar\.[a-z0-9]+|tgz|tbz2?|txz|tzst|tlz)(\.[0-9a-f]{8}\.part|\.\d{3})?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        /// <summary>깨진 내용에서 나는 온갖 예외(배열 범위 등)를 '손상' 하나로</summary>
        internal sealed class Safe : Stream
        {
            readonly Stream _s; public Safe(Func<Stream> open) { _s = Do(open); }
            static T Do<T>(Func<T> f) { try { return f(); } catch (Exception ex) when (ex is not (IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or OutOfMemoryException or NotSupportedException or System.Security.Cryptography.CryptographicException)) { Kit.Log("손상: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException(ex.Message.Contains("unexpected", StringComparison.OrdinalIgnoreCase) ? "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)" : "CRC 오류 (손상)"); } }
            public override int Read(byte[] b, int o, int c) => Do(() => _s.Read(b, o, c)); protected override void Dispose(bool d) { if (d) try { _s.Dispose(); } catch (Exception ex) when (ex is not OutOfMemoryException) { } }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
        /// <summary>앞 512바이트를 미리 보고 다시 처음부터 읽게</summary>
        sealed class Peek : Stream
        {
            readonly Stream _s; public readonly byte[] Head; int _at; public Peek(Stream s) { _s = s; var b = new byte[512]; int n = s.ReadAtLeast(b, 512, false); Head = b[..n]; }
            public override int Read(byte[] b, int o, int c) { if (_at < Head.Length) { int n = Math.Min(c, Head.Length - _at); Buffer.BlockCopy(Head, _at, b, o, n); _at += n; return n; } return _s.Read(b, o, c); }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); } protected override void Dispose(bool d) { if (d) _s.Dispose(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }

        // ── tar.* 만들기 ──
        /// <summary>확인 값(checksum)을 넣어, 나중에 깨진 것을 알아챌 수 있게 (배포판의 옛 libarchive 는 넣지 않음)</summary>
        static Stream Zstd(Stream o, Plan p) { int level = p.Level; var z = new Sc.ZStandard.CompressionStream(o, p.Zstd > 0 ? p.Zstd : level <= 1 ? 1 : level >= 9 ? 19 : level * 2, 0, true); if (p.Long) { z.SetParameter(Sc.ZStandard.Unsafe.ZSTD_cParameter.ZSTD_c_enableLongDistanceMatching, 1); z.SetParameter(Sc.ZStandard.Unsafe.ZSTD_cParameter.ZSTD_c_windowLog, 27); } z.SetParameter(Sc.ZStandard.Unsafe.ZSTD_cParameter.ZSTD_c_checksumFlag, 1); if (p.Zs > 1) z.SetParameter(Sc.ZStandard.Unsafe.ZSTD_cParameter.ZSTD_c_nbWorkers, p.Zs); return z; }
        public static void Write(string file, List<Zip.Src> items, string ext, Plan plan, OpResult res, Action<long, string> step, CancellationToken ct)
        {
            int level = plan.Level;
            using var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20); Stream z = ext switch { ".tar.gz" => new ParGzip(fs, level, plan.Cores, ct), ".tar.bz2" => new ParBz2(fs, plan.Cores, ct), ".tar.zst" => Zstd(fs, plan), _ => fs };
            using (var t = new TarWriter(z, TarEntryFormat.Pax, true))
            {
                var seen = new Dictionary<(long, ulong), string>();
                foreach (var it in items)
                {
                    ct.ThrowIfCancellationRequested(); FileStream f = null; if (it.St.IsReg) try { f = new FileStream(it.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { res.Errors.Add(it.Full + ": " + Nix.Say(ex)); res.Skipped++; continue; }
                    using (f)
                    {
                        string hard = null; if (it.St.IsReg && it.St.Links > 1 && it.St.Ino != 0 && !seen.TryGetValue((it.St.Dev, it.St.Ino), out hard)) seen[(it.St.Dev, it.St.Ino)] = it.Rel;
                        var e = new PaxTarEntry(it.St.IsDir ? TarEntryType.Directory : it.Link != null ? TarEntryType.SymbolicLink : hard != null ? TarEntryType.HardLink : TarEntryType.RegularFile, it.Rel) { Mode = (UnixFileMode)(it.St.Mode & 0xFFF), ModificationTime = it.St.Time }; if (it.Link != null) e.LinkName = it.Link; else if (hard != null) e.LinkName = hard; if (Kit.IsAdmin) { e.Uid = (int)it.St.Uid; e.Gid = (int)it.St.Gid; }
                        long size = 0; if (f != null && hard == null) e.DataStream = new Fixed(f, size = f.Length, n => step(n, it.Rel), ct, () => res.Errors.Add(it.Full + ": 압축하는 동안 파일이 줄어들었습니다")); t.WriteEntry(e); if (!it.St.IsDir) { res.Files++; res.Bytes += size; }
                    }
                }
            }
            if (z != fs) z.Dispose(); fs.Flush(true);
        }
        /// <summary>길이를 약속한 만큼 꼭 채워 읽히는 파일 (압축하는 동안 늘거나 줄어도)</summary>
        sealed class Fixed : Stream
        {
            readonly Stream _s; readonly long _len; long _at; readonly Action<long> _step; readonly CancellationToken _ct; readonly Action _short; bool _said; public Fixed(Stream s, long len, Action<long> step, CancellationToken ct, Action sh) { _s = s; _len = len; _step = step; _ct = ct; _short = sh; }
            public override int Read(byte[] b, int o, int c) { _ct.ThrowIfCancellationRequested(); c = (int)Math.Min(c, _len - _at); if (c <= 0) return 0; int n = _s.Read(b, o, c); if (n == 0) { Array.Clear(b, o, c); n = c; if (!_said) { _said = true; _short(); } } _at += n; _step(n); return n; }
            public override bool CanRead => true; public override bool CanSeek => true; public override bool CanWrite => false; public override long Length => _len; public override long Position { get => _at; set { if (value != _at) { _s.Position = value; _at = value; } } }
            public override void Flush() { } public override long Seek(long o, SeekOrigin w) => Position = w == SeekOrigin.Begin ? o : w == SeekOrigin.Current ? _at + o : _len + o; public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
        /// <summary>여러 코어로 만드는 bzip2: 900 KB 조각마다 따로 된 bzip2 줄기를 이어 씀 (pbzip2 와 같은 방식, 어느 bzip2 로도 풀림)</summary>
        sealed class ParBz2 : Stream
        {
            const int Block = 900_000 - 32; readonly Stream _o; readonly int _max; readonly CancellationToken _ct; readonly Queue<Task<byte[]>> _q = new(); byte[] _b = new byte[Block]; int _n; bool _end;
            public ParBz2(Stream o, int threads, CancellationToken ct) { _o = o; _max = threads + 2; _ct = ct; }
            public override void Write(byte[] b, int o, int c) => Write(b.AsSpan(o, c));
            public override void Write(ReadOnlySpan<byte> s) { while (s.Length > 0) { int n = Math.Min(s.Length, Block - _n); s[..n].CopyTo(_b.AsSpan(_n)); _n += n; s = s[n..]; if (_n == Block) Send(); } }
            void Send() { if (_n == 0) return; var b = _b; int n = _n; _b = new byte[Block]; _n = 0; _q.Enqueue(Task.Run(() => { var m = new MemoryStream(n / 2 + 64); using (var z = new Sc.BZip2.BZip2Stream(m, Sc.CompressionMode.Compress, false)) z.Write(b, 0, n); return m.ToArray(); }, _ct)); while (_q.Count >= _max) Take(); }
            void Take() { var m = _q.Dequeue().GetAwaiter().GetResult(); _ct.ThrowIfCancellationRequested(); _o.Write(m); }
            protected override void Dispose(bool d) { if (!d || _end) return; _end = true; if (_ct.IsCancellationRequested) return; Send(); while (_q.Count > 0) Take(); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }
        /// <summary>여러 코어로 만드는 gzip: 1 MB 조각을 따로 압축해 한 줄기로 이음 (어느 gzip 으로도 풀림)</summary>
        sealed class ParGzip : Stream
        {
            readonly Stream _o; readonly CompressionLevel _lv; readonly int _max; readonly CancellationToken _ct; readonly Queue<Task<MemoryStream>> _q = new(); byte[] _b = new byte[1 << 20]; int _n; uint _crc, _len; bool _end; readonly int _tight; byte[] _tail = [];
            public ParGzip(Stream o, int level, int threads, CancellationToken ct) { _o = o; _ct = ct; _max = threads + 2; _tight = level >= 6 ? level >= 9 ? 2 : 1 : level is 1 or 2 ? 3 : 0; _lv = level <= 0 ? CompressionLevel.NoCompression : level <= 2 ? CompressionLevel.Fastest : level >= 9 ? CompressionLevel.SmallestSize : CompressionLevel.Optimal; o.Write(new byte[] { 0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 3 }); }
            public override void Write(byte[] b, int o, int c) { while (c > 0) { int n = Math.Min(c, _b.Length - _n); Buffer.BlockCopy(b, o, _b, _n, n); _n += n; o += n; c -= n; if (_n == _b.Length) Send(); } }
            public override void Write(ReadOnlySpan<byte> s) { while (s.Length > 0) { int n = Math.Min(s.Length, _b.Length - _n); s[..n].CopyTo(_b.AsSpan(_n)); _n += n; s = s[n..]; if (_n == _b.Length) Send(); } }
            void Send() { if (_n == 0) return; var b = _b; int n = _n; _crc = Crc32.Update(_crc, b, 0, n); _len += (uint)n; _b = new byte[1 << 20]; _n = 0; if (_tight > 0) { var was = _tail; _tail = b[Math.Max(0, n - Squeeze.Win)..n]; _q.Enqueue(Task.Run(() => { var m = new MemoryStream(n / 2 + 64); var tail = was; for (int at = 0; at < n; at += Squeeze.Chunk) { int k = Math.Min(Squeeze.Chunk, n - at); var x = new byte[tail.Length + k]; tail.CopyTo(x, 0); Buffer.BlockCopy(b, at, x, tail.Length, k); m.Write(Squeeze.Pack(x, tail.Length, k, false, _tight % 3)); tail = x[Math.Max(0, x.Length - Squeeze.Win)..]; } return m; }, _ct)); while (_q.Count >= _max) Take(); return; } _q.Enqueue(Task.Run(() => { var m = new MemoryStream(n / 2 + 64); long cut; using (var z = new DeflateStream(m, _lv, true)) { z.Write(b, 0, n); z.Flush(); cut = m.Length; } m.SetLength(cut); return m; }, _ct)); while (_q.Count >= _max) Take(); }
            // DeflateStream 을 닫을 때 붙는 끝 표시는 버리고 Flush 까지(바이트 경계)만 씀
            void Take() { var m = _q.Dequeue().GetAwaiter().GetResult(); _ct.ThrowIfCancellationRequested(); m.WriteTo(_o); }
            protected override void Dispose(bool d) { if (!d || _end) return; _end = true; if (_ct.IsCancellationRequested) return; Send(); while (_q.Count > 0) Take(); _o.Write(new byte[] { 3, 0 }); _o.Write(BitConverter.GetBytes(_crc)); _o.Write(BitConverter.GetBytes(_len)); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }
    }
}
