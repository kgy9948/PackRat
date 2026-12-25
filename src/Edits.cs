// 압축 파일 안에서 연 파일: 임시 폴더에 풀어 열고, 고치면 압축 파일에 다시 넣을지 물음. 고친 것은 물어보기 전에 지우거나 덮어쓰지 않음
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using NowKit;

namespace ZipNow
{
    public static class Edits
    {
        const string Tag = "~packrat-from.txt";
        static string Root => Kit.Portable ? Path.Combine(Kit.DataDir, "open") : Path.Combine(Path.GetTempPath(), "PackRat", "open");
        sealed class Copy { public string Dir, Zip, Entry, File; public long Size, Time; public int Pid; public bool Can; }
        static bool _asking; static readonly HashSet<string> _later = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>새 임시 폴더 (열 때마다 새로: 전에 열어 고치던 것을 덮어쓰지 않게)</summary>
        public static string NewDir() { string d = Path.Combine(Root, Guid.NewGuid().ToString("N").Substring(0, 10)); Directory.CreateDirectory(d); return d; }
        /// <summary>연 파일을 기억. can = 고친 것을 다시 넣을 수 있는 ZIP. 넣을 수 없으면 읽기 전용으로 열어, 고친 것이 모르게 사라지지 않게</summary>
        public static void Track(string dir, string zip, string entry, string file, bool can, long size = -1, DateTime time = default)
        {
            var f = new FileInfo(file); if (size < 0) size = f.Length; if (time == default) time = f.LastWriteTimeUtc; if (!can) f.IsReadOnly = true;
            File.WriteAllLines(Path.Combine(dir, Tag), new[] { zip, entry, file, size.ToString(), time.ToUniversalTime().Ticks.ToString(), Process.GetCurrentProcess().Id.ToString(), can ? "1" : "0" }, new UTF8Encoding(false));
        }
        static List<Copy> All()
        {
            var r = new List<Copy>(); if (!Directory.Exists(Root)) return r;
            foreach (var d in Directory.GetDirectories(Root))
                try { var l = File.ReadAllLines(Path.Combine(d, Tag)); r.Add(new Copy { Dir = d, Zip = l[0], Entry = l[1], File = l[2], Size = long.Parse(l[3]), Time = long.Parse(l[4]), Pid = int.Parse(l[5]), Can = l[6] == "1" }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is IndexOutOfRangeException) { }
            return r;
        }
        static bool Changed(Copy c) { var f = new FileInfo(c.File); return f.Exists && (f.Length != c.Size || Math.Abs(f.LastWriteTimeUtc.Ticks - c.Time) > TimeSpan.TicksPerSecond * 2); }
        static bool Busy(string f) { try { using (new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.None)) return false; } catch (FileNotFoundException) { return false; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return true; } }
        static bool Alive(int pid) { if (pid == Process.GetCurrentProcess().Id) return false; try { using (var p = Process.GetProcessById(pid)) return p.ProcessName.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase); } catch (ArgumentException) { return false; } }

        /// <summary>고친 파일이 있으면 다시 넣을지 물음 (창으로 돌아왔을 때 · 닫을 때 · 다음에 켰을 때). closing 이면 다 정리. 반환: 닫아도 되는지. saved = 바뀐 ZIP</summary>
        public static bool Ask(IWin32Window owner, bool closing, Action<string> saved)
        {
            if (_asking) return !closing; _asking = true;
            try
            {
                foreach (var c in All())
                {
                    if (Alive(c.Pid)) continue; string name = Path.GetFileName(c.File), zip = Path.GetFileName(c.Zip);
                    if (!Changed(c)) { if (closing && !Busy(c.File)) Disk.Wipe(c.Dir); continue; }
                    if (!closing && (_later.Contains(c.Dir) || Busy(c.File))) continue;   // 아직 저장하는 중이면 다음에
                    bool gone = !File.Exists(c.Zip), can = c.Can && !gone;
                    int k = can ? Dialogs.Choose(owner, I18n.F("'{0}' 을(를) 고쳤습니다. {1} 안의 파일도 고친 것으로 바꿀까요?", name, zip), "바꾸기", "따로 저장…", closing ? "버리기" : "나중에")
                                : Dialogs.Choose(owner, I18n.F("{1} 에서 연 '{0}' 을(를) 고쳤지만, 그 압축 파일에는 다시 넣을 수 없습니다. 따로 저장할까요?", name, zip), "따로 저장…", closing ? "버리기" : "나중에") is int q && q >= 0 ? q + 1 : -1;
                    if (k == 0)
                    {
                        int i = c.Entry.LastIndexOf('/'); var r = Ops.UpdateUi(owner, c.Zip, new[] { c.File }, i < 0 ? null : c.Entry.Substring(0, i), null, c.Entry);
                        if (r == null || r.Errors.Count > 0) { if (closing) return false; _later.Add(c.Dir); continue; }
                        Forget(c); saved?.Invoke(c.Zip); if (closing) Disk.Wipe(c.Dir); continue;
                    }
                    if (k == 1)
                    {
                        using (var d = new SaveFileDialog { FileName = name, InitialDirectory = Directory.Exists(Path.GetDirectoryName(c.Zip)) ? Path.GetDirectoryName(c.Zip) : null, OverwritePrompt = true })
                            if (d.ShowDialog(owner) == DialogResult.OK) try { File.Copy(c.File, d.FileName, true); new FileInfo(d.FileName).IsReadOnly = false; Forget(c); if (closing) Disk.Wipe(c.Dir); continue; } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialogs.Error(owner, ex.Message); }
                        if (closing) return false; _later.Add(c.Dir); continue;
                    }
                    if (closing && k == 2) { Disk.Wipe(c.Dir); continue; }
                    if (closing) return false; _later.Add(c.Dir);
                }
                return true;
            }
            finally { _asking = false; }
        }
        static void Forget(Copy c) { try { Track(c.Dir, c.Zip, c.Entry, c.File, c.Can); } catch (IOException) { } _later.Remove(c.Dir); }
    }
}
