// 명령줄(CLI) 도우미. Windows 판과 같은 이름. 모든 앱에 공통인 명령(version · self-update · autostart · menu)도 여기서 처리.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace NowKit
{
    public static class Cli
    {
        public static bool Json, Quiet, Yes; static bool _begun;
        /// <summary>출력 준비 (UTF-8, 파이프가 끊겨도 조용히 끝남)</summary>
        public static void Begin()
        {
            if (_begun) return; _begun = true;
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true }); Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        }
        /// <summary>--json · --quiet · --yes 를 떼어 내고 나머지 인자를 돌려줌</summary>
        public static List<string> Parse(string[] args)
        {
            var rest = new List<string>(); bool raw = false;
            foreach (var a in args) { string l = a.ToLowerInvariant(); if (raw) rest.Add(a); else if (a == "--") raw = true; else if (l == "--json") Json = true; else if (l is "-q" or "--quiet") Quiet = true; else if (l is "-y" or "--yes") Yes = true; else rest.Add(a); }
            return rest;
        }
        public static string Opt(List<string> a, string name, string def = null)
        {
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)) { string v = a[i].Substring(name.Length + 1); a.RemoveAt(i); return v; }
                if (string.Equals(a[i], name, StringComparison.OrdinalIgnoreCase) && i + 1 < a.Count) { string v = a[i + 1]; a.RemoveRange(i, 2); return v; }
            }
            return def;
        }
        public static bool Flag(List<string> a, string name) { int i = a.FindIndex(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)); if (i < 0) return false; a.RemoveAt(i); return true; }
        /// <summary>사람이 읽는 글 (--quiet · --json 이면 내보내지 않음). JSON 은 JsonOut</summary>
        public static void Out(string s) { if (!Quiet && !Json) Console.WriteLine(I18n.T(s)); }
        public static void Err(string s) => Console.Error.WriteLine(I18n.T(s));
        public static void JsonOut(object o) => Console.WriteLine(MiniJson.Write(o));

        /// <summary>표 출력 (열 너비 맞춤, 한글 2칸)</summary>
        public static void Table(IList<string> head, IEnumerable<IList<string>> rows)
        {
            var all = new List<IList<string>> { head.Select(I18n.T).ToList() }; all.AddRange(rows); int n = head.Count; var w = new int[n];
            foreach (var r in all) for (int i = 0; i < n && i < r.Count; i++) w[i] = Math.Max(w[i], Width(r[i]));
            foreach (var r in all) { var sb = new StringBuilder(); for (int i = 0; i < n; i++) { string c = i < r.Count ? r[i] ?? "" : ""; sb.Append(c); if (i < n - 1) sb.Append(' ', w[i] - Width(c) + 2); } Console.WriteLine(sb.ToString().TrimEnd()); }
        }
        public static int Width(string s) { int w = 0; foreach (char c in s ?? "") w += c >= 0x1100 && (c <= 0x115F || c >= 0x2E80 && c <= 0xA4CF || c >= 0xAC00 && c <= 0xD7A3 || c >= 0xF900 && c <= 0xFAFF || c >= 0xFF00 && c <= 0xFF60) ? 2 : 1; return w; }

        /// <summary>y/N 확인 (--yes 면 바로 예)</summary>
        public static bool Confirm(string q)
        {
            if (Yes) return true; Console.Error.Write(I18n.T(q) + " [y/N] "); string l = Console.In.ReadLine()?.Trim().ToLowerInvariant(); return l is "y" or "yes";
        }
        /// <summary>글자를 보이지 않게 입력받음 (파이프로 넘겨도 됨)</summary>
        public static string ReadHidden(string label)
        {
            Begin(); Console.Error.Write(I18n.T(label)); string p;
            if (Console.IsInputRedirected) p = Console.In.ReadLine();
            else { var b = new StringBuilder(); while (true) { var k = Console.ReadKey(true); if (k.Key == ConsoleKey.Enter) break; if (k.Key == ConsoleKey.Backspace) { if (b.Length > 0) b.Length--; } else if (k.KeyChar >= ' ') b.Append(k.KeyChar); } p = b.ToString(); }
            Console.Error.WriteLine(); return p ?? "";
        }
        public static bool NeedAdmin() { if (Kit.IsAdmin) return true; Err("이 명령은 root 권한이 필요합니다. 앞에 sudo 를 붙여 다시 실행하세요."); return false; }

        /// <summary>진행 표시 (한 줄 덮어쓰기, 표준 오류로). 파이프면 조용</summary>
        public static void Progress(string s) { if (Quiet || Json || Console.IsErrorRedirected) return; int w = Cols(); var sb = new StringBuilder(); int n = 0; foreach (char c in s) { int cw = Width(c.ToString()); if (n + cw >= w) break; sb.Append(c); n += cw; } Console.Error.Write("\r" + sb + new string(' ', Math.Max(0, w - 1 - n))); }
        public static void ProgressEnd() { if (Quiet || Json || Console.IsErrorRedirected) return; Console.Error.Write("\r" + new string(' ', Cols() - 1) + "\r"); }
        static int Cols() { try { return Math.Max(20, Console.WindowWidth); } catch (IOException) { return 80; } }

        /// <summary>모든 앱에 있는 명령의 도움말</summary>
        public static readonly (string, string)[] CommonHelp =
        {
            ("self-update [--check]", "새 버전 확인 · 이 앱 업데이트"), ("autostart on|off|status", "로그인할 때 자동 실행"), ("menu add|remove", "앱 메뉴에 등록 · 빼기 (AppImage)"), ("version", "버전"),
        };
        /// <summary>공통 명령을 처리하고 종료 코드를 돌려줌. 모르는 명령이면 null</summary>
        public static int? Common(string cmd, List<string> a)
        {
            string arg = a.Count > 0 ? a[0].ToLowerInvariant() : "";
            switch (cmd)
            {
                case "version": case "--version": if (Json) JsonOut(MiniJson.O("name", Kit.Meta.Name, "version", Kit.Version, "revision", (double)Kit.Revision, "arch", Kit.Arch, "package", Kit.Package.ToString().ToLowerInvariant())); else Console.WriteLine(Kit.Meta.Name + " " + Kit.Version); return 0;
                case "autostart":
                    if (!Kit.Meta.CanAutostart) return null;
                    if (arg is "on" or "off") Autostart.Set(arg == "on"); else if (arg is not ("" or "status")) return 2;
                    if (Json) JsonOut(MiniJson.O("autostart", Autostart.On)); else Out(Autostart.On ? "로그인할 때 자동으로 실행합니다." : "자동 실행이 꺼져 있습니다."); return 0;
                case "menu":
                    if (arg == "add") SelfMenu.Add(); else if (arg == "remove") SelfMenu.Remove(); else return 2;
                    if (Json) JsonOut(MiniJson.O("menu", SelfMenu.Added)); else Out(SelfMenu.Added ? "앱 메뉴에 등록했습니다." : "앱 메뉴에서 뺐습니다."); return 0;
                case "self-update": return SelfUpdate(Flag(a, "--check"));
            }
            return null;
        }
        static int SelfUpdate(bool check)
        {
            if (!Kit.Meta.SelfUpdate) { Err("이 앱은 런처에서 업데이트합니다."); return 2; }
            var r = Updater.LatestAsync(Kit.Meta.Repo, Kit.Meta.AssetPrefix ?? Kit.Meta.Name).GetAwaiter().GetResult();
            if (r.Error != null) { Err(r.Error); return 1; } bool newer = r.Ver > Updater.Current;
            if (check || !newer)
            {
                if (Json) JsonOut(MiniJson.O("version", Kit.VersionText, "latest", r.VerText, "update", newer)); else Out(newer ? I18n.F("새 버전 v{0} 이 있습니다 (지금 v{1})", r.VerText, Kit.VersionText) : I18n.F("최신 버전입니다 (v{0})", Kit.VersionText)); return 0;
            }
            try
            {
                using var cts = new CancellationTokenSource(); Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
                Updater.FetchAsync(r, new Direct(p => Progress(I18n.F("{0} {1} 받는 중… {2}%", Kit.Meta.Title, r.VerText, (int)(p * 100)))), cts.Token).GetAwaiter().GetResult(); ProgressEnd();
                string cmdline = Updater.PackageCommand; if (cmdline != null && !Updater.CanElevate) { Out("이 명령으로 설치하세요:"); Console.WriteLine("  " + cmdline); return 0; }
                if (!Updater.ApplyPending(false)) { Err(Updater.LastError ?? "설치를 시작하지 못했습니다"); return 1; }
                if (Json) JsonOut(MiniJson.O("version", r.VerText, "updated", true)); else Out(I18n.F("{0} 를 v{1} 로 업데이트했습니다.", Kit.Meta.Title, r.VerText)); return 0;
            }
            catch (OperationCanceledException) { ProgressEnd(); Err("취소했습니다"); return 130; }
            catch (Exception ex) { ProgressEnd(); Err(Kit.Why(ex)); return 1; }
        }
        /// <summary>같은 스레드에서 바로 알리는 진행률 (명령줄용)</summary>
        public sealed class Direct : IProgress<double> { readonly Action<double> _a; public Direct(Action<double> a) { _a = a; } public void Report(double v) => _a(v); }
    }
}
