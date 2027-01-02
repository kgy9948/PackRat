// ZIP 엔진의 리눅스 반쪽 (나머지는 ../src/Zip.cs): 권한 · 심볼릭 링크 · AES-256 암호 · Deflate64 · bzip2 · LZMA · xz · zstd · PPMd 를 직접, 모두 여러 코어로
using NowKit;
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
using Sc = SharpCompress.Compressors;

namespace ZipNow
{
    public static partial class Zip
    {
        static Zip() { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }   // CP949 이름
        internal sealed partial class Item { public uint Mode; public byte[] Data; }
        sealed partial class Done { public bool Enc; public int Real; }

        // ── 넣을 것 모으기 (ZIP · tar · 7z 공용) ──
        internal sealed class Src { public string Full, Rel; public St St; public string Link; public bool Renamed; }
        /// <summary>파일 · 폴더 · 심볼릭 링크. 직접 고른 것이 링크면 가리키는 곳을, 안쪽의 링크는 링크 그대로. 소켓 · 장치는 건너뜀</summary>
        internal static List<Src> Walk(IEnumerable<string> inputs, List<string> errors, CancellationToken ct, Excl excl)
        {
            var list = new List<Src>();
            foreach (var raw in inputs)
            {
                string p = NoSlash(System.IO.Path.GetFullPath(raw)); if (p.Length == 0) p = "/"; string baseDir = NoSlash(System.IO.Path.GetDirectoryName(p) ?? ""); if (Nix.Stat(p, true) is not { } st) { errors.Add(raw + ": 찾을 수 없음"); continue; }
                var stack = new Stack<(string, St)>(); void Add(string full, St s)
                {
                    string rel = full.Substring(baseDir.Length).TrimStart(System.IO.Path.DirectorySeparatorChar); if (System.IO.Path.DirectorySeparatorChar != '/') rel = rel.Replace(System.IO.Path.DirectorySeparatorChar, '/');
                    if (s.IsDir) list.Add(new Src { Full = full, Rel = rel + "/", St = s }); else if (s.IsReg) list.Add(new Src { Full = full, Rel = rel, St = s }); else if (s.IsLink) list.Add(new Src { Full = full, Rel = rel, St = s, Link = new FileInfo(full).LinkTarget ?? "" }); else errors.Add(full + ": 소켓 · 장치 파일이라 건너뜀");
                }
                // 폴더 바로 뒤에 그 안의 것이 오게 (GNU tar 는 폴더를 벗어나면 그 폴더의 시간을 되돌려 놓으므로, 나중에 또 들어가면 시간이 바뀜)
                stack.Push((p, st));
                while (stack.Count > 0)
                {
                    ct.ThrowIfCancellationRequested(); var (d, now) = stack.Pop(); Add(d, now); if (!now.IsDir) continue; string[] kids; try { kids = Directory.GetFileSystemEntries(d); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(d + ": " + Nix.Say(ex)); continue; }
                    Array.Sort(kids, (a, b) => string.CompareOrdinal(b, a)); foreach (var k in kids) { if (excl != null && excl.Skip(k.Substring(baseDir.Length).Replace(System.IO.Path.DirectorySeparatorChar, '/').TrimStart('/'))) continue; if (Nix.Stat(k) is { } s) stack.Push((k, s)); else errors.Add(k + ": 찾을 수 없음"); }
                }
            }
            return list;
        }
        /// <summary>서로 다른 폴더에서 고른 같은 이름은 (2) 를 붙여 모두 넣고, 만들 파일 자신은 뺌 (tar · 7z. ZIP 은 Gather)</summary>
        internal static List<Src> WalkAll(IEnumerable<string> inputs, string output, OpResult res, CancellationToken ct, Excl excl)
        {
            var all = new List<Src>(); var roots = new HashSet<string>(Names);
            foreach (var p in inputs.Select(x => { var f = NoSlash(System.IO.Path.GetFullPath(x)); return f.Length == 0 ? "/" : f; }).Distinct(Names))
            {
                var l = Walk(new[] { p }, res.Errors, ct, excl); if (l.Count == 0) continue; string root = l[0].Rel.TrimEnd('/'), now = root;
                if (!roots.Add(root)) { string ext = l[0].St.IsDir ? "" : System.IO.Path.GetExtension(root), stem = root.Substring(0, root.Length - ext.Length); for (int i = 2; !roots.Add(now = stem + " (" + i + ")" + ext); i++) { } foreach (var it in l) { it.Rel = now + it.Rel.Substring(root.Length); it.Renamed = true; } res.Notes.Add(NowKit.I18n.F("{0}: 같은 이름이 또 있어 '{1}' (으)로 넣었습니다", p, now)); }
                foreach (var it in l) if (it.Full == output) { res.Left++; res.Notes.Add(NowKit.I18n.F("{0}: 만들고 있는 압축 파일 자신이라 뺐습니다", it.Full)); } else all.Add(it);
            }
            return all;
        }
        internal static List<Item> Collect(string input, OpResult res, CancellationToken ct, Excl excl) => Walk(new[] { input }, res.Errors, ct, excl).Select(s => new Item
        {
            Full = s.Full, Name = s.Rel, Dir = s.St.IsDir, Time = s.St.Time, Mode = s.St.Mode, Attr = s.St.IsDir ? FileAttributes.Directory : (s.St.Mode & 0x92) == 0 ? FileAttributes.ReadOnly : FileAttributes.Normal,
            Data = s.Link == null ? null : Encoding.UTF8.GetBytes(s.Link), Size = s.Link != null ? Encoding.UTF8.GetByteCount(s.Link) : s.St.IsDir ? 0 : s.St.Size,
        }).ToList();

