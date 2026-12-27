// 파일 관리자의 오른쪽 클릭 메뉴에 넣기: GNOME 파일(Nautilus) · Nemo · Caja · Dolphin · Thunar · PCManFM.  모두 내 계정 폴더에만 쓰고, 끄면 우리가 만든 것만 지움.
// 앱에 매이지 않은 코드 (PackRat · SwiftHaul 이 같이 씀)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace NowKit
{
    /// <summary>메뉴 하나. Archives = Exts · Mimes 에 맞는 파일에서만. Main = 하위 메뉴가 없는 관리자에도 보일 만큼 자주 쓰는 것</summary>
    public sealed class FmItem { public string Id, Text; public string[] Args; public bool Only, Main = true, Dirs = true; }

    public static class FileMenu
    {
        const string Mark = "X-NowApp";
        static string Cmd => Kit.Meta.Cmd; static string Pre => "now-" + Cmd + "-"; static string D(params string[] p) => Path.Combine(new[] { Kit.DataHome }.Concat(p).ToArray());
        static readonly (string exe, string name)[] Known = { ("nautilus", "GNOME 파일"), ("nemo", "Nemo"), ("caja", "Caja"), ("dolphin", "Dolphin"), ("thunar", "Thunar"), ("pcmanfm-qt", "PCManFM-Qt"), ("pcmanfm", "PCManFM") };
        /// <summary>이 컴퓨터에 깔린 파일 관리자 (우리가 메뉴를 넣을 수 있는 것)</summary>
        public static List<string> Found => Known.Where(k => Kit.Which(k.exe) != null).Select(k => I18n.T(k.name)).ToList();
        static bool Has(string exe) => Kit.Which(exe) != null;
        static bool NautilusPython => new[] { "/usr/lib", "/usr/lib64", "/usr/lib/x86_64-linux-gnu", "/usr/lib/aarch64-linux-gnu" }.SelectMany(l => new[] { l + "/nautilus/extensions-4/libnautilus-python.so", l + "/nautilus/extensions-3.0/libnautilus-python.so" }).Any(File.Exists);

        static IEnumerable<string> Mine()
        {
            IEnumerable<string> In(string dir, string pat) { try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pat) : Array.Empty<string>(); } catch (IOException) { return Array.Empty<string>(); } }
            return In(D("nemo", "actions"), Pre + "*.nemo_action").Concat(In(D("kio", "servicemenus"), Pre + "*.desktop")).Concat(In(D("file-manager", "actions"), Pre + "*.desktop")).Concat(In(D("nautilus-python", "extensions"), "now_" + Cmd + ".py")).Concat(In(D("nautilus", "scripts", Kit.Meta.Name), "*")).Concat(In(Path.Combine(Kit.ConfigHome, "caja", "scripts", Kit.Meta.Name), "*")).Where(f => { try { return File.ReadAllText(f).Contains(Mark); } catch (Exception) { return false; } });
        }
        static string Uca => Path.Combine(Kit.ConfigHome, "Thunar", "uca.xml");
        static readonly Regex Block = new(@"[ \t]*<action>(?:(?!</action>).)*?</action>[ \t]*\r?\n?", RegexOptions.Singleline);
        public static bool On { get { try { return Mine().Any() || File.Exists(Uca) && File.ReadAllText(Uca).Contains(Pre); } catch (IOException) { return false; } } }

        static void Put(string file, string text, bool exec = false) { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllText(file, text, new UTF8Encoding(false)); if (exec && !OperatingSystem.IsWindows()) File.SetUnixFileMode(file, (UnixFileMode)0x1ED); }
        static IEnumerable<string> Launch() => Kit.AppImage != null && !DesktopEntry.FuseOk ? new[] { "/usr/bin/env", "APPIMAGE_EXTRACT_AND_RUN=1", Kit.LaunchPath } : new[] { Kit.LaunchPath };
        static string Line(FmItem i, Func<string, string> q) => string.Join(" ", Launch().Select(q).Concat(i.Args));

        public static void Set(bool on, IList<FmItem> items, string[] exts, string[] mimes)
        {
            foreach (var f in Mine().ToList()) try { File.Delete(f); } catch (IOException) { }
            foreach (var d in new[] { D("nautilus", "scripts", Kit.Meta.Name), Path.Combine(Kit.ConfigHome, "caja", "scripts", Kit.Meta.Name) }) try { if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch (IOException) { }
            Thunar(on ? items : null, exts); if (!on) return; string T(FmItem i) => I18n.T(i.Text).Replace("\n", " ").Replace("/", "·"); string Ext(FmItem i) => i.Only ? string.Join(";", exts.Select(e => e.TrimStart('.'))) + ";" : "any;";
            if (Has("nautilus")) { if (NautilusPython) Put(D("nautilus-python", "extensions", "now_" + Cmd + ".py"), Python(items, exts)); else foreach (var i in items) Put(D("nautilus", "scripts", Kit.Meta.Name, T(i)), Script(i, "NAUTILUS"), true); }
            if (Has("caja")) foreach (var i in items) Put(Path.Combine(Kit.ConfigHome, "caja", "scripts", Kit.Meta.Name, T(i)), Script(i, "CAJA"), true);
            int n = 0; if (Has("nemo")) foreach (var i in items.Where(i => i.Main)) Put(D("nemo", "actions", Pre + (n++).ToString("00") + i.Id + ".nemo_action"), "[Nemo Action]\nActive=true\nName=" + T(i) + "\nComment=" + Kit.Meta.Name + "\nExec=" + Line(i, p => "\"" + p + "\"") + " %F\nIcon-Name=" + Cmd + "\nSelection=NotNone\nExtensions=" + Ext(i) + "\nQuote=double\nUriScheme=file\nX-NowApp=true\n");
            if (Has("dolphin") || Has("konqueror")) foreach (var g in items.GroupBy(i => i.Only))
            {
                var b = new StringBuilder("[Desktop Entry]\nType=Service\nX-KDE-ServiceTypes=KonqPopupMenu/Plugin\nMimeType=" + (g.Key ? string.Join(";", mimes) : g.All(i => i.Dirs) ? "all/all;application/octet-stream;inode/directory" : "all/allfiles;application/octet-stream") + ";\nIcon=" + DesktopEntry.IconFor(Cmd) + "\n" + (g.Count() > 1 ? "X-KDE-Submenu=" + Kit.Meta.Name + "\n" : "X-KDE-Priority=TopLevel\n") + "Actions=" + string.Join(";", g.Select(i => i.Id)) + ";\nX-NowApp=true\n");
                foreach (var i in g) b.Append("\n[Desktop Action " + i.Id + "]\nName=" + T(i) + "\nIcon=" + DesktopEntry.IconFor(Cmd) + "\nExec=" + Line(i, DesktopEntry.ExecQuote) + " %F\n"); Put(D("kio", "servicemenus", Pre + (g.Key ? "open" : "all") + ".desktop"), b.ToString(), true);
            }
            if (Has("pcmanfm") || Has("pcmanfm-qt")) foreach (var i in items.Where(i => i.Main)) Put(D("file-manager", "actions", Pre + i.Id + ".desktop"), "[Desktop Entry]\nType=Action\nName=" + T(i) + "\nIcon=" + DesktopEntry.IconFor(Cmd) + "\nProfiles=p;\nX-NowApp=true\n\n[X-Action-Profile p]\nMimeTypes=" + (i.Only ? string.Join(";", mimes) : "all/all") + ";\nExec=" + Line(i, p => "\"" + p + "\"") + " %F\n");
        }

        /// <summary>고른 파일은 (이름이 이상해도 되게) 줄바꿈으로만 나눔</summary>
        static string Script(FmItem i, string env) => "#!/bin/sh\n# " + Mark + " " + Kit.Meta.Name + "\nIFS='\n'\nset -f\n[ -z \"$" + env + "_SCRIPT_SELECTED_FILE_PATHS\" ] || set -- $" + env + "_SCRIPT_SELECTED_FILE_PATHS\n[ $# -gt 0 ] || exit 0\nexec " + Line(i, Kit.ShQuote) + " \"$@\"\n";

        static string Py(string s) { var b = new StringBuilder("\""); foreach (char c in s) if (c is '"' or '\\') b.Append('\\').Append(c); else if (c < 32 || c > 126) b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); return b.Append('"').ToString(); }
        static string Python(IList<FmItem> items, string[] exts)
        {
            var b = new StringBuilder("# " + Mark + " " + Kit.Meta.Name + "\nimport subprocess\nfrom gi.repository import GObject, Nautilus\n\nEXTS = (" + string.Join(", ", exts.Select(Py)) + ",)\nITEMS = [\n"); foreach (var i in items) b.Append("    (" + Py(i.Id) + ", " + Py(I18n.T(i.Text)) + ", [" + string.Join(", ", Launch().Concat(i.Args).Select(Py)) + "], " + (i.Only ? "True" : "False") + ", " + (i.Dirs ? "True" : "False") + "),\n");
            string cls = "Now" + Kit.Meta.Name; return b.Append("]\n\n\nclass " + cls + "(GObject.GObject, Nautilus.MenuProvider):\n    def run(self, item, cmd, paths):\n        subprocess.Popen(cmd + paths, start_new_session=True)\n\n    def get_file_items(self, *args):\n        files = args[-1]\n        paths = [f.get_location().get_path() for f in files]\n        if not paths or None in paths:\n            return []\n        arc = all(p.lower().endswith(EXTS) for p in paths) if len(EXTS) > 0 else False\n        dirs = any(f.is_directory() for f in files)\n        out = []\n        for (key, text, cmd, only, okdir) in ITEMS:\n            if (only and (not arc or dirs)) or (dirs and not okdir):\n                continue\n            m = Nautilus.MenuItem(name=" + Py(cls + "::") + " + key, label=text)\n            m.connect(\"activate\", self.run, cmd, paths)\n            out.append(m)\n        if len(out) < 2:\n            return out\n        top = Nautilus.MenuItem(name=" + Py(cls + "::menu") + ", label=" + Py(Kit.Meta.Name) + ")\n        sub = Nautilus.Menu()\n        for m in out:\n            sub.append_item(m)\n        top.set_submenu(sub)\n        return [top]\n").ToString();
        }

        /// <summary>Thunar 는 사용자 지정 동작 파일 하나에 모여 있어, 우리 것만 바꿔 넣음</summary>
        static void Thunar(IList<FmItem> items, string[] exts)
        {
            string old = null; try { old = File.Exists(Uca) ? File.ReadAllText(Uca) : null; } catch (IOException) { } if (old == null && (items == null || !Has("thunar"))) return;
            string s = old ?? (File.Exists("/etc/xdg/Thunar/uca.xml") ? File.ReadAllText("/etc/xdg/Thunar/uca.xml") : "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<actions>\n</actions>\n"); s = Block.Replace(s, m => m.Value.Contains("<unique-id>" + Pre) ? "" : m.Value); int end = s.LastIndexOf("</actions>", StringComparison.Ordinal); if (end < 0) { Kit.Log("Thunar 의 uca.xml 모양이 달라 건드리지 않음"); return; }
            if (items != null && Has("thunar")) { string X(string v) => SecurityElement.Escape(v); s = s.Insert(end, string.Concat(items.Select(i => "<action>\n\t<icon>" + X(Cmd) + "</icon>\n\t<name>" + X(I18n.T(i.Text)) + "</name>\n\t<submenu>" + (items.Count > 1 ? X(Kit.Meta.Name) : "") + "</submenu>\n\t<unique-id>" + X(Pre + i.Id) + "</unique-id>\n\t<command>" + X(Line(i, Kit.ShQuote).Replace("%", "%%") + " %F") + "</command>\n\t<description></description>\n\t<patterns>" + X(i.Only ? string.Join(";", exts.Select(e => "*" + e)) : "*") + "</patterns>\n" + (i.Dirs && !i.Only ? "\t<directories/>\n" : "") + "\t<audio-files/>\n\t<image-files/>\n\t<other-files/>\n\t<text-files/>\n\t<video-files/>\n</action>\n"))); }
            if (s != old) { Directory.CreateDirectory(Path.GetDirectoryName(Uca)); string t = Uca + ".now"; File.WriteAllText(t, s, new UTF8Encoding(false)); File.Move(t, Uca, true); }
        }
    }

    /// <summary>기본 앱 (~/.config/mimeapps.list). 켜기 전 값을 적어 두고 끄면 되돌림</summary>
    public static class DefaultApp
    {
        static string List => Path.Combine(Kit.ConfigHome, "mimeapps.list"); static string Me => Kit.Meta.Cmd + ".desktop"; const string Sec = "[Default Applications]";
        static List<string> Read() { try { return File.Exists(List) ? File.ReadAllLines(List).ToList() : new(); } catch (IOException) { return new(); } }
        static (int from, int to) Range(List<string> l) { int a = l.FindIndex(x => x.Trim() == Sec); if (a < 0) return (-1, -1); int b = l.FindIndex(a + 1, x => x.StartsWith('[')); return (a + 1, b < 0 ? l.Count : b); }
        static int Find(List<string> l, string mime) { var (a, b) = Range(l); for (int i = a; a >= 0 && i < b; i++) if (l[i].StartsWith(mime + "=")) return i; return -1; }
        public static bool On(string mime) { var l = Read(); int i = Find(l, mime); return i >= 0 && l[i].Substring(mime.Length + 1).Split(';')[0].Trim() == Me; }
        public static void Set(bool on, string[] mimes)
        {
            if (on && !File.Exists(DesktopEntry.PathOf(Kit.Meta.Cmd)) && Kit.Package is PackageKind.AppImage) SelfMenu.Add(); var l = Read(); var prev = MiniJson.Obj(Kit.GetRaw("assoc.prev")) ?? new Dictionary<string, object>(); if (Range(l).from < 0) { if (!on) return; if (l.Count > 0 && l[^1].Length > 0) l.Add(""); l.Add(Sec); }
            foreach (var m in mimes)
            {
                int i = Find(l, m); string cur = i < 0 ? "" : l[i].Substring(m.Length + 1), first = cur.Split(';')[0].Trim(); if (on) { if (first == Me) continue; prev[m] = cur; if (i >= 0) l[i] = m + "=" + Me; else l.Insert(Range(l).from, m + "=" + Me); }
                else if (first == Me) { string p = prev.TryGetValue(m, out var v) ? v as string ?? "" : ""; if (p.Length > 0) l[i] = m + "=" + p; else l.RemoveAt(i); prev.Remove(m); }
            }
            Directory.CreateDirectory(Kit.ConfigHome); string t = List + ".now"; File.WriteAllText(t, string.Join("\n", l) + "\n", new UTF8Encoding(false)); File.Move(t, List, true); Kit.Set("assoc.prev", prev.Count > 0 ? prev : null);
        }
    }
}
