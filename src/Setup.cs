// 처음 실행 설정 마법사: 모양 → 탐색기 · 업데이트 → 압축 → 풀기 → 실험실 → 준비 완료
// 값은 고르는 즉시 설정에 저장 (설정 페이지와 같은 키 · 같은 동작). 아무것도 안 바꾸고 넘어가면 동작이 바뀌지 않는다.
// 열자마자 '본 것' 으로 표시 (setup.done) → 중간에 닫아도, 업데이트 뒤에도 다시 뜨지 않음. 설정 › 처음 설정 다시 로 언제든 다시 연다.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NowKit;
using NowKit.UI;

namespace ZipNow
{
    sealed class SetupWizard : ThemedForm
    {
        public static readonly string[] Steps = { "모양", "탐색기 · 업데이트", "압축", "풀기", "실험실", "준비 완료" };
        static readonly string[] Descs =
        {
            "ZipNow 에 오신 것을 환영합니다. 몇 가지만 정하면 바로 쓸 수 있습니다 — 아무것도 바꾸지 않고 넘어가면 지금 기본값 그대로입니다.",
            "탐색기 오른쪽 클릭 메뉴 · 보내기 · 연결 프로그램, 그리고 자동 업데이트",
            "끌어다 놓기 · 탐색기 메뉴 · 보내기로 압축할 때 쓰는 기본값",
            "압축 파일을 풀 때",
            Labs.Warning,
            "다 됐습니다. 고른 내용은 설정에서 언제든 바꿀 수 있습니다.",
        };

        /// <summary>처음 설정을 이미 봤는지 (설정 파일의 완료 표시)</summary>
        public static bool Done => Kit.GetBool("setup.done", false);

        /// <summary>이 기능이 생기기 전부터 쓰던 사람: 설정에 흔적이 있으면 이미 본 것으로 (업데이트 뒤에 뜨지 않게)</summary>
        public static void MarkExistingUser()
        {
            if (Done) return;
            if (new[] { "update.last", "theme", "lang", "format", "level", "extract.mode", "conflict", "shell.menu" }.Any(k => Kit.GetRaw(k) != null))
                Kit.Set("setup.done", true);
        }

        int _step;
        /// <summary>테마 · 언어를 바꿔 같은 단계를 새 창으로 다시 그려야 함 (-1 = 아님)</summary>
        public int RestartAt = -1;
        readonly bool _shot;
        readonly Panel _host;
        readonly Label _no, _title, _desc;
        readonly TProgress _bar;
        readonly TButton _skip, _back, _next;

