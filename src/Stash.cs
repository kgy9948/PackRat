// 나눠 두기: 파일 하나를 조각 여러 개로 만들어 여러 곳에 두고, 그 가운데 몇 개만 있어도 되살림 (Reed-Solomon, GF(2^8)).
// 모양은 docs/STASH.md 에 적어 둠: PackRat 없이도 docs/stash.py 로 되살릴 수 있음.
//  조각 = 머리 1024 · (블록 + CRC32) × 줄 수 · 머리 사본 1024.   앞 K 조각은 원본을 블록으로 나눈 그대로, 뒤 M 조각은 계산한 것.
//  블록마다 확인 값이 있어, 조각마다 다른 곳이 상했어도 줄마다 성한 것 K 개만 있으면 됨. 조각은 암호가 아님: 내용이 그대로 보임
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace ZipNow
{
    public sealed class Piece
    {
        public string File, Name, Id; public int Index, K, M, Block; public long Size, Stripes; public byte[] Sha; public DateTime Time;
        public long Bad;   // 상한 블록 수 (Check 가 채움)
        public long Length => Stash.Head * 2L + Stripes * (Block + 4L);
    }

    public static class Stash
    {
        public const string Ext = ".stash"; public const int Head = 1024, Most = 32; static readonly byte[] Magic = Encoding.ASCII.GetBytes("PACKRAT\x1A");

        // ── GF(2^8), 다항식 0x11D ──
        static readonly byte[] Exp = new byte[512], Log = new byte[256];
        static Stash() { int x = 1; for (int i = 0; i < 255; i++) { Exp[i] = Exp[i + 255] = (byte)x; Log[x] = (byte)i; x <<= 1; if (x > 255) x ^= 0x11D; } }
        static byte Mul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];
        static byte Inv(byte a) => Exp[255 - Log[a]];
        /// <summary>조각 i 를 만드는 줄: 앞 K 개는 원본 그대로, 그 뒤는 코시 행렬 1 / (i ^ j) → 어느 K 줄을 골라도 풀림</summary>
        static byte[] RowOf(int i, int k) { var r = new byte[k]; if (i < k) r[i] = 1; else for (int j = 0; j < k; j++) r[j] = Inv((byte)(i ^ j)); return r; }
        static readonly byte[][] _mul = new byte[256][];
        static byte[] Table(byte c) { var t = _mul[c]; if (t != null) return t; t = new byte[256]; for (int i = 0; i < 256; i++) t[i] = Mul(c, (byte)i); return _mul[c] = t; }
        /// <summary>to ^= c × from</summary>
        static unsafe void Add(byte[] to, int at, byte[] from, int off, int n, byte c)
        {
            if (c == 0) return;
            fixed (byte* d = &to[at], s = &from[off], t = Table(c))
            {
                int i = 0; if (c == 1) { for (; i + 8 <= n; i += 8) *(ulong*)(d + i) ^= *(ulong*)(s + i); for (; i < n; i++) d[i] ^= s[i]; return; }
                for (; i + 8 <= n; i += 8) { ulong v = *(ulong*)(s + i); *(ulong*)(d + i) ^= t[(byte)v] | (ulong)t[(byte)(v >> 8)] << 8 | (ulong)t[(byte)(v >> 16)] << 16 | (ulong)t[(byte)(v >> 24)] << 24 | (ulong)t[(byte)(v >> 32)] << 32 | (ulong)t[(byte)(v >> 40)] << 40 | (ulong)t[(byte)(v >> 48)] << 48 | (ulong)t[(byte)(v >> 56)] << 56; }
                for (; i < n; i++) d[i] ^= t[s[i]];
            }
        }
        /// <summary>가지고 있는 조각 번호 K 개로 원본 블록을 만드는 행렬 (가우스 소거)</summary>
        static byte[][] Solve(int[] have, int k)
        {
            var a = have.Select(i => RowOf(i, k)).ToArray(); var b = Enumerable.Range(0, k).Select(i => { var r = new byte[k]; r[i] = 1; return r; }).ToArray();
            for (int c = 0; c < k; c++)
            {
                int p = c; while (p < k && a[p][c] == 0) p++; if (p == k) throw new InvalidDataException("조각이 모자랍니다"); var x = a[p]; a[p] = a[c]; a[c] = x; x = b[p]; b[p] = b[c]; b[c] = x;
                byte v = Inv(a[c][c]); for (int j = 0; j < k; j++) { a[c][j] = Mul(a[c][j], v); b[c][j] = Mul(b[c][j], v); }
                for (int r = 0; r < k; r++) { byte m = a[r][c]; if (r == c || m == 0) continue; for (int j = 0; j < k; j++) { a[r][j] ^= Mul(m, a[c][j]); b[r][j] ^= Mul(m, b[c][j]); } }
            }
            return b;
        }

        // ── 머리 ──
        static byte[] Header(Piece p)
        {
            var h = new byte[Head]; Magic.CopyTo(h, 0); h[8] = 1; h[10] = (byte)p.K; h[11] = (byte)p.M; h[12] = (byte)p.Index; Hex(p.Id).CopyTo(h, 16); BitConverter.GetBytes(p.Size).CopyTo(h, 32); BitConverter.GetBytes(p.Block).CopyTo(h, 40); p.Sha.CopyTo(h, 48);
            BitConverter.GetBytes((long)Math.Floor((p.Time.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds)).CopyTo(h, 80); var n = Encoding.UTF8.GetBytes(p.Name); BitConverter.GetBytes((ushort)n.Length).CopyTo(h, 88); n.CopyTo(h, 90); BitConverter.GetBytes(Crc32.Update(0, h, 0, Head - 4)).CopyTo(h, Head - 4); return h;
        }
        static byte[] Hex(string s) => Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray();
        static Piece Parse(byte[] h, string file)
        {
            for (int i = 0; i < 8; i++) if (h[i] != Magic[i]) return null; if (BitConverter.ToUInt32(h, Head - 4) != Crc32.Update(0, h, 0, Head - 4) || h[8] != 1 || h[9] != 0) return null;
            var p = new Piece { File = file, K = h[10], M = h[11], Index = h[12], Id = BitConverter.ToString(h, 16, 16).Replace("-", "").ToLowerInvariant(), Size = BitConverter.ToInt64(h, 32), Block = BitConverter.ToInt32(h, 40), Sha = h.Skip(48).Take(32).ToArray() }; int nl = BitConverter.ToUInt16(h, 88);
            if (p.K < 1 || p.K + p.M > Most || p.Index >= p.K + p.M || p.Size <= 0 || p.Size > 1L << 50 || p.Block < 64 || p.Block > 1 << 20 || nl < 1 || nl > Head - 4 - 90) return null;
            p.Name = Encoding.UTF8.GetString(h, 90, nl); try { p.Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(BitConverter.ToInt64(h, 80)).ToLocalTime(); } catch (ArgumentOutOfRangeException) { p.Time = DateTime.Now; } p.Stripes = Lines(p.Size, p.K, p.Block); return p;
        }
        static long Lines(long size, int k, int block) { long w = (long)k * block; return size / w + (size % w > 0 ? 1 : 0); }
        static FileStream In(string f, bool seq = true) => new FileStream(Disk.L(f), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, seq ? FileOptions.SequentialScan : FileOptions.RandomAccess);
        static int Full(Stream s, byte[] b, int at, int n) { int g = 0, r; while (g < n && (r = s.Read(b, at + g, n - g)) > 0) g += r; return g; }

        /// <summary>조각이면 그 내용, 아니면 null. 머리가 상했으면 끝의 사본으로</summary>
        public static Piece Read(string file)
        {
            try { using (var f = In(file)) { var h = new byte[Head]; var p = Full(f, h, 0, Head) == Head ? Parse(h, file) : null; if (p == null && f.Length >= Head * 2) { f.Position = f.Length - Head; if (Full(f, h, 0, Head) == Head) p = Parse(h, file); } return p; } }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }

        /// <summary>파일 · 폴더에서 조각을 찾음 (파일을 주면 그 폴더의 형제 조각도). 첫 조각과 같은 묶음만, 번호마다 하나씩</summary>
        public static List<Piece> Find(IEnumerable<string> places)
        {
            var all = new List<Piece>(); var seen = new HashSet<string>(Zip.Names); string id = null;
            void Take(string f) { if (!seen.Add(Path.GetFullPath(f))) return; var p = Read(f); if (p == null) return; if (id == null) id = p.Id; all.Add(p); }
            var l = places.ToList(); foreach (var p in l) if (File.Exists(p)) Take(p);
            foreach (var d in l.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(Path.GetFullPath(p))).Where(Directory.Exists).Distinct(Zip.Names)) try { foreach (var f in Directory.GetFiles(d, "*" + Ext).OrderBy(x => x, StringComparer.Ordinal)) Take(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return all.Where(p => p.Id == id).GroupBy(p => p.Index).Select(g => g.OrderByDescending(p => new FileInfo(p.File).Length == p.Length).First()).OrderBy(p => p.Index).ToList();
        }
        public static string NameOf(string name, int index, int n) => name + "." + (index + 1) + "-" + n + Ext;

        // ── 나누기 ──
        /// <summary>file 을 조각 k + m 개로. dirs 에 돌아가며 놓음. 다 만든 뒤 모두 다시 읽어 확인하고, 하나라도 틀리면 모두 지움</summary>
        public static List<Piece> Split(string file, IList<string> dirs, int k, int m, Prog prog, CancellationToken ct)
        {
            if (k < 1 || m < 0 || k + m < 2 || k + m > Most) throw new ArgumentException(I18n.F("조각은 2개에서 {0}개까지 만들 수 있습니다.", Most)); file = Path.GetFullPath(file); var was = new FileInfo(file); long size = was.Length; var time = was.LastWriteTime; if (size == 0) throw new IOException(I18n.T("빈 파일은 나눌 수 없습니다.")); string name = Path.GetFileName(file); while (Encoding.UTF8.GetByteCount(name) > 900) name = name.Substring(1);
            int n = k + m, block = (int)Math.Min(1 << 16, Math.Max(64, (size + k - 1) / k + 63 & ~63L)); long lines = Lines(size, k, block), total = size * 2, done = 0; var ps = new List<Piece>(); var tmp = new List<string>(); var made = new List<string>();
            for (int i = 0; i < n; i++) { string d = Path.GetFullPath(dirs[i % dirs.Count]); Directory.CreateDirectory(d); string to = Path.Combine(d, NameOf(name, i, n)); if (File.Exists(to)) throw new IOException(I18n.F("{0} 이(가) 이미 있습니다.", to)); ps.Add(new Piece { File = to, Name = name, Index = i, K = k, M = m, Block = block, Size = size, Stripes = lines, Time = time }); }
            foreach (var g in ps.GroupBy(p => Path.GetDirectoryName(p.File), Zip.Names)) { long free = Disk.Free(g.Key), need = g.Sum(p => p.Length); if (free >= 0 && need > free) throw new IOException(I18n.F("남은 공간이 모자라 나누지 않았습니다 (필요 {0}, 남음 {1}).", Kit.Size(need), Kit.Size(free))); }
            var outs = new FileStream[n];
            try
            {
                using (var sha = SHA256.Create()) using (var f = In(file))
                {
                    for (int i = 0; i < n; i++) { string t = Disk.Temp(ps[i].File); outs[i] = new FileStream(Disk.L(t), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 17); tmp.Add(t); outs[i].Write(new byte[Head], 0, Head); }
                    int wide = k * block, batch = (int)Math.Max(1, Math.Min(Math.Min(lines, 64), (24L << 20) / ((long)n * block))); var data = new byte[batch * (long)wide]; var made_ = Enumerable.Range(0, m).Select(_ => new byte[batch * block]).ToArray(); var rows = Enumerable.Range(k, m).Select(i => RowOf(i, k)).ToArray(); var po = new ParallelOptions { MaxDegreeOfParallelism = Zip.Threads }; long left = size;
                    for (long at = 0; at < lines; at += batch)
                    {
                        ct.ThrowIfCancellationRequested(); int c = (int)Math.Min(batch, lines - at); long want = Math.Min((long)c * wide, left); int got = Full(f, data, 0, (int)want); if (got < want) throw new IOException(I18n.T("나누는 동안 파일이 바뀌었습니다. 다시 해 주세요.")); left -= got; sha.TransformBlock(data, 0, got, null, 0); if (got < c * wide) Array.Clear(data, got, c * wide - got);
                        Parallel.For(0, c * m, po, x => { int s = x / m, r = x % m; Array.Clear(made_[r], s * block, block); for (int j = 0; j < k; j++) Add(made_[r], s * block, data, s * wide + j * block, block, rows[r][j]); });
                        for (int i = 0; i < n; i++) for (int s = 0; s < c; s++) { var b = i < k ? data : made_[i - k]; int o = i < k ? s * wide + i * block : s * block; outs[i].Write(b, o, block); outs[i].Write(BitConverter.GetBytes(Crc32.Update(0, b, o, block)), 0, 4); }
                        done += got; prog?.Invoke(done, total, name);
                    }
                    if (f.ReadByte() >= 0) throw new IOException(I18n.T("나누는 동안 파일이 바뀌었습니다. 다시 해 주세요.")); sha.TransformFinalBlock(data, 0, 0); var now = new FileInfo(file); if (now.Length != size || now.LastWriteTime != time) throw new IOException(I18n.T("나누는 동안 파일이 바뀌었습니다. 다시 해 주세요."));
                    // 묶음 표시는 내용으로 정함: 같은 파일을 같은 수로 나누면 조각을 서로 바꿔 쓸 수 있음
                    string id; using (var h = SHA256.Create()) id = BitConverter.ToString(h.ComputeHash(sha.Hash.Concat(BitConverter.GetBytes(size)).Concat(new[] { (byte)k, (byte)m }).Concat(BitConverter.GetBytes(block)).Concat(Encoding.UTF8.GetBytes(name)).ToArray()), 0, 16).Replace("-", "").ToLowerInvariant();
                    for (int i = 0; i < n; i++) { ps[i].Sha = sha.Hash; ps[i].Id = id; var h = Header(ps[i]); outs[i].Write(h, 0, Head); outs[i].Position = 0; outs[i].Write(h, 0, Head); outs[i].Flush(true); outs[i].Dispose(); outs[i] = null; }
                }
                var mine = ps.Select((p, i) => { var q = Read(tmp[i]); if (q == null || q.Id != p.Id || q.Index != i) throw new IOException(I18n.F("만든 조각을 다시 읽어 보니 달라서 모두 지웠습니다: {0}", Path.GetFileName(p.File))); return q; }).ToList(); long read = 0; Check(mine, (d, t, s) => prog?.Invoke(size + (long)((double)(read = d) / Math.Max(1, t) * size), total, I18n.T("다시 읽어 확인하는 중…")), ct); if (mine.Any(p => p.Bad > 0)) throw new IOException(I18n.F("만든 조각을 다시 읽어 보니 달라서 모두 지웠습니다: {0}", Path.GetFileName(ps[mine.FindIndex(p => p.Bad > 0)].File)));
                for (int i = 0; i < n; i++) { Disk.Put(tmp[i], ps[i].File, false); made.Add(ps[i].File); } return ps;
            }
            catch (Exception ex) { foreach (var o in outs) o?.Dispose(); foreach (var t in tmp.Concat(made)) try { File.Delete(Disk.L(t)); } catch (IOException) { } catch (UnauthorizedAccessException) { } if (Disk.Full(ex)) throw new IOException(I18n.T("디스크가 가득 차 나누기를 멈췄습니다. 만들던 조각은 지웠습니다."), ex); throw; }
        }

        /// <summary>조각마다 상한 블록을 셈 (p.Bad)</summary>
        public static void Check(List<Piece> ps, Prog prog, CancellationToken ct)
        {
            long total = ps.Sum(p => p.Stripes), done = 0; Parallel.ForEach(ps, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Zip.Threads), CancellationToken = ct }, p => { ct.ThrowIfCancellationRequested(); long bad = 0; var b = new byte[p.Block + 4]; try { using (var f = In(p.File)) { f.Position = Head; for (long s = 0; s < p.Stripes; s++) { ct.ThrowIfCancellationRequested(); if (Full(f, b, 0, b.Length) < b.Length || Crc32.Update(0, b, 0, p.Block) != BitConverter.ToUInt32(b, p.Block)) bad++; long d = Interlocked.Increment(ref done); if ((d & 63) == 0) prog?.Invoke(d, total, Path.GetFileName(p.File)); } } } catch (IOException) { bad = p.Stripes; } p.Bad = bad; });
        }

        // ── 되살리기 ──
        /// <summary>원본 블록을 줄마다 차례로 넘김. 성한 블록이 줄마다 K 개 있으면 됨. 반환 = 다른 조각으로 고친 블록 수</summary>
        static long Walk(List<Piece> ps, Prog prog, CancellationToken ct, Action<byte[][], long> line)
        {
            var z = ps[0]; int k = z.K; if (ps.Count < k) throw new IOException(I18n.F("조각이 모자랍니다. {0}개가 있어야 하는데 {1}개뿐입니다.", k, ps.Count)); var fs = new FileStream[ps.Count]; long fixed_ = 0; var solved = new Dictionary<string, byte[][]>();
            try
            {
                for (int i = 0; i < ps.Count; i++) fs[i] = In(ps[i].File); var raw = ps.Select(_ => new byte[z.Block + 4]).ToArray(); var data = Enumerable.Range(0, k).Select(_ => new byte[z.Block]).ToArray(); var ok = new bool[ps.Count];
                for (long s = 0; s < z.Stripes; s++)
                {
                    ct.ThrowIfCancellationRequested(); int good = 0;
                    for (int i = 0; i < ps.Count && good < k; i++) { ok[i] = false; try { fs[i].Position = Head + s * (z.Block + 4L); if (Full(fs[i], raw[i], 0, raw[i].Length) == raw[i].Length && Crc32.Update(0, raw[i], 0, z.Block) == BitConverter.ToUInt32(raw[i], z.Block)) { ok[i] = true; good++; } else fixed_++; } catch (IOException) { fixed_++; } if (good == k) for (int j = i + 1; j < ps.Count; j++) ok[j] = false; }
                    if (good < k) throw new IOException(I18n.F("조각이 너무 많이 상해 되살릴 수 없습니다 ({0} 부근). 다른 조각을 더 찾아 주세요.", Kit.Size(s * k * z.Block)));
                    var have = Enumerable.Range(0, ps.Count).Where(i => ok[i]).ToArray(); byte[][] inv = null; if (have.Any(i => ps[i].Index >= k)) { string key = string.Join(",", have); if (!solved.TryGetValue(key, out inv)) solved[key] = inv = Solve(have.Select(i => ps[i].Index).ToArray(), k); }
                    var lost = new List<int>(); for (int j = 0; j < k; j++) { int at = Array.FindIndex(have, i => ps[i].Index == j); if (at >= 0) Buffer.BlockCopy(raw[have[at]], 0, data[j], 0, z.Block); else lost.Add(j); }
                    void One(int j) { Array.Clear(data[j], 0, z.Block); for (int i = 0; i < k; i++) Add(data[j], 0, raw[have[i]], 0, z.Block, inv[j][i]); } if (lost.Count > 1) Parallel.ForEach(lost, new ParallelOptions { MaxDegreeOfParallelism = Zip.Threads }, One); else foreach (int j in lost) One(j);
                    line(data, s); prog?.Invoke(Math.Min(z.Size, (s + 1) * k * z.Block), z.Size, z.Name);
                }
                return fixed_;
            }
            finally { foreach (var f in fs) f?.Dispose(); }
        }

        /// <summary>조각으로 원본을 되살림. 끝까지 만든 뒤 SHA-256 이 맞을 때만 제 이름으로. 같은 이름이 있으면 (2)</summary>
        public static OpResult Join(List<Piece> ps, string dir, Prog prog, CancellationToken ct)
        {
            if (ps.Count == 0) throw new IOException(I18n.T("조각을 찾지 못했습니다.")); var sw = System.Diagnostics.Stopwatch.StartNew(); var z = ps[0]; string to = Zip.SafeJoin(dir, z.Name.Replace('\\', '/').Split('/').Last()); if (to == null) throw new IOException(I18n.T("조각에 적힌 이름이 이상합니다.")); Directory.CreateDirectory(dir); to = Zip.Unique(to); string tmp = Disk.Temp(to); long left = z.Size, fix;
            long free = Disk.Free(Path.GetFullPath(dir)); if (free >= 0 && z.Size > free) throw new IOException(I18n.F("남은 공간이 모자라 풀지 않았습니다 (필요 {0}, 남음 {1}).", Kit.Size(z.Size), Kit.Size(free)));
            try
            {
                using (var sha = SHA256.Create()) using (var o = new FileStream(Disk.L(tmp), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    fix = Walk(ps, prog, ct, (d, _) => { foreach (var b in d) { int n = (int)Math.Min(left, b.Length); if (n == 0) break; o.Write(b, 0, n); sha.TransformBlock(b, 0, n, null, 0); left -= n; } }); o.Flush(true); sha.TransformFinalBlock(new byte[0], 0, 0); if (left != 0 || !sha.Hash.SequenceEqual(z.Sha)) throw new InvalidDataException(I18n.T("되살린 파일이 원본과 달라 남기지 않았습니다. 조각이 바뀌었을 수 있습니다."));
                }
                try { File.SetLastWriteTime(Disk.L(tmp), z.Time); } catch (IOException) { } catch (ArgumentOutOfRangeException) { }
#if !LINUX
                if (Labs.PassZone) foreach (var p in ps) if (Labs.CopyZone(p.File, new[] { tmp }) > 0) break;
#endif
                Disk.Put(tmp, to, false);
            }
            catch (Exception ex) { try { File.Delete(Disk.L(tmp)); } catch (IOException) { } if (Disk.Full(ex)) throw new IOException(I18n.T("디스크가 가득 차 멈췄습니다. 만들던 파일은 지웠습니다."), ex); throw; }
            var r = new OpResult { Output = to, Files = 1, Bytes = z.Size, Verified = true, Time = sw.Elapsed }; if (fix > 0) r.Notes.Add(I18n.F("상한 곳 {0}군데를 다른 조각으로 고쳤습니다", fix)); return r;
        }

        /// <summary>없거나 상한 조각을 다시 만듦 (있는 조각은 건드리지 않음). 반환 = 만든 조각</summary>
        public static List<string> Refill(List<Piece> ps, string dir, Prog prog, CancellationToken ct)
        {
            if (ps.Count == 0) throw new IOException(I18n.T("조각을 찾지 못했습니다.")); Check(ps, null, ct); var z = ps[0]; int n = z.K + z.M; var need = Enumerable.Range(0, n).Where(i => !ps.Any(p => p.Index == i && p.Bad == 0 && new FileInfo(p.File).Length == p.Length)).ToList(); var outs = new List<FileStream>(); var tmp = new List<string>(); var made = new List<string>(); if (need.Count == 0) return made; Directory.CreateDirectory(dir);
            try
            {
                var np = need.Select(i => new Piece { Index = i, K = z.K, M = z.M, Block = z.Block, Size = z.Size, Stripes = z.Stripes, Sha = z.Sha, Id = z.Id, Name = z.Name, Time = z.Time }).ToList(); foreach (var p in np) { string leaf = Path.GetFileName(Zip.SafeJoin(dir, z.Name.Replace('\\', '/').Split('/').Last()) ?? "file"); p.File = Path.Combine(Path.GetFullPath(dir), NameOf(leaf, p.Index, n)); string t = Disk.Temp(p.File); outs.Add(new FileStream(Disk.L(t), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 17)); tmp.Add(t); outs.Last().Write(Header(p), 0, Head); }
                var rows = need.Select(i => RowOf(i, z.K)).ToArray(); var buf = new byte[z.Block]; using (var sha = SHA256.Create())
                {
                    long left = z.Size; Walk(ps, prog, ct, (d, _) => { foreach (var b in d) { int c = (int)Math.Min(left, b.Length); sha.TransformBlock(b, 0, c, null, 0); left -= c; } for (int i = 0; i < rows.Length; i++) { Array.Clear(buf, 0, buf.Length); for (int j = 0; j < z.K; j++) Add(buf, 0, d[j], 0, z.Block, rows[i][j]); outs[i].Write(buf, 0, z.Block); outs[i].Write(BitConverter.GetBytes(Crc32.Update(0, buf, 0, z.Block)), 0, 4); } });
                    sha.TransformFinalBlock(buf, 0, 0); if (!sha.Hash.SequenceEqual(z.Sha)) throw new InvalidDataException(I18n.T("되살린 파일이 원본과 달라 남기지 않았습니다. 조각이 바뀌었을 수 있습니다."));
                }
                for (int i = 0; i < np.Count; i++) { outs[i].Write(Header(np[i]), 0, Head); outs[i].Flush(true); outs[i].Dispose(); }
                for (int i = 0; i < np.Count; i++) { var old = File.Exists(np[i].File) ? Read(np[i].File) : null; string to = old != null && old.Id == z.Id ? np[i].File : Zip.Unique(np[i].File); Disk.Put(tmp[i], to, old != null && old.Id == z.Id); made.Add(to); } return made;
            }
            catch { foreach (var o in outs) o.Dispose(); foreach (var t in tmp) try { File.Delete(Disk.L(t)); } catch (IOException) { } throw; }
        }
    }
}
