// 압축 세기 고르기 · 성능 테스트 창 (Windows 판: ../src/PackUi.cs, 값은 ../src/Preset.cs · Bench.cs)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NowKit;
using NowKit.UI;
using Path = System.IO.Path;

namespace ZipNow
{
    /// <summary>세기 하나를 나타내는 카드 (라디오처럼 하나만 고름)</summary>
    sealed class PresetCard : Button
    {
        protected override Type StyleKeyOverride => typeof(PresetCard); public readonly Preset Kind; readonly Border _b; readonly TextBlock _size = L.Bold(""), _time = L.Text("", true), _why; bool _on; public bool On { get => _on; set { _on = value; Paint(); } } public string Time => _time.Text;
        public PresetCard(Preset k, Action pick) { Kind = k; _why = L.Text(Presets.Say(k), true); _b = new Border { CornerRadius = new CornerRadius(T.CardRadius), BorderThickness = new Thickness(2), Padding = new Thickness(13, 11), Child = new StackPanel { Spacing = 3, Children = { L.Bold(Presets.Name(k), 17), _size, _time, _why } } }; Cursor = new Cursor(StandardCursorType.Hand); HorizontalAlignment = HorizontalAlignment.Stretch; VerticalAlignment = VerticalAlignment.Stretch; Click += (s, e) => pick(); Avalonia.Automation.AutomationProperties.SetName(this, Presets.Name(k)); Template = new Avalonia.Controls.Templates.FuncControlTemplate<PresetCard>((o, s) => new Panel { Background = T.Clear, Children = { _b } }); PropertyChanged += (s, e) => { if (e.Property == IsPointerOverProperty || e.Property == IsFocusedProperty) Paint(); }; Paint(); }
        public void Set(string size, string time, string why) { _size.Text = size; _time.Text = time; _why.Text = string.IsNullOrEmpty(why) ? Presets.Say(Kind) : why; }
        void Paint() { _b.BorderBrush = _on || IsFocused ? T.Accent : T.Border; _b.Background = _on ? T.AccentSoft : IsPointerOver ? T.Hover : T.Surface; }
    }
    sealed class PackChoice { public string Ext; public Preset Kind; public int Level; }

