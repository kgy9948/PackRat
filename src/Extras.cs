// 1.2.0 에 더한 것: 빼고 압축할 패턴 · 휴지통으로 보내기 · 실험실 (Labs)
// 1.3.0: 실험실 2차 — 조용히 작업 · 인터넷 표시 옮기기 · 시스템 튜닝(긴 경로 · 8.3 이름 끄기, 원래 값 백업 · 정확히 복원)
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using NowKit;

namespace ZipNow
{
    /// <summary>압축할 때 뺄 이름 패턴 (* ? 와일드카드, ; 로 구분). '/' 가 없으면 이름만, 있으면 상대 경로 끝부분과 비교</summary>
    public sealed class Excl
    {
        readonly List<Regex> _name = new List<Regex>(), _path = new List<Regex>();
        public readonly List<string> Raw = new List<string>();

        public static Excl Parse(IEnumerable<string> patterns)
        {
            var e = new Excl();
            foreach (var p0 in patterns ?? Enumerable.Empty<string>())
                foreach (var p1 in (p0 ?? "").Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string p = p1.Trim().Replace('\\', '/').Trim('/');
                    if (p.Length == 0) continue;
                    e.Raw.Add(p);
                    string rx = Regex.Escape(p).Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
                    if (p.Contains("/")) e._path.Add(new Regex("^(.*/)?" + rx + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                    else e._name.Add(new Regex("^" + rx + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
                }
            return e.Raw.Count > 0 ? e : null;
        }
        public static Excl Parse(string text) => Parse(new[] { text });

        /// <summary>rel: '/' 로 구분한 상대 경로 (폴더는 끝 '/' 있어도 됨)</summary>
        public bool Skip(string rel)
        {
            rel = rel.TrimEnd('/');
            int i = rel.LastIndexOf('/');
            string leaf = i < 0 ? rel : rel.Substring(i + 1);
            foreach (var r in _name) if (r.IsMatch(leaf)) return true;
            foreach (var r in _path) if (r.IsMatch(rel)) return true;
            return false;
        }
    }

#if !LINUX   // 리눅스 판: linux/Labs.cs
    public static class Bin
    {
        /// <summary>시험할 때 진짜 휴지통 대신 옮겨 둘 폴더 (null = 진짜)</summary>
        public static string TestDir = Shell.Test ? Path.Combine(Kit.DataDir, "test-bin") : null;
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumePathNameW(string p, System.Text.StringBuilder b, int n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumeNameForVolumeMountPointW(string mp, System.Text.StringBuilder n, int l);

        /// <summary>휴지통으로 보내면 정말 휴지통에 남는지. 바로 지워지는 자리(네트워크 · USB · 휴지통을 끈 드라이브 · 휴지통보다 큼)면 그 까닭, 괜찮으면 null</summary>
        public static string Cannot(string path)
        {
            if (TestDir != null) return null; string no = I18n.T("이 드라이브에는 휴지통이 없어 바로 지워집니다");
            try
            {
                path = Path.GetFullPath(path); if (path.StartsWith(@"\\")) return no; if (path.Length >= 255) return I18n.T("경로가 너무 길어 휴지통에 넣을 수 없습니다"); if (path.TrimEnd('\\').Length < 3) return I18n.T("드라이브 전체는 보낼 수 없습니다");
                var v = new System.Text.StringBuilder(1024); if (!GetVolumePathNameW(path, v, v.Capacity)) return no; if (new DriveInfo(v.ToString().Substring(0, 1)).DriveType != DriveType.Fixed) return no;
                foreach (var h in new[] { Registry.CurrentUser, Registry.LocalMachine }) using (var k = h.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer")) if (k?.GetValue("NoRecycleFiles") is int n && n != 0) return no;
                var g = new System.Text.StringBuilder(261); if (!GetVolumeNameForVolumeMountPointW(v.ToString(), g, 261)) return no; string s = g.ToString(); int a = s.IndexOf('{'), b = s.IndexOf('}');
                if (a > 0 && b > a) using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + s.Substring(a, b - a + 1)))
                {
                    if (k?.GetValue("NukeOnDelete") is int off && off != 0) return no;
                    if (k?.GetValue("MaxCapacity") is int mb && mb >= 0 && Bigger(path, (long)mb << 20)) return I18n.T("휴지통보다 커서 바로 지워집니다");
                }
                return null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is System.Security.SecurityException) { return ex.Message; }
        }
        static bool Bigger(string path, long max)
        {
            if (File.Exists(path)) return new FileInfo(path).Length > max; long n = 0; var st = new Stack<string>(); st.Push(path);
            while (st.Count > 0) foreach (var f in new DirectoryInfo(st.Pop()).GetFileSystemInfos()) if (f is FileInfo i) { if ((n += i.Length) > max) return true; } else if ((f.Attributes & FileAttributes.ReparsePoint) == 0) st.Push(f.FullName);
            return false;
        }

        /// <summary>파일 · 폴더를 휴지통으로 (되살릴 수 있음). 실패한 것의 오류 목록</summary>
        public static List<string> Recycle(IEnumerable<string> paths)
        {
            var errs = new List<string>();
            foreach (var p in paths)
            {
                try
                {
                    if (TestDir != null) { Directory.CreateDirectory(TestDir); string to = Path.Combine(TestDir, Path.GetFileName(p.TrimEnd('\\')) + "." + Guid.NewGuid().ToString("N").Substring(0, 6)); if (File.Exists(p)) File.Move(p, to); else Directory.Move(p, to); continue; }
                    if (File.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else if (Directory.Exists(p)) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (OperationCanceledException) { errs.Add(p + ": " + I18n.T("취소했습니다")); }
                catch (Exception ex) { errs.Add(p + ": " + ex.Message); Kit.Log("휴지통으로 못 보냄: " + p + " — " + ex.Message); }
            }
            return errs;
        }
    }

    /// <summary>실험실: 기본 꺼짐. 꺼져 있으면 앱 동작에 영향이 없다</summary>
    public static class Labs
    {
        public const string Warning = "실험 기능은 불안정하거나 예고 없이 바뀌거나 빠질 수 있습니다. 문제가 생기면 끄세요.";
        public sealed class Lab { public string Id, Name, Desc; public bool Risky, System; }
        public static readonly Lab[] All =
        {
            new Lab { Id = "watch", Name = "받은 압축 파일 자동으로 풀기", Risky = true,
                Desc = "PackRat 창이 열려 있는 동안 고른 폴더(기본: 다운로드)에 새로 생긴 압축 파일을 풀기 설정대로 바로 풉니다." },
            new Lab { Id = "sniff", Name = "내용을 보고 저장만 하기",
                Desc = "ZIP 을 만들 때 파일 앞부분을 시험 삼아 압축해 보고, 거의 줄지 않는 파일(확장자로는 모르는 동영상 · 암호화된 파일 등)은 저장만 해서 더 빠르게 만듭니다." },
            new Lab { Id = "nested", Name = "안에 든 압축 파일도 풀기",
                Desc = "압축 파일을 모두 푼 뒤, 거기서 나온 압축 파일(최대 20개)도 각각 새 폴더에 한 번 더 풉니다." },
            new Lab { Id = "paste", Name = "Ctrl+V 로 바로 압축",
                Desc = "탐색기에서 복사한 파일 · 폴더를 PackRat 창에서 Ctrl+V 하면 압축 설정대로 바로 압축합니다 (압축 파일만 복사했으면 풉니다)." },
            new Lab { Id = "quiet", Name = "뒤에서 조용히 작업",
                Desc = "압축 · 풀기 · 변환하는 동안 PackRat 을 Windows 의 '백그라운드 모드'(CPU · 디스크 · 메모리 우선순위 낮춤)로 돌려, 큰 작업 중에도 다른 프로그램이 버벅이지 않게 합니다. 작업은 조금 느려질 수 있습니다." },
            new Lab { Id = "alike", Name = "비슷한 파일끼리 모아 압축",
                Desc = "tar.gz · tar.zst 를 만들 때 같은 종류의 파일을 붙여 놓아 더 작게 만듭니다. 글 · 코드가 많은 폴더에서 5~9% 줄었고, 7z · tar.xz 는 거의 그대로입니다. 사진 · 동영상과 ZIP 에는 효과가 없습니다." },
            new Lab { Id = "longpaths", Name = "긴 경로 켜기 (시스템 설정)", System = true,
                Desc = "Windows 의 긴 경로(260자 넘는 경로) 지원을 켜서, 폴더가 깊은 압축 파일도 오류 없이 풀고 만듭니다. 관리자 권한 · 레지스트리 값 1개를 바꾸고, 끄면 원래 값으로 정확히 되돌립니다." },
            new Lab { Id = "no8dot3", Name = "8.3 짧은 이름 만들기 끄기 (시스템 설정)", System = true,
                Desc = "NTFS 가 새 파일마다 PROGRA~1 같은 짧은 이름을 같이 만드는 것을 꺼서, 수만 개짜리 압축 파일을 더 빨리 풉니다. 관리자 권한 · 레지스트리 값 1개를 바꾸고, 끄면 원래 값으로 정확히 되돌립니다." },
        };
        /// <summary>alike: 폴더 먼저, 파일은 종류(확장자) → 이름 → 차례로. 비슷한 것끼리 붙어 있으면 7z · tar.* 가 더 작아짐. 풀면 똑같음</summary>
        internal static List<TI> Alike<TI>(List<TI> items, Func<TI, bool> dir, Func<TI, string> name)
        {
            string Leaf(string n) { n = n.TrimEnd('/'); return n.Substring(n.LastIndexOf('/') + 1); }
            return items.Where(dir).Concat(items.Where(i => !dir(i)).OrderBy(i => Path.GetExtension(name(i)).ToLowerInvariant(), StringComparer.Ordinal).ThenBy(i => Leaf(name(i)), StringComparer.OrdinalIgnoreCase).ThenBy(name, StringComparer.Ordinal)).ToList();
        }
        public static bool On(string id) => SysTune.Find(id) is SysTune.Tune t ? SysTune.IsOn(t) : Kit.GetBool("lab." + id, false);
        public static void Set(string id, bool on) => Kit.Set("lab." + id, on ? (object)true : null);

        // ── quiet: 작업하는 동안만 프로세스 백그라운드 모드 (겹쳐 불려도 한 번만 켜고 끔) ──
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetPriorityClass(IntPtr h, uint cls);
        const uint BG_BEGIN = 0x00100000, BG_END = 0x00200000;
        static int _quiet;
        sealed class QuietScope : IDisposable
        {
            bool _on;
            public QuietScope() { if (System.Threading.Interlocked.Increment(ref _quiet) == 1) _on = SetPriorityClass(GetCurrentProcess(), BG_BEGIN); else _on = true; }
            public void Dispose() { if (!_on) { System.Threading.Interlocked.Decrement(ref _quiet); return; } _on = false; if (System.Threading.Interlocked.Decrement(ref _quiet) == 0) SetPriorityClass(GetCurrentProcess(), BG_END); }
        }
        sealed class NoScope : IDisposable { public void Dispose() { } }
        /// <summary>using (Labs.Quiet()) { 작업 } — 꺼져 있으면 아무것도 안 함</summary>
        public static IDisposable Quiet() => On("quiet") ? (IDisposable)new QuietScope() : new NoScope();

        // ── motw: Zone.Identifier (인터넷 영역 표시) 읽기 · 쓰기 ──
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, OPEN_EXISTING = 3, CREATE_ALWAYS = 2;

        /// <summary>인터넷에서 받은 압축 파일의 표시를 푼 파일에도 (기본 켬)</summary>
        public static bool PassZone { get => Kit.GetBool("zone.pass", true); set => Kit.Set("zone.pass", value ? null : (object)false); }

        /// <summary>파일의 Zone.Identifier 내용 (없으면 null)</summary>
        public static string ReadZone(string path)
        {
            using (var h = CreateFileW(Disk.L(path) + ":Zone.Identifier", GENERIC_READ, 7, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                using (var fs = new FileStream(h, FileAccess.Read))
                using (var r = new StreamReader(fs)) return r.ReadToEnd();
            }
        }
        public static bool WriteZone(string path, string content)
        {
            using (var h = CreateFileW(Disk.L(path) + ":Zone.Identifier", GENERIC_WRITE, 0, IntPtr.Zero, CREATE_ALWAYS, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                using (var fs = new FileStream(h, FileAccess.Write))
                using (var w = new StreamWriter(fs, new System.Text.UTF8Encoding(false))) w.Write(content);
                return true;
            }
        }
        /// <summary>인터넷(3) · 제한(4) 영역에서 온 압축 파일이면 푼 파일에 붙일 표시 (받은 주소는 옮기지 않음)</summary>
        public static string InternetZone(string archive)
        {
            try
            {
                var z = ReadZone(archive);
                var m = z == null ? null : Regex.Match(z, @"ZoneId\s*=\s*(\d+)");
                return m != null && m.Success && int.Parse(m.Groups[1].Value) >= 3 ? "[ZoneTransfer]\r\nZoneId=" + m.Groups[1].Value + "\r\n" : null;
            }
            catch { return null; }
        }
        /// <summary>풀린 파일들에 표시 붙이기. 붙인 개수</summary>
        public static int CopyZone(string archive, IEnumerable<string> files)
        {
            var z = InternetZone(archive);
            if (z == null) return 0;
            int n = 0;
            foreach (var f in files)
                try { if (File.Exists(Disk.L(f))) { var t = File.GetLastWriteTimeUtc(Disk.L(f)); if (WriteZone(f, z)) { n++; File.SetLastWriteTimeUtc(Disk.L(f), t); } } } catch { }
            if (n > 0) Kit.Log("인터넷 표시를 붙임: " + n + "개 (" + Path.GetFileName(archive) + ")");
            return n;
        }

        public static string WatchDir
        {
            get { var d = Kit.Get("lab.watch.dir", ""); return d.Length > 0 ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
            set => Kit.Set("lab.watch.dir", value);
        }

        /// <summary>sniff: 앞 128 KB 를 빠르게 압축해 봐서 98% 넘게 남으면 '이미 압축된 내용'</summary>
        public static bool LooksPacked(string path)
        {
            try
            {
                var buf = new byte[128 << 10];
                int n = 0, r;
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
                    while (n < buf.Length && (r = f.Read(buf, n, buf.Length - n)) > 0) n += r;
                if (n < 4096) return false;
                using (var ms = new MemoryStream(n))
                {
                    using (var z = new DeflateStream(ms, CompressionLevel.Fastest, true)) z.Write(buf, 0, n);
                    return ms.Length >= n * 0.98;
                }
            }
            catch { return false; }
        }

        /// <summary>이름만 보고 압축 파일인지 (nested · watch 용)</summary>
        public static bool ArchiveName(string name) =>
            new[] { ".zip" }.Concat(Tar.OpenExts).Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && !name.EndsWith(".part", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 실험실의 시스템 튜닝 (HKLM 레지스트리 DWORD 값 1개씩).
    /// 켜기 전에 원래 값(또는 '없음')을 HKLM\SOFTWARE\NAMU.LABS\ZipNow\LabBackup 에 저장하고, 끄면 그대로 되돌린다.
    /// 바꾸는 함수는 (root, 대상 키, 백업 키) 를 받아 시험 때는 HKCU\Software\NowTest 로 돌릴 수 있다.
    /// </summary>
    public static class SysTune
    {
        public const string FsKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";
        public const string BackupKey = @"SOFTWARE\NAMU.LABS\ZipNow\LabBackup";
        public const string Absent = "absent";
        public sealed class Tune { public string Id, Key, Value; public int On; }
        public static readonly Tune[] All =
        {
            new Tune { Id = "longpaths", Key = FsKey, Value = "LongPathsEnabled", On = 1 },
            new Tune { Id = "no8dot3", Key = FsKey, Value = "NtfsDisable8dot3NameCreation", On = 1 },
        };
        public static Tune Find(string id) => All.FirstOrDefault(t => t.Id == id);
        public static string FullName(Tune t) => @"HKLM\" + t.Key + " › " + t.Value;

        static RegistryKey Hklm() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        public static bool IsOn(Tune t) { try { using (var r = Hklm()) return IsOn(r, BackupKey, t.Value); } catch { return false; } }
        public static string Current(Tune t) { try { using (var r = Hklm()) return Read(r, t.Key, t.Value); } catch { return "?"; } }
        public static bool AnyOn => All.Any(IsOn);

        // ── 시험할 수 있는 핵심 ──
        public static bool IsOn(RegistryKey root, string backupKey, string value)
        {
            using (var b = root.OpenSubKey(backupKey)) return b?.GetValue(value) != null;
        }
        /// <summary>지금 값: "absent" 또는 "dword:N" 등</summary>
        public static string Read(RegistryKey root, string key, string value)
        {
            using (var k = root.OpenSubKey(key))
            {
                object v = k?.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return Absent;
                var kind = k.GetValueKind(value);
                switch (kind)
                {
                    case RegistryValueKind.DWord: return "dword:" + unchecked((uint)(int)v);
                    case RegistryValueKind.QWord: return "qword:" + unchecked((ulong)(long)v);
                    case RegistryValueKind.String: return "string:" + v;
                    case RegistryValueKind.ExpandString: return "expand:" + v;
                    default: throw new InvalidOperationException(value + ": " + kind);
                }
            }
        }
        static void Write(RegistryKey root, string key, string value, string saved)
        {
            using (var k = root.CreateSubKey(key))
            {
                if (saved == Absent) { k.DeleteValue(value, false); return; }
                int i = saved.IndexOf(':');
                string kind = saved.Substring(0, i), v = saved.Substring(i + 1);
                switch (kind)
                {
                    case "dword": k.SetValue(value, unchecked((int)uint.Parse(v)), RegistryValueKind.DWord); break;
                    case "qword": k.SetValue(value, unchecked((long)ulong.Parse(v)), RegistryValueKind.QWord); break;
                    case "string": k.SetValue(value, v, RegistryValueKind.String); break;
                    case "expand": k.SetValue(value, v, RegistryValueKind.ExpandString); break;
                    default: throw new InvalidOperationException(saved);
                }
            }
        }
        /// <summary>켜기: 백업이 없을 때만 원래 값을 저장(이미 있으면 그게 진짜 원래 값) → 새 값</summary>
        public static void Apply(RegistryKey root, string key, string backupKey, string value, int on)
        {
            string orig = Read(root, key, value);
            using (var b = root.CreateSubKey(backupKey))
                if (b.GetValue(value) == null) b.SetValue(value, orig, RegistryValueKind.String);
            using (var k = root.CreateSubKey(key)) k.SetValue(value, on, RegistryValueKind.DWord);
        }
        /// <summary>끄기: 저장한 원래 값으로 (없던 값이면 지움) → 백업 지움 (빈 백업 키도 지움)</summary>
        public static void Restore(RegistryKey root, string key, string backupKey, string value)
        {
            string saved;
            using (var b = root.OpenSubKey(backupKey)) saved = b?.GetValue(value) as string;
            if (saved == null) return;
            Write(root, key, value, saved);
            using (var b = root.OpenSubKey(backupKey, true))
            {
                b?.DeleteValue(value, false);
                if (b != null && b.ValueCount == 0 && b.SubKeyCount == 0) { b.Close(); root.DeleteSubKey(backupKey, false); }
            }
        }

        // ── 실제 (관리자 권한 프로세스에서) ──
        public static void On(Tune t) { using (var r = Hklm()) Apply(r, t.Key, BackupKey, t.Value, t.On); Kit.Log("실험실 시스템 튜닝 켬: " + FullName(t) + " = " + t.On); }
        public static void Off(Tune t) { using (var r = Hklm()) Restore(r, t.Key, BackupKey, t.Value); Kit.Log("실험실 시스템 튜닝 되돌림: " + FullName(t) + " = " + Current(t)); }
        public static List<string> RestoreAll()
        {
            var errs = new List<string>();
            foreach (var t in All) if (IsOn(t)) try { Off(t); } catch (Exception ex) { errs.Add(FullName(t) + ": " + ex.Message); }
            return errs;
        }

        /// <summary>CLI: --lab-sys on|off ID · --lab-sys restore-all (관리자 권한 필요). 0 = 성공</summary>
        public static int Cli(string[] a)
        {
            try
            {
                if (!Kit.IsAdmin) { Kit.Log("--lab-sys: 관리자 권한이 아님"); return 2; }
                if (a.Length >= 2 && a[1] == "restore-all") return RestoreAll().Count == 0 ? 0 : 1;
                var t = a.Length >= 3 ? Find(a[2]) : null;
                if (t == null) return 3;
                if (a[1] == "on") On(t); else if (a[1] == "off") Off(t); else return 3;
                return 0;
            }
            catch (Exception ex) { Kit.Log("--lab-sys 실패: " + ex.Message); return 1; }
        }

        /// <summary>UI: 관리자면 바로, 아니면 UAC 로 같은 exe 를 --lab-sys 로 실행하고 기다림. 성공 = true</summary>
        public static bool Run(string args)
        {
            if (Kit.IsAdmin) return Cli(("--lab-sys " + args).Split(' ')) == 0;
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Kit.ExePath, "--lab-sys " + args) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Kit.ExeDir });
                if (p == null) return false;
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC 취소
        }
    }
#endif
}
