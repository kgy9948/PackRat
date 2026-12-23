// 대화 상자: 앱 창이 있으면 창 안에 덮어 띄우고(타일 창 관리자 · Steam 게임 모드에서도 안전), 없으면 작은 창으로. 모두 await 로 씀.
//   if (await Dialogs.Confirm(this, "지울까요?", "지우기", danger: true)) …
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NowKit.UI
{
    public static class Dialogs
    {
        public sealed class Box : Border
        {
            public readonly StackPanel Body = new() { Spacing = 10 }; readonly WrapPanel _btns = new() { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 8 }; internal readonly TaskCompletionSource<int> Done = new(); internal Action Closer; public int Result { get; private set; } = -1;
            /// <summary>단추를 눌렀을 때 닫아도 되는지 (false 면 그대로)</summary>
            public Func<int, bool> CanClose; public Func<int, Task<bool>> CanCloseAsync; public bool EscCloses = true; public Control FirstFocus; internal TButton Default;
            internal Box(string title, double width)
            {
                Background = T.Notebook ? T.Surface : T.Window; BorderBrush = T.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(14); Width = double.NaN; MaxWidth = width; HorizontalAlignment = HorizontalAlignment.Center; VerticalAlignment = VerticalAlignment.Center; Margin = new Thickness(12); BoxShadow = BoxShadows.Parse("0 12 40 0 #50000000"); AutomationProperties.SetName(this, I18n.T(title ?? Kit.Meta.Title));
                var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Width = double.NaN, MinWidth = Math.Min(width, 280) }; var head = L.Bold(title ?? Kit.Meta.Title, T.Notebook ? 20 : 17); head.FontFamily = T.HeadFont; head.Margin = new Thickness(22, 18, 22, 10); root.Children.Add(head);
                var sc = new ScrollViewer { Content = Body, Padding = new Thickness(22, 0, 22, 4), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; Grid.SetRow(sc, 1); root.Children.Add(sc); _btns.Margin = new Thickness(22, 14, 22, 18); Grid.SetRow(_btns, 2); root.Children.Add(_btns); Child = root; KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle); Focusable = true; FocusAdorner = null;
            }
            protected override Size MeasureOverride(Size a) { var s = base.MeasureOverride(new Size(Math.Min(a.Width, MaxWidth), a.Height)); return new Size(double.IsInfinity(a.Width) ? s.Width : Math.Min(a.Width, MaxWidth), s.Height); }
            public TButton AddButton(string text, int result, BtnKind kind = BtnKind.Normal) { var b = new TButton(text, kind); b.Click += (s, e) => Try(result); bool main = kind is BtnKind.Primary or BtnKind.Danger; if (main) Default ??= b; if (!T.Notebook) { _btns.Children.Add(b); return b; }
                // 클로드 에디션: 다른 동작은 글자로, 주 동작 하나만 채운 단추로 맨 오른쪽에
                if (main && b == Default) { b.Filled = true; b.Kind = kind; _btns.Children.Add(b); } else { if (kind == BtnKind.Normal) b.Kind = BtnKind.Ghost; _btns.Children.Insert(Default != null && _btns.Children.Contains(Default) ? _btns.Children.Count - 1 : _btns.Children.Count, b); } return b; }
            async void Try(int r) { if (r >= 0) { if (CanClose != null && !CanClose(r)) return; if (CanCloseAsync != null) { IsEnabled = false; bool ok; try { ok = await CanCloseAsync(r); } finally { IsEnabled = true; } if (!ok) return; } } Close(r); }
            public void Press(int r) => Try(r);
            public void Close(int r) { if (Done.Task.IsCompleted) return; Result = r; Closer?.Invoke(); Done.TrySetResult(r); }
            protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.Handled) return; if (e.Key == Key.Escape && EscCloses) { e.Handled = true; Close(-1); } else if (e.Key == Key.Enter && Default != null && e.Source is not TButton) { e.Handled = true; Default.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); } }
        }

        static KitWindow Host(Visual owner) => (owner == null ? null : TopLevel.GetTopLevel(owner)) as KitWindow ?? NowApp.Main as KitWindow;
        internal static Task<int> Run(Visual owner, Box b)
        {
            var w = Host(owner); void Focus_() => Dispatcher.UIThread.Post(() => { if (b.FirstFocus != null) b.FirstFocus.Focus(); else if (b.Default != null) b.Default.Focus(); else b.Focus(); }, DispatcherPriority.Loaded);
            if (w != null && w.IsVisible) { var back = w.FocusManager?.GetFocusedElement(); var shade = new Panel { Background = T.Shade, Children = { b } }; w.Overlay.Children.Add(shade); w.Body.IsEnabled = false; b.Closer = () => { w.Overlay.Children.Remove(shade); if (w.Overlay.Children.Count == 0) w.Body.IsEnabled = true; Dispatcher.UIThread.Post(() => (back as InputElement)?.Focus()); }; Focus_(); }
            else
            {
                b.Margin = new Thickness(0); b.BorderThickness = new Thickness(0); b.CornerRadius = new CornerRadius(0); b.BoxShadow = default; var x = new Window { Title = Kit.Meta.Title, Content = b, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, MaxWidth = b.MaxWidth, MaxHeight = 760, Background = T.Window, Icon = NowApp.Icon, WindowStartupLocation = WindowStartupLocation.CenterScreen, FontFamily = NowApp.Font };
                b.Closer = () => { if (x.IsVisible) x.Close(); }; x.Closed += (s, e) => b.Close(-1); x.Show(); Focus_();
            }
            return b.Done.Task;
        }

        static Box Make(string title, string text, string[] buttons, int primary, bool danger, double width, Action<Box> extra)
        {
            var b = new Box(title, width); foreach (var p in (text ?? "").Split("\n\n")) if (p.Length > 0) b.Body.Children.Add(L.Text(p)); extra?.Invoke(b); for (int i = 0; i < buttons.Length; i++) b.AddButton(buttons[i], i, i == primary ? danger ? BtnKind.Danger : BtnKind.Primary : BtnKind.Normal); return b;
        }
        /// <summary>직접 꾸미는 대화 상자 (build 에서 b.Body 에 넣음). 첫 단추가 기본. 닫으면 -1</summary>
        public static Task<int> Custom(Visual owner, string title, string text, string[] buttons, Action<Box> build, double width = 560, bool danger = false) => Run(owner, Make(title, text, buttons, 0, danger, width, build));
        public static Task Info(Visual owner, string text, string title = null) => Run(owner, Make(title, text, new[] { "확인" }, 0, false, 460, null));
        public static Task Error(Visual owner, string text, string title = null) { Kit.Log("오류 창: " + text); return Run(owner, Make(title ?? "오류", text, new[] { "확인" }, 0, false, 480, null)); }
        public static async Task<bool> Confirm(Visual owner, string text, string yes = "확인", string no = "취소", bool danger = false, string title = null) => await Run(owner, Make(title, text, new[] { yes, no }, 0, danger, 460, null)) == 0;
        /// <summary>단추 여러 개 중 고르기 (닫으면 -1)</summary>
        public static Task<int> Choose(Visual owner, string text, params string[] buttons) => Run(owner, Make(null, text, buttons, 0, false, 520, null));
        /// <summary>한 줄 입력 (취소 = null)</summary>
        public static async Task<string> Input(Visual owner, string text, string value = "", string title = null, bool password = false, string hint = null) { var i = new TInput(440, hint, value ?? "", 1, password); int r = await Run(owner, Make(title, text, new[] { "확인", "취소" }, 0, false, 480, b => { b.Body.Children.Add(i); b.FirstFocus = i; i.Enter += () => b.Press(0); i.SelectAll(); })); return r == 0 ? i.Text ?? "" : null; }
        /// <summary>여러 항목 중 하나 (취소 = -1)</summary>
        public static async Task<int> Pick(Visual owner, string text, IList<string> items, int sel = 0, string title = null) { var l = new List<TCheck>(); int r = await Run(owner, Make(title, text, new[] { "확인", "취소" }, 0, false, 480, b => { for (int i = 0; i < items.Count; i++) { var c = new TCheck(items[i], true, "pick") { Checked = i == sel }; l.Add(c); b.Body.Children.Add(c); } })); return r == 0 ? l.FindIndex(c => c.Checked) : -1; }
        /// <summary>터미널에 칠 명령을 보여 주고 복사하게</summary>
        public static async Task Command(Visual owner, string text, string cmd, string title = null) { var m = new Border { Background = T.Input, CornerRadius = new CornerRadius(T.Radius), Padding = new Thickness(12, 9), Child = L.Mono(cmd) }; if (await Run(owner, Make(title, text, new[] { "복사", "닫기" }, 0, false, 560, b => b.Body.Children.Add(m))) == 0) await NowApp.Copy(cmd); }

        /// <summary>오래 걸리는 일을 진행 창과 함께. work(progress(0~1 또는 음수, 글), token). 끝까지 했으면 true (오류는 창으로 알림)</summary>
        public static async Task<bool> Progress(Visual owner, string title, Func<Action<double, string>, CancellationToken, Task> work, bool cancellable = true)
        {
            using var cts = new CancellationTokenSource(); var lbl = L.Text("준비 중…"); var bar = new TProgress { Value = -1 }; var b = Make(title, null, Array.Empty<string>(), 0, false, 480, x => { x.Body.Children.Add(lbl); x.Body.Children.Add(bar); x.EscCloses = false; });
            if (cancellable) { TButton c = null; c = b.AddButton("취소", -2); c.Click += (s, e) => { }; b.CanClose = _ => true; b.Default = null; b.FirstFocus = c; } var show = Run(owner, b); bool ended = false; if (cancellable) _ = show.ContinueWith(t => { if (!ended) cts.Cancel(); }, TaskScheduler.Default);
            Exception err = null; bool ok = false; int busy = 0; double lp = 0; string lm = null;
            void Prog(double p, string m) { lp = p; if (m != null) lm = m; if (Interlocked.Exchange(ref busy, 1) == 1) return; Dispatcher.UIThread.Post(() => { Interlocked.Exchange(ref busy, 0); bar.Value = lp; if (lm != null) lbl.Text = I18n.T(lm); }); }
            try { await work(Prog, cts.Token); ok = !cts.IsCancellationRequested; } catch (OperationCanceledException) { } catch (Exception ex) { err = ex; } ended = true; b.Close(0); if (err != null) { Kit.Log("작업 실패: " + err); await Error(owner, Kit.Why(err)); } return ok;
        }
    }

    /// <summary>파일 고르기 (데스크톱의 고르기 창을 씀. 없으면 경로를 직접 적음). 취소 = null</summary>
    public static class Files
    {
        static Avalonia.Platform.Storage.FilePickerFileType[] Types((string name, string[] pat)[] f) => f?.Select(x => new Avalonia.Platform.Storage.FilePickerFileType(I18n.T(x.name)) { Patterns = x.pat }).ToArray();
        static TopLevel Top(Visual v) => (v == null ? null : TopLevel.GetTopLevel(v)) ?? NowApp.Main;
        static async Task<Avalonia.Platform.Storage.IStorageFolder> Start(Avalonia.Platform.Storage.IStorageProvider p, string dir) { try { return dir != null && System.IO.Directory.Exists(dir) ? await p.TryGetFolderFromPathAsync(new Uri(dir)) : null; } catch (Exception) { return null; } }
        static string PathOf(Avalonia.Platform.Storage.IStorageItem i) => i?.Path is { IsAbsoluteUri: true, IsFile: true } u ? u.LocalPath : null;
        static async Task<T_> Ask<T_>(Func<Task<T_>> native, Func<Task<T_>> typed) { try { return await native(); } catch (Exception ex) { Kit.Log("파일 고르기 창 실패: " + ex.Message); return await typed(); } }
        static async Task<string> Typed(Visual v, string title, string value) => await Dialogs.Input(v, "경로를 적어 주세요.", value ?? Kit.Home, title) is { Length: > 0 } s ? s.StartsWith("~/") ? System.IO.Path.Combine(Kit.Home, s.Substring(2)) : s : null;
        public static Task<string[]> Open(Visual owner, string title, bool many = false, string dir = null, params (string name, string[] pat)[] types) => Ask(async () => { var p = Top(owner).StorageProvider; if (!p.CanOpen) throw new NotSupportedException(); var r = await p.OpenFilePickerAsync(new() { Title = I18n.T(title), AllowMultiple = many, FileTypeFilter = types.Length > 0 ? Types(types) : null, SuggestedStartLocation = await Start(p, dir) }); return r.Count == 0 ? null : r.Select(PathOf).Where(x => x != null).ToArray(); }, async () => await Typed(owner, title, dir) is { } s && System.IO.File.Exists(s) ? new[] { s } : null);
        public static Task<string> Save(Visual owner, string title, string name, string dir = null, params (string name, string[] pat)[] types) => Ask(async () => { var p = Top(owner).StorageProvider; if (!p.CanSave) throw new NotSupportedException(); return PathOf(await p.SaveFilePickerAsync(new() { Title = I18n.T(title), SuggestedFileName = name, FileTypeChoices = types.Length > 0 ? Types(types) : null, SuggestedStartLocation = await Start(p, dir), ShowOverwritePrompt = true })); }, () => Typed(owner, title, System.IO.Path.Combine(dir ?? Kit.Home, name)));
        public static Task<string> Folder(Visual owner, string title, string dir = null) => Ask(async () => { var p = Top(owner).StorageProvider; if (!p.CanPickFolder) throw new NotSupportedException(); var r = await p.OpenFolderPickerAsync(new() { Title = I18n.T(title), SuggestedStartLocation = await Start(p, dir) }); return r.Count == 0 ? null : PathOf(r[0]); }, async () => await Typed(owner, title, dir) is { } s && System.IO.Directory.Exists(s) ? s : null);
    }
}
