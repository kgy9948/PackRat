using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    /// <summary>모르는 사람이 만든 압축 파일: 프로그램을 죽이거나, 폴더 밖에 쓰거나, 디스크를 채우거나, 모르게 속이지 못하는지</summary>
    static partial class PackTests
    {
        sealed class Raw1 { public string Name, Local; public byte[] Data = new byte[0]; public long U = -1, C = -1, Off = -1; public int Method; public uint Attr; public int Host = 0x2D; public uint Crc; public bool NoLocal; }
        /// <summary>적힌 값을 마음대로 고친 ZIP</summary>
        static string Craft(string file, params Raw1[] es)
        {
            string p = P(file); using (var f = File.Create(p)) using (var w = new BinaryWriter(f))
            {
                var at = new List<long>(); foreach (var e in es) { at.Add(e.Off >= 0 ? e.Off : f.Position); if (e.NoLocal) continue; var n = Encoding.UTF8.GetBytes(e.Local ?? e.Name); w.Write(0x04034b50u); w.Write((ushort)45); w.Write((ushort)0x800); w.Write((ushort)e.Method); w.Write(0x5A21u << 16); w.Write(e.Crc); w.Write((uint)e.Data.Length); w.Write((uint)Math.Min(0xFFFFFFFE, Math.Max(0, e.U < 0 ? e.Data.Length : e.U))); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write(n); w.Write(e.Data); }
                long cd = f.Position; for (int i = 0; i < es.Length; i++)
                {
                    var e = es[i]; var n = Encoding.UTF8.GetBytes(e.Name); long u = e.U < 0 ? e.Data.Length : e.U, c = e.C < 0 ? e.Data.Length : e.C; bool big = u >= 0xFFFFFFFF || c >= 0xFFFFFFFF;
                    w.Write(0x02014b50u); w.Write((ushort)e.Host); w.Write((ushort)45); w.Write((ushort)0x800); w.Write((ushort)e.Method); w.Write(0x5A21u << 16); w.Write(e.Crc); w.Write(big ? 0xFFFFFFFFu : (uint)c); w.Write(big ? 0xFFFFFFFFu : (uint)u); w.Write((ushort)n.Length); w.Write((ushort)(big ? 20 : 0)); w.Write((ushort)0); w.Write(0u); w.Write(e.Attr); w.Write((uint)at[i]); w.Write(n); if (big) { w.Write((ushort)1); w.Write((ushort)16); w.Write(u); w.Write(c); }
                }
                long end = f.Position; w.Write(0x06054b50u); w.Write(0u); w.Write((ushort)es.Length); w.Write((ushort)es.Length); w.Write((uint)(end - cd)); w.Write((uint)cd); w.Write((ushort)0);
            }
            return p;
        }
        static Raw1 Txt1(string name, string text) { var b = Encoding.UTF8.GetBytes(text); return new Raw1 { Name = name, Data = b, Crc = Crc32.Update(0, b, 0, b.Length) }; }
        /// <summary>0 이 n 바이트인 deflate</summary>
        static byte[] Zeros(long n, out uint crc) { var ms = new MemoryStream(); var b = new byte[1 << 20]; crc = 0; using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true)) while (n > 0) { int k = (int)Math.Min(n, b.Length); z.Write(b, 0, k); crc = Crc32.Update(crc, b, 0, k); n -= k; } return ms.ToArray(); }

        static void T_AttackSizes()
        {
            // 크기를 어마어마하게 적은 항목 둘: 합계가 넘쳐 프로그램이 멈추면 안 됨
            var a = Txt1("a.txt", "aaa"); a.U = long.MaxValue; var b = Txt1("b.txt", "bbb"); b.U = long.MaxValue - 5; string z = Craft("huge.zip", a, b); long total = -1; string why = Throws(() => { var arc = Archive.Open(z); total = arc.Total; var _ = arc.Packed; }); Is("sizes that overflow: opens", why == null && total > 0, why + " " + total);
            string e = Throws(() => { var r = Ex(z, P("huge")); if (r.Errors.Count > 0) throw new IOException(r.Errors[0]); }); Is("sizes that overflow: plain message, nothing written", e != null && !e.Contains("rithmetic") && !e.Contains("산술") && (!Directory.Exists(P("huge")) || Directory.GetFiles(P("huge")).Length == 0), e);
            var c = Txt1("c.txt", "ccc"); c.C = long.MaxValue; z = Craft("hugec.zip", c, Txt1("d.txt", "d")); e = Throws(() => { var arc = Archive.Open(z); var _ = arc.Packed; Ex(z, P("hc")); }); Is("packed size that overflows", e == null, e);
        }
        static void T_AttackDeep()
        {
            foreach (int n in new[] { 300, 5000, 32000 }) { string z = Craft("deep.zip", Txt1(string.Concat(Enumerable.Repeat("a/", n)) + "x.txt", "x"), Txt1("ok.txt", "ok")); string o = P("deep" + n); var r = Try2(() => Ex(z, o)); Is(n + " folders deep: the rest comes out", r != null && Txt(Path.Combine(o, "ok.txt")) == "ok", r == null ? "threw" : string.Join("|", r.Errors.Select(x => x.Length > 90 ? x.Substring(x.Length - 90) : x))); Disk.Wipe(o); }
        }
        /// <summary>압축 폭탄: 크기를 적은 것 · 적지 않은 것 · 같은 데이터를 여러 번 쓰는 것</summary>
        static void T_AttackBomb()
        {
            string dst = P("out"); var data = Zeros(40L << 20, out uint crc); var es = Enumerable.Range(0, 80).Select(i => new Raw1 { Name = "z" + i + ".bin", Data = data, U = 40L << 20, Crc = crc, Method = 8, Off = i == 0 ? -1 : 0, NoLocal = i > 0 }).ToArray(); string z = Craft("lap.zip", es);
            var a = Archive.Open(z); string e = Throws(() => Archive.Extract(a, dst, null, Conflict.Overwrite, null, No)); Is("overlapping bomb refused before writing", e != null && !Directory.Exists(dst), e); var f = Look.Scan(a); Is("... and named", f.Any(x => x.Id == "big") && f.Any(x => x.Id == "overlap" && x.Count == 79), string.Join(",", f.Select(x => x.Id + x.Count)));
            var one = Archive.Extract(a, dst, new[] { "z3.bin" }, Conflict.Overwrite, null, No); Is("one file of it can be taken out", one.Files == 1 && one.Errors.Count == 0); Disk.Wipe(dst); a.BigOk = true; Is("a yes is respected", Look.TooBig(a) == null && Look.Scan(a).Any(x => x.Id == "big"));
            // 크기가 적히지 않은 .gz: 2 GB 를 넘으면 멈추고 아무것도 남기지 않음
            string g = P("b.gz"); using (var s = new GZipStream(File.Create(g), CompressionLevel.Optimal)) { var b = new byte[1 << 20]; for (int i = 0; i < 2300; i++) s.Write(b, 0, b.Length); }
            e = Throws(() => Ex(g, dst)); Is(".gz bomb stops", e != null && e.Contains(" GB"), e); Is("nothing left of it", !Directory.Exists(dst) || Directory.GetFileSystemEntries(dst).Length == 0);
            // 평범하게 잘 줄어드는 파일은 막지 않음
            string n = P("n.zip"); Put("plain/zeros.bin", new byte[30 << 20]); Mk(n, P("plain")); var r = Ex(n, P("plain-out")); Is("a file that packs very well is fine", r.Errors.Count == 0 && r.Files == 1 && Look.Scan(Archive.Open(n)).Count == 0);
            // 목록 읽기를 도중에 멈출 수 있음 (.tar.gz 는 목록을 보려면 다 풀어야 함)
            string tg = P("long.tar.gz"); for (int i = 0; i < 40; i++) Put("plain/t" + i + ".bin", new byte[8 << 20]); Archive.Create(tg, new[] { P("plain") }, 1, null, null, No); var cts = new CancellationTokenSource(30); var sw = System.Diagnostics.Stopwatch.StartNew(); bool stopped = false; try { Archive.Open(tg, null, cts.Token); } catch (Exception) { stopped = true; } Is("opening can be cancelled", stopped && sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds);
        }

        static void T_AttackNames()
        {
            string dst = P("in", "here"); string[] bad = { "../../up.txt", "..\\..\\up2.txt", "/abs.txt", "C:\\Windows\\abs2.txt", "a/../../up3.txt", "CON", "aux.txt", "NUL.tar.gz", "COM1 .txt", "x.txt:hidden", "x.txt::$DATA", "dot.", "space ", "...", "a\tb", "\u202Egpj.exe", "photo\u202Egpj.exe", "q?*<>|.txt", "\\\\server\\share\\f.txt", "\\\\?\\C:\\g.txt", "LPT¹", "CONIN$" };
            string z = Craft("names.zip", bad.Select((n, i) => Txt1(n, "t" + i)).Concat(new[] { Txt1("fine.txt", "fine") }).ToArray()); var a = Archive.Open(z); var r = Archive.Extract(a, dst, null, Conflict.Overwrite, null, No);
            var all = new DirectoryInfo(Disk.L(W)).GetFileSystemInfos("*", SearchOption.AllDirectories).Where(f => f is FileInfo).Select(f => Disk.S(f.FullName)).Where(f => f != z).ToList(); Is("nothing outside the folder", all.All(f => f.StartsWith(dst + Path.DirectorySeparatorChar)), string.Join("|", all.Where(f => !f.StartsWith(dst)))); Is("every entry kept or said", all.Count + r.Errors.Count == bad.Length + 1, all.Count + "+" + r.Errors.Count);
            Is("no letters that turn the name around", all.All(f => f.IndexOf('\u202E') < 0) && all.Any(f => f.EndsWith("photo_gpj.exe")), string.Join("|", all.Where(f => f.EndsWith("exe"))));
#if !LINUX
            Is("no device names, no streams", all.All(f => !f.Contains(":hidden") && !new[] { "CON", "AUX", "NUL" }.Contains(Path.GetFileName(f).Split('.')[0].ToUpperInvariant())) && Txt(Path.Combine(dst, "x.txt_hidden")) == "t9", string.Join("|", all));
#endif
            var l = Look.Scan(a); Is("disguised name found", l.Any(x => x.Id == "disguise" && x.Count == 2 && x.Level == 3 && !x.Names[0].Contains("\u202E")), string.Join(",", l.Select(x => x.Id + x.Count))); Is("names that leave the folder found", l.Any(x => x.Id == "outside" && x.Count >= 6));
            foreach (var n in new[] { "사진.jpg.exe", "영수증.pdf                     .scr", "a.txt .js" }) Is("disguise: " + n, Look.Disguise(n)); foreach (var n in new[] { "setup.exe", "my.app.exe", "v1.2.exe", "사진.exe.jpg", "a.tar.gz" }) Is("no disguise: " + n, !Look.Disguise(n));
            Is("ESC never reaches the terminal", Look.Show("a\u001b[2Jb\u009b").All(c => c >= 32 && c != '\u009b')); Is("long name shortened", Look.Show(new string('x', 9000)).Length < 500);
            // 목록과 내용 앞의 이름이 다른 ZIP
            var t = Txt1("report.txt", "x"); t.Local = "report.exe"; l = Look.Scan(Archive.Open(Craft("two.zip", t, Txt1("b.txt", "b")))); Is("two different names found", l.Any(x => x.Id == "names" && x.Count == 1)); Put("s/한글.txt", "1"); Put("s/b/c.txt", "2"); foreach (var ext in new[] { ".zip", ".7z", ".tar.gz" }) { Archive.Create(P("clean" + ext), new[] { P("s") }, 5, null, null, No); l = Look.Scan(Archive.Open(P("clean" + ext))); Is("ordinary " + ext + ": nothing to say", l.Count == 0, string.Join(",", l.Select(x => x.Id))); }
        }
