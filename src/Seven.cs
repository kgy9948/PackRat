// 7z 를 여러 코어로: libarchive 는 7z 를 한 코어로만 만들고 읽음. 여기서는 내용을 조각으로 잘라 저마다 따로 LZMA2 로 압축해 이어 붙이고(7-Zip 도 이렇게 함), 검사도 조각마다 나란히 함.
// LZMA 계산 자체는 libarchive 의 xz 를 씀: .xz 의 껍데기를 벗기거나 씌움. 만든 것은 보통 7z 라 7-Zip · 탐색기에서 그대로 열림
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ZipNow
{
    /// <summary>7z 에 넣을 항목 하나. Data = 내용이 이미 있는 것(링크)</summary>
    sealed class SevenItem { public string Name, Full; public bool Dir; public DateTime Time; public uint Attr; public byte[] Data; public long Size; internal uint Crc; }

    static class Lzma2
    {
        // ── .xz 껍데기 ──
        static uint U32(byte[] b, int o) => BitConverter.ToUInt32(b, o);
        static void Var(Stream s, ulong v) { while (v >= 128) { s.WriteByte((byte)(v | 128)); v >>= 7; } s.WriteByte((byte)v); }
        static void Add(Stream s, params byte[] b) => s.Write(b, 0, b.Length);
        static void Crc(MemoryStream s, int from) { int n = (int)s.Length - from; s.Write(BitConverter.GetBytes(Crc32.Update(0, s.GetBuffer(), from, n)), 0, 4); }
        /// <summary>LZMA2 덩이를 확인 값 없는 .xz 로 (libarchive 가 풀 수 있게)</summary>
        static byte[] Wrap(byte[] lz, int n, byte dict, long size)
        {
            var m = new MemoryStream(n + 100); Add(m, 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0, 0, 0); m.Write(BitConverter.GetBytes(Crc32.Update(0, new byte[2], 0, 2)), 0, 4); Add(m, 2, 0, 0x21, 1, dict, 0, 0, 0); Crc(m, 12); m.Write(lz, 0, n); m.WriteByte(0); long un = 12 + n + 1; while ((m.Length & 3) != 0) m.WriteByte(0);
            int at = (int)m.Length; Add(m, 0, 1); Var(m, (ulong)un); Var(m, (ulong)size); while ((m.Length - at & 3) != 0) m.WriteByte(0); Crc(m, at); int idx = (int)m.Length - at; var f = new MemoryStream(); f.Write(BitConverter.GetBytes((uint)(idx / 4 - 1)), 0, 4); Add(f, 0, 0); m.Write(BitConverter.GetBytes(Crc32.Update(0, f.GetBuffer(), 0, 6)), 0, 4); m.Write(f.GetBuffer(), 0, 6); Add(m, (byte)'Y', (byte)'Z'); return m.ToArray();
        }
        /// <summary>.xz 에서 LZMA2 덩이만 꺼냄 (덩이마다 사전을 새로 시작하므로 이어 붙여도 됨)</summary>
        static byte[] Strip(byte[] x, out byte dict)
        {
            if (x.Length < 32 || x[0] != 0xFD) throw new InvalidDataException("xz"); int[] sums = { 0, 4, 4, 4, 8, 8, 8, 16, 16, 16, 32, 32, 32, 64, 64, 64 }; int sum = sums[x[7] & 15], p = 12; var m = new MemoryStream(x.Length); dict = 0;
            while (x[p] != 0) { int head = (x[p] + 1) * 4, q = p + 2; if ((x[p + 1] & 0x40) != 0) while ((x[q++] & 128) != 0) { } if ((x[p + 1] & 0x80) != 0) while ((x[q++] & 128) != 0) { } if (x[q] != 0x21) throw new InvalidDataException("xz filter"); dict = Math.Max(dict, x[q + 2]); p += head; int from = p; while (x[p] != 0) p += Step(x, p, out _, out _); m.Write(x, from, p - from); p++; while ((p & 3) != 0) p++; p += sum; } return m.ToArray();
        }
        /// <summary>LZMA2 조각 하나의 길이. size = 풀면, fresh = 앞의 내용 없이 풀 수 있는 자리</summary>
        static int Step(byte[] b, int p, out int size, out bool fresh)
        {
            int c = b[p]; fresh = c == 1 || c >= 0xE0; if (c < 0x80) { if (c == 0 || c > 2) throw new InvalidDataException(); size = (b[p + 1] << 8 | b[p + 2]) + 1; return size + 3; } size = ((c & 31) << 16 | b[p + 1] << 8 | b[p + 2]) + 1; return (b[p + 3] << 8 | b[p + 4]) + 1 + 5 + (c >= 0xC0 ? 1 : 0);
        }

        // ── 만들기 ──
        /// <summary>고르게 뽑은 16곳(32 KB 씩)을 눌러 봐도 줄지 않는 조각인지 (사진 · 동영상): LZMA 로 오래 눌러도 얻는 것이 거의 없음</summary>
        static bool Dull(byte[] b, int n, double most) { if (n < 1 << 20) return false; var x = new byte[32 << 10]; long made = 0; for (int i = 0; i < 16; i++) { Buffer.BlockCopy(b, (int)((n - x.Length) * (long)i / 15), x, 0, x.Length); made += Squeeze.Pack(x, 0, x.Length, true, 0).Length; } return made >= 16.0 * x.Length * most; }
        /// <summary>압축하지 않은 LZMA2 조각들로 (첫 조각에서 사전을 새로 시작)</summary>
        static byte[] Plain(byte[] b, int n) { var m = new MemoryStream(n + n / 65536 * 3 + 8); for (int at = 0; at < n;) { int k = Math.Min(65536, n - at); m.WriteByte((byte)(at == 0 ? 1 : 2)); m.WriteByte((byte)(k - 1 >> 8)); m.WriteByte((byte)(k - 1)); m.Write(b, at, k); at += k; } return m.ToArray(); }
        static void Num(Stream s, ulong v) { byte first = 0, mask = 0x80; int i = 0; for (; i < 8; i++) { if (v < 1UL << 7 * (i + 1)) { first |= (byte)(v >> 8 * i); break; } first |= mask; mask >>= 1; } s.WriteByte(first); for (; i > 0; i--) { s.WriteByte((byte)v); v >>= 8; } }
        static void Bits(Stream s, IList<bool> l) { for (int i = 0; i < l.Count; i += 8) { int v = 0; for (int k = 0; k < 8 && i + k < l.Count; k++) if (l[i + k]) v |= 0x80 >> k; s.WriteByte((byte)v); } }
        static void Prop(Stream s, byte id, MemoryStream m) { s.WriteByte(id); Num(s, (ulong)m.Length); m.WriteTo(s); }
        /// <summary>압축한 줄기 하나(폴더 하나)를 적음. dict 255 = 저장만. subs = 파일마다 크기 · CRC (null 이면 줄기 전체의 CRC 만)</summary>
        static void Streams(Stream h, long at, long pack, long size, byte dict, List<SevenItem> subs, uint crc)
        {
            h.WriteByte(6); Num(h, (ulong)at); Num(h, 1); h.WriteByte(9); Num(h, (ulong)pack); h.WriteByte(0); h.WriteByte(7); h.WriteByte(11); Num(h, 1); h.WriteByte(0); Num(h, 1); if (dict == 255) Add(h, 1, 0); else Add(h, 0x21, 0x21, 1, dict); h.WriteByte(12); Num(h, (ulong)size); if (subs == null) { h.WriteByte(10); h.WriteByte(1); h.Write(BitConverter.GetBytes(crc), 0, 4); } h.WriteByte(0);
            if (subs != null) { h.WriteByte(8); if (subs.Count != 1) { h.WriteByte(13); Num(h, (ulong)subs.Count); } if (subs.Count > 1) { h.WriteByte(9); foreach (var x in subs.Take(subs.Count - 1)) Num(h, (ulong)x.Size); } h.WriteByte(10); h.WriteByte(1); foreach (var x in subs) h.Write(BitConverter.GetBytes(x.Crc), 0, 4); h.WriteByte(0); } h.WriteByte(0);
        }
        /// <summary>7z 만들기. seg = 조각 크기 (이만큼씩 다른 코어). feed = 항목마다 내용을 내어 주는 함수(항목, 받는 곳) → 넣었는지</summary>
        public static void Write(string file, List<SevenItem> items, int level, int threads, int seg, Func<SevenItem, Action<byte[], int>, bool> feed, Action<int> done, CancellationToken ct)
        {
            using (var f = new FileStream(Disk.L(file), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 20))
            {
                f.Write(new byte[32], 0, 32); byte dict = 0; object l = new object(); long size = 0; var kept = new List<SevenItem>();
                byte[] One(byte[] b, int n, bool keep)
                {
                    if (n == 0) return new byte[0]; if (level == 0) { var c = new byte[n]; Buffer.BlockCopy(b, 0, c, 0, n); return c; } byte d = 18; var r = keep || level < 8 && Dull(b, n, level <= 1 ? .95 : level <= 3 ? .97 : .985) ? Plain(b, n) : Strip(La.Encode(b, n, "xz", "xz:compression-level=" + level, ct), out d); lock (l) dict = Math.Max(dict, d); return r;
                }
                using (var line = new Line(f, seg, 0, threads, null, ct, (b, _, n, last) => One(b, n, false), done))
                {
                    // 이미 압축된 것(사진 · 동영상)은 뒤로 모음: 글은 글끼리 더 잘 줄고, 가벼운 단계에서는 뒤쪽을 누르지 않고 그대로 넣음
                    bool turned = false; foreach (var it in items.Where(i => i.Dir).Concat(items.Where(i => !i.Dir && !Zip.Named(i.Name))).Concat(items.Where(i => !i.Dir && Zip.Named(i.Name)))) { ct.ThrowIfCancellationRequested(); if (it.Dir) { kept.Add(it); continue; } if (!turned && level > 0 && Zip.Named(it.Name)) { turned = true; line.Turn((b, _, n, last) => One(b, n, level == 1)); } uint crc = 0; long k = 0; if (!feed(it, (b, n) => { crc = Crc32.Update(crc, b, 0, n); k += n; line.Write(b, 0, n); })) continue; it.Crc = crc; it.Size = k; size += k; kept.Add(it); }
                    if (size > 0) line.Finish();
                }
                if (size > 0 && level > 0) f.WriteByte(0); long pack = f.Position - 32; var h = new MemoryStream(); h.WriteByte(1); var full = kept.Where(x => !x.Dir && x.Size > 0).ToList(); if (full.Count > 0) { h.WriteByte(4); Streams(h, 0, pack, size, level == 0 ? (byte)255 : dict, full, 0); }
                if (kept.Count > 0)
                {
                    h.WriteByte(5); Num(h, (ulong)kept.Count); var none = kept.Select(x => x.Dir || x.Size == 0).ToList(); if (none.Contains(true)) { var m = new MemoryStream(); Bits(m, none); Prop(h, 14, m); var e = kept.Where(x => x.Dir || x.Size == 0).Select(x => !x.Dir).ToList(); if (e.Contains(true)) { m = new MemoryStream(); Bits(m, e); Prop(h, 15, m); } }
                    var s = new MemoryStream(); s.WriteByte(0); foreach (var x in kept) { var n = Encoding.Unicode.GetBytes(x.Name.TrimEnd('/') + "\0"); s.Write(n, 0, n.Length); } Prop(h, 17, s); s = new MemoryStream(); Add(s, 1, 0); foreach (var x in kept) { long t; try { t = x.Time.ToFileTimeUtc(); } catch (ArgumentOutOfRangeException) { t = 0; } s.Write(BitConverter.GetBytes(t), 0, 8); } Prop(h, 20, s); s = new MemoryStream(); Add(s, 1, 0); foreach (var x in kept) s.Write(BitConverter.GetBytes(x.Attr), 0, 4); Prop(h, 21, s); h.WriteByte(0);
                }
                h.WriteByte(0); long at = pack; byte[] hb = h.ToArray();
                if (hb.Length > 200) { var z = Strip(La.Encode(hb, hb.Length, "xz", "xz:compression-level=6", ct), out byte d); var e = new MemoryStream(); e.WriteByte(23); Streams(e, pack, z.Length + 1, hb.Length, d, null, Crc32.Update(0, hb, 0, hb.Length)); if (z.Length + 1 + e.Length < hb.Length) { f.Write(z, 0, z.Length); f.WriteByte(0); at += z.Length + 1; hb = e.ToArray(); } }
                f.Write(hb, 0, hb.Length); var r = new MemoryStream(); r.Write(BitConverter.GetBytes(at), 0, 8); r.Write(BitConverter.GetBytes((long)hb.Length), 0, 8); r.Write(BitConverter.GetBytes(Crc32.Update(0, hb, 0, hb.Length)), 0, 4); f.Position = 0; Add(f, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C, 0, 4); f.Write(BitConverter.GetBytes(Crc32.Update(0, r.GetBuffer(), 0, 20)), 0, 4); r.WriteTo(f); f.Flush(true);
            }
        }

        // ── 나란히 검사 ──
        /// <summary>나란히 볼 만한 7z 인지</summary>
        public static bool Worth(string path, long size) => size > 8 << 20 && La.Ok && Zip.Threads > 1 && Parts.SevenSize(path) > 0;
        sealed class Folder { public long Pack, Size; public byte[] Props = new byte[0]; public byte Dict => Props.Length > 0 ? Props[0] : (byte)0; public int Method; public bool Plain = true; public int Outs = 1; public List<int> Ids = new List<int>(); public uint? Crc; public List<Sub> Subs = new List<Sub>(); } sealed class Sub { public long Size; public uint? Crc; public string Name; }
        sealed class Rd
        {
            readonly byte[] _b; int _p; public Rd(byte[] b) { _b = b; } public byte B() => _p < _b.Length ? _b[_p++] : throw new InvalidDataException(); public ulong N() { int f = B(), mask = 0x80; ulong v = 0; for (int i = 0; i < 8; i++) { if ((f & mask) == 0) return v | (ulong)(f & mask - 1) << 8 * i; v |= (ulong)B() << 8 * i; mask >>= 1; } return v; }
            public int I() { ulong v = N(); if (v > 50_000_000) throw new InvalidDataException(); return (int)v; } public long L() { ulong v = N(); if (v > 1UL << 52) throw new InvalidDataException(); return (long)v; } public void Skip(long n) { if (n < 0 || _p + n > _b.Length) throw new InvalidDataException(); _p += (int)n; } public uint U() { Skip(4); return BitConverter.ToUInt32(_b, _p - 4); } public bool[] Bits(int n) { var r = new bool[n]; int v = 0; for (int i = 0; i < n; i++) { if ((i & 7) == 0) v = B(); r[i] = (v & 0x80 >> (i & 7)) != 0; } return r; } public bool[] All(int n) => B() != 0 ? Enumerable.Repeat(true, n).ToArray() : Bits(n); public int At => _p; public byte[] Raw => _b;
        }
        /// <summary>줄기 목록. 여러 단계를 거치거나(프로그램용 필터) 다른 방식이면 Plain = false</summary>
        static List<Folder> Info(Rd r, out long at)
        {
            at = 0; var packs = new List<long>(); var fs = new List<Folder>(); int t = r.B();
            if (t == 6) { at = r.L(); int n = r.I(); while ((t = r.B()) != 0) { if (t == 9) for (int i = 0; i < n; i++) packs.Add(r.L()); else if (t == 10) { var d = r.All(n); foreach (bool x in d) if (x) r.U(); } else throw new InvalidDataException(); } t = r.B(); }
            if (t == 7) { if (r.B() != 11) throw new InvalidDataException(); int n = r.I(), pk = 0; if (r.B() != 0) return null; for (int i = 0; i < n; i++)
                {
                    int coders = r.I(), ins = 0, outs = 0; if (coders < 1 || coders > 32) throw new InvalidDataException(); var f = new Folder(); for (int q = 0; q < coders; q++) { int c = r.B(), idn = c & 15, id = 0; for (int k = 0; k < idn; k++) id = id << 8 | r.B(); int a = 1, b = 1; if ((c & 0x10) != 0) { a = r.I(); b = r.I(); } ins += a; outs += b; if ((c & 0x20) != 0) { int ps = r.I(), from = r.At; r.Skip(ps); if (q == 0) f.Props = r.Raw.Skip(from).Take(ps).ToArray(); } f.Ids.Add(id); if (q == 0) f.Method = id; }
                    for (int k = 0; k < outs - 1; k++) { r.I(); r.I(); } int packed = ins - (outs - 1); if (packed < 1) throw new InvalidDataException(); if (packed > 1) for (int k = 0; k < packed; k++) r.I(); f.Outs = outs; f.Plain = coders == 1 && packed == 1; for (int k = 0; k < packed; k++) f.Pack += pk < packs.Count ? packs[pk++] : throw new InvalidDataException(); fs.Add(f);
                }
                if (r.B() != 12) throw new InvalidDataException(); foreach (var f in fs) for (int k = 0; k < f.Outs; k++) { long v = r.L(); if (k == f.Outs - 1 || f.Outs == 1) f.Size = v; else f.Size = Math.Max(f.Size, v); } while ((t = r.B()) != 0) { if (t != 10) throw new InvalidDataException(); var d = r.All(n); for (int i = 0; i < n; i++) if (d[i]) fs[i].Crc = r.U(); } t = r.B(); }
            if (t == 8)
            {
                var num = fs.Select(_ => 1).ToArray(); t = r.B(); if (t == 13) { for (int i = 0; i < num.Length; i++) num[i] = r.I(); t = r.B(); } for (int i = 0; i < num.Length; i++) { long left = fs[i].Size; for (int k = 0; k < num[i]; k++) { long s = k == num[i] - 1 ? left : t == 9 ? r.L() : throw new InvalidDataException(); left -= s; if (left < 0) throw new InvalidDataException(); fs[i].Subs.Add(new Sub { Size = s }); } } if (t == 9) t = r.B();
                while (t != 0) { if (t != 10) throw new InvalidDataException(); var need = fs.Where(f => !(f.Subs.Count == 1 && f.Crc != null)).SelectMany(f => f.Subs).ToList(); var d = r.All(need.Count); for (int i = 0; i < need.Count; i++) if (d[i]) need[i].Crc = r.U(); t = r.B(); } t = r.B();
            }
            else foreach (var f in fs) f.Subs.Add(new Sub { Size = f.Size }); foreach (var f in fs) if (f.Subs.Count == 1 && f.Subs[0].Crc == null) f.Subs[0].Crc = f.Crc; if (t != 0) throw new InvalidDataException(); return fs;
        }
        static byte[] Read(Stream s, long at, long n) { if (n < 0 || n > 512 << 20 || at < 0 || at + n > s.Length) throw new InvalidDataException(); s.Position = at; var b = new byte[n]; int k = 0, g; while (k < n && (g = s.Read(b, k, (int)n - k)) > 0) k += g; return b; }
        /// <summary>LZMA 덩이를 .lzma 로 (사전은 64 MB 로 적음: 푸는 쪽의 사전이 더 커도 됨)</summary>
        static byte[] Alone(byte[] z, byte prop, long size) { var m = new MemoryStream(z.Length + 13); m.WriteByte(prop); m.Write(BitConverter.GetBytes(64 << 20), 0, 4); m.Write(BitConverter.GetBytes(size), 0, 8); m.Write(z, 0, z.Length); return m.ToArray(); }
        /// <summary>이 7z 가 쓰는 방식들 (모르면 빈 목록)</summary>
        static List<int> Methods(string path) { try { using (var s = Parts.Open(path)) { var f = Parse(s, out _); return f == null ? new List<int>() : f.SelectMany(x => x.Ids).Distinct().ToList(); } } catch (Exception ex) when (ex is InvalidDataException || ex is LaException || ex is IOException || ex is IndexOutOfRangeException || ex is OverflowException || ex is ArgumentException || ex is UnauthorizedAccessException) { return new List<int>(); } }
        /// <summary>libarchive 가 온전한 파일도 깨졌다고 하는 일이 있는 방식의 이름 (없으면 null). 이때는 '손상' 이라고 단정하지 않음</summary>
        public static string Shaky(string path) { foreach (int m in Methods(path)) { if (m == 0x30401) return "PPMd"; if (m == 3) return "Delta"; if (m == 0x40109) return "Deflate64"; if (m == 0xA || m == 0xB || m == 0x3030501 || m == 0x3030701 || m == 0x3030205 || m == 0x3030401 || m == 0x3030805 || m >= 4 && m <= 9) return "ARM · RISC-V"; if ((m >> 8) == 0x4F711) return "zstd · brotli · lz4"; } return null; }
        static List<Folder> Parse(Stream s, out long at)
        {
            at = 0; var h = Read(s, 0, 32); var b = Read(s, 32 + BitConverter.ToInt64(h, 12), BitConverter.ToInt64(h, 20)); if (Crc32.Update(0, b, 0, b.Length) != U32(h, 28)) return null;
            for (int turn = 0; turn < 4; turn++)
            {
                var r = new Rd(b); int t = r.B(); if (t == 23) { var e = Info(r, out long p); if (e == null || e.Count != 1 || !e[0].Plain || e[0].Method != 0x21 && e[0].Method != 0 && e[0].Method != 0x30101 || e[0].Size > 512 << 20) return null; var z = Read(s, 32 + p, e[0].Pack); if (e[0].Method == 0) { b = z; continue; } var o = new MemoryStream((int)e[0].Size); La.Decode(e[0].Method == 0x21 ? Wrap(z, z.Length - 1, e[0].Dict, e[0].Size) : Alone(z, e[0].Props[0], e[0].Size), (x, n) => o.Write(x, 0, n), CancellationToken.None); b = o.ToArray(); if (b.Length != e[0].Size || e[0].Crc != null && Crc32.Update(0, b, 0, b.Length) != e[0].Crc) return null; continue; }
                if (t != 1) return null; t = r.B(); if (t == 2) { while ((t = r.B()) != 0) r.Skip(r.L()); t = r.B(); } if (t == 3) return null; var fs = new List<Folder>(); if (t == 4) { fs = Info(r, out at); if (fs == null) return null; t = r.B(); }
                if (t == 5) { int n = r.I(); var none = new bool[n]; var names = new string[n]; while ((t = r.B()) != 0) { long z = r.L(); int from = r.At; if (t == 14) none = r.Bits(n); else if (t == 17) { if (r.B() != 0) return null; int p = r.At, end = from + (int)z; for (int i = 0; i < n; i++) { int q = p; while (q + 1 < end && (r.Raw[q] | r.Raw[q + 1]) != 0) q += 2; if (q + 1 >= end) throw new InvalidDataException(); names[i] = Encoding.Unicode.GetString(r.Raw, p, q - p).Replace('\\', '/'); p = q + 2; } } r.Skip(from + z - r.At); } var subs = fs.SelectMany(f => f.Subs).ToList(); int k = 0; for (int i = 0; i < n && k < subs.Count; i++) if (!none[i]) subs[k++].Name = names[i]; if (k != subs.Count) return null; } return fs;
            }
            return null;
        }
        /// <summary>이 형식 그대로 나란히 검사. 할 수 없는 7z(프로그램용 필터 · 암호 · PPMd …)면 null → libarchive 로</summary>
        public static OpResult Test(Arc a, Prog prog, CancellationToken ct, int threads)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew(); var res = new OpResult(); List<Folder> fs; long at; const string Crc = "CRC 오류 (손상)"; const long Most = 256L << 20;
            using (var s = Parts.Open(a.Path, FileOptions.SequentialScan))
            {
                try { fs = Parse(s, out at); } catch (Exception ex) when (ex is InvalidDataException || ex is LaException || ex is IndexOutOfRangeException || ex is OverflowException || ex is ArgumentException) { return null; } if (fs == null || fs.Any(f => !f.Plain || f.Method != 0 && f.Method != 0x21 || f.Method == 0 && f.Pack != f.Size)) return null; long total = Math.Max(1, fs.Sum(f => f.Size)), done = 0, pos = 32 + at; var slots = new SemaphoreSlim(threads); long inFlight = 0; var gate = new object(); bool none = false;
                // 한 덩이가 너무 크면(7-Zip 에서 한 코어로 만든 것) 메모리에 올리지 않고 libarchive 로
                foreach (var f in fs)
                {
                    var parts = new List<Part>(); long end = pos + f.Pack; s.Position = pos; var jobs = new List<Task>(); var off = new long[f.Subs.Count + 1]; for (int i = 0; i < f.Subs.Count; i++) off[i + 1] = off[i] + f.Subs[i].Size; long upos = 0;
                    void Start(byte[] b, int n, long size, long from)
                    {
                        var p = new Part { From = from, Size = size }; parts.Add(p); lock (gate) { while (inFlight > 0 && inFlight + n > 768L << 20) { ct.ThrowIfCancellationRequested(); Monitor.Wait(gate, 200); } inFlight += n; } slots.Wait(ct);
                        jobs.Add(Task.Factory.StartNew(() =>
                        {
                            long u = from; int k = Find(off, from); uint crc = 0; long got = 0; void Close(bool all) { if (got > 0 || off[k + 1] == off[k]) p.Sums.Add((k, crc, got)); crc = 0; got = 0; if (all) k++; }
                            void Take(byte[] x, int c) { int o = 0; if (u + c > from + size) throw new InvalidDataException(Crc); while (c > 0) { while (off[k + 1] <= u) Close(true); int g = (int)Math.Min(c, off[k + 1] - u); crc = Crc32.Update(crc, x, o, g); got += g; u += g; o += g; c -= g; } prog?.Invoke(Interlocked.Add(ref done, o), total, f.Subs[Math.Min(k, f.Subs.Count - 1)].Name); ct.ThrowIfCancellationRequested(); }
                            try { if (f.Method == 0) Take(b, n); else La.Decode(Wrap(b, n, f.Dict, size), Take, ct); if (u != from + size) p.Bad = Crc; } catch (Exception ex) when (ex is LaException || ex is InvalidDataException) { p.Bad = Crc; } finally { Close(false); p.Reached = u; slots.Release(); lock (gate) { inFlight -= n; Monitor.PulseAll(gate); } }
                        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
                    }
                    try
                    {
                        if (f.Method == 0) { while (upos < f.Size) { int n = (int)Math.Min(8 << 20, f.Size - upos); var b = Read(s, pos + upos, n); Start(b, n, n, upos); upos += n; } }
                        else
                        {
                            var buf = new byte[1 << 22]; int have = 0, p = 0; long rd = pos, size = 0, from = 0; var cur = new MemoryStream(1 << 20); bool stop = false; while (!stop)
                            {
                                if (have - p < 1 << 17 && rd < end) { Buffer.BlockCopy(buf, p, buf, 0, have - p); have -= p; p = 0; int g; while (have < buf.Length && rd < end && (g = s.Read(buf, have, (int)Math.Min(buf.Length - have, end - rd))) > 0) { have += g; rd += g; } ct.ThrowIfCancellationRequested(); }
                                if (p >= have) break; if (buf[p] == 0) break; int step, u; bool fresh; try { if (have - p < 6) throw new InvalidDataException(); step = Step(buf, p, out u, out fresh); } catch (InvalidDataException) { break; } if (p + step > have) break;
                                if (fresh && cur.Length > 0) { Start(cur.GetBuffer(), (int)cur.Length, size, from); from += size; size = 0; cur = new MemoryStream(1 << 20); } if (cur.Length + step > Most) { none = true; stop = true; break; } cur.Write(buf, p, step); size += u; p += step;
                            }
                            if (!none && cur.Length > 0) Start(cur.GetBuffer(), (int)cur.Length, size, from); upos = from + size;
                        }
                    }
                    finally { try { Task.WaitAll(jobs.ToArray()); } catch (AggregateException ex) { if (ct.IsCancellationRequested) throw new OperationCanceledException(ct); throw ex.GetBaseException(); } }
                    if (none) return null;
                    // 파일마다 조각들의 CRC 를 이어 맞춤
                    var sum = new uint[f.Subs.Count]; var got = new long[f.Subs.Count]; foreach (var p in parts) foreach (var (k, c, n) in p.Sums) { sum[k] = got[k] == 0 ? c : Combine(sum[k], c, n); got[k] += n; }
                    for (int i = 0; i < f.Subs.Count; i++) { var x = f.Subs[i]; bool ok = got[i] == x.Size && (x.Crc == null || x.Crc == sum[i]) && !parts.Any(p => p.Bad != null && p.Reached < off[i + 1] && p.From + p.Size > off[i]); if (ok) { res.Files++; res.Bytes += x.Size; if (x.Crc == null && x.Size > 0 && res.Notes.Count == 0) res.Notes.Add("no crc"); } else { res.Errors.Add(Look.Show(x.Name) + ": " + NowKit.I18n.T(Crc)); res.Bad.Add(new KeyValuePair<string, string>(x.Name, Crc)); } } pos = end;
                }
                res.Files += a.Entries.Count(e => !e.IsDir) - fs.Sum(f => f.Subs.Count); res.Time = sw.Elapsed; return res;
            }
        }
        sealed class Part { public long From, Size, Reached; public string Bad; public List<(int k, uint crc, long n)> Sums = new List<(int, uint, long)>(); }
        static int Find(long[] off, long at) { int i = Array.BinarySearch(off, at); if (i < 0) i = ~i - 1; else while (i + 1 < off.Length && off[i + 1] == at) i++; return Math.Max(0, Math.Min(off.Length - 2, i)); }

        /// <summary>앞부분의 CRC a 와 뒷부분의 CRC b(길이 n)로 전체의 CRC</summary>
        internal static uint Combine(uint a, uint b, long n)
        {
            if (n <= 0) return a; uint Times(uint[] m, uint v) { uint s = 0; for (int i = 0; v != 0; v >>= 1, i++) if ((v & 1) != 0) s ^= m[i]; return s; } void Square(uint[] to, uint[] m) { for (int i = 0; i < 32; i++) to[i] = Times(m, m[i]); }
            var even = new uint[32]; var odd = new uint[32]; odd[0] = 0xEDB88320; for (int i = 1; i < 32; i++) odd[i] = 1u << i - 1; Square(even, odd); Square(odd, even); do { Square(even, odd); if ((n & 1) != 0) a = Times(even, a); n >>= 1; if (n == 0) break; Square(odd, even); if ((n & 1) != 0) a = Times(odd, a); n >>= 1; } while (n != 0); return a ^ b;
        }
    }
}
