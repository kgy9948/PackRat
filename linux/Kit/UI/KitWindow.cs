// Now 앱 공용 메인 창: 왼쪽 메뉴 + 오른쪽 페이지 + 위쪽 알림 띠 + 공용 '설정' 페이지. Windows 판 KitForm 과 같은 뼈대.
//  - 카드 페이지: AddPage(열쇠, 이름, 아이콘, p => { Header(p, …); p.Children.Add(new TCard(…)); })   · 채움 페이지: AddFillPage(…, () => 컨트롤)
//  - 언어 · 테마가 바뀌면 페이지 만드는 함수를 다시 부름 (창은 그대로) → 페이지 안에서 만든 컨트롤을 밖에 오래 들고 있지 말 것
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NowKit.UI
{
    public class KitWindow : Window
    {
        protected override Type StyleKeyOverride => typeof(Window);
        internal readonly List<NavPage> Pages = new(); readonly Dictionary<string, double> _scroll = new(); readonly Border _banner; readonly TextBlock _bannerText; readonly WrapPanel _bannerBtns; readonly ContentControl _content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch }; Shell _shell; bool _notebook; ScrollViewer _sc; readonly List<PageAction> _actions = new(); string _status;
        /// <summary>창 전체 내용 · 대화 상자가 올라가는 층 · 부팅 화면이 올라가는 층</summary>
        internal readonly Panel Body = new(), Overlay = new(), Top_ = new();
        public string Page { get; private set; } internal string HeadLine;
        /// <summary>설정 페이지 맨 위에 앱 고유 카드를 더할 때 · '실험실' 카드에 넣을 것 (없으면 카드가 안 보임)</summary>
        protected Action<StackPanel> ExtraSettings; protected Action<TCard> Labs;
        /// <summary>처음 설정 단계 (없으면 '처음 설정 다시' 가 안 보임)</summary>
        public virtual IEnumerable<WizardStep> WizardSteps() => null;
        /// <summary>지금 업데이트하면 안 되는 이유 (전송 중 등). 괜찮으면 null</summary>
        public virtual string UpdateBlock => null;
        /// <summary>앱을 또 켰을 때 넘어온 인자 (파일 열기 등). 기본은 창을 앞으로</summary>
        /// <summary>두 번째 실행의 인자를 보고 이 창을 앞으로 가져올지 (작은 창만 띄우는 단축키 명령이면 false)</summary>
        public virtual bool FrontFor(string[] args) => true;
        public virtual void OnSecondInstance(string cwd, string[] args) { }
        /// <summary>닫기를 눌러도 알림 영역에 남게 하려면 true (Tray 가 있을 때만)</summary>
        public virtual bool HideOnClose => false;
        /// <summary>(검수용) --shot 이 찍을 대화 상자: (이름, 여는 동작)</summary>
        public virtual IEnumerable<(string name, Action open)> DevDialogs(string page) { if (page == "settings") { yield return ("bugreport", () => _ = Support.BugReport(this)); if (Kit.Meta.SelfUpdate) yield return ("update", () => UpdateUi.Demo(this)); } }

        public KitWindow(double w = 1040, double h = 700)
        {
            Title = Kit.Meta.Title; Icon = NowApp.Icon; Width = w; Height = h; MinWidth = 360; MinHeight = 320; Background = T.Window; FontFamily = NowApp.Font; Foreground = T.Text; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            _bannerText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = T.Text }; _bannerBtns = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 0, 0) }; DockPanel.SetDock(_bannerBtns, Dock.Right); _banner = new Border { Background = T.AccentSoft, Padding = new Thickness(20, 8, 14, 8), IsVisible = false, Child = new DockPanel { Children = { _bannerBtns, _bannerText } } };
            MakeShell(); Content = new Panel { Children = { Body, Overlay, Top_ } };
            SizeChanged += (s, e) => _shell.Resize(e.NewSize.Width); Updater.StateChanged += () => Dispatcher.UIThread.Post(OnUpdateState); Kit.RebuildRequested += () => Dispatcher.UIThread.Post(Rebuild); Activated += (s, e) => SystemTheme.Recheck();
            KeyDown += (s, e) => { if (!Body.IsEnabled) return; if (e.KeyModifiers == KeyModifiers.Control && e.Key >= Key.D1 && e.Key <= Key.D9) { var l = Pages.Where(p => !p.Sep).ToList(); int i = e.Key - Key.D1; if (i < l.Count) { ShowPage(l[i].Key); e.Handled = true; } } else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Q) { e.Handled = true; Quit(); } };
            Opened += (s, e) => { Fit(); if (Page == null) ShowPage(Pages.FirstOrDefault(p => !p.Sep)?.Key); OnUpdateState(); if (!_booted) { _booted = true; NowBoot.Play(this, () => Dispatcher.UIThread.Post(async () => { await Start(); })); } };
            Closing += (s, e) => { if (_quitting || Shot.On) return; if (Working > 0 && e.CloseReason is WindowCloseReason.WindowClosing) { e.Cancel = true; Toast("하던 일이 끝나거나 취소한 뒤에 닫을 수 있습니다."); return; } if (HideOnClose && e.CloseReason is WindowCloseReason.WindowClosing) { e.Cancel = true; Hide(); return; } if (!_left && e.CloseReason is WindowCloseReason.WindowClosing && MustAsk) { e.Cancel = true; Leave(Close); return; } InstallOnExit(); };
        }
        bool _booted, _quitting;
        /// <summary>닫기 전에 물어볼 것이 있나 (저장하지 않은 것 등) · 묻고 닫아도 되는지. 로그아웃 · 전원 끄기 때는 묻지 않으므로, 잃으면 안 되는 것은 미리 디스크에</summary>
        protected virtual bool MustAsk => false; protected virtual Task<bool> AskLeave() => Task.FromResult(true); bool _left, _leaving;
        async void Leave(Action go) { if (_leaving) return; _leaving = true; try { if (await AskLeave()) { _left = true; go(); } } catch (Exception ex) { NowApp.Oops(ex); } finally { _leaving = false; } }
        /// <summary>진행 창과 함께 하고 있는 일의 수 (그동안은 창을 닫지 않음)</summary>
        internal int Working;
        /// <summary>화면보다 크면 줄임</summary>
        void Fit() { if (Shot.On) return; var a = Screens.ScreenFromWindow(this)?.WorkingArea; if (a == null) return; double w = a.Value.Width / DesktopScaling, h = a.Value.Height / DesktopScaling; if (Width > w - 20) Width = Math.Max(MinWidth, w - 20); if (Height > h - 60) Height = Math.Max(MinHeight, h - 60); }
        /// <summary>부팅 화면이 걷힌 뒤 한 번: 처음 설정 → OnReady → 업데이트 확인</summary>
        async Task Start() { try { if (Shot.On) return; if (NowApp.FirstRun && WizardSteps() is { } st) await Wizard.Run(this, st); await OnReady(); await Task.Delay(1500); await Updater.CheckAsync(false); } catch (Exception ex) { NowApp.Oops(ex); } }
        /// <summary>창이 뜨고 처음 설정까지 끝난 뒤 한 번 (목록 받기 등)</summary>
        protected virtual Task OnReady() => Task.CompletedTask;
        /// <summary>숨기지 않고 정말 끝냄</summary>
        public void Quit() { if (!_left && !_quitting && MustAsk) { Leave(Quit); return; } if (!_quitting) { InstallOnExit(); _quitting = true; } NowApp.Exit(); }
        public void QuitForUpdate() { _quitting = true; NowApp.Exit(); }
        void InstallOnExit() { if (Updater.Pending != null && Updater.AutoInstall && UpdateBlock == null && Kit.Meta.SelfUpdate) Updater.ApplyPending(false); }

        // ── 메뉴 · 페이지 ──
        protected void AddPage(string key, string text, string icon, Action<StackPanel> build) { Pages.Add(new NavPage { Key = key, Text = text, Icon = icon, Cards = build }); Nav(); }
        protected void AddFillPage(string key, string text, string icon, Func<Control> build) { Pages.Add(new NavPage { Key = key, Text = text, Icon = icon, Fill = build }); Nav(); }
        protected void AddSep() => Pages.Add(new NavPage { Sep = true });
        protected void AddSettingsPage() { AddSep(); AddPage("settings", "설정", "settings", BuildSettings); }
        /// <summary>메뉴 이름 옆의 작은 숫자 (null = 없앰)</summary>
        public void Badge(string key, string text) { var p = Pages.FirstOrDefault(x => x.Key == key); if (p == null || p.Badge == text) return; p.Badge = text; Nav(); }
        public List<string> PageKeys => Pages.Where(p => !p.Sep).Select(p => p.Key).ToList();
        void MakeShell() { _notebook = T.Notebook; foreach (var c in new Control[] { _banner, _content }) (c.Parent as Panel)?.Children.Remove(c); Body.Children.Clear(); _shell = Shell.For(this); Body.Children.Add(_shell.Build(_banner, _content)); _shell.Nav(); if (Bounds.Width > 0) _shell.Resize(Bounds.Width); }
        void Nav() => _shell?.Nav();
        public void ShowPage(string key)
        {
            var p = Pages.FirstOrDefault(x => x.Key == key); if (p == null) return; if (_paging) { _next = key; return; } _paging = true; try { Show(p, key); } finally { _paging = false; } if (_next is { } n) { _next = null; if (n != Page) ShowPage(n); }
        }
        bool _paging; string _next;   // 페이지를 만드는 동안 또 불리면 다 만든 뒤에: 페이지는 언제나 하나
        void Show(NavPage p, string key)
        {
            if (_sc != null && Page != null) _scroll[Page] = _sc.Offset.Y; bool same = Page == key; if (!same) OnLeavePage(Page); Page = key; Nav(); _sc = null;
            _actions.Clear(); _status = null; _slot = null;
            if (p.Fill != null) { _content.Content = p.Fill(); _shell.Place(_status, _actions, _slot); if (!same) _shell.Settle(_content); return; }
            var s = new StackPanel { Spacing = T.Gap, Margin = _shell.Pad, MaxWidth = _shell.Max, HorizontalAlignment = HorizontalAlignment.Stretch }; p.Cards(s); var sc = _sc = new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; _content.Content = sc; _shell.Place(_status, _actions, _slot); if (!same) _shell.Settle(s);
            if (same && _scroll.TryGetValue(key, out double y) && y > 0) Dispatcher.UIThread.Post(() => sc.Offset = new Vector(0, y), DispatcherPriority.Loaded);
        }
        protected virtual void OnLeavePage(string key) { }
        public void RefreshPage() { if (Page != null) ShowPage(Page); }
        bool _soon;
        /// <summary>사건이 몰려 올 때: 잇달아 불러도 0.5초에 한 번만 다시 그림</summary>
        public async void RefreshSoon() { if (_soon) return; _soon = true; string p = Page; await Task.Delay(500); _soon = false; if (IsVisible && Page == p) RefreshPage(); }
        void Rebuild() { I18n.Init(Kit.Get("lang", "auto")); T.Apply(); FontFamily = NowApp.Font; OnRebuild(); if (_notebook != T.Notebook) MakeShell(); else Nav(); RefreshPage(); OnUpdateState(); }
        /// <summary>언어 · 테마가 바뀜 (페이지는 저절로 다시 만듦). 창에 오래 두는 컨트롤이 있으면 여기서 글자를 바꿈</summary>
        protected virtual void OnRebuild() { }

        // ── 페이지 도우미 ──
        /// <summary>페이지 제목 + 지금 상태를 말하는 한 문장. right = 거르개 같은 작은 컨트롤 (주요 동작은 Actions 로)</summary>
        public void Header(StackPanel f, string title, string desc = null, params Control[] right) => f.Children.Add(MakeHeader(title, desc, right));
        Panel _slot; Control MakeHeader(string title, string desc, Control[] right) { HeadLine = desc; var h = Shell.Header(title, desc, right); _slot = Slot(h); return h; }
        static Panel Slot(Control c) { if (c is Panel p) { if (p.Name == "actions") return p; foreach (var k in p.Children) if (Slot(k) is { } x) return x; } return null; }
        /// <summary>이 페이지의 주요 동작 (페이지를 만드는 동안 부름). status = 진행 · 상태 한 문장. 심플은 머리글 오른쪽, 클로드 에디션은 아래 막대에 놓임</summary>
        public void Actions(string status, params PageAction[] actions) { _status = status; _actions.Clear(); _actions.AddRange(actions); }
        /// <summary>목록처럼 창을 꽉 채우는 페이지: 머리글 + (도구 줄) + 내용. AddFillPage 안에서 씀</summary>
        public Control FillPage(string title, string desc, Control body, Control tools = null, params Control[] right) { var d = new DockPanel { Margin = new Thickness(_shell.Pad.Left, _shell.Pad.Top, _shell.Pad.Right, _shell.FillBottom) }; var h = MakeHeader(title, desc, right); h.Margin = new Thickness(0, 0, 0, 12); if (_shell.HeadMax > 0) h.MaxWidth = _shell.HeadMax; DockPanel.SetDock(h, Dock.Top); d.Children.Add(h); if (tools != null) { tools.Margin = new Thickness(0, 0, 0, 10); DockPanel.SetDock(tools, Dock.Top); d.Children.Add(tools); } d.Children.Add(body); return d; }
        public static void Row(TCard c, string label, Control v) => c.Row(label, v); public static void Full(TCard c, Control v) => c.Full(v); public static TextBlock Sub(string s) => L.Text(s, true);

        // ── 알림 띠 ──
        public void Banner(string text, params (string text, Action act, bool primary)[] buttons) { _bannerBtns.Children.Clear(); _banner.IsVisible = text != null; if (text == null) return; _bannerText.Text = I18n.T(text); foreach (var (t, a, p) in buttons) _bannerBtns.Children.Add(new TButton(t, p ? BtnKind.Primary : BtnKind.Normal, null, a)); }
        /// <summary>잠깐 보였다 사라지는 알림</summary>
        public async void Toast(string text) { var b = new Border { Background = T.Text, CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 9), Margin = new Thickness(20, 0, 20, 26), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false, Child = new TextBlock { Text = I18n.T(text), Foreground = T.Window, TextWrapping = TextWrapping.Wrap } }; Top_.Children.Add(b); await Task.Delay(2600); Top_.Children.Remove(b); }
        bool _upd;
        void OnUpdateState()
        {
            var p = Updater.Pending; if (p == null) { if (_upd) { _upd = false; Banner(null); } return; } _upd = true;
            Banner(I18n.F("{0} {1} 버전이 준비됐습니다.", Kit.Meta.Title, p.VerText) + (Updater.AutoInstall ? " " + I18n.T("앱을 끝낼 때 자동으로 설치됩니다.") : ""), ("업데이트", () => UpdateUi.Open(this), true));
        }

        // ── 공용 설정 페이지 ──
        static void Save(string k, object v) => Kit.Set(k, v);
        void BuildSettings(StackPanel f)
        {
            Header(f, "설정", I18n.F("{0} 의 화면 · 언어 · 업데이트", Kit.Meta.Title)); ExtraSettings?.Invoke(f); f.Children.Add(LookCard());
            var st = new TCard("시작"); if (Kit.Meta.CanAutostart) { var c = new TCheck(I18n.F("로그인하면 {0} 자동 실행", Kit.Meta.Title)) { Checked = Autostart.On }; c.CheckedChanged += (s, e) => { try { Autostart.Set(c.Checked); } catch (Exception ex) { _ = Dialogs.Error(this, ex.Message); } }; st.Full(c); }
            if (SelfMenu.Useful) { var c = new TCheck("앱 메뉴에 등록하고 터미널 명령으로 쓰기") { Checked = SelfMenu.Added }; c.CheckedChanged += (s, e) => { try { if (c.Checked) SelfMenu.Add(); else SelfMenu.Remove(); } catch (Exception ex) { _ = Dialogs.Error(this, ex.Message); } }; st.Full(c, Sub(I18n.F("이 AppImage 파일의 자리를 등록합니다. 파일을 옮겼으면 껐다가 다시 켜세요. 명령: {0}", Kit.Meta.Cmd))); }
            if (WizardSteps() != null) st.Full(new TButton("처음 설정 다시…", BtnKind.Normal, "star", async () => { await Wizard.Run(this, WizardSteps()); RefreshPage(); })); if (st.Body.Children.Count > 0) f.Children.Add(st);
            if (Kit.Meta.SelfUpdate) f.Children.Add(UpdateCard()); if (Labs != null) { var l = new TCard("실험실", "아직 다듬는 중인 기능입니다. 문제가 생기면 끄세요."); Labs(l); f.Children.Add(l); } f.Children.Add(AboutCard());
        }
        /// <summary>테마 · 언어 · 크기 · 부팅 애니메이션 (처음 설정에서도 씀)</summary>
        internal static TCard LookCard(bool wizard = false)
        {
            var look = new TCard(wizard ? null : "화면"); ThemeUi.Rows(look, wizard);
            var langs = new[] { "auto", "ko", "en" }; var lg = new TSegment("시스템 언어", "한국어", "English") { }; lg.SelectedIndex = Math.Max(0, Array.IndexOf(langs, Kit.Get("lang", "auto"))); lg.SelectedIndexChanged += (s, e) => { Save("lang", langs[lg.SelectedIndex]); Kit.RequestRebuild(); }; look.Row("언어", lg);
            var pc = new[] { "", "0.9", "1", "1.1", "1.25", "1.5", "1.75", "2" }; var sc = new TCombo(200, pc.Select(x => (object)(x == "" ? "시스템 배율" : (int)(double.Parse(x, System.Globalization.CultureInfo.InvariantCulture) * 100) + "%")).ToArray()); sc.SelectedIndex = Math.Max(0, Array.IndexOf(pc, Kit.Get("ui.scale", ""))); var re = new TButton("다시 켜서 적용", BtnKind.Normal, null, NowApp.Restart) { IsVisible = false }; sc.SelectedIndexChanged += (s, e) => { if (sc.SelectedIndex < 0) return; Save("ui.scale", pc[sc.SelectedIndex]); re.IsVisible = true; }; if (!wizard) look.Row("크기", L.Row(sc, re));
            if (NowBoot.Available) { var b = new TCheck("앱을 켤 때 부팅 애니메이션 보기") { Checked = NowBoot.Wanted }; b.CheckedChanged += (s, e) => NowBoot.Wanted = b.Checked; look.Full(b); } return look;
        }
        TCard UpdateCard()
        {
            var up = new TCard("업데이트", I18n.F("{0} 안에서 바로 새 버전을 받아 설치합니다", Kit.Meta.Title)); var a = new TCheck("자동으로 확인 (하루 한 번)") { Checked = Updater.AutoCheck }; a.CheckedChanged += (s, e) => Save("update.auto", a.Checked); up.Full(a);
            if (Kit.Package is PackageKind.Deb or PackageKind.Rpm or PackageKind.Pacman) up.Full(Sub("시스템 꾸러미로 설치되어 있어, 설치할 때 관리자 암호를 묻습니다.")); else { var i = new TCheck("받아 둔 새 버전을 앱을 끝낼 때 자동 설치") { Checked = Kit.GetBool("update.install", true) }; i.CheckedChanged += (s, e) => Save("update.install", i.Checked); up.Full(i); }
            return up.Full(L.Row(new TButton("업데이트 확인", BtnKind.Normal, "refresh", () => UpdateUi.Open(this)), L.Text(Updater.Pending != null ? I18n.F("새 버전 v{0} 준비됨", Updater.Pending.VerText) : I18n.F("지금 버전 v{0}", Kit.VersionText), true)));
        }
        TCard AboutCard()
        {
            var c = new TCard("정보"); c.Full(L.Text(Kit.Meta.Title + " v" + Kit.VersionText + " — " + (I18n.En ? Kit.Meta.DescEn : Kit.Meta.DescKo)), Sub("NAMU.LABS · " + I18n.T("Now 시리즈") + " · " + (Kit.Meta.License == "MIT" ? I18n.T("MIT 라이선스") : I18n.T(Kit.Meta.License)) + "\n" + I18n.T("설정 위치: ") + Tilde(Kit.DataDir) + "\n" + I18n.T("기록 위치: ") + Tilde(Kit.StateDir)));
            string site = Kit.Meta.Site ?? "https://kgy9948.github.io/" + Kit.Meta.Repo.Substring(Kit.Meta.Repo.IndexOf('/') + 1) + "/"; bool pub = site.Length > 0;
            c.Full(L.Row(pub ? new TButton("GitHub", BtnKind.Normal, "external", () => Kit.Open("https://github.com/" + Kit.Meta.Repo)) : null, pub ? new TButton("웹사이트", BtnKind.Normal, "globe", () => Kit.Open(site)) : null, new TButton("설정 폴더 열기", BtnKind.Normal, "folder", () => Kit.Open(Kit.DataDir)), new TButton("오픈소스 고지", BtnKind.Normal, "file", () => _ = NowApp.ShowNotices(this))));
            c.Full(L.Row(new TButton("버그 리포트", BtnKind.Normal, "bug", () => _ = Support.BugReport(this)), new TButton("이메일", BtnKind.Normal, "mail", () => Kit.Open("mailto:" + Support.Email)), new TButton("X", BtnKind.Normal, "external", () => Kit.Open(Support.XUrl)), new TButton("후원", BtnKind.Normal, "heart", () => Kit.Open(Support.DonateUrl)))); return c;
        }
        public static string Tilde(string p) => p != null && Kit.Home.Length > 1 && p.StartsWith(Kit.Home) ? "~" + p.Substring(Kit.Home.Length) : p;
    }
}