        // ── 쓰기 ──
        static partial void Pack(Done d, string password, Level level, Func<string> temp, Action<long> step, CancellationToken ct, ref bool made)
        {
            if (Labs.On("quiet")) Nix.LowerThread(); var it = d.It; if (it.Data == null && string.IsNullOrEmpty(password)) return; made = true;
            if (string.IsNullOrEmpty(password)) { d.Mem = new MemoryStream(it.Data); d.Crc = Crc32.Update(0, it.Data, 0, it.Data.Length); d.CSize = it.Data.Length; return; }
            bool mem = it.Size <= 64L << 20; Stream dst = mem ? d.Mem = new MemoryStream((int)Math.Min(it.Size / 2 + 1024, 64 << 20)) : File.Create(d.Temp = temp());
            try
            {
                using var src = it.Data != null ? (Stream)new MemoryStream(it.Data) : Open(it);
                var buf = new byte[1 << 20]; long rd = 0; int n; d.Enc = true; d.Real = level == Level.Store || it.Data != null ? 0 : 8;
                using (var a = new AesOut(dst, password))
                {
                    var z = d.Real == 8 ? Deflater(a, level, it.Size, new SemaphoreSlim(1), 1, ct) : (Stream)a;
                    while ((n = Get(src, buf, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); z.Write(buf, 0, n); rd += n; if (it.Data == null) step(n); } (z as Line)?.Finish(); if (z != a) z.Dispose();
                }
                it.Size = rd; d.Method = 99; d.CSize = dst.Length;
            }
            finally { if (!mem) dst.Dispose(); }
        }
        static partial void ExtraSize(Done d, ref int n) { if (d.Enc) n = 11; }
        static partial void WriteExtra(BinaryWriter w, Done d) { if (!d.Enc) return; w.Write((ushort)0x9901); w.Write((ushort)7); w.Write((ushort)2); w.Write((ushort)0x4541); w.Write((byte)3); w.Write((ushort)d.Real); }   // AE-2 · AES-256
        static partial void HostAttr(Done d, ref int host, ref uint attr) { uint m = d.It.Mode; if (m == 0) return; host = 0x0300; attr |= m << 16; }

        // ── 읽기 ──
        static partial void ReadMore(ZEntry z, byte[] cd, int p)
        {
            int host = cd[p + 5], nl = BitConverter.ToUInt16(cd, p + 28), xl = BitConverter.ToUInt16(cd, p + 30), x = p + 46 + nl, e = Math.Min(cd.Length, x + xl);
            if (host is 3 or 19) { z.Mode = z.Attr >> 16; if ((z.Mode & St.Fmt) == St.Dir) z.IsDir = true; else if (z.IsDir && !z.Name.EndsWith('/')) z.IsDir = false; if (z.Name.Contains('/') && Array.IndexOf(cd, (byte)0x5C, p + 46, nl) >= 0) { var nb = new byte[nl]; Array.Copy(cd, p + 46, nb, 0, nl); z.Name = Name(nb, (z.Flags & 0x800) != 0); } }
            z.Name = Hangul.Compose(z.Name); if (z.IsDir && !z.Name.EndsWith('/')) z.Name += "/"; z.Real = z.Method; z.DosTime = BitConverter.ToUInt16(cd, p + 12);
            for (; x + 4 <= e; x += 4 + BitConverter.ToUInt16(cd, x + 2)) if (BitConverter.ToUInt16(cd, x) == 0x9901 && x + 11 <= e) { z.Ae2 = cd[x + 4] == 2; z.Aes = cd[x + 8]; z.Real = BitConverter.ToUInt16(cd, x + 9); }
        }

        /// <summary>이 엔진이 직접 풀 수 있는지. 못 하는 것(옛 압축 방식 · 인증서 암호)은 libarchive 로</summary>
        /// <remarks>모르는 방식은 그 항목만 오류로. 아주 옛 방식(Shrink · Reduce · Implode)이 든 것만 넘기고, 그때도 넘겨받는 쪽이 깨진 데이터에서 영원히 도는 방식이 섞였으면 넘기지 않음</remarks>
        public static bool CanNative(List<ZEntry> list) { var f = list.Where(e => !e.IsDir).ToList(); return !f.Any(e => e.Method is >= 1 and <= 6 or 10) || f.Any(e => e.Method is 99 or 12 or 14 or 93 or 95 or 98); }

        /// <summary>안전한 대상 경로: ../ · 절대 경로를 막고, 한 이름이 255바이트를 넘으면(윈도우에서 만든 긴 한글 이름) 줄임</summary>
        public static string SafeJoin(string dest, string name)
        {
            if (Look.Endless(name)) return null; var parts = Look.Flat(name).Split('/').Where(s => s.Length > 0 && s != "." && s != "..").Select(Fit).ToArray(); if (parts.Length == 0) return null;
            if (OperatingSystem.IsWindows()) for (int i = 0; i < parts.Length; i++) parts[i] = string.Concat(parts[i].Select(c => c < 32 || "<>:\"|?*\\".Contains(c) ? '_' : c));
            string root = NoSlash(System.IO.Path.GetFullPath(dest)) + System.IO.Path.DirectorySeparatorChar, full = root + string.Join(System.IO.Path.DirectorySeparatorChar, parts); return full;
        }
        static string Fit(string s)
        {
            s = s.Replace('\0', '_'); if (s.Length < 85 || Encoding.UTF8.GetByteCount(s) <= 255) return s; string ext = System.IO.Path.GetExtension(s); if (Encoding.UTF8.GetByteCount(ext) > 20) ext = "";
            string tail = "~" + (Crc32.Update(0, Encoding.UTF8.GetBytes(s), 0, Encoding.UTF8.GetByteCount(s)) & 0xFFFF).ToString("x4") + ext; int room = 255 - Encoding.UTF8.GetByteCount(tail), n = 0, used = 0;
            while (n < s.Length) { int w = char.IsHighSurrogate(s[n]) && n + 1 < s.Length ? 2 : 1, c = Encoding.UTF8.GetByteCount(s.AsSpan(n, w)); if (used + c > room) break; used += c; n += w; }
            return s.Substring(0, n) + tail;
        }

        /// <summary>풀기 (항목을 여러 스트림으로 나눠 동시에). only = 고른 항목만. test = 쓰지 않고 검사만</summary>
        public static OpResult Extract(string path, string dest, List<ZEntry> list, Func<ZEntry, bool> only, Conflict conflict, Prog prog, CancellationToken ct, bool test = false, int threads = 0, string password = null)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); var res = new OpResult { Output = dest }; list ??= List(path); var sel = list.Where(e => only == null || only(e)).ToList(); var sink = new Sink(dest, conflict, res, test); foreach (var e in sel) e.Out = null; sink.Room(sel.Where(e => !e.IsDir));
            long total = Math.Max(1, sel.Where(e => !e.IsDir).Select(e => e.USize).Total()), done = 0; foreach (var d in sel.Where(e => e.IsDir)) sink.Dir(d);
            var files = sel.Where(e => !e.IsDir).OrderByDescending(e => e.USize).ToList(); var q = new ConcurrentQueue<ZEntry>(files); threads = threads > 0 ? threads : Threads; Exception fatal = null; bool quiet = Labs.On("quiet");
            var workers = Enumerable.Range(0, Math.Max(1, Math.Min(threads, files.Count))).Select(_ => Task.Factory.StartNew(() =>
            {
                if (quiet) Nix.LowerThread(); var buf = new byte[1 << 20]; using var fs = Parts.Open(path, FileOptions.RandomAccess); var r = new BinaryReader(fs);
                while (fatal == null && q.TryDequeue(out var e))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        long Copy(Stream o) => Unpack(fs, r, e, password, buf, o, ct, n => prog?.Invoke(Interlocked.Add(ref done, n), total, e.Name));
                        if (e.IsLink && e.USize is > 0 and < 65536) { var ms = new MemoryStream(); long n = Copy(ms); if (test) { lock (res) { res.Files++; res.Bytes += n; } } else { e.Link = Encoding.UTF8.GetString(ms.ToArray()); sink.Link(e); } }
                        else if (!sink.File_(e, Copy)) Interlocked.Add(ref done, e.USize);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sink.Error(e.Name, ex is CryptographicException ? Wrong : Nix.Say(ex)); if (Nix.Fatal(ex)) { fatal = ex; return; } }
                }
            }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            try { Task.WaitAll(workers); } catch (AggregateException ae) { throw ae.InnerExceptions.FirstOrDefault(x => x is OperationCanceledException) ?? ae.InnerException; }
            if (fatal != null) throw new IOException(Nix.Say(fatal)); sink.Finish(); res.Time = sw.Elapsed; return res;
        }
        /// <summary>항목 하나의 내용을 o 로. 크기 · CRC · 서명이 틀리면 예외</summary>
        static long Unpack(Stream fs, BinaryReader r, ZEntry e, string password, byte[] buf, Stream o, CancellationToken ct, Action<int> step)
        {
            fs.Position = e.Offset; if (r.ReadUInt32() != 0x04034b50) throw new InvalidDataException("로컬 헤더가 손상되었습니다"); fs.Position = e.Offset + 26; int nl = r.ReadUInt16(), xl = r.ReadUInt16(); fs.Position = e.Offset + 30 + nl + xl;
            Stream raw = new Bounded(fs, e.CSize); AesIn aes = null; if (e.Encrypted) { if (string.IsNullOrEmpty(password)) throw new CryptographicException(Wrong); if (e.Method == 99 && (e.Aes < 1 || e.Aes > 3)) throw new InvalidDataException("CRC 오류 (손상)"); raw = e.Method == 99 ? aes = new AesIn(raw, password, e.Aes, e.CSize) : new OldCrypt(raw, password, (e.Flags & 8) != 0 ? (byte)(e.DosTime >> 8) : (byte)(e.Crc >> 24)); }
            var src = e.Real is 0 or 8 ? Decoder(raw, e) : new Managed.Safe(() => Decoder(new Managed.Dry(raw), e)); uint crc = 0; long w = 0; int n;
            while ((n = src.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); if (w + n > e.USize) { w += n; break; } crc = Crc32.Update(crc, buf, 0, n); o.Write(buf, 0, n); w += n; step?.Invoke(n); }
            if (src != raw) src.Dispose(); if (w != e.USize) throw new InvalidDataException("크기가 맞지 않음 (손상)"); if (!(e.Ae2 && e.Aes > 0) && crc != e.Crc) throw new InvalidDataException(e.Encrypted && aes == null ? Wrong : "CRC 오류 (손상)"); if (aes != null && !aes.Verify()) throw new InvalidDataException("CRC 오류 (손상)"); return w;
        }
        internal const string Wrong = "암호가 필요하거나 틀렸습니다";
        /// <summary>암호가 맞는지 먼저 봄 (가장 작은 암호 항목 하나로). 틀린 암호로 풀기를 시작하지 않게</summary>
        public static bool TryPassword(string path, List<ZEntry> list, string password)
        {
            var e = list.Where(x => x.Encrypted && !x.IsDir).OrderBy(x => x.USize).FirstOrDefault(); if (e == null) return true; if (string.IsNullOrEmpty(password)) return false;
            try { var r = Extract(path, null, new List<ZEntry> { e }, null, Conflict.Skip, null, default, true, 1, password); return r.Errors.Count == 0 || !r.Errors.Any(x => x.EndsWith(NowKit.I18n.T(Wrong))); } catch (IOException) { return true; }
        }
        static Stream Decoder(Stream s, ZEntry e)
        {
            switch (e.Real)
            {
                case 0: return s; case 8: return new DeflateStream(s, CompressionMode.Decompress, true); case 9: return new Sc.Deflate64.Deflate64Stream(s, Sc.CompressionMode.Decompress); case 12: return new Sc.BZip2.BZip2Stream(s, Sc.CompressionMode.Decompress, false); case 93: return new Sc.ZStandard.DecompressionStream(s, 0, true, true); case 95: return new Sc.Xz.XZStream(s);
                case 14: { var h = Exact(s, 4); var p = Exact(s, h[2] | h[3] << 8); return new Sc.LZMA.LzmaStream(p, s, e.CSize - 4 - p.Length, e.USize); }
                case 98: return new Sc.PPMd.PpmdStream(new Sc.PPMd.PpmdProperties(Exact(s, 2)), s, false); default: throw new NotSupportedException("이 압축 방식은 풀 수 없습니다: " + e.Real);
            }
        }
        static byte[] Exact(Stream s, int n) { var b = new byte[n]; int at = 0, r; while (at < n && (r = s.Read(b, at, n - at)) > 0) at += r; if (at < n) throw new InvalidDataException("압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)"); return b; }

