// 휴지통 (freedesktop 규격)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NowKit
{
    /// <summary>휴지통 (freedesktop Trash 1.0): 같은 디스크면 내 휴지통, 다른 디스크면 그 디스크 맨 위의 .Trash/번호 또는 .Trash-번호. 파일 관리자에서 되살릴 수 있음</summary>
    public static class Bin
    {
        static string Me => (Nix.Stat("/proc/self", true)?.Uid ?? 0).ToString();
        /// <summary>이 파일을 보낼 휴지통 폴더와, 되살릴 자리의 기준 폴더. 없으면 null</summary>
        static (string trash, string top)? Place(string p, bool make)
        {
            string dir = Path.GetDirectoryName(p); if (dir == null || Nix.Stat(dir, true) is not { } st) return null; long dev = st.Dev; string h = Kit.DataHome; while (!Directory.Exists(h)) h = Path.GetDirectoryName(h);
            if (Nix.Stat(h, true)?.Dev == dev) return (Path.Combine(Kit.DataHome, "Trash"), null);
            string top = dir; while (Path.GetDirectoryName(top) is { } up && Nix.Stat(up, true)?.Dev == dev) top = up;
            string shared = Path.Combine(top, ".Trash"), own = Path.Combine(top, ".Trash-" + Me); if (Nix.Stat(shared) is { IsDir: true } s && (s.Mode & 0x200) != 0) return (Path.Combine(shared, Me), top);
            if (Nix.Stat(own) is { } o) return o.IsDir && o.Uid.ToString() == Me ? (own, top) : null; return !make && !Nix.CanWrite(top) ? null : (own, top);
        }
        /// <summary>휴지통으로 보낼 수 없는 까닭 (보낼 수 있으면 null). 지우기 전에 꼭 물어봄</summary>
        public static string Cannot(string p)
        {
            p = Nix.NoSlash(Path.GetFullPath(p)); if (Nix.Stat(p) == null) return I18n.T("찾을 수 없음"); if (Nix.Stat(p)?.Dev != Nix.Stat(Path.GetDirectoryName(p) ?? "/", true)?.Dev) return I18n.T("디스크가 연결된 폴더라 휴지통으로 보낼 수 없습니다");
            return !Nix.CanWrite(Path.GetDirectoryName(p)) ? I18n.T("권한이 없습니다") : Place(p, false) == null ? I18n.T("이 디스크에는 휴지통을 만들 수 없습니다") : null;
        }
        /// <summary>휴지통으로. 실패한 것의 오류 목록 (실패하면 그 자리에 그대로 있음). sent = 보낸 것마다 (원래 자리, 휴지통 안의 자리)</summary>
        public static List<string> Recycle(IEnumerable<string> paths, List<(string from, string to)> sent = null)
        {
            var errs = new List<string>(); foreach (var x in paths) { string p = Nix.NoSlash(Path.GetFullPath(x)); try { if (Cannot(p) is { } why) throw new IOException(why); string to = Send(p); sent?.Add((p, to)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errs.Add(p + ": " + I18n.T(Nix.Say(ex))); Kit.Log("휴지통으로 못 보냄: " + ex.Message); } } return errs;
        }
        static string Send(string p)
        {
            var (t, top) = Place(p, true) ?? throw new IOException("이 디스크에는 휴지통을 만들 수 없습니다"); string files = Path.Combine(t, "files"), info = Path.Combine(t, "info"); foreach (var d in new[] { t, files, info }) { Kit.Private(d); if (Nix.Stat(d) is not { IsDir: true } s || s.Uid.ToString() != Me) throw new IOException(I18n.F("휴지통 폴더를 쓸 수 없습니다: {0}", d)); }
            string n = Path.GetFileName(p), name = n, from = top == null ? p : p.Substring(top == "/" ? 1 : Nix.NoSlash(top).Length + 1), text = "[Trash Info]\nPath=" + string.Join("/", from.Split('/').Select(Uri.EscapeDataString)) + "\nDeletionDate=" + DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss") + "\n"; bool dir = Nix.Stat(p) is { IsDir: true };
            for (int i = 2; ; i++)
            {
                string rec = Path.Combine(info, name + ".trashinfo"), to = Path.Combine(files, name); bool taken = Nix.Stat(to) != null; if (!taken) try { using var f = new FileStream(rec, FileMode.CreateNew); f.Write(Encoding.UTF8.GetBytes(text)); f.Flush(true); } catch (IOException) when (File.Exists(rec)) { taken = true; }
                if (taken) { name = dir ? n + "." + i : Path.GetFileNameWithoutExtension(n) + "." + i + Path.GetExtension(n); continue; }
                try { Nix.Rename(p, to); } catch { File.Delete(rec); throw; } return to;
            }
        }

        /// <summary>휴지통 안의 것 하나: At = 휴지통 안의 자리, From = 원래 자리</summary>
        public sealed class Entry { public string At, From; public DateTime When; }
        static string Record(string at) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(at)), "info", Path.GetFileName(at) + ".trashinfo");
        /// <summary>내 휴지통과, 연결된 디스크들(tops)의 내 휴지통에 든 것</summary>
        public static List<Entry> List(IEnumerable<string> tops = null)
        {
            var r = new List<Entry>(); void Read(string t, string top)
            {
                string files = Path.Combine(t, "files"); if (Nix.Stat(t) is not { IsDir: true } s || s.Uid.ToString() != Me || !Directory.Exists(files)) return; string[] all; try { all = Directory.GetFileSystemEntries(files); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
                foreach (var f in all) { var e = new Entry { At = f, When = Nix.Stat(f)?.Time ?? default }; try { foreach (var l in File.ReadLines(Record(f))) if (l.StartsWith("Path=")) { string p = Uri.UnescapeDataString(l.Substring(5)); e.From = p.StartsWith("/") ? p : top == null ? null : Path.Combine(top, p); } else if (l.StartsWith("DeletionDate=") && DateTime.TryParse(l.Substring(13), out var d)) e.When = d; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } r.Add(e); }
            }
            Read(Path.Combine(Kit.DataHome, "Trash"), null); foreach (var top in (tops ?? new string[0]).Distinct()) { Read(Path.Combine(top, ".Trash", Me), top); Read(Path.Combine(top, ".Trash-" + Me), top); } return r;
        }
        /// <summary>휴지통에서 되살림 (to 가 없으면 원래 자리). 그 자리에 무엇이 있으면 아무것도 하지 않고 false</summary>
        public static bool Restore(string at, string to)
        {
            if (Nix.Stat(at) == null) throw new FileNotFoundException(at); Directory.CreateDirectory(Path.GetDirectoryName(to)); if (!Nix.RenameNew(at, to)) return false; try { File.Delete(Record(at)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } return true;
        }
        /// <summary>휴지통 안의 것을 완전히 지운 뒤 부름 (기록 치우기)</summary>
        public static void Forget(string at) { if (Nix.Stat(at) == null) try { File.Delete(Record(at)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }
}