#if LINUX
        /// <summary>잘린 bzip2 · zstd · xz 가 영원히 돌지 않는지</summary>
        static void T_AttackCut()
        {
            Put("s/a.txt", string.Join(",", Enumerable.Range(0, 60000))); foreach (var ext in new[] { ".tar.bz2", ".tar.xz", ".tar.zst", ".tar.gz", ".7z" }) { Archive.Create(P("c" + ext), new[] { P("s") }, 5, null, null, No); var b = Raw(P("c" + ext)); foreach (int n in new[] { 20, b.Length / 3, b.Length - 9 }) { File.WriteAllBytes(P("d" + ext), b.Take(n).ToArray()); var t = System.Threading.Tasks.Task.Run(() => Try2(() => Ex(P("d" + ext), P("o"), test: true))); bool done = t.Wait(15000); Is(ext + " cut at " + n + ": ends, with an error", done && (t.Result == null || t.Result.Errors.Count > 0)); if (!done) return; } }
        }
#endif
#if !LINUX
        /// <summary>인터넷에서 받은 표시가 푼 파일 · 다시 묶은 파일에도 남는지, 날짜는 그대로인지</summary>
        static void T_AttackZone()
        {
            Put("s/a.exe", "not a program"); Put("s/b/큰 것.bin", Rnd(3 << 20, 3)); var old = new DateTime(2020, 1, 2, 3, 4, 6); File.SetLastWriteTime(P("s", "a.exe"), old); File.SetLastWriteTime(P("s", "b", "큰 것.bin"), old);
            foreach (var ext in Made.Concat(new[] { ".gz" }))
            {
                string z = P("w" + ext); if (ext == ".gz") using (var g = new GZipStream(File.Create(z), CompressionLevel.Fastest)) g.Write(new byte[9], 0, 9); else Archive.Create(z, new[] { P("s") }, 5, null, null, No); string o = P("o" + ext); Ex(z, o); Is(ext + ": no mark, none added", Directory.GetFiles(o, "*", SearchOption.AllDirectories).All(f => Labs.ReadZone(f) == null)); Disk.Wipe(o);
                Is("mark set", Labs.WriteZone(z, "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://example.com/?token=secret\r\n")); Ex(z, o); var fs = Directory.GetFiles(o, "*", SearchOption.AllDirectories); Is(ext + ": every file marked, without the address", fs.Length > 0 && fs.All(f => { var m = Labs.ReadZone(f); return m != null && m.Contains("ZoneId=3") && !m.Contains("secret"); })); if (ext != ".gz") Is(ext + ": dates stay", fs.All(f => File.GetLastWriteTime(f) == old), string.Join("|", fs.Select(f => File.GetLastWriteTime(f))));
                Ex(z, o); Is(ext + ": also when overwriting", Directory.GetFiles(o, "*", SearchOption.AllDirectories).All(f => Labs.ReadZone(f) != null)); if (ext == ".7z") { Archive.Convert(Archive.Open(z), P("conv.zip"), 5, null, null, No); Is("converted archive marked", Labs.ReadZone(P("conv.zip")) != null); }
            }
            string e = P("w.zip"); Zip.Update(e, new[] { P("s", "a.exe") }, "new", null, Level.Normal, null, No); Is("changed archive keeps its mark", Labs.ReadZone(e) != null); Labs.PassZone = false; try { Ex(e, P("off")); Is("switched off: not marked", Directory.GetFiles(P("off"), "*", SearchOption.AllDirectories).All(f => Labs.ReadZone(f) == null)); } finally { Labs.PassZone = true; }
        }
