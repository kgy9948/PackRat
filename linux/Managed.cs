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

        public static void Read(IList<string> parts, string password, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            var h = Head(parts[0]); var filter = Filters.FirstOrDefault(f => Has(h, f.sig));
            if (filter.sig != null || TarHead(h)) { Tar_(parts[0], filter.open, each, ct); return; }
            if (Has(h, new byte[] { 0x37, 0x7A, 0xBC, 0xAF }) || Has(h, "Rar!"u8.ToArray())) { Arc_(parts, password, each, ct); return; }
            using var fs = File.OpenRead(parts[0]); IReader r; try { r = ReaderFactory.Open(fs, new ReaderOptions { Password = password, ArchiveEncoding = Enc() }); } catch (Exception ex) when (ex is InvalidOperationException or ArchiveException or InvalidFormatException) { throw new NotSupportedException(La.Ok ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Need); }
            using (r) while (r.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); each(Of(r.Entry), o => Pump(r.OpenEntryStream(), o, ct)); }
        }
        internal const string Need = "이 형식을 풀려면 libarchive 가 필요합니다. 배포판의 libarchive (Ubuntu · Debian 은 libarchive13) 꾸러미를 설치하세요.";
        static ArchiveEncoding Enc() => new() { CustomDecoder = (b, at, n, _) => Tar.Text(b.AsSpan(at, n).ToArray()) };
        static long Pump(Stream s, Stream o, CancellationToken ct) { using (s) { var b = new byte[1 << 18]; long t = 0; int n; while ((n = s.Read(b, 0, b.Length)) > 0) { ct.ThrowIfCancellationRequested(); o.Write(b, 0, n); t += n; } return t; } }

        static void Arc_(IList<string> parts, string password, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            var opt = new ReaderOptions { Password = password, ArchiveEncoding = Enc() }; IArchive a = null;
            try
            {
                a = parts.Count > 1 ? ArchiveFactory.Open(parts.Select(p => new FileInfo(p)), opt) : ArchiveFactory.Open(parts[0], opt); var list = a.Entries.ToList();
                if (a.Type == ArchiveType.SevenZip || a.IsSolid) { using var r = a.ExtractAllEntries(); while (r.MoveToNextEntry()) { ct.ThrowIfCancellationRequested(); each(Of(r.Entry), o => Pump(r.OpenEntryStream(), o, ct)); } foreach (var e in list.Where(e => e.IsDirectory)) each(Of(e), _ => 0); }
                else foreach (var e in list) { ct.ThrowIfCancellationRequested(); each(Of(e), o => Pump(e.OpenEntryStream(), o, ct)); }
            }
            catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException) { throw new IOException(Zip.Wrong); }
            catch (Exception ex) when (ex is not (IOException or OperationCanceledException or UnauthorizedAccessException or OutOfMemoryException)) { Kit.Log("SharpCompress: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException(string.IsNullOrEmpty(password) ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Zip.Wrong); }
            finally { a?.Dispose(); }
        }
        static ZEntry Of(IEntry e)
        {
            uint m = e.Attrib is { } x && ((uint)x >> 16 & 0x1FF) != 0 && ((uint)x & 0x8000) != 0 ? (uint)x >> 16 : 0; bool dir = e.IsDirectory; string n = Tar.Clean(Encoding.UTF8.GetBytes((e.Key ?? "").Replace('\\', '/')));
            return new ZEntry { Name = dir && !n.EndsWith('/') ? n + "/" : n, IsDir = dir, USize = e.Size, CSize = e.CompressedSize > 0 ? e.CompressedSize : -1, Time = e.LastModifiedTime ?? default, Encrypted = e.IsEncrypted, Mode = m, Link = string.IsNullOrEmpty(e.LinkTarget) ? null : e.LinkTarget, Eng = 2 };
        }
        /// <summary>7z · rar 의 목록만 (풀지 않고)</summary>
        public static List<ZEntry> List(IList<string> parts, string password, CancellationToken ct)
        {
            var h = Head(parts[0]); if (!Has(h, new byte[] { 0x37, 0x7A, 0xBC, 0xAF }) && !Has(h, "Rar!"u8.ToArray())) { var l = new List<ZEntry>(); Read(parts, password, (e, _) => l.Add(e), ct); return l; }
            try { using var a = parts.Count > 1 ? ArchiveFactory.Open(parts.Select(p => new FileInfo(p)), new ReaderOptions { Password = password, ArchiveEncoding = Enc() }) : ArchiveFactory.Open(parts[0], new ReaderOptions { Password = password, ArchiveEncoding = Enc() }); return a.Entries.Select(Of).ToList(); }
            catch (Exception ex) when (ex is SharpCompress.Common.CryptographicException or System.Security.Cryptography.CryptographicException) { throw new IOException(Zip.Wrong); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not FileNotFoundException and not UnauthorizedAccessException) { Kit.Log("SharpCompress: " + ex.GetType().Name + " " + ex.Message); throw new InvalidDataException(string.IsNullOrEmpty(password) ? "지원하지 않는 형식이거나 손상된 압축 파일입니다" : Zip.Wrong); }
        }

        // ── tar.* 읽기 ──
        static void Tar_(string path, Func<Stream, Stream> open, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan); using var s = new Peek(open == null ? fs : open(fs)); var fi = new FileInfo(path);
            if (!TarHead(s.Head)) { each(new ZEntry { Name = Path.GetFileNameWithoutExtension(path), Time = fi.LastWriteTime, CSize = fi.Length, Eng = 2 }, o => Pump(s, o, ct)); return; }
            using var t = new TarReader(s, true); TarEntry e;
            try
            {
                while ((e = t.GetNextEntry()) != null)
                {
                    ct.ThrowIfCancellationRequested(); if (e.EntryType is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue; uint k = e.EntryType switch { TarEntryType.Directory or TarEntryType.DirectoryList => St.Dir, TarEntryType.SymbolicLink => St.Lnk, TarEntryType.CharacterDevice => 0x2000, TarEntryType.BlockDevice => 0x6000, TarEntryType.Fifo => 0x1000, _ => St.Reg };
                    string n = Tar.Clean(Encoding.UTF8.GetBytes(e.Name)); each(new ZEntry { Name = k == St.Dir && !n.EndsWith('/') ? n + "/" : n, IsDir = k == St.Dir, Mode = (uint)e.Mode & 0xFFF | k, USize = k == St.Reg && e.EntryType != TarEntryType.HardLink ? e.Length : 0, CSize = -1, Time = e.ModificationTime.LocalDateTime, Hard = e.EntryType == TarEntryType.HardLink, Link = e.EntryType == TarEntryType.HardLink ? Tar.Clean(Encoding.UTF8.GetBytes(e.LinkName)) : k == St.Lnk ? e.LinkName : null, Eng = 2 }, o => e.DataStream == null ? 0 : Pump(e.DataStream, o, ct));
                }
            }
            catch (EndOfStreamException) { throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)"); }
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
        public static void Write(string file, List<Zip.Src> items, string ext, int level, OpResult res, Action<long, string> step, CancellationToken ct)
        {
            using var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20); Stream z = ext switch { ".tar.gz" => new ParGzip(fs, level, Zip.Threads, ct), ".tar.bz2" => new ParBz2(fs, Zip.Threads, ct), ".tar.zst" => new Sc.ZStandard.CompressionStream(fs, level <= 1 ? 1 : level >= 9 ? 19 : level * 2, 0, true), _ => fs };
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
            readonly Stream _o; readonly CompressionLevel _lv; readonly int _max; readonly CancellationToken _ct; readonly Queue<Task<MemoryStream>> _q = new(); byte[] _b = new byte[1 << 20]; int _n; uint _crc, _len; bool _end;
            public ParGzip(Stream o, int level, int threads, CancellationToken ct) { _o = o; _ct = ct; _max = threads + 2; _lv = level <= 0 ? CompressionLevel.NoCompression : level <= 2 ? CompressionLevel.Fastest : level >= 9 ? CompressionLevel.SmallestSize : CompressionLevel.Optimal; o.Write(new byte[] { 0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 3 }); }
            public override void Write(byte[] b, int o, int c) { while (c > 0) { int n = Math.Min(c, _b.Length - _n); Buffer.BlockCopy(b, o, _b, _n, n); _n += n; o += n; c -= n; if (_n == _b.Length) Send(); } }
            public override void Write(ReadOnlySpan<byte> s) { while (s.Length > 0) { int n = Math.Min(s.Length, _b.Length - _n); s[..n].CopyTo(_b.AsSpan(_n)); _n += n; s = s[n..]; if (_n == _b.Length) Send(); } }
            void Send() { if (_n == 0) return; var b = _b; int n = _n; _crc = Crc32.Update(_crc, b, 0, n); _len += (uint)n; _b = new byte[1 << 20]; _n = 0; _q.Enqueue(Task.Run(() => { var m = new MemoryStream(n / 2 + 64); long cut; using (var z = new DeflateStream(m, _lv, true)) { z.Write(b, 0, n); z.Flush(); cut = m.Length; } m.SetLength(cut); return m; }, _ct)); while (_q.Count >= _max) Take(); }
            // DeflateStream 을 닫을 때 붙는 끝 표시는 버리고 Flush 까지(바이트 경계)만 씀
            void Take() { var m = _q.Dequeue().GetAwaiter().GetResult(); _ct.ThrowIfCancellationRequested(); m.WriteTo(_o); }
            protected override void Dispose(bool d) { if (!d || _end) return; _end = true; if (_ct.IsCancellationRequested) return; Send(); while (_q.Count > 0) Take(); _o.Write(new byte[] { 3, 0 }); _o.Write(BitConverter.GetBytes(_crc)); _o.Write(BitConverter.GetBytes(_len)); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }
    }
}
