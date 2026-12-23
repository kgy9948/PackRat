// 처음 설정: 창 안을 덮는 단계별 안내. 단계마다 건너뛸 수 있고 설정에서 다시 열 수 있음.
//   public override IEnumerable<WizardStep> WizardSteps() => new[] { Wizard.Look(), new WizardStep("저장 폴더", "받은 파일을 둘 곳", p => …), Wizard.System_() };
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NowKit.UI
{
    public sealed class WizardStep
    {
        public string Title, Desc; public Action<StackPanel> Build;
        /// <summary>'다음' 을 눌렀을 때 (건너뛰면 부르지 않음). 문제가 있으면 이유를 돌려줌 (null = 넘어감)</summary>
        public Func<Task<string>> Leave;
        /// <summary>false 면 이 단계를 보이지 않음</summary>
        public Func<bool> When;
        public WizardStep(string title, string desc, Action<StackPanel> build, Func<Task<string>> leave = null) { Title = title; Desc = desc; Build = build; Leave = leave; }
    }

    public static class Wizard
    {
        static bool _open; public static bool IsOpen => _open; internal static void Reset() => _open = false;
        /// <summary>기본 단계: 화면(테마 · 언어 · 부팅 애니메이션)</summary>
        public static WizardStep Look() => new("화면과 언어", "나중에 설정에서 언제든지 바꿀 수 있습니다.", p => p.Children.Add(KitWindow.LookCard(true)));
        /// <summary>기본 단계: 앱 메뉴 등록 · 자동 실행 · 업데이트 확인 (할 것이 없으면 건너뜀)</summary>
        /// <param name="menu">앱 메뉴 등록을 다른 단계에서 다루면 false</param>
        public static WizardStep System_(bool menu = true) => new("이 컴퓨터에서 쓰기", "켜지 않아도 앱은 그대로 쓸 수 있습니다.", p =>
        {
            var c = new TCard(); if (menu && SelfMenu.Useful) { var m = new TCheck("앱 메뉴에 등록하고 터미널 명령으로 쓰기") { Checked = SelfMenu.Added }; m.CheckedChanged += (s, e) => { try { if (m.Checked) SelfMenu.Add(); else SelfMenu.Remove(); } catch (Exception ex) { Kit.Log("메뉴 등록 실패: " + ex.Message); } }; c.Full(m); }
            if (Kit.Meta.CanAutostart) { var a = new TCheck(I18n.F("로그인하면 {0} 자동 실행", Kit.Meta.Title)) { Checked = Autostart.On }; a.CheckedChanged += (s, e) => { try { Autostart.Set(a.Checked); } catch (Exception ex) { Kit.Log("자동 실행 실패: " + ex.Message); } }; c.Full(a); }
            if (Kit.Meta.SelfUpdate) { var u = new TCheck("새 버전을 하루 한 번 확인") { Checked = Updater.AutoCheck }; u.CheckedChanged += (s, e) => Kit.Set("update.auto", u.Checked); c.Full(u); } p.Children.Add(c);
        }) { When = () => menu && SelfMenu.Useful || Kit.Meta.CanAutostart || Kit.Meta.SelfUpdate };

        public static async Task Run(KitWindow w, IEnumerable<WizardStep> steps)
        {
            var l = steps.Where(s => s.When?.Invoke() != false).ToList(); if (l.Count == 0 || _open) return; _open = true; Kit.Set("wizard.done", false); var done = new TaskCompletionSource<bool>(); int i = 0;
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center }; var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch }; var err = L.Color_("", T.Danger); err.IsVisible = false; TButton back = null, skip = null, next = null;
            var bar = new DockPanel { Margin = new Thickness(0, 14, 0, 0) }; var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), MaxWidth = 640, Margin = new Thickness(20, 22) };
            async Task Go(int d) { err.IsVisible = false; if (d == 1 && l[i].Leave != null) { root.IsEnabled = false; string why; try { why = await l[i].Leave(); } catch (Exception ex) { why = Kit.Why(ex); } root.IsEnabled = true; if (why != null) { err.Text = I18n.T(why); err.IsVisible = true; return; } } i += d < 0 ? -1 : 1; if (i >= l.Count) { done.TrySetResult(true); return; } i = Math.Max(0, i); Show(); }
            void Show()
            {
                var s = l[i]; dots.Children.Clear(); for (int k = 0; k < l.Count; k++) dots.Children.Add(new Border { Width = k == i ? 22 : 8, Height = 8, CornerRadius = new CornerRadius(4), Background = k == i ? T.Accent : T.Border });
                var p = new StackPanel { Spacing = 12 }; if (i == 0) p.Children.Add(new Image { Source = NowApp.Logo, Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) }); var h = L.Bold(s.Title, 22); h.FontFamily = T.HeadFont; p.Children.Add(h); if (s.Desc != null) p.Children.Add(L.Text(s.Desc, true)); s.Build(p); host.Content = new ScrollViewer { Content = p, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 10, 4, 0) };
                back.Text = "이전"; back.IsVisible = i > 0; skip.Text = "건너뛰기"; skip.IsVisible = i < l.Count - 1; next.Text = i == l.Count - 1 ? "시작하기" : "다음"; Dispatcher.UIThread.Post(() => next.Focus(), DispatcherPriority.Loaded);
            }
            back = new TButton("이전", BtnKind.Ghost, "back", () => _ = Go(-1)); skip = new TButton("건너뛰기", BtnKind.Ghost, null, () => _ = Go(2)); next = new TButton("다음", BtnKind.Primary, null, () => _ = Go(1)); var right = L.Row(skip, next); DockPanel.SetDock(right, Dock.Right); bar.Children.Add(right); bar.Children.Add(back);
            Grid.SetRow(host, 1); Grid.SetRow(err, 2); Grid.SetRow(bar, 3); root.Children.Add(dots); root.Children.Add(host); root.Children.Add(err); root.Children.Add(bar); var cover = new Border { Background = T.Window, Child = root }; KeyboardNavigation.SetTabNavigation(cover, KeyboardNavigationMode.Cycle); w.Overlay.Children.Add(cover); w.Body.IsEnabled = false;
            void Re() => Dispatcher.UIThread.Post(() => { if (_open && !done.Task.IsCompleted) Show(); }); Kit.RebuildRequested += Re; Show();
            try { await done.Task; } finally { Kit.RebuildRequested -= Re; _open = false; w.Overlay.Children.Remove(cover); w.Body.IsEnabled = w.Overlay.Children.Count == 0; Kit.Set("wizard.done", true); w.RefreshPage(); }
        }
    }
}
