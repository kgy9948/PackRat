// 앱 시작: 인자 → 명령줄이면 명령만, 아니면 한 번만 켜지게 확인하고 창. Program.Main 은 이 한 줄이면 됨:
//   return NowApp.Run(args, new AppMeta { … }, () => new MainWindow(), CliMain);
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using NowKit.UI;

namespace NowKit
{
    public static class NowApp
    {
        static Func<Window> _make; static IClassicDesktopStyleApplicationLifetime _life; public static Window Main { get; internal set; }
        /// <summary>화면 글꼴 · 명조 글꼴 (없으면 null)</summary>
        public static FontFamily Font { get; private set; } = FontFamily.Default; public static FontFamily Serif { get; private set; }
        /// <summary>설정 파일이 없던 첫 실행이거나 처음 설정을 끝내지 않음</summary>
        public static bool FirstRun { get; private set; } public static bool Minimized { get; private set; }
        /// <summary>창으로 켰을 때의 인자 (파일 경로 등. 킷의 인자는 뺌)</summary>
        public static string[] Args { get; private set; } = Array.Empty<string>();
        /// <summary>한 번만 켜지게 할지 (여러 창이 필요한 문서 앱은 false)</summary>
        public static bool Single = true;
        /// <summary>창보다 먼저 거치는 확인 (비밀번호 창 등). false 면 끝냄</summary>
        public static Func<Task<bool>> Gate;

        static Bitmap _logo; public static Bitmap Logo { get { if (_logo == null) { var b = DesktopEntry.AppIcon(); if (b != null) _logo = new Bitmap(new MemoryStream(b)); } return _logo; } }
        public static WindowIcon Icon => Logo == null ? null : _icon ??= new WindowIcon(Logo); static WindowIcon _icon;

