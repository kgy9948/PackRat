// 탐색기 연결: 오른쪽 클릭 메뉴 · 보내기 · '연결 프로그램' (모두 현재 사용자 범위 → 관리자 권한 필요 없음)
// 그리고 여러 파일을 골라 메뉴를 누르면 탐색기가 파일마다 프로세스를 하나씩 띄우므로, 첫 프로세스가 나머지 경로를 모아서 한 번에 처리한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using NowKit;

namespace ZipNow
{
    public static class Shell
    {
        // 레지스트리 이름표(ZipNow.*)는 옛 이름 그대로: 사용자가 고른 기본 앱이 이 ProgID 를 가리키고, 등록된 메뉴도 이어받음. 보이는 글자만 새 이름
        /// <summary>시험 중 (NOWKIT_AUTOSTART_SIM): 레지스트리 · 보내기 · 휴지통을 건드리지 않음</summary>
        public static readonly bool Test = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM"));
        static string Cls => Hive ?? @"Software\Classes\"; internal static string Hive;   // Hive = 시험용 자리 (HKCU 아래)
        /// <summary>파일 · 폴더 열기 · 탐색기에서 보기 (시험 중에는 기록만: 다른 프로그램을 켜지 않게)</summary>
        public static void Show(string p) { if (Test) Kit.Log("[시험] 열기 " + p); else Kit.Open(p); }
        public static void Reveal(string p) { if (Test) Kit.Log("[시험] 위치 " + p); else Kit.Reveal(p); }
        static string Exe => Kit.ExePath;
        static readonly string[] Assoc = { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz", ".bz2", ".tbz2", ".xz", ".txz", ".zst", ".tzst", ".cab", ".iso" };

        public static bool MenuOn { get { using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"*\shell\ZipNow.Compress")) return k != null; } }
        public static bool SendToOn => File.Exists(SendToPath);
        public static bool OpenWithOn { get { using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"ZipNow.Archive")) return k != null; } }
        static string SendToPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), I18n.T("PackRat 으로 압축") + ".lnk");

        static void Verb(string key, string text, string args, string icon = null, bool multi = true)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Cls + key))
            {
                k.SetValue("MUIVerb", text);
                k.SetValue("Icon", "\"" + Exe + "\",0");
                if (multi) k.SetValue("MultiSelectModel", "Player");
                using (var c = k.CreateSubKey("command")) c.SetValue("", "\"" + Exe + "\" " + args + " \"%1\"");
            }
        }
        static void Del(string key) { try { Registry.CurrentUser.DeleteSubKeyTree(Cls + key, false); } catch { } }

        public static void SetMenu(bool on)
        {
            if (Test && Hive == null) return;
            foreach (var root in new[] { "*", "Directory" }) Del(root + @"\shell\ZipNow.Compress"); foreach (var k in new[] { @"*\shell\ZipNow.CompressAsk", @"Directory\shell\ZipNow.CompressAsk", @"Directory\shell\ZipNow.Test" }) Del(k);
            foreach (var e in Assoc) foreach (var v in new[] { "ZipNow.Smart", "ZipNow.Folder", "ZipNow.Open", "ZipNow" }) Del(@"SystemFileAssociations\" + e + @"\shell\" + v);
            if (on)
            {
                foreach (var root in new[] { "*", "Directory" }) Verb(root + @"\shell\ZipNow.Compress", I18n.T("PackRat 으로 압축 (.zip)"), "--compress");
                foreach (var root in new[] { "*", "Directory" }) Verb(root + @"\shell\ZipNow.CompressAsk", I18n.T("PackRat 으로 압축… (세기 고르기)"), "--compress-ask");
                Verb(@"Directory\shell\ZipNow.Test", I18n.T("PackRat 으로 검사 (안의 압축 파일)"), "--test");
                // 압축 파일 오른쪽 클릭 › ZipNow › 풀기 방식 (하위 메뉴). '후 삭제' 는 다 푼 뒤 압축 파일을 휴지통으로 (오류가 있으면 남김)
                foreach (var e in Assoc)
                {
                    string root = @"SystemFileAssociations\" + e + @"\shell\ZipNow";
                    using (var k = Registry.CurrentUser.CreateSubKey(Cls + root))
                    {
                        k.SetValue("MUIVerb", "PackRat");
                        k.SetValue("Icon", "\"" + Exe + "\",0");
                        k.SetValue("SubCommands", "");
                    }
                    var items = new[]
                    {
                        ("01here", I18n.T("압축 해제 (여기에)"), "--extract-here", false),
                        ("02hereDel", I18n.T("압축 해제 후 삭제 (여기에)"), "--extract-here-del", false),
                        ("03folder", I18n.T("파일 이름 폴더로 압축 해제"), "--extract-folder", true),
                        ("04folderDel", I18n.T("파일 이름 폴더로 압축 해제 후 삭제"), "--extract-folder-del", false),
                        ("05smart", I18n.T("알아서 압축 해제"), "--extract-smart", true),
                        ("06smartDel", I18n.T("알아서 압축 해제 후 삭제"), "--extract-smart-del", false),
                    };
                    foreach (var (id, text, args, sepBefore) in items)
                    {
                        Verb(root + @"\shell\" + id, text, args);
                        if (sepBefore) using (var k = Registry.CurrentUser.CreateSubKey(Cls + root + @"\shell\" + id)) k.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);   // 위에 구분선
                    }
                    // 형식 바꾸기 (하위 메뉴): 이 PC 에서 만들 수 있는 형식만
                    using (var k = Registry.CurrentUser.CreateSubKey(Cls + root + @"\shell\07convert"))
                    {
                        k.SetValue("MUIVerb", I18n.T("형식 바꾸기"));
                        k.SetValue("SubCommands", "");
                        k.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);
                    }
                    int n = 0;
                    foreach (var (fx, fname) in Tar.Formats())
                        Verb(root + @"\shell\07convert\shell\" + (++n).ToString("00") + fx.Replace(".", "_"), I18n.F("{0} 로", fname), "--convert-" + fx.TrimStart('.'));
                    Verb(root + @"\shell\08atest", I18n.T("PackRat 으로 검사"), "--test"); using (var k = Registry.CurrentUser.CreateSubKey(Cls + root + @"\shell\08atest")) k.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);
                    Verb(root + @"\shell\08open", I18n.T("PackRat 으로 열기"), "--open", multi: false);
                    using (var k = Registry.CurrentUser.CreateSubKey(Cls + root + @"\shell\08open")) k.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);
                }
            }
            Notify();
        }

        public static void SetSendTo(bool on)
        {
            if (Test) return;
            try { foreach (var f in Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "*.lnk")) if (string.Equals(ShellLink.Target(f), Exe, StringComparison.OrdinalIgnoreCase)) File.Delete(f); } catch { }
            if (on) ShellLink.Create(SendToPath, Exe, "--compress", "PackRat", Exe);
        }

        public static void SetOpenWith(bool on)
        {
            if (Test) return;
            Del("ZipNow.Archive");
            foreach (var n in new[] { "PackRat", "ZipNow" }) Del(@"Applications\" + n + ".exe");
            foreach (var e in Assoc) try { using (var k = Registry.CurrentUser.OpenSubKey(Cls + e + @"\OpenWithProgids", true)) k?.DeleteValue("ZipNow.Archive", false); } catch { }
            if (on)
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Cls + "ZipNow.Archive"))
                {
                    k.SetValue("", I18n.T("압축 파일"));
                    using (var i = k.CreateSubKey("DefaultIcon")) i.SetValue("", "\"" + Exe + "\",0");
                    using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + Exe + "\" --open \"%1\"");
                }
                foreach (var n in new[] { "PackRat", "ZipNow" })   // ZipNow.exe 를 기본 앱으로 골라 둔 형식도 계속 열리게
                using (var k = Registry.CurrentUser.CreateSubKey(Cls + @"Applications\" + n + ".exe"))
                {
                    k.SetValue("FriendlyAppName", "PackRat");
                    using (var c = k.CreateSubKey(@"shell\open\command")) c.SetValue("", "\"" + Exe + "\" --open \"%1\"");
                    using (var s = k.CreateSubKey("SupportedTypes")) foreach (var e in Assoc) s.SetValue(e, "");
                }
                foreach (var e in Assoc) using (var k = Registry.CurrentUser.CreateSubKey(Cls + e + @"\OpenWithProgids")) k.SetValue("ZipNow.Archive", new byte[0], RegistryValueKind.None);
            }
            Notify();
        }

        public static bool PrefMenu { get => Kit.GetBool("shell.menu", !Kit.Portable); set { Kit.Set("shell.menu", value); SetMenu(value); } }
        public static bool PrefSendTo { get => Kit.GetBool("shell.sendto", !Kit.Portable); set { Kit.Set("shell.sendto", value); SetSendTo(value); } }
        public static bool PrefOpenWith { get => Kit.GetBool("shell.openwith", !Kit.Portable); set { Kit.Set("shell.openwith", value); SetOpenWith(value); } }

        /// <summary>창을 열 때: 바라는 상태대로 등록 (제거 → 다시 설치한 경우 포함)</summary>
        public static void Sync()
        {
            try
            {
                I18n.Init(Kit.Get("lang", "auto"));
                if (PrefMenu && !MenuOn) SetMenu(true);
                if (PrefSendTo && !SendToOn) SetSendTo(true);
                if (PrefOpenWith && !OpenWithOn) SetOpenWith(true);
            }
            catch (Exception ex) { Kit.Log("탐색기 연결 실패: " + ex.Message); }
        }

        /// <summary>제거할 때 (설치 프로그램이 --unregister 로 부름)</summary>
        public static void RemoveAll() { SetMenu(false); SetSendTo(false); SetOpenWith(false); }

        /// <summary>설치 위치가 바뀌었으면(업데이트 · 재설치) 켜 둔 연결의 경로를 새로 씀</summary>
        public static void Refresh()
        {
            // 이 PackRat 이 켜 둔 연결만 고침: 포터블이나 다른 자리의 PackRat 을 켰다고, 설치한 PackRat 의 메뉴가 그쪽을 가리키게 되지 않게
            if (Test) return;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"*\shell\ZipNow.Compress\command"))
                    if (PrefMenu && k != null && !((k.GetValue("") as string) ?? "").Contains(Exe)) SetMenu(true);
                // 예전 판의 풀기 메뉴(하위 메뉴 없이 두 줄)면 새 하위 메뉴로
                using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"SystemFileAssociations\.zip\shell\ZipNow.Smart"))
                    if (PrefMenu && k != null) SetMenu(true);
                // 옛 이름이 적힌 메뉴 · 연결 프로그램 · 보내기는 새 이름으로
                using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"SystemFileAssociations\.zip\shell\ZipNow"))
                    if (PrefMenu && k != null && k.GetValue("MUIVerb") as string != "PackRat") SetMenu(true);
                // 1.13 에서 더해진 '검사' 가 없으면 새로 씀
                using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"SystemFileAssociations\.zip\shell\ZipNow")) using (var n = Registry.CurrentUser.OpenSubKey(Cls + @"SystemFileAssociations\.zip\shell\ZipNow\shell\08atest"))
                    if (PrefMenu && k != null && n == null) SetMenu(true);
                using (var k = Registry.CurrentUser.OpenSubKey(Cls + @"ZipNow.Archive\shell\open\command")) using (var a = Registry.CurrentUser.OpenSubKey(Cls + @"Applications\PackRat.exe"))
                    if (PrefOpenWith && k != null && (a == null || !((k.GetValue("") as string) ?? "").Contains(Exe))) SetOpenWith(true);
                if (PrefSendTo) foreach (var f in Directory.GetFiles(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "*ZipNow*.lnk"))
                {
                    var t = ShellLink.Target(f); if (!string.IsNullOrEmpty(t) && File.Exists(t) && !string.Equals(t, Exe, StringComparison.OrdinalIgnoreCase)) continue;
                    File.Delete(f); SetSendTo(true);
                }
            }
            catch { }
        }

        [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, int f, IntPtr a, IntPtr b);
        static void Notify() { if (Hive != null) return; try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { } }

        // ── 여러 프로세스의 경로 모으기 ──
        /// <summary>같은 명령으로 거의 동시에 뜬 다른 ZipNow 들의 경로를 모은다. null = 이 프로세스는 넘겨주고 끝낼 것</summary>
        public static List<string> Collect(string verb, IEnumerable<string> mine)
        {
            string id = verb.Trim('-') + "." + System.Diagnostics.Process.GetCurrentProcess().SessionId + (Test ? ".test" : "");
            using (var mx = new Mutex(false, @"Local\NAMU.LABS.ZipNow.collect." + id))
            {
                bool owner = false;
                try { owner = mx.WaitOne(0); } catch (AbandonedMutexException) { owner = true; }
                if (!owner)
                {
                    try
                    {
                        using (var c = new NamedPipeClientStream(".", "ZipNow.collect." + id, PipeDirection.InOut))
                        {
                            c.Connect(2500);
                            var b = Encoding.UTF8.GetBytes(string.Join("\n", mine));
                            var len = BitConverter.GetBytes(b.Length); c.Write(len, 0, 4); c.Write(b, 0, b.Length); c.Flush();
                            // 받았다는 답이 와야 끝냄: 받는 쪽이 막 그만두던 참이면 혼자 처리 (고른 파일이 말없이 빠지지 않게)
                            var ack = c.ReadAsync(new byte[1], 0, 1); if (ack.Wait(2500) && ack.Result == 1) return null;
                            return mine.ToList();
                        }
                    }
                    catch { return mine.ToList(); }   // 모으는 쪽이 이미 끝남 → 혼자 처리
                }
                var all = new List<string>(mine);
                try
                {
                    int idle = 0;
                    while (idle < 2)
                    {
                        using (var s = new NamedPipeServerStream("ZipNow.collect." + id, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
                        {
                            var ar = s.BeginWaitForConnection(null, null);
                            if (!ar.AsyncWaitHandle.WaitOne(idle == 0 ? 600 : 300)) { idle++; try { s.Dispose(); } catch { } continue; }
                            s.EndWaitForConnection(ar);
                            idle = 0;
                            var got = System.Threading.Tasks.Task.Run(() =>
                            {
                                byte[] Take(int n) { var b = new byte[n]; int at = 0, k; while (at < n && (k = s.Read(b, at, n - at)) > 0) at += k; return at == n ? b : null; }
                                var h = Take(4); int size = h == null ? 0 : BitConverter.ToInt32(h, 0); if (size <= 0 || size > 1 << 20) return null; var d = Take(size); if (d == null) return null; s.WriteByte(1); s.Flush(); return Encoding.UTF8.GetString(d);
                            });
                            if (got.Wait(2500) && got.Result != null) foreach (var l in got.Result.Split('\n')) if (l.Trim().Length > 0) all.Add(l.Trim());
                        }
                    }
                }
                catch (Exception ex) { Kit.Log("경로 모으기 실패: " + ex.Message); }
                finally { try { mx.ReleaseMutex(); } catch { } }
                return all.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }
        }
    }
}
