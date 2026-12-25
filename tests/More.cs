using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;

namespace ZipNow
{
    static partial class PackTests
    {
        static readonly string[] Made = { ".zip", ".7z", ".tar.gz", ".tar.zst", ".tar.xz", ".tar.bz2", ".tar" };
        /// <summary>온갖 이름 · 크기 · 특성의 폴더</summary>
        static string Odd()
        {
            string d = P("odd"); Put("odd/빈 파일.txt", ""); Put("odd/한글 이름 (1).txt", "가나다"); Put("odd/emoji 😀 é ñ 日本.bin", Rnd(70000, 1)); Put("odd/#x&y;%20'~!.txt", "a"); Put("odd/@at.txt", "at"); Put("odd/-dash.txt", "dash"); Put("odd/sub/deep/읽기.txt", "ro"); Put("odd/big.dat", Rnd(3 << 20, 2)); Put("odd/text.log", string.Join("\n", Enumerable.Range(0, 200000)));
            string deep = "odd"; for (int i = 0; i < 12; i++) deep += "/아주 긴 폴더 이름 " + new string('x', 30) + i; Put(deep + "/끝.txt", "deep"); Directory.CreateDirectory(P("odd", "빈 폴더", "안쪽"));
            File.SetAttributes(P("odd", "sub", "deep", "읽기.txt"), FileAttributes.ReadOnly); File.SetLastWriteTime(P("odd", "@at.txt"), new DateTime(2001, 2, 3, 4, 5, 6)); File.SetLastWriteTime(P("odd", "-dash.txt"), new DateTime(2045, 7, 8, 9, 10, 12)); return d;
        }
        // ── 만든 것이 모두 그대로 나오는지: 우리 것으로, 그리고 7-Zip 으로 ──
        static void T_RoundTrip()
        {
            string src = Odd(), all = P("orig"); Directory.CreateDirectory(all); Directory.Move(src, Path.Combine(all, "odd")); src = Path.Combine(all, "odd");
            foreach (var ext in Made)
            {
                string arc = P("rt" + ext); var r = Archive.Create(arc, new[] { src }, 5, null, null, No); Is(ext + ": no errors", r.Errors.Count == 0 && r.Notes.Count == 0, string.Join("|", r.Errors.Concat(r.Notes))); Archive.Verify(r, null, null, No); Is(ext + ": verified", r.Verified == true, string.Join("|", r.Errors));
                string o = P("rt-out" + ext); var x = Ex(arc, o); Is(ext + ": same", Diff(all, o) == null && x.Errors.Count == 0, Diff(all, o) + string.Join("|", x.Errors)); Is(ext + ": originals may go", Archive.Unsafe(r, src, new string[0]) == null, Archive.Unsafe(r, src, new string[0]));
                if (ext == ".zip" || ext == ".7z" || ext == ".tar") Second(ext, arc, all); else Second(ext, arc, null);
                // 있는 것을 바꿀 때도
                r = Archive.Create(arc, new[] { P("orig", "odd", "@at.txt") }, 5, null, null, No); Is(ext + ": replaced", Archive.Open(arc).FileCount == 1 && r.Errors.Count == 0);
            }
            string pz = P("pw.zip"); var c = Archive.Create(pz, new[] { src }, 5, "Abc-123!", null, No); Is("AES: made", c.Errors.Count == 0 && Archive.Open(pz).Encrypted); Second("AES", pz, all, "Abc-123!"); Ex(pz, P("pw-out"), pw: "Abc-123!"); Is("AES: same", Diff(all, P("pw-out")) == null, Diff(all, P("pw-out")));
            var bad = Ex(pz, P("pw-bad"), pw: "wrong"); Is("AES: wrong password writes nothing", bad.Files == 0 && bad.Errors.Count > 0 && Directory.GetFiles(P("pw-bad"), "*", SearchOption.AllDirectories).Length == 0, bad.Errors.FirstOrDefault());
            Is("AES: password check", Zip.TryPassword(pz, Zip.List(pz), "Abc-123!") && !Zip.TryPassword(pz, Zip.List(pz), "abc-123!") && !Zip.TryPassword(pz, Zip.List(pz), ""));
            Is("Korean password refused when making", Throws(() => Archive.Create(P("k.zip"), new[] { src }, 5, "한글", null, No)) != null && !File.Exists(P("k.zip")));
            foreach (var ext in Made.Where(e => e != ".zip")) Is(ext + ": password refused, not ignored", Throws(() => Archive.Create(P("np" + ext), new[] { src }, 5, "abc", null, No)) != null && !File.Exists(P("np" + ext)));
            if (Seven != "")
            {
                if (Run(Seven, "a -p한글암호 -mem=AES256 \"" + P("k7.zip") + "\" \"" + src + "\"", out _) != 0) Run(Seven, "a -tzip -pasdf -mem=AES192 \"" + P("k7.zip") + "\" \"" + src + "\"", out _); Ex(P("k7.zip"), P("k7"), pw: Zip.TryPassword(P("k7.zip"), Zip.List(P("k7.zip")), "asdf") ? "asdf" : "한글암호"); Is("7-Zip AES", Diff(all, P("k7")) == null, Diff(all, P("k7")));
                // Windows 의 tar.exe 는 한글 암호를 CP949 로 씀
                Run(Tar.Exe, "-cf \"" + P("k8.zip") + "\" --format zip --options zip:encryption=zipcrypt --passphrase 한글암호 -C \"" + all + "\" odd/big.dat odd/text.log", out _); all = P("part"); Directory.CreateDirectory(P("part", "odd")); foreach (var n in new[] { "big.dat", "text.log" }) File.Copy(P("orig", "odd", n), P("part", "odd", n));
                Ex(P("k8.zip"), P("k8"), pw: "한글암호"); Is("old ZIP password, Korean", Diff(all, P("k8")) == null, Diff(all, P("k8"))); all = P("orig"); var w8 = Ex(P("k8.zip"), P("k8b"), pw: "zzz"); Is("old ZIP: wrong password writes nothing", w8.Files == 0 && !Directory.EnumerateFiles(P("k8b"), "*", SearchOption.AllDirectories).Any());
                Run(Seven, "a -ps -mhe=on \"" + P("e.7z") + "\" \"" + src + "\"", out _); var m = Throws(() => { var q = Ex(P("e.7z"), P("e7"), pw: "s"); if (q.Errors.Count > 0) throw new IOException(q.Errors[0]); }); Is("encrypted 7z: said truthfully", m != null && m.Contains("풀 수 없"), m);
                Run(Seven, "a -ps \"" + P("e2.7z") + "\" \"" + src + "\"", out _); m = Throws(() => { var q = Ex(P("e2.7z"), P("e8"), pw: "s"); if (q.Errors.Count > 0) throw new IOException(q.Errors[0]); }); Is("encrypted 7z, names open: said truthfully", m != null && m.Contains("풀 수 없"), m);
                foreach (var me in new[] { "LZMA", "BZip2", "Deflate64", "ZSTD", "PPMd" }) { string z = P(me + ".zip"); if (Run(Seven, "a -mm=" + me + " \"" + z + "\" \"" + src + "\"", out _) != 0) continue; var q = Ex(z, P("m-" + me)); Is("ZIP with " + me + ": same, or said", q.Errors.Count > 0 || Diff(all, P("m-" + me)) == null, Diff(all, P("m-" + me))); if (q.Errors.Count > 0) Console.WriteLine("     " + me + ": " + q.Errors[0]); }
                foreach (var x in new[] { "gzip .gz", "bzip2 .bz2", "xz .xz" }) { var s = x.Split(' '); string f = P("orig", "odd", "text.log"), z = P("one.log" + s[1]); Run(Seven, "a -t" + s[0] + " \"" + z + "\" \"" + f + "\"", out _); var q = Ex(z, P("one" + s[1])); Is("single " + s[1], Raw(P("one" + s[1], "one.log")).SequenceEqual(Raw(f)) && q.Errors.Count == 0, string.Join("|", q.Errors)); File.WriteAllBytes(z, Raw(z).Take(Raw(z).Length / 2).ToArray()); q = Ex(z, P("cut" + s[1])); Is("cut " + s[1] + " is an error", q.Errors.Count > 0 && !File.Exists(P("cut" + s[1], "one.log"))); }
            }
            byte[] G(string t) { var m = new MemoryStream(); using (var z = new GZipStream(m, CompressionMode.Compress, true)) z.Write(Encoding.UTF8.GetBytes(t), 0, Encoding.UTF8.GetByteCount(t)); return m.ToArray(); }
            File.WriteAllBytes(P("two.txt.gz"), G("one ").Concat(G("two")).ToArray()); Ex(P("two.txt.gz"), P("two")); File.WriteAllBytes(P("pad.txt.gz"), G("padded").Concat(new byte[700]).ToArray()); Is("gz with zeros behind it", Ex(P("pad.txt.gz"), P("pad")).Errors.Count == 0 && Txt(P("pad", "pad.txt")) == "padded"); Is("gz of two parts: both", Txt(P("two", "two.txt")) == "one two", Txt(P("two", "two.txt")));
        }

