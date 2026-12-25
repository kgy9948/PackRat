using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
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
        static OpResult Try2(Func<OpResult> f) { try { return f(); } catch (Exception) { return null; } }
    }
}
