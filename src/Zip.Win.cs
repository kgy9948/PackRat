// ZIP 엔진의 Windows 반쪽 (나머지는 Zip.cs, 리눅스 판은 linux/Zip.Linux.cs): 파일 모으기 · 안전한 이름 · 풀기 · 암호(AES-256 만들기 · AES 와 옛 ZIP 암호 풀기)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZipNow
{
    public static partial class Zip
    {
        sealed partial class Done { public bool Enc; public int Real; }

        // ── 넣을 것 모으기 (ZIP · tar · 7z 공용) ──
        /// <summary>입력 하나(파일 · 폴더)를 항목 목록으로 (입력의 부모 폴더 기준 상대 경로). 안쪽의 링크 폴더는 따라가지 않고, 그렇다고 알림</summary>
        internal static List<Item> Collect(string raw, OpResult res, CancellationToken ct, Excl excl)
        {
            var list = new List<Item>(); string p = System.IO.Path.GetFullPath(raw).TrimEnd('\\'); if (p.EndsWith(":")) p += "\\";
            string root = System.IO.Path.GetFileName(p); if (root.Length == 0) root = p.Substring(0, 1);   // 드라이브째 (D:\ → D/)
            int kind = Disk.Kind(p);
            if (kind == 0) { res.Errors.Add(raw + ": " + NowKit.I18n.T("찾을 수 없음")); return list; }
            if (kind == 1) { var fi = new FileInfo(Disk.L(p)); list.Add(new Item { Full = fi.FullName, Name = root, Size = fi.Length, Time = fi.LastWriteTime, Attr = fi.Attributes }); return list; }
            var stack = new Stack<KeyValuePair<DirectoryInfo, string>>(); stack.Push(new KeyValuePair<DirectoryInfo, string>(new DirectoryInfo(Disk.L(p)), root));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested(); var at = stack.Pop(); var d = at.Key;
                list.Add(new Item { Full = d.FullName, Name = at.Value + "/", Dir = true, Time = d.LastWriteTime, Attr = d.Attributes });
                FileSystemInfo[] kids;
                try { kids = d.GetFileSystemInfos(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { res.Errors.Add(Disk.S(d.FullName) + ": " + ex.Message); continue; }
                foreach (var k in kids)
                {
                    string rel = at.Value + "/" + k.Name; if (excl != null && excl.Skip(rel)) { res.Left++; continue; }
                    if (k is FileInfo f)
                    {
                        long size; try { size = f.Length; } catch (IOException ex) { res.Errors.Add(Disk.S(k.FullName) + ": " + ex.Message); continue; }
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0 && Disk.IsLink(f.FullName)) try { using (var s = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) size = s.Length; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { res.Errors.Add(Disk.S(k.FullName) + ": " + ex.Message); continue; }
                        list.Add(new Item { Full = f.FullName, Name = rel, Size = size, Time = f.LastWriteTime, Attr = f.Attributes });
                    }
                    else if (k is DirectoryInfo sd)
                    {
                        if ((sd.Attributes & FileAttributes.ReparsePoint) == 0 || !Disk.IsLink(sd.FullName)) { stack.Push(new KeyValuePair<DirectoryInfo, string>(sd, rel)); continue; }
                        list.Add(new Item { Full = sd.FullName, Name = rel + "/", Dir = true, Time = sd.LastWriteTime, Attr = sd.Attributes }); res.Left++; res.Notes.Add(NowKit.I18n.F("{0}: 다른 폴더를 가리키는 링크라 빈 폴더로 넣었습니다 (안의 파일은 넣지 않음)", Disk.S(sd.FullName)));
                    }
                }
            }
            return list;
        }

        /// <summary>이 엔진이 직접 풀 수 있는지. 못 하는 압축 방식은 libarchive 로</summary>
        public static bool CanNative(List<ZEntry> list) => list.All(e => e.IsDir || (e.Real == 0 || e.Real == 8) && (e.Flags & 0x40) == 0 /* AES 의 세기가 이상한 항목도 여기서: 그 항목만 오류로 */);

        static readonly HashSet<string> Device = new HashSet<string>(new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }.Concat("0123456789¹²³".SelectMany(c => new[] { "COM" + c, "LPT" + c })), StringComparer.OrdinalIgnoreCase);
        /// <summary>안전한 대상 경로 (../ · 절대 경로 · 드라이브 문자 막기, Windows 에서 못 쓰는 글자 · 장치 이름 바꾸기, 너무 긴 이름 줄이기)</summary>
        public static string SafeJoin(string dest, string name)
        {
            if (Look.Endless(name)) return null; var parts = Look.Flat(name).Replace('\\', '/').Split('/').Where(s => s.Length > 0 && s != "." && s != "..").Select(s =>
            {
                var c = s.ToCharArray();
                for (int i = 0; i < c.Length; i++) if (c[i] < 32 || "<>:\"|?*".IndexOf(c[i]) >= 0) c[i] = '_';
                var t = new string(c).TrimEnd(' ', '.'); if (t.Length == 0) return "_";
                if (Device.Contains(t.Split('.')[0].TrimEnd(' '))) t = "_" + t;
                if (t.Length > 240)
                {
                    string ext = System.IO.Path.GetExtension(t); if (ext.Length > 20) ext = ""; var raw = Encoding.UTF8.GetBytes(t);
                    int keep = 230 - ext.Length; if (char.IsHighSurrogate(t[keep - 1])) keep--; t = t.Substring(0, keep) + "~" + (Crc32.Update(0, raw, 0, raw.Length) & 0xFFFFFF).ToString("x6") + ext;
                }
                return t;
            }).ToArray();
            if (parts.Length == 0) return null;
            return System.IO.Path.GetFullPath(dest).TrimEnd('\\') + "\\" + string.Join("\\", parts);
        }

        /// <summary>풀기 (항목을 여러 스트림으로 나눠 동시에). only = 고른 항목만 (null = 전부). test = 쓰지 않고 검사만</summary>
        public static OpResult Extract(string path, string dest, List<ZEntry> list, Func<ZEntry, bool> only, Conflict conflict, Prog prog, CancellationToken ct, bool test = false, int threads = 0, string password = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); var res = new OpResult { Output = dest }; list = list ?? List(path);
            var sel = list.Where(e => only == null || only(e)).ToList(); var files = sel.Where(e => !e.IsDir).ToList(); var sink = new Sink(dest, conflict, res, test, path); sink.Room(files);
            long total = Math.Max(1, files.Select(e => e.USize).Total()), done = 0; foreach (var d in sel.Where(e => e.IsDir)) sink.Dir(d);
            var q = new ConcurrentQueue<ZEntry>(files.OrderByDescending(e => e.USize)); threads = threads > 0 ? threads : Threads; Exception fatal = null;
            var workers = Enumerable.Range(0, Math.Max(1, Math.Min(threads, files.Count))).Select(_ => Task.Factory.StartNew(() =>
            {
                var buf = new byte[1 << 20];
                using (var fs = new FileStream(Disk.L(System.IO.Path.GetFullPath(path)), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.RandomAccess))
                {
                    var r = new BinaryReader(fs);
                    while (fatal == null && q.TryDequeue(out var e))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            long Copy(Stream o) => Unpack(fs, r, e, password, buf, o, ct, n => prog?.Invoke(Interlocked.Add(ref done, n), total, e.Name));
                            if (e.IsLink && e.USize > 0 && e.USize < 65536 && !e.Cut) { var ms = new MemoryStream(); long n = Copy(ms); if (test) lock (res) { res.Files++; res.Bytes += n; } else { e.Link = Encoding.UTF8.GetString(ms.ToArray()); sink.Link(e); } }
                            else if (!sink.File_(e, Copy)) Interlocked.Add(ref done, Math.Max(0, e.USize));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { if (Disk.Full(ex)) { fatal = ex; return; } sink.Error(e.Name, ex.GetBaseException().Message); }
                    }
                }
            }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            try { Task.WaitAll(workers); } catch (AggregateException ae) { throw ae.InnerExceptions.FirstOrDefault(x => x is OperationCanceledException) ?? ae.InnerException; }
            if (fatal != null) throw new IOException(NowKit.I18n.F("디스크가 가득 차 멈췄습니다. 파일 {0}개까지 풀었습니다.", res.Files), fatal);
            sink.Finish(sel.Where(e => e.Out != null).GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First().Out)); res.Time = sw.Elapsed; return res;
        }

        /// <summary>항목 하나의 내용을 o 로. 적힌 크기를 넘거나, 크기 · CRC · 서명이 틀리면 예외</summary>
        static long Unpack(Stream fs, BinaryReader r, ZEntry e, string password, byte[] buf, Stream o, CancellationToken ct, Action<int> step)
        {
            if (e.Offset < 0 || e.Offset + 30 > fs.Length) throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)");
            fs.Position = e.Offset; if (r.ReadUInt32() != 0x04034b50) throw new InvalidDataException("로컬 헤더가 손상되었습니다");
            fs.Position = e.Offset + 26; int nl = r.ReadUInt16(), xl = r.ReadUInt16(); fs.Position = e.Offset + 30 + nl + xl;
            Stream raw = new Bounded(fs, e.CSize); AesIn aes = null;
            if (e.Encrypted) { if (string.IsNullOrEmpty(password)) throw new CryptographicException(Wrong); if (e.Method == 99 && (e.Aes < 1 || e.Aes > 3)) throw new InvalidDataException("CRC 오류 (손상)"); raw = e.Method == 99 ? aes = new AesIn(raw, password, e.Aes, e.CSize) : (Stream)new OldCrypt(raw, password, (e.Flags & 8) != 0 ? (byte)(e.DosTime >> 8) : (byte)(e.Crc >> 24)); }
            var src = e.Real == 0 ? raw : new DeflateStream(raw, CompressionMode.Decompress, true); uint crc = 0; long w = 0; int n;
            int Next() { try { return src.Read(buf, 0, buf.Length); } catch (InvalidDataException) when (src != raw) { throw new InvalidDataException("CRC 오류 (손상)"); } }   // 시스템 언어로 나오는 .NET 의 말 대신
            while ((n = Next()) > 0)
            {
                ct.ThrowIfCancellationRequested(); if (!e.Cut && w + n > e.USize) { n = (int)(e.USize - w); if (n > 0) o.Write(buf, 0, n); throw new InvalidDataException("크기가 맞지 않음 (손상)"); }
                crc = Crc32.Update(crc, buf, 0, n); o.Write(buf, 0, n); w += n; step?.Invoke(n);
            }
            if (src != raw) src.Dispose(); if (e.Cut) throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)");
            bool ae2 = e.Method == 99 && e.Ae2;
            if (w != e.USize) throw e.Encrypted && aes == null ? new CryptographicException(Wrong) : (Exception)new InvalidDataException("크기가 맞지 않음 (손상)");
            if (!ae2 && crc != e.Crc) throw e.Encrypted && aes == null ? new CryptographicException(Wrong) : (Exception)new InvalidDataException("CRC 오류 (손상)");
            if (aes != null && !aes.Verify()) throw new InvalidDataException("CRC 오류 (손상)"); return w;
        }

        /// <summary>암호가 맞는지 (가장 작은 암호 항목을 풀어 봄). 암호가 없는 파일이면 true</summary>
        public static bool TryPassword(string path, List<ZEntry> list, string password)
        {
            var e = list.Where(x => x.Encrypted && !x.IsDir).OrderBy(x => x.USize).FirstOrDefault(); if (e == null) return true; if (string.IsNullOrEmpty(password)) return false;
            try { using (var fs = new FileStream(Disk.L(System.IO.Path.GetFullPath(path)), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16)) Unpack(fs, new BinaryReader(fs), e, password, new byte[1 << 16], new Peek(), CancellationToken.None, null); return true; }
            catch (Peeked) { return true; }
            catch (CryptographicException) { return false; }
            catch (InvalidDataException) { return e.Method == 99; }   // 옛 암호는 틀려도 1/256 로 통과해 엉뚱한 내용이 나옴
        }
        sealed class Peeked : Exception { }
        /// <summary>16 MB 까지만 풀어 봄</summary>
        sealed class Peek : Stream
        {
            long _n; public override void Write(byte[] b, int o, int c) { if ((_n += c) > 16 << 20) throw new Peeked(); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => _n; public override long Position { get => _n; set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }

        // ── 암호 걸어 쓰기 (파일마다 동시에) ──
        static partial void Pack(Done d, string password, Level level, Func<string> temp, Action<long> step, CancellationToken ct, ref bool made)
        {
            if (string.IsNullOrEmpty(password)) return; made = true; var it = d.It; bool mem = it.Size <= 64L << 20; Stream dst = mem ? d.Mem = new MemoryStream((int)Math.Min(it.Size / 2 + 1024, 64 << 20)) : File.Create(d.Temp = temp());
            try
            {
                using (var src = Open(it))
                {
                    var buf = new byte[1 << 20]; long rd = 0; int n; d.Enc = true; d.Real = level == Level.Store ? 0 : 8;
                    using (var a = new AesOut(dst, password))
                    {
                        var z = d.Real == 8 ? new DeflateStream(a, level == Level.Fast ? CompressionLevel.Fastest : CompressionLevel.Optimal, true) : (Stream)a;
                        while ((n = Get(src, buf, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); z.Write(buf, 0, n); rd += n; step(n); }
                        if (z != a) z.Dispose();
                    }
                    it.Size = rd; d.Method = 99; d.CSize = dst.Length;
                }
            }
            finally { if (!mem) dst.Dispose(); }
        }
        static partial void ExtraSize(Done d, ref int n) { if (d.Enc) n = 11; }
        static partial void WriteExtra(BinaryWriter w, Done d) { if (!d.Enc) return; w.Write((ushort)0x9901); w.Write((ushort)7); w.Write((ushort)2); w.Write((ushort)0x4541); w.Write((byte)3); w.Write((ushort)d.Real); }   // AE-2 · AES-256

        // ── 암호 ──
        internal const string Wrong = "암호가 필요하거나 틀렸습니다";
        static byte[] Exact(Stream s, int n) { var b = new byte[n]; int at = 0, r; while (at < n && (r = s.Read(b, at, n - at)) > 0) at += r; if (at < n) throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)"); return b; }

        /// <summary>WinZip AES 의 CTR (7-Zip · WinRAR · 반디집 등과 주고받을 수 있음)</summary>
        sealed class Ctr : IDisposable
        {
            readonly Aes _a = Aes.Create(); readonly ICryptoTransform _t; readonly byte[] _in = new byte[1 << 16], _ks = new byte[1 << 16]; int _at; ulong _n = 1;
            public Ctr(byte[] key) { _a.Mode = CipherMode.ECB; _a.Padding = PaddingMode.None; _a.Key = key; _t = _a.CreateEncryptor(); _at = _ks.Length; }
            public unsafe void Xor(byte[] b, int o, int c)
            {
                while (c > 0)
                {
                    if (_at == _ks.Length) { fixed (byte* p = _in) for (int i = 0; i < _in.Length; i += 16) *(ulong*)(p + i) = _n++; _t.TransformBlock(_in, 0, _in.Length, _ks, 0); _at = 0; }
                    int n = Math.Min(c, _ks.Length - _at); fixed (byte* d = &b[o], k = &_ks[_at]) { int j = 0; for (; j + 8 <= n; j += 8) *(ulong*)(d + j) ^= *(ulong*)(k + j); for (; j < n; j++) d[j] ^= k[j]; }
                    _at += n; o += n; c -= n;
                }
            }
            public void Dispose() { _t.Dispose(); _a.Dispose(); }
        }
        static void Keys(byte[] pw, byte[] salt, int klen, out byte[] key, out byte[] mac, out byte[] check) { using (var k = new Rfc2898DeriveBytes(pw, salt, 1000)) { key = k.GetBytes(klen); mac = k.GetBytes(klen); check = k.GetBytes(2); } }

        sealed class AesOut : Stream
        {
            readonly Stream _s; readonly Ctr _c; readonly HMACSHA1 _h; readonly byte[] _b = new byte[1 << 16]; bool _end;
            public AesOut(Stream s, string pw)
            {
                _s = s; var salt = new byte[16]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(salt); Keys(Encoding.UTF8.GetBytes(pw), salt, 32, out var k, out var m, out var v);
                s.Write(salt, 0, 16); s.Write(v, 0, 2); _c = new Ctr(k); _h = new HMACSHA1(m);
            }
            public override void Write(byte[] b, int o, int c) { while (c > 0) { int n = Math.Min(c, _b.Length); Buffer.BlockCopy(b, o, _b, 0, n); _c.Xor(_b, 0, n); _h.TransformBlock(_b, 0, n, null, 0); _s.Write(_b, 0, n); o += n; c -= n; } }
            protected override void Dispose(bool d) { if (d && !_end) { _end = true; _h.TransformFinalBlock(_b, 0, 0); _s.Write(_h.Hash, 0, 10); _c.Dispose(); _h.Dispose(); } }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }
        abstract class In : Stream
        {
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
        sealed class AesIn : In
        {
            readonly Stream _s; readonly Ctr _c; readonly HMACSHA1 _h; long _left;
            public AesIn(Stream s, string pw, int strength, long csize)
            {
                _s = s; int k = 8 + strength * 8; var salt = Exact(s, k / 2); var want = Exact(s, 2); byte[] key = null, mac = null; bool ok = false;
                foreach (var b in Bytes(pw)) { Keys(b, salt, k, out key, out mac, out var v); if (v[0] == want[0] && v[1] == want[1]) { ok = true; break; } }
                if (!ok) throw new CryptographicException(Wrong); _left = csize - salt.Length - 12; _c = new Ctr(key); _h = new HMACSHA1(mac);
            }
            public override int Read(byte[] b, int o, int c) { if (_left <= 0) return 0; int n = _s.Read(b, o, (int)Math.Min(c, _left)); if (n <= 0) return 0; _left -= n; _h.TransformBlock(b, o, n, null, 0); _c.Xor(b, o, n); return n; }
            /// <summary>끝까지 읽고 서명 확인</summary>
            public bool Verify() { var t = new byte[4096]; while (Read(t, 0, t.Length) > 0) { } _h.TransformFinalBlock(t, 0, 0); var want = Exact(_s, 10); return want.SequenceEqual(_h.Hash.Take(10)); }
            protected override void Dispose(bool d) { if (d) { _c.Dispose(); _h.Dispose(); } }
        }
        /// <summary>암호의 바이트: UTF-8 먼저, 한글이 들었으면 한글 Windows 프로그램이 쓰는 CP949 도</summary>
        static IEnumerable<byte[]> Bytes(string pw)
        {
            yield return Encoding.UTF8.GetBytes(pw); if (pw.All(c => c < 128)) yield break; byte[] kr = null;
            try { kr = Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetBytes(pw); } catch (EncoderFallbackException) { }
            if (kr != null) yield return kr;
        }
        /// <summary>옛 ZIP 암호 (읽기만)</summary>
        sealed class OldCrypt : In
        {
            readonly Stream _s; uint _a, _b, _c; static readonly uint[] T = Table(); static uint[] Table() { var t = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; } return t; }
            public OldCrypt(Stream s, string pw, byte check)
            {
                _s = s; var h = Exact(s, 12);
                foreach (var p in Bytes(pw).Reverse()) { _a = 0x12345678; _b = 0x23456789; _c = 0x34567890; foreach (var x in p) Up(x); byte last = 0; foreach (var x in h) last = Dec(x); if (last == check) return; }
                throw new CryptographicException(Wrong);
            }
            void Up(byte x) { _a = T[(_a ^ x) & 0xFF] ^ (_a >> 8); _b = (_b + (_a & 0xFF)) * 134775813 + 1; _c = T[(_c ^ (_b >> 24)) & 0xFF] ^ (_c >> 8); }
            byte Dec(byte x) { uint t = (_c | 2) & 0xFFFF; byte r = (byte)(x ^ (byte)((t * (t ^ 1)) >> 8)); Up(r); return r; }
            public override int Read(byte[] b, int o, int c) { int n = _s.Read(b, o, c); for (int i = 0; i < n; i++) b[o + i] = Dec(b[o + i]); return n; }
        }
    }
}
