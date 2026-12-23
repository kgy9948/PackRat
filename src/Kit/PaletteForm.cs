// 플러스 테마의 팔레트 창: 기본 팔레트 고르기 · 내 팔레트 만들기(색상환 · 한 가지 색 · 사진 · 무작위) · 대비 검사와 고치기 · 이름 · 순서 · 공유 코드.
// 미리 보기는 이 앱의 실제 메뉴와 컨트롤을 그 팔레트로 그린 것.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using NowKit.Themes;
using NowKit.UI;

namespace NowKit
{
    public sealed class PaletteForm : ThemedForm
    {
        static readonly string[] RoleKo = { "창 바탕", "칸 바탕", "칸 바탕 2", "선", "글자", "보조 글자", "포인트", "포인트 위 글자", "두 번째 포인트", "좋음", "주의", "위험" };
        readonly ThemedForm _main; bool _dark; Palette _p, _saved; readonly Stack<Palette> _undo = new Stack<Palette>(); Role _role = Role.Accent; bool _used, _loading;
        readonly PaletteList _list; readonly TSegment _side; readonly PictureBox _view; readonly Panel _edit; readonly RoleGrid _roles; readonly ColorWheel _wheel; readonly TInput _hex; readonly TSlider _radius, _fscale; readonly TSegment _dens; readonly TCheck _grad;
        readonly Label _warn; readonly TButton _fix, _undoB, _save, _use; readonly FlowLayoutPanel _warnRow; readonly System.Windows.Forms.Timer _draw = new System.Windows.Forms.Timer { Interval = 40 };

        /// <summary>창을 열고, 팔레트를 쓰기로 했으면 true (설정은 이미 저장됨)</summary>
        public static bool Open(ThemedForm main, bool dark) { using (var f = new PaletteForm(main, dark)) { f.ShowDialog(main); return f._used; } }