        // ── WinZip AES (CTR + HMAC-SHA1). 7-Zip · WinRAR · 반디집 등과 주고받을 수 있음 ──
        sealed class Ctr : IDisposable
        {
            readonly Aes _a = Aes.Create(); readonly byte[] _in = new byte[1 << 16], _ks = new byte[1 << 16]; int _at; ulong _n = 1; public Ctr(byte[] key) { _a.Key = key; _at = _ks.Length; }
            public void Xor(byte[] b, int o, int c)
            {
                while (c > 0)
                {
                    if (_at == _ks.Length) { for (int i = 0; i < _in.Length; i += 16) System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(_in.AsSpan(i), _n++); _a.EncryptEcb(_in, _ks, PaddingMode.None); _at = 0; }
                    int n = Math.Min(c, _ks.Length - _at); var d = b.AsSpan(o, n); var k = _ks.AsSpan(_at, n); int v = System.Numerics.Vector<byte>.Count, j = 0; for (; j + v <= n; j += v) (new System.Numerics.Vector<byte>(d.Slice(j)) ^ new System.Numerics.Vector<byte>(k.Slice(j))).CopyTo(d.Slice(j)); for (; j < n; j++) d[j] ^= k[j]; _at += n; o += n; c -= n;
                }
            }
            public void Dispose() => _a.Dispose();
        }
        static (byte[] key, byte[] mac, byte[] check) Keys(byte[] pw, byte[] salt, int klen) { var k = Rfc2898DeriveBytes.Pbkdf2(pw, salt, 1000, HashAlgorithmName.SHA1, klen * 2 + 2); return (k[..klen], k[klen..(klen * 2)], k[(klen * 2)..]); }