        /// <param name="cli">명령줄 처리 (명령, 나머지) → 종료 코드. null 이면 모르는 명령. 첫 인자가 '-' 로 시작하지 않고 파일 · 주소가 아니면 명령으로 봄</param>
        public static int Run(string[] args, AppMeta meta, Func<Window> make, Func<string, List<string>, int?> cli = null, Action help = null)
        {
            Kit.Meta = meta; _make = make; AppDomain.CurrentDomain.UnhandledException += (s, e) => Kit.Log("치명적 오류: " + e.ExceptionObject); TaskScheduler.UnobservedTaskException += (s, e) => { Kit.Log("작업 오류: " + e.Exception.GetBaseException()); e.SetObserved(); };
#if NOWSHOT
            if (args.Length > 0 && args[0] == "--shot") return Shot.Run(args.Skip(1).ToArray(), make);
#endif
            if (IsCommand(args)) return Command(args, cli, help);
            if (!OperatingSystem.IsWindows() && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                I18n.Init(Kit.Get("lang", "auto")); bool way = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")); Console.Error.WriteLine(I18n.Tx(way ? "XWayland 가 필요합니다 (DISPLAY 가 비어 있습니다). 배포판의 xwayland 꾸러미를 설치하고 다시 로그인하세요." : "화면이 없습니다 (DISPLAY 가 비어 있습니다).", way ? "XWayland is required (DISPLAY is empty). Install your distribution's xwayland package and log in again." : "No display (DISPLAY is empty).") + (meta.Cli ? "\n" + I18n.Tx("명령줄로 쓰려면: ", "For command line use: ") + meta.Cmd + " help" : "")); return 1;
            }
            Args = args.Where(a => a is not ("--minimized" or "--software")).ToArray(); Minimized = args.Contains("--minimized"); if (Single && !SingleInstance.Acquire(Args)) return 0;
            FirstRun = Kit.FirstTime || !Kit.GetBool("wizard.done", true); if (Kit.Get("ui.scale") is { Length: > 0 } sc) Environment.SetEnvironmentVariable("AVALONIA_GLOBAL_SCALE_FACTOR", sc); if (meta.CanAutostart) Autostart.Heal(); System.Threading.Tasks.Task.Run(() => { DesktopEntry.RepairIcons(); SelfMenu.Heal(); });; InputMethod.Pick();
            try
            {
                bool soft = args.Contains("--software") || Environment.GetEnvironmentVariable("NOW_SOFTWARE") == "1"; var x = new X11PlatformOptions { EnableIme = true, EnableSessionManagement = false, WmClass = meta.Cmd, UseDBusMenu = false }; if (soft) x.RenderingMode = new[] { X11RenderingMode.Software };
                return AppBuilder.Configure<KitApp>().UseHarfBuzz().UseX11().UseSkia().With(x).With(Fonts()).StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { Kit.Log("멈춤: " + ex); Console.Error.WriteLine(ex.GetBaseException().Message); return 1; }
            finally { SingleInstance.Release(); }
        }
        static bool IsCommand(string[] a) { if (!Kit.Meta.Cli || a.Length == 0) return false; string f = a[0]; if (f is "--help" or "-h" or "--version" or "--json") return true; return !f.StartsWith('-') && !f.Contains("://") && !f.StartsWith("file:") && !(f.Contains('/') || f.Contains('.')); }   // 지금 폴더에 같은 이름의 파일이 있어도 명령이 먼저 (그 파일을 열려면 ./이름)
        static int Command(string[] args, Func<string, List<string>, int?> cli, Action help)
        {
            I18n.Init(Kit.Get("lang", "auto")); Cli.Begin(); var a = Cli.Parse(args); string cmd = a.Count > 0 ? a[0].ToLowerInvariant() : "help"; if (a.Count > 0) a.RemoveAt(0);
            void Help() { if (help != null) help(); else Cli.Out(Kit.Meta.Title + " " + Kit.VersionText + " — " + (I18n.En ? Kit.Meta.DescEn : Kit.Meta.DescKo)); foreach (var (u, d) in Cli.CommonHelp) if ((Kit.Meta.CanAutostart || !u.StartsWith("autostart")) && (Kit.Meta.SelfUpdate || !u.StartsWith("self-update"))) { Cli.Out("  " + u); Cli.Out("      " + I18n.T(d)); } }
            if (cmd is "help" or "--help" or "-h") { Help(); return 0; }
            try { int? r = cli?.Invoke(cmd, a) ?? Cli.Common(cmd, a); if (r != null) return r.Value; Cli.Err(I18n.F("알 수 없는 명령: {0}", cmd)); Help(); return 2; }
            catch (OperationCanceledException) { Cli.ProgressEnd(); Cli.Err("취소했습니다"); return 130; } catch (Exception ex) { Cli.ProgressEnd(); Kit.Log("명령 실패: " + ex); Cli.Err(Kit.Why(ex)); return 1; }
        }

        /// <summary>한글이 고르게 보이는 글꼴부터. 한글 글꼴이 하나도 없으면 영어 화면으로 켜고 알림</summary>
        internal static FontManagerOptions Fonts()
        {
            var have = SkiaSharp.SKFontManager.Default.FontFamilies.ToHashSet(StringComparer.OrdinalIgnoreCase); string Pick(params string[] l) => l.FirstOrDefault(have.Contains); FontFamily F(string n) => n == null ? null : new FontFamily(n);
            string k = Pick("Pretendard Variable", "Pretendard", "Noto Sans CJK KR", "Noto Sans KR", "Source Han Sans KR", "Spoqa Han Sans Neo", "NanumBarunGothic", "NanumGothic", "Nanum Gothic", "Malgun Gothic", "UnDotum", "Baekmuk Dotum"), e = Pick("Inter", "Ubuntu", "Cantarell", "Noto Sans", "Open Sans", "DejaVu Sans", "Liberation Sans", "Segoe UI");
            Serif = F(Pick("Noto Serif CJK KR", "Noto Serif KR", "Source Han Serif KR", "Nanum Myeongjo", "NanumMyeongjo", "UnBatang", "Baekmuk Batang", "Batang")); NoKoreanFont = k == null && SkiaSharp.SKFontManager.Default.MatchCharacter('가') == null; string f = k ?? e ?? have.FirstOrDefault() ?? "sans-serif"; Font = F(f); return new FontManagerOptions { DefaultFamilyName = f, FontFallbacks = new[] { k, e }.Where(x => x != null && x != f).Select(x => new FontFallback { FontFamily = F(x) }).ToArray() };
        }
        /// <summary>마지막으로 다시 실행된 때 데스크톱이 준 표 (다른 창을 앞으로 가져올 때 X11Help.Front 에)</summary>
        public static string LastStart { get; private set; }
        public static bool NoKoreanFont { get; private set; }

        public static void ShowMain() { if (Main == null) return; Main.Show(); if (Main.WindowState == WindowState.Minimized) Main.WindowState = WindowState.Normal; Main.Activate(); }
        public static void Exit() { Tray.Hide(); Dispatcher.UIThread.Post(() => _life?.Shutdown()); }
        public static void Restart() { Kit.RelaunchAfterExit(Kit.LaunchPath, Main is { IsVisible: false } ? new[] { "--minimized" } : Array.Empty<string>()); if (Main is KitWindow k) k.QuitForUpdate(); else Exit(); }
        public static async Task Copy(string s) { if (Shot.On) return; try { var c = Main?.Clipboard; if (c != null) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, s); } catch (Exception ex) { Kit.Log("복사 실패: " + ex.Message); } }
        public static void Oops(Exception ex) { Kit.Log("오류: " + ex); _ = Dialogs.Error(Main, I18n.T("예상하지 못한 오류가 났습니다.") + "\n\n" + Kit.Why(ex)); }
        /// <summary>오픈소스 고지 (빌드할 때 넣은 THIRD-PARTY.txt)</summary>
        public static Task ShowNotices(Visual owner) { using var s = typeof(NowApp).Assembly.GetManifestResourceStream("THIRD-PARTY.txt"); string t = s == null ? "" : new StreamReader(s, Encoding.UTF8).ReadToEnd(); return Dialogs.Custom(owner, "오픈소스 고지", null, new[] { "닫기" }, b => { var m = L.Mono(t); m.FontSize = 12; b.Body.Children.Add(m); }, 720); }

