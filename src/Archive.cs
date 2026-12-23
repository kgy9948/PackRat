// 형식에 상관없이 열기 · 만들기 · 풀기 (ZIP 은 자체 병렬 엔진, 나머지는 tar.exe)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace ZipNow
{
    public enum ArcKind { Zip, Tar, Gz1 }

    public sealed class Arc
    {
        public string Path, Password;
        public ArcKind Kind;
        public List<ZEntry> Entries;
        public bool Native;   // 자체 ZIP 엔진으로 풀 수 있음
        public long Total => Entries.Where(e => !e.IsDir).Sum(e => e.USize);
        public long Packed => Kind == ArcKind.Zip ? Entries.Sum(e => Math.Max(0, e.CSize)) : new FileInfo(Path).Length;
        public int FileCount => Entries.Count(e => !e.IsDir);
        public bool Encrypted => Entries.Any(e => e.Encrypted);
    }

    public static class Archive
    {
        public static readonly string[] OpenExts = new[] { ".zip", ".zipx" }.Concat(Tar.OpenExts).Distinct().ToArray();
        public static bool IsArchive(string path) => File.Exists(path) && (OpenExts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || Zip.IsZip(path));

        static bool Single(string path) => (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase));

        public static Arc Open(string path, string password = null)
        {
            var a = new Arc { Path = Path.GetFullPath(path), Password = password };
            if (Zip.IsZip(path))
            {
                a.Kind = ArcKind.Zip;
                a.Entries = Zip.List(path);
                a.Native = Zip.CanNative(a.Entries);
                if (!a.Native && !Tar.Available) throw new NotSupportedException("이 ZIP 은 암호 · 특수 압축 방식을 써서 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
                return a;
            }
            if (Single(path) && !LooksTar(path))
            {
                a.Kind = ArcKind.Gz1;
                var fi = new FileInfo(path);
                a.Entries = new List<ZEntry> { new ZEntry { Name = Path.GetFileNameWithoutExtension(path), USize = GzSize(path), CSize = fi.Length, Time = fi.LastWriteTime } };
                return a;
            }
            if (!Tar.Available) throw new NotSupportedException("이 형식을 풀려면 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
            a.Kind = ArcKind.Tar;
            a.Entries = Tar.List(path, password);
            return a;
        }

        static long GzSize(string path) { try { using (var f = File.OpenRead(path)) { if (f.Length < 4) return 0; f.Position = f.Length - 4; var b = new byte[4]; f.Read(b, 0, 4); return BitConverter.ToUInt32(b, 0); } } catch { return 0; } }
        static bool LooksTar(string path)
        {
            try { using (var f = File.OpenRead(path)) using (var z = new GZipStream(f, CompressionMode.Decompress)) { var b = new byte[512]; int n = 0, r; while (n < 512 && (r = z.Read(b, n, 512 - n)) > 0) n += r; return n == 512 && b[257] == 'u' && b[258] == 's' && b[259] == 't' && b[260] == 'a' && b[261] == 'r'; } }
            catch { return false; }
        }

        /// <summary>압축 파일 이름에서 확장자 떼기 (a.tar.gz → a)</summary>
        public static string BaseName(string path)
        {
            string n = Path.GetFileName(path);
            foreach (var e in new[] { ".tar.gz", ".tar.xz", ".tar.bz2", ".tar.zst", ".tar.lz4" }) if (n.EndsWith(e, StringComparison.OrdinalIgnoreCase)) return n.Substring(0, n.Length - e.Length);
            return Path.GetFileNameWithoutExtension(n);
        }

        /// <summary>맨 위 항목들 (폴더 · 파일 이름)</summary>
        public static List<string> Roots(Arc a) => a.Entries.Select(e => e.Name.TrimStart('/').Split('/')[0]).Where(s => s.Length > 0).Distinct(Zip.Names).ToList();

        /// <summary>풀 위치. mode: here · folder · smart (맨 위 항목이 하나면 여기에, 여럿이면 새 폴더에)</summary>
        public static string Dest(Arc a, string mode, string baseDir = null)
        {
            baseDir = baseDir ?? Path.GetDirectoryName(a.Path);
            if (mode == "here" || (mode == "smart" && Roots(a).Count == 1)) return baseDir;
            return Zip.Unique(Path.Combine(baseDir, BaseName(a.Path)));
        }

        /// <summary>풀면 덮어쓰게 되는 파일 수</summary>
        public static int Conflicts(Arc a, string dest, Func<ZEntry, bool> only = null)
        {
            if (!Directory.Exists(dest)) return 0;
            int n = 0;
            foreach (var e in a.Entries) if (!e.IsDir && (only == null || only(e))) { var p = Zip.SafeJoin(dest, e.Name); if (p != null && File.Exists(p)) n++; }
            return n;
        }

        /// <summary>고른 항목 (폴더를 고르면 그 안 전부)</summary>
        public static Func<ZEntry, bool> Selector(IEnumerable<string> names)
        {
            if (names == null) return null;
            var set = names.Select(n => n.TrimEnd('/')).ToList();
            return e => set.Any(s => e.Name.TrimEnd('/').Equals(s, Zip.Cmp) || e.Name.StartsWith(s + "/", Zip.Cmp));
        }

        public static OpResult Extract(Arc a, string dest, IList<string> names, Conflict conflict, Prog prog, CancellationToken ct, bool test = false)
        {
            var only = Selector(names);
#if LINUX   // 임시 폴더 없이 항목마다 바로 (심볼릭 링크 · 권한 · 암호: linux/Zip.Linux.cs · Tar.cs)
            return a.Kind == ArcKind.Gz1 ? Gunzip(a, dest, conflict, prog, ct, test) : a.Kind == ArcKind.Zip && a.Native ? Zip.Extract(a.Path, dest, a.Entries, only, conflict, prog, ct, test, 0, a.Password) : Tar.Extract(a, dest, only, conflict, prog, ct, test);
#else
            if (a.Kind == ArcKind.Zip && a.Native) return Zip.Extract(a.Path, dest, a.Entries, only, conflict, prog, ct, test);
            if (a.Kind == ArcKind.Gz1) return Gunzip(a, dest, conflict, prog, ct, test);
            long total = a.Entries.Count(e => only == null || only(e));
            if (test) return Tar.Extract(a.Path, dest, null, a.Password, total, prog, ct, true);
            // 임시 폴더(같은 드라이브)에 풀고 → 충돌 규칙대로 옮김 (경로 안전 검사 · 이름 바꾸기 · 건너뛰기를 직접 처리)
            Directory.CreateDirectory(dest);
            string tmp = Path.Combine(dest, ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tmp);
                try { File.SetAttributes(tmp, FileAttributes.Hidden | FileAttributes.Directory); } catch { }
                var pass = names != null && Tar.AnsiSafe(names) ? names.Select(n => n.TrimEnd('/')).ToList() : null;
                var r = Tar.Extract(a.Path, tmp, pass, a.Password, total, prog, ct);
                var m = Merge(tmp, dest, only, conflict);
                r.Files = m.Files; r.Skipped = m.Skipped; r.Bytes = m.Bytes; r.Errors.AddRange(m.Errors); r.Output = dest;
                return r;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
#endif
        }

#if !LINUX
        static OpResult Merge(string from, string dest, Func<ZEntry, bool> only, Conflict conflict)
        {
            var res = new OpResult();
            foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(from.Length + 1).Replace('\\', '/');
                if (only != null && !only(new ZEntry { Name = rel })) continue;
                string target = Zip.SafeJoin(dest, rel);
                if (target == null) { res.Errors.Add(rel + ": 안전하지 않은 경로라 건너뜀"); continue; }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    if (File.Exists(target))
                    {
                        if (conflict == Conflict.Skip) { res.Skipped++; continue; }
                        if (conflict == Conflict.Rename) target = Zip.Unique(target);
                        else { File.SetAttributes(target, FileAttributes.Normal); File.Delete(target); }
                    }
                    long len = new FileInfo(f).Length;
                    File.Move(f, target);
                    res.Files++; res.Bytes += len;
                }
                catch (Exception ex) { res.Errors.Add(rel + ": " + ex.Message); }
            }
            foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            {
                string rel = d.Substring(from.Length + 1).Replace('\\', '/');
                if (only != null && !only(new ZEntry { Name = rel })) continue;
                var t = Zip.SafeJoin(dest, rel); if (t != null) try { Directory.CreateDirectory(t); } catch { }
            }
            return res;
        }
#endif

        static OpResult Gunzip(Arc a, string dest, Conflict conflict, Prog prog, CancellationToken ct, bool test)
        {
            var res = new OpResult { Output = dest };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string target = test ? null : Path.Combine(dest, a.Entries[0].Name);
            if (!test)
            {
                Directory.CreateDirectory(dest);
                if (File.Exists(target)) { if (conflict == Conflict.Skip) { res.Skipped++; return res; } if (conflict == Conflict.Rename) target = Zip.Unique(target); }
            }
            long total = Math.Max(1, a.Entries[0].USize), done = 0;
            using (var f = new FileStream(a.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            using (var z = new GZipStream(f, CompressionMode.Decompress))
            using (var o = test ? Stream.Null : new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var buf = new byte[1 << 20]; int n;
                while ((n = z.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); o.Write(buf, 0, n); done += n; prog?.Invoke(done, total, a.Entries[0].Name); }
            }
            res.Files = 1; res.Bytes = done; res.Time = sw.Elapsed;
            return res;
        }

        // ── 만들기 ──
        public static (int files, long bytes) Measure(IEnumerable<string> inputs, CancellationToken ct, Excl excl = null)
        {
            int n = 0; long b = 0;
            foreach (var p in inputs)
            {
                if (File.Exists(p)) { n++; b += new FileInfo(p).Length; continue; }
                if (!Directory.Exists(p)) continue;
                var st = new Stack<string>(); st.Push(p);
                while (st.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var d = st.Pop();
                    try { foreach (var f in new DirectoryInfo(d).EnumerateFileSystemInfos()) { if (excl != null && excl.Skip(f.FullName.Substring(Zip.NoSlash(p).Length).Replace('\\', '/'))) continue; if (f is FileInfo fi) { n++; b += fi.Length; } else if ((f.Attributes & FileAttributes.ReparsePoint) == 0) st.Push(f.FullName); } } catch { }
                }
            }
            return (n, b);
        }

        /// <summary>압축 파일 이름 정하기: 하나면 그 이름, 여럿이면 부모 폴더 이름</summary>
        public static string DefaultOutput(IList<string> inputs, string ext)
        {
            string first = Zip.NoSlash(Path.GetFullPath(inputs[0]));
            string dir = Path.GetDirectoryName(first) ?? first;
            string name = inputs.Count == 1 ? (File.Exists(first) ? Path.GetFileNameWithoutExtension(first) : Path.GetFileName(first)) : Path.GetFileName(Zip.NoSlash(dir));
            if (string.IsNullOrEmpty(name)) name = "archive";
            return Zip.Unique(Path.Combine(dir, name + ext));
        }

        /// <summary>새로 거는 암호에 쓸 수 있는 글자: 영어 · 숫자 · 특수문자 (띄어쓰기 · " · \ 와 한글 등은 빼서, 어느 프로그램 · 어느 기기에서나 같은 암호로 열리게).
        /// 이미 있는 파일을 열 때는 아무 글자나 됨</summary>
        public static bool PasswordChar(char c) => c > ' ' && c < 127 && c != '"' && c != '\\';
        public static bool PasswordOk(string p) => string.IsNullOrEmpty(p) || p.All(PasswordChar);
        public const string PasswordRule = "암호에는 영어 · 숫자 · 특수문자만 쓸 수 있습니다 (한글 · 띄어쓰기 · \" · \\ 는 안 됨).";

        /// <summary>level: 0 저장 · 1 빠르게 · 5 보통 · 9 최대</summary>
        public static OpResult Create(string output, IList<string> inputs, int level, string password, Prog prog, CancellationToken ct, Excl excl = null)
        {
            if (!PasswordOk(password)) throw new ArgumentException(PasswordRule);
            string ext = output.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || output.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) ? ".tar.gz"
                : output.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase) ? ".tar.xz" : output.EndsWith(".tar.bz2", StringComparison.OrdinalIgnoreCase) ? ".tar.bz2"
                : output.EndsWith(".tar.zst", StringComparison.OrdinalIgnoreCase) ? ".tar.zst" : Path.GetExtension(output).ToLowerInvariant();
            if (ext == ".rar") return Rar.Create(output, inputs, level, password, ct);
            if (ext == ".zip" && (Zip.OwnAes || string.IsNullOrEmpty(password)))
                return Zip.Create(output, inputs, level == 0 ? Level.Store : level <= 2 ? Level.Fast : Level.Normal, prog, ct, 0, excl, password);
            if (!Tar.Available) throw new NotSupportedException("이 형식으로 만들려면 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
            var (n, b) = Measure(inputs, ct, excl);
            return Tar.Create(output, inputs, ext, level, password, prog, ct, n, b, excl);
        }

        /// <summary>압축 후 검사: 만든 파일을 다시 열어 CRC 확인. 결과는 r.Verified, 문제는 r.Errors 에</summary>
        public static void Verify(OpResult r, string password, Prog prog, CancellationToken ct)
        {
            try
            {
                var a = Open(r.Output, string.IsNullOrEmpty(password) ? null : password);
                var t = Extract(a, null, null, Conflict.Skip, prog, ct, true);
                r.Verified = t.Errors.Count == 0;
                foreach (var e in t.Errors) r.Errors.Add("검사: " + e);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { r.Verified = false; r.Errors.Add("검사: " + ex.GetBaseException().Message); }
        }

        /// <summary>형식 바꾸기: 임시 폴더(만들 파일과 같은 드라이브)에 다 풀고 → 새 형식으로 압축. 원본은 그대로</summary>
        public static OpResult Convert(Arc a, string output, int level, string password, Prog prog, CancellationToken ct)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(output));
            string tmp = Path.Combine(dir, ".zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Directory.CreateDirectory(tmp);
                try { File.SetAttributes(tmp, FileAttributes.Hidden | FileAttributes.Directory); } catch { }
                var x = Extract(a, tmp, null, Conflict.Overwrite, prog == null ? null : (Prog)((d, t, c) => prog(d, t * 2, c)), ct);
                if (x.Errors.Count > 0) throw new IOException(string.Join("\n", x.Errors.Take(10)));
                var inputs = Directory.EnumerateFileSystemEntries(tmp).ToList();
                if (inputs.Count == 0) throw new InvalidDataException("빈 압축 파일입니다");
                var r = Create(output, inputs, level, password, prog == null ? null : (Prog)((d, t, c) => prog(t + d, t * 2, c)), ct);
                r.Time = sw.Elapsed;
                return r;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }
    }
}