        // ── 같은 이름 ──
        static void T_SameNames()
        {
            string a = Put("a/x.txt", "A"), b = Put("b/x.txt", "B"), d1 = Path.GetDirectoryName(Put("a/dir/in.txt", "1")), d2 = Path.GetDirectoryName(Put("b/dir/in.txt", "2"));
            foreach (var ext in Made) { string z = P("s" + ext); var r = Archive.Create(z, new[] { a, b, d1, d2, a }, 5, null, null, No); string o = P("s-out" + ext); Ex(z, o); Is(ext + ": same names from different folders all packed", Txt(Path.Combine(o, "x.txt")) == "A" && Txt(Path.Combine(o, "x (2).txt")) == "B" && Txt(Path.Combine(o, "dir", "in.txt")) == "1" && Txt(Path.Combine(o, "dir (2)", "in.txt")) == "2" && r.Notes.Count == 2, r.Notes.Count); }
            string c = P("case.zip"); using (var z = new ZipArchive(File.Create(c), ZipArchiveMode.Create)) foreach (var n in new[] { "A.txt", "a.txt", "a.txt.", "q:w", "q_w", "same", "same", "CON", "nul.txt", "com1.log", "../../out.txt", "C:/abs.txt", "/root.txt", "d/../../e.txt", new string('n', 250) + ".txt" }) using (var w = new StreamWriter(z.CreateEntry(n).Open())) w.Write(n);
            string t = P("case"); var x = Ex(c, t); var got = Directory.GetFiles(t, "*", SearchOption.AllDirectories).Select(f => File.ReadAllText(f)).OrderBy(s => s, StringComparer.Ordinal).ToArray(); Is("odd and equal names: every entry kept", got.Length == 15 && x.Files == 15 && x.Errors.Count == 0, got.Length + " " + string.Join("|", x.Errors)); Is("nothing outside the folder", !File.Exists(P("out.txt")) && !File.Exists(P("e.txt")) && !File.Exists(Path.Combine(Path.GetDirectoryName(W), "out.txt")));
            // 규칙
            string k = P("rule"); Directory.CreateDirectory(k); string one = P("one.zip"); Mk(one, a); File.WriteAllText(Path.Combine(k, "x.txt"), "old"); File.SetAttributes(Path.Combine(k, "x.txt"), FileAttributes.ReadOnly);
            var s1 = Ex(one, k, Conflict.Skip); Is("skip", Txt(Path.Combine(k, "x.txt")) == "old" && s1.Skipped == 1); Ex(one, k, Conflict.Rename); Is("rename", Txt(Path.Combine(k, "x.txt")) == "old" && Txt(Path.Combine(k, "x (2).txt")) == "A"); Ex(one, k, Conflict.Overwrite); Is("overwrite a read-only file", Txt(Path.Combine(k, "x.txt")) == "A");
            Directory.CreateDirectory(P("fold", "x.txt")); Is("a folder with the file's name stays", Ex(one, P("fold")).Errors.Count == 1 && Directory.Exists(P("fold", "x.txt")));
            using (new FileStream(Path.Combine(k, "x.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) { var l = Ex(one, k); Is("locked target: error, not success", l.Errors.Count == 1 && l.Files == 0); }
            Is("entry that isn't there is an error", Throws(() => Ex(one, k, Conflict.Overwrite, null, false, "nope.txt")) != null);
        }

        // ── 압축하는 동안 · 원본 ──
        static void T_Sources()
        {
            string d = P("live"); for (int i = 0; i < 30; i++) Put("live/f" + i + ".txt", new string((char)('a' + i % 26), 5000)); Put("live/movie.mp4", Rnd(2 << 20, 5)); Put("live/user.zip.part", "mine");
            foreach (var ext in new[] { ".zip", ".7z" })
            {
                string z = P("live" + ext); using (new FileStream(P("live", "f3.txt"), FileMode.Open, FileAccess.Read, FileShare.None)) using (new FileStream(P("live", "movie.mp4"), FileMode.Open, FileAccess.Read, FileShare.None)) { var r = Archive.Create(z, new[] { d }, 5, null, null, No); Is(ext + ": locked files are named, the rest is packed", r.Errors.Count == 2 && r.Files == 30, r.Errors.Count + "/" + r.Files); Archive.Verify(r, null, null, No); Is(ext + ": originals stay", Archive.Unsafe(r, d, new string[0]) != null); }
                // 가운데가 잠긴 저장 파일: 되감고 이 파일만 빠짐
                using (var f = new FileStream(P("live", "movie.mp4"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { f.Lock(1500000, 1000); var r = Archive.Create(z, new[] { d }, 5, null, null, No); Is(ext + ": half readable file is left out", r.Errors.Count == 1, r.Errors.Count); Second(ext + " after a read error", z, null); Is(ext + ": rest fine", Ex(z, null, test: true).Files == 31, Ex(z, null, test: true).Files); f.Unlock(1500000, 1000); }
                var ok = Archive.Create(z, new[] { d }, 5, null, null, No); Archive.Verify(ok, null, null, No); Is(ext + ": all in, may go", Archive.Unsafe(ok, d, new string[0]) == null); string nf = Put("live/later.txt", "new"); Is(ext + ": file added later keeps the originals", Archive.Unsafe(ok, d, new string[0]) != null); File.Delete(nf);
                File.AppendAllText(P("live", "f1.txt"), "+"); Is(ext + ": file changed later keeps the originals", Archive.Unsafe(ok, d, new string[0]) != null); ok = Archive.Create(z, new[] { d }, 5, null, null, No, Excl.Parse("f2.*")); Archive.Verify(ok, null, null, No); Is(ext + ": left-out names keep the originals", Archive.Unsafe(ok, d, new string[0]) != null); Is(ext + ": left out", !Archive.Open(z).Entries.Any(e => e.Name.EndsWith("/f2.txt")) && Archive.Open(z).Entries.Any(e => e.Name.EndsWith("/f20.txt")));
                // 취소: 있던 압축 파일은 그대로
                var was = Raw(z); var cts = new CancellationTokenSource(); Is(ext + ": cancel", Throws(() => Archive.Create(z, new[] { d }, 5, null, (a, b, c) => cts.Cancel(), cts.Token)) != null && Raw(z).SequenceEqual(was)); using (new FileStream(z, FileMode.Open, FileAccess.Read, FileShare.Read)) Is(ext + ": archive in use: error, it stays", Throws(() => Archive.Create(z, new[] { d }, 5, null, null, No)) != null && Raw(z).SequenceEqual(was));
                // 만들 파일이 그 폴더 안에
                string self = P("live", "self" + ext); Archive.Create(self, new[] { d }, 5, null, null, No); var again = Archive.Create(self, new[] { d }, 5, null, null, No); Is(ext + ": does not pack itself", !Archive.Open(self).Entries.Any(e => e.Name.Contains("self"))); File.Delete(self);
            }
            Is("the user's own .part file stays", Txt(P("live", "user.zip.part")) == "mine"); Mk(P("user.zip"), P("live", "f1.txt")); Put("user2.zip.part", "download"); Mk(P("user2.zip"), P("live", "f1.txt")); Is("x.zip.part is not touched", Txt(P("user2.zip.part")) == "download"); File.Delete(P("user2.zip.part"));
            // 링크: 안쪽은 넣지 않고 알림, 원본은 둠
            string real = Path.GetDirectoryName(Put("elsewhere/precious.txt", "p")); Run("cmd.exe", "/c mklink /J \"" + P("live", "jn") + "\" \"" + real + "\"", out _);
            foreach (var ext in new[] { ".zip", ".7z" }) { var r = Archive.Create(P("jn" + ext), new[] { d }, 5, null, null, No); Archive.Verify(r, null, null, No); Is(ext + ": link folder is not entered, said, originals stay", r.Notes.Count == 1 && !Archive.Open(P("jn" + ext)).Entries.Any(e => e.Name.Contains("precious")) && Archive.Unsafe(r, d, new string[0]) != null, r.Notes.Count); }
            // 밖을 가리키는 정션이 있는 곳에 풀기
            string z1 = P("esc.zip"); using (var z = new ZipArchive(File.Create(z1), ZipArchiveMode.Create)) using (var w = new StreamWriter(z.CreateEntry("jn/precious.txt").Open())) w.Write("evil"); var e1 = Ex(z1, d); Is("junction out of the folder is not written through", Txt(P("elsewhere", "precious.txt")) == "p" && e1.Errors.Count == 1); Directory.Delete(P("live", "jn"));
        }

        // ── ZIP 고치기 ──
        static void T_Update()
        {
            string src = P("u"); Put("u/a.txt", "a"); Put("u/k/b.txt", "b"); string z = P("u.zip"); Mk(z, src); var keep = Raw(z); string n = Put("n/a.txt", "new"), n2 = Put("m/a.txt", "new2");
            var r = Zip.Update(z, new[] { n, n2 }, "u", null, Level.Normal, null, No); Ex(z, P("u1")); Is("replace + same name twice", Txt(P("u1", "u", "a.txt")) == "new" && Txt(P("u1", "u", "a (2).txt")) == "new2" && Txt(P("u1", "u", "k", "b.txt")) == "b"); Second("updated", z, P("u1"));
            var was = Raw(z); var cts = new CancellationTokenSource(); Is("cancel leaves it", Throws(() => Zip.Update(z, new[] { n }, null, null, Level.Normal, (a, b, c) => cts.Cancel(), cts.Token)) != null && Raw(z).SequenceEqual(was)); using (new FileStream(z, FileMode.Open, FileAccess.Read, FileShare.Read)) Is("in use: error, it stays", Throws(() => Zip.Update(z, new[] { n }, null, null, Level.Normal, null, No)) != null && Raw(z).SequenceEqual(was));
            Labs.WriteZone(z, "[ZoneTransfer]\r\nZoneId=3\r\n"); Zip.Update(z, null, null, new[] { "u/k" }, Level.Normal, null, No); Is("deleted, internet mark kept", Zip.List(z).All(e => !e.Name.StartsWith("u/k")) && Labs.ReadZone(z) != null);
            // 유닉스에서 만든 ZIP: 권한 · 링크 · 설명이 남는지 (python 이 있을 때)
            string py = P("mk.py"); File.WriteAllText(py, "import zipfile,sys\nz=zipfile.ZipFile(sys.argv[1],'w')\ni=zipfile.ZipInfo('run.sh');i.create_system=3;i.external_attr=0o100755<<16;i.comment=b'note';i.extra=b'\\x75\\x78\\x04\\x00abcd';z.writestr(i,'#!')\ni=zipfile.ZipInfo('ln');i.create_system=3;i.external_attr=0o120777<<16;z.writestr(i,'run.sh')\nz.comment=b'about';z.close()\n");
            if (Try(() => Run("python", "-I \"" + py + "\" \"" + P("unix.zip") + "\"", out _)) == 0)
            {
                Zip.Update(P("unix.zip"), new[] { n }, null, null, Level.Normal, null, No); var l = Zip.List(P("unix.zip"), out string br, out byte[] about); var s = l.First(e => e.Name == "run.sh"); Is("unix rights, comment, extra kept", s.Mode == 0x81ED && Encoding.ASCII.GetString(s.Note) == "note" && s.Ext != null && s.Ext.Length == 8 && Encoding.ASCII.GetString(about) == "about" && l.First(e => e.Name == "ln").IsLink);
                var x = Ex(P("unix.zip"), P("unix")); Is("link in a ZIP gives the file it points to", Txt(P("unix", "ln")) == "#!" && x.Errors.Count == 0, Txt(P("unix", "ln")));
            }
        }
        static int Try(Func<int> f) { try { return f(); } catch (System.ComponentModel.Win32Exception) { return -1; } }

        // ── tar 의 링크 · 옛 이름 · 형식 바꾸기 ──
        static void T_Tar()
        {
            string py = P("mk.py"), precious = Put("home/precious.txt", "p"); File.WriteAllText(py, "import tarfile,io,sys\nt=tarfile.open(sys.argv[1],'w',format=tarfile.GNU_FORMAT,encoding=sys.argv[3],errors='strict')\ndef f(n,b):\n i=tarfile.TarInfo(n);i.size=len(b);t.addfile(i,io.BytesIO(b))\ndef l(n,to,k=tarfile.SYMTYPE):\n i=tarfile.TarInfo(n);i.type=k;i.linkname=to;t.addfile(i)\nf('한글.txt',b'k')\nl('out',sys.argv[2]);f('out/precious.txt',b'evil')\nl('up','../home');f('up/precious.txt',b'evil')\nf('d/a.txt',b'a')\nl('d/b.txt','a.txt');l('hard.txt','d/a.txt',tarfile.LNKTYPE);l('dead','nowhere')\nf('../../esc.txt',b'e')\nt.close()\n", new UTF8Encoding(false));
            foreach (var enc in new[] { "utf-8", "cp949" })
            {
                string t = P(enc + ".tar"); if (Try(() => Run("python", "-I \"" + py + "\" \"" + t + "\" \"" + P("home").Replace('\\', '/') + "\" " + enc, out _)) != 0) return; string o = P("t-" + enc); var r = Ex(t, o);
                Is(enc + " tar: Korean name", Txt(Path.Combine(o, "한글.txt")) == "k", string.Join("|", Directory.GetFiles(o).Select(Path.GetFileName))); Is(enc + " tar: links never lead out", Txt(precious) == "p" && !File.Exists(P("esc.txt")) && Txt(Path.Combine(o, "esc.txt")) == "e"); Is(enc + " tar: links inside", Txt(Path.Combine(o, "d", "b.txt")) == "a" && Txt(Path.Combine(o, "hard.txt")) == "a"); Is(enc + " tar: links that lead out or nowhere are named", r.Notes.Count >= 1, string.Join("|", r.Notes.Concat(r.Errors)));
            }
            // 깨진 tar.gz · 7z
            Odd(); foreach (var ext in new[] { ".tar.gz", ".7z", ".tar.zst", ".tar.xz", ".tar.bz2", ".tar" })
            {
                string z = P("br" + ext); Archive.Create(z, new[] { P("odd") }, 5, null, null, No); var b = Raw(z); File.WriteAllBytes(z, b.Take(b.Length * 2 / 3).ToArray()); string m = Throws(() => { var r = Ex(z, null, test: true); if (r.Errors.Count > 0) throw new IOException(r.Errors[0]); }); Is("cut " + ext + ": test fails", m != null); b[b.Length / 2] ^= 0xFF; b[b.Length / 2 + 1] ^= 0xFF; File.WriteAllBytes(z, b); m = Throws(() => { var r = Ex(z, null, test: true); if (r.Errors.Count > 0) throw new IOException(r.Errors[0]); }); if (ext != ".tar") Is("damaged " + ext + ": test fails", m != null);
            }
            // 형식 바꾸기
            string s = P("c1.zip"); Mk(s, P("odd")); string into = P("cv", "c2.7z"); Directory.CreateDirectory(P("cv")); var cv = Archive.Convert(Archive.Open(s), into, 5, null, null, No); Is("convert zip to 7z", cv.Errors.Count == 0 && Directory.GetFileSystemEntries(P("cv")).Length == 1, Directory.GetFileSystemEntries(P("cv")).Length); Ex(into, P("c2")); Is("converted: same", Diff(Path.Combine(P("c2"), "odd"), P("odd")) == null, Diff(Path.Combine(P("c2"), "odd"), P("odd")));
        }
    }
}
