using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    static partial class PackTests
    {
        static int _ok, _bad; static string W;
        static void Is(string what, bool ok, object got = null) { if (ok) _ok++; else { _bad++; Console.WriteLine("FAIL " + what + (got == null ? "" : "  -> " + got)); } }
        static string Throws(Action a) { try { a(); return null; } catch (Exception e) { return e.GetBaseException().Message; } }
        static readonly CancellationToken No = CancellationToken.None;

        // ── 도구 ──
        static string P(params string[] a) => Path.Combine(new[] { W }.Concat(a).ToArray());
        static string Put(string rel, string text) => Put(rel, Encoding.UTF8.GetBytes(text));
        static string Put(string rel, byte[] b) { var p = P(rel.Split('/')); Directory.CreateDirectory(Disk.L(Path.GetDirectoryName(p))); File.WriteAllBytes(Disk.L(p), b); return p; }
        static string Txt(string p) => File.Exists(Disk.L(p)) ? File.ReadAllText(Disk.L(p)) : null;
        static byte[] Rnd(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }
        /// <summary>폴더 안 모든 파일: 상대 경로 → 내용의 해시 (폴더는 "/")</summary>
        static SortedDictionary<string, string> Tree(string dir)
        {
            var r = new SortedDictionary<string, string>(StringComparer.Ordinal); string root = Disk.L(dir);
            foreach (var f in new DirectoryInfo(root).GetFileSystemInfos("*", SearchOption.AllDirectories))
            {
                string rel = f.FullName.Substring(root.Length + 1).Replace('\\', '/'); if (f is DirectoryInfo) { r[rel + "/"] = "/"; continue; }
                using (var s = File.OpenRead(f.FullName)) using (var h = System.Security.Cryptography.SHA256.Create()) r[rel] = BitConverter.ToString(h.ComputeHash(s)) + (((f.Attributes & FileAttributes.ReadOnly) != 0) ? "r" : "") + f.LastWriteTimeUtc.ToString("yyyyMMddHHmmss");
            }
            return r;
        }
        static string Diff(string a, string b) { var x = Tree(a); var y = Tree(b); var d = x.Keys.Union(y.Keys).Where(k => !x.TryGetValue(k, out var v) || !y.TryGetValue(k, out var w) || v != w).ToList(); return d.Count == 0 ? null : d.Count + " differ: " + string.Join(", ", d.Take(6)); }
        static string _seven; static string Seven { get { if (_seven == null) _seven = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Concat(new[] { @"C:\Program Files\7-Zip" }).Where(d => d.Length > 0).Select(d => { try { return Path.Combine(d, "7z.exe"); } catch (ArgumentException) { return ""; } }).FirstOrDefault(File.Exists) ?? ""; return _seven; } }
        static int Run(string exe, string args, out string o) { var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, WorkingDirectory = W }); var e = p.StandardError.ReadToEndAsync(); o = p.StandardOutput.ReadToEnd(); p.WaitForExit(); o += e.Result; return p.ExitCode; }
        /// <summary>둘째 프로그램으로 확인: 7-Zip 의 검사, 푼 결과가 원본과 같은지</summary>
        static void Second(string what, string arc, string orig, string pw = null)
        {
            if (Seven == "") return; string arg = pw == null ? "" : " -p" + pw; Is(what + ": 7-Zip test", Run(Seven, "t \"" + arc + "\"" + arg, out var o) == 0, o.Trim().Split('\n').Last());
            if (orig == null) return; string d = P("7z-" + Guid.NewGuid().ToString("N").Substring(0, 6)); Run(Seven, "x -y -o\"" + d + "\" \"" + arc + "\"" + arg, out _); Is(what + ": 7-Zip extracts the same", Diff(orig, d) == null, Diff(orig, d));
        }
        static OpResult Mk(string zip, params string[] inputs) => Zip.Create(zip, inputs, Level.Normal, null, No);
        static OpResult Ex(string arc, string dest, Conflict c = Conflict.Overwrite, string pw = null, bool test = false, params string[] names) => Archive.Extract(Archive.Open(arc, pw), dest, names.Length == 0 ? null : names, c, null, No, test);
        static byte[] Raw(string p) => File.ReadAllBytes(p);
        static int Find(byte[] b, byte[] w, int from = 0) { for (int i = from; i + w.Length <= b.Length; i++) { int k = 0; while (k < w.Length && b[i + k] == w[k]) k++; if (k == w.Length) return i; } return -1; }

        // ── ZIP64: 항목 65,535개 · 4 GB 를 넘는 ZIP ──
        static void T_Zip64()
        {
            string many = P("many.zip"); using (var z = new ZipArchive(File.Create(many), ZipArchiveMode.Create)) for (int i = 0; i < 66000; i++) using (var s = z.CreateEntry("d" + i / 1000 + "/f" + i + ".txt", CompressionLevel.NoCompression).Open()) { var b = Encoding.ASCII.GetBytes(i.ToString()); s.Write(b, 0, b.Length); }
            Is("66,000 entries listed", Zip.List(many).Count == 66000, Zip.List(many).Count);
            var t = Ex(many, null, test: true); Is("66,000 entries tested", t.Files == 66000 && t.Errors.Count == 0, t.Files);
            string add = Put("add/new.txt", "new"); var u = Zip.Update(many, new[] { add }, null, null, Level.Normal, null, No); var l = Zip.List(many);
            Is("adding keeps the 66,000", l.Count == 66001 && l.Any(e => e.Name == "new.txt") && u.Errors.Count == 0, l.Count); Second("66,001 entries", many, null);
            Zip.Update(many, null, null, new[] { "d0" }, Level.Normal, null, No); Is("deleting keeps the rest", Zip.List(many).Count == 65001, Zip.List(many).Count);
            string o = P("many-out"); Ex(many, o); Is("contents", Txt(Path.Combine(o, "d65", "f65999.txt")) == "65999" && Directory.GetFiles(o, "*", SearchOption.AllDirectories).Length == 65001);
            // 앞에 다른 데이터가 붙은 큰 ZIP (자동 풀림)
            string sfx = P("sfx.zip"); File.WriteAllBytes(sfx, new byte[] { 0x50, 0x4B, 3, 4 }.Concat(new byte[500]).Concat(Raw(many)).ToArray()); Is("data in front of a ZIP64", Zip.List(sfx).Count == 65001 && Ex(sfx, null, test: true).Errors.Count == 0);
            // 목록 자리가 4 GB 뒤에 있는 ZIP: 빈 곳은 디스크를 쓰지 않는 파일(스파스)로 흉내
            string far = P("far.zip"); long at = 0x1_2000_0000; using (var f = new FileStream(far, FileMode.Create)) { Sparse(f); var w = new BinaryWriter(f); void Loc(string n, uint crc, int size) { w.Write(0x04034b50u); w.Write((ushort)20); w.Write((ushort)0); w.Write((ushort)0); w.Write(0u); w.Write(crc); w.Write(size); w.Write(size); w.Write((ushort)n.Length); w.Write((ushort)0); w.Write(Encoding.ASCII.GetBytes(n)); }
                var a = Encoding.ASCII.GetBytes("front"); var b = Encoding.ASCII.GetBytes("back"); uint ca = Crc32.Update(0, a, 0, a.Length), cb = Crc32.Update(0, b, 0, b.Length); Loc("a.txt", ca, a.Length); w.Write(a); f.Position = at; Loc("b.txt", cb, b.Length); w.Write(b); long cd = f.Position;
                void Cen(string n, uint crc, int size, long off) { bool big = off > 0xFFFFFFFE; w.Write(0x02014b50u); w.Write((ushort)45); w.Write((ushort)45); w.Write((ushort)0); w.Write((ushort)0); w.Write(0x21u << 16); w.Write(crc); w.Write(size); w.Write(size); w.Write((ushort)n.Length); w.Write((ushort)(big ? 12 : 0)); w.Write((ushort)0); w.Write(0u); w.Write(0u); w.Write(big ? 0xFFFFFFFFu : (uint)off); w.Write(Encoding.ASCII.GetBytes(n)); if (big) { w.Write((ushort)1); w.Write((ushort)8); w.Write(off); } }
                Cen("a.txt", ca, a.Length, 0); Cen("b.txt", cb, b.Length, at); long end = f.Position; w.Write(0x06064b50u); w.Write(44L); w.Write((ushort)45); w.Write((ushort)45); w.Write(0u); w.Write(0u); w.Write(2L); w.Write(2L); w.Write(end - cd); w.Write(cd); w.Write(0x07064b50u); w.Write(0u); w.Write(end); w.Write(1u); w.Write(0x06054b50u); w.Write(0u); w.Write((ushort)2); w.Write((ushort)2); w.Write((uint)(end - cd)); w.Write(0xFFFFFFFFu); w.Write((ushort)0); }
            var fl = Zip.List(far); Is("ZIP over 4 GB listed", fl.Count == 2, fl.Count); Second("ZIP over 4 GB", far, null); Ex(far, P("far-out")); Is("ZIP over 4 GB contents", Txt(P("far-out", "b.txt")) == "back" && Txt(P("far-out", "a.txt")) == "front");
            if (Environment.GetEnvironmentVariable("PACK_BIG") == null) return;   // 4.6 GB 를 옮겨 쓰므로 따로
            Zip.Update(far, new[] { add }, null, null, Level.Normal, null, No); Is("adding to a ZIP over 4 GB keeps everything", string.Join(",", Zip.List(far).Select(e => e.Name)) == "a.txt,b.txt,new.txt");
        }
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)] static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint c, IntPtr a, int al, IntPtr b, int bl, out int r, IntPtr o);
        static void Sparse(FileStream f) => DeviceIoControl(f.SafeFileHandle, 0x900C4, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, IntPtr.Zero);

        // ── 맞지 않는 목록 · 잘린 ZIP: 비었다고도 이상 없다고도 하지 않음 ──
        static void T_Broken()
        {
            for (int i = 0; i < 5; i++) Put("src/f" + i + ".txt", string.Join(" ", Enumerable.Range(i * 1000, 3000))); string z = P("b.zip"); Mk(z, P("src")); var b = Raw(z); var before = Raw(z);
            int cd = Find(b, new byte[] { 0x50, 0x4B, 1, 2 }), second = Find(b, new byte[] { 0x50, 0x4B, 1, 2 }, cd + 4); string x = P("x.zip");
            void Case(string name, byte[] d, int files)
            {
                File.WriteAllBytes(x, d); var t = Ex(x, null, test: true); Is(name + ": test fails", t.Errors.Count > 0); string o = P("o-" + name.Replace(' ', '_')); var r = Ex(x, o); Is(name + ": reported", r.Errors.Count > 0);
                int n = Directory.Exists(o) ? Directory.GetFiles(o, "f?.txt", SearchOption.AllDirectories).Count(f => Txt(f) == Txt(P("src", Path.GetFileName(f)))) : 0; Is(name + ": whole files saved", n == files, n);
                string e = Throws(() => Zip.Update(x, new[] { P("src", "f0.txt") }, null, null, Level.Normal, null, No)); Is(name + ": changing it is refused, file untouched", e != null && Raw(x).SequenceEqual(d), e);
            }
            var c = (byte[])b.Clone(); c[second] = 0; Case("list damaged", c, 5);
            Case("end missing", b.Take(cd + 10).ToArray(), 5);
            var last = Find(b, new byte[] { 0x50, 0x4B, 3, 4 }, 0); int k = last, n4 = 0; while ((k = Find(b, new byte[] { 0x50, 0x4B, 3, 4 }, k + 1)) > 0 && k < cd) { last = k; n4++; }
            Case("cut in the last file", b.Take(last + 200).ToArray(), 4); Is("cut file kept as (손상)", Directory.GetFiles(P("o-cut_in_the_last_file"), "*손상*", SearchOption.AllDirectories).Length == 1);
            c = (byte[])b.Clone(); c[last + 100] ^= 0x55; File.WriteAllBytes(x, c); var q = Ex(x, null, test: true); Is("one damaged file: found", q.Errors.Count == 1 && q.Files == 4, q.Errors.Count);
            // 이미 있던 파일은 깨진 파일로 바뀌지 않음
            string dst = P("keep"); Ex(z, dst); foreach (var f in Directory.GetFiles(dst, "*", SearchOption.AllDirectories)) File.WriteAllText(f, "mine"); Ex(x, dst); Is("damaged entry leaves the existing file", Directory.GetFiles(dst, "f?.txt", SearchOption.AllDirectories).Count(f => Txt(f) == "mine") == 1);
            // 개수가 모자란 목록
            c = (byte[])b.Clone(); int eo = Find(c, new byte[] { 0x50, 0x4B, 5, 6 }); c[eo + 10] = 9; Case("count does not match", c, 5);
            Is("empty ZIP: test does not say fine", Ex(Empty(), null, test: true).Errors.Count > 0);
            // 비었다고 적힌 끝 레코드 (개수 · 크기 · 자리 0): 내용이 있으면 빈 압축 파일로 보지 않음
            c = (byte[])b.Clone(); for (int i = 8; i < 16; i++) c[eo + i] = 0; Case("count and size zero", c, 5); c = (byte[])b.Clone(); for (int i = 8; i < 20; i++) c[eo + i] = 0; Case("all zero", c, 5); c = (byte[])b.Clone(); for (int i = 8; i < 12; i++) c[eo + i] = 0; Case("count zero", c, 5);
            // 앞에 붙은 데이터(자동 풀림)는 고친 뒤에도 그대로
            var pre = new byte[] { 0x50, 0x4B, 3, 4 }.Concat(Rnd(70000, 9)).ToArray(); string sx = P("sx.zip"); File.WriteAllBytes(sx, pre.Concat(b).ToArray()); Zip.Update(sx, new[] { P("src", "f1.txt") }, null, new[] { "src/f0.txt" }, Level.Normal, null, No); Is("data in front stays", Raw(sx).Take(pre.Length).SequenceEqual(pre) && Zip.List(sx).Count == 6 && Ex(sx, null, test: true).Errors.Count == 0, Zip.List(sx).Count);
            Is("garbage is an error", Throws(() => { File.WriteAllBytes(x, new byte[] { 0x50, 0x4B, 3, 4 }.Concat(Rnd(500, 1)).ToArray()); Archive.Open(x); }) != null);
            // 큰 숫자를 적어 메모리를 노리는 목록
            c = (byte[])b.Clone(); for (int i = 0; i < 4; i++) c[eo + 12 + i] = i == 3 ? (byte)0x7F : (byte)0xFF; long m0 = GC.GetTotalMemory(true); File.WriteAllBytes(x, c); Archive.Open(x); Is("huge list size: no huge memory", Process.GetCurrentProcess().PeakWorkingSet64 < 1500L << 20);
            Is("source zip untouched", Raw(z).SequenceEqual(before));
        }
        static string Empty() { string p = P("empty.zip"); File.WriteAllBytes(p, new byte[] { 0x50, 0x4B, 5, 6 }.Concat(new byte[18]).ToArray()); return p; }

        static int Main(string[] args)
        {
            Kit.Meta = new AppMeta { Name = "PackRat", Repo = "x/x", DescKo = "", DescEn = "" }; File.WriteAllText(Path.Combine(Kit.ExeDir, "portable.txt"), ""); Console.OutputEncoding = Encoding.UTF8; string root = Path.GetFullPath(Environment.GetEnvironmentVariable("PACK_TMP") ?? Path.GetTempPath());
            foreach (var m in typeof(PackTests).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Where(m => m.Name.StartsWith("T_") && (args.Length == 0 || args.Any(a => m.Name.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0))))
            {
                W = Path.Combine(root, "packtests-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(W); int bad = _bad; var sw = Stopwatch.StartNew();
                try { m.Invoke(null, null); } catch (Exception e) { _bad++; Console.WriteLine("FAIL " + m.Name + " threw " + e.GetBaseException()); }
                var junk = new DirectoryInfo(Disk.L(W)).GetFileSystemInfos("*", SearchOption.AllDirectories).Where(f => f.Name.EndsWith(".part") && f.Name != "user.zip.part" || f.Name.EndsWith(".tmp") || f.Name.StartsWith(".zipnow")).Select(f => f.Name).ToList(); Is(m.Name + ": no temporary files left", junk.Count == 0, string.Join(" ", junk.Take(4)));
                Console.WriteLine((_bad == bad ? "ok   " : "BAD  ") + m.Name + "  " + sw.Elapsed.TotalSeconds.ToString("0.0") + " s"); Disk.Wipe(W);
            }
            Console.WriteLine(_ok + " ok, " + _bad + " failed"); return _bad == 0 ? 0 : 1;
        }
    }
}
