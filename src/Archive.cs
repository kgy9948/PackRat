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
        public long Size; public DateTime Time;   // 연 때의 파일 (그 뒤에 바뀌면 목록을 다시 읽음)
        public string Broken; // 잘렸거나 목록이 깨져 전부는 아닐 때 그 까닭 (null = 온전함)
        public long Total => Entries.Where(e => !e.IsDir).Select(e => e.USize).Total();
        /// <summary>디스크에서 차지하는 크기 (나뉜 조각이면 모두)</summary>
        public long OnDisk => Parts.Size(Path);
        /// <summary>여러 조각으로 나뉜 것 (고칠 수 없음)</summary>
        public bool Split => Parts.All(Path).Count > 1;
        public List<Finding> Finds;   // 살펴본 결과 (창에서 열 때)
        public bool BigOk;    // 풀면 지나치게 커져도 된다고 사용자가 답함
        public long Packed => Kind == ArcKind.Zip ? Entries.Select(e => e.CSize).Total() : OnDisk;
        public int FileCount => Entries.Count(e => !e.IsDir);
        public bool Encrypted => Entries.Any(e => e.Encrypted);
    }

    public static class Archive
    {
        public static readonly string[] OpenExts = new[] { ".zip", ".zipx" }.Concat(Tar.OpenExts).Distinct().ToArray();
        public static bool IsArchive(string path) => Parts.Exists(path) && (OpenExts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || Zip.IsZip(path));

        static bool Single(string path) => (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase));

        public static Arc Open(string path, string password = null, CancellationToken ct = default)
        {
            var a = new Arc { Path = Path.GetFullPath(path), Password = password }; var set = Parts.Of(a.Path); if (set.Files.Count > 1) a.Path = path = set.First; a.Size = Parts.Size(a.Path); a.Time = Parts.Time(a.Path);
            if (Zip.IsZip(path))
            {
                a.Kind = ArcKind.Zip;
                a.Entries = Zip.List(path, out a.Broken, out _);
                a.Native = Zip.CanNative(a.Entries);
                if (!a.Native && !Tar.Available) throw new NotSupportedException("이 ZIP 은 암호 · 특수 압축 방식을 써서 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
                return a;
            }
#if !LINUX
            if (La.Ok) { Tar.Open(a, ct); return a; }
#endif
            if (Single(Parts.Plain(path)) && !LooksTar(path))
            {
                a.Kind = ArcKind.Gz1;
                var fi = new FileInfo(path);
                a.Entries = new List<ZEntry> { new ZEntry { Name = Path.GetFileNameWithoutExtension(path), USize = GzSize(path), CSize = fi.Length, Time = fi.LastWriteTime } };
                return a;
            }
            if (!Tar.Available) throw new NotSupportedException("이 형식을 풀려면 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
            a.Kind = ArcKind.Tar;
            a.Entries = Tar.List(path, password, out a.Broken
#if LINUX
                , ct
#endif
                );
            return a;
        }

        internal static long GzSize(string path) { try { using (var f = Parts.Open(path)) { if (f.Length < 4) return 0; f.Position = f.Length - 4; var b = new byte[4]; f.Read(b, 0, 4); return BitConverter.ToUInt32(b, 0); } } catch { return 0; } }
        static bool LooksTar(string path)
        {
            try { using (var f = Parts.Open(path)) using (var z = new GZipStream(f, CompressionMode.Decompress)) { var b = new byte[512]; int n = 0, r; while (n < 512 && (r = z.Read(b, n, 512 - n)) > 0) n += r; return n == 512 && b[257] == 'u' && b[258] == 's' && b[259] == 't' && b[260] == 'a' && b[261] == 'r'; } }
            catch { return false; }
        }

        /// <summary>압축 파일 이름에서 확장자 떼기 (a.tar.gz → a)</summary>
        public static string BaseName(string path)
        {
            string n = Path.GetFileName(Parts.Plain(path)); var vol = System.Text.RegularExpressions.Regex.Match(n, @"^(.+)\.part0*1\.rar$", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (vol.Success) return vol.Groups[1].Value;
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
            if (Parts.Exists(a.Path) && (Parts.Size(a.Path) != a.Size || Parts.Time(a.Path) != a.Time)) { var b = Open(a.Path, a.Password); a.Kind = b.Kind; a.Entries = b.Entries; a.Native = b.Native; a.Broken = b.Broken; a.Size = b.Size; a.Time = b.Time; }
            var only = Selector(names); foreach (var e in a.Entries) e.Out = null;
            if (names != null && a.Entries.Count > 0 && !a.Entries.Any(only)) throw new FileNotFoundException(NowKit.I18n.F("압축 파일에 없는 항목: {0}", string.Join(", ", names.Take(5))));
            if (!test && Look.TooBig(a, only) is string big) throw new BigException(big);
            var r = Extract_(a, dest, names, only, conflict, prog, ct, test);
            if (test && r.Files == 0 && r.Errors.Count == 0) r.Errors.Add("검사할 파일이 하나도 없습니다 (빈 압축 파일)");   // 아무것도 보지 않고 '이상 없음' 이라 하지 않음
            if (a.Broken != null) r.Errors.Insert(0, a.Broken);   // 찾아낸 것을 다 풀었어도 '이상 없음' 이 아님
            return r;
        }
        static OpResult Extract_(Arc a, string dest, IList<string> names, Func<ZEntry, bool> only, Conflict conflict, Prog prog, CancellationToken ct, bool test)
        {
#if LINUX   // 임시 폴더 없이 항목마다 바로 (심볼릭 링크 · 권한 · 암호: linux/Zip.Linux.cs · Tar.cs)
            return a.Kind == ArcKind.Gz1 ? Gunzip(a, dest, conflict, prog, ct, test) : a.Kind == ArcKind.Zip && a.Native ? Zip.Extract(a.Path, dest, a.Entries, only, conflict, prog, ct, test, 0, a.Password) : Tar.Extract(a, dest, only, conflict, prog, ct, test);
#else
            if (a.Kind == ArcKind.Zip && a.Native) return Zip.Extract(a.Path, dest, a.Entries, only, conflict, prog, ct, test, 0, a.Password);
            if (La.Ok) return Tar.Extract(a, dest, only, conflict, prog, ct, test);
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
                bool hurt = r.Errors.Count > 0;   // 어느 파일이 덜 풀렸는지 모르므로 있던 파일은 덮어쓰지 않음
                var m = Merge(tmp, dest, only, hurt && conflict == Conflict.Overwrite ? Conflict.Rename : conflict, a);
                if (hurt) r.Errors.Add("압축 파일에 문제가 있어, 있던 파일은 덮어쓰지 않고 옆에 (2) 로 풀었습니다. 풀린 파일도 확인해 주세요");
                r.Files = m.Files; r.Skipped = m.Skipped; r.Bytes = m.Bytes; r.Errors.AddRange(m.Errors); r.Notes.AddRange(m.Notes); r.Output = dest;
                return r;
            }
            finally { Disk.Wipe(tmp); }
#endif
        }

#if !LINUX
        static OpResult Merge(string from, string dest, Func<ZEntry, bool> only, Conflict conflict, Arc a)
        {
            var res = new OpResult(); var sink = new Sink(dest, conflict, res, false, a.Path); var by = new Dictionary<string, ZEntry>(StringComparer.OrdinalIgnoreCase); foreach (var e in a.Entries) by[e.Path] = e;
            // 링크 · 정션 안으로는 들어가지 않음: 압축 파일이 만든 링크를 따라가 사용자의 다른 폴더를 건드리지 않게
            void Walk(DirectoryInfo d, string pre)
            {
                foreach (var f in d.GetFileSystemInfos())
                {
                    string rel = pre + f.Name; bool link = (f.Attributes & FileAttributes.ReparsePoint) != 0; if (only != null && !only(new ZEntry { Name = rel }) && !(f is DirectoryInfo && !link)) continue;
                    var e = new ZEntry { Name = rel, Time = f.LastWriteTime, Attr = (uint)f.Attributes & 0x27 };
                    try
                    {
                        if (link) { res.Notes.Add(rel + ": " + NowKit.I18n.T("링크라 풀지 않았습니다")); res.Skipped++; continue; }
                        if (f is DirectoryInfo sd) { if (only == null || only(e)) { e.Name += "/"; e.IsDir = true; sink.Dir(e); } Walk(sd, rel + "/"); continue; }
                        if (sink.Take(e, f.FullName, ((FileInfo)f).Length) && by.TryGetValue(rel, out var z)) z.Out = e.Out;
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { res.Errors.Add(rel + ": " + ex.Message); }
                }
            }
            Walk(new DirectoryInfo(Disk.L(from)), ""); sink.Finish(); return res;
        }
#endif

        static OpResult Gunzip(Arc a, string dest, Conflict conflict, Prog prog, CancellationToken ct, bool test)
        {
            var res = new OpResult { Output = dest };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string target = test ? null : Path.Combine(dest, a.Entries[0].Name), part = null; bool replace = false; a.Entries[0].Out = null;
            if (!test)
            {
                Directory.CreateDirectory(dest);
                if (File.Exists(target)) { if (conflict == Conflict.Skip) { res.Skipped++; return res; } if (conflict == Conflict.Rename) target = Zip.Unique(target); else replace = true; }
                part = Disk.Temp(target, ".tmp");
            }
            long total = Math.Max(1, a.Entries[0].USize), done = 0;
            try
            {
                string bad = null;
#if LINUX
                using (var z = new GzIn(a.Path))
#else
                using (var f = new FileStream(a.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
                using (var z = new GZipStream(f, CompressionMode.Decompress))
#endif
                using (var o = test ? Stream.Null : new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    var buf = new byte[1 << 20]; int n;
                    try { while ((n = z.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); if (!test && !a.BigOk && done > Look.Limit(a.OnDisk)) throw Look.Over(done); o.Write(buf, 0, n); done += n; prog?.Invoke(done, total, a.Entries[0].Name); } }
                    catch (InvalidDataException) { bad = "CRC 오류 (손상)"; }
                    catch (EndOfStreamException) { bad = "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)"; }
                }
                // 끝에 적힌 크기와 견줌: 잘렸거나, 여러 조각을 이어 붙인 파일이면 앞부분만 풀린 것
#if !LINUX   // 리눅스는 GzIn 이 봄 (여러 조각을 이어 붙인 gz 도 됨)
                if (bad == null && (uint)done != (uint)a.Entries[0].USize) bad = "크기가 맞지 않습니다 (잘렸거나 여러 조각을 이어 붙인 gz)";
#endif
                if (bad != null) { res.Errors.Add(a.Entries[0].Name + ": " + bad); res.Time = sw.Elapsed; return res; }
                if (!test) { try { File.SetLastWriteTime(part, a.Entries[0].Time); } catch (IOException) { } Disk.Put(part, target, replace); a.Entries[0].Out = target;
#if !LINUX
                    if (Labs.PassZone) Labs.CopyZone(a.Path, new[] { target });
#endif
                }
                res.Files = 1; res.Bytes = done; res.Time = sw.Elapsed;
                return res;
            }
            finally { if (part != null) try { File.Delete(part); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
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

        static readonly string[][] Makes = { new[] { ".tar.gz", ".tgz" }, new[] { ".tar.xz", ".txz" }, new[] { ".tar.bz2", ".tbz2", ".tbz" }, new[] { ".tar.zst", ".tzst" }, new[] { ".zip" }, new[] { ".7z" }, new[] { ".tar" }, new[] { ".rar" } };
        /// <summary>만들 형식 (이름의 확장자로). 모르는 확장자면 null: 이름과 다른 형식의 파일을 만들지 않게</summary>
        public static string MakeExt(string output) => Makes.FirstOrDefault(m => m.Any(e => output.EndsWith(e, StringComparison.OrdinalIgnoreCase)))?[0];

        /// <summary>plan = 세기 (숫자 하나를 주면 0 저장 · 1 빠르게 · 5 보통 · 9 최대)</summary>
        public static OpResult Create(string output, IList<string> inputs, Plan plan, string password, Prog prog, CancellationToken ct, Excl excl = null)
        {
            if (!PasswordOk(password)) throw new ArgumentException(PasswordRule);
#if LINUX
            output = Disk.Real(Path.GetFullPath(output));
#endif
            inputs = inputs.Where(p => !string.Equals(Path.GetFullPath(p), Path.GetFullPath(output), Zip.Cmp)).ToList(); if (inputs.Count == 0) throw new ArgumentException(NowKit.I18n.T("압축할 파일이 없습니다."));
            string ext = MakeExt(output); if (ext == null) throw new NotSupportedException(NowKit.I18n.F("만들 수 없는 형식입니다: {0} (.zip .7z .tar.gz .tar.zst .tar.xz .tar.bz2 .tar)", Path.GetFileName(output)));
            if (ext == ".rar") return Rar.Create(output, inputs, plan.Level, password, ct
#if !LINUX
                , excl
#endif
                );
            if (ext == ".zip" && (Zip.OwnAes || string.IsNullOrEmpty(password)))
                return Zip.Create(output, inputs, ZipLevel(plan), prog, ct, plan.Cores, excl, password, plan.Mix);
            if (!Tar.Available) throw new NotSupportedException("이 형식으로 만들려면 Windows 의 tar 가 필요합니다 (Windows 10 1803 이상).");
            var (n, b) = Measure(inputs, ct, excl);
            return Tar.Create(output, inputs, ext, plan, password, prog, ct, n, b, excl);
        }

        static Level ZipLevel(Plan p) => p.Mix ? p.Kind == Preset.Tight ? Level.Max : p.Level > 5 ? Level.Strong : Level.Normal : p.Level == 0 ? Level.Store : p.Level <= 2 ? Level.Fast : p.Level <= 6 ? Level.Normal : p.Level <= 8 ? Level.Strong : Level.Max;

        /// <summary>압축 후 검사: 만든 파일을 다시 열어 CRC 확인. 결과는 r.Verified, 문제는 r.Errors 에</summary>
        public static void Verify(OpResult r, string password, Prog prog, CancellationToken ct)
        {
            try
            {
                var a = Open(r.Output, string.IsNullOrEmpty(password) ? null : password);
                var t = Extract(a, null, null, Conflict.Skip, prog, ct, true);
                r.Verified = t.Errors.Count == 0 && t.Files > 0 && (r.Packed == null || t.Files >= r.Files);
                if (t.Errors.Count == 0 && r.Verified == false) r.Errors.Add(NowKit.I18n.F("검사: 넣은 파일은 {0}개인데 압축 파일에서 {1}개만 확인했습니다", r.Files, t.Files));
                foreach (var e in t.Errors) r.Errors.Add("검사: " + e);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { r.Verified = false; r.Errors.Add("검사: " + ex.GetBaseException().Message); }
        }

        /// <summary>원본을 치워도 되는지: 만든 압축 파일을 다시 끝까지 읽어 확인하고, 지금 원본에 있는 파일이 하나도 빠짐없이 같은 내용(크기 · 고친 때)으로 들어 있는지 봄.
        /// 치우면 안 되는 까닭 (null = 치워도 됨). 뺄 이름 · 링크 · 나중에 생긴 파일이 있으면 원본을 둠</summary>
        public static string Unsafe(OpResult r, string input, IList<string> trash)
        {
            if (r.Errors.Count > 0 || r.Verified != true || r.Packed == null) return NowKit.I18n.T("압축 파일을 끝까지 확인하지 못했습니다");
            string p = Path.GetFullPath(input); var st = new Stack<string>(); if (File.Exists(p)) return Same(p, new FileInfo(p)); if (!Directory.Exists(p)) return NowKit.I18n.T("찾을 수 없음"); st.Push(p);
            string Same(string f, FileInfo i) => r.Packed.TryGetValue(f, out var k) && k.Key == i.Length && k.Value == i.LastWriteTime ? null : NowKit.I18n.F("압축 파일에 없거나 그 뒤에 바뀐 파일이 있습니다: {0}", f);
            try
            {
                while (st.Count > 0)
                    foreach (var f in new DirectoryInfo(Disk.L(st.Pop())).GetFileSystemInfos())
                    {
                        string full = Disk.S(f.FullName);
#if LINUX   // 링크도 링크로 들어감
                        if (Disk.IsLink(full)) { if (!r.Packed.ContainsKey(full)) return NowKit.I18n.F("압축 파일에 없거나 그 뒤에 바뀐 파일이 있습니다: {0}", full); continue; }
#endif
                        if (f is FileInfo i) { if (trash.Contains(f.Name, StringComparer.OrdinalIgnoreCase)) continue; var why = Same(full, i); if (why != null) return why; continue; }
                        if ((f.Attributes & FileAttributes.ReparsePoint) != 0 && Disk.IsLink(full)) return NowKit.I18n.F("다른 폴더를 가리키는 링크가 들어 있습니다: {0}", full); st.Push(full);
                    }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return ex.Message; }
            return null;
        }

        /// <summary>형식 바꾸기: 임시 폴더(만들 파일과 같은 드라이브)에 다 풀고 → 새 형식으로 압축. 원본은 그대로</summary>
        public static OpResult Convert(Arc a, string output, Plan plan, string password, Prog prog, CancellationToken ct)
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
                if (plan.Kind == Preset.Auto && plan.Why.Length == 0) plan = Presets.Choose(Preset.Auto, MakeExt(output), inputs, null, ct); var r = Create(output, inputs, plan, password, prog == null ? null : (Prog)((d, t, c) => prog(t + d, t * 2, c)), ct);
                if (r.Errors.Count == 0 && r.Files != x.Files) r.Errors.Add(NowKit.I18n.F("푼 파일은 {0}개인데 {1}개만 넣었습니다", x.Files, r.Files));
#if !LINUX
                if (Labs.PassZone) Labs.CopyZone(a.Path, new[] { output });   // 형식만 바꿔 표시를 떼지 못하게
#endif
                r.Notes.InsertRange(0, x.Notes); r.Packed = null; r.Time = sw.Elapsed;
                return r;
            }
            finally { Disk.Wipe(tmp); }
        }
    }
}