        public SetupWizard(int step, bool shot = false)
        {
            _step = Math.Max(0, Math.Min(Steps.Length - 1, step));
            _shot = shot;
            T.DpiScale = T.FormScale(this);
            var t = T.Cur;
            Text = I18n.T("ZipNow 처음 설정");
            ShowMinMax = false;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Kit.ExePath); } catch { }
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(T.Dpi(780), wa.Width - 40), Math.Min(T.Dpi(640), wa.Height - 40));
            MinimumSize = new Size(Math.Min(T.Dpi(620), wa.Width - 40), Math.Min(T.Dpi(480), wa.Height - 40));

            // ── 머리: n / 6 · 제목 · 설명 · 진행 막대 ──
            var head = new Panel { Dock = DockStyle.Top, Height = T.Fh(116), BackColor = t.Window };
            _no = new Label { AutoSize = true, Font = t.Small, ForeColor = t.Accent, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Dpi(8)) };
            _title = new Label { AutoSize = true, Font = t.Header, ForeColor = t.Text, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Fh(28)) };
            _desc = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = t.SubText, BackColor = Color.Transparent, Location = new Point(T.Dpi(28), T.Fh(64)), Height = T.Fh(40) };
            _bar = new TProgress(100) { Location = new Point(T.Dpi(28), T.Fh(106)) };
            head.Controls.AddRange(new Control[] { _no, _title, _desc, _bar });
            head.Resize += (s, e) => { _bar.Width = head.Width - T.Dpi(56); _desc.Width = head.Width - T.Dpi(56); };

            // ── 바닥: 모두 건너뛰기 · 이전 · 다음 ──
            var foot = new Panel { Dock = DockStyle.Bottom, Height = T.Fh(64), BackColor = Kit.Mix(t.Window, t.Surface, 0.5) };
            _skip = new TButton("모두 건너뛰기", BtnKind.Ghost, "");
            _back = new TButton("이전", BtnKind.Normal, "");
            _next = new TButton("다음", BtnKind.Primary, "");
            foot.Controls.AddRange(new Control[] { _skip, _back, _next });
            foot.Resize += (s, e) => LayoutFoot(foot);
            _skip.Click += (s, e) => Go(Steps.Length - 1);
            _back.Click += (s, e) => Go(_step - 1);
            _next.Click += (s, e) => Next();

            _host = new Panel { Dock = DockStyle.Fill, BackColor = t.Window };
            Controls.Add(_host); Controls.Add(foot); Controls.Add(head);
            Build();
            Shown += (s, e) => LayoutFoot(foot);
        }

        void LayoutFoot(Panel foot)
        {
            int pad = T.Dpi(28);
            _next.Location = new Point(foot.Width - pad - _next.Width, (foot.Height - _next.Height) / 2);
            _back.Location = new Point(_next.Left - T.Dpi(8) - _back.Width, _next.Top);
            _skip.Location = new Point(pad, (foot.Height - _skip.Height) / 2);
        }

        void Next() { if (_step >= Steps.Length - 1) { DialogResult = DialogResult.OK; Close(); } else Go(_step + 1); }

        void Go(int step)
        {
            if (step < 0 || step >= Steps.Length) return;
            _step = step;
            NoFlicker.Freeze(_host, Build);
        }

        void Build()
        {
            _host.SuspendLayout();
            foreach (Control c in _host.Controls.Cast<Control>().ToArray()) { _host.Controls.Remove(c); c.Dispose(); }
            _no.Text = I18n.F("{0} / {1} 단계", _step + 1, Steps.Length);
            _title.Text = Steps[_step];
            _desc.Text = Descs[_step];
            _bar.Value = (_step + 1) / (double)Steps.Length;
            _back.Visible = _step > 0;
            _skip.Visible = _step < Steps.Length - 1;
            _next.Text = _step == Steps.Length - 1 ? "시작하기" : "다음";
            Action<FlowLayoutPanel> b;
            switch (_step)
            {
                case 0: b = BuildLook; break;
                case 1: b = BuildShell; break;
                case 2: b = BuildCompress; break;
                case 3: b = BuildExtract; break;
                case 4: b = BuildLabs; break;
                default: b = BuildDone; break;
            }
            var page = KitForm.CardHost(b);
            _host.Controls.Add(page);
            _host.ResumeLayout(true);
            if (page.Tag is Action relayout) relayout();
            if (_next.Parent is Panel foot) LayoutFoot(foot);
        }

        // 키보드: Enter · Alt+→ 다음, Alt+← 이전, Esc 닫기 (닫아도 '본 것')
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == (Keys.Alt | Keys.Right) || keyData == Keys.PageDown) { Next(); return true; }
            if (keyData == (Keys.Alt | Keys.Left) || keyData == Keys.PageUp) { Go(_step - 1); return true; }
            if (keyData == Keys.Enter && !(ActiveControl is TCombo)) { Next(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>테마 · 언어: 바로 적용하고 이 단계를 새 창으로 다시 그림</summary>
        void Restart()
        {
            if (_shot) return;
            I18n.Init(Kit.Get("lang", "auto"));
            Kit.ApplyTheme();
            RestartAt = _step;
            Close();
        }

        // ── ① 모양 ──
        void BuildLook(FlowLayoutPanel f)
        {
            var c = new TCard("화면 · 언어");
            var choices = Kit.ThemeChoices;
            var th = new TCombo(260, choices.Select(k => (object)I18n.T(Kit.ThemeLabel(k))).ToArray());
            th.SelectedIndex = Math.Max(0, Array.IndexOf(choices, Kit.Get("theme", "auto")));
            th.SelectedIndexChanged += (s, e) => { Kit.Set("theme", choices[th.SelectedIndex] == "auto" ? null : choices[th.SelectedIndex]); Restart(); };
            var langs = new[] { "auto", "ko", "en" };
            var lg = new TCombo(260, I18n.T("자동 (Windows 언어)"), "한국어", "English");
            lg.SelectedIndex = Math.Max(0, Array.IndexOf(langs, Kit.Get("lang", "auto")));
            lg.SelectedIndexChanged += (s, e) => { Kit.Set("lang", langs[lg.SelectedIndex] == "auto" ? null : langs[lg.SelectedIndex]); Restart(); };
            KitForm.Row(c, "테마", th);
            KitForm.Row(c, "언어", lg);
            KitForm.Full(c, KitForm.Sub("기본은 '자동' — Windows 의 밝은/어두운 모드와 표시 언어를 따라갑니다. 바꾸면 바로 적용됩니다."));
            f.Controls.Add(c);

            var k = new TCard("조작");
            KitForm.Full(k, KitForm.Sub("Enter · Alt+→ 다음   ·   Alt+← 이전   ·   Esc 닫기 (닫아도 다시 뜨지 않음)\n언제든 '모두 건너뛰기' 를 누르면 지금 기본값 그대로 시작합니다."));
            f.Controls.Add(k);
        }

        // ── ② 탐색기 · 업데이트 ──
        void BuildShell(FlowLayoutPanel f)
        {
            var c = new TCard("탐색기 연결", "현재 사용자에게만 등록합니다 (관리자 권한 필요 없음)");
            var m = new TCheck("오른쪽 클릭 메뉴 (압축 · ZipNow › 풀기 · 풀고 삭제 · 형식 바꾸기)") { Checked = Shell.MenuOn };
            var w11 = new TCheck("Windows 11 기본 오른쪽 클릭 메뉴에도 (처음 한 번 관리자 권한)") { Checked = Win11Menu.Supported && Win11Menu.Pref && Win11Menu.Trusted, Enabled = Win11Menu.Supported };
            var st = new TCheck("보내기 메뉴에 'ZipNow 로 압축'") { Checked = Shell.SendToOn };
            var ow = new TCheck("'연결 프로그램' 목록에 ZipNow 추가 (.zip · .7z · .rar …)") { Checked = Shell.OpenWithOn };
            if (!_shot)
            {
                m.CheckedChanged += (s, e) => Shell.PrefMenu = m.Checked;
                st.CheckedChanged += (s, e) => Shell.PrefSendTo = st.Checked;
                ow.CheckedChanged += (s, e) => Shell.PrefOpenWith = ow.Checked;
            }
            if (!_shot) w11.CheckedChanged += (s, e) =>
            {
                Kit.Set("shell.win11", w11.Checked);
                var err = Win11Menu.Apply(w11.Checked, true);
                if (err != null && w11.Checked) w11.Checked = false;
            };
            KitForm.Full(c, m); KitForm.Full(c, w11); KitForm.Full(c, st); KitForm.Full(c, ow);
            KitForm.Full(c, KitForm.Sub(Kit.Portable ? "포터블 판은 기본으로 꺼져 있습니다 (켜면 이 폴더의 ZipNow 를 등록)." : "설치 판은 기본으로 켜져 있습니다. Windows 11 은 위의 '기본 오른쪽 클릭 메뉴에도' 를 켜면 첫 메뉴에도, 아니면 '더 많은 옵션 표시' 안에 나타납니다."));
            f.Controls.Add(c);

            var up = new TCard("업데이트", "GitHub 릴리스에서 새 버전을 확인합니다");
            var auto = new TCheck("자동으로 확인 (하루 한 번)") { Checked = Updater.AutoCheck };
            var inst = new TCheck("받아 둔 새 버전을 창을 닫을 때 자동 설치") { Checked = Updater.AutoInstall };
            auto.CheckedChanged += (s, e) => Kit.Set("update.auto", auto.Checked);
            inst.CheckedChanged += (s, e) => Kit.Set("update.install", inst.Checked);
            KitForm.Full(up, auto); KitForm.Full(up, inst);
            f.Controls.Add(up);
            KitForm.Full(up, KitForm.Sub("ZipNow 는 작업 표시줄 트레이 · 자동 실행 없이, 쓸 때만 켜집니다."));
        }

        // ── ③ 압축 ──
        void BuildCompress(FlowLayoutPanel f)
        {
            var c = new TCard("압축 기본값");
            var fmts = Tar.Formats();
            var fc = new TCombo(220, fmts.Select(x => (object)x.name).ToArray());
            fc.SelectedIndex = Math.Max(0, fmts.FindIndex(x => x.ext == MainForm.Fmt));
            var lv = new TSegment(MainForm.LevelNames.Select(I18n.T).ToArray());
            int li = Array.IndexOf(MainForm.LevelVals, MainForm.Lv); lv.SelectedIndex = li >= 0 ? li : 2;
            var each = new TSegment(I18n.T("하나로 묶기"), I18n.T("각각 따로")) { SelectedIndex = Ops.Each ? 1 : 0 };
            var vf = new TCheck("압축한 뒤 바로 검사 (다시 읽어 CRC 확인)") { Checked = Ops.VerifyAfter };
            var note = KitForm.Sub("");
            void Note()
            {
                string e = fmts[Math.Max(0, fc.SelectedIndex)].ext;
                note.Text = I18n.T(e == ".zip" ? "ZIP: 어디서나 열림. 파일마다 다른 코어에서 동시에 압축합니다. 암호를 넣으면 AES-256 (Windows 탐색기로는 못 엶)." :
                    e == ".7z" ? "7z: 압축률이 가장 좋지만 느립니다. 암호는 지원하지 않습니다 (ZIP 으로 만듦)." :
                    e == ".tar.zst" ? "tar.zst: 빠르고 압축률도 좋음. 여러 코어 사용." : e == ".tar.xz" ? "tar.xz: 압축률이 좋고 여러 코어 사용." :
                    "tar 계열: 리눅스 · macOS 와 주고받을 때.");
            }
            Note();
            fc.SelectedIndexChanged += (s, e) => { MainForm.Fmt = fmts[fc.SelectedIndex].ext; Note(); };
            lv.SelectedIndexChanged += (s, e) => MainForm.Lv = MainForm.LevelVals[Math.Max(0, lv.SelectedIndex)];
            each.SelectedIndexChanged += (s, e) => Kit.Set("compress.each", each.SelectedIndex == 1 ? (object)true : null);
            vf.CheckedChanged += (s, e) => Kit.Set("verify.after", vf.Checked ? (object)true : null);
            KitForm.Row(c, "형식", fc); KitForm.Row(c, "압축 수준", lv); KitForm.Row(c, "여러 개를 놓으면", each);
            KitForm.Full(c, note); KitForm.Full(c, vf);
            f.Controls.Add(c);
            var x = new TCard("더 있어요");
            KitForm.Full(x, KitForm.Sub("빼고 압축할 이름(Thumbs.db 등) · 압축한 뒤 원본을 휴지통으로 · 동시에 쓸 코어는 설정 › 압축 · 성능에서 바꿀 수 있습니다."));
            f.Controls.Add(x);
        }

        // ── ④ 풀기 ──
        void BuildExtract(FlowLayoutPanel f)
        {
            var x = new TCard("풀기 기본값");
            var modes = new[] { "smart", "folder", "here" };
            var mode = new TCombo(340, I18n.T("똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"), I18n.T("항상 새 폴더에"), I18n.T("항상 압축 파일이 있는 곳에"));
            mode.SelectedIndex = Math.Max(0, Array.IndexOf(modes, Ops.ExtractMode));
            mode.SelectedIndexChanged += (s, e) => Kit.Set("extract.mode", modes[mode.SelectedIndex]);
            var cfs = new[] { "ask", "overwrite", "skip", "rename" };
            var cf = new TCombo(340, I18n.T("물어보기"), I18n.T("덮어쓰기"), I18n.T("건너뛰기"), I18n.T("이름 바꾸기"));
            cf.SelectedIndex = Math.Max(0, Array.IndexOf(cfs, Ops.ConflictMode));
            cf.SelectedIndexChanged += (s, e) => Kit.Set("conflict", cfs[cf.SelectedIndex]);
            var oa = new TCheck("탐색기 메뉴로 푼 뒤 폴더 열기") { Checked = Ops.OpenAfter };
            oa.CheckedChanged += (s, e) => Kit.Set("open.after", oa.Checked);
            KitForm.Row(x, "풀 위치", mode); KitForm.Row(x, "같은 이름이 있으면", cf); KitForm.Full(x, oa);
            KitForm.Full(x, KitForm.Sub("똑똑하게: 압축 파일 맨 위에 항목이 하나면 그대로, 여럿이면 압축 파일 이름의 새 폴더에 풀어 바탕 화면 · 다운로드가 어질러지지 않습니다."));
            f.Controls.Add(x);
            var y = new TCard("더 있어요");
            KitForm.Full(y, KitForm.Sub("다 푼 뒤 압축 파일을 휴지통으로 보내기는 설정 › 풀기에서 켤 수 있습니다."));
            f.Controls.Add(y);
        }

        // ── ⑤ 실험실 ──
        void BuildLabs(FlowLayoutPanel f)
        {
            var lab = new TCard("실험실", "모두 기본 꺼짐 · 설정 맨 아래에서도 켜고 끌 수 있습니다");
            foreach (var lb in Labs.All)
            {
                var it = lb;
                var cb = new TCheck("🧪 " + I18n.T(it.Name)) { Checked = !_shot && Labs.On(it.Id) };
                if (!_shot) cb.CheckedChanged += (s, e) =>
                {
                    if (cb.Checked == Labs.On(it.Id)) return;
                    // 시스템을 건드리는 것은 설정 페이지와 같은 경고 · 관리자 권한(UAC)을 그대로 거침
                    if (it.System) { cb.Checked = MainForm.SysToggle(this, it, cb.Checked); return; }
                    if (cb.Checked && it.Risky && !Dialogs.Confirm(this, I18n.T(it.Desc) + "\n\n" + I18n.T(Labs.Warning), "켜기", "취소", true, "🧪 " + I18n.T(it.Name))) { cb.Checked = false; return; }
                    Labs.Set(it.Id, cb.Checked);
                };
                KitForm.Full(lab, L.Stack(cb, L.Text(I18n.T(it.Desc) + (it.System ? "\n" + I18n.T("⚠ 시스템 설정을 바꿉니다 · 켤 때 경고와 관리자 권한(UAC)을 묻습니다") : ""), true, 680)));
            }
            f.Controls.Add(lab);
        }

        // ── ⑥ 준비 완료 ──
        void BuildDone(FlowLayoutPanel f)
        {
            var c = new TCard("고른 내용");
            string On(bool b) => I18n.T(b ? "켜짐" : "꺼짐");
            var fmts = Tar.Formats();
            int li = Array.IndexOf(MainForm.LevelVals, MainForm.Lv);
            var langs = new Dictionary<string, string> { ["auto"] = I18n.T("자동 (Windows 언어)"), ["ko"] = "한국어", ["en"] = "English" };
            var rows = new List<(string, string)>
            {
                ("테마", I18n.T(Kit.ThemeLabel(Kit.Get("theme", "auto")))),
                ("언어", langs.TryGetValue(Kit.Get("lang", "auto"), out var ln) ? ln : langs["auto"]),
                ("탐색기 메뉴", On(Shell.MenuOn) + " · " + I18n.T("보내기") + " " + On(Shell.SendToOn) + " · " + I18n.T("연결 프로그램") + " " + On(Shell.OpenWithOn)),
                ("자동 업데이트", On(Updater.AutoCheck)),
                ("압축", (fmts.FirstOrDefault(x => x.ext == MainForm.Fmt).name ?? MainForm.Fmt) + " · " + I18n.T(MainForm.LevelNames[li >= 0 ? li : 2]) + " · " + I18n.T(Ops.Each ? "각각 따로" : "하나로 묶기") + (Ops.VerifyAfter ? " · " + I18n.T("검사") : "")),
                ("풀기", I18n.T(Ops.ExtractMode == "folder" ? "항상 새 폴더에" : Ops.ExtractMode == "here" ? "항상 압축 파일이 있는 곳에" : "똑똑하게") + " · " + I18n.T(new Dictionary<string, string> { ["ask"] = "물어보기", ["overwrite"] = "덮어쓰기", ["skip"] = "건너뛰기", ["rename"] = "이름 바꾸기" }.TryGetValue(Ops.ConflictMode, out var cm) ? cm : "물어보기")),
                ("실험실", _shot ? I18n.F("{0}개 켜짐", 0) : I18n.F("{0}개 켜짐", Labs.All.Count(x => Labs.On(x.Id)))),
            };
            foreach (var (k, v) in rows) KitForm.Row(c, k, L.Text(v, false, 520));
            f.Controls.Add(c);
            var h = new TCard("이렇게 쓰세요");
            KitForm.Full(h, KitForm.Sub("• 파일 · 폴더를 ZipNow 창에 끌어다 놓으면 압축, 압축 파일을 놓으면 풉니다.\n• 탐색기에서 오른쪽 클릭 → 'ZipNow' 메뉴로 바로 압축 · 풀기.\n• 명령 줄: zipnow a 백업.zip 폴더  ·  zipnow x 받은파일.7z\n\n이 마법사는 설정 › 처음 설정 다시 에서 언제든 다시 열 수 있습니다."));
            f.Controls.Add(h);
        }

        // ═══════════ 여는 곳 ═══════════
        /// <summary>마법사 열기 (열자마자 '본 것'). 끝나면: 테마 · 언어가 바뀌었으면 창을 다시 만들고, 아니면 after</summary>
        public static void Open(IWin32Window owner, Action after)
        {
            Kit.Set("setup.done", true);
            string th0 = Kit.Get("theme", "auto"), lg0 = Kit.Get("lang", "auto");
            int step = 0; Point? at = null;
            while (true)
            {
                using (var w = new SetupWizard(step))
                {
                    if (at != null) { w.StartPosition = FormStartPosition.Manual; w.Location = at.Value; }
                    w.ShowDialog(owner);
                    if (w.RestartAt < 0) break;
                    step = w.RestartAt; at = w.Location;
                }
            }
            if (Kit.Get("theme", "auto") != th0 || Kit.Get("lang", "auto") != lg0) Kit.RequestRebuild();
            else after?.Invoke();
        }

        /// <summary>(개발 · 검수용) 모든 단계를 화면 밖에 그려 PNG 로:  ZipNow.exe --shot-setup &lt;폴더&gt; [--en]. 설정은 바꾸지 않음</summary>
        public static void Shot(string[] args)
        {
            string dir = args[1];
            Directory.CreateDirectory(dir);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            DevShot.On = true;
            I18n.Init(args.Contains("--en") ? "en" : "ko");
            foreach (var dark in new[] { false, true })
            {
                // 테마는 설정에 쓰지 않고 직접 고름 (ApplyTheme 과 같은 포인트 색)
                var t = (dark ? Theme.All[1] : Theme.All[0]).Clone();
                var bc = Kit.Meta.Brand;
                t.Accent = t.Dark ? Kit.Mix(bc, Color.White, 0.08) : Kit.Mix(bc, Color.Black, 0.06);
                t.AccentHover = Kit.Mix(t.Accent, Color.White, 0.12);
                t.AccentText = Kit.Luma(t.Accent) > 0.62 ? Color.Black : Color.White;
                T.Cur = t;
                for (int i = 0; i < Steps.Length; i++)
                {
                    using (var w = new SetupWizard(i, true))
                    {
                        w.StartPosition = FormStartPosition.Manual; w.Location = new Point(-30000, -30000);
                        w.Show(); Pump(500);
                        using (var bmp = new Bitmap(w.Width, w.Height))
                        {
                            w.DrawToBitmap(bmp, new Rectangle(Point.Empty, w.Size));
                            bmp.Save(Path.Combine(dir, "setup-" + (i + 1) + "-" + (dark ? "dark" : "light") + (I18n.En ? "-en" : "") + ".png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                        w.Close();
                    }
                }
            }
        }
        static void Pump(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(15); } }
    }
}
