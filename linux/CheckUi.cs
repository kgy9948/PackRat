// 검사 페이지 (Windows 판: ../src/CheckUi.cs, 하는 일은 ../src/Check.cs · Sums.cs)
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
    sealed class CheckPage : DockPanel
    {
        readonly KitWindow _w; readonly TList _list = new() { EmptyText = "압축 파일을 찾지 못했습니다." }; readonly SelectableTextBlock _text; readonly TProgress _bar = new(); readonly TextBlock _say = L.Text(""); readonly TButton _pause, _stop, _new, _pw, _save, _copy, _move; readonly WrapPanel _acts = new() { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 8, 0, 0) }; readonly DispatcherTimer _t; readonly Control _empty, _full; readonly TCheck _nested, _gentle; int _seen = -1; string _for; readonly Func<string, Task> _gather, _open;
        public readonly DropZone Zone; static CheckJob J => CheckJob.Now; static bool Nested => Kit.GetBool("check.nested", false); static bool Gentle => Kit.GetBool("check.gentle", false);
        public static void Start(IEnumerable<string> files, string pw = null) { var j = CheckJob.Start(files, Nested, Gentle); if (pw != null) j.Opt.Passwords.Add(pw); }

        public CheckPage(KitWindow w, Func<string, Task> gather, Func<string, Task> open)
        {
            _w = w; _gather = gather; _open = open; _nested = new TCheck("안에 든 압축 파일도") { Checked = Nested }; _nested.CheckedChanged += (s, e) => Kit.Set("check.nested", _nested.Checked ? true : null); _gentle = new TCheck("천천히 (다른 작업 먼저)") { Checked = Gentle }; _gentle.CheckedChanged += (s, e) => Kit.Set("check.gentle", _gentle.Checked ? true : null);
            TButton B(string t, Func<Task> f, BtnKind k = BtnKind.Normal, string icon = null) => new(t, k, icon, () => Do(f)); Task Now(Action a) { a(); return Task.CompletedTask; } var top = L.Row(B("파일 고르기…", PickFiles, BtnKind.Primary, "file"), B("폴더 고르기…", PickFolder, BtnKind.Normal, "folder"), _nested, _gentle); top.Margin = new Thickness(0, 0, 0, 10); SetDock(top, Dock.Top); Children.Add(top);
            Zone = new DropZone("압축 파일이나 폴더를 여기에 놓으세요", "여러 개도, 폴더째도 됩니다 · ZIP · 7z · RAR · tar · gz · xz · zst · ISO · CAB · 나뉜 파일(.001 · .z01 · .part1.rar)", () => Do(PickFiles)) { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 660, MinHeight = 230, Margin = new Thickness(0, 0, 0, 40) }; _empty = Zone;
            _pause = B("잠깐 멈춤", () => Now(() => { J?.Pause(!J.Paused); Tick(true); })); _stop = B("그만", () => Now(() => J?.Stop())); _new = B("새로", () => Now(() => { if (J is { Running: true }) return; CheckJob.Now = null; Tick(true); })); var right = L.Row(_pause, _stop, _new); right.Margin = new Thickness(12, 0, 0, 0); SetDock(right, Dock.Right); var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { right, L.Stack(_say, _bar) } }; SetDock(head, Dock.Top);
            _list.Col("결과", 134).Col("파일", 210).Col("크기", 82, 1).Col("형식", 70).Col("설명", 250); _list.RowActivated += r => { if (r.Tag is CheckRow c && File.Exists(c.Path) && c.State != Health.NotArchive) Do(() => _open(c.Path)); }; Menus.Context(_list, () => Sel is { } c ? new (string, string, Action)[] { ("열기", "external", () => Do(() => _open(c.Path))), ("위치 보기", "folder", () => Kit.Reveal(c.Path)), ("이 파일 다시 검사", "refresh", () => J?.Again(new List<CheckRow> { c })) } : null);
            _text = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, Foreground = T.Text, FontSize = T.FontSize }; var box = new Border { Background = T.Surface, BorderBrush = T.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(T.CardRadius), Child = new ScrollViewer { Padding = new Thickness(12, 10), Content = _text } }; SetDock(_acts, Dock.Bottom); var low = new DockPanel { Children = { _acts, box } };
            _pw = B("암호 넣기…", Password, BtnKind.Primary); _save = B("보고서 저장…", Save); _copy = B("보고서 복사", async () => { if (_w.Clipboard != null) { await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(_w.Clipboard, Check.Report(J.St)); _w.Toast("보고서를 복사했습니다"); } }); _move = B("손상된 것 옮기기…", MoveBad); var foot = L.Row(_pw, _save, _copy, _move); foot.Margin = new Thickness(0, 10, 0, 0); SetDock(foot, Dock.Bottom);
            var g = new Grid { RowDefinitions = new RowDefinitions("5*,10,6*") }; var sp = new GridSplitter { Background = T.Clear, ResizeDirection = GridResizeDirection.Rows }; Grid.SetRow(sp, 1); Grid.SetRow(low, 2); g.RowDefinitions[0].MinHeight = 90; g.RowDefinitions[2].MinHeight = 110; g.Children.Add(_list); g.Children.Add(sp); g.Children.Add(low); _full = new DockPanel { Children = { head, foot, g } }; Children.Add(new Panel { Children = { _empty, _full } });
            _t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) }; _t.Tick += (s, e) => Tick(false); AttachedToVisualTree += (s, e) => { _t.Start(); Tick(true); }; DetachedFromVisualTree += (s, e) => _t.Stop(); Tick(true);
        }
        async void Do(Func<Task> f) { try { await f(); } catch (Exception ex) { Kit.Log("오류: " + ex); await Dialogs.Error(_w, Nix.Say(ex)); } }
        public async Task Go(IList<string> files) { if (J is { Running: true }) { if (!await Dialogs.Confirm(_w, "아직 검사하는 중입니다. 그만두고 새로 시작할까요?", "새로 시작", "계속 검사")) return; J.Stop(); } Start(files); _for = null; Tick(true); }
        async Task PickFiles() { if (await Files.Open(_w, "검사할 압축 파일", true, null, ("압축 파일", Archive.OpenExts.Concat(new[] { ".z01", ".r00", ".002" }).SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToArray()), ("모든 파일", new[] { "*" })) is { Length: > 0 } f) await Go(f); }
        async Task PickFolder() { if (await Files.Folder(_w, "압축 파일이 든 폴더 (아래 폴더까지 찾음)") is { } d) await Go(new[] { d }); }

        static IBrush Ink(CheckRow r) => r.Broken ? T.Danger : r.State == Health.Fine ? T.Good : r.State is Health.Wait or Health.Stopped ? T.SubText : r.State is Health.Busy or Health.Shape ? null : T.Warn;
        static string[] Cells(CheckRow r) => new[] { r.State == Health.Busy ? I18n.F("검사 중 {0}%", (int)(r.Part * 100)) : Check.Word(r.State), Look.Show(r.Name, 200), Kit.Size(r.Size), r.Kind, r.Done ? Check.Line(r) : "" };
        CheckRow Sel => _list.SelectedRows.Select(r => r.Tag as CheckRow).FirstOrDefault(r => r != null);
        void Tick(bool force)
        {
            var j = J; int v = j == null ? -2 : j.Version; if (!force && v == _seen && j is not { Running: true }) return; _seen = v; _full.IsVisible = j != null; _empty.IsVisible = j == null; if (j == null) { _list.SetRows(Array.Empty<TRow>()); return; }
            var rows = j.St.Rows; if (_list.Rows.Count != rows.Count || rows.Count > 0 && _list.Rows[0].Tag is CheckRow f && !rows.Contains(f)) _list.SetRows(rows.Select(r => new TRow(r, Cells(r)) { Fore = Ink(r) })); else { foreach (var row in _list.Rows) { var r = (CheckRow)row.Tag; row.Cells = Cells(r); row.Fore = Ink(r); row.Keys = new IComparable[] { r.Broken ? -1 : (int)r.State, r.Name.ToLowerInvariant(), r.Size, r.Kind, row.Cells[4] }; } _list.RefreshRows(); }
            var st = j.Part ?? j.St; _bar.Value = j.Running ? st.Part : 1; _bar.IsVisible = _pause.IsVisible = _stop.IsVisible = j.Running; _new.IsVisible = !j.Running; _pause.Text = j.Paused ? "계속" : "잠깐 멈춤"; int done = st.Rows.Count(r => r.Done);
            _say.Text = j.Listing ? I18n.T("압축 파일을 찾는 중…") : j.Running ? I18n.F("{0} / {1} · {2}%", done, st.Rows.Count, (int)(st.Part * 100)) + (j.Paused ? " · " + I18n.T("멈춤") : " · " + Kit.Size((long)st.Speed) + "/s" + (st.Left >= 0 && st.Seconds > 1 ? " · " + I18n.F("{0} 남음", Guess.Span(st.Left)) : "")) : rows.Count == 0 ? I18n.T("압축 파일을 찾지 못했습니다.") : I18n.F("{0}개 · {1} · {2}초", rows.Count, Kit.Size(j.St.Total), j.St.Seconds.ToString("0.0")) + " · " + Check.Summary(j.St); _say.Foreground = !j.Running && rows.Any(r => r.Broken) ? T.Danger : T.Text;
            bool over = !j.Running && rows.Any(r => r.Done); _save.IsEnabled = _copy.IsEnabled = over; _move.IsVisible = over && rows.Any(r => r.State is Health.Damaged or Health.Cut); _pw.IsVisible = over && rows.Any(r => r.State == Health.Password); Detail();
        }
        void Detail()
        {
            var r = Sel ?? (J?.Running == false ? J.St.Rows.FirstOrDefault(x => x.Broken) ?? J.St.Rows.FirstOrDefault() : null); string key = r == null ? "" : r.Path + "|" + r.State + "|" + r.Sums.Count + "|" + J?.Running; if (key == _for) return; _for = key; _text.Text = r == null ? I18n.T("줄을 고르면 무엇이 문제인지, 무엇을 하면 되는지 보여 줍니다.") : r.Done ? Check.Detail(r, 200) : r.Path; _acts.Children.Clear(); if (r is not { Done: true } || J?.Running == true) return;
            void A(string t, Func<Task> f, BtnKind k = BtnKind.Normal) => _acts.Children.Add(new TButton(t, k, null, () => Do(f))); if (r.Stash.Count > 0) A("조각으로 되살리기…", () => _gather(r.Stash[0]), BtnKind.Primary); if (r.State is Health.Damaged or Health.Cut || r.Inner.Any(i => i.Broken)) A("온전한 것만 꺼내기…", () => Rescue(r), r.Stash.Count > 0 ? BtnKind.Normal : BtnKind.Primary); if (r.State == Health.Missing) A("다시 검사", () => { J.Again(new List<CheckRow> { r }); return Task.CompletedTask; }, BtnKind.Primary); if (r.Files_.Any(File.Exists)) { A("확인 값 견주기…", () => Paste(r)); A("확인 값 파일 만들기…", MakeSums); A("위치 보기", () => { Kit.Reveal(r.Files_.First(File.Exists)); return Task.CompletedTask; }); }
        }

        // ── 그다음에 할 일 ──
        async Task Rescue(CheckRow r)
        {
            string dir = Check.RescueDir(r); if (!Ops.CanWrite(Path.GetDirectoryName(dir))) { if (await Files.Folder(_w, "꺼낸 파일을 둘 폴더", Kit.Home) is not { } d) return; dir = Zip.Unique(Path.Combine(d, Path.GetFileName(dir))); } OpResult x = null; if (!await Tools.Work(_w, I18n.F("꺼내기: {0}", r.Name), (p, ct) => x = Check.Rescue(r, dir, p, ct)) || x == null) return;
            if (x.Files == 0) { await Dialogs.Info(_w, "온전한 파일이 하나도 없습니다.", "꺼내기"); return; } if (await Dialogs.Choose(_w, I18n.F("온전한 파일 {0}개를 새 폴더에 꺼냈습니다.\n{1}", x.Files.ToString("N0"), KitWindow.Tilde(dir)) + (x.Bad.Count > 0 ? "\n\n" + I18n.F("깨진 {0}개는 넣지 않았습니다.", x.Bad.Count) : ""), "폴더 열기", "닫기") == 0) Kit.Open(dir);
        }
        async Task Password()
        {
            var rows = J.St.Rows.Where(r => r.State == Health.Password).ToList(); string pw = await Dialogs.Input(_w, I18n.F("암호가 필요한 {0}개에 써 볼 암호를 넣으세요. 맞는 파일만 다시 검사합니다. 암호는 저장하지 않습니다.", rows.Count), "", "암호 넣기", true); if (string.IsNullOrEmpty(pw)) return; if (!J.Opt.Passwords.Contains(pw)) J.Opt.Passwords.Insert(0, pw); _for = null; J.Again(rows); Tick(true);
        }
        async Task Save() { if (await Files.Save(_w, "보고서 저장", I18n.T("압축 파일 검사") + " " + DateTime.Now.ToString("yyyy-MM-dd") + ".txt", null, ("글", new[] { "*.txt" }), ("표", new[] { "*.csv" })) is not { } f) return; File.WriteAllText(f, f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? Check.Csv(J.St) : Check.Report(J.St)); _w.Toast("보고서를 저장했습니다"); }
        async Task MoveBad()
        {
            var rows = J.St.Rows.Where(r => r.State is Health.Damaged or Health.Cut).ToList(); if (await Files.Folder(_w, I18n.F("손상된 {0}개를 옮길 폴더. 지우지는 않습니다", rows.Count)) is not { } d) return; var bad = new List<string>(); await Tools.Work(_w, I18n.T("옮기기"), (p, ct) => bad = Check.Move(rows, d)); _for = null; Tick(true); if (bad.Count > 0) await Dialogs.Error(_w, I18n.F("{0}개를 옮기지 못했습니다:\n\n{1}", bad.Count, string.Join("\n", bad.Take(8)))); else _w.Toast(I18n.F("손상된 {0}개를 {1} (으)로 옮겼습니다", rows.Count, KitWindow.Tilde(d)));
        }
        async Task Paste(CheckRow r)
        {
            TInput t = null; int k = await Dialogs.Custom(_w, "확인 값 견주기", "올린 곳에 적힌 SHA-256 · SHA-1 · MD5 · CRC32 값이나, 확인 값 파일의 글을 그대로 붙여 넣으세요.", new[] { "견주기", "취소" }, b => { t = new TInput(510, null, "", 5); b.Body.Children.Add(t); b.Body.Children.Add(L.Text("이름.sha256 · SHA256SUMS · .sfv 가 옆에 있으면 검사할 때 저절로 견줍니다.", true)); }); string text = t?.Text ?? ""; if (k != 0 || text.Trim().Length == 0) return; if (Sums.Parse(text).Count == 0) { await Dialogs.Info(_w, "확인 값을 찾지 못했습니다. CRC32 는 8자, MD5 는 32자, SHA-1 은 40자, SHA-256 은 64자입니다."); return; }
            List<SumHit> h = null; var files = r.Files_.Where(File.Exists).ToList(); if (!await Tools.Work(_w, I18n.T("확인 값 견주기"), (p, ct) => h = Sums.Paste(files, text, p, ct)) || h == null) return; if (h.Count == 0) { await Dialogs.Info(_w, "붙여 넣은 값 가운데 이 파일과 맞거나 이름이 같은 것이 없습니다."); return; } r.Sums.RemoveAll(s => s.From == I18n.T("붙여 넣은 값")); r.Sums.AddRange(h); J.Version++; _for = null; Tick(true); bool ok = h.All(s => s.Same == true); string say = I18n.T(ok ? "똑같습니다. 올린 사람이 만든 그 파일입니다." : "다릅니다. 다운로드가 잘못됐거나 다른 파일입니다.") + "\n\n" + string.Join("\n", h.Select(Sums.Say)); if (ok) await Dialogs.Info(_w, say, "확인 값 견주기"); else await Dialogs.Error(_w, say, "확인 값 견주기");
        }
        async Task MakeSums()
        {
            var rows = _list.SelectedRows.Select(r => r.Tag as CheckRow).Where(r => r != null).ToList(); var files = (rows.Count > 0 ? rows : J.St.Rows).SelectMany(r => r.Files_).Where(File.Exists).ToList(); if (files.Count == 0) return; int k = await Dialogs.Choose(_w, I18n.F("파일 {0}개의 확인 값을 적은 파일을 옆에 만듭니다. 나중에 견주면 한 글자라도 바뀐 것을 알 수 있습니다.", files.Count), "SHA-256", "CRC32 (.sfv)", "MD5", "취소"); if (k is < 0 or > 2) return; string made = null; if (await Tools.Work(_w, I18n.T("확인 값 만들기"), (p, ct) => made = Sums.Write(files, new[] { SumKind.Sha256, SumKind.Crc32, SumKind.Md5 }[k], null, p, ct)) && made != null) _w.Toast(I18n.F("{0} 만듦", Path.GetFileName(made)));
        }
    }
}
