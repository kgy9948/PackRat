using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    /// <summary>1.12.0: 나눠 두기 · 비교 · ZIP 안에서 이름 바꾸기 · 메모 · 미리 재 보기 · 비슷한 것끼리</summary>
    static partial class PackTests
    {
        static OpResult Rn(string z, string from, string to) => Zip.Update(z, null, null, null, Level.Normal, null, No, 0, null, null, new Dictionary<string, string> { [from] = to });
        static void T_NewRename()
        {
            Put("s/docs/a.txt", "aaa"); Put("s/docs/b.txt", "bbb"); Put("s/docs/sub/c.txt", "ccc"); Put("s/other.txt", "o"); string z = P("r.zip"); Mk(z, P("s", "docs"), P("s", "other.txt")); string Names_() => string.Join(" ", Zip.List(z).Select(e => e.Name).OrderBy(x => x, StringComparer.Ordinal));
            Rn(z, "docs/a.txt", "docs/새 이름.txt"); Is("file renamed", Names_().Contains("docs/새 이름.txt") && !Names_().Contains("a.txt"), Names_()); Rn(z, "docs", "문서"); Is("folder renamed with everything in it", Zip.List(z).All(e => !e.Name.StartsWith("docs")) && Zip.List(z).Count(e => e.Name.StartsWith("문서/")) == 5, Names_());
            Rn(z, "other.txt", "문서/sub/other.txt"); Is("moved into a folder", Names_().Contains("문서/sub/other.txt")); string o = P("o"); var r = Ex(z, o); Is("contents the same", r.Errors.Count == 0 && Txt(P("o", "문서", "새 이름.txt")) == "aaa" && Txt(P("o", "문서", "sub", "other.txt")) == "o"); Second("renamed", z, null);
            var was = Raw(z); foreach (var (a, b) in new[] { ("문서/b.txt", "문서/새 이름.txt"), ("문서/b.txt", "../x"), ("문서/b.txt", "문서/x?"), ("문서/b.txt", "문서/"), ("문서", "문서/안"), ("없음", "x"), ("문서/b.txt", "문서/sub"), ("문서/b.txt", "a\u202Eb") }) { string e = Throws(() => Rn(z, a, b)); bool same = b == "문서/"; Is("refused: " + a + " > " + b, e != null && Raw(z).SequenceEqual(was), e); }
            Rn(z, "문서/b.txt", "문서/B.txt"); Is("only upper and lower case changed", Names_().Contains("문서/B.txt"));
        }
        static void T_NewNote()
        {
            Put("s/a.txt", "a"); string z = P("n.zip"); Mk(z, P("s")); Is("no note at first", Zip.Note(z) == ""); void Set(string t) => Zip.Update(z, null, null, null, Level.Normal, null, No, 0, null, null, null, t); Set("첫 줄\n둘째 줄 😀"); Is("note kept", Zip.Note(z) == "첫 줄\n둘째 줄 😀", Zip.Note(z)); Second("with a note", z, null);
            Zip.Update(z, new[] { Put("b.txt", "b") }, null, null, Level.Normal, null, No); Is("note stays when a file is added", Zip.Note(z).StartsWith("첫 줄") && Zip.List(z).Count == 3); Is("too long refused", Throws(() => Set(new string('x', 70000))) != null); Set("PK\u0005\u0006 안에 든 표시"); Is("a note that looks like an end record", Zip.List(z).Count == 3 && Zip.Note(z).Contains("든 표시")); Set(""); Is("note removed", Zip.Note(z) == "");
        }
        static void T_NewStash()
        {
            var rnd = new Random(7); foreach (var (k, m) in new[] { (3, 2), (1, 1), (1, 2), (2, 0), (5, 3), (10, 4), (28, 4) }) foreach (int size in new[] { 1, 63, 1000, 65536 * 3, 1234567 })
            {
                string d = P("st"), f = Put("big.zip", Rnd(size, size)); File.SetLastWriteTime(f, new DateTime(2021, 3, 4, 5, 6, 8)); var ps = Stash.Split(f, new[] { P("st"), P("st", "b") }, k, m, null, No); bool ok = ps.Count == k + m && ps.All(p => new FileInfo(p.File).Length == p.Length);
                for (int t = 0; t < 4 && ok; t++)
                {
                    var keep = ps.OrderBy(_ => rnd.Next()).Take(k + (t == 3 ? m : 0)).OrderBy(p => p.Index).ToList(); if (t == 3 && m > 0) { keep = keep.Select(p => Stash.Read(p.File)).ToList(); foreach (var p in keep.Take(m)) { var b = Raw(p.File); b[Stash.Head + rnd.Next((int)Math.Min(p.Block, b.Length - 2048))] ^= 0x40; string bad = P("bad" + p.Index + ".stash"); File.WriteAllBytes(bad, b); p.File = bad; } }
                    var r = Stash.Join(keep, P("back"), null, No); ok &= Raw(r.Output).SequenceEqual(Raw(f)) && File.GetLastWriteTime(r.Output) == new DateTime(2021, 3, 4, 5, 6, 8) && (t < 3 || m == 0 || r.Notes.Count == 1); File.Delete(r.Output);
                }
                Is(k + "+" + m + ", " + size + " bytes: any " + k + " pieces are enough", ok); if (k > 1) { string e = Throws(() => Stash.Join(ps.Skip(m + 1).ToList(), P("back"), null, No)); Is(k + "+" + m + ": one too few is refused", e != null && !Directory.GetFiles(P("back")).Any(), e); } Disk.Wipe(d); Disk.Wipe(P("back"));
            }
            // 조각마다 다른 곳이 상함: 모든 조각이 조금씩 상해도 줄마다 성한 것이 있으면 됨
            string g = Put("x.zip", Rnd(3000000, 5)); var q = Stash.Split(g, new[] { P("q") }, 3, 2, null, No); for (int i = 0; i < 5; i++) { var b = Raw(q[i].File); int line = i * 3; for (int j = 0; j < 100; j++) b[Stash.Head + line * (q[i].Block + 4) + 500 + j] ^= 0xFF; File.WriteAllBytes(q[i].File, b); } var found = Stash.Find(new[] { P("q") }); Stash.Check(found, null, No); Is("damage counted", found.Count == 5 && found.All(p => p.Bad == 1)); var back = Stash.Join(found, P("qb"), null, No); Is("all five damaged in different places: still restored", Raw(back.Output).SequenceEqual(Raw(g)) && back.Notes.Count == 1, string.Join("|", back.Notes));
            var made = Stash.Refill(found, P("q"), null, No); found = Stash.Find(new[] { P("q") }); Stash.Check(found, null, No); Is("damaged pieces made again", made.Count == 5 && found.Count == 5 && found.All(p => p.Bad == 0), made.Count); var first = Raw(found[4].File); File.Delete(found[4].File); File.Delete(found[1].File); made = Stash.Refill(Stash.Find(new[] { found[0].File }), P("q2"), null, No); Is("lost pieces made again, bit for bit", made.Count == 2 && made.Any(f => Raw(f).SequenceEqual(first)));
            // 머리가 상한 조각은 끝의 사본으로, 이름을 바꾼 조각도, 다른 묶음은 섞지 않음
            { var b = Raw(found[0].File); for (int i = 0; i < 900; i++) b[i] = 0; string n = P("renamed.stash"); File.WriteAllBytes(n, b); var p = Stash.Read(n); Is("damaged beginning: read from the copy at the end", p != null && p.Index == 0); } Put("y.zip", Rnd(5000, 9)); Stash.Split(P("y.zip"), new[] { P("q") }, 2, 1, null, No); Is("other sets are not mixed in", Stash.Find(new[] { found[0].File }).All(p => p.Name == "x.zip"));
            Is("same name again is refused", Throws(() => Stash.Split(P("y.zip"), new[] { P("q") }, 2, 1, null, No)) != null); var cts = new CancellationTokenSource(); cts.Cancel(); Throws(() => Stash.Split(g, new[] { P("no") }, 2, 1, null, cts.Token)); Is("cancelled: nothing left", !Directory.Exists(P("no")) || Directory.GetFileSystemEntries(P("no")).Length == 0);
            // 이름에 나쁜 것이 적힌 조각 · 아무 숫자나 적힌 조각
            { var b = Raw(Stash.Find(new[] { P("q") }).First(p => p.Name == "x.zip").File); int bad = 0; for (int i = 0; i < 600; i++) { var c = (byte[])b.Clone(); int at = rnd.Next(Stash.Head); c[at] = (byte)rnd.Next(256); c[b.Length - Stash.Head + at] = c[at]; string x = P("fz.stash"); if (i % 2 == 0) { BitConverter.GetBytes(Crc32.Update(0, c, 0, Stash.Head - 4)).CopyTo(c, Stash.Head - 4); } var one = new byte[Stash.Head * 2]; Array.Copy(c, one, Stash.Head); File.WriteAllBytes(x, one); var p = Stash.Read(x); if (p != null) try { Stash.Join(new List<Piece> { p }, P("fzo"), null, No); bad++; } catch (IOException) { } catch (InvalidDataException) { } } Is("damaged pieces never pass", bad == 0, bad); }
        }
        static void T_NewCompare()
        {
            Put("s/proj/a.txt", "aaa"); Put("s/proj/한글.txt", "가"); Put("s/proj/d/c.bin", Rnd(300000, 2)); Put("s/proj/gone.txt", "gone"); Put("s/proj/empty.txt", ""); foreach (var ext in Made) Archive.Create(P("c" + ext), new[] { P("s", "proj") }, 5, null, null, No);
            foreach (var ext in Made) { var r = Compare.Run(Archive.Open(P("c" + ext)), null, null, P("s", "proj"), null, No); Is(ext + " and its folder: equal", r.Equal && r.Rows.Count == 5, Compare.Summary(r) + string.Join("|", r.Errors)); r = Compare.Run(Archive.Open(P("c.zip")), null, Archive.Open(P("c" + ext)), null, null, No); Is(".zip and " + ext + ": equal", r.Equal, Compare.Summary(r)); }
            File.WriteAllText(P("s", "proj", "a.txt"), "aab"); File.Delete(P("s", "proj", "gone.txt")); Put("s/proj/new.txt", "n"); var x = Compare.Run(Archive.Open(P("c.7z")), null, null, P("s", "proj"), null, No); Is("same size, other content found", x.Rows.Single(r => r.Name == "a.txt").Kind == DiffKind.Differ && x.Rows.Single(r => r.Name == "gone.txt").Kind == DiffKind.OnlyA && x.Rows.Single(r => r.Name == "new.txt").Kind == DiffKind.OnlyB && x.Count(DiffKind.Same) == 3, Compare.Summary(x)); x = Compare.Run(null, P("s", "proj"), null, P("s"), null, No); Is("two folders, one level apart", x.Equal && x.Rows.Count == 5, Compare.Summary(x));
            Zip.Create(P("p.zip"), new[] { P("s", "proj") }, Level.Normal, null, No, 0, null, "pw"); x = Compare.Run(Archive.Open(P("p.zip")), null, null, P("s", "proj"), null, No); Is("locked ZIP: not called equal", !x.Equal && x.Count(DiffKind.Unsure) == 4, Compare.Summary(x));
        }
        static void T_NewGuess()
        {
            var w = new Random(3); for (int i = 0; i < 300; i++) Put("g/t" + i % 7 + "/f" + i + (i % 3 == 0 ? ".log" : ".txt"), string.Join(" ", Enumerable.Range(0, 400).Select(_ => "word" + w.Next(500)))); Put("g/r.bin", Rnd(2000000, 4)); var r = Guess.Run(new[] { P("g") }, 5, null, null, No); Is("everything measured", r.Whole && r.Files == 301 && r.Sampled == r.Bytes, r.Sampled + " of " + r.Bytes);
            foreach (var x in r.Rows) { Archive.Create(P("real" + x.Ext), new[] { P("g") }, 5, null, null, No); double real = new FileInfo(P("real" + x.Ext)).Length; Is(x.Ext + ": within 5 %", Math.Abs(x.Size - real) / real < .05, x.Size + " / " + real); } Is("empty folder", Guess.Run(new[] { Directory.CreateDirectory(P("leer")).FullName }, 5, null, null, No).Rows.Count == 0);
            // 24 MB 를 넘으면 뽑아서
            for (int i = 0; i < 20; i++) Put("h/f" + i + ".txt", string.Join(" ", Enumerable.Range(0, 300000).Select(_ => "w" + w.Next(i < 10 ? 50 : 90000)))); r = Guess.Run(new[] { P("h") }, 1, null, null, No); Archive.Create(P("h.zip"), new[] { P("h") }, 1, null, null, No); double q = new FileInfo(P("h.zip")).Length, z = r.Rows.First(x => x.Ext == ".zip").Size; Is("sampled: within 10 %", !r.Whole && r.Sampled <= 25 << 20 && Math.Abs(z - q) / q < .1, z + " / " + q + " from " + r.Sampled + " of " + r.Bytes);
        }
        static void T_NewAlike()
        {
            var w = new Random(5); for (int i = 0; i < 60; i++) { Put("a/p" + i + "/main.cs", "using System; class C" + i + " { " + string.Join(" ", Enumerable.Range(0, 900).Select(_ => "int v" + w.Next(300) + ";"))); Put("a/p" + i + "/data.bin", Rnd(40000, i)); Put("a/p" + i + "/text.md", string.Join(" ", Enumerable.Range(0, 900).Select(_ => "글" + w.Next(300)))); }
            foreach (var ext in new[] { ".7z", ".tar.zst", ".tar.gz" }) { Archive.Create(P("n" + ext), new[] { P("a") }, 5, null, null, No); Labs.Set("alike", true); try { Archive.Create(P("s" + ext), new[] { P("a") }, 5, null, null, No); } finally { Labs.Set("alike", false); } long n = new FileInfo(P("n" + ext)).Length, s = new FileInfo(P("s" + ext)).Length; Console.WriteLine("     alike " + ext + ": " + n + " -> " + s + " (" + (s * 100.0 / n).ToString("0.0") + "%)"); Is(ext + ": not larger", s <= n * 1.01); string o = P("o" + ext); Ex(P("s" + ext), o); Is(ext + ": comes out the same", Diff(P("a"), Path.Combine(o, "a")) == null); }
        }
    }
}
