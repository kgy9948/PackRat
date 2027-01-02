// ZIP 이 아닌 형식: libarchive(La) → 안 되면 앱 안의 코드(Managed). 이름 · 쓰는 법은 Windows 판의 Tar(tar.exe)와 같음
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NowKit;

namespace ZipNow
{
    public static class Tar
    {
        public static bool Available => true;
        public static string Version => La.Ok ? La.Version : "SharpCompress 1.0";
        /// <summary>7-Zip 명령 (있으면 암호 걸린 7z 를 만들 수 있음) · xz 명령</summary>
        public static string Seven => _seven ??= Kit.Which("7zz") ?? Kit.Which("7z") ?? Kit.Which("7za") ?? Kit.Which("7zr") ?? ""; static string _seven;
        static bool SevenPw => Seven.Length > 0 && !Seven.EndsWith("7zr");
        public static bool Lzma => La.Ok || Seven.Length > 0; public static bool Bz2 => true; public static bool Zstd => true; static bool Xz => La.Ok || Kit.Which("xz") != null;

        /// <summary>만들 수 있는 형식 (확장자, 이름)</summary>
        public static List<(string ext, string name)> Formats()
        {
            var r = new List<(string, string)> { (".zip", "ZIP") }; if (Lzma) r.Add((".7z", "7z")); r.Add((".tar.gz", "tar.gz")); r.Add((".tar.zst", "tar.zst")); if (Xz) r.Add((".tar.xz", "tar.xz")); r.Add((".tar.bz2", "tar.bz2")); r.Add((".tar", "tar")); if (Rar.Available) r.Add((".rar", "RAR")); return r;
        }
        /// <summary>암호를 걸 수 있는 형식인지</summary>
        public static bool CanLock(string ext) => ext == ".zip" || ext == ".7z" && SevenPw || ext == ".rar" && Rar.Available;

