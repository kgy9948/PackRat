using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    static partial class Program   // 명령줄은 ../src/Program.cs (Windows 판과 같은 코드)
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--open") args = args.Skip(1).ToArray(); bool verb = args.Length > 0 && (args[0] == "--compress" || args[0] == "--compress-ask" || args[0].StartsWith("--extract-") || args[0].StartsWith("--convert-")); if (verb) NowApp.Single = false;
            var meta = new AppMeta
            {
                Name = "PackRat", OldNames = new[] { "ZipNow" }, Repo = "kgy9948/PackRat", Brand = System.Drawing.Color.FromArgb(0x1F, 0x5B, 0xD8), BrandDark = System.Drawing.Color.FromArgb(0x69, 0x93, 0xEA), DescKo = "가볍고 빠른 압축 · 풀기", DescEn = "Light, fast archiver", UpdateKo = "열어 둔 압축 파일 창이 닫힙니다. 파일 관리자 메뉴는 다음에 켤 때 새 버전에 맞춰집니다.", UpdateEn = "The open archive window will close. The file manager menu is refreshed the next time PackRat starts.",
                Categories = "Utility;Archiving;Compression;", Mime = string.Join(";", Shell.Mimes) + ";", Boot = () => (BootScene.Light, BootScene.Dark, BootScene.Ms, BootScene.Parts),
            };
            if (args.Length > 0 && Own.Contains(args[0])) { Kit.Meta = meta; I18n.Init(Kit.Get("lang", "auto")); Cli.Begin(); return CliMain(args); }   // 받은 인자를 그대로: 암호가 "-y" 처럼 생겼어도 옵션으로 먼저 떼어 내지 않게
            return NowApp.Run(args, meta, () => verb && !Shot.On ? new JobWindow(args[0], args.Skip(1).ToList()) : new MainWindow(), (cmd, a) => Own.Contains(cmd) ? CliMain(a.Prepend(cmd).ToArray()) : null, Help);
        }
        static readonly HashSet<string> Own = new() { "a", "add", "c", "create", "x", "extract", "e", "t", "test", "check", "sum", "sums", "hash", "bench", "l", "list", "cv", "convert", "u", "update", "d", "delete", "rn", "rename", "note", "look", "cmp", "compare", "guess", "stash", "gather", "formats", "shell", "assoc" };
    }

    /// <summary>파일 관리자 메뉴로 부른 작업: 작은 창 하나에 진행만 보이고 끝나면 닫힘</summary>
    sealed class JobWindow : Window
    {
        protected override Type StyleKeyOverride => typeof(Window); readonly TextBlock _title = L.Bold("PackRat", 15), _text = L.Text("준비 중…", true); readonly TProgress _bar = new() { Value = -1 }; readonly TButton _cancel; CancellationTokenSource _cts;
        public JobWindow(string verb, List<string> paths)
        {
            Title = "PackRat"; Icon = NowApp.Icon; Width = 440; SizeToContent = SizeToContent.Height; CanResize = false; Background = T.Window; FontFamily = NowApp.Font; WindowStartupLocation = WindowStartupLocation.CenterScreen; _text.MaxLines = 1; _text.TextWrapping = Avalonia.Media.TextWrapping.NoWrap; _text.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
            _cancel = new TButton("취소", BtnKind.Normal, null, () => { if (_cts != null) _cts.Cancel(); else Close(); }) { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right }; Content = new StackPanel { Margin = new Thickness(20, 16, 20, 16), Spacing = 10, Children = { _title, _text, _bar, _cancel } };
            Closing += (s, e) => { if (_cts != null) { e.Cancel = true; _cts.Cancel(); } }; KeyDown += (s, e) => { if (e.Key == Key.Escape) _cts?.Cancel(); }; Ops.Host = Work; Opened += async (s, e) => { int code = 0; try { await Run(verb, paths.Select(Local).Where(p => File.Exists(p) || Directory.Exists(p)).ToList()); } catch (Exception ex) { code = 1; Kit.Log("메뉴 작업 실패: " + ex); await Dialogs.Error(null, Nix.Say(ex)); } Environment.ExitCode = code; Close(); };
        }
        internal static string Local(string p) { try { return p.StartsWith("file://") ? new Uri(p).LocalPath : Path.GetFullPath(p); } catch (Exception ex) when (ex is UriFormatException or ArgumentException) { return p; } }
        static async Task Run(string verb, List<string> paths)
        {
            if (paths.Count == 0) { await Dialogs.Error(null, "고른 파일을 찾지 못했습니다."); return; } int level = (int)Kit.GetNum("level", 5);
            if (verb is "--compress" or "--compress-ask") { await Ops.Compress(null, paths, Kit.Get("format", ".zip"), Presets.Saved, level, null, null, verb == "--compress-ask" || PackUi.AskMenu); return; }
            if (verb.StartsWith("--convert-")) { foreach (var p in paths.Where(File.Exists)) if (await Ops.Open(null, p) is { } a) await Ops.Convert(null, a, "." + verb.Substring(10), Presets.Saved, level); return; }
            foreach (var p in paths.Where(File.Exists)) await Ops.Extract(null, p, verb.Contains("-folder") ? "folder" : verb.Contains("-here") ? "here" : "smart", null, null, paths.Count == 1, recycle: verb.EndsWith("-del") ? true : null);
        }
        async Task<bool> Work(string title, Func<Action<double, string>, CancellationToken, Task> work)
        {
            _title.Text = title; Title = title; _bar.Value = -1; using var cts = _cts = new CancellationTokenSource(); int busy = 0; double lp = 0; string lm = null;
            void Prog(double p, string m) { lp = p; if (m != null) lm = m; if (Interlocked.Exchange(ref busy, 1) == 1) return; Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref busy, 0); _bar.Value = lp; if (lm != null) _text.Text = I18n.T(lm); }); }
            try { await work(Prog, cts.Token); return !cts.IsCancellationRequested; } catch (OperationCanceledException) { return false; } catch (Exception ex) { Kit.Log("작업 실패: " + ex); _cts = null; await Dialogs.Error(null, Nix.Say(ex)); return false; } finally { _cts = null; }
        }
    }
}
