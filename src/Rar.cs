// RAR 만들기: RAR 은 압축 방식이 공개되지 않아(만드는 쪽은 WinRAR 라이선스) 직접 만들 수 없다.
// WinRAR 가 깔려 있으면 그 Rar.exe 를 불러 만든다 (풀기는 Windows 의 libarchive 로 원래부터 됨).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace ZipNow
{
    public static class Rar
    {
        static string _exe; static bool _looked;
        /// <summary>WinRAR 의 Rar.exe (없으면 null)</summary>
        public static string Exe
        {
            get
            {
                if (_looked) return _exe;
                _looked = true;
                var dirs = new List<string>
                {
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinRAR"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinRAR"),
                };
                try
                {
                    foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
                        using (var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\WinRAR.exe"))
                            if (k?.GetValue("") is string p) dirs.Insert(0, Path.GetDirectoryName(p.Trim('"')));
                }
                catch { }
                _exe = dirs.Where(d => !string.IsNullOrEmpty(d)).Select(d => Path.Combine(d, "Rar.exe")).FirstOrDefault(File.Exists);
                return _exe;
            }
        }
        public static bool Available => Exe != null;

        /// <summary>inputs 를 output(.rar) 로. level 0 = 저장만 ~ 9 = 최대 (RAR 은 0~5)</summary>
        public static OpResult Create(string output, IList<string> inputs, int level, string password, CancellationToken ct)
        {
            if (!Available) throw new NotSupportedException("RAR 로 만들려면 WinRAR 가 필요합니다 (RAR 은 압축 방식이 공개되지 않은 형식).");
            var sw = Stopwatch.StartNew();
            int m = Math.Max(0, Math.Min(5, (level + 1) / 2));
            var args = new List<string> { "a", "-ep1", "-r", "-y", "-idq", "-m" + m };
            if (!string.IsNullOrEmpty(password)) args.Add("-hp" + password);
            args.Add(Q(output));
            args.AddRange(inputs.Select(Q));
            var psi = new ProcessStartInfo(Exe, string.Join(" ", args)) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi))
            {
                using (ct.Register(() => { try { p.Kill(); } catch { } }))
                {
                    string err = p.StandardError.ReadToEnd(); p.StandardOutput.ReadToEnd(); p.WaitForExit();
                    ct.ThrowIfCancellationRequested();
                    if (p.ExitCode != 0) throw new IOException("Rar.exe: " + (err.Trim().Length > 0 ? err.Trim() : "exit " + p.ExitCode));
                }
            }
            return new OpResult { Output = output, Time = sw.Elapsed };
        }
        static string Q(string s) => "\"" + s.TrimEnd('\\') + "\"";
    }
}