        static readonly string[] Exts = { ".7z", ".tar", ".tgz", ".tar.gz", ".tbz", ".tbz2", ".tar.bz2", ".txz", ".tar.xz", ".tzst", ".tar.zst", ".tar.lz4", ".tar.lz", ".rar", ".cab", ".iso", ".xar", ".cpio", ".lzh", ".lha", ".arj", ".ace", ".gz", ".bz2", ".xz", ".zst", ".lz4", ".lz", ".001" };
        public static bool Handles(string path) => Exts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)); public static string[] OpenExts => Exts;
        static readonly string[] Singles = { ".bz2", ".xz", ".zst", ".lz4", ".lz", ".lzma", ".z" };
        static bool Single(string p) => Single_(ZipNow.Parts.Plain(p)); static bool Single_(string p) => Singles.Any(e => p.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && !Path.GetFileNameWithoutExtension(p).EndsWith(".tar", StringComparison.OrdinalIgnoreCase);

        // ── 이름 ──
        static readonly Encoding Strict = new UTF8Encoding(false, true); static Encoding _kr;
        /// <summary>이름 글자: UTF-8 이 아니면 옛 한국어 Windows(CP949)로</summary>
        public static string Text(byte[] b) { try { return Strict.GetString(b); } catch (DecoderFallbackException) { } Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); _kr ??= Encoding.GetEncoding(949); return _kr.GetString(b); }
        internal static string Clean(byte[] b) { if (b == null) return "data"; string s = Hangul.Compose(Text(b)); while (s.StartsWith("./")) s = s.Substring(2); return s.TrimStart('/'); }

        /// <summary>나뉜 압축 파일이면 모든 조각 (a.part1.rar · a.r00 · a.7z.001), 아니면 자기 자신</summary>
        public static List<string> Parts(string path)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)), n = Path.GetFileName(path); var one = new List<string> { path }; Match m;
            if ((m = Regex.Match(n, @"^(.*\.part)(\d+)(\.rar)$", RegexOptions.IgnoreCase)).Success) { string pre = m.Groups[1].Value, ext = m.Groups[3].Value; int w = m.Groups[2].Length; return Run(i => pre + i.ToString().PadLeft(w, '0') + ext, 1); }
            if ((m = Regex.Match(n, @"^(.*\.)(\d{3})$")).Success) { string pre = m.Groups[1].Value; return Run(i => pre + i.ToString("000"), 1); }
            if (n.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)) { string b = n.Substring(0, n.Length - 3); if (File.Exists(Path.Combine(dir, b + "r00"))) return one.Concat(Run(i => b + "r" + i.ToString("00"), 0)).ToList(); }
            return one;
            List<string> Run(Func<int, string> f, int i) { var l = new List<string>(); for (; File.Exists(Path.Combine(dir, f(i))); i++) l.Add(Path.Combine(dir, f(i))); return l.Count > 0 ? l : one; }
        }
        /// <summary>7z 조각(.001 …)은 이어 붙여야 하므로 여러 권짜리 RAR 만 그대로 넘김</summary>
        static bool NeedsManaged(List<string> parts) { if (parts.Count < 2) return false; var h = new byte[4]; try { using var f = File.OpenRead(parts[0]); f.ReadAtLeast(h, 4, false); } catch (IOException) { } return h[0] == 'R' && h[1] == 'a' || h[0] == 0x37 && h[1] == 0x7A; }

        static T OnThread<T>(Func<T> f) { if (Labs.On("quiet")) { T r = default; Exception e = null; var t = new Thread(() => { Nix.LowerThread(); try { r = f(); } catch (Exception ex) { e = ex; } }) { IsBackground = true }; t.Start(); t.Join(); if (e != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e); return r; } return f(); }

        /// <summary>목록. 항목의 Eng 에 어느 쪽으로 읽었는지 (1 = libarchive, 2 = 앱 안)</summary>
        /// <param name="broken">잘렸거나 깨져 앞에서부터 찾아낸 것만일 때 그 까닭</param>
        public static List<ZEntry> List(string path, string password, out string broken, CancellationToken ct = default)
        {
            broken = null; var parts = Parts(path); Exception first = null; var l = new List<ZEntry>(); const string Part = "압축 파일의 목록이 손상되었습니다. 찾아낸 항목만 보입니다"; bool Some(Exception ex) => l.Count > 0 && ex.Message != Zip.Wrong && !l.Any(e => e.Encrypted);
            if (La.Ok && !NeedsManaged(parts))
                try { using var gz = IsGz(path) ? new GzIn(path) : null; La.Read(parts, password, gz == null && Single(path), (e, _) => l.Add(e), ct, gz); if (Single(path) && l.Count == 1) { l[0].Name = Archive.BaseName(path); l[0].CSize = new FileInfo(path).Length; if (l[0].Time == default) l[0].Time = File.GetLastWriteTime(path); } if (l.Count > 0 && !l.Any(e => e.Encrypted)) return l; }
                catch (LaException ex) { if (Some(ex)) { broken = Part; return l; } first = ex; }
            l.Clear(); try { Managed.List(parts, password, l, ct); return l; } catch (Exception ex) when (ex is IOException or InvalidDataException && Some(ex)) { broken = Part; return l; } catch (Exception ex) when (first != null && ex is NotSupportedException) { throw new InvalidDataException(first.Message); }
        }

        /// <summary>gzip 은 우리가 풀어서 libarchive 에 넘김: libarchive 는 gzip 끝의 확인 값을 보지 않아, 내용이 바뀐 .tar.gz 를 멀쩡하다고 함</summary>
        static bool IsGz(string path) { try { using var f = File.OpenRead(path); return f.ReadByte() == 0x1F && f.ReadByte() == 0x8B; } catch (IOException) { return false; } }

        public static string Friendly(string err)
        {
            if (string.IsNullOrWhiteSpace(err)) return "압축 파일을 읽지 못했습니다"; bool H(string s) => err.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;
            if (H("passphrase") || H("encrypt")) return Zip.Wrong; if (H("Unrecognized archive format")) return "지원하지 않는 형식이거나 손상된 압축 파일입니다"; if (H("Truncated") || H("unexpected end")) return "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)";
            if (H("No space left")) return "디스크에 남은 공간이 없습니다"; if (H("checksum") || H("CRC") || H("Damaged") || H("corrupt")) return "CRC 오류 (손상)"; return err.Split('\n').Last(x => x.Trim().Length > 0).Trim();
        }

        /// <summary>풀기 · 검사: 항목이 나오는 차례대로 Sink 에</summary>
        public static OpResult Extract(Arc a, string dest, Func<ZEntry, bool> only, Conflict conflict, Prog prog, CancellationToken ct, bool test) => OnThread(() =>
        {
            var sw = Stopwatch.StartNew(); var res = new OpResult { Output = dest }; var parts = Parts(a.Path); bool managed = !La.Ok || a.Entries.Any(e => e.Eng == 2) || NeedsManaged(parts), single = Single(a.Path); string one = single && a.Entries.Count == 1 ? a.Entries[0].Name : null;
            long total = Math.Max(1, a.Entries.Where(e => !e.IsDir && (only == null || only(e))).Select(e => e.USize).Total()), done = 0, limit = Look.Limit(a.OnDisk); var sink = new Sink(dest, conflict, res, test); sink.Room(a.Entries.Where(e => !e.IsDir && (only == null || only(e)))); var by = new Dictionary<string, ZEntry>(StringComparer.Ordinal); foreach (var e in a.Entries) by[e.Name] = e;
            void Each(ZEntry e, Func<Stream, long> copy)
            {
                if (one != null) e.Name = one; if (only != null && !only(e)) return; uint k = e.Mode & St.Fmt; if (e.IsDir) { sink.Dir(e); return; } if (e.Hard || k == St.Lnk && e.Link != null) { sink.Link(e); return; }
                if (k == St.Lnk) { var ms = new MemoryStream(); copy(new Meter(ms, _ => { if (ms.Length > 65536) throw new InvalidDataException("크기가 맞지 않음 (손상)"); })); e.Link = Text(ms.ToArray()); if (e.Link.Length > 0) sink.Link(e); return; } if (k is not (0 or St.Reg)) { sink.Error(e.Name, "소켓 · 장치 파일이라 건너뜀"); sink.Skip(); return; }
                try { if (sink.File_(e, o => { var m = new Meter(o, n => { done += n; if (!test && !a.BigOk && done > limit) throw Look.Over(done); prog?.Invoke(Math.Min(done, total), total, e.Name); }); return copy(m); }) && by.TryGetValue(e.Name, out var z)) z.Out = e.Out; }
                catch (LaException ex) { sink.Error(e.Name, ex.Message); if (ex.Message == Zip.Wrong) throw; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && !Nix.Fatal(ex) && ex.Message != Zip.Wrong) { sink.Error(e.Name, Nix.Say(ex)); }
            }
            try { if (managed) Managed.Read(parts, a.Password, Each, ct); else { using var gz = IsGz(a.Path) ? new GzIn(a.Path) : null; La.Read(parts, a.Password, gz == null && single, Each, ct, gz); } }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException) { string m = Managed.Say(ex); if (Nix.Fatal(ex)) throw new IOException(m); if (!res.Errors.Any(x => x.Contains(I18n.T(m)))) res.Errors.Add(m); }
            if (managed && res.Errors.Count == 0) try { using var h = File.OpenRead(a.Path); if (h.ReadByte() == 0xFD && h.ReadByte() == 0x37) res.Notes.Add(I18n.T("이 시스템에는 libarchive 가 없어 .xz 의 확인 값은 견주지 못했습니다")); } catch (IOException) { }
            sink.Finish(); res.Time = sw.Elapsed; return res;
        });
        /// <summary>쓰지 않고 항목마다 내용을 읽음 (비교)</summary>
        internal static void Each(Arc a, Action<ZEntry, Func<Stream, long>> each, CancellationToken ct)
        {
            if (a.Kind == ArcKind.Gz1) { using var z = new GzIn(a.Path); each(a.Entries[0], o => { var b = new byte[1 << 18]; long t = 0; int n; while ((n = z.Read(b, 0, b.Length)) > 0) { ct.ThrowIfCancellationRequested(); o.Write(b, 0, n); t += n; } return t; }); return; }
            var parts = Parts(a.Path); bool managed = !La.Ok || a.Entries.Any(e => e.Eng == 2) || NeedsManaged(parts), single = Single(a.Path); string one = single && a.Entries.Count == 1 ? a.Entries[0].Name : null; void Named(ZEntry e, Func<Stream, long> copy) { if (one != null) e.Name = one; each(e, copy); }
            if (managed) Managed.Read(parts, a.Password, Named, ct); else { using var gz = IsGz(a.Path) ? new GzIn(a.Path) : null; La.Read(parts, a.Password, gz == null && single, Named, ct, gz); }
        }
        sealed class Meter : Stream
        {
            readonly Stream _s; readonly Action<int> _n; public Meter(Stream s, Action<int> n) { _s = s; _n = n; } public override void Write(byte[] b, int o, int c) { _s.Write(b, o, c); _n(c); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException(); public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }

        /// <summary>만들기. ext = .7z · .tar.gz … / level 0(저장) ~ 9</summary>
        public static OpResult Create(string output, IList<string> inputs, string ext, Plan plan, string password, Prog prog, CancellationToken ct, int fileCount, long totalBytes, Excl excl = null) => OnThread(() =>
        {
            int level = plan.Level; var sw = Stopwatch.StartNew(); var res = new OpResult { Output = output }; string part = Disk.Temp(Path.GetFullPath(output)); bool pw = !string.IsNullOrEmpty(password); if (pw && !CanLock(ext)) throw new NotSupportedException(ext == ".7z" ? "암호 걸린 7z 를 만들려면 7-Zip 이 필요합니다 (7zip 또는 p7zip 꾸러미). ZIP 은 그대로 암호를 걸 수 있습니다." : "이 형식은 암호를 걸 수 없습니다. ZIP 을 쓰세요.");
            if (ext == ".7z" && !Lzma) throw new NotSupportedException("7z 를 만들려면 libarchive 나 7-Zip 이 필요합니다 (libarchive13 또는 7zip 꾸러미).");
            if (ext == ".tar.xz" && !Xz) throw new NotSupportedException("tar.xz 를 만들려면 libarchive 나 xz 가 필요합니다 (libarchive13 또는 xz-utils 꾸러미).");
            if (ext is not (".7z" or ".tar" or ".tar.gz" or ".tar.bz2" or ".tar.xz" or ".tar.zst")) throw new NotSupportedException("만들 수 없는 형식입니다: " + ext);
            var items = Zip.WalkAll(inputs, Path.GetFullPath(output), res, ct, excl); if (ext != ".tar" && Labs.On("alike")) items = Labs.Alike(items, i => i.St.IsDir, i => i.Rel); long total = Math.Max(1, items.Where(i => i.St.IsReg).Sum(i => i.St.Size)), done = 0; void Step(long n, string name) { done += n; prog?.Invoke(done, total, name); }
            try
            {
                if (ext == ".7z" && (pw || !La.Ok)) SevenZip(part, items, level, password, res, prog, ct);
                else if (ext == ".7z") Seven7(part, items, plan, res, prog, total, ct);
                else if (La.Ok && ext is not (".tar" or ".tar.gz" or ".tar.zst"))
                {
                    int th = plan.Lzma; var (f, o) = ext switch { ".tar.xz" => ("xz", "xz:compression-level=" + level + ",xz:threads=" + th), _ => ("bzip2", "bzip2:compression-level=" + Math.Max(1, level)) };
                    try { La.Write(part, items, f, o, false, res, Step, ct); } catch (LaException ex) when (done == 0 && ex.Message.Contains("ndefined option")) { La.Write(part, items, f, o.Split(',')[0], false, res, Step, ct); }   // 옛 libarchive 는 threads 를 모름
                }
                else if (ext == ".tar.xz") XzPipe(part, items, level, res, Step, ct);
                else Managed.Write(part, items, ext, plan, res, Step, ct);
                // 넣은 원본 적어 두기 (원본을 치우기 전에 견줌): 그사이 바뀌었거나 오류가 난 것은 빼고
                res.Packed = new(StringComparer.Ordinal); foreach (var i in items) if (i.Link != null) res.Packed[i.Full] = new(i.St.Size, i.St.Time); else if (i.St.IsReg && Nix.Stat(i.Full, true) is { } now && now.Size == i.St.Size && now.Time == i.St.Time && !res.Errors.Any(x => x.StartsWith(i.Full, StringComparison.Ordinal))) res.Packed[i.Full] = new(i.St.Size, i.St.Time);
                if (File.Exists(output)) { var t = Archive.Extract(Archive.Open(part, password), null, null, Conflict.Skip, null, ct, true); if (t.Errors.Count > 0 || t.Files != res.Files) throw new IOException(I18n.F("만든 압축 파일을 다시 읽어 보니 문제가 있어, 있던 파일을 그대로 두었습니다: {0}", t.Errors.FirstOrDefault() ?? "")); }
                Disk.Put(part, Path.GetFullPath(output), true);
            }
            catch { try { File.Delete(part); } catch (IOException) { } throw; }
            res.Time = sw.Elapsed; return res;
        });

        /// <summary>7z 를 여러 코어로 (../src/Seven.cs). 링크는 링크로, 권한도 함께</summary>
        static void Seven7(string part, List<Zip.Src> items, Plan plan, OpResult res, Prog prog, long total, CancellationToken ct)
        {
            long at = 0; string now = ""; void Half(long k) { long v = Interlocked.Add(ref at, k); prog?.Invoke(Math.Min(v / 2, total), total, now); } var list = items.Select(i => new SevenItem { Name = i.Rel, Full = i.Full, Dir = i.St.IsDir, Time = i.St.Time, Size = i.St.Size, Data = i.Link == null ? null : Encoding.UTF8.GetBytes(i.Link), Attr = (i.St.IsDir ? 0x10u : 0x20u) | 0x8000u | i.St.Mode << 16 }).ToList(); int lv = plan.Level;
            Lzma2.Write(part, list, lv, lv == 0 ? 1 : plan.Lzma, plan.Seg, (x, to) =>
            {
                now = x.Name; if (x.Data != null) { to(x.Data, x.Data.Length); res.Files++; return true; } FileStream f; try { f = new FileStream(x.Full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { res.Errors.Add(x.Full + ": " + Nix.Say(ex)); res.Skipped++; return false; }
                using (f) { var b = new byte[1 << 20]; int n; long got = 0; while (true) { ct.ThrowIfCancellationRequested(); try { n = f.Read(b, 0, b.Length); } catch (IOException ex) { res.Errors.Add(x.Full + ": " + Nix.Say(ex)); break; } if (n == 0) break; to(b, n); got += n; Half(lv == 0 ? n * 2L : n); } if (got < x.Size) res.Errors.Add(x.Full + ": 압축하는 동안 파일이 줄어들었습니다"); res.Files++; res.Bytes += got; } return true;
            }, lv == 0 ? null : n => Half(n), ct);
        }

        /// <summary>7-Zip 명령으로 (암호는 표준 입력으로 넘겨 프로세스 목록에 보이지 않게)</summary>
        static void SevenZip(string part, List<Zip.Src> items, int level, string password, OpResult res, Prog prog, CancellationToken ct)
        {
            if (items.Any(i => i.Renamed)) throw new IOException("7-Zip 으로는 서로 다른 폴더의 같은 이름을 함께 넣을 수 없습니다. ZIP 을 쓰세요.");
            foreach (var g in items.Where(i => i.Rel.TrimEnd('/').IndexOf('/') < 0).GroupBy(i => Path.GetDirectoryName(Zip.NoSlash(i.Full))))
            {
                string list = Path.Combine(Kit.RuntimeDir, "zipnow-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".txt"); var roots = g.Select(i => i.Rel.TrimEnd('/')).ToHashSet(); var mine = items.Where(i => roots.Contains(i.Rel.Split('/')[0])).ToList(); if (mine.Any(i => i.Rel.Contains('\n'))) throw new IOException("이름에 줄바꿈이 든 파일은 7-Zip 으로 넣을 수 없습니다.");
                // 이모지 등(U+FFFF 밖)이 든 이름은 7-Zip 이 목록 파일에서 읽지 못해 인자로 넘김
                var names = mine.Where(i => !i.St.IsDir || !items.Any(k => k != i && k.Rel.StartsWith(i.Rel, StringComparison.Ordinal))).Select(i => i.Rel.TrimEnd('/')).ToLookup(n => n.Any(char.IsSurrogate)); if (names[true].Sum(n => n.Length * 4 + 8) > 1 << 20) throw new IOException("이모지가 든 이름이 너무 많아 7-Zip 으로 넣을 수 없습니다. ZIP 을 쓰세요."); File.WriteAllText(list, string.Join("\n", names[false]) + "\n", new UTF8Encoding(false));
                try
                {
                    var args = new List<string> { "a", "-t7z", "-mx=" + level, "-mmt=" + Zip.Threads, "-snl", "-y", "-bso0", "-bse2", "-bsp1", "-scsUTF-8", "-spd" }; if (Labs.On("alike")) args.Add("-mqs=on"); if (!string.IsNullOrEmpty(password)) { args.Add("-p"); args.Add("-mhe=on"); } args.Add("--"); args.Add(Path.GetFullPath(part)); args.InsertRange(args.IndexOf("--"), names[true].Select(n => "-i!" + n)); if (names[false].Any()) args.Insert(args.IndexOf("--"), "-i@" + list);
                    var psi = Kit.Psi(Seven, args); psi.WorkingDirectory = g.Key; psi.RedirectStandardInput = psi.RedirectStandardOutput = psi.RedirectStandardError = true; psi.StandardInputEncoding = new UTF8Encoding(false); psi.Environment["LC_ALL"] = "C.UTF-8"; using var p = Process.Start(psi);
                    if (!string.IsNullOrEmpty(password)) { p.StandardInput.Write(password + "\n" + password + "\n"); } p.StandardInput.Close(); var err = p.StandardError.ReadToEndAsync(); using var reg = ct.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
                    var sb = new StringBuilder(); int c; while ((c = p.StandardOutput.Read()) >= 0) { if (c is '\r' or '\n' or 8) { var m = Regex.Match(sb.ToString(), @"^\s*(\d+)%"); if (m.Success) prog?.Invoke(int.Parse(m.Groups[1].Value), 100, sb.ToString().Substring(m.Length).Trim(' ', '+', '0', '1', '2', '3', '4', '5', '6', '7', '8', '9')); sb.Clear(); } else sb.Append((char)c); }
                    p.WaitForExit(); ct.ThrowIfCancellationRequested(); if (p.ExitCode > 1) { Kit.Log("7-Zip: " + err.Result); throw new IOException("7-Zip: " + Friendly(err.Result)); } if (p.ExitCode == 1) res.Errors.AddRange(err.Result.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Take(20));
                    res.Files += mine.Count(i => !i.St.IsDir); res.Bytes += mine.Where(i => i.St.IsReg).Sum(i => i.St.Size);
                }
                finally { File.Delete(list); }
            }
        }
        static void XzPipe(string part, List<Zip.Src> items, int level, OpResult res, Action<long, string> step, CancellationToken ct)
        {
            string tar = part + ".tar"; try { Managed.Write(tar, items, ".tar", 0, res, step, ct); var psi = Kit.Psi(Kit.Which("xz"), new[] { "-" + level, "-T" + Zip.Threads, "-c", "--", tar }); psi.RedirectStandardOutput = true; using var p = Process.Start(psi); using var reg = ct.Register(() => { try { p.Kill(); } catch (InvalidOperationException) { } }); using (var o = File.Create(part)) p.StandardOutput.BaseStream.CopyTo(o); p.WaitForExit(); ct.ThrowIfCancellationRequested(); if (p.ExitCode != 0) throw new IOException("xz: " + p.ExitCode); } finally { File.Delete(tar); }
        }
    }

    /// <summary>RAR 만들기: 공개되지 않은 형식이라 배포판의 rar 명령이 있을 때만</summary>
    public static class Rar
    {
        public static string Exe => _exe ??= Kit.Which("rar") ?? ""; static string _exe; public static bool Available => Exe.Length > 0;
        public static OpResult Create(string output, IList<string> inputs, int level, string password, CancellationToken ct)
        {
            if (!Available) throw new NotSupportedException("RAR 로 만들려면 rar 명령이 필요합니다 (RAR 은 압축 방식이 공개되지 않은 형식)."); var sw = Stopwatch.StartNew(); var args = new List<string> { "a", "-ep1", "-r", "-y", "-idq", "-ol", "-m" + Math.Max(0, Math.Min(5, (level + 1) / 2)) }; bool pw = !string.IsNullOrEmpty(password); if (pw) args.Add("-hp"); args.Add("--"); args.Add(output); args.AddRange(inputs.Select(Zip.NoSlash));
            if (File.Exists(output)) File.Delete(output); var psi = Kit.Psi(Exe, args); psi.RedirectStandardError = psi.RedirectStandardOutput = psi.RedirectStandardInput = true; using var p = Process.Start(psi); if (pw) p.StandardInput.Write(password + "\n" + password + "\n"); p.StandardInput.Close(); var o = p.StandardOutput.ReadToEndAsync();
            using (ct.Register(() => { try { p.Kill(); } catch (InvalidOperationException) { } })) { string err = p.StandardError.ReadToEnd(); p.WaitForExit(); ct.ThrowIfCancellationRequested(); if (p.ExitCode != 0) throw new IOException("rar: " + (err.Trim().Length > 0 ? err.Trim() : "exit " + p.ExitCode)); } return new OpResult { Output = output, Time = sw.Elapsed };
        }
    }
}