        internal static void Start(IApplicationLifetime l)
        {
            if (l is not IClassicDesktopStyleApplicationLifetime d) return; _life = d; Dispatcher.UIThread.UnhandledException += (s, e) => { e.Handled = true; Oops(e.Exception); }; Updater.HiddenNow = () => Main is { IsVisible: false }; Kit.OpenFailed = t => Dispatcher.UIThread.Post(() => _ = Dialogs.Command(Main, "열 프로그램(xdg-open)을 찾지 못했습니다. 아래 주소를 직접 열어 주세요.", t));
            Support.Screens = () => Main == null ? "" : string.Join(", ", Main.Screens.All.Select(x => x.Bounds.Width + "x" + x.Bounds.Height + " @" + x.Scaling.ToString("0.##")));
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    if (Gate != null && !await Gate()) { d.Shutdown(); return; } Main = _make(); d.MainWindow = Main; Main.Closed += (s, e) => { Tray.Hide(); d.Shutdown(); }; bool tray = (Main as KitWindow)?.HideOnClose == true && (Minimized ? await Tray.Wait() : Tray.Available); if (Minimized && !tray) { Main.WindowState = WindowState.Minimized; X11Help.Iconic(Main); } if (!(Minimized && tray)) Main.Show();
                    if (Single) SingleInstance.Listen((cwd, a, start) => Dispatcher.UIThread.Post(() => { LastStart = start; if ((Main as KitWindow)?.FrontFor(a) != false) { ShowMain(); X11Help.Front(Main, start); } (Main as KitWindow)?.OnSecondInstance(cwd, a); })); X11Help.Done(SingleInstance.StartId); _ = Task.Run(Updater.Sweep); if (Kit.Meta.OldNames.Length > 0) _ = Task.Run(TakeOver.Entries); if (NoKoreanFont && Main is KitWindow k && !I18n.En) k.Banner("No Korean font found. Install fonts-noto-cjk (or noto-fonts-cjk) and restart.");
                }
                catch (Exception ex) { Kit.Log("창 만들기 실패: " + ex); Console.Error.WriteLine(ex.GetBaseException().Message); d.Shutdown(1); }
            });
        }
    }

    public sealed class KitApp : Application
    {
        public override void Initialize()
        {
            Name = Kit.Meta.Title; I18n.Init(NowApp.NoKoreanFont && Kit.Get("lang", "auto") == "auto" ? "en" : Kit.Get("lang", "auto")); var c = T.From(Kit.Meta.Brand); var f = new FluentTheme(); f.Palettes[Avalonia.Styling.ThemeVariant.Light] = new ColorPaletteResources { Accent = c }; f.Palettes[Avalonia.Styling.ThemeVariant.Dark] = new ColorPaletteResources { Accent = Kit.Meta.BrandDark.IsEmpty ? c : T.From(Kit.Meta.BrandDark) }; Styles.Add(f); T.Resources(Resources); ThemeUi.Register(); SystemTheme.Init(); T.Apply();
        }
        public override void OnFrameworkInitializationCompleted() { NowApp.Start(ApplicationLifetime); base.OnFrameworkInitializationCompleted(); }
    }
}
