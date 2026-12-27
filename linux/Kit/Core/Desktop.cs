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
        /// <summary>메뉴 아이콘의 오른쪽 클릭 동작: 이름 · 한국어 이름 · 인자</summary>
        public System.Collections.Generic.List<(string id, string name, string ko, string args)> Actions = new();
        public bool ExtractAndRun;   // FUSE 가 없는 시스템의 AppImage
        static string AppsDir => Path.Combine(Kit.DataHome, "applications");
        public static string PathOf(string id) => Path.Combine(AppsDir, id + ".desktop");

        /// <summary>Exec 값 안의 경로 (공백 · $ · % 가 있어도 되게)</summary>
        public static string ExecQuote(string p) => "\"" + p.Replace("\\", "\\\\\\\\").Replace("\"", "\\\\\"").Replace("`", "\\\\`").Replace("$", "\\\\$").Replace("%", "%%") + "\"";
        static string One(string s) => (s ?? "").Replace("\r", "").Replace("\n", " ");
        public string Text()
        {
            var b = new StringBuilder("[Desktop Entry]\nType=Application\nVersion=1.0\n"); void L(string k, string v) { if (!string.IsNullOrEmpty(v)) b.Append(k).Append('=').Append(One(v)).Append('\n'); }
            string Run(string args) => (ExtractAndRun ? "env APPIMAGE_EXTRACT_AND_RUN=1 " : "") + ExecQuote(Exec) + (args.Length > 0 ? " " + args : ""); L("Name", Name); L("Comment", Comment); L("Comment[ko]", CommentKo); L("Exec", Run(Args));
            L("Icon", IconFor(IconName ?? Id).Replace("\\", "\\\\")); L("Terminal", "false"); L("Categories", Categories); L("MimeType", Mime); L("Keywords", Keywords); L("Keywords[ko]", KeywordsKo); L("StartupWMClass", WmClass ?? Id); L("StartupNotify", "true"); L("X-NowApp", "true"); if (Actions.Count > 0) L("Actions", string.Concat(Actions.ConvertAll(a => a.id + ";")));
            foreach (var a in Actions) { b.Append("\n[Desktop Action ").Append(One(a.id)).Append("]\n"); L("Name", a.name); L("Name[ko]", a.ko); L("Exec", Run(a.args ?? "")); } return b.ToString();
        }
        static string IconFile(string id) => Path.Combine(Kit.DataHome, "icons/hicolor/256x256/apps", id + ".png");
        /// <summary>아이콘은 이름이 아니라 파일의 경로로: 켜 둔 KDE 의 작업 표시줄 · 메뉴는 로그인할 때 있던 아이콘 폴더만 알아서, 이름으로 적으면 다시 로그인할 때까지 비어 보임 (실제로 확인함). 우리가 둔 파일이 없으면(deb · rpm) 이름</summary>
        public static string IconFor(string id) => File.Exists(IconFile(id)) ? IconFile(id) : id;
        public void Install(byte[] png256)
        {
            string id = IconName ?? Id; if (png256 != null) { Directory.CreateDirectory(Path.GetDirectoryName(IconFile(id))); File.WriteAllBytes(IconFile(id), png256); }
            Directory.CreateDirectory(AppsDir); File.WriteAllText(PathOf(Id), Text(), new UTF8Encoding(false)); Refresh();   // 아이콘을 먼저: 메뉴가 새 항목을 읽을 때 이미 있게
        }
        /// <summary>예전 판이 이름으로 적어 둔 메뉴 항목을 경로로 고침 (Now 앱의 것만, 설치 · 등록은 그대로). 고친 수</summary>
        public static int RepairIcons()
        {
            int n = 0; try
            {
                if (!Directory.Exists(AppsDir)) return 0; foreach (var f in Directory.GetFiles(AppsDir, "*.desktop"))
                {
                    string id = Path.GetFileNameWithoutExtension(f), t; if (!File.Exists(IconFile(id)) || new FileInfo(f).Length > 65536) continue; t = File.ReadAllText(f); if (!t.Contains("X-NowApp=true") && !t.Contains("/.local/lib/" + id + "/" + id)) continue;
                    string s = System.Text.RegularExpressions.Regex.Replace(t, "(?m)^Icon=" + System.Text.RegularExpressions.Regex.Escape(id) + "\\r?$", m => "Icon=" + IconFile(id).Replace("\\", "\\\\")); if (s == t) continue; File.WriteAllText(f, s, new UTF8Encoding(false)); n++;
                }
                if (n > 0) { Refresh(); Kit.Log("앱 메뉴의 아이콘을 고침: " + n); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Kit.Log("아이콘 고치기 실패: " + ex.Message); }
            return n;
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
            if ((Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("KDE", StringComparison.OrdinalIgnoreCase))   // 켜 둔 Plasma 에게: 메뉴 목록을 다시 읽고, 아이콘 폴더도 다시 살피라고
            {
                if (Kit.Which("kbuildsycoca6") is { } y) Kit.Run(y, Array.Empty<string>(), out _, 15000);
                if (Kit.Which("dbus-send") is { } b) Kit.Run(b, new[] { "--session", "--type=signal", "/KIconLoader", "org.kde.KIconLoader.iconChanged", "int32:0" }, out _, 3000); else if (Kit.Which("gdbus") is { } g) Kit.Run(g, new[] { "emit", "--session", "--object-path", "/KIconLoader", "--signal", "org.kde.KIconLoader.iconChanged", "0" }, out _, 3000);
            }
        }
        /// <summary>이 킷이 만든 메뉴 항목이 가리키는 파일 (없거나 남이 만든 것이면 null)</summary>
        internal static string Target(string file)
        {
            try { if (!File.Exists(file)) return null; string t = File.ReadAllText(file); if (!t.Contains("X-NowApp=true")) return null; var m = System.Text.RegularExpressions.Regex.Match(t, "(?m)^Exec=(?:env APPIMAGE_EXTRACT_AND_RUN=1 )?\"((?:[^\"\\\\]|\\\\.)*)\""); if (!m.Success) return null; string q = m.Groups[1].Value; return q.Replace("%%", "%").Replace("\\\\$", "$").Replace("\\\\`", "`").Replace("\\\\\"", "\"").Replace("\\\\\\\\", "\\"); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
        }
        const string Mark = "#!/bin/sh\n# NowApps\n";
        /// <summary>~/.local/bin 의 이 명령이 우리가 만든 것인가 (사용자가 따로 둔 같은 이름의 링크 · 파일은 건드리지 않음)</summary>
        public static bool OurCommand(string link)
        {
            try { string cmd = Path.GetFileName(link); if (new FileInfo(link).LinkTarget is { } t) return t.Contains("/NowApps/") || t.Contains("/.local/lib/" + cmd) || t.EndsWith(".AppImage") || t == Kit.LaunchPath || !File.Exists(t); return File.Exists(link) && new FileInfo(link).Length < 8192 && File.ReadAllText(link).StartsWith(Mark); }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        /// <summary>터미널 명령 만들기: 링크 하나, FUSE 가 없는 시스템의 AppImage 면 풀어서 실행하는 짧은 스크립트. 같은 이름의 남의 것이 있으면 만들지 않고 false</summary>
        public static bool Command(string link, string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link)); if (OurCommand(link)) File.Delete(link); if (File.Exists(link) || new FileInfo(link).LinkTarget != null) { Kit.Log("명령을 만들지 않음 (같은 이름이 이미 있음): " + link); return false; }
            if (FuseOk || !file.EndsWith(".AppImage", StringComparison.OrdinalIgnoreCase)) File.CreateSymbolicLink(link, file); else { File.WriteAllText(link, Mark + "APPIMAGE_EXTRACT_AND_RUN=1 exec " + Kit.ShQuote(file) + " \"$@\"\n"); Updater.MakeExecutable(link); } return true;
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
            try { DesktopEntry.Command(Link, Kit.LaunchPath); } catch (IOException ex) { Kit.Log("명령 링크 실패: " + ex.Message); }
        }
        /// <summary>켤 때마다: 등록해 둔 파일이 없어졌으면 지금 것으로, 지금 것이면 이름 · 설명을 새 판의 것으로. 다른 자리의 멀쩡한 설치본을 가리키면 그대로 둠</summary>
        public static void Heal()
        {
            if (!Useful) return; try { string f = DesktopEntry.PathOf(Kit.Meta.Cmd), at = DesktopEntry.Target(f); if (at == null || at != Kit.LaunchPath && File.Exists(at)) return; if (File.ReadAllText(f) != DesktopEntry.Self(Kit.Meta.Mime.Length > 0 ? "%F" : "").Text()) Add(); } catch (Exception ex) { Kit.Log("앱 메뉴 고치기 실패: " + ex.Message); }
        }
        public static void Remove() { DesktopEntry.Remove(Kit.Meta.Cmd); try { if (DesktopEntry.OurCommand(Link)) File.Delete(Link); } catch (IOException) { } }
        /// <summary>업데이트로 파일 이름이 바뀌었을 때: 우리가 만든 메뉴 · 자동 실행 · 명령 링크가 옛 파일을 가리키면 새 파일로</summary>
        internal static void Repoint(string from, string to)
        {
            if (from == to) return; string a = DesktopEntry.ExecQuote(from), b = DesktopEntry.ExecQuote(to);
            foreach (var f in new[] { DesktopEntry.PathOf(Kit.Meta.Cmd), Autostart.File_ }) try { if (File.Exists(f)) { string t = File.ReadAllText(f); if (t.Contains(a)) File.WriteAllText(f, t.Replace(a, b)); } } catch (IOException) { }
            try { if (new FileInfo(Link).LinkTarget == from || File.Exists(Link) && new FileInfo(Link).LinkTarget == null && DesktopEntry.OurCommand(Link) && File.ReadAllText(Link).Contains(Kit.ShQuote(from))) DesktopEntry.Command(Link, to); } catch (IOException) { }
        }
    }

    /// <summary>로그인할 때 자동 실행 (~/.config/autostart/명령.desktop)</summary>
    public static class Autostart
    {
        internal static string File_ => Path.Combine(Kit.ConfigHome, "autostart", Kit.Meta.Cmd + ".desktop");
        public static bool On { get { try { return File.Exists(File_) && !File.ReadAllText(File_).Contains("Hidden=true"); } catch (IOException) { return false; } } }
        public static void Set(bool on, string args = null)
        {
            if (!on) { if (File.Exists(File_)) File.Delete(File_); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(File_)); File.WriteAllText(File_, DesktopEntry.Self(args ?? Kit.Meta.AutostartArgs).Text() + "X-GNOME-Autostart-enabled=true\nX-GNOME-Autostart-Delay=3\n", new UTF8Encoding(false));
        }
        /// <summary>등록된 파일이 없어졌으면(AppImage 를 옮김) 지금 자리로 고침 (켤 때마다). 다른 자리의 멀쩡한 설치본이면 그대로 둠</summary>
        public static void Heal() { try { if (On && DesktopEntry.Target(File_) is { } at && !File.Exists(at)) Set(true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>바탕 화면 알림 (notify-send 또는 D-Bus). 둘 다 없으면 false</summary>
    public static class Notify
    {
        static bool? _markup;
        static bool Markup { get { if (_markup == null) _markup = Kit.Which("gdbus") is not { } g || Kit.Run(g, new[] { "call", "--session", "--dest", "org.freedesktop.Notifications", "--object-path", "/org/freedesktop/Notifications", "--method", "org.freedesktop.Notifications.GetCapabilities" }, out string o, 3000) != 0 || o.Contains("body-markup"); return _markup.Value; } }
        public static bool Send(string title, string text)
        {
            title = I18n.T(title); text = I18n.T(text); if (Markup) text = text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");   // 본문은 표시 언어로 읽힘: 이름에 & 가 있어도 그대로 보이게
            if (Kit.Which("notify-send") is { } n) return Kit.Run(n, new[] { "-a", Kit.Meta.Title, "-i", DesktopEntry.IconFor(Kit.Meta.Cmd), "--", title, text }, out _, 5000) == 0;
            string V(string s) => "'" + s.Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n") + "'";
            return Kit.Which("gdbus") is { } g && Kit.Run(g, new[] { "call", "--session", "--dest", "org.freedesktop.Notifications", "--object-path", "/org/freedesktop/Notifications", "--method", "org.freedesktop.Notifications.Notify", V(Kit.Meta.Title), "0", V(DesktopEntry.IconFor(Kit.Meta.Cmd)), V(title), V(text), "[]", "{}", "5000" }, out _, 5000) == 0;
        }
    }
}
