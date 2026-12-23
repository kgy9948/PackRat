// (검수용) 화면 없이 모든 페이지를 그림으로: 빌드할 때 -p:NowShot=true 를 준 것에만 들어감. Windows 에서도 그대로 돎.
//   <앱> --shot <폴더> [--pages a,b] [--dialogs] [--wizard] [--boot] [--scenes 이름|all] [--themes light,dark,light-plus,claude-light,…] [--langs ko,en] [--size 1040x700] [--scale 1] [--home <폴더>]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using NowKit.UI;
#if NOWSHOT
using Avalonia.Headless;
#endif

namespace NowKit
{
    public static class Shot
    {
        public static bool On, Boot;
        /// <summary>앱이 더하는 장면: 이름 → 준비. --scenes 로 고름</summary>
        public static readonly Dictionary<string, Func<KitWindow, Task>> Scenes = new();
#if NOWSHOT
        static string _dir;
        public static int Run(string[] args, Func<Window> make)
        {
            On = true; var a = args.ToList(); _dir = Path.GetFullPath(a[0]); a.RemoveAt(0); Directory.CreateDirectory(_dir); string Opt(string n, string d) => Cli.Opt(a, n, d); string home = Opt("--home", null); bool tmp = home == null; home ??= Path.Combine(Path.GetTempPath(), "nowshot-" + Guid.NewGuid().ToString("N").Substring(0, 8)); foreach (var (k, d) in new[] { ("XDG_CONFIG_HOME", "config"), ("XDG_DATA_HOME", "data"), ("XDG_STATE_HOME", "state"), ("XDG_CACHE_HOME", "cache") }) { Directory.CreateDirectory(Path.Combine(home, d)); Environment.SetEnvironmentVariable(k, Path.Combine(home, d)); } Environment.SetEnvironmentVariable("HOME", home);
            var inv = System.Globalization.CultureInfo.InvariantCulture; string[] langs = Opt("--langs", "ko,en").Split(','), themes = Opt("--themes", "light,dark").Split(','); var size = Opt("--size", "1040x700").Split('x').Select(x => double.Parse(x, inv)).ToArray(); double scale = double.Parse(Opt("--scale", "1"), inv); string pages = Opt("--pages", null), scenes = Opt("--scenes", null); bool dlg = Cli.Flag(a, "--dialogs"), wiz = Cli.Flag(a, "--wizard"), boot = Cli.Flag(a, "--boot"); int code = 0;
            Kit.Set("lang", langs[0]); Kit.Set("theme", themes[0]); AppBuilder.Configure<KitApp>().UseHarfBuzz().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, OverlayPopups = true }).With(NowApp.Fonts()).SetupWithoutStarting();
            var main = new DispatcherFrame(); Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    var w = make(); NowApp.Main = w; w.Width = size[0]; w.Height = size[1]; if (scale != 1) w.SetRenderScaling(scale); w.Show(); await Settle(); var k = w as KitWindow; void Clear() { foreach (var x in k.Overlay.Children.ToList()) if (x is Panel q && q.Children.FirstOrDefault() is Dialogs.Box bx) bx.Close(-1); }
                    if (boot && k != null) await BootStrip(k);
                    foreach (var lang in langs) foreach (var theme in themes)
                        {
                            Kit.Set("lang", lang); Kit.Set("theme", theme); Kit.RequestRebuild(); await Settle(); string pre = lang + "-" + theme + "-"; if (k == null) { Save(w, pre + "main"); continue; }
                            if (scenes == null && !wiz) foreach (var p in pages?.Split(',') ?? k.PageKeys.ToArray()) { k.ShowPage(p); await Settle(); Save(w, pre + p); if (dlg) foreach (var (n, open) in k.DevDialogs(p)) { open(); await Settle(); Save(w, pre + p + "-" + n); Clear(); await Settle(); } }
                            if (scenes != null) foreach (var s in scenes == "all" ? Scenes.Keys.ToArray() : scenes.Split(',')) { await Scenes[s](k); await Settle(); Save(w, pre + s); Clear(); await Settle(); }
                            if (wiz && k.WizardSteps() is { } st) { var l = st.Where(x => x.When?.Invoke() != false).ToList(); for (int i = 0; i < l.Count; i++) { l[i].When = null; _ = Wizard.Run(k, l.Skip(i)); await Settle(); Save(w, pre + "wizard" + (i + 1)); k.Overlay.Children.Clear(); Wizard.Reset(); } k.Body.IsEnabled = true; }
                        }
                    File.WriteAllLines(Path.Combine(_dir, "untranslated.txt"), I18n.Missing.OrderBy(x => x, StringComparer.Ordinal).Select(x => x.Replace("\n", "\\n"))); Console.WriteLine("ok " + _dir + (I18n.Missing.Count > 0 ? "  untranslated: " + I18n.Missing.Count : ""));
                }
                catch (Exception ex) { Console.Error.WriteLine(ex); code = 1; }
                main.Continue = false;
            }); Dispatcher.UIThread.PushFrame(main); if (tmp) try { Directory.Delete(home, true); } catch (IOException) { } return code;
        }
        public static async Task Settle() { for (int i = 0; i < 4; i++) { await Task.Delay(15); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); } }
        public static void Save(TopLevel w, string name) { using var f = w.CaptureRenderedFrame(); f?.Save(Path.Combine(_dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions()); }
        static async Task BootStrip(KitWindow w) { Boot = true; foreach (var at in new[] { 60, 180, 300, 420, 600, 800, 1000, 1150, 1300 }) { var c = new BootCover(w, null) { Ms = at }; w.Top_.Children.Add(c); await Settle(); Save(w, "boot-" + at.ToString("0000")); w.Top_.Children.Remove(c); } Boot = false; }
#else
        public static Task Settle() => Task.CompletedTask; public static void Save(TopLevel w, string name) { }
#endif
    }
}
