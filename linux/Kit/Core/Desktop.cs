// 데스크톱 연동: 앱 메뉴(.desktop) · 아이콘 · 로그인할 때 자동 실행 · 알림. 모두 내 계정 폴더에만 씀 (관리자 권한 없음).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace NowKit
{
    /// <summary>.desktop 한 개</summary>
    public sealed class DesktopEntry
    {
        public string Id, Name, Comment = "", CommentKo = "", Exec, Args = "", IconName, Categories = "Utility;", Mime = "", Keywords = "", KeywordsKo = "", WmClass;
        public bool ExtractAndRun;   // FUSE 가 없는 시스템의 AppImage
        static string AppsDir => Path.Combine(Kit.DataHome, "applications");
        public static string PathOf(string id) => Path.Combine(AppsDir, id + ".desktop");

        /// <summary>Exec 값 안의 경로 (공백 · $ · % 가 있어도 되게)</summary>
        public static string ExecQuote(string p) => "\"" + p.Replace("\\", "\\\\\\\\").Replace("\"", "\\\\\"").Replace("`", "\\\\`").Replace("$", "\\\\$").Replace("%", "%%") + "\"";
        static string One(string s) => (s ?? "").Replace("\r", "").Replace("\n", " ");
        public string Text()
        {
            var b = new StringBuilder("[Desktop Entry]\nType=Application\nVersion=1.0\n"); void L(string k, string v) { if (!string.IsNullOrEmpty(v)) b.Append(k).Append('=').Append(One(v)).Append('\n'); }
            L("Name", Name); L("Comment", Comment); L("Comment[ko]", CommentKo); L("Exec", (ExtractAndRun ? "env APPIMAGE_EXTRACT_AND_RUN=1 " : "") + ExecQuote(Exec) + (Args.Length > 0 ? " " + Args : ""));
            L("Icon", IconName ?? Id); L("Terminal", "false"); L("Categories", Categories); L("MimeType", Mime); L("Keywords", Keywords); L("Keywords[ko]", KeywordsKo); L("StartupWMClass", WmClass ?? Id); L("StartupNotify", "true"); L("X-NowApp", "true"); return b.ToString();
        }
        public void Install(byte[] png256, string svg = null)
        {
            Directory.CreateDirectory(AppsDir); File.WriteAllText(PathOf(Id), Text(), new UTF8Encoding(false));
            if (png256 != null) { string d = Path.Combine(Kit.DataHome, "icons/hicolor/256x256/apps"); Directory.CreateDirectory(d); File.WriteAllBytes(Path.Combine(d, (IconName ?? Id) + ".png"), png256); }
            if (svg != null) { string d = Path.Combine(Kit.DataHome, "icons/hicolor/scalable/apps"); Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, (IconName ?? Id) + ".svg"), svg); }
            Refresh();
        }
        /// <summary>이 킷이 만든 것만 지움</summary>
        public static void Remove(string id)
        {
            try { if (File.Exists(PathOf(id)) && File.ReadAllText(PathOf(id)).Contains("X-NowApp=true")) File.Delete(PathOf(id)); else if (File.Exists(PathOf(id))) return; } catch (IOException) { }
            foreach (var f in new[] { "256x256/apps/" + id + ".png", "scalable/apps/" + id + ".svg" }) try { File.Delete(Path.Combine(Kit.DataHome, "icons/hicolor", f)); } catch (IOException) { }
            Refresh();
        }
        static void Refresh()
        {
            if (Kit.Which("update-desktop-database") is { } u) Kit.Run(u, new[] { AppsDir }, out _, 10000);
            string h = Path.Combine(Kit.DataHome, "icons/hicolor"); try { if (Directory.Exists(h)) Directory.SetLastWriteTimeUtc(h, DateTime.UtcNow); } catch (IOException) { }
        }
        /// <summary>AppImage 를 바로 켤 수 있나 (없으면 풀어서 실행)</summary>
        public static bool FuseOk => File.Exists("/dev/fuse") && (Kit.Which("fusermount3") ?? Kit.Which("fusermount")) != null;

        internal static byte[] AppIcon(string name = "app.png")
        {
            using var s = typeof(DesktopEntry).Assembly.GetManifestResourceStream(name); if (s == null) return null; var b = new byte[s.Length]; s.ReadExactly(b); return b;
        }
        internal static DesktopEntry Self(string args) => new DesktopEntry
        {
            Id = Kit.Meta.Cmd, Name = Kit.Meta.Title, Comment = Kit.Meta.DescEn, CommentKo = Kit.Meta.DescKo, Exec = Kit.LaunchPath, Args = args, Categories = Kit.Meta.Categories, Mime = Kit.Meta.Mime, ExtractAndRun = Kit.AppImage != null && !FuseOk
        };
    }

    /// <summary>이 앱을 앱 메뉴에 등록 (AppImage 를 그냥 받아 쓸 때). 꾸러미로 설치했으면 이미 있으므로 필요 없음</summary>
    public static class SelfMenu
    {
        public static bool Useful => Kit.Package == PackageKind.AppImage;
        public static bool Added { get { try { return File.Exists(DesktopEntry.PathOf(Kit.Meta.Cmd)); } catch (IOException) { return false; } } }
        static string Link => Path.Combine(Kit.BinHome, Kit.Meta.Cmd);
        public static void Add()
        {
            DesktopEntry.Self(Kit.Meta.Mime.Length > 0 ? "%F" : "").Install(DesktopEntry.AppIcon());
            try { Directory.CreateDirectory(Kit.BinHome); if (new FileInfo(Link).LinkTarget != null) File.Delete(Link); if (!File.Exists(Link)) File.CreateSymbolicLink(Link, Kit.LaunchPath); } catch (IOException ex) { Kit.Log("명령 링크 실패: " + ex.Message); }
        }
        public static void Remove() { DesktopEntry.Remove(Kit.Meta.Cmd); try { if (new FileInfo(Link).LinkTarget != null) File.Delete(Link); } catch (IOException) { } }
        /// <summary>업데이트로 파일 이름이 바뀌었을 때: 우리가 만든 메뉴 · 자동 실행 · 명령 링크가 옛 파일을 가리키면 새 파일로</summary>
        internal static void Repoint(string from, string to)
        {
            if (from == to) return; string a = DesktopEntry.ExecQuote(from), b = DesktopEntry.ExecQuote(to);
            foreach (var f in new[] { DesktopEntry.PathOf(Kit.Meta.Cmd), Autostart.File_ }) try { if (File.Exists(f)) { string t = File.ReadAllText(f); if (t.Contains(a)) File.WriteAllText(f, t.Replace(a, b)); } } catch (IOException) { }
            try { if (new FileInfo(Link).LinkTarget == from) { File.Delete(Link); File.CreateSymbolicLink(Link, to); } } catch (IOException) { }
        }
    }

    /// <summary>로그인할 때 자동 실행 (~/.config/autostart/명령.desktop)</summary>
    public static class Autostart
    {
        internal static string File_ => Path.Combine(Kit.ConfigHome, "autostart", Kit.Meta.Cmd + ".desktop");
        public static bool On { get { try { return File.Exists(File_) && !File.ReadAllText(File_).Contains("Hidden=true"); } catch (IOException) { return false; } } }
        public static void Set(bool on, string args = null)
        {
            if (!on) { File.Delete(File_); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(File_)); File.WriteAllText(File_, DesktopEntry.Self(args ?? Kit.Meta.AutostartArgs).Text() + "X-GNOME-Autostart-enabled=true\nX-GNOME-Autostart-Delay=3\n", new UTF8Encoding(false));
        }
        /// <summary>AppImage 를 옮겼으면 등록된 자리를 지금 자리로 고침 (켤 때마다)</summary>
        public static void Heal() { try { if (On && !File.ReadAllText(File_).Contains(DesktopEntry.ExecQuote(Kit.LaunchPath))) Set(true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>바탕 화면 알림 (notify-send 또는 D-Bus). 둘 다 없으면 false</summary>
    public static class Notify
    {
        public static bool Send(string title, string text)
        {
            title = I18n.T(title); text = I18n.T(text);
            if (Kit.Which("notify-send") is { } n) return Kit.Run(n, new[] { "-a", Kit.Meta.Title, "-i", Kit.Meta.Cmd, "--", title, text }, out _, 5000) == 0;
            string V(string s) => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n") + "'";
            return Kit.Which("gdbus") is { } g && Kit.Run(g, new[] { "call", "--session", "--dest", "org.freedesktop.Notifications", "--object-path", "/org/freedesktop/Notifications", "--method", "org.freedesktop.Notifications.Notify", V(Kit.Meta.Title), "0", V(Kit.Meta.Cmd), V(title), V(text), "[]", "{}", "5000" }, out _, 5000) == 0;
        }
    }
}
