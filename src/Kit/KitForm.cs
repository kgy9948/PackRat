// Now 앱 공용 메인 창: 왼쪽 메뉴(TNav) + 오른쪽 페이지 + 위쪽 알림 띠(업데이트 · 권한 등) + 공용 '설정' 페이지.
// 페이지 두 가지: 카드 페이지(AddPage: 위에서 아래로 쌓는 카드, 스크롤) · 채움 페이지(AddFillPage: 목록처럼 창을 꽉 채움).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit.UI;

namespace NowKit
{
    public class KitForm : ThemedForm
    {
        protected readonly TNav Nav;
        protected readonly Panel Content;
        readonly Panel _banner;
        readonly Label _bannerText;
        readonly FlowLayoutPanel _bannerBtns;
        readonly Dictionary<string, Func<Control>> _pages = new Dictionary<string, Func<Control>>();
        readonly Dictionary<string, Action<FlowLayoutPanel>> _cards = new Dictionary<string, Action<FlowLayoutPanel>>();
        Control _cur;
        public string Page { get; private set; }
        static string _lastPage;
        /// <summary>설정 페이지에 앱 고유 카드를 더할 때</summary>
        protected Action<FlowLayoutPanel> ExtraSettings;

        public KitForm(int w = 1040, int h = 700)
        {
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            SuspendLayout();
            Text = Kit.Meta.Name;
            Subtitle = Kit.IsAdmin && Kit.Meta.NeedsAdmin ? null : null;
            try { Icon = Icon.ExtractAssociatedIcon(Kit.ExePath); } catch { }
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(T.Dpi(w), wa.Width - 40), Math.Min(T.Dpi(h), wa.Height - 40));
            MinimumSize = new Size(Math.Min(T.Dpi(760), wa.Width - 40), Math.Min(T.Dpi(520), wa.Height - 40));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            Nav = new TNav { Dock = DockStyle.Left, Footer = Kit.Meta.Name + " v" + Kit.Version + (Kit.Portable ? "\n포터블" : "") + (Kit.IsAdmin ? "\n관리자 권한" : "") };
            Nav.Selected += k => ShowPage(k);
            Content = new Panel { Dock = DockStyle.Fill, BackColor = t.Window };
            _banner = new Panel { Dock = DockStyle.Top, Height = T.Fh(46), BackColor = Kit.Mix(t.Window, t.Accent, t.Dark ? 0.22 : 0.12), Visible = false, Padding = new Padding(T.Dpi(20), T.Dpi(8), T.Dpi(14), T.Dpi(8)) };
            _bannerText = new Label { Dock = DockStyle.Fill, ForeColor = t.Text, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            _bannerBtns = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, BackColor = Color.Transparent, WrapContents = false };
            _banner.Controls.Add(_bannerText); _banner.Controls.Add(_bannerBtns);
            var right = new Panel { Dock = DockStyle.Fill, BackColor = t.Window };
            right.Controls.Add(Content); right.Controls.Add(_banner);
            Controls.Add(right); Controls.Add(Nav);
            ResumeLayout(false);

            Updater.StateChanged += OnUpdateState;
            FormClosed += (s, e) => Updater.StateChanged -= OnUpdateState;
            Shown += async (s, e) =>
            {
                if (Page == null) ShowPage(_lastPage != null && (_pages.ContainsKey(_lastPage) || _cards.ContainsKey(_lastPage)) ? _lastPage : Nav.Items.FirstOrDefault(i => !i.Separator)?.Key);
                OnUpdateState();
                await Task.Delay(1500);
                if (!IsDisposed) await Updater.CheckAsync(false);
            };
            FormClosing += (s, e) =>
            {
                // 자체 자동 업데이트: 받아 둔 새 버전이 있으면 창을 닫을 때 조용히 설치
                // (알림 영역에서 도는 앱은 '끝내기' 로 끝낼 때 = ApplicationExitCall)
                if (!e.Cancel && (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.ApplicationExitCall) && !Kit.Relaunching && !DevShot.On && UpdateBlock == null && Updater.Pending != null && Updater.AutoInstall && !_rebuilding) Updater.ApplyPending(false);
            };
        }
        /// <summary>첫 화면까지 만든 뒤(아직 가려져 있음) 부팅 애니메이션을 얹음</summary>
        protected override void OnShown(EventArgs e) { base.OnShown(e); if (!IsDisposed) NowBoot.Play(this); }
        /// <summary>'부팅 애니메이션 보기' (장면이 있는 앱에만)</summary>
        public static TCheck BootCheck()
        {
            if (!NowBoot.Available) return null;
            var c = new TCheck("앱을 켤 때 부팅 애니메이션 보기") { Checked = NowBoot.Wanted };
            c.CheckedChanged += (s, e) => NowBoot.Wanted = c.Checked;
            return c;
        }
        bool _rebuilding;
        public void MarkRebuilding() => _rebuilding = true;
        /// <summary>지금 업데이트하면 안 되는 이유 (복사 · 전송 중 등). 괜찮으면 null</summary>
        public virtual string UpdateBlock => null;
        /// <summary>업데이트 설치가 시작됨: 묻지 않고 앱을 끝냄 (설치 프로그램이 다시 염)</summary>
        public void QuitForUpdate() { _rebuilding = true; Application.Exit(); }
        /// <summary>테마 · 언어 변경으로 창을 다시 만드는 중 (닫기를 막으면 안 됨)</summary>
        protected bool Rebuilding => _rebuilding;

