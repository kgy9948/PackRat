using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace ZipNow
{
    static partial class PackTests
    {
        /// <summary>망가뜨린 압축 파일 수백 개: 죽거나 멈추거나 폴더 밖에 쓰지 않고, 틀린 내용을 '이상 없음' 으로 내놓지 않는지</summary>
        static void T_Fuzz()
        {
            for (int i = 0; i < 4; i++) Put("f/a" + i + ".txt", string.Join(",", Enumerable.Range(i * 50, 900))); Put("f/r.bin", Rnd(3000, 4)); Put("f/한글/k.txt", "k"); var want = Tree(P("f")).Where(k => k.Value != "/").ToDictionary(k => k.Key, k => k.Value.Split('r')[0]);
            var rnd = new Random(20261226); int silent = 0, slow = 0; string worst = "";
            foreach (var ext in Made.Concat(new[] { ".pw.zip" }))
            {
                string z = P("z" + ext); Archive.Create(z, new[] { P("f") }, 5, ext == ".pw.zip" ? "pw" : null, null, No); var good = Raw(z); string x = P("x" + ext);
                for (int n = 0; n < 60; n++)
                {
                    var b = (byte[])good.Clone(); int mode = n % 6;
                    if (mode == 0) b = b.Take(rnd.Next(b.Length)).ToArray(); else if (mode == 5) b = b.Concat(Rnd(rnd.Next(1, 300), n)).ToArray();
                    else for (int k = 0; k < (mode == 1 ? 1 : mode == 2 ? 8 : 40); k++) { int at = mode == 4 ? Math.Max(0, b.Length - 1 - rnd.Next(Math.Min(400, b.Length))) : rnd.Next(b.Length); b[at] = mode == 3 ? (byte)0xFF : (byte)rnd.Next(256); }
                    File.WriteAllBytes(x, b); string o = P("fo"); var sw = Stopwatch.StartNew(); bool said = true; var cts = new CancellationTokenSource(20000);
                    try { var a = Archive.Open(x, ext == ".pw.zip" ? "pw" : null); var r = Archive.Extract(a, o, null, Conflict.Overwrite, null, cts.Token); said = r.Errors.Count > 0; }
                    catch (OperationCanceledException) { slow++; } catch (Exception e) when (!(e is OutOfMemoryException) && !(e is NullReferenceException) && !(e is IndexOutOfRangeException)) { }
                    if (sw.Elapsed.TotalSeconds > 5) slow++;
                    if (!said && Directory.Exists(o))
                    {
                        var got = Tree(o); foreach (var f in want) { var g = got.Where(q => q.Key.EndsWith("/" + f.Key) || q.Key == f.Key).Select(q => q.Value.Split('r')[0]).FirstOrDefault(); if (g == null || g.Substring(0, 95) != f.Value.Substring(0, 95)) { if (ext == ".tar") break; /* tar 에는 내용의 확인값이 없음 */ silent++; worst = ext + " mode " + mode + " #" + n + " " + f.Key; File.Copy(x, Path.Combine(Path.GetDirectoryName(W), "silent-" + n + ext), true); Console.WriteLine("     silent: " + worst + " got " + string.Join(" ", got.Keys.Take(5))); break; } }
                    }
                    Disk.Wipe(o);
                }
            }
            Is("damaged archives: none taken for whole", silent == 0, silent + " " + worst); Is("none hangs", slow == 0, slow); Is("nothing outside", Directory.GetFileSystemEntries(W).All(e => new[] { "f", "fo" }.Contains(Path.GetFileName(e)) || Path.GetFileName(e)[1] == '.'), string.Join(" ", Directory.GetFileSystemEntries(W).Select(Path.GetFileName)));
            // 적힌 크기가 어마어마한 항목: 공간을 먼저 봄
            string big = P("bomb.zip"); Mk(big, P("f", "a0.txt")); var c = Raw(big); int cd = Find(c, new byte[] { 0x50, 0x4B, 1, 2 }); for (int i = 24; i < 28; i++) c[cd + i] = 0xFE; File.WriteAllBytes(big, c); var br = Try2(() => Ex(big, P("bomb"))); Is("wrong declared size is an error", br == null || br.Errors.Count > 0);
        }
        /// <summary>오래 두드리기: PACK_FUZZ=분, PACK_SEEDS=본보기 압축 파일 폴더(다른 프로그램이 만든 것). 열기 · 살펴보기 · 풀기가 예상한 오류만 내고, 멈추거나 밖에 쓰지 않는지</summary>
        static void T_Hammer()
        {
            if (!double.TryParse(Environment.GetEnvironmentVariable("PACK_FUZZ"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double min)) return; for (int i = 0; i < 4; i++) Put("f/a" + i + ".txt", string.Join(",", Enumerable.Range(i * 50, 900))); Put("f/r.bin", Rnd(3000, 4)); Put("f/한글/k.txt", "k"); var seeds = new List<(string ext, byte[] b)>();
            foreach (var ext in Made) { Archive.Create(P("z" + ext), new[] { P("f") }, 5, null, null, No); seeds.Add((ext, Raw(P("z" + ext)))); } Zip.Create(P("zp.zip"), new[] { P("f") }, Level.Normal, null, No, 0, null, "pw"); seeds.Add((".zip", Raw(P("zp.zip")))); var ps = Stash.Split(P("z.7z"), new[] { P("st") }, 2, 1, null, No); seeds.Add((".stash", Raw(ps[2].File))); string sd = Environment.GetEnvironmentVariable("PACK_SEEDS"); if (sd != null) foreach (var f in Directory.GetFiles(sd)) { string fn = Path.GetFileName(f); seeds.Add((fn.Substring(fn.IndexOf('.')), Raw(f))); }
            int seed = Environment.TickCount, n = 0, odd = 0, slow = 0, outside = 0, opened = 0; var rnd = new Random(seed); var sw = Stopwatch.StartNew(); string said = ""; var bits = new byte[][] { new byte[4], new byte[] { 255, 255, 255, 255 }, new byte[] { 255, 255, 255, 127 }, new byte[] { 0, 0, 0, 128 }, new byte[] { 80, 75, 1, 2 }, new byte[] { 80, 75, 3, 4 }, new byte[] { 80, 75, 5, 6 }, Encoding.ASCII.GetBytes("../"), Encoding.ASCII.GetBytes("/../") }; var keep = new HashSet<string>(Directory.GetFileSystemEntries(W)) { P("fo"), P("st") };
            while (sw.Elapsed.TotalMinutes < min)
            {
                var (ext, good) = seeds[rnd.Next(seeds.Count)]; var b = (byte[])good.Clone(); int m = rnd.Next(1, 7); bool tail = rnd.Next(3) == 0;
                for (int k = 0; k < m; k++) { int at = tail ? Math.Max(0, b.Length - 1 - rnd.Next(Math.Min(600, b.Length))) : rnd.Next(4) == 0 ? rnd.Next(Math.Min(64, b.Length)) : rnd.Next(b.Length); switch (rnd.Next(6)) { case 0: b[at] = (byte)rnd.Next(256); break; case 1: b[at] ^= (byte)(1 << rnd.Next(8)); break; case 2: var w = bits[rnd.Next(bits.Length)]; Array.Copy(w, 0, b, at, Math.Min(w.Length, b.Length - at)); break; case 3: int len = rnd.Next(1, 60), to = rnd.Next(b.Length); len = Math.Min(len, b.Length - Math.Max(at, to)); Array.Copy(b, at, b, to, len); break; case 4: if (b.Length > 30) b = b.Take(rnd.Next(20, b.Length)).ToArray(); break; default: var other = seeds[rnd.Next(seeds.Count)].b; int cut = rnd.Next(other.Length); b = b.Take(at).Concat(other.Skip(cut).Take(rnd.Next(1, 900))).Concat(b.Skip(at)).ToArray(); break; } }
                string x = P("x" + ext), o = P("fo"); File.WriteAllBytes(x, b); bool late = false; n++; again: var t = Stopwatch.StartNew(); var cts = new CancellationTokenSource(15000);
                try { if (ext == ".stash") { var p = Stash.Read(x); if (p != null) Stash.Check(new List<Piece> { p }, null, cts.Token); } else { var a = Archive.Open(x, "pw", cts.Token); opened++; Look.Text(Look.Scan(a, cts.Token)); var _ = a.Total + a.Packed; Archive.Extract(a, o, null, (Conflict)rnd.Next(3), null, cts.Token, rnd.Next(3) == 0); if (a.Kind == ArcKind.Zip) { Zip.Note(x); } } }
                catch (Exception e) when (e is IOException || e is InvalidDataException || e is LaException || e is NotSupportedException || e is BigException || e is UnauthorizedAccessException || e is OperationCanceledException || e is System.Security.Cryptography.CryptographicException) { }
                catch (Exception e) { odd++; said = ext + " " + e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n')[0].Trim(); File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(W), "odd-" + seed + "-" + n + ext), b); Console.WriteLine("  odd: " + said); }
                if (t.Elapsed.TotalSeconds > 10 && !late) { late = true; goto again; }   // 컴퓨터가 바빴던 것이면 두 번째는 빠름
                if (t.Elapsed.TotalSeconds > 10) { slow++; File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(W), "slow-" + seed + "-" + n + ext), b); } if (Directory.Exists(o)) Disk.Wipe(o); File.Delete(x); foreach (var f in Directory.GetFileSystemEntries(W)) if (!keep.Contains(f)) { outside++; said = f; }
            }
            Console.WriteLine("     hammered " + n + " files (" + opened + " could be opened), " + seeds.Count + " originals, seed " + seed); Is("only expected errors", odd == 0, odd + " " + said); Is("nothing hangs", slow == 0, slow); Is("nothing outside the folder", outside == 0, said);
        }
        static OpResult Try2(Func<OpResult> f) { try { return f(); } catch (Exception) { return null; } }
    }
}