#endif
        /// <summary>암호 ZIP 에서 한 항목의 암호 정보가 이상해도 나머지는 풀리고, 바뀐 내용은 꼭 알림</summary>
        static void T_AttackLocked()
        {
            for (int i = 0; i < 4; i++) Put("s/a" + i + ".txt", string.Join(",", Enumerable.Range(i, 800))); string z = P("l.zip"); Zip.Create(z, new[] { P("s") }, Level.Normal, null, No, 0, null, "pw"); var b = Raw(z); int cd = Find(b, new byte[] { 0x50, 0x4B, 1, 2 }), x = Find(b, new byte[] { 1, 0x99, 7, 0, 2, 0, 0x41, 0x45, 3 }, cd); var c = (byte[])b.Clone(); c[x + 8] = 0xFF; File.WriteAllBytes(P("m.zip"), c);
            var r = Ex(P("m.zip"), P("o"), Conflict.Overwrite, "pw"); Is("one strange entry: the other three come out", r.Files == 3 && r.Errors.Count == 1, r.Files + " " + string.Join("|", r.Errors)); int at = Find(b, Encoding.ASCII.GetBytes("s/a")); c = (byte[])b.Clone(); c[x + 8] = 0xFF; c[cd - 40] ^= 1; File.WriteAllBytes(P("n.zip"), c); r = Ex(P("n.zip"), P("o2"), Conflict.Overwrite, "pw"); Is("altered contents are noticed", r.Errors.Count == 2, string.Join("|", r.Errors));
        }
    }
}
