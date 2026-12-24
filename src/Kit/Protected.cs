// 관리자 권한 · 부팅 때 저절로 켜지는 것은 '일반 프로그램이 바꿔치기할 수 없는 파일' 만 실행한다 — 그 검사와 보호된 복사본.
//   · Check: 파일 · 폴더와 그 위 폴더 전부의 소유자 · 권한 · 연결(정션) · 드라이브를 봄
//   · Home : %ProgramFiles%\NAMU.LABS\<앱>  (NowStart.exe · 필요하면 앱 복사본 · autostart.json · tmp). 관리자만 쓸 수 있게 직접 권한을 정함
//   · SelfBytes: 지금 돌고 있는 바로 그 exe 의 내용 (켠 뒤에 파일이 바뀌었으면 실패) → 사용자가 관리자 확인을 해 준 그 프로그램만 복사됨
//   · Staging: 관리자 권한으로 돌 때 업데이트를 받는 곳 (사용자 임시 폴더는 다른 프로그램이 바꿔치기할 수 있어 쓰지 않음)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace NowKit
{
    public static class Protected
    {
        const string Sys = "S-1-5-18", Admins = "S-1-5-32-544", Installer = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", Users = "S-1-5-32-545";

        /// <summary>(시험용) 가짜 Program Files. 실제 관리자 권한에서는 무시</summary>
        internal static string SimBase = SimDir(Environment.GetEnvironmentVariable("NOWKIT_AUTOSTART_SIM"));
        internal static string SimDir(string f) => string.IsNullOrEmpty(f) ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(f)), Path.GetFileNameWithoutExtension(f) + "-pf");
        static bool Sim => SimBase != null && !Kit.IsAdmin;
        static string Base => Path.Combine(Sim ? SimBase : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NAMU.LABS");
        /// <summary>이 앱의 보호된 폴더</summary>
        public static string Home => HomeOf(Kit.Meta.Name);
        internal static string HomeOf(string name) => Path.Combine(Base, name);
        /// <summary>지금 이 프로세스가 옛 이름의 보호된 복사본이면 그 옛 이름 (옛 앱이 스스로 업데이트해 새 앱이 된 직후). 아니면 null</summary>
        internal static string OldCopy => Kit.Meta.OldNames.FirstOrDefault(n => Same(Kit.ExePath, Path.Combine(HomeOf(n), n + ".exe")) && File.Exists(Path.Combine(HomeOf(n), "autostart.json")));
        internal static string OldMeta(string name, string key) { try { return MiniJson.Str(MiniJson.Parse(File.ReadAllText(Path.Combine(HomeOf(name), "autostart.json"), Encoding.UTF8)), key); } catch { return null; } }
        public static string Launcher => Path.Combine(Home, "NowStart.exe");
        public static string CopyExe => Path.Combine(Home, Kit.Meta.Name + ".exe");
        static string MetaFile => Path.Combine(Home, "autostart.json");
        public static string Staging => Path.Combine(Base, ".update");

        static bool? _isCopy;
        /// <summary>지금 이 프로세스가 보호된 복사본인가</summary>
        public static bool IsCopy => _isCopy ?? (_isCopy = Same(Kit.ExePath, CopyExe) && File.Exists(MetaFile)).Value;
        static object Meta() { try { return MiniJson.Parse(File.ReadAllText(MetaFile, Encoding.UTF8)); } catch { return null; } }
        /// <summary>복사본이 쓸 데이터 폴더: 원래 앱의 것 (관리자만 쓸 수 있는 autostart.json 에 적혀 있음). 복사본이 아니면 null</summary>
        public static string CopyData { get { if (!IsCopy) return null; var d = MiniJson.Str(Meta(), "data"); return string.IsNullOrEmpty(d) || !Path.IsPathRooted(d) ? null : d; } }
        /// <summary>복사본의 원래 앱 (없어졌으면 null)</summary>
        public static string CopySource { get { var s = MiniJson.Str(Meta(), "source"); return !string.IsNullOrEmpty(s) && File.Exists(s) ? s : null; } }
        public static Version CopyVersion => File.Exists(CopyExe) ? VersionOf(CopyExe) : null;
        public static Version VersionOf(string exe) { try { var v = FileVersionInfo.GetVersionInfo(exe); return Updater.Parse(v.ProductVersion) ?? Updater.Parse(v.FileVersion); } catch { return null; } }

        internal static bool Same(string a, string b) { try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); } catch { return false; } }
        internal static bool Under(string file, string dir) { try { return Path.GetFullPath(file).StartsWith(Path.GetFullPath(dir).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); } catch { return false; } }

        // ═══════════ 검사 ═══════════
        // 파일 · 앱 폴더: 내용을 바꾸거나 새 파일(DLL)을 넣을 수 있는 권한 전부. 위 폴더: 이름을 바꾸거나 통째로 갈아 끼울 수 있는 권한 (새 폴더 만들기는 괜찮음: C:\ 가 원래 그렇다)
        const int Rename = (int)(FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | FileSystemRights.WriteAttributes) | 0x10000000 | 0x40000000;
        const int Write = Rename | (int)(FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes);

        static bool Trusted(string sid) => sid == Sys || sid == Admins || sid == Installer || _simHere && sid == AutoStart.UserSid;
        [ThreadStatic] static bool _simHere;   // 시험용 가짜 Program Files 안을 보는 중

        static string Bad(FileSystemSecurity s, int rights)
        {
            var o = s.GetOwner(typeof(SecurityIdentifier))?.Value;
            if (o == null || !Trusted(o)) return "owner";
            var dacl = s.GetAccessRules(true, true, typeof(SecurityIdentifier));
            if (!s.AreAccessRulesCanonical || new RawSecurityDescriptor(s.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl == null) return "acl";   // 권한 목록이 없으면 = 누구나
            foreach (FileSystemAccessRule r in dacl)
                if (r.AccessControlType == AccessControlType.Allow && (r.PropagationFlags & PropagationFlags.InheritOnly) == 0 && ((int)r.FileSystemRights & rights) != 0 && !Trusted(r.IdentityReference.Value)) return "write";
            return null;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern int QueryDosDevice(string name, StringBuilder target, int max);

        /// <summary>이 파일(또는 폴더와 그 안의 모든 것)을 일반 프로그램이 바꿀 수 없는가. 아니면 why 에 걸린 자리</summary>
        public static bool Check(string path, bool tree, out string why)
        {
            why = path; _simHere = Sim && Under(path, SimBase);
            try
            {
                path = Path.GetFullPath(path);
                if (path.Length < 4 || path[1] != ':' || path.StartsWith("\\\\")) return false;
                string root = path.Substring(0, 3); var di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed || di.DriveFormat != "NTFS" && di.DriveFormat != "ReFS") { why = root; return false; }
                var dev = new StringBuilder(512);
                if (QueryDosDevice(root.Substring(0, 2), dev, 512) == 0 || !dev.ToString().StartsWith(@"\Device\HarddiskVolume", StringComparison.OrdinalIgnoreCase)) { why = root; return false; }   // subst 로 만든 가짜 드라이브
                bool dir = Directory.Exists(path); if (!dir && !File.Exists(path)) return false;
                if (!One(path, dir, Write)) return false;
                string up = Path.GetDirectoryName(path); bool first = !dir;   // 파일이면 바로 위 폴더에 새 파일(DLL)을 넣을 수 있어도 안 됨
                for (; up != null; up = Path.GetDirectoryName(up), first = false)
                {
                    if (_simHere && !Under(up, SimBase)) break;
                    if (!One(up, true, first ? Write : Rename)) { why = up; return false; }
                }
                if (tree && dir)
                    foreach (var e in Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories))
                        if (!One(e, Directory.Exists(e), Write)) { why = e; return false; }
                why = null; return true;
            }
            catch (Exception ex) { why = path + " (" + ex.Message + ")"; return false; }
        }
        static bool One(string p, bool dir, int rights)
        {
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return false;
            const AccessControlSections S = AccessControlSections.Access | AccessControlSections.Owner;
            return Bad(dir ? (FileSystemSecurity)Directory.GetAccessControl(p, S) : File.GetAccessControl(p, S), rights) == null;
        }

        // ═══════════ 보호된 폴더 만들기 ═══════════
        static readonly string Me = Kit.IsAdmin ? Admins : WindowsIdentity.GetCurrent().User.Value;
        static T Lock<T>(T s, bool dir) where T : FileSystemSecurity
        {
            s.SetAccessRuleProtection(true, false);   // 위 폴더의 권한을 물려받지 않음
            foreach (FileSystemAccessRule r in s.GetAccessRules(true, true, typeof(SecurityIdentifier))) s.RemoveAccessRuleSpecific(r);
            var inh = dir ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit : InheritanceFlags.None;
            void A(string sid, FileSystemRights r) => s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), r, inh, PropagationFlags.None, AccessControlType.Allow));
            A(Sys, FileSystemRights.FullControl); A(Admins, FileSystemRights.FullControl); A(Users, FileSystemRights.ReadAndExecute);
            if (Sim) A(Me, FileSystemRights.FullControl);
            s.SetOwner(new SecurityIdentifier(Me));
            return s;
        }
        /// <summary>관리자만 쓸 수 있는 폴더. 이미 있으면 권한을 다시 정하고, 정션이면 실패</summary>
        internal static void MakeDir(string d)
        {
            if (!Directory.Exists(d)) Directory.CreateDirectory(d, Lock(new DirectorySecurity(), true));
            if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) throw new IOException(d);
            Directory.SetAccessControl(d, Lock(new DirectorySecurity(), true));
        }
        internal static void Put(string file, byte[] b)
        {
            string tmp = file + ".new"; if (File.Exists(tmp)) File.Delete(tmp);
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadData, FileShare.None, 1 << 16, FileOptions.WriteThrough, Lock(new FileSecurity(), false))) f.Write(b, 0, b.Length);
            // 돌고 있는 exe 는 덮어쓸 수 없지만 이름은 바꿀 수 있음
            if (File.Exists(file)) try { File.Delete(file); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { File.Move(file, file + "." + DateTime.UtcNow.Ticks + ".old"); }
            File.Move(tmp, file);
        }

        /// <summary>(관리자) 폴더 · 시작 프로그램을 준비하고, exe 를 주면 앱 복사본도. 우리가 넣지 않은 파일은 지움</summary>
        internal static void Prepare(byte[] exe, string source, string data)
        {
            MakeDir(Base); MakeDir(Home); MakeDir(Path.Combine(Home, "tmp"));
            string name = Kit.Meta.Name;
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "NowStart.exe", name + ".exe", name + ".exe.config", "autostart.json", "tmp" };
            foreach (var e in Directory.GetFileSystemEntries(Home))
                if (!keep.Contains(Path.GetFileName(e))) try { if (Directory.Exists(e)) Directory.Delete(e, (File.GetAttributes(e) & FileAttributes.ReparsePoint) == 0); else File.Delete(e); } catch { if (!e.EndsWith(".old")) throw; }
            if (Sha(Launcher) != NowStart.Sha256) Put(Launcher, NowStart.Bytes);
            if (exe == null) return;
            Put(CopyExe + ".config", new UTF8Encoding(false).GetBytes(Config));   // 옆에 있던 config 는 믿지 않음 (다른 DLL 을 불러오게 할 수 있음)
            Put(CopyExe, exe);
            Put(MetaFile, new UTF8Encoding(false).GetBytes(MiniJson.Write(MiniJson.O("v", 1.0, "source", source ?? "", "data", data ?? ""))));
        }
        /// <summary>(보호된 복사본이 스스로) 확인을 마친 새 버전으로 바꿈</summary>
        internal static void ReplaceCopy(byte[] exe)
        {
            if (!Check(Home, true, out var why)) throw new IOException(I18n.F("보호된 폴더의 권한이 바뀌어 있어 멈췄습니다: {0}", why));
            Put(CopyExe, exe);
        }
        /// <summary>(관리자) 앱 복사본만 지움 (모든 사용자용으로 다시 설치한 뒤)</summary>
        internal static void DropCopy() { foreach (var f in new[] { CopyExe, CopyExe + ".config", MetaFile }) Remove(f); }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string a, string b, int flags);
        static void Remove(string f) { if (!File.Exists(f)) return; try { File.Delete(f); } catch { MoveFileEx(f, null, 4); } }   // 쓰고 있으면 다음에 켤 때
        /// <summary>(관리자) 이 앱의 보호된 폴더를 통째로 지움</summary>
        internal static void Wipe() { foreach (var n in Kit.Meta.OldNames) Wipe(HomeOf(n)); Wipe(Home); }
        internal static void Wipe(string Home)
        {
            if (!Directory.Exists(Home) || (File.GetAttributes(Home) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var f in Directory.GetFiles(Home)) Remove(f);
            var t = Path.Combine(Home, "tmp"); try { if (Directory.Exists(t) && (File.GetAttributes(t) & FileAttributes.ReparsePoint) == 0) Directory.Delete(t, true); } catch { }
            foreach (var d in new[] { Home, Staging, Base }) try { if (d == Staging && Directory.Exists(d)) Directory.Delete(d, true); else Directory.Delete(d, false); } catch { if (d == Home) MoveFileEx(d, null, 4); }
        }

        /// <summary>업데이트를 받을 빈 폴더 (관리자 권한일 때)</summary>
        internal static string MakeStaging()
        {
            MakeDir(Base); MakeDir(Staging);
            if (!Check(Staging, false, out var why)) throw new IOException(why);
            foreach (var d in Directory.GetDirectories(Staging)) try { if (Directory.GetCreationTimeUtc(d) < DateTime.UtcNow.AddDays(-1)) Directory.Delete(d, true); } catch { }
            string n = Path.Combine(Staging, Guid.NewGuid().ToString("N").Substring(0, 12)); MakeDir(n); return n;
        }

        // ═══════════ 지금 돌고 있는 exe 의 내용 ═══════════
        public static string Sha(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        public static string Sha(string f) { try { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read)) return Sha(s); } catch { return null; } }
        internal static string Sha(Stream s) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant(); }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        /// <summary>디스크의 내 exe 를 읽되, 메모리에 올라와 있는 것과 한 글자라도 다르면 (켠 뒤 누가 바꿔 놓았으면) 예외. 콘솔용 사본(.com)이면 창 프로그램으로 되돌려 줌</summary>
        public static byte[] SelfBytes()
        {
            byte[] b;
            using (var f = new FileStream(Kit.ExePath, FileMode.Open, FileAccess.Read, FileShare.Read)) { b = new byte[f.Length]; int n = 0, r; while (n < b.Length && (r = f.Read(b, n, b.Length - n)) > 0) n += r; }
            if (!Matches(b, GetModuleHandle(null))) throw new IOException(I18n.T("프로그램 파일이 켠 뒤에 바뀌었습니다. 앱을 끝내고 다시 켜서 해 보세요."));
            int pe = BitConverter.ToInt32(b, 0x3C); b[pe + 24 + 68] = 2; b[pe + 24 + 69] = 0;
            return b;
        }
        internal static bool Matches(byte[] b, IntPtr mem) { try { return Compare(b, mem); } catch (ArgumentException) { return false; } catch (IndexOutOfRangeException) { return false; } }
        static bool Compare(byte[] b, IntPtr mem)
        {
            int pe = BitConverter.ToInt32(b, 0x3C), opt = pe + 24, sections = BitConverter.ToUInt16(b, pe + 6), table = opt + BitConverter.ToUInt16(b, pe + 20), hdr = BitConverter.ToInt32(b, opt + 60);
            int mg = BitConverter.ToUInt16(b, opt); if (mg != 0x10B && mg != 0x20B) return false;
            if (pe < 64 || pe > 1024 || table + 40 * sections > hdr || hdr > 0x1000) return false;
            var h = new byte[0x1000]; Marshal.Copy(mem, h, 0, h.Length);
            bool Eq(int file, int rva, int len)
            {
                var m = new byte[len]; Marshal.Copy(IntPtr.Add(mem, rva), m, 0, len);
                for (int i = 0; i < len; i++) if (m[i] != b[file + i]) return false;
                return true;
            }
            // 머리글: 64비트 Windows 는 .NET exe 의 32비트 머리글을 메모리에서 64비트 모양으로 고쳐 씀 → 자리를 맞춰 뜻 있는 칸을 하나씩 비교
            bool fp = BitConverter.ToUInt16(b, opt) == 0x20B, mp = BitConverter.ToUInt16(h, opt) == 0x20B; int mt = opt + BitConverter.ToUInt16(h, pe + 20), fd = opt + (fp ? 112 : 96), md = opt + (mp ? 112 : 96);
            bool Same_(int f, int m, int len) { for (int i = 0; i < len; i++) if (b[f + i] != h[m + i]) return false; return true; }
            if (!Same_(0, 0, pe + 4) || !Same_(pe + 6, pe + 6, 14) || !Same_(opt + 2, opt + 2, 22) || !Same_(opt + 32, opt + 32, 40) || !Same_(fd - 4, md - 4, 4 + 16 * 8) || !Same_(table, mt, 40 * sections)) return false;
            int end = hdr;
            for (int i = 0; i < sections; i++)
            {
                int s = table + 40 * i, vs = BitConverter.ToInt32(b, s + 8), va = BitConverter.ToInt32(b, s + 12), rs = BitConverter.ToInt32(b, s + 16), raw = BitConverter.ToInt32(b, s + 20);
                end = Math.Max(end, raw + rs);
                string n = Encoding.ASCII.GetString(b, s, 8).TrimEnd('\0');
                if (n == ".reloc") continue;   // 올린 뒤 버리는 부분 (실행되지 않음)
                if (!Eq(raw, va, Math.Min(vs, rs))) return false;
            }
            return b.Length == end;   // 뒤에 덧붙은 것이 없어야 함
        }

        /// <summary>복사본의 App.config (NowKit/App.config 와 같은 내용)</summary>
        internal const string Config = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <startup>\r\n    <supportedRuntime version=\"v4.0\" sku=\".NETFramework,Version=v4.8\" />\r\n  </startup>\r\n  <runtime>\r\n    <gcConcurrent enabled=\"false\" />\r\n    <AppContextSwitchOverrides value=\"Switch.System.IO.UseLegacyPathHandling=false;Switch.System.IO.BlockLongPaths=false\" />\r\n  </runtime>\r\n</configuration>\r\n";
    }
}