        protected override bool HandlesDpi => true;
        protected override void OnMonitorDpi(int dpi, bool atOpen)
        {
            float ms = dpi / (float)T.SystemDpi;
            if (Math.Abs(ms - T.MonScale) < 0.01f) return;
            T.MonScale = ms; _rebuilding = true; Kit.RequestRebuild();
        }

        // ── 페이지 ──
        protected void AddNav(string key, string text, string icon) => Nav.Items.Add(new TNav.Item { Key = key, Text = text, Icon = icon });
        protected void AddSep() => Nav.Items.Add(new TNav.Item { Separator = true });
        protected void AddPage(string key, string text, string icon, Action<FlowLayoutPanel> build) { AddNav(key, text, icon); _cards[key] = build; }
        protected void AddFillPage(string key, string text, string icon, Func<Control> build) { AddNav(key, text, icon); _pages[key] = build; }
        /// <summary>메뉴 끝에 공용 '설정' 페이지</summary>
        protected void AddSettingsPage() { AddSep(); AddPage("settings", "설정", "", BuildSettings); }

        public void ShowPage(string key)
        {
            if (key == null || (!_pages.ContainsKey(key) && !_cards.ContainsKey(key))) return;
            var scroll = key == Page && _cur is Panel sp && sp.AutoScroll ? sp.AutoScrollPosition : Point.Empty;   // 같은 페이지를 다시 그리면 보던 자리 유지
            OnLeavePage(Page);
            Page = _lastPage = key;
            // 그리기를 멈춘 채 페이지를 바꾸고 한 번에 그림 (바꾸는 동안 검은 칸 · 회색 칸이 보이지 않게)
            NoFlicker.Freeze(Content, () =>
            {
                Nav.SelectedKey = key;
                Content.SuspendLayout();
                if (_cur != null) { Content.Controls.Remove(_cur); _cur.Dispose(); }
                if (_cards.TryGetValue(key, out var b)) _cur = CardHost(b);
                else { _cur = _pages[key](); _cur.Dock = DockStyle.Fill; }
                Content.Controls.Add(_cur);
                Content.ResumeLayout(true);
                if (_cur.Tag is Action relayout) relayout();
                if (scroll.Y != 0 && _cur is Panel np && np.AutoScroll) np.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
            }, this);
        }
        protected virtual void OnLeavePage(string key) { }
        System.Windows.Forms.Timer _soon;
        /// <summary>사건이 몰려 올 때(접속 기록 등): 잇달아 불러도 0.5초에 한 번만 다시 그림 (그사이 다른 페이지로 갔으면 안 함)</summary>
        public void RefreshSoon()
        {
            if (_soon != null || IsDisposed) return;
            var page = Page;
            _soon = new System.Windows.Forms.Timer { Interval = 500 };
            _soon.Tick += (s, e) => { _soon.Dispose(); _soon = null; if (!IsDisposed && Visible && Page == page) RefreshPage(); };
            _soon.Start();
        }
        public void RefreshPage() { if (Page != null) ShowPage(Page); }
        /// <summary>DevShot --dlg: 이 페이지에서 열어 볼 대화 상자들 (이름, 여는 동작)</summary>
        public virtual System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, Action>> DevDialogs(string page)
        {
            if (page == "settings") yield return new System.Collections.Generic.KeyValuePair<string, Action>("bugreport", () => Support.BugReport(this));
            if (page == "settings" && Kit.Meta.SelfUpdate) yield return new System.Collections.Generic.KeyValuePair<string, Action>("update", () =>
            {
                var r = new ReleaseInfo { Ver = new Version(9, 9, 9), Tag = "v9.9.9", SetupSize = 455576, PortableSize = 258445, Notes = "### 예시 · Example\n\n- **달라진 점**: 이 앱의 변경 내역이 여기에 나옵니다\n- 두 번째 줄\n\n---\n- **What changed**: this app's own notes appear here\n- Second line" };
                using (var u = new UpdateForm(this, r)) u.ShowDialog(this);
            });
        }
        public System.Collections.Generic.List<string> NavKeys() => Nav.Items.Where(i => !i.Separator).Select(i => i.Key).ToList();

