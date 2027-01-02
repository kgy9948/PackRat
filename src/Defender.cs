// Microsoft Defender 로 살펴보기 (덤): Windows 에 들어 있는 MpCmdRun.exe 로 그 파일만 검사. 관리자 권한 없이, 설정은 바꾸지 않고, 찾아도 지우거나 옮기지 않음(-DisableRemediation)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NowKit;

namespace ZipNow
{
    public static class Defender
    {
        public enum Say { Clean, Found, Off }
        /// <summary>시험용: 가짜 MpCmdRun 의 자리</summary>
        internal static string TestExe;
        public static string Exe
        {
            get
            {
                if (TestExe != null) return TestExe; var l = new List<string>(); try { string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform"); if (Directory.Exists(d)) l.AddRange(Directory.GetDirectories(d).OrderByDescending(x => { Version.TryParse(Path.GetFileName(x).Split('-')[0], out var v); return v ?? new Version(0, 0); })); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                l.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender")); return l.Select(x => Path.Combine(x, "MpCmdRun.exe")).FirstOrDefault(File.Exists);
            }
        }
        public static bool Here => Exe != null;
        /// <summary>파일 하나를 검사. names = 찾은 것의 이름. 꺼져 있거나 다른 백신을 쓰면 Off</summary>
        public static Say Scan(string file, out string names, CancellationToken ct)
        {
            names = ""; string exe = Exe; if (exe == null) return Say.Off; var sb = new StringBuilder(); var p = new Process { StartInfo = new ProcessStartInfo(exe, "-Scan -ScanType 3 -File " + Kit.Quote(Path.GetFullPath(file)) + " -DisableRemediation") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
            using (p)
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); }; p.Start(); p.BeginOutputReadLine(); while (!p.WaitForExit(200)) if (ct.IsCancellationRequested) { try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { } ct.ThrowIfCancellationRequested(); } p.WaitForExit();
                string o; lock (sb) o = sb.ToString(); if (p.ExitCode == 0) return Say.Clean; names = string.Join(", ", o.Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith("Threat ", StringComparison.OrdinalIgnoreCase) && x.Contains(":")).Select(x => x.Substring(x.IndexOf(':') + 1).Trim()).Where(x => x.Length > 0).Distinct().Take(5)); if (names.Length > 0) return Say.Found; Kit.Log("Defender: " + p.ExitCode + " " + o.Trim().Split('\n').Last()); return Say.Off;
            }
        }
    }
}
