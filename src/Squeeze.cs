// 빡빡하게 만드는 deflate: 나온 것은 보통 deflate 라 어느 프로그램에서나 열림. 모든 일치를 찾아 두고(이진 나무) 비트 수가 가장 적은 길을 고름.
// 512 KB 조각마다 따로 압축해(앞 32 KB 를 사전으로) 큰 파일 하나도 여러 코어로 함. effort 0 = 재빨리(긴 일치만), 1 · 2 = 가장 적은 비트를 2 · 5번 되풀이해 찾음
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ZipNow
{
    public static unsafe class Squeeze
    {
        public const int Chunk = 512 << 10, Win = 32768; const int Most = 258, Lits = 288, Dists = 30, Scale = 256;
        static readonly byte[] LenSym = new byte[Most + 1], LenBits = new byte[29], DistBits = new byte[30], DSmall = new byte[512]; static readonly ushort[] LenBase = new ushort[29], DistBase = new ushort[30];
        static readonly byte[] Order = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 }, FixL = new byte[Lits], FixD = new byte[Dists];
        static Squeeze()
        {
            int l = 3; for (int i = 0; i < 28; i++) { LenBits[i] = (byte)(i < 8 ? 0 : (i - 4) / 4); LenBase[i] = (ushort)l; for (int k = 0; k < 1 << LenBits[i] && l <= Most; k++) LenSym[l++] = (byte)i; } LenBits[28] = 0; LenBase[28] = 258; LenSym[258] = 28;
            int d = 1; for (int i = 0; i < 30; i++) { DistBits[i] = (byte)(i < 4 ? 0 : (i - 2) / 2); DistBase[i] = (ushort)d; d += 1 << DistBits[i]; }
            for (int i = 0, x = 1; x <= 256; x++) { while (i < 29 && x >= DistBase[i + 1]) i++; DSmall[x - 1] = (byte)i; } for (int i = 16, x = 0; x < 256; x++) { while (i < 29 && (x << 7) + 1 >= DistBase[i + 1]) i++; DSmall[256 + x] = (byte)i; }
            for (int i = 0; i < Lits; i++) FixL[i] = (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8); for (int i = 0; i < Dists; i++) FixD[i] = 5;
        }
        static int DSym(int d) => d <= 256 ? DSmall[d - 1] : DSmall[256 + (d - 1 >> 7)];

        sealed class Work
        {
            public readonly int[] H3 = new int[1 << 15], H4 = new int[1 << 16], Kid = new int[Win * 2], At = new int[Chunk + 2], Cost = new int[Chunk + 2], Pick = new int[Chunk + 2], Tok = new int[Chunk + 2], Best = new int[Chunk + 2]; public int[] M = new int[Chunk * 4];
            public readonly int[] LC = new int[Lits], DC = new int[Dists], LenC = new int[Most + 1]; public byte[] Out = new byte[Chunk + 4096]; public int N; public ulong Bits; public int Have;
        }
        static readonly ConcurrentBag<Work> Pool = new ConcurrentBag<Work>();
        /// <summary>쓰고 남은 작업 공간을 놓아 줌 (하나가 14 MB 쯤)</summary>
        public static void Free() { while (Pool.TryTake(out _)) { } }

        /// <summary>b[dict .. dict+n) 을 deflate 로. 그 앞 dict 바이트(32 KB 까지)는 사전. last 가 아니면 바이트 경계로 끝나 뒤에 이어 붙일 수 있음</summary>
        public static byte[] Pack(byte[] b, int dict, int n, bool last, int effort)
        {
            if (!Pool.TryTake(out var w)) w = new Work(); w.N = 0; w.Bits = 0; w.Have = 0;
            try
            {
                if (n == 0) { if (last) { Put(w, 3, 3); Put(w, 0, 7); } } else fixed (byte* p = b) Run(w, p, dict, dict + n, last, effort); if (!last) { Put(w, 0, 3); Align(w); Raw(w, 0); Raw(w, 0); Raw(w, 255); Raw(w, 255); } Align(w); var r = new byte[w.N]; Buffer.BlockCopy(w.Out, 0, r, 0, w.N); return r;
            }
            finally { Pool.Add(w); }
        }

        // ── 비트 쓰기 ──
        static void Put(Work w, uint v, int n) { w.Bits |= (ulong)v << w.Have; w.Have += n; if (w.Have >= 32) Flush(w); }
        static void Flush(Work w) { if (w.N + 8 > w.Out.Length) Array.Resize(ref w.Out, w.Out.Length * 2); while (w.Have >= 8) { w.Out[w.N++] = (byte)w.Bits; w.Bits >>= 8; w.Have -= 8; } }
        static void Align(Work w) { if ((w.Have & 7) != 0) w.Have += 8 - (w.Have & 7); Flush(w); }
        static void Raw(Work w, byte v) { if (w.N + 8 > w.Out.Length) Array.Resize(ref w.Out, w.Out.Length * 2); w.Out[w.N++] = v; }

        static uint U32(byte* p) => *(uint*)p; static int Hash4(byte* p) => (int)(U32(p) * 0x9E3779B1u >> 16); static int Hash3(byte* p) => (int)((U32(p) & 0xFFFFFF) * 0x9E3779B1u >> 17);
        static int Same(byte* a, byte* b, int from, int max)
        {
            int n = from; while (n + 8 <= max) { ulong x = *(ulong*)(a + n) ^ *(ulong*)(b + n); if (x != 0) { while ((x & 255) == 0) { n++; x >>= 8; } return n; } n += 8; } while (n < max && a[n] == b[n]) n++; return n;
        }

        /// <summary>이 자리에서 시작하는 일치들을 m 에 (긴 것일수록 뒤에). 반환 = 적은 뒤의 자리</summary>
        static int Find(Work w, byte* p, int pos, int end, int nice, int depth, int* h3, int* h4, int* kid, int* m, int k)
        {
            int max = Math.Min(Most, end - pos); if (max < 5) return k; byte* s = p + pos; int best = 2; if (nice > max) nice = max;
            int a = Hash3(s), c3 = h3[a]; h3[a] = pos; if (c3 >= 0 && pos - c3 < Win && ((U32(s) ^ U32(p + c3)) & 0xFFFFFF) == 0) { best = 3; m[k++] = 3 << 16 | pos - c3; }
            a = Hash4(s); int cur = h4[a]; h4[a] = pos; int* less = kid + 2 * (pos & Win - 1), more = less + 1; int ln = 0, lo = 0, hi = 0, cut = pos - Win;
            while (true)
            {
                if (cur < 0 || cur <= cut) { *less = -1; *more = -1; return k; } byte* q = p + cur; int* pair = kid + 2 * (cur & Win - 1);
                if (q[ln] == s[ln]) { ln = Same(s, q, ln + 1, max); if (ln > best) { best = ln; m[k++] = ln << 16 | pos - cur; if (ln >= nice) { *less = pair[0]; *more = pair[1]; return k; } } else if (ln >= max) { *less = pair[0]; *more = pair[1]; return k; } }
                if (q[ln] < s[ln]) { *less = cur; less = pair + 1; cur = *less; lo = ln; if (hi < ln) ln = hi; } else { *more = cur; more = pair; cur = *more; hi = ln; if (lo < ln) ln = lo; } if (--depth == 0) { *less = -1; *more = -1; return k; }
            }
        }

        static void Run(Work w, byte* p, int from, int end, bool last, int effort)
        {
            int n = end - from, toks = 0; fixed (int* h3 = w.H3, h4 = w.H4, kid = w.Kid, at = w.At, tok = w.Tok)
            {
                for (int i = 0; i < w.H4.Length; i++) h4[i] = -1;
                if (effort == 0) toks = Quick(p, from, end, h4, kid, tok);
                else
                {
                    for (int i = 0; i < w.H3.Length; i++) h3[i] = -1; int nice = effort == 1 ? 80 : 160, depth = effort == 1 ? 24 : 96, k = 0, skip = 0;
                    for (int i = 0; i < from; i++) { if (w.M.Length < 300) break; fixed (int* m = w.M) Find(w, p, i, end, nice, 8, h3, h4, kid, m, 0); }
                    for (int i = 0; i < n; i++)
                    {
                        if (k + 300 > w.M.Length) Array.Resize(ref w.M, w.M.Length * 2); at[i] = k; fixed (int* m = w.M) { int e = Find(w, p, from + i, end, nice, skip > 0 ? 8 : depth, h3, h4, kid, m, k); if (skip > 0) { skip--; continue; } k = e; if (k > at[i] && m[k - 1] >> 16 >= nice) skip = (m[k - 1] >> 16) - 1; }
                    }
                    at[n] = k; fixed (int* m = w.M)   // 첫 길: 긴 것부터, 다음 자리가 더 길면 한 글자 미룸
                        for (int i = 0; i < n;) { int l = at[i + 1] > at[i] ? m[at[i + 1] - 1] : 0, x = l >> 16, y = i + 1 < n && at[i + 2] > at[i + 1] ? m[at[i + 2] - 1] >> 16 : 0; if (x < 3 || y > x || x == 3 && (l & 0xFFFF) > 8192) { tok[toks++] = 1 << 16; i++; } else { tok[toks++] = l; i += x; } }
                }
            }
            // 통계가 비슷한 이웃끼리 묶어 블록을 나눔
            const int Unit = 2048; int units = Math.Max(1, (toks + Unit / 2) / Unit); var bl = new List<Block>(units); int pos = from, t = 0;
            for (int u = 0; u < units; u++) { var x = new Block { From = pos, T0 = t }; int te = u == units - 1 ? toks : t + Unit; for (; t < te; t++) { int v = w.Tok[t]; x.Add(v, p[pos]); pos += v >> 16; } x.To = pos; x.T1 = t; x.L[256] = 1; x.Cost = Price(x.L, x.D); bl.Add(x); }
            while (bl.Count > 1)
            {
                double gain = 0; int which = -1; for (int i = 0; i + 1 < bl.Count; i++) { if (bl[i].Join == null) { bl[i].Join = Block.Sum(bl[i], bl[i + 1]); bl[i].Join.Cost = Price(bl[i].Join.L, bl[i].Join.D); } double g = bl[i].Cost + bl[i + 1].Cost - bl[i].Join.Cost; if (g > gain) { gain = g; which = i; } }
                if (which < 0) break; bl[which] = bl[which].Join; bl[which].Join = null; bl.RemoveAt(which + 1); if (which > 0) bl[which - 1].Join = null;
            }
            for (int i = 0; i < bl.Count; i++) { var x = bl[i]; if (effort > 0) Shortest(w, p, from, x, effort == 1 ? 2 : 5); else { x.Tok = w.Tok; } Write(w, p, x, last && i == bl.Count - 1); }
        }
        sealed class Block
        {
            public int From, To, T0, T1; public readonly int[] L = new int[Lits], D = new int[Dists]; public double Cost; public Block Join; public int[] Tok; public void Add(int v, byte lit) { int l = v >> 16; if (l < 3) L[lit]++; else { L[257 + LenSym[l]]++; D[DSym(v & 0xFFFF)]++; } }
            public static Block Sum(Block a, Block b) { var r = new Block { From = a.From, To = b.To, T0 = a.T0, T1 = b.T1 }; for (int i = 0; i < Lits; i++) r.L[i] = a.L[i] + b.L[i]; for (int i = 0; i < Dists; i++) r.D[i] = a.D[i] + b.D[i]; r.L[256] = 1; return r; }
        }
        /// <summary>어림한 비트 수 (엔트로피 + 표의 크기)</summary>
        static double Price(int[] l, int[] d) { double c = 60; for (int k = 0; k < 2; k++) { var f = k == 0 ? l : d; double t = 0, s = 0; int used = 0; foreach (int x in f) if (x > 0) { t += x; used++; } if (t == 0) continue; foreach (int x in f) if (x > 0) s += x * Math.Log(t / x, 2); c += s + used * 3.3; } return c; }

        /// <summary>재빨리: 해시 사슬 16개까지 보고, 다음 자리가 더 길면 한 글자 미룸</summary>
        static int Quick(byte* p, int from, int end, int* h4, int* prev, int* tok)
        {
            int n = 0, i = Math.Max(0, from - Win + 1); for (; i < from && i + 4 <= end; i++) { int h = Hash4(p + i); prev[i & Win - 1] = h4[h]; h4[h] = i; } i = from; int pend = 0;   // pend = 앞 자리에서 찾아 둔 일치
            while (i < end)
            {
                int best = 0, dist = 0, max = Math.Min(Most, end - i), had = pend >> 16; if (max >= 4)
                {
                    byte* s = p + i; int h = Hash4(s), c = h4[h]; prev[i & Win - 1] = c; h4[h] = i; if (had < 64) for (int k = had >= 12 ? 4 : 16; c >= 0 && i - c < Win && k > 0; c = prev[c & Win - 1], k--) { byte* q = p + c; if (U32(q) != U32(s) || best > 0 && q[best] != s[best]) continue; int l = Same(s, q, 4, max); if (l > best) { best = l; dist = i - c; if (l >= max || l >= 128) break; } }
                    if (best == 4 && dist > 16384) best = 0;
                }
                if (had > 0) { if (best > had) { tok[n++] = 1 << 16; pend = best << 16 | dist; i++; continue; } tok[n++] = pend; int to = i - 1 + had; for (i++; i < to; i++) if (i + 4 <= end) { int h = Hash4(p + i); prev[i & Win - 1] = h4[h]; h4[h] = i; } pend = 0; continue; }
                if (best >= 4) { pend = best << 16 | dist; i++; if (i >= end) { tok[n++] = pend; } continue; } tok[n++] = 1 << 16; i++;
            }
            return n;
        }

        /// <summary>찾아 둔 일치들 가운데 비트 수가 가장 적은 길. 지난번에 나온 통계로 값을 매겨 되풀이</summary>
        static void Shortest(Work w, byte* p, int from, Block x, int times)
        {
            int s = x.From - from, e = x.To - from; double best = double.MaxValue; int bestN = 0; var l = x.L; var d = x.D; if (x.Tok == null) x.Tok = w.Best;
            fixed (int* cost = w.Cost, pick = w.Pick, lc = w.LC, dc = w.DC, lenc = w.LenC, m = w.M, at = w.At)
                for (int it = 0; it < times; it++)
                {
                    Bits(l, lc); Bits(d, dc); for (int i = 3; i <= Most; i++) { int y = LenSym[i]; lenc[i] = lc[257 + y] + LenBits[y] * Scale; } for (int i = 0; i < Dists; i++) dc[i] += DistBits[i] * Scale; cost[e] = 0;
                    for (int i = e - 1; i >= s; i--)
                    {
                        int c = lc[p[from + i]] + cost[i + 1], ch = 1 << 16, len = 3; for (int k = at[i], ke = at[i + 1]; k < ke; k++) { int v = m[k], top = Math.Min(v >> 16, e - i), ds = v & 0xFFFF, dd = dc[DSym(ds)]; for (; len <= top; len++) { int g = dd + lenc[len] + cost[i + len]; if (g < c) { c = g; ch = len << 16 | ds; } } } cost[i] = c; pick[i] = ch;
                    }
                    var nl = new int[Lits]; var nd = new int[Dists]; nl[256] = 1; int n = 0; for (int i = s; i < e;) { int v = pick[i], g = v >> 16; if (g < 3) nl[p[from + i]]++; else { nl[257 + LenSym[g]]++; nd[DSym(v & 0xFFFF)]++; } i += g; n++; }
                    double now = Price(nl, nd) + Extra(nl, nd); if (now < best - 1) { best = now; bestN = 0; for (int i = s; i < e; i += pick[i] >> 16) w.Best[bestN++] = pick[i]; Array.Copy(nl, x.L, Lits); Array.Copy(nd, x.D, Dists); } else if (it > 1) break; l = nl; d = nd;
                }
            x.Tok = w.Best; x.T0 = 0; x.T1 = bestN;
        }
        static double Extra(int[] l, int[] d) { double c = 0; for (int i = 0; i < 29; i++) c += (double)l[257 + i] * LenBits[i]; for (int i = 0; i < Dists; i++) c += (double)d[i] * DistBits[i]; return c; }
        static void Bits(int[] f, int* c) { double t = 0; foreach (int x in f) t += x; t = Math.Max(t, 1); double lg = Math.Log(t + f.Length * .1, 2); for (int i = 0; i < f.Length; i++) c[i] = (int)(Math.Min(15, Math.Max(.1, lg - Math.Log(f[i] > 0 ? f[i] : .3, 2))) * Scale); }

        // ── 허프만 ──
        /// <summary>부호 길이 (limit 비트까지). 쓰인 글자가 둘보다 적으면 둘로 채움: 까다로운 프로그램도 읽게</summary>
        static byte[] Lengths(int[] f, int limit)
        {
            int n = 0; var sym = new int[f.Length]; var key = new int[f.Length]; for (int i = 0; i < f.Length; i++) if (f[i] > 0) { sym[n] = i; key[n++] = f[i]; } for (int i = 0; n < 2; i++) if (f[i] == 0) { sym[n] = i; key[n++] = 1; }
            Array.Sort(key, sym, 0, n); var a = new long[n]; for (int i = 0; i < n; i++) a[i] = key[i]; var r = new byte[f.Length];
            // Moffat · Katajainen: 제자리에서 최소 부호 길이
            if (n == 2) { a[0] = a[1] = 1; }
            else
            {
                a[0] += a[1]; int root = 0, leaf = 2, next; for (next = 1; next < n - 1; next++) { if (leaf >= n || a[root] < a[leaf]) { a[next] = a[root]; a[root++] = next; } else a[next] = a[leaf++]; if (leaf >= n || root < next && a[root] < a[leaf]) { a[next] += a[root]; a[root++] = next; } else a[next] += a[leaf++]; }
                a[n - 2] = 0; for (next = n - 3; next >= 0; next--) a[next] = a[a[next]] + 1; int avail = 1, used = 0, depth = 0; root = n - 2; next = n - 1; while (avail > 0) { while (root >= 0 && a[root] == depth) { used++; root--; } while (avail > used) { a[next--] = depth; avail--; } avail = 2 * used; depth++; used = 0; }
            }
            var cnt = new int[64]; for (int i = 0; i < n; i++) cnt[Math.Min(63, a[i])]++; for (int i = limit + 1; i < 64; i++) { cnt[limit] += cnt[i]; cnt[i] = 0; } long sum = 0; for (int i = 1; i <= limit; i++) sum += (long)cnt[i] << limit - i; while (sum > 1L << limit) { cnt[limit]--; for (int i = limit - 1; i > 0; i--) if (cnt[i] > 0) { cnt[i]--; cnt[i + 1] += 2; break; } sum--; }
            int at = n; for (int i = 1; i <= limit; i++) for (int k = cnt[i]; k > 0; k--) r[sym[--at]] = (byte)i; return r;
        }
        static uint[] Codes(byte[] l) { var c = new int[17]; foreach (var x in l) c[x]++; c[0] = 0; var next = new int[17]; for (int i = 1; i <= 16; i++) next[i] = next[i - 1] + c[i - 1] << 1; var r = new uint[l.Length]; for (int i = 0; i < l.Length; i++) if (l[i] > 0) { int v = next[l[i]]++; uint y = 0; for (int k = 0; k < l[i]; k++) y = y << 1 | (uint)(v >> k & 1); r[i] = y; } return r; }

        static void Write(Work w, byte* p, Block x, bool last)
        {
            var ll = Lengths(x.L, 15); var dl = Lengths(x.D, 15); int nl = 286, nd = 30; while (nl > 257 && ll[nl - 1] == 0) nl--; while (nd > 1 && dl[nd - 1] == 0) nd--;
            // 길이 표를 줄여 적기 (16 = 앞의 것 되풀이, 17 · 18 = 0 여럿)
            var all = new byte[nl + nd]; Buffer.BlockCopy(ll, 0, all, 0, nl); Buffer.BlockCopy(dl, 0, all, nl, nd); var rle = new List<int>(); var cf = new int[19];
            for (int i = 0; i < all.Length;)
            {
                int v = all[i], run = 1; while (i + run < all.Length && all[i + run] == v) run++; i += run; if (v == 0) while (run >= 11) { int k = Math.Min(run, 138); rle.Add(18 | k - 11 << 8); cf[18]++; run -= k; } if (v == 0) { if (run >= 3) { rle.Add(17 | run - 3 << 8); cf[17]++; run = 0; } }
                else { rle.Add(v); cf[v]++; run--; while (run >= 3) { int k = Math.Min(run, 6); if (run - k > 0 && run - k < 3 && run >= 6) k = run == 7 ? 4 : run == 8 ? 5 : k; rle.Add(16 | k - 3 << 8); cf[16]++; run -= k; } } while (run-- > 0) { rle.Add(v); cf[v]++; }
            }
            var cl = Lengths(cf, 7); int nc = 19; while (nc > 4 && cl[Order[nc - 1]] == 0) nc--; double extra = Extra(x.L, x.D), dyn = 17 + nc * 3 + extra, fix = 3 + extra; foreach (int r in rle) { int y = r & 255; dyn += cl[y] + (y == 16 ? 2 : y == 17 ? 3 : y == 18 ? 7 : 0); }
            for (int i = 0; i < Lits; i++) { dyn += (double)x.L[i] * ll[i]; fix += (double)x.L[i] * FixL[i]; } for (int i = 0; i < Dists; i++) { dyn += (double)x.D[i] * dl[i]; fix += x.D[i] * 5.0; }
            int size = x.To - x.From; double raw = size * 8.0 + (size / 65535 + 1) * 42.0;
            if (raw <= dyn && raw <= fix) { int at = x.From; while (at < x.To) { int k = Math.Min(65535, x.To - at); Put(w, last && at + k == x.To ? 1u : 0u, 3); Align(w); Raw(w, (byte)k); Raw(w, (byte)(k >> 8)); Raw(w, (byte)~k); Raw(w, (byte)(~k >> 8)); if (w.N + k + 8 > w.Out.Length) Array.Resize(ref w.Out, Math.Max(w.Out.Length * 2, w.N + k + 4096)); fixed (byte* o = w.Out) Buffer.MemoryCopy(p + at, o + w.N, k, k); w.N += k; at += k; } return; }
            if (fix <= dyn) { Put(w, last ? 3u : 2u, 3); ll = FixL; dl = FixD; }
            else { Put(w, last ? 5u : 4u, 3); Put(w, (uint)(nl - 257), 5); Put(w, (uint)(nd - 1), 5); Put(w, (uint)(nc - 4), 4); for (int i = 0; i < nc; i++) Put(w, cl[Order[i]], 3); var cc = Codes(cl); foreach (int r in rle) { int y = r & 255; Put(w, cc[y], cl[y]); if (y >= 16) Put(w, (uint)(r >> 8), y == 16 ? 2 : y == 17 ? 3 : 7); } }
            var lc = Codes(ll); var dc = Codes(dl); int pos = x.From; var tok = x.Tok;
            for (int i = x.T0; i < x.T1; i++) { int v = tok[i], l = v >> 16; if (l < 3) { byte c = p[pos++]; Put(w, lc[c], ll[c]); continue; } int s = LenSym[l], d = v & 0xFFFF, ds = DSym(d); Put(w, lc[257 + s], ll[257 + s]); if (LenBits[s] > 0) Put(w, (uint)(l - LenBase[s]), LenBits[s]); Put(w, dc[ds], dl[ds]); if (DistBits[ds] > 0) Put(w, (uint)(d - DistBase[ds]), DistBits[ds]); pos += l; }
            Put(w, lc[256], ll[256]);
        }

        /// <summary>여기에 쓰면 deflate 로 압축해 to 에 이어 씀 (조각마다 다른 코어). slots = 여러 파일이 함께 나눠 쓰는 코어 수</summary>
        internal static Line Out(Stream to, int effort, int width, SemaphoreSlim slots, CancellationToken ct, Action<int> done = null) => new Line(to, Chunk, Win, width, slots, ct, (b, dict, n, last) => Pack(b, dict, n, last, effort), done);
    }
}