    static class PackUi
    {
        static readonly string[] LevelNames = { "저장", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        public static bool Ask { get => Kit.GetBool("compress.ask", true); set => Kit.Set("compress.ask", value ? null : false); } public static bool AskMenu { get => Kit.GetBool("compress.ask.menu", false); set => Kit.Set("compress.ask.menu", value ? true : null); }
        /// <summary>'자세히': 고른 세기가 정한 값. 바꾸면 '직접 고름'</summary>
        public static (Control box, Action show) Details(Func<string> ext, Func<Preset> kind, Func<int> level, Action<int> own)
        {
            var c = new TCombo(150, LevelNames.Cast<object>().ToArray()); var say = L.Text("", true); bool busy = false; c.SelectedIndexChanged += (s, e) => { if (!busy && c.SelectedIndex >= 0) own(c.SelectedIndex); }; void Show() { busy = true; var p = Presets.Of(kind(), ext(), level()); c.SelectedIndex = Math.Clamp(p.Level, 0, 9); busy = false; say.Text = Say(p, ext(), kind()); } Show(); return (L.Stack(L.Row(L.Text("단계"), c, L.Text("0 은 묶기만, 9 는 가장 세게. 바꾸면 '직접 고름' 이 됩니다", true)), say), Show);
        }
        public static string Say(Plan p, string ext, Preset kind)
        {
            var l = new List<string>(); if (kind == Preset.Auto) l.Add(I18n.T(ext == ".zip" ? "파일마다: 이미 압축된 것은 저장, 글은 세게, 나머지는 보통" : "내용을 보고 1~7 사이에서 고름")); if (ext == ".zip") l.Add(I18n.T(p.Level == 0 ? "묶기만" : p.Level <= 2 ? "deflate 빠르게" : p.Kind == Preset.Auto || p.Level <= 6 ? "보통 deflate" : "deflate 를 가장 작게 (어디서나 열림)")); else if (ext == ".7z") l.Add(p.Level == 0 ? I18n.T("묶기만") : I18n.F("LZMA2 · 사전 {0} · 조각 {1}", Kit.Size((p.Level <= 1 ? 1L : p.Level == 2 ? 2 : p.Level <= 4 ? 4 : p.Level <= 6 ? 8 : p.Level == 7 ? 16 : p.Level == 8 ? 32 : 64) << 20), Kit.Size(p.Seg))); else if (ext == ".tar.zst") l.Add(I18n.F("zstd {0}단계", p.Zstd > 0 ? p.Zstd : p.Level <= 1 ? 1 : p.Level >= 9 ? 19 : p.Level * 2) + (p.Long ? " · " + I18n.T("멀리 떨어진 같은 내용까지") : ""));
            int th = ext is ".7z" or ".tar.xz" ? p.Lzma : ext == ".tar.zst" ? p.Zs : ext == ".tar" ? 1 : p.Cores; l.Add(I18n.F("코어 {0}개", th)); if (ext is ".7z" or ".tar.xz") l.Add(I18n.F("메모리 {0} 까지", Kit.Size(th * Plan.Memory(p.Level, p.Seg)))); return string.Join(" · ", l);
        }

        /// <summary>시작하기 전에: 세 가지를 나란히 놓고 크기 · 시간을 어림해 보여 줌. 그만두면 null</summary>
        public static async Task<PackChoice> Choose(Visual owner, IList<string> files, string ext, Preset kind, int level, Guess.Result demo = null)
        {
            Task work = null; var fm = Tar.Formats(); var pick = new PackChoice { Ext = fm.Any(f => f.ext == ext) ? ext : ".zip", Kind = kind, Level = level }; using var cts = new CancellationTokenSource(); var excl = Excl.Parse(Ops.ExcludeText); TCheck skip = null;
            int k = await Dialogs.Custom(owner, "압축", files.Count == 1 ? Look.Show(KitWindow.Tilde(files[0]), 90) : I18n.F("{0}개 항목 · {1}", files.Count, Look.Show(KitWindow.Tilde(Path.GetDirectoryName(files[0]) ?? ""), 70)), new[] { "압축하기", "취소" }, b =>
            {
                var fc = new TCombo(190, fm.Select(x => (object)x.name).ToArray()) { SelectedIndex = Math.Max(0, fm.FindIndex(x => x.ext == pick.Ext)) }; var total = L.Text("크기를 재는 중…", true); b.Body.Children.Add(L.Row(L.Text("형식"), fc, total)); var l = new List<PresetCard>(); Action show = null; var own = L.Text("", true); void Mark() { foreach (var c in l) c.On = c.Kind == pick.Kind; own.Text = pick.Kind == Preset.Own ? I18n.F("직접 고름: {0}단계", pick.Level) : ""; own.IsVisible = pick.Kind == Preset.Own; show?.Invoke(); }
                foreach (var p in Presets.Three) { var q = p; l.Add(new PresetCard(p, () => { pick.Kind = q; Mark(); })); } b.Body.Children.Add(new TGrid(190, l.ToArray())); var (det, sh) = Details(() => pick.Ext, () => pick.Kind, () => pick.Level, v => { pick.Kind = Preset.Own; pick.Level = v; Mark(); }); show = sh; det.IsVisible = pick.Kind == Preset.Own; var more = new TCheck("자세히") { Checked = det.IsVisible }; more.CheckedChanged += (s, e) => det.IsVisible = more.Checked; b.Body.Children.Add(more); b.Body.Children.Add(det); b.Body.Children.Add(own); b.Body.Children.Add(skip = new TCheck(owner == null ? "다음부터 묻지 않고 바로 (설정에서 다시 켤 수 있음)" : "다음부터 묻지 않고 이대로 바로"));
                void Put(Guess.Row r, Guess.Result res) { l.First(x => x.Kind == r.Kind).Set(I18n.F("약 {0}", Kit.Size(r.Size)) + " (" + Math.Min(999, r.Size * 100 / Math.Max(1, res.Bytes)) + "%)", Guess.Span(r.Seconds), r.Why); total.Text = I18n.F("파일 {0}개 · {1}", res.Files.ToString("N0"), Kit.Size(res.Bytes)) + (res.Whole ? "" : " · " + I18n.T("일부를 압축해 보고 어림")); }
                CancellationTokenSource now = null; void Measure()
                {
                    now?.Cancel(); foreach (var c in l) c.Set(I18n.T("재는 중…"), "", ""); if (demo != null) { foreach (var r in demo.Rows) Put(r, demo); return; } if (pick.Ext == ".rar") { foreach (var c in l) c.Set("", "", ""); total.Text = ""; return; } var mine = now = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); string x = pick.Ext; void Ui(Action a) => Dispatcher.UIThread.Post(() => { if (!mine.IsCancellationRequested) a(); });
                    work = Task.Run(() => { try { var res = Guess.Three(files, x, excl, null, (r, got) => Ui(() => Put(r, got)), mine.Token); if (res.Rows.Count == 0) Ui(() => { foreach (var c in l) c.Set("", "", ""); total.Text = I18n.T("압축할 내용이 없습니다."); }); } catch (OperationCanceledException) { } catch (Exception ex) when (ex is not OutOfMemoryException) { Kit.Log("미리 재 보기 실패: " + ex.Message); Ui(() => { foreach (var c in l) if (string.IsNullOrEmpty(c.Time)) c.Set("", "", ""); total.Text = ""; }); } });
                }
                fc.SelectedIndexChanged += (s, e) => { if (fc.SelectedIndex < 0) return; pick.Ext = fm[fc.SelectedIndex].ext; show?.Invoke(); Measure(); }; Mark(); Measure();
            }, 760); cts.Cancel(); if (work != null) await Task.WhenAny(work, Task.Delay(5000)); if (k != 0) return null; if (skip.Checked) { if (owner == null) AskMenu = false; else Ask = false; } return pick;
        }

