// ZIP 이 아닌 형식 (7z · tar · gz · xz · bz2 · zst · rar · 암호 ZIP …) 은 Windows 에 들어 있는 tar.exe (libarchive) 로
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public static class Tar
    {
        public static string Exe => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
        static string _ver;
        /// <summary>"bsdtar 3.8.9 - libarchive 3.8.9 zlib/… liblzma/… bz2lib/… libzstd/…" (없으면 "")</summary>
        public static string Version { get { if (_ver == null) { try { _ver = File.Exists(Exe) && Kit.Run(Exe, "--version", out var o, 10000) == 0 ? o.Trim() : ""; } catch { _ver = ""; } } return _ver; } }
        public static bool Available => Version.Length > 0;
        public static bool Lzma => Version.Contains("liblzma");
        public static bool Bz2 => Version.Contains("bz2lib");
        public static bool Zstd => Version.Contains("libzstd");

        /// <summary>만들 수 있는 형식 (확장자, 이름)</summary>
        public static List<(string ext, string name)> Formats()
        {
            var r = new List<(string, string)> { (".zip", "ZIP") };
            if (!Available) return r;
            if (Lzma) r.Add((".7z", "7z"));
            r.Add((".tar.gz", "tar.gz"));
            if (Zstd) r.Add((".tar.zst", "tar.zst"));
            if (Lzma) r.Add((".tar.xz", "tar.xz"));
            if (Bz2) r.Add((".tar.bz2", "tar.bz2"));
            r.Add((".tar", "tar"));
            return r;
        }

        static readonly string[] Exts = { ".7z", ".tar", ".tgz", ".tar.gz", ".tbz", ".tbz2", ".tar.bz2", ".txz", ".tar.xz", ".tzst", ".tar.zst", ".tar.lz4", ".rar", ".cab", ".iso", ".xar", ".cpio", ".lzh", ".lha", ".gz", ".bz2", ".xz", ".zst" };
        public static bool Handles(string path) => Exts.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        public static string[] OpenExts => Exts;

        /// <summary>tar 실행. stderr 의 "x 이름" / "a 이름" 줄로 진행 상황을 알림</summary>
        static int Run(string args, Action<string> line, CancellationToken ct, out string err, string workDir = null)
        {
            var psi = new ProcessStartInfo(Exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.Default, StandardOutputEncoding = Encoding.Default, WorkingDirectory = workDir ?? Environment.CurrentDirectory };
            var sb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.ErrorDataReceived += (s, e) => { if (e.Data == null) return; if (e.Data.StartsWith("x ") || e.Data.StartsWith("a ")) line?.Invoke(e.Data.Substring(2)); else lock (sb) sb.AppendLine(e.Data); };
                p.Start(); p.BeginErrorReadLine();
                var drain = System.Threading.Tasks.Task.Run(() => { try { p.StandardOutput.BaseStream.CopyTo(Stream.Null, 1 << 20); } catch { } });
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                while (!p.WaitForExit(200))
                    if (ct.IsCancellationRequested) { try { p.Kill(); } catch { } p.WaitForExit(3000); ct.ThrowIfCancellationRequested(); }
                p.WaitForExit();
                err = sb.ToString().Trim();
                return p.ExitCode;
            }
        }

        static string Q(string s) => Kit.Quote(s);
        static string Pass(string pw) => string.IsNullOrEmpty(pw) ? "" : " --passphrase " + Q(pw);

        /// <summary>목록 (tar -tv). 크기는 tar 가 알려 주는 원래 크기</summary>
        public static List<ZEntry> List(string path, string password = null)
        {
            var psi = new ProcessStartInfo(Exe, "-tvf " + Q(path) + Pass(password)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.Default, StandardErrorEncoding = Encoding.Default };
            var list = new List<ZEntry>();
            string err;
            using (var p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                string l;
                // -rw-rw-r--  0 0      0     200000 Dec 09 05:31 in/f1.txt
                var rx = new Regex(@"^([\-dlhcbps][\-rwxsStT]{9})\S*\s+\d+\s+\S+\s+\S+\s+(\d+)\s+(\S+)\s+(\d{1,2})\S*\s+([\d:]{4,5})\s+(.*)$");
                while ((l = p.StandardOutput.ReadLine()) != null)
                {
                    var m = rx.Match(l);
                    if (!m.Success) continue;
                    string name = m.Groups[6].Value; int arrow = name.IndexOf(" -> ", StringComparison.Ordinal); if (m.Groups[1].Value[0] == 'l' && arrow > 0) name = name.Substring(0, arrow);
                    var e = new ZEntry { Name = name.Replace('\\', '/'), IsDir = m.Groups[1].Value[0] == 'd', USize = long.Parse(m.Groups[2].Value), CSize = -1 };
                    if (e.IsDir && !e.Name.EndsWith("/")) e.Name += "/";
                    e.Time = ParseTime(m.Groups[3].Value, m.Groups[4].Value, m.Groups[5].Value);
                    list.Add(e);
                }
                p.WaitForExit();
                err = errTask.Result.Trim();
                if (p.ExitCode != 0 && list.Count == 0) throw new InvalidDataException(Friendly(err));
            }
            return list;
        }
        static DateTime ParseTime(string mon, string day, string hm)
        {
            try
            {
                int mo = Array.IndexOf(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, mon) + 1;
                if (mo == 0) { var dg = new string(mon.Where(char.IsDigit).ToArray()); mo = dg.Length > 0 ? int.Parse(dg) : 1; }
                if (hm.Contains(":")) { var t = hm.Split(':'); var d = new DateTime(DateTime.Now.Year, mo, int.Parse(day), int.Parse(t[0]), int.Parse(t[1]), 0); return d > DateTime.Now.AddDays(1) ? d.AddYears(-1) : d; }
                return new DateTime(int.Parse(hm), mo, int.Parse(day));
            }
            catch { return default; }
        }

        public static string Friendly(string err)
        {
            if (string.IsNullOrWhiteSpace(err)) return "압축 파일을 읽지 못했습니다";
            if (err.IndexOf("passphrase", StringComparison.OrdinalIgnoreCase) >= 0 || err.IndexOf("encrypt", StringComparison.OrdinalIgnoreCase) >= 0) return "암호가 필요하거나 틀렸습니다";
            if (err.IndexOf("Unrecognized archive format", StringComparison.OrdinalIgnoreCase) >= 0) return "지원하지 않는 형식이거나 손상된 압축 파일입니다";
            if (err.IndexOf("Truncated", StringComparison.OrdinalIgnoreCase) >= 0) return "압축 파일이 잘렸습니다 (다운로드가 덜 됐거나 손상됨)";
            var l = err.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).Last();
            return l.StartsWith("tar.exe: ") ? l.Substring(9) : l;
        }

        /// <summary>만들기. ext = .7z · .tar.gz … / level 0(저장) ~ 9</summary>
        public static OpResult Create(string output, IList<string> inputs, string ext, int level, string password, Prog prog, CancellationToken ct, int fileCount, long totalBytes, Excl excl = null)
        {
            var sw = Stopwatch.StartNew();
            var res = new OpResult { Output = output };
            int th = Zip.Threads;
            string fmt = ext == ".7z" ? "--format 7zip" : ext == ".zip" ? "--format zip" : "--format pax";
            string filt = ext.EndsWith(".gz") ? " --gzip" : ext.EndsWith(".xz") ? " --xz" : ext.EndsWith(".bz2") ? " --bzip2" : ext.EndsWith(".zst") ? " --zstd" : "";
            var opts = new List<string>();
            if (ext == ".7z") { opts.Add("7zip:compression=" + (level == 0 ? "store" : Lzma ? "lzma2" : "deflate")); if (level > 0) opts.Add("7zip:compression-level=" + level); }
            else if (ext == ".zip") { opts.Add("zip:compression=" + (level == 0 ? "store" : "deflate")); if (level > 0) opts.Add("zip:compression-level=" + level); if (!string.IsNullOrEmpty(password)) opts.Add("zip:encryption=aes256"); }
            else if (ext.EndsWith(".gz")) opts.Add("gzip:compression-level=" + Math.Max(1, level));
            else if (ext.EndsWith(".xz")) { opts.Add("xz:compression-level=" + Math.Max(0, level)); opts.Add("xz:threads=" + th); }
            else if (ext.EndsWith(".bz2")) opts.Add("bzip2:compression-level=" + Math.Max(1, level));
            else if (ext.EndsWith(".zst")) { opts.Add("zstd:compression-level=" + (level <= 1 ? 1 : level >= 9 ? 19 : level * 2)); opts.Add("zstd:threads=" + th); }
            string part = output + ".part";
            var sb = new StringBuilder("-cvf " + Q(part) + " " + fmt + filt);
            if (opts.Count > 0) sb.Append(" --options " + Q(string.Join(",", opts)));
            sb.Append(Pass(password));
            if (excl != null) foreach (var x in excl.Raw) sb.Append(" --exclude " + Q(x));
            foreach (var g in inputs.Select(Path.GetFullPath).GroupBy(p => Path.GetDirectoryName(p.TrimEnd('\\'))))
            {
                sb.Append(" -C " + Q(g.Key));
                foreach (var p in g) sb.Append(" " + Q(Path.GetFileName(p.TrimEnd('\\'))));
            }
            if (sb.Length > 30000) throw new InvalidOperationException("한 번에 고른 항목이 너무 많습니다. 상위 폴더를 골라 압축하세요.");
            long n = 0;
            try
            {
                int code = Run(sb.ToString(), name => { n++; prog?.Invoke(n, Math.Max(1, fileCount), name); }, ct, out var err);
                if (code != 0) { try { File.Delete(part); } catch { } throw new IOException(Friendly(err)); }
                if (err.Length > 0) res.Errors.AddRange(err.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
                if (File.Exists(output)) File.Delete(output);
                File.Move(part, output);
            }
            catch (OperationCanceledException) { try { File.Delete(part); } catch { } throw; }
            res.Files = fileCount; res.Bytes = totalBytes; res.Time = sw.Elapsed;
            return res;
        }

        /// <summary>풀기 (dest 에 바로). names = 고른 항목만 (null = 전부)</summary>
        public static OpResult Extract(string path, string dest, IList<string> names, string password, long total, Prog prog, CancellationToken ct, bool test = false)
        {
            var sw = Stopwatch.StartNew();
            var res = new OpResult { Output = dest };
            if (!test) Directory.CreateDirectory(dest);
            var sb = new StringBuilder((test ? "-xvOf " : "-xvf ") + Q(path) + Pass(password));
            if (!test) sb.Append(" -C " + Q(dest));
            if (names != null) foreach (var x in names) sb.Append(" " + Q(x));
            long n = 0;
            int code = Run(sb.ToString(), name => { n++; prog?.Invoke(n, Math.Max(1, total), name); }, ct, out var err);
            res.Files = n; res.Time = sw.Elapsed;
            if (code != 0) res.Errors.Add(Friendly(err));
            return res;
        }

        /// <summary>이 이름들을 명령줄로 그대로 넘길 수 있는지 (ANSI 코드 페이지로 표현 가능)</summary>
        public static bool AnsiSafe(IEnumerable<string> names)
        {
            var enc = Encoding.GetEncoding(Encoding.Default.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            try { foreach (var s in names) enc.GetBytes(s); return true; } catch { return false; }
        }
    }
}
