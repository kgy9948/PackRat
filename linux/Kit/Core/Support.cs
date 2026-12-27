// 문의 · 버그 리포트: 개인정보(사용자 이름 · 홈 폴더 · 이메일 · 토큰 · 컴퓨터 이름 · IP)를 가린 로그 ZIP + 요약이 채워진 메일. 화면은 UI/SupportUi.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace NowKit
{
    public static partial class Support
    {
        public const string Email = "kgy9948@naver.com", XUrl = "https://x.com/daenamu_Labs", DonateUrl = "https://kgy9948.github.io/#support";
        /// <summary>앱이 따로 쓰는 기록 파일 (있으면 ZIP 에 가려서 넣음)</summary>
        public static readonly List<string> ExtraLogs = new();
        static string Tx(string ko, string en) => I18n.En ? en : ko;

        public static string Summary(string what, string error, string when, string auto)
        {
            string last = LastLogError(); string Clean(string s) { s = Redact((s ?? "").Trim()); return s == "" ? "-" : s; }
            string t = ((error ?? "") + " " + last).ToLowerInvariant(); var hints = new List<string>();
            if (t.Contains("denied") || t.Contains("권한") || t.Contains("permission")) hints.Add(Tx("권한 부족", "Insufficient permissions"));
            if (t.Contains("network") || t.Contains("socket") || t.Contains("연결") || t.Contains("timeout") || t.Contains("ssl")) hints.Add(Tx("네트워크 · 연결 문제", "Network / connection problem"));
            if (t.Contains("no space") || t.Contains("공간")) hints.Add(Tx("저장 공간 문제", "Disk space"));
            if (t.Contains("fuse")) hints.Add(Tx("AppImage 를 붙이는 FUSE 가 없음", "FUSE for AppImage is missing"));
            return RedactAll(string.Join("\n", new[]
            {
                "[" + Kit.Meta.Name + " v" + Kit.VersionText + " Linux] " + Tx("버그 리포트", "Bug report"), "", Tx("■ 어떤 기기", "■ Device") + "\n" + auto, Tx("■ 어느 조건에서", "■ Conditions") + ": " + Clean(what),
                Tx("■ 어떤 오류가", "■ Error") + ": " + Clean(error) + (last != "" ? "\n" + Tx("  최근 기록된 오류: ", "  Last logged error: ") + last : ""), Tx("■ 언제", "■ When") + ": " + Clean(when),
                Tx("■ 왜 (추정)", "■ Why (guess)") + ": " + (hints.Count == 0 ? Tx("확인 전", "Unknown yet") : string.Join("; ", hints)), "", Tx("(로그 ZIP 을 첨부해 주세요)", "(Please attach the log ZIP)")
            }));
        }
        public static string Mailto(string summary) => "mailto:" + Email + "?subject=" + Uri.EscapeDataString("[" + Kit.Meta.Name + " v" + Kit.VersionText + " Linux] " + Tx("버그 리포트", "Bug report")) + "&body=" + Uri.EscapeDataString(summary.Length > 1500 ? summary.Substring(0, 1500) + "…" : summary);

        public static string MakeZip(string summary)
        {
            string dir = Kit.Private(Path.Combine(Kit.StateDir, "reports")), path = Path.Combine(dir, Kit.Meta.Name + "-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            using var fs = new FileStream(path, FileMode.Create); using var z = new ZipArchive(fs, ZipArchiveMode.Create);
            void Entry(string name, string text) { using var w = new StreamWriter(z.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(text); }
            Entry("summary.txt", RedactAll(summary)); Entry("system.txt", AutoSummary(true));
            foreach (var f in new[] { Path.Combine(Kit.StateDir, "log.old.txt"), Kit.LogPath, Path.Combine(Kit.DataDir, "settings.json") }.Concat(ExtraLogs)) if (Tail(f, 2 << 20) is { } text) Entry("logs/" + Path.GetFileName(f), RedactAll(text));
            return path;
        }
        static string Tail(string path, int max)
        {
            try { if (!File.Exists(path)) return null; using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); if (s.Length > max) s.Seek(-max, SeekOrigin.End); using var r = new StreamReader(s, Encoding.UTF8); return r.ReadToEnd(); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        static string LastLogError() { var l = (Tail(Kit.LogPath, 256 << 10) ?? "").Split('\n').LastOrDefault(x => Regex.IsMatch(x, @"\b(error|failed|exception)\b|오류|실패", RegexOptions.IgnoreCase)); return l == null ? "" : Redact(l.Trim()); }

        // ── 개인정보 가리기 ──
        public static string RedactAll(string text) => string.Join("\n", (text ?? "").Replace("\r\n", "\n").Split('\n').Select(Redact));
        public static string Redact(string line)
        {
            if (string.IsNullOrEmpty(line)) return line;
            line = Regex.Replace(line, @"(?i)((?:[\w-]*(?:token|secret|password|passwd|authorization|api[-_ ]?key|cookie|bearer)|\bpin)\s*[""']?\s*[:=]\s*[""']?)[^""',;}\r\n]+", "$1[가림]");
            line = Regex.Replace(line, @"\b(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]+", "[긴 키 가림]");
            if (Kit.Home.Length > 1) line = line.Replace(Kit.Home, "~");
            line = Regex.Replace(line, @"(/home/|/Users/|/run/media/|/media/)[^/\s""':]+", "$1<user>"); line = Regex.Replace(line, @"(/run/user/)\d+", "$1<uid>");
            foreach (var who in new[] { Environment.UserName, Environment.MachineName }) if (!string.IsNullOrEmpty(who) && who.Length >= 3 && who != "root") line = Regex.Replace(line, @"(?i)(?<![A-Za-z0-9])" + Regex.Escape(who) + @"(?![A-Za-z0-9])", "<user>");
            line = Regex.Replace(line, @"(?i)\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", m => m.Value == Email ? m.Value : "[email]");
            line = Regex.Replace(line, @"\b[A-Za-z0-9_\-]{32,}\b", "[긴 키 가림]"); return Regex.Replace(line, @"\b(\d{1,3})\.(\d{1,3})\.\d{1,3}\.\d{1,3}\b", "$1.$2.x.x");
        }

        // ── 기기 정보 ──
        static string First(string path, string key) { try { var l = File.ReadLines(path).FirstOrDefault(x => x.StartsWith(key)); return l == null ? "" : l.Substring(l.IndexOfAny(new[] { '=', ':' }) + 1).Trim().Trim('"'); } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } }
        static string Whole(string path) { try { return File.ReadAllText(path).Trim('\0', '\n', ' '); } catch (IOException) { return ""; } catch (UnauthorizedAccessException) { return ""; } }
        /// <summary>화면이 채움: "1920x1080 @1.25"</summary>
        public static Func<string> Screens;
        public static string AutoSummary(bool full = false)
        {
            var b = new StringBuilder(); string E(string k) => Environment.GetEnvironmentVariable(k) ?? "";
            b.Append(Tx("앱", "App") + ": " + Kit.Meta.Name + " v" + Kit.VersionText + " (" + Kit.Package.ToString().ToLowerInvariant() + ", " + Kit.Arch + ")\n");
            string os = First("/etc/os-release", "PRETTY_NAME="); b.Append("Linux: " + (os == "" ? "?" : os) + " · " + Whole("/proc/sys/kernel/osrelease") + "\n");
            string dev = (Whole("/sys/class/dmi/id/sys_vendor") + " " + Whole("/sys/class/dmi/id/product_name")).Trim(); if (dev != "") b.Append(Tx("기기", "Device") + ": " + dev + "\n");
            b.Append("CPU: " + First("/proc/cpuinfo", "model name") + " · " + Environment.ProcessorCount + " threads\n");
            if (long.TryParse(First("/proc/meminfo", "MemTotal").Split(' ')[0], out long kb)) b.Append("RAM: " + (kb / 1048576.0).ToString("0.0") + " GB\n");
            b.Append(Tx("데스크톱", "Desktop") + ": " + E("XDG_CURRENT_DESKTOP") + " · " + E("XDG_SESSION_TYPE") + (Screens?.Invoke() is { Length: > 0 } s ? " · " + s : "") + "\n" + Tx("언어", "Language") + ": " + E("LANG"));
            if (full)
            {
                b.Append("\n.NET: " + Environment.Version + "\nFUSE: " + DesktopEntry.FuseOk); try { b.Append("\nglibc: " + System.Runtime.InteropServices.Marshal.PtrToStringUTF8(gnu_get_libc_version())); } catch (Exception) { }
                try { b.Append("\n" + Tx("남은 공간", "Free space") + ": " + Kit.Size(new DriveInfo(Kit.Home).AvailableFreeSpace)); } catch (Exception) { }
                b.Append("\n" + string.Join("\n", new[] { "xdg-open", "pkexec", "notify-send", "gdbus", "secret-tool" }.Select(t => t + ": " + (Kit.Which(t) != null))));
            }
            return RedactAll(b.ToString());
        }
        [System.Runtime.InteropServices.DllImport("libc")] static extern IntPtr gnu_get_libc_version();
    }
}