        // ── 성능 테스트 ──
        static BenchResult _last;
        public static async Task Bench_(Visual owner, BenchResult demo = null)
        {
            var cts = new CancellationTokenSource(); bool running = false, closed = false; CheckOptions gate = null; var res = demo ?? _last; string[] own = null; await Dialogs.Custom(owner, "성능 테스트", "형식과 세기마다 이 PC 가 얼마나 빨리, 얼마나 작게 압축하는지 재 봅니다. 결과는 '자동' 이 시간을 어림할 때도 씁니다.", new[] { "닫기" }, b =>
            {
                var len = new TSegment("짧게 (15초쯤)", "꼼꼼히 (1분쯤)"); var what = L.Text("", true); void What() => what.Text = own == null ? I18n.T("지어낸 자료로 잽니다 (글 · 소스 · 표 50%, 프로그램 20%, 줄지 않는 것 30%)") : I18n.F("고른 것 {0}개로 잽니다: {1}", own.Length, Look.Show(Path.GetFileName(own[0]), 40)); What(); async void Pick(bool folder) { var f = folder ? await Files.Folder(owner, "재 볼 폴더") is { } d ? new[] { d } : null : await Files.Open(owner, "재 볼 파일", true); if (f?.Length > 0) { own = f; What(); } }
                TButton files = null, go = null, pause = null, copy = null, save = null; files = new TButton("내 파일로…", BtnKind.Normal, null, () => Menus.Show(files, ("파일…", "file", () => Pick(false)), ("폴더…", "folder", () => Pick(true)), ("지어낸 자료", "refresh", () => { own = null; What(); }))); var bar = new TProgress(); var say = L.Text("", true); var best = L.Text(""); var list = new TList { Height = 330 }; list.Col("형식", 80).Col("세기", 100).Col("압축", 100, 1).Col("풀기", 100, 1).Col("크기", 74, 1).Col("코어", 60, 1).Col("메모리", 90, 1); list.SetRowHeight(26);
                void Show() { list.SetRows((res?.Rows ?? new List<BenchRow>()).ToList().Select(r => new TRow(r, Bench.Cells(r)) { Fore = r == res?.Fair && !running ? T.Good : null }.K(r.Name, (int)r.Kind, r.Pack, r.Unpack, r.Percent, r.Cores, r.Memory))); copy.IsEnabled = save.IsEnabled = !running && res?.Rows.Count > 0; go.Text = running ? "그만" : "시작"; pause.IsEnabled = running; files.IsEnabled = len.IsEnabled = !running; bar.IsVisible = running; best.Text = running || !(res?.Rows.Count > 0) ? "" : string.Join("\n", new[] { Bench.Best(res) }.Concat(Bench.Warn(res))); }
                async void Go()
                {
                    if (running) { cts.Cancel(); gate?.Pause(false); return; } double busy = await Task.Run(() => Machine.Busy(300)); var w = new List<string>(); if (busy > .35) w.Add(I18n.F("지금 PC 가 바쁩니다 (프로세서 {0}%).", (int)(busy * 100))); if (Machine.OnBattery) w.Add(I18n.T("배터리로 돌고 있습니다.")); if (w.Count > 0 && !await Dialogs.Confirm(owner, string.Join(" ", w) + " " + I18n.T("실제보다 느리게 나올 수 있습니다. 그래도 잴까요?"), "재기", "나중에")) return; cts = new CancellationTokenSource(); gate = new CheckOptions(); running = true; res = new BenchResult(); bool big = len.SelectedIndex == 1; var ct = cts.Token; var g = gate; var mine = own; bar.Value = 0; Show(); Interlocked.Increment(ref Ops.Busy); BenchResult got = null; string err = null;
                    try { got = await Task.Run(() => Bench.Run(big, mine, g, (p, m, row) => Dispatcher.UIThread.Post(() => { if (closed || !running) return; bar.Value = p; say.Text = I18n.T(m); if (row != null) { res.Rows.Add(row); Show(); } }), ct)); } catch (OperationCanceledException) { } catch (Exception ex) { err = Nix.Say(ex); Kit.Log("성능 테스트 실패: " + ex); } finally { Interlocked.Decrement(ref Ops.Busy); } running = false; pause.Text = "잠깐 멈춤"; say.Text = err != null ? I18n.T(err) : got == null ? I18n.T("그만뒀습니다. 임시 자료는 지웠습니다.") : I18n.F("{0}초 걸렸습니다. 임시 자료는 지웠습니다.", got.Seconds.ToString("0")); if (got != null) { _last = res = got; if (!got.Own) Bench.Keep(got); } if (!closed) Show();
                }
                go = new TButton("시작", BtnKind.Primary, null, Go); pause = new TButton("잠깐 멈춤", BtnKind.Normal, null, () => { bool on = gate != null && gate.Go.IsSet; gate?.Pause(on); pause.Text = on ? "계속" : "잠깐 멈춤"; }); copy = new TButton("표 복사", BtnKind.Normal, null, async () => { if (TopLevel.GetTopLevel(b)?.Clipboard is { } c) { await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(c, Bench.Text(res)); say.Text = I18n.T("표를 복사했습니다"); } }); save = new TButton("저장…", BtnKind.Normal, null, async () => { if (await Files.Save(owner, "PackRat 성능 테스트", I18n.T("PackRat 성능 테스트") + ".txt", null, ("글", new[] { "*.txt" }), ("표", new[] { "*.csv" })) is { } f) try { File.WriteAllText(f, f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Bench.Csv(res) : Bench.Text(res)); say.Text = I18n.T("저장했습니다"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { await Dialogs.Error(owner, Nix.Say(ex)); } });
                foreach (var c in new Control[] { L.Row(len, files), what, L.Row(go, pause, copy, save), say, bar, list, best }) b.Body.Children.Add(c); Show();
            }, 820); closed = true; cts.Cancel(); gate?.Pause(false);
        }
    }
}