        /// <summary>카드 페이지 틀 (스크롤 · 카드 폭 맞춤)</summary>
        public static Control CardHost(Action<FlowLayoutPanel> build)
        {
            var t = T.Cur;
            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = t.Window, Padding = new Padding(T.Dpi(28), T.Dpi(20), T.Dpi(20), T.Dpi(12)) };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = t.Window, Location = new Point(T.Dpi(28), T.Dpi(20)), Margin = Padding.Empty };
            host.Controls.Add(flow);
            build(flow);
            Action relayout = () =>
            {
                int w = Math.Max(T.Dpi(440), host.ClientSize.Width - host.Padding.Horizontal - T.Dpi(4));
                flow.SuspendLayout();
                foreach (Control c in flow.Controls)
                {
                    if (c is TCard card) card.SetWidth(w);
                    else if (c.Tag as string == "full") { if (c.AutoSize) c.MaximumSize = new Size(w, 0); c.Width = w; }
                    else if (c is Label lb && lb.AutoSize) lb.MaximumSize = new Size(w, 0);
                }
                flow.ResumeLayout(true);
                host.PerformLayout();
            };
            host.Tag = relayout;
            host.Resize += (s, e) => relayout();
            return host;
        }

        /// <summary>페이지 제목 + 설명</summary>
        public static void Header(FlowLayoutPanel f, string title, string desc = null)
        {
            var t = T.Cur;
            f.Controls.Add(new Label { Text = title, AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(2)) });
            if (!string.IsNullOrEmpty(desc)) f.Controls.Add(new Label { Text = desc, AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, T.Dpi(14)) });
            else f.Controls[f.Controls.Count - 1].Margin = new Padding(0, 0, 0, T.Dpi(14));
        }
        /// <summary>카드 안 한 줄: 왼쪽 이름 · 오른쪽 내용</summary>
        public static void Row(TCard c, string label, Control v)
        {
            var t = T.Cur;
            var l = new Label { Text = label, AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(v is Label ? 3 : 9), T.Dpi(10), T.Dpi(4)) };
            v.Margin = new Padding(0, T.Dpi(3), 0, T.Dpi(3));
            int r = c.Body.RowCount++;
            c.Body.Controls.Add(l, 0, r); c.Body.Controls.Add(v, 1, r);
        }
        /// <summary>카드 안 한 줄 전체 (두 칸 합침)</summary>
        public static void Full(TCard c, Control v)
        {
            v.Margin = new Padding(0, T.Dpi(3), 0, T.Dpi(3));
            int r = c.Body.RowCount++;
            c.Body.Controls.Add(v, 0, r); c.Body.SetColumnSpan(v, 2);
        }
        public static Label Sub(string s) => L.Text(s, true, 900);

        // ── 알림 띠 ──
        public void Banner(string text, params (string text, Action act, bool primary)[] buttons)
        {
            _bannerBtns.Controls.Clear();
            if (text == null) { _banner.Visible = false; return; }
            _bannerText.Text = I18n.T(text);
            foreach (var b in buttons)
            {
                var btn = new TButton(b.text, b.primary ? BtnKind.Primary : BtnKind.Normal) { Margin = new Padding(T.Dpi(6), 0, 0, 0) };
                var a = b.act; btn.Click += (s, e) => a();
                _bannerBtns.Controls.Add(btn);
            }
            _banner.Visible = true;
        }

        bool _updBanner;
        void OnUpdateState()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) { try { BeginInvoke(new Action(OnUpdateState)); } catch { } return; }
            var p = Updater.Pending;
            if (p == null) { if (_updBanner) { _updBanner = false; Banner(null); } return; }
            _updBanner = true;
            Banner(I18n.F("{0} {1} 버전이 준비됐습니다.", Kit.Meta.Name, p.VerText) + (Updater.AutoInstall ? " " + I18n.T("앱을 끝낼 때 자동으로 설치됩니다.") : ""),
                ("업데이트", () => UpdateForm.Open(this), true));
        }

        // ── 공용 설정 페이지 ──
        void BuildSettings(FlowLayoutPanel f)
        {
            var t = T.Cur;
            Header(f, "설정", Kit.Meta.Name + " 의 화면 · 언어 · 업데이트");
            ExtraSettings?.Invoke(f);

            var look = new TCard("화면");
            var choices = Kit.ThemeChoices;
            var th = new TCombo(260, choices.Select(Kit.ThemeLabel).Cast<object>().ToArray());
            th.SelectedIndex = Math.Max(0, Array.IndexOf(choices, Kit.Get("theme", "auto")));
            th.SelectedIndexChanged += (s, e) => { Kit.Set("theme", choices[th.SelectedIndex]); _rebuilding = true; Kit.RequestRebuild(); };
            Row(look, "테마", th);
            if (!Kit.Meta.ExtraThemes) Full(look, Sub("기본은 '자동' — Windows 의 밝은/어두운 모드를 따라 심플 라이트 · 심플 다크로 바뀝니다."));
            else Full(look, Sub("자동 · 심플 라이트 · 심플 다크 외에 추가 테마를 고를 수 있습니다."));
            var langs = new[] { "auto", "ko", "en" };
            var lg = new TCombo(260, "자동 (Windows 언어)", "한국어", "English");
            lg.SelectedIndex = Math.Max(0, Array.IndexOf(langs, Kit.Get("lang", "auto")));
            lg.SelectedIndexChanged += (s, e) => { Kit.Set("lang", langs[lg.SelectedIndex]); _rebuilding = true; Kit.RequestRebuild(); };
            Row(look, "언어", lg);
            var boot = BootCheck(); if (boot != null) Full(look, boot);
            f.Controls.Add(look);

            if (Kit.Meta.SelfUpdate)
            {
                var up = new TCard("업데이트", I18n.F("{0} 안에서 바로 새 버전을 받아 설치합니다", Kit.Meta.Name));
                var auto = new TCheck("자동으로 확인 (하루 한 번)") { Checked = Updater.AutoCheck };
                auto.CheckedChanged += (s, e) => Kit.Set("update.auto", auto.Checked);
                var inst = new TCheck("받아 둔 새 버전을 앱을 끝낼 때 자동 설치") { Checked = Updater.AutoInstall };
                inst.CheckedChanged += (s, e) => Kit.Set("update.install", inst.Checked);
                var status = new Label { AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Text = Updater.Pending != null ? I18n.F("새 버전 v{0} 준비됨", Updater.Pending.VerText) : I18n.F("지금 버전 v{0}", Kit.Version) };
                var check = new TButton("업데이트 확인", BtnKind.Normal, "\uE895");
                check.Click += (s, e) => UpdateForm.Open(this);
                Full(up, auto); Full(up, inst); Full(up, L.Row(check, status));
                f.Controls.Add(up);
            }

            var about = new TCard("정보");
            Full(about, L.Text(Kit.Meta.Name + " v" + Kit.Version + " — " + (I18n.En ? Kit.Meta.DescEn : Kit.Meta.DescKo)));
            Full(about, Sub("NAMU.LABS · Now 시리즈 · MIT 라이선스\n설정 · 기록 위치: " + Kit.DataDir));
            var gh = new TButton("GitHub", BtnKind.Normal, ""); gh.Click += (s, e) => Kit.Open("https://github.com/" + Kit.Meta.Repo);
            var site = new TButton("웹사이트", BtnKind.Normal, ""); site.Click += (s, e) => Kit.Open("https://kgy9948.github.io/" + Kit.Meta.Repo.Split('/')[1] + "/");
            var data = new TButton("설정 폴더 열기", BtnKind.Normal, ""); data.Click += (s, e) => Kit.Open(Kit.DataDir);
            Full(about, L.Row(gh, site, data));
            Full(about, Support.Buttons(this));
            f.Controls.Add(about);
        }
    }
}