        public PaletteForm(ThemedForm main, bool dark)
        {
            _main = main; _dark = dark; var t = T.Cur;
            Text = "팔레트"; ShowMinMax = false; MinimizeBox = MaximizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Kit.ExePath); } catch { }
            var wa = Screen.FromControl(main ?? (Control)this).WorkingArea; ClientSize = new Size(Math.Min(T.Dpi(1000), wa.Width - 40), Math.Min(T.Dpi(720), wa.Height - 60)); MinimumSize = new Size(Math.Min(T.Dpi(820), wa.Width - 40), Math.Min(T.Dpi(480), wa.Height - 60));

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = t.Window, Padding = new Padding(T.Dpi(20), T.Dpi(10), T.Dpi(16), T.Dpi(14)) };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, T.Dpi(250))); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 왼쪽: 목록
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = t.Window, Margin = new Padding(0, 0, T.Dpi(16), 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _side = new TSegment("밝은 쪽", "어두운 쪽") { SelectedIndex = dark ? 1 : 0, Margin = new Padding(0, 0, 0, T.Dpi(8)) }; _side.SelectedIndexChanged += (s, e) => { if (_loading || (_side.SelectedIndex == 1) == _dark || !Leave()) return; _dark = _side.SelectedIndex == 1; Load_(Kit.PlusPalette(_dark)); FillList(); };
            _list = new PaletteList { Dock = DockStyle.Fill, Margin = Padding.Empty }; _list.Picked += p => { if (Leave()) { Load_(p); _list.SelectedId = p.Id; } };
            var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = new Padding(0, T.Dpi(8), 0, 0), Dock = DockStyle.Fill };
            tools.Controls.Add(Tool("\uE8C8", "복제", Duplicate)); tools.Controls.Add(Tool("\uE8AC", "이름 바꾸기", Rename)); tools.Controls.Add(Tool("\uE70E", "위로", () => Move(-1))); tools.Controls.Add(Tool("\uE70D", "아래로", () => Move(1))); tools.Controls.Add(Tool("\uE74D", "지우기", Delete));
            left.Controls.Add(_side, 0, 0); left.Controls.Add(_list, 0, 1); left.Controls.Add(tools, 0, 2);

            // 오른쪽: 미리 보기 + 고치기
            _edit = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = t.Window, Margin = Padding.Empty }; T.DarkScroll(_edit); T.DarkScroll(_list);
            var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = t.Window, Margin = Padding.Empty, Location = Point.Empty };
            var make = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = new Padding(0, 0, 0, T.Dpi(8)) };
            _undoB = new TButton("되돌리기", BtnKind.Normal, "\uE7A7") { Enabled = false }; _undoB.Click += (s, e) => Undo();
            make.Controls.Add(Do("한 가지 색으로", "\uE790", FromOne)); make.Controls.Add(Do("사진에서", "\uE8B9", FromPicture)); make.Controls.Add(Do("무작위", "\uE8B1", () => Change(Palette.Random(new Random().Next(), _dark), true))); make.Controls.Add(_undoB);
            _view = new PictureBox { Size = new Size(T.Dpi(660), T.Dpi(250)), SizeMode = PictureBoxSizeMode.Normal, BackColor = t.Window, Margin = new Padding(0, 0, 0, T.Dpi(10)) };
            _warn = new Label { AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), T.Dpi(10), 0) }; _fix = new TButton("읽히게 고치기", BtnKind.Normal, "\uE90F"); _fix.Click += (s, e) => Change(_p.Fixed());
            _warnRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = new Padding(0, 0, 0, T.Dpi(6)) }; _warnRow.Controls.Add(_fix); _warnRow.Controls.Add(_warn);
            var two = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = t.Window, Margin = Padding.Empty };
            _roles = new RoleGrid { Margin = new Padding(0, 0, T.Dpi(20), T.Dpi(8)) }; _roles.Picked += r => { _role = r; Sync(); };
            _wheel = new ColorWheel { Margin = new Padding(0, 0, T.Dpi(16), 0) }; _wheel.Changed += c => { if (_loading) return; var q = _p.Copy(); q[_role] = c; Change(q, false, _wheel.Dragging); };
            _hex = new TInput(110) { Margin = new Padding(0, T.Dpi(6), 0, 0) }; _hex.Box.MaxLength = 9; _hex.Box.AccessibleName = I18n.T("색 코드"); _hex.Box.TextChanged += (s, e) => { if (!_loading && Clr.TryHex(_hex.Box.Text, out int c) && _hex.Box.Text.Trim().TrimStart('#').Length == 6 && c != _p[_role]) { var q = _p.Copy(); q[_role] = c; Change(q); } };
            two.Controls.Add(_roles); two.Controls.Add(L.Stack(_wheel, _hex));
            var shape = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, BackColor = t.Window, Margin = new Padding(0, T.Dpi(4), 0, T.Dpi(6)) };
            _radius = new TSlider(0, 20, 190) { Format = v => v + "" }; _radius.ValueChanged += (s, e) => { if (!_loading) { var q = _p.Copy(); q.Radius = _radius.Value; Change(q); } };
            _fscale = new TSlider(80, 150, 190); _fscale.ValueChanged += (s, e) => { if (!_loading) { var q = _p.Copy(); q.FontScale = _fscale.Value; Change(q); } };
            _dens = new TSegment("촘촘", "보통", "넉넉"); _dens.SelectedIndexChanged += (s, e) => { if (!_loading) { var q = _p.Copy(); q.Density = _dens.SelectedIndex; Change(q); } };
            _grad = new TCheck("버튼에 두 색 섞기"); _grad.CheckedChanged += (s, e) => { if (!_loading) { var q = _p.Copy(); q.Gradient = _grad.Checked; Change(q); } };
            Label Cap(string s) => new Label { Text = s, AutoSize = true, ForeColor = t.SubText, BackColor = Color.Transparent, Margin = new Padding(0, T.Dpi(8), T.Dpi(10), 0) };
            shape.Controls.Add(Cap("모서리"), 0, 0); shape.Controls.Add(_radius, 1, 0); shape.Controls.Add(Cap("글자 크기"), 2, 0); shape.Controls.Add(_fscale, 3, 0); shape.Controls.Add(Cap("간격"), 0, 1); shape.Controls.Add(_dens, 1, 1); shape.Controls.Add(_grad, 3, 1); _dens.Margin = _grad.Margin = new Padding(0, T.Dpi(6), T.Dpi(6), 0);
            foreach (Control c in new Control[] { make, _view, _warnRow, two, shape }) col.Controls.Add(c);
            _edit.Controls.Add(col);
            void Wide() { int w = Math.Max(T.Dpi(420), _edit.ClientSize.Width - T.Dpi(8)); foreach (var c in new Control[] { make, _warnRow, two }) c.MaximumSize = new Size(w, 0); _warn.MaximumSize = new Size(Math.Max(T.Dpi(200), w - _fix.Width - T.Dpi(24)), 0); if (_view.Width != w) { _view.Width = w; Redraw(); } }
            _edit.Resize += (s, e) => Wide();

            // 아래: 공유 · 저장 · 쓰기
            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, BackColor = t.Window, Margin = new Padding(0, T.Dpi(10), 0, 0) }; bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var share = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = t.Window, Margin = Padding.Empty }; share.Controls.Add(Do("공유", "\uE72D", Share)); share.Controls.Add(Do("가져오기", "\uE896", Import));
            _use = new TButton("이 팔레트 쓰기", BtnKind.Primary); _use.Click += (s, e) => Use(); _save = new TButton("저장", BtnKind.Normal, "\uE74E"); _save.Click += (s, e) => Save(false); var close = new TButton("닫기", BtnKind.Normal); close.Click += (s, e) => Close(); if (t.Claude) close.Kind = BtnKind.Ghost;
            var right = new FlowLayoutPanel { AutoSize = true, BackColor = t.Window, Margin = Padding.Empty, WrapContents = false }; right.Controls.Add(close); right.Controls.Add(_save); right.Controls.Add(_use);
            bottom.Controls.Add(share, 0, 0); bottom.Controls.Add(right, 1, 0); root.Controls.Add(left, 0, 0); root.Controls.Add(_edit, 1, 0); root.Controls.Add(bottom, 0, 1); root.SetColumnSpan(bottom, 2); Controls.Add(root);

            _draw.Tick += (s, e) => { _draw.Stop(); Render(); }; FormClosed += (s, e) => { _draw.Dispose(); _view.Image?.Dispose(); };
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); else if (e.Control && e.KeyCode == Keys.Z && !_hex.Box.Focused) { Undo(); e.Handled = true; } else if (e.Control && e.KeyCode == Keys.S) { Save(false); e.Handled = true; } };
            FormClosing += (s, e) => { if (e.CloseReason == CloseReason.UserClosing && !Leave()) e.Cancel = true; };
            Load_(Kit.PlusPalette(dark)); FillList(); Shown += (s, e) => { Wide(); Render(); _list.Reveal(); };
        }
        TButton Do(string text, string icon, Action a) { var b = new TButton(text, BtnKind.Normal, icon) { Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)) }; b.Click += (s, e) => a(); return b; }
        readonly ToolTip _tip = new ToolTip();
        TButton Tool(string icon, string name, Action a) { var b = new TButton("", BtnKind.Normal) { AutoWidth = false, Width = T.Dpi(40), Margin = new Padding(0, 0, T.Dpi(6), T.Dpi(4)), AccessibleName = I18n.T(name) }; b.Text = icon; b.Font = new Font("Segoe MDL2 Assets", T.Pt(10f)); b.Click += (s, e) => a(); _tip.SetToolTip(b, I18n.T(name)); return b; }

        // ── 상태 ──
        bool Dirty => _saved == null || !_p.SameLook(_saved);
        void Load_(Palette p) { _p = p.Copy(); _saved = p; _undo.Clear(); Sync(); Redraw(); }
        bool _drag;
        void Change(Palette q, bool whole = false, bool drag = false)
        {
            if (q.SameLook(_p)) return;
            if (!(drag && _drag)) { if (_undo.Count > 200) { var keep = _undo.Take(100).Reverse().ToList(); _undo.Clear(); foreach (var k in keep) _undo.Push(k); } _undo.Push(_p); } _drag = drag;
            q.Id = _p.BuiltIn ? "" : _p.Id; q.Name = _p.BuiltIn ? "" : _p.Name; q.NameEn = null; if (whole) { q.Density = _p.Density; q.FontScale = _p.FontScale; }
            _p = q; Sync(); Redraw();
        }
        void Undo() { if (_undo.Count == 0) return; _p = _undo.Pop(); _drag = false; Sync(); Redraw(); }
        void Sync()
        {
            _loading = true;
            try
            {
                _roles.Set(_p, _role); int c = _p[_role]; _wheel.Color = c; if (!_hex.Box.Focused || !Clr.TryHex(_hex.Box.Text, out int now) || now != c) _hex.Box.Text = Clr.Hex(c);
                _radius.Value = _p.Radius; _fscale.Value = _p.FontScale; _dens.SelectedIndex = _p.Density; _grad.Checked = _p.Gradient; _undoB.Enabled = _undo.Count > 0; _save.Enabled = Dirty;
                var bad = _p.Issues(); _warnRow.Visible = bad.Count > 0;
                if (bad.Count > 0) { var w = bad.OrderBy(x => x.Ratio / x.Need).First(); _warn.Text = I18n.F("'{0}' 이(가) '{1}' 위에서 잘 안 보입니다 (대비 {2}, {3} 이상 필요)", I18n.T(RoleKo[(int)w.Fore]), I18n.T(RoleKo[(int)w.Back]), w.Ratio.ToString("0.0"), w.Need.ToString("0.#")) + (bad.Count > 1 ? " " + I18n.F("외 {0}곳", bad.Count - 1) : ""); }
            }
            finally { _loading = false; }
        }
        void FillList() { _list.Fill(Palette.Presets(_dark), Kit.Palettes.List.Where(p => p.Dark == _dark).ToList(), Kit.Palettes.List.Count); _list.SelectedId = _p.Id; }
        /// <summary>저장하지 않은 색이 있으면 물어봄 (true = 떠나도 됨)</summary>
        bool Leave()
        {
            if (_used || !Dirty || DevShot.On) return true;
            int r = Dialogs.Choose(this, "저장하지 않은 팔레트가 있습니다.", "저장", "버리기", "계속 고치기"); if (r == 0) return Save(false); if (r != 1) { _loading = true; _side.SelectedIndex = _dark ? 1 : 0; _loading = false; return false; }
            Load_(_saved ?? Kit.PlusPalette(_dark)); return true;
        }
        bool Save(bool asNew)
        {
            if (!asNew && !Dirty) return true; var q = _p.Copy();
            if (asNew || q.Id.Length == 0 || q.BuiltIn) { string n = Dialogs.Input(this, "팔레트 이름을 정해 주세요.", FreeName(q.Name), "팔레트 저장"); if (n == null) return false; q.Id = ""; q.NameEn = null; q.Name = n; }
            if (!Kit.Palettes.Save(q)) { Dialogs.Error(this, Kit.Palettes.List.Count >= PaletteBook.Max ? I18n.F("팔레트는 {0}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", PaletteBook.Max) : I18n.T("팔레트를 저장하지 못했습니다. 디스크 공간과 폴더 권한을 확인해 주세요.")); return false; }
            Load_(q); FillList(); _list.Reveal(); return true;
        }
        string FreeName(string b) { if (string.IsNullOrEmpty(b)) b = I18n.T("내 팔레트"); string n = b; for (int i = 2; Kit.Palettes.List.Any(p => p.Name == n); i++) n = b + " " + i; return n; }
        void Use()
        {
            if (Dirty && !Save(false)) return; Kit.SetPlusPalette(_p); string id = _dark ? "dark-plus" : "light-plus";
            if (ThemeIds.Canon(Kit.Get("theme", "auto")) == "auto") Kit.Set(Kit.SideKey(_dark), id); else Kit.Set("theme", id);
            _used = true; Close();
        }
        void Duplicate() { var q = _p.Copy(); q.Name = _p.Title(I18n.En); q.NameEn = null; q.Id = ""; _p = q; Save(true); }
        bool Mine(string what) { if (!_p.BuiltIn && _p.Id.Length > 0) return true; Dialogs.Info(this, I18n.T("기본 팔레트는 그대로 두고, 복제한 뒤에 바꿀 수 있습니다.")); return false; }
        void Rename() { if (!Mine("name")) return; string n = Dialogs.Input(this, "새 이름", _p.Name, "이름 바꾸기"); if (n == null) return; var q = Kit.Palettes.Find(_p.Id)?.Copy(); if (q == null) return; q.Name = n; if (Kit.Palettes.Save(q)) { _p.Name = _saved.Name = q.Name; FillList(); } }
        void Move(int d) { if (_p.BuiltIn || _p.Id.Length == 0) return; if (Kit.Palettes.Move(_p.Id, d)) { FillList(); _list.Reveal(); } }
        void Delete() { if (!Mine("delete") || !Dialogs.Confirm(this, I18n.F("'{0}' 팔레트를 지울까요? 이 팔레트를 쓰는 다른 Now 앱은 지금 색을 그대로 유지합니다.", _p.Name), "지우기", "취소", true)) return; Kit.Palettes.Delete(_p.Id); Load_(Palette.Preset(_dark ? "d3" : "l3")); FillList(); }

        // ── 만들기 ──
        void FromOne()
        {
            var w = new ColorWheel { Color = _p[Role.Accent], Margin = new Padding(0, 0, 0, T.Dpi(8)) }; var tint = new TSlider(0, 100, 300) { Value = 35 }; var pv = new PictureBox { Size = new Size(T.Dpi(210), T.Dpi(120)), Margin = new Padding(T.Dpi(20), 0, 0, 0) };
            Palette Made() => Palette.FromColor(w.Color, _dark, tint.Value / 100.0);
            void Show_() { var b = new Bitmap(pv.Width, pv.Height); using (var g = Graphics.FromImage(b)) { g.Clear(T.Cur.Window); PaletteArt.Paint(g, new RectangleF(1, 1, b.Width - 3, b.Height - 3), Made()); } var o = pv.Image; pv.Image = b; o?.Dispose(); }
            w.Changed += c => Show_(); tint.ValueChanged += (s, e) => Show_(); Show_();
            if (Dialogs.Custom(this, "한 가지 색으로", "색 하나를 고르면 바탕 · 글자 · 버튼 색을 어울리게 만듭니다.", new[] { "만들기", "취소" }, b => { b.Body.Controls.Add(L.Row(w, pv)); b.Body.Controls.Add(L.Row(L.Text("바탕에 색 입히기"), tint)); }, 520) == 0) Change(Made(), true);
        }
        void FromPicture()
        {
            string file; using (var d = new OpenFileDialog { Filter = I18n.T("사진") + "|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff" }) { if (d.ShowDialog(this) != DialogResult.OK) return; file = d.FileName; }
            int[] cs; try { cs = PictureColors(file); } catch (Exception ex) { Kit.Log("팔레트 사진: " + ex.Message); cs = new int[0]; }
            if (cs.Length == 0) { Dialogs.Error(this, "이 사진을 열지 못했습니다. PNG 나 JPG 로 바꿔서 다시 해 보세요."); return; }
            var row = new SwatchRow(cs);
            if (Dialogs.Custom(this, "사진에서", "사진에서 찾은 색입니다. 포인트로 쓸 색을 고르세요.", new[] { "만들기", "취소" }, b => b.Body.Controls.Add(row), 460) != 0) return;
            var p = Palette.FromColor(cs[row.Index], _dark, 0.5); int second = cs.Where((c, i) => i != row.Index).Select(c => (int?)c).FirstOrDefault(c => { Clr.ToLch(c.Value, out _, out double ch, out _); return ch > 0.04; }) ?? -1;
            if (second >= 0) { Clr.ToLch(second, out _, out double c2, out double h2); p[Role.Accent2] = Clr.FromLch(_dark ? 0.78 : 0.52, Math.Min(c2, 0.14), h2); p = p.Fixed(); }
            Change(p, true);
        }
        /// <summary>사진 파일의 대표 색 (작게 줄여서 셈)</summary>
        public static int[] PictureColors(string file)
        {
            using (var src = Image.FromFile(file)) using (var b = new Bitmap(64, 64, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(src, new Rectangle(0, 0, 64, 64)); }
                var px = new int[64 * 64]; for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) px[y * 64 + x] = b.GetPixel(x, y).ToArgb() & 0xFFFFFF; return Palette.Dominant(px);
            }
        }

        // ── 공유 ──
        void Share()
        {
            var q = _p.Copy(); if (q.Name.Length == 0) q.Name = I18n.T("내 팔레트"); q.Name = q.BuiltIn ? q.Title(I18n.En) : q.Name; string code = q.ToCode(); bool copy = false, file = false;
            var box = new TextBox { Multiline = true, ReadOnly = true, Text = code, Width = T.Dpi(470), Height = T.Dpi(120), BorderStyle = BorderStyle.None, BackColor = T.Cur.Surface2, ForeColor = T.Cur.Text, Font = T.Cur.Small, ScrollBars = ScrollBars.None, WordWrap = true };
            int r = Dialogs.Custom(this, "팔레트 공유", "이 코드를 다른 Now 앱(PC · Linux · Android)의 '가져오기' 에 붙여 넣으면 같은 팔레트가 됩니다.", new[] { "코드 복사", "파일로 저장", "닫기" }, b => b.Body.Controls.Add(box), 540); copy = r == 0; file = r == 1;
            if (copy) try { Clipboard.SetText(code); } catch (ExternalException) { Dialogs.Error(this, "클립보드를 쓸 수 없습니다. 잠시 뒤에 다시 해 보세요."); }
            if (file) using (var d = new SaveFileDialog { Filter = I18n.T("Now 팔레트") + "|*.nowpalette", FileName = string.Concat(q.Name.Split(Path.GetInvalidFileNameChars())) + ".nowpalette" }) if (d.ShowDialog(this) == DialogResult.OK) try { File.WriteAllText(d.FileName, code + "\n"); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialogs.Error(this, ex.Message); }
        }
        void Import()
        {
            string clip = ""; try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); } catch (ExternalException) { } if (Palette.FromCode(clip) == null) clip = "";
            var inp = new TextBox { Multiline = true, Text = clip, Width = T.Dpi(470), Height = T.Dpi(120), BorderStyle = BorderStyle.FixedSingle, BackColor = T.Cur.Input, ForeColor = T.Cur.InputText, Font = T.Cur.Small, MaxLength = 20000 };
            int r = Dialogs.Custom(this, "팔레트 가져오기", "NOWP1. 로 시작하는 공유 코드를 붙여 넣거나 .nowpalette 파일을 여세요.", new[] { "가져오기", "파일 열기", "취소" }, b => b.Body.Controls.Add(inp), 540); string code = inp.Text;
            if (r == 1) using (var d = new OpenFileDialog { Filter = I18n.T("Now 팔레트") + "|*.nowpalette;*.txt" }) { if (d.ShowDialog(this) != DialogResult.OK) return; try { code = new FileInfo(d.FileName).Length > 20000 ? "" : File.ReadAllText(d.FileName); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Dialogs.Error(this, ex.Message); return; } }
            else if (r != 0) return;
            var p = Palette.FromCode(code); if (p == null) { Dialogs.Error(this, "팔레트 코드가 아니거나 중간이 잘렸습니다. 코드를 처음부터 끝까지 다시 복사해 주세요."); return; }
            if (!Leave()) return; p.Id = ""; p.Name = FreeName(p.Name); if (!Kit.Palettes.Save(p)) { Dialogs.Error(this, I18n.F("팔레트는 {0}개까지 저장할 수 있습니다. 안 쓰는 것을 지워 주세요.", PaletteBook.Max)); return; }
            _dark = p.Dark; Load_(p); if (_side.SelectedIndex != (_dark ? 1 : 0)) _side.SelectedIndex = _dark ? 1 : 0; else FillList(); Load_(p); _list.SelectedId = p.Id; _list.Reveal();
        }

        // ── 미리 보기: 이 앱의 메뉴와 실제 컨트롤을 그 팔레트로 ──
        void Redraw() { if (!IsHandleCreated) return; _draw.Stop(); _draw.Start(); }
        void Render()
        {
            if (IsDisposed || _view.Width < 50) return;
            try { var b = Sample(Theme.FromPalette(_p), _view.Size, (_main as KitForm)?.NavItems); var o = _view.Image; _view.Image = b; o?.Dispose(); } catch (Exception ex) { Kit.Log("팔레트 미리 보기: " + ex.Message); }
        }
        /// <summary>테마 하나를 실제 컨트롤로 그린 그림 (지금 창의 테마는 그대로)</summary>
        public static Bitmap Sample(Theme th, Size size, IReadOnlyList<TNav.Item> nav = null)
        {
            var keep = T.Cur; T.Cur = th; Panel host = null;
            try
            {
                host = new Panel { Size = size, BackColor = th.Window };
                var n = new TNav { Dock = DockStyle.Left }; n.Items.AddRange((nav == null || nav.Count == 0 ? new[] { new TNav.Item { Key = "a", Text = "홈", Icon = "\uE80F" }, new TNav.Item { Key = "b", Text = "목록", Icon = "\uE8FD" }, new TNav.Item { Key = "c", Text = "설정", Icon = "\uE713" } } : nav.Where(i => !i.Separator).Take(5).ToArray())); n.SelectedKey = n.Items[0].Key;
                int x = n.Width + T.Dpi(18), w = Math.Max(T.Dpi(200), size.Width - x - T.Dpi(18));
                var head = new Label { Text = n.Items[0].Text, AutoSize = true, Font = th.Header, ForeColor = th.Text, BackColor = th.Window, Location = new Point(x, T.Dpi(12)) }; host.Controls.Add(head);
                var c = new TCard("미리 보기", "이 앱의 버튼과 글자가 이렇게 보입니다") { Location = new Point(x, T.Dpi(16) + head.PreferredHeight) }; c.SetWidth(w);
                KitForm.Full(c, L.Row(new TButton("확인", BtnKind.Primary), new TButton("취소"), new TButton("지우기", BtnKind.Danger), new TCheck("켜짐") { Checked = true }, new TCheck("꺼짐")));
                KitForm.Full(c, L.Row(new TInput(130) { Text = "입력 칸" }, new TCombo(120, "고르기"), new TSegment("하나", "둘")));
                KitForm.Full(c, L.Row(L.Color_("좋음", th.Good), L.Color_("주의", th.Warn), L.Color_("위험", th.Danger), L.Text("보조 글자", true), new TProgress(110) { Value = 0.6, Margin = new Padding(T.Dpi(8), T.Dpi(12), 0, 0) }));
                host.Controls.Add(c); host.Controls.Add(n); if (I18n.En) I18n.Apply(host);
                host.CreateControl(); host.PerformLayout(); c.PerformLayout();
                var b = new Bitmap(size.Width, size.Height); host.DrawToBitmap(b, new Rectangle(Point.Empty, size)); return b;
            }
            finally { host?.Dispose(); T.Cur = keep; }
        }
        protected override void Dispose(bool d) { if (d) _tip.Dispose(); base.Dispose(d); }
    }

    /// <summary>팔레트 목록 (그림 + 이름)</summary>
    sealed class PaletteList : Panel
    {
        readonly List<(Palette p, string head)> _rows = new List<(Palette, string)>(); string _sel; int _hot = -1; public event Action<Palette> Picked;
        public PaletteList() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); AutoScroll = true; BackColor = T.Cur.Window; TabStop = true; }
        int RowH => T.Dpi(54); int HeadH => T.Cur.Small.Height + T.Dpi(12);
        public string SelectedId { get => _sel; set { _sel = value; Invalidate(); } }
        public void Fill(IEnumerable<Palette> ready, List<Palette> mine, int total)
        {
            _rows.Clear(); _rows.Add((null, I18n.F("내 팔레트 ({0}/{1})", total, PaletteBook.Max))); foreach (var p in mine) _rows.Add((p, null)); if (mine.Count == 0) _rows.Add((null, "복제하거나 색을 바꾸면 여기에 생깁니다")); _rows.Add((null, "기본 팔레트")); foreach (var p in ready) _rows.Add((p, null));
            AutoScrollMinSize = new Size(0, _rows.Sum(H) + T.Dpi(4)); Invalidate();
        }
        int H((Palette p, string head) r) => r.p != null ? RowH : Math.Max(HeadH, TextRenderer.MeasureText(I18n.T(r.head), T.Cur.Small, new Size(Math.Max(T.Dpi(80), ClientSize.Width - T.Dpi(8)), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height + T.Dpi(10));
        int Hit(int y) { y -= AutoScrollPosition.Y; for (int i = 0, t = 0; i < _rows.Count; i++) { int h = H(_rows[i]); if (y < t + h) return _rows[i].p == null ? -1 : i; t += h; } return -1; }
        public void Reveal() { int t = 0; foreach (var r in _rows) { int h = H(r); if (r.p != null && r.p.Id == _sel) { int y = t + AutoScrollPosition.Y; if (y < 0 || y + h > ClientSize.Height) AutoScrollPosition = new Point(0, Math.Max(0, t - ClientSize.Height / 3)); return; } t += h; } }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Y); if (h != _hot) { _hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); int h = Hit(e.Y); if (h >= 0) Picked?.Invoke(_rows[h].p); base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); int d = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : 0; if (d == 0) return; int i = _rows.FindIndex(r => r.p != null && r.p.Id == _sel);
            for (i = i < 0 ? 0 : i + d; i >= 0 && i < _rows.Count; i += d) if (_rows[i].p != null) { Picked?.Invoke(_rows[i].p); Reveal(); break; }
        }
        protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = T.Cur; Theme.HQ(g); int y = AutoScrollPosition.Y;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i]; int h = H(r); if (y + h < 0 || y > Height) { y += h; continue; }
                if (r.p == null) { TextRenderer.DrawText(g, I18n.T(r.head), t.Small, new Rectangle(T.Dpi(2), y + T.Dpi(7), ClientSize.Width - T.Dpi(4), h - T.Dpi(7)), t.SubText, TextFormatFlags.NoPadding | TextFormatFlags.WordBreak); y += h; continue; }
                bool sel = r.p.Id == _sel; var box = new RectangleF(1, y + 1, ClientSize.Width - 4, h - 4);
                if (sel || i == _hot) using (var p = Theme.RoundRect(box, Math.Max(2, t.Radius))) { using (var b = new SolidBrush(sel ? t.Marker : t.Hover)) g.FillPath(b, p); if (sel) using (var pen = new Pen(t.Accent, 1.5f * T.DpiScale)) g.DrawPath(pen, p); }
                float ah = h - T.Dpi(16); PaletteArt.Paint(g, new RectangleF(T.Dpi(7), y + T.Dpi(6), ah * 1.75f, ah), r.p); int x = T.Dpi(7) + (int)(ah * 1.75f) + T.Dpi(10);
                TextRenderer.DrawText(g, r.p.Title(I18n.En), sel ? t.Bold : t.Font, new Rectangle(x, y, ClientSize.Width - x - T.Dpi(6), h - T.Dpi(3)), t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding); y += h;
            }
        }
    }

    /// <summary>색 자리 12개 (2열)</summary>
    sealed class RoleGrid : Control
    {
        static readonly string[] Ko = { "창 바탕", "칸 바탕", "칸 바탕 2", "선", "글자", "보조 글자", "포인트", "포인트 위 글자", "두 번째 포인트", "좋음", "주의", "위험" };
        Palette _p; Role _sel; int _hot = -1; public event Action<Role> Picked;
        public RoleGrid() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); int w = Ko.Max(s => TextRenderer.MeasureText(I18n.T(s), T.Cur.Font).Width) + T.Dpi(48); Size = new Size(w * 2, T.Fh(34) * 6); Cursor = Cursors.Hand; BackColor = T.Cur.Window; }
        public void Set(Palette p, Role r) { _p = p; _sel = r; Invalidate(); }
        Rectangle R(int i) => new Rectangle(i / 6 * (Width / 2), i % 6 * (Height / 6), Width / 2, Height / 6);
        int Hit(Point p) { for (int i = 0; i < 12; i++) if (R(i).Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != _hot) { _hot = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { int h = Hit(e.Location); if (h >= 0) Picked?.Invoke((Role)h); base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); int d = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Right ? 6 : e.KeyCode == Keys.Left ? -6 : 0; if (d != 0) Picked?.Invoke((Role)(((int)_sel + d + 12) % 12)); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; var t = T.Cur; Theme.HQ(g); if (_p == null) return; var bad = new HashSet<Role>(_p.Issues().Select(i => i.Fore));
            for (int i = 0; i < 12; i++)
            {
                var r = R(i); bool sel = (int)_sel == i; if (sel || i == _hot) using (var p = Theme.RoundRect(new RectangleF(r.X + 1, r.Y + 1, r.Width - T.Dpi(6), r.Height - T.Dpi(3)), Math.Max(2, t.Radius))) { using (var b = new SolidBrush(sel ? t.Marker : t.Hover)) g.FillPath(b, p); if (sel && Focused && ShowFocusCues) using (var pen = new Pen(t.Text, 1.5f * T.DpiScale)) g.DrawPath(pen, p); }
                int d = T.Dpi(20); var c = new RectangleF(r.X + T.Dpi(8), r.Y + (r.Height - d) / 2f - 1, d, d); using (var b = new SolidBrush(Theme.C(_p.C[i]))) g.FillEllipse(b, c); using (var pen = new Pen(bad.Contains((Role)i) ? t.Danger : t.Ctl, bad.Contains((Role)i) ? 2.2f * T.DpiScale : 1)) g.DrawEllipse(pen, c);
                TextRenderer.DrawText(g, I18n.T(Ko[i]), sel ? t.Bold : t.Font, new Rectangle(r.X + T.Dpi(36), r.Y, r.Width - T.Dpi(42), r.Height - T.Dpi(2)), t.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>색상환(각도 = 색상, 거리 = 채도) + 밝기 막대</summary>
    sealed class ColorWheel : Control
    {
        double _h, _s, _v = 1; Bitmap _bmp; double _bmpV = -1; int _drag; public event Action<int> Changed; public bool Dragging => _drag != 0;
        public ColorWheel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); Size = new Size(T.Dpi(210), T.Dpi(168)); Cursor = Cursors.Cross; BackColor = T.Cur.Window; AccessibleName = I18n.T("색상환"); }
        int D => Math.Min(Height, Width - T.Dpi(38)); RectangleF Bar => new RectangleF(D + T.Dpi(16), T.Dpi(4), T.Dpi(18), D - T.Dpi(8));
        public int Color
        {
            get => Hsv(_h, _s, _v);
            set { if (value == Hsv(_h, _s, _v)) return; double r = ((value >> 16) & 255) / 255.0, g = ((value >> 8) & 255) / 255.0, b = (value & 255) / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn; _v = mx; if (mx > 0) _s = d / mx; if (d > 0) _h = ((mx == r ? (g - b) / d + 6 : mx == g ? (b - r) / d + 2 : (r - g) / d + 4) * 60) % 360; Invalidate(); }
        }
        public static int Hsv(double h, double s, double v)
        {
            double F(double n) { double k = (n + h / 60) % 6; return v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))); } int B(double x) => (int)Math.Floor(x * 255 + 0.5); return Clr.Rgb(B(F(5)), B(F(3)), B(F(1)));
        }
        void Put(Point p, bool down)
        {
            var bar = Bar; if (down) _drag = p.X > bar.X - T.Dpi(6) ? 2 : 1; if (_drag == 0) return;
            if (_drag == 2) _v = 1 - Math.Max(0, Math.Min(1, (p.Y - bar.Y) / bar.Height));
            else { double r = D / 2.0 - 2, x = p.X - D / 2.0, y = p.Y - D / 2.0; _s = Math.Min(1, Math.Sqrt(x * x + y * y) / r); if (_s > 0.01) _h = (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360; if (_v < 0.02) _v = 1; }
            Invalidate(); Changed?.Invoke(Color);
        }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Put(e.Location, true); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (_drag != 0) Put(e.Location, false); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { if (_drag != 0) { _drag = 0; Changed?.Invoke(Color); } base.OnMouseUp(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Up || k == Keys.Down || k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        /// <summary>키보드: 좌우 = 색상, 상하 = 채도, PageUp/Down = 밝기</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); double q = e.Shift ? 5 : 1; if (e.KeyCode == Keys.Left) _h = (_h - q + 360) % 360; else if (e.KeyCode == Keys.Right) _h = (_h + q) % 360; else if (e.KeyCode == Keys.Up) _s = Math.Min(1, _s + q / 100); else if (e.KeyCode == Keys.Down) _s = Math.Max(0, _s - q / 100); else if (e.KeyCode == Keys.PageUp) _v = Math.Min(1, _v + q / 100); else if (e.KeyCode == Keys.PageDown) _v = Math.Max(0, _v - q / 100); else return; Invalidate(); Changed?.Invoke(Color);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        void Disc()
        {
            int d = D; double v = Math.Max(0.25, _v); if (_bmp != null && _bmp.Width == d && Math.Abs(_bmpV - v) < 0.004) return; _bmp?.Dispose(); _bmpV = v; _bmp = new Bitmap(d, d, PixelFormat.Format32bppArgb); var px = new int[d * d]; double r = d / 2.0;
            for (int y = 0; y < d; y++) for (int x = 0; x < d; x++) { double a = x + 0.5 - r, b = y + 0.5 - r, l = Math.Sqrt(a * a + b * b); if (l > r) continue; px[y * d + x] = (int)(Math.Min(1, r - l) * 255) << 24 | Hsv((Math.Atan2(b, a) * 180 / Math.PI + 360) % 360, Math.Min(1, l / (r - 2)), v); }
            var bd = _bmp.LockBits(new Rectangle(0, 0, d, d), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb); Marshal.Copy(px, 0, bd.Scan0, px.Length); _bmp.UnlockBits(bd);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Theme.HQ(g); g.Clear(T.BackOf(Parent)); Disc(); g.DrawImage(_bmp, 0, 0, _bmp.Width, _bmp.Height); double r = D / 2.0 - 2, a = _h * Math.PI / 180; float x = (float)(D / 2.0 + Math.Cos(a) * _s * r), y = (float)(D / 2.0 + Math.Sin(a) * _s * r), k = T.Dpi(7);
            using (var b = new SolidBrush(Theme.C(Color))) g.FillEllipse(b, x - k, y - k, k * 2, k * 2); using (var p = new Pen(System.Drawing.Color.Black, 3.2f * T.DpiScale)) g.DrawEllipse(p, x - k, y - k, k * 2, k * 2); using (var p = new Pen(System.Drawing.Color.White, 1.6f * T.DpiScale)) g.DrawEllipse(p, x - k, y - k, k * 2, k * 2);
            var bar = Bar; using (var path = Theme.RoundRect(bar, T.Dpi(5))) { using (var b = new LinearGradientBrush(RectangleF.Inflate(bar, 1, 1), Theme.C(Hsv(_h, _s, 1)), System.Drawing.Color.Black, 90f)) g.FillPath(b, path); using (var p = new Pen(T.Cur.Ctl)) g.DrawPath(p, path); }
            float by = bar.Y + (float)((1 - _v) * bar.Height); var kr = new RectangleF(bar.X - T.Dpi(4), by - T.Dpi(3), bar.Width + T.Dpi(8), T.Dpi(6)); using (var path = Theme.RoundRect(kr, T.Dpi(3))) { g.FillPath(Brushes.White, path); using (var p = new Pen(System.Drawing.Color.Black, 1.4f * T.DpiScale)) g.DrawPath(p, path); }
            if (Focused && ShowFocusCues) T.Focus(g, new RectangleF(0, 0, Width, Height), T.Dpi(6));
        }
        protected override void Dispose(bool d) { if (d) _bmp?.Dispose(); base.Dispose(d); }
    }

    /// <summary>색 몇 개 중 하나 고르기</summary>
    sealed class SwatchRow : Control
    {
        readonly int[] _c; public int Index;
        public SwatchRow(int[] c) { _c = c; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); Size = new Size(c.Length * T.Dpi(60) + 4, T.Dpi(60)); Cursor = Cursors.Hand; BackColor = T.Cur.Window; }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Index = Math.Max(0, Math.Min(_c.Length - 1, e.X / T.Dpi(60))); Invalidate(); base.OnMouseDown(e); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); Index = Math.Max(0, Math.Min(_c.Length - 1, Index + (e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Left ? -1 : 0))); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) { var g = e.Graphics; Theme.HQ(g); g.Clear(T.BackOf(Parent)); for (int i = 0; i < _c.Length; i++) { var r = new RectangleF(i * T.Dpi(60) + T.Dpi(4), T.Dpi(4), T.Dpi(48), T.Dpi(48)); using (var p = Theme.RoundRect(r, T.Dpi(8))) { using (var b = new SolidBrush(Theme.C(_c[i]))) g.FillPath(b, p); using (var pen = new Pen(i == Index ? T.Cur.Text : T.Cur.Border, i == Index ? 3 * T.DpiScale : 1)) g.DrawPath(pen, p); } } }
    }
}