        sealed class AesOut : Stream
        {
            readonly Stream _s; readonly Ctr _c; readonly IncrementalHash _h; byte[] _b = new byte[1 << 16]; bool _end;
            public AesOut(Stream s, string pw) { _s = s; var salt = RandomNumberGenerator.GetBytes(16); var (k, m, v) = Keys(Encoding.UTF8.GetBytes(pw), salt, 32); s.Write(salt); s.Write(v); _c = new Ctr(k); _h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, m); }
            public override void Write(byte[] b, int o, int c) { while (c > 0) { int n = Math.Min(c, _b.Length); Buffer.BlockCopy(b, o, _b, 0, n); _c.Xor(_b, 0, n); _h.AppendData(_b, 0, n); _s.Write(_b, 0, n); o += n; c -= n; } }
            protected override void Dispose(bool d) { if (d && !_end) { _end = true; _s.Write(_h.GetHashAndReset(), 0, 10); _c.Dispose(); _h.Dispose(); } }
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
            readonly Stream _s; readonly Ctr _c; readonly IncrementalHash _h; long _left;
            public AesIn(Stream s, string pw, int strength, long csize) { _s = s; int k = 8 + strength * 8; var salt = Exact(s, k / 2); var (key, mac, v) = Keys(Encoding.UTF8.GetBytes(pw), salt, k); var want = Exact(s, 2); if (!want.AsSpan().SequenceEqual(v)) { if (Kr(pw) is not { } kr) throw new CryptographicException(Wrong); (key, mac, v) = Keys(kr, salt, k); if (!want.AsSpan().SequenceEqual(v)) throw new CryptographicException(Wrong); } _left = csize - salt.Length - 12; _c = new Ctr(key); _h = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA1, mac); }
            public override int Read(byte[] b, int o, int c) { if (_left <= 0) return 0; int n = _s.Read(b, o, (int)Math.Min(c, _left)); if (n <= 0) return 0; _left -= n; _h.AppendData(b, o, n); _c.Xor(b, o, n); return n; }
            /// <summary>끝까지 읽고 서명 확인</summary>
            public bool Verify() { var t = new byte[4096]; while (Read(t, 0, t.Length) > 0) { } return CryptographicOperations.FixedTimeEquals(_h.GetHashAndReset().AsSpan(0, 10), Exact(_s, 10)); }
        }
        /// <summary>한글 Windows 프로그램(7-Zip · tar.exe)은 한글 암호를 CP949 로 씀. 영문 암호거나 CP949 에 없는 글자면 null</summary>
        internal const string PwNote = "한글이 든 암호는 Windows 프로그램에서 열리지 않을 수 있습니다. 함께 쓸 파일이면 영문 · 숫자 암호를 권합니다.";
        static byte[] Kr(string pw) { if (pw.All(c => c < 128)) return null; try { return Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetBytes(pw); } catch (EncoderFallbackException) { return null; } }
        /// <summary>옛 ZIP 암호 (읽기만)</summary>
        sealed class OldCrypt : In
        {
            readonly Stream _s; uint _a = 0x12345678, _b = 0x23456789, _c = 0x34567890; static readonly uint[] T = Table(); static uint[] Table() { var t = new uint[256]; for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; } return t; }
            public OldCrypt(Stream s, string pw, byte check) { _s = s; var h = Exact(s, 12); foreach (var p in new[] { Kr(pw), Encoding.UTF8.GetBytes(pw) }) { if (p == null) continue; (_a, _b, _c) = (0x12345678, 0x23456789, 0x34567890); foreach (var x in p) Up(x); byte last = 0; foreach (var x in h) last = Dec(x); if (last == check) return; } throw new CryptographicException(Wrong); }
            void Up(byte x) { _a = T[(_a ^ x) & 0xFF] ^ (_a >> 8); _b = (_b + (_a & 0xFF)) * 134775813 + 1; _c = T[(_c ^ (_b >> 24)) & 0xFF] ^ (_c >> 8); }
            byte Dec(byte x) { uint t = (_c | 2) & 0xFFFF; byte r = (byte)(x ^ (byte)((t * (t ^ 1)) >> 8)); Up(r); return r; }
            public override int Read(byte[] b, int o, int c) { int n = _s.Read(b, o, c); for (int i = 0; i < n; i++) b[o + i] = Dec(b[o + i]); return n; }
        }
    }
}
