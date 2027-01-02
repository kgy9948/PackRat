using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NowKit;
using NowKit.UI;
using Path = System.IO.Path;

namespace ZipNow
{
    /// <summary>끌어다 놓는 곳 (눌러도 됨)</summary>
    sealed class DropZone : Button
    {
        protected override Type StyleKeyOverride => typeof(DropZone); readonly Rectangle _r;
        public DropZone(string title, string hint, Action click)
        {
            _r = new Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 2, StrokeDashArray = new() { 5, 4 }, Stroke = T.InputBorder, Fill = T.Surface }; var t = L.Bold(title, 18); t.TextAlignment = TextAlignment.Center; var h = L.Text(hint, true); h.TextAlignment = TextAlignment.Center;
            var p = new StackPanel { Spacing = 8, Margin = new Thickness(20, 34), VerticalAlignment = VerticalAlignment.Center, Children = { new TIcon("compress", 44, T.SubText) { HorizontalAlignment = HorizontalAlignment.Center }, t, h } }; Cursor = new Cursor(StandardCursorType.Hand); HorizontalAlignment = HorizontalAlignment.Stretch; Click += (s, e) => click(); Avalonia.Automation.AutomationProperties.SetName(this, I18n.T(title));
            Template = new FuncControlTemplate<DropZone>((o, s) => new Panel { Background = T.Clear, Children = { _r, p } });
        }
        public void Hot(bool on) { _r.Stroke = on || IsPointerOver ? T.Accent : T.InputBorder; _r.Fill = on ? T.AccentSoft : T.Surface; }
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == IsPointerOverProperty || e.Property == IsFocusedProperty) _r.Stroke = IsPointerOver || IsFocused ? T.Accent : T.InputBorder; }
    }

    sealed class MainWindow : KitWindow
    {
        /// <summary>압축 파일 안의 폴더 하나 (열 때 한 번에 만들어 둠: 항목이 많아도 빠르게)</summary>
        sealed class Node { public string Path = "", Leaf = ""; public Node Up; public readonly SortedDictionary<string, Node> Dirs = new(Comparer<string>.Create((a, b) => { int c = TList.Natural(a, b); return c != 0 ? c : string.CompareOrdinal(a, b); })); public readonly List<ZEntry> Files = new(); public long Size, Packed; public int Count; public bool Open; public int Depth => Up == null ? 0 : Up.Depth + 1; }
        Arc _arc; Node _root, _at; string _pending, _pw = "", _find = ""; readonly List<(string text, string path)> _recent = new(); TList _list; double _treeW = 215;

        public MainWindow() : base(1060, 720)
        {
            AddFillPage("browse", "압축 파일", "archive", Browse); AddPage("home", "압축 · 풀기", "compress", Home); AddFillPage("check", "검사", "shield", CheckP); ExtraSettings = More; Labs = LabCard; AddSettingsPage(); if (NowApp.Args.FirstOrDefault() == "--test") _testing = NowApp.Args.Skip(1).Select(JobWindow.Local).ToArray(); else _pending = NowApp.Args.FirstOrDefault(a => !a.StartsWith("--")); DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, (s, e) => { bool ok = !_dragging && e.DataTransfer.Contains(DataFormat.File) && Body.IsEnabled; e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None; Zone()?.Hot(ok); e.Handled = true; }); AddHandler(DragDrop.DragLeaveEvent, (s, e) => Zone()?.Hot(false));
            AddHandler(DragDrop.DropEvent, (s, e) => { Zone()?.Hot(false); if (_dragging || !Body.IsEnabled) return; var f = e.DataTransfer.TryGetFiles()?.Select(x => x.Path is { IsAbsoluteUri: true, IsFile: true } u ? u.LocalPath : null).Where(x => x != null).ToArray(); if (f?.Length > 0) Dispatcher.UIThread.Post(() => Safe(() => Dropped(f))); });
            AddHandler(KeyDownEvent, Keys, RoutingStrategies.Tunnel); Activated += (s, e) => { if (!Shot.On && _up2 && Body.IsEnabled) Do(() => AskEdits(false)); }; Closed += (s, e) => { _fsw?.Dispose(); _wt?.Stop(); };
#if NOWSHOT
            CheckJob.Demo(); Shot.Scenes["preset"] = w => { _ = PackUi.Choose(this, new[] { "/home/me/프로젝트", "/home/me/사진" }, ".zip", Preset.Auto, 5, new Guess.Result { Files = 2008, Bytes = 657L << 20, Sampled = 12L << 20, Rows = { new Guess.Row { Ext = ".zip", Kind = Preset.Loose, Size = 421L << 20, Seconds = 1.8 }, new Guess.Row { Ext = ".zip", Kind = Preset.Auto, Size = 402L << 20, Seconds = 3.4, Why = I18n.T("사진 · 동영상은 저장만, 글은 세게") }, new Guess.Row { Ext = ".zip", Kind = Preset.Tight, Size = 391L << 20, Seconds = 14 } } }); return Task.CompletedTask; };
            Shot.Scenes["bench"] = w => { var r = new BenchResult { Seconds = 15, Cores = 12, Memory = 32L << 30 }; int i = 0; foreach (var x in new[] { ".zip", ".7z", ".tar.zst" }) foreach (var k in Presets.Three) { r.Rows.Add(new BenchRow { Ext = x, Name = x.TrimStart('.'), Kind = k, Pack = 900 / (i % 3 * 8 + 1), Unpack = 1500 - i * 80, Percent = 41 - i * .9, Cores = 6 + i % 3 * 2, Memory = (80L + i * 40) << 20 }); i++; } _ = PackUi.Bench_(this, r); return Task.CompletedTask; };
            Shot.Scenes["compare"] = w => { _ = Tools.Result(this, "~/백업/프로젝트.zip", "~/프로젝트", new DiffResult { Rows = { new DiffRow { Name = "docs/설계.pdf", Kind = DiffKind.Differ, SizeA = 1200000, SizeB = 1250400, TimeA = new(2026, 12, 3), TimeB = new(2026, 12, 20) }, new DiffRow { Name = "build/옛 파일.so", Kind = DiffKind.OnlyA, SizeA = 220160, TimeA = new(2026, 12, 1) }, new DiffRow { Name = "assets/새 로고.png", Kind = DiffKind.OnlyB, SizeB = 88123, TimeB = new(2026, 12, 21) } } }); return Task.CompletedTask; };
            Shot.Scenes["guess"] = w => { _ = Tools.Pick(this, new Guess.Result { Files = 2008, Bytes = 657L << 20, Sampled = 24L << 20, Rows = { new Guess.Row { Ext = ".zip", Name = "ZIP", Size = 402L << 20, Seconds = 2.7 }, new Guess.Row { Ext = ".7z", Name = "7z", Size = 331L << 20, Seconds = 96 }, new Guess.Row { Ext = ".tar.zst", Name = "tar.zst", Size = 361L << 20, Seconds = 3.2 } } }); return Task.CompletedTask; };
            Shot.Scenes["split"] = w => { string f = Path.Combine(Path.GetTempPath(), "사진 2026.zip"); File.WriteAllBytes(f, new byte[3 << 20]); _ = Tools.Split(this, f); return Task.CompletedTask; }; Shot.Scenes["note"] = async w => { string d = Path.Combine(Path.GetTempPath(), "n.txt"), z = Path.Combine(Path.GetTempPath(), "백업.zip"); File.WriteAllText(d, "a"); Zip.Create(z, new[] { d }, Level.Normal, null, default); Zip.Update(z, null, null, null, Level.Normal, null, default, 0, null, null, null, "2026년 마지막 백업"); _ = Tools.NoteUi(this, z, true); await Task.Delay(300); };
            Shot.Scenes["open"] = w => { Demo(); ShowPage("browse"); return Task.CompletedTask; }; Shot.Scenes["home-recent"] = w => { Demo(); ShowPage("home"); return Task.CompletedTask; }; Shot.Scenes["conflict"] = w => { Demo(); ShowPage("browse"); _ = Dialogs.Choose(this, I18n.F("{0} 에 같은 이름의 파일이 {1}개 있습니다.", "~/문서/프로젝트", 3), "덮어쓰기", "건너뛰기", "이름 바꾸기", "취소"); return Task.CompletedTask; };
            Shot.Scenes["password"] = w => { _ = Dialogs.Input(this, "암호가 걸린 압축 파일입니다. 암호를 입력하세요.", "", "급여명세.zip", true); return Task.CompletedTask; }; Shot.Scenes["job"] = w => { _ = Dialogs.Progress(this, I18n.F("압축: {0}", "사진 2026.zip"), async (p, ct) => { p(0.62, "사진 2026/부산/IMG_2041.jpg"); await Task.Delay(60000, ct); }); return Task.CompletedTask; };
#endif
        }
        string[] _testing; CheckPage _check;
        void TestThese(IList<string> f, string pw = null) { CheckPage.Start(f, pw); ShowPage("check"); }
        Control CheckP() { _list = null; Actions(null); _check = new CheckPage(this, p => Gather(new[] { p }), OpenArchive); _zone = _check.Zone; return FillPage("압축 파일 검사", "깨지거나 잘린 곳, 빠진 조각을 찾습니다. 읽기만 하고 아무것도 고치지 않습니다.", _check); }
        DropZone Zone() => _zone; DropZone _zone; bool _dragging;
        async void Safe(Func<Task> f) { try { await f(); } catch (Exception ex) { Kit.Log("오류: " + ex); await Dialogs.Error(this, Nix.Say(ex)); } }
        void Do(Func<Task> f) => Safe(f);

        bool _up2;
        /// <summary>압축 파일 안에서 열어 고친 파일이 있으면 물어봄</summary>
        async Task<bool> AskEdits(bool closing) { string mine = null; bool ok = await Edits.Ask(this, closing, z => mine = z); if (mine != null && !closing && _arc?.Path == mine) Reopen(); return ok; }
        protected override bool MustAsk => !Shot.On && Edits.Waiting; protected override Task<bool> AskLeave() => AskEdits(true);
        protected override async Task OnReady() { await Task.Run(() => { Shell.Refresh(); Disk.Wipe(Path.Combine(Kit.CacheDir, "drag")); }); await AskEdits(false); _up2 = true; if (_testing is { Length: > 0 } tl) { _testing = null; TestThese(tl); } if (_pending is { } p) { _pending = null; await OpenArchive(JobWindow.Local(p)); } SyncWatch(); }
        public override void OnSecondInstance(string cwd, string[] args) { if (args.FirstOrDefault() == "--test") { var l = args.Skip(1).Select(x => x.StartsWith("file://") ? JobWindow.Local(x) : Path.GetFullPath(x, cwd)).ToArray(); if (l.Length > 0) Do(async () => { ShowPage("check"); await _check.Go(l); }); return; } if (args.FirstOrDefault(a => !a.StartsWith("--")) is { } p) Do(() => OpenArchive(p.StartsWith("file://") ? JobWindow.Local(p) : Path.GetFullPath(p, cwd))); }
        public override string UpdateBlock => Ops.Busy > 0 ? "압축하거나 푸는 중입니다. 끝난 뒤에 업데이트하세요." : null;
        void Keys(object s, KeyEventArgs e)
        {
            if (!Body.IsEnabled) return; bool typing = e.Source is TextBox; if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.O) { e.Handled = true; Do(PickArchive); return; } if (typing) return;
            if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.V && ZipNow.Labs.On("paste")) { e.Handled = true; Do(async () => { var f = Clipboard == null ? null : await Avalonia.Input.Platform.ClipboardExtensions.TryGetFilesAsync(Clipboard); var l = f?.Select(x => x.Path is { IsFile: true } u ? u.LocalPath : null).Where(x => x != null).ToArray(); if (l?.Length > 0) await Dropped(l, true); }); return; }
            if (Page != "browse" || _arc == null || _list == null) return; if (e.Key == Key.Delete && Editable) { e.Handled = true; Do(Delete); } else if (e.Key == Key.F2 && Editable) { e.Handled = true; Do(Rename); } else if (e.Key == Key.Back && _at.Up != null) { e.Handled = true; Go(_at.Up); } else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) { e.Handled = true; _search?.Focus(); }
        }

        // ── 압축 · 풀기 ──
                static string Fmt { get => Kit.Get("format", ".zip"); set => Kit.Set("format", value); } static int Lv { get => (int)Kit.GetNum("level", 5); set => Kit.Set("level", value); }
        void Home(StackPanel f)
        {
            Header(f, "압축 · 풀기", "파일이나 폴더를 놓으면 압축하고, 압축 파일을 놓으면 풉니다. 모든 코어를 써서 빠르게."); Actions(null, new PageAction("압축 파일 열기…", () => Do(PickArchive), true, "archive"), new PageAction("파일 고르기…", () => Do(PickFiles), false, "file"), new PageAction("폴더 고르기…", () => Do(PickFolder), false, "folder"), new PageAction("압축 파일 검사…", () => ShowPage("check"), false, "shield"));
            f.Children.Add(_zone = new DropZone("여기에 끌어다 놓으세요", "파일 · 폴더 → 아래 설정대로 압축   ·   압축 파일 → 똑똑하게 풀기", () => Do(PickFiles))); f.Children.Add(FormatCard(false));
            TButton guess = null; guess = new TButton("미리 재 보기…", BtnKind.Normal, null, () => Menus.Show(guess, ("파일…", "file", () => Do(() => GuessFirst(false))), ("폴더…", "folder", () => Do(() => GuessFirst(true))))); var mc = new TCard("더 할 수 있는 것"); void Tool(TButton b, string say) => mc.Full(L.Split(L.Text(say, true), b)); f.Children.Add(mc);
            Tool(new TButton("압축 파일 검사…", BtnKind.Normal, null, () => ShowPage("check")), "깨지거나 잘린 파일, 빠진 조각을 찾습니다. 여러 개도 폴더째도"); Tool(new TButton("성능 테스트…", BtnKind.Normal, null, () => Do(() => PackUi.Bench_(this))), "이 PC 가 형식마다 얼마나 빨리, 작게 압축하는지 잽니다");
            Tool(guess, "압축하기 전에 형식마다 크기와 시간을 어림합니다"); Tool(new TButton("비교…", BtnKind.Normal, null, () => Do(() => Tools.CompareUi(this, null))), "압축 파일이나 폴더 둘에서 다르거나 빠진 파일을 찾습니다"); Tool(new TButton("나눠 두기…", BtnKind.Normal, null, () => Do(() => Tools.Split(this, null))), "조각으로 나눠 여러 곳에 두고, 몇 개를 잃어도 되살립니다"); Tool(new TButton("조각 모으기…", BtnKind.Normal, null, () => Do(() => Gather(null))), "나눠 둔 조각(.stash)으로 원본을 되살립니다");
            if (_recent.Count > 0) { var rc = new TCard("최근 작업"); foreach (var (text, path) in _recent.AsEnumerable().Reverse().Take(6)) { string p = path; rc.Full(L.Split(L.Text(text), new TButton("열기", BtnKind.Normal, "folder", () => { if (File.Exists(p)) Kit.Reveal(p); else Kit.Open(p); }))); } f.Children.Add(rc); }
        }
        TCard FormatCard(bool wizard)
        {
            var c = new TCard(wizard ? null : "압축 설정", wizard ? null : "끌어다 놓거나 파일 관리자 메뉴로 압축할 때 씁니다"); var fmts = Tar.Formats(); var fc = new TCombo(200, fmts.Select(x => (object)x.name).ToArray()) { SelectedIndex = Math.Max(0, fmts.FindIndex(x => x.ext == Fmt)) }; var names = Presets.Three.Append(Preset.Own).ToArray(); var lv = new TSegment(names.Select(Presets.Name).ToArray()) { SelectedIndex = (int)Presets.Saved }; var psay = L.Text("", true); Action dshow = null; void Say() { psay.Text = Presets.Say(Presets.Saved); dshow?.Invoke(); } var (det, ds) = PackUi.Details(() => Fmt, () => Presets.Saved, () => Lv, v => { Lv = v; Presets.Saved = Preset.Own; if (lv.SelectedIndex != 3) lv.SelectedIndex = 3; else Say(); }); dshow = ds; var more = new TCheck("자세히") { Checked = Presets.Saved == Preset.Own }; det.IsVisible = more.Checked; more.CheckedChanged += (s, e) => det.IsVisible = more.Checked; Say(); var pw = new TInput(240, "없으면 비워 두기", _pw, 1, true) { HorizontalAlignment = HorizontalAlignment.Left }; var note = Sub("");
            void Note() { string e = fmts[Math.Max(0, fc.SelectedIndex)].ext; pw.IsEnabled = true; note.Text = I18n.T(e == ".zip" ? "ZIP: 어디서나 열림. 파일마다 다른 코어에서 동시에 압축합니다. 암호를 넣으면 AES-256 으로 잠급니다." : e == ".7z" ? Tar.CanLock(".7z") ? "7z: 압축률이 가장 좋지만 느립니다. 암호를 넣으면 파일 이름까지 잠급니다." : "7z: 압축률이 가장 좋지만 느립니다. 암호를 넣으면 ZIP(AES-256)으로 만듭니다 (7-Zip 을 설치하면 7z 에도 걸 수 있음)." : e == ".rar" ? "RAR: 설치된 rar 명령으로 만듭니다." : (e == ".tar.gz" ? "tar.gz: 어느 리눅스에서나 열림. 여러 코어 사용." : e == ".tar.zst" ? "tar.zst: 빠르고 압축률도 좋음. 여러 코어 사용." : e == ".tar.xz" ? "tar.xz: 압축률이 좋고 여러 코어 사용." : e == ".tar" ? "tar: 압축하지 않고 묶기만 합니다." : "tar.bz2: 옛 형식입니다. 새로 만들 때는 tar.zst 가 더 빠르고 작습니다.") + " 암호를 넣으면 ZIP 으로 만듭니다."); if (!Archive.PasswordOk(pw.Text)) note.Text += "\n" + I18n.T(Archive.PasswordRule); }
            fc.SelectedIndexChanged += (s, e) => { if (fc.SelectedIndex < 0) return; Fmt = fmts[fc.SelectedIndex].ext; Note(); Say(); }; lv.SelectedIndexChanged += (s, e) => { Presets.Saved = names[Math.Max(0, lv.SelectedIndex)]; if (Presets.Saved == Preset.Own) more.Checked = true; Say(); }; pw.TextChanged += (s, e) => { _pw = pw.Text ?? ""; Note(); }; Note();
            var each = new TSegment("하나로 묶기", "각각 따로") { SelectedIndex = Ops.Each ? 1 : 0 }; each.SelectedIndexChanged += (s, e) => Kit.Set("compress.each", each.SelectedIndex == 1 ? true : null); c.Row("형식", fc).Row("세기", lv).Full(psay); if (!wizard) { var ask = new TCheck("압축하기 전에 크기와 시간을 보고 고르기") { Checked = PackUi.Ask }; ask.CheckedChanged += (s, e) => PackUi.Ask = ask.Checked; c.Full(more, det, ask); } c.Row("여러 개를 놓으면", each); if (!wizard) c.Row("암호 (선택)", pw); return c.Full(note);
        }

        async Task PickFiles() { if (await Files.Open(this, "압축할 파일", true) is { Length: > 0 } f) await Compress(f); }
        async Task PickFolder() { if (await Files.Folder(this, "압축할 폴더") is { } d) await Compress(new[] { d }); }
        async Task PickArchive() { if (await Files.Open(this, "압축 파일 열기", false, null, ("압축 파일", Archive.OpenExts.SelectMany(e => new[] { "*" + e, "*" + e.ToUpperInvariant() }).ToArray()), ("모든 파일", new[] { "*" })) is { Length: > 0 } f) await OpenArchive(f[0]); }
        async Task GuessFirst(bool folder) { var fs = folder ? await Files.Folder(this, "재 볼 폴더") is { } d ? new[] { d } : null : await Files.Open(this, "재 볼 파일", true); if (fs == null || fs.Length == 0) return; if (await Tools.GuessUi(this, fs, Presets.Of(Presets.Saved, Fmt, Lv)) is { } ext) await Compress(fs, ext, false); }
        static bool Pieces(IList<string> f) => f.Count > 0 && f.All(x => x.EndsWith(Stash.Ext, StringComparison.OrdinalIgnoreCase) && File.Exists(x));
        async Task Gather(IList<string> files)
        {
            if (await Tools.Gather(this, files) is not { } r) return; _recent.Add((I18n.F("{0} 되살림", Path.GetFileName(r)), r)); if (Page == "home") RefreshPage(); string msg = I18n.F("{0} 되살림 — 원본과 똑같은지 확인했습니다", Path.GetFileName(r));
            if (ZipNow.Labs.ArchiveName(r)) Banner(msg, ("열기", () => Do(() => OpenArchive(r)), true), ("폴더에서 보기", () => Kit.Reveal(r), false), ("닫기", () => Banner(null), false)); else Banner(msg, ("폴더에서 보기", () => Kit.Reveal(r), true), ("닫기", () => Banner(null), false));
        }
        async Task Dropped(string[] f, bool paste = false)
        {
            if (Pieces(f)) { await Gather(f); return; }
            if (Page == "check" && !paste && _check != null) { await _check.Go(f); return; }
            if (Page == "browse" && !paste) { if (Editable && (f.Length > 1 || !Archive.IsArchive(f[0]))) { int k = await Dialogs.Choose(this, I18n.F("{0}개 항목을 {1} 에 넣을까요, 새 압축 파일로 만들까요?", f.Length, Path.GetFileName(_arc.Path)), "이 ZIP 에 넣기", "새로 압축", "취소"); if (k == 0) await Add(f); else if (k == 1) await Compress(f); return; } if (f.Length == 1 && Archive.IsArchive(f[0])) { await OpenArchive(f[0]); return; } }
            if (f.All(Archive.IsArchive)) foreach (var p in f) await Extract(p); else await Compress(f);
        }
        async Task Compress(IList<string> files, string ext = null, bool? ask = null)
        {
            var rs = await Ops.Compress(this, files, ext ?? Fmt, Presets.Saved, Lv, _pw, null, ask ?? PackUi.Ask); if (rs == null) return; string msg = null; foreach (var r in rs.Where(x => File.Exists(x.Output))) { msg = Made(r, r.Bytes); _recent.Add((msg, r.Output)); } if (msg == null) return; if (rs.Count > 1) msg = I18n.F("압축 파일 {0}개를 만들었습니다 — 각각 따로", rs.Count);
            string last = rs.Last().Output; Banner(msg, ("폴더에서 보기", () => Kit.Reveal(last), true), ("닫기", () => Banner(null), false)); if (Page == "home") RefreshPage();
        }
        static string Made(OpResult r, long before) => I18n.F("{0} 만듦 — {1} → {2} · {3}초", Path.GetFileName(r.Output), Kit.Size(before), Kit.Size(new FileInfo(r.Output).Length), r.Time.TotalSeconds.ToString("0.0")) + (r.Verified == true ? "  ·  " + I18n.T("검사 통과") : "") + (string.IsNullOrEmpty(r.Why) ? "" : "  ·  " + Presets.Name(Preset.Auto) + ": " + r.Why);
        async Task Extract(string path) { var r = await Ops.Extract(this, path, null, null, null, false); if (r == null) return; Told(I18n.F("{0} 풀었음 — {1}", Path.GetFileName(path), Ops.Summary(r)), r.Output); }
        void Told(string msg, string path) { _recent.Add((msg, path)); Banner(msg, ("열기", () => Kit.Open(path), true), ("닫기", () => Banner(null), false)); if (Page == "home") RefreshPage(); }

        async Task OpenArchive(string path) { if (!File.Exists(path)) { if (Directory.Exists(path)) { await Compress(new[] { path }); return; } await Dialogs.Error(this, I18n.F("찾을 수 없음: {0}", path)); return; } if (Pieces(new[] { path })) { await Gather(new[] { path }); return; } if (await Ops.Open(this, path) is { } a) { Set(a); ShowPage("browse"); Warn(); } }
        /// <summary>풀기 전에 조심할 것이 있으면 위에 한 줄로</summary>
        void Warn() { var f = _arc?.Finds; if (f != null && Look.Short(f) is { } s) Banner(s, ("자세히", () => Do(() => Dialogs.Info(this, Look.Text(f) + "\n\n" + I18n.T("이름과 목록만 본 것입니다. 바이러스 검사는 아닙니다."), "조심할 것")), true), ("닫기", () => Banner(null), false)); else Banner(null); }
        async Task Rename() { if (!Editable) return; var t = _list?.SelectedRow?.Tag; string from = t is ZEntry z ? z.Name : (t as Node)?.Path; if (from == null) { await Dialogs.Info(this, "이름을 바꿀 파일이나 폴더를 하나 고르세요."); return; } if (await Tools.RenameUi(this, _arc.Path, from) is not { } to) return; Reopen(); Banner(I18n.F("이름을 바꿨습니다: {0}", to), ("닫기", () => Banner(null), false)); }
        async Task EditNote() { if (await Tools.NoteUi(this, _arc.Path, Editable)) { Reopen(); Banner(I18n.T("메모를 적었습니다"), ("닫기", () => Banner(null), false)); } }
        void Set(Arc a, string keep = null)
        {
            _arc = a; _find = ""; _root = _at = new Node { Open = true }; if (a == null) return; _root.Leaf = Path.GetFileName(a.Path); var all = new Dictionary<string, Node> { [""] = _root };
            Node Dir(string p) { if (all.TryGetValue(p, out var n)) return n; int i = p.LastIndexOf('/'); var up = Dir(i < 0 ? "" : p.Substring(0, i)); n = new Node { Path = p, Leaf = i < 0 ? p : p.Substring(i + 1), Up = up }; up.Dirs[n.Leaf] = n; return all[p] = n; }
            foreach (var e in a.Entries) { string p = e.Name.TrimEnd('/'); if (p.Length == 0) continue; if (Look.Endless(e.Name)) { _root.Files.Add(e); continue; } if (e.IsDir) { Dir(p); continue; } int i = p.LastIndexOf('/'); var d = Dir(i < 0 ? "" : p.Substring(0, i)); d.Files.Add(e); for (var n = d; n != null; n = n.Up) { n.Size += e.USize; n.Packed += Math.Max(0, e.CSize); n.Count++; } }
            if (keep != null && all.TryGetValue(keep, out var k)) _at = k; else if (_root.Files.Count == 0 && _root.Dirs.Count == 1) _at = _root.Dirs.Values.First(); for (var n = _at; n != null; n = n.Up) n.Open = true;
        }

        // ── 압축 파일 (폴더 트리 · 목록) ──
        bool Editable => _arc is { Kind: ArcKind.Zip, Native: true, Broken: null } && !_arc.Encrypted && !_arc.Split; TInput _search; TextBlock _crumb; TButton _up; ListBox _tree; bool _sync;
        static string Kind(Arc a) => a.Kind == ArcKind.Zip ? "ZIP" : Path.GetExtension(a.Path).TrimStart('.').ToUpperInvariant();
        static string Ratio(long p, long u) => u > 0 && p >= 0 ? Math.Min(999, p * 100 / u) + "%" : "";
        Control Browse()
        {
            _list = null; if (_arc == null)
            {
                Actions(null, new PageAction("압축 파일 열기…", () => Do(PickArchive), true, "archive")); _zone = new DropZone("압축 파일을 열거나 여기에 끌어다 놓으세요", "압축 파일 → 안을 보고 골라서 풀기   ·   파일 · 폴더 → 새로 압축", () => Do(PickArchive)) { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 660, MinHeight = 240, Margin = new Thickness(0, 0, 0, 40) };
                return FillPage("압축 파일", "열린 압축 파일이 없습니다.", _zone);
            }
            _zone = null; Actions(null, new PageAction("모두 풀기", () => Do(ExtractAll), true, "extract"), new PageAction("골라 풀기", () => Do(ExtractSelected)));
            TButton B(string t, string icon, Action a, bool on = true, string tip = null) => new(t, BtnKind.Normal, icon, a, tip) { IsEnabled = on }; TButton conv = null, neu = null, more = null; string no = Editable ? null : _arc.Encrypted ? "암호가 걸린 압축 파일은 고칠 수 없습니다" : _arc.Broken != null ? "손상된 압축 파일은 고칠 수 없습니다" : "ZIP 만 고칠 수 있습니다";
            conv = B("변환", "refresh", () => Menus.Show(conv, Tar.Formats().Where(x => !_arc.Path.EndsWith(x.ext, StringComparison.OrdinalIgnoreCase)).Select(x => (I18n.F("{0} 로 바꾸기", x.name), (string)null, (Action)(() => Do(() => ConvertTo(x.ext))))).ToArray())); neu = B("새로 압축", "plus", () => Menus.Show(neu, ("파일 압축…", "file", () => Do(PickFiles)), ("폴더 압축…", "folder", () => Do(PickFolder)), (null, null, null), ("압축 설정…", "settings", () => ShowPage("home"))));
            more = B("", "more", () => Menus.Show(more, ("위치 보기", "folder", () => Kit.Reveal(_arc.Path)), ("정보", "info", () => Do(Info)), (null, null, null), ("이름 바꾸기…  (F2)", "edit", Editable ? () => Do(Rename) : null), ("메모…", "file", _arc.Kind == ArcKind.Zip ? () => Do(EditNote) : null), ("이 압축 파일과 비교…", "search", () => Do(() => Tools.CompareUi(this, _arc))), ("이 압축 파일 나눠 두기…", "archive", () => Do(() => Tools.Split(this, _arc.Path))), (null, null, null), ("닫기", "close", () => { Set(null); _arc = null; RefreshPage(); })), true, "더 보기"); var tools = L.Row(B("열기", "archive", () => Do(PickArchive)), neu, B("넣기", "upload", () => Do(async () => { if (await Files.Open(this, I18n.F("{0} 에 넣을 파일", Path.GetFileName(_arc.Path)), true) is { Length: > 0 } f) await Add(f); }), Editable, no), B("지우기", "trash", () => Do(Delete), Editable, no), B("검사", "shield", () => TestThese(new[] { _arc.Path }, _arc.Password)), conv, more);

            _up = new TButton("", BtnKind.Normal, "up", () => { if (_at.Up != null) Go(_at.Up); }, "위 폴더로"); _crumb = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Medium, Foreground = T.Text, FontSize = T.FontSize, Margin = new Thickness(10, 0), TextTrimming = TextTrimming.PrefixCharacterEllipsis }; _search = new TInput(220, "이름으로 찾기", _find); _search.TextChanged += (s, e) => { _find = _search.Text ?? ""; Fill(); };
            DockPanel.SetDock(_up, Dock.Left); DockPanel.SetDock(_search, Dock.Right); var path = new DockPanel { Margin = new Thickness(0, 0, 0, 8), Children = { _up, _search, _crumb } }; DockPanel.SetDock(path, Dock.Top);
            var list = _list = new TList { EmptyText = "빈 폴더입니다" }; list.Col("이름", 160).Col("크기", 82, 1).Col("압축 크기", 88, 1).Col("비율", 58, 1).Col("수정한 날짜", 130); list.RowActivated += r => { if (r.Tag is Node n) Go(n); else if (r.Tag is ZEntry z) Do(() => OpenEntry(z)); };
            Menus.Context(list, () => list.SelectedRows.Count == 0 ? null : new (string, string, Action)[] { ("열기", "external", () => { if (list.SelectedRow?.Tag is Node n) Go(n); else if (list.SelectedRow?.Tag is ZEntry z) Do(() => OpenEntry(z)); }), ("고른 항목 풀기…", "extract", () => Do(ExtractSelected)), (null, null, null), ("이름 바꾸기…  (F2)", "edit", Editable ? () => Do(Rename) : null), ("ZIP 에서 지우기", "trash", Editable ? () => Do(Delete) : null) }); DragOut(list);
            Control body = new DockPanel { Children = { path, list } }; if (Bounds.Width == 0 || Bounds.Width >= 820) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions(_treeW + ",10,*") }; var sp = new GridSplitter { Background = T.Clear, ResizeDirection = GridResizeDirection.Columns }; Grid.SetColumn(sp, 1); Grid.SetColumn(body, 2); g.ColumnDefinitions[0].MinWidth = 130; g.ColumnDefinitions[2].MinWidth = 300; g.Children.Add(Tree()); g.Children.Add(sp); g.Children.Add(body); g.LayoutUpdated += (s, e) => _treeW = g.ColumnDefinitions[0].Width.Value; body = g; } else _tree = null; Fill();
            return FillPage(Path.GetFileName(_arc.Path), I18n.F("{0} · 파일 {1}개 · {2} → {3} ({4}%)", Kind(_arc), _arc.FileCount.ToString("N0"), Kit.Size(_arc.Total), Kit.Size(_arc.Packed), _arc.Total > 0 ? _arc.Packed * 100 / _arc.Total : 100) + (_arc.Broken != null ? " · " + I18n.T("손상됨: 찾아낸 항목만 보입니다") : ""), body, tools);
        }
        void Go(Node n) { _at = n; for (var u = n.Up; u != null; u = u.Up) u.Open = true; _find = ""; if (_search != null && _search.Text != "") _search.Text = ""; else Fill(); }
        void Fill()
        {
            if (_list == null) return; string q = _find.Trim(); var rows = new List<TRow>(); TRow File_(ZEntry e, string name) => new TRow(e, Look.Show(name), e.IsLink ? I18n.T("링크") : Kit.Size(e.USize), e.CSize >= 0 && !e.IsLink ? Kit.Size(e.CSize) : "", e.IsLink ? "" : Ratio(e.CSize, e.USize), e.Time == default ? "" : e.Time.ToString("yyyy-MM-dd HH:mm")) { Icon = e.IsLink ? "link" : e.Encrypted ? "lock" : IconOf(e.Name) }.K("1" + name.ToLowerInvariant(), e.USize, e.CSize, e.USize > 0 ? e.CSize * 100 / e.USize : 0, e.Time);
            if (q.Length > 0) { rows.AddRange(_arc.Entries.Where(x => !x.IsDir && x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(5000).Select(e => File_(e, e.Name))); _crumb.Text = I18n.F("'{0}' 찾은 결과", q); }
            else { rows.AddRange(_at.Dirs.Values.Select(d => new TRow(d, Look.Show(d.Leaf), Kit.Size(d.Size), d.Packed > 0 ? Kit.Size(d.Packed) : "", d.Packed > 0 ? Ratio(d.Packed, d.Size) : "", "") { Icon = "folder", IconBrush = T.Accent }.K("0" + d.Leaf.ToLowerInvariant(), d.Size, d.Packed, -1L, DateTime.MinValue))); rows.AddRange(_at.Files.OrderBy(f => f.Name, Comparer<string>.Create(TList.Natural)).Select(e => File_(e, e.Name.Substring(e.Name.TrimEnd('/').LastIndexOf('/') + 1)))); _crumb.Text = _root.Leaf + (_at.Up != null ? "  ›  " + _at.Path.Replace("/", "  ›  ") : ""); }
            _list.EmptyText = q.Length > 0 ? "찾은 파일이 없습니다" : "빈 폴더입니다"; _list.SetRows(rows); _up.IsEnabled = _at.Up != null && q.Length == 0; FillTree();
        }
        static string IconOf(string n) => Path.GetExtension(n).ToLowerInvariant() switch { ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".bmp" or ".heic" or ".avif" => "image", ".mp3" or ".flac" or ".ogg" or ".wav" or ".m4a" or ".opus" => "music", ".mp4" or ".mkv" or ".webm" or ".mov" or ".avi" => "video", ".zip" or ".7z" or ".rar" or ".gz" or ".xz" or ".zst" or ".tar" or ".bz2" => "archive", ".sh" or ".exe" or ".appimage" => "terminal", _ => "file" };

        Control Tree()
        {
            _tree = new ListBox { Background = T.Clear, BorderThickness = new Thickness(0), Padding = new Thickness(4), SelectionMode = SelectionMode.Single }; _tree.ItemContainerTheme = new Avalonia.Styling.ControlTheme(typeof(ListBoxItem)) { Setters = { new Avalonia.Styling.Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBoxItem>((o, s) => new Avalonia.Controls.Presenters.ContentPresenter { Name = "PART_ContentPresenter", [!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = o[!ContentControl.ContentProperty], [!Avalonia.Controls.Presenters.ContentPresenter.ContentTemplateProperty] = o[!ContentControl.ContentTemplateProperty] }.RegisterInNameScope(s))) } };
            _tree.ItemTemplate = new FuncDataTemplate<Node>((n, _) => n == null ? null : Item(n)); _tree.SelectionChanged += (s, e) => { if (!_sync && _tree.SelectedItem is Node n && n != _at) Go(n); }; _tree.KeyDown += (s, e) => { if (_tree.SelectedItem is not Node n) return; if (e.Key == Key.Right && !n.Open && n.Dirs.Count > 0) { n.Open = true; FillTree(); e.Handled = true; } else if (e.Key == Key.Left && n.Open && n.Up != null) { n.Open = false; FillTree(); e.Handled = true; } };
            return new Border { Background = T.Surface, BorderBrush = T.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(T.CardRadius), ClipToBounds = true, Child = _tree };
        }
        Control Item(Node n)
        {
            bool on = n == _at; var arrow = new TIcon(n.Open ? "down" : "right", 14, T.SubText) { Opacity = n.Dirs.Count > 0 ? 1 : 0, IsHitTestVisible = true }; var hit = new Border { Background = T.Clear, Width = 22, Height = 28, Child = arrow }; hit.PointerPressed += (s, e) => { if (n.Dirs.Count == 0 || n.Up == null) return; e.Handled = true; n.Open = !n.Open; FillTree(); };
            var t = new TextBlock { Text = Look.Show(n.Leaf, 120), Foreground = T.Text, FontSize = T.FontSize, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 6, 0) }; var ic = new TIcon(n.Up == null ? "archive" : "folder", 17, T.Accent); foreach (var c in new Control[] { hit, ic }) DockPanel.SetDock(c, Dock.Left);
            var b = new Border { Background = on ? T.Marker : T.Clear, CornerRadius = new CornerRadius(Math.Min(6, T.Radius)), Height = 30, Padding = new Thickness(Math.Min(8, n.Depth) * 14, 0, 0, 0), Child = new DockPanel { Children = { hit, ic, t } } }; b.PointerEntered += (s, e) => { if (n != _at) b.Background = T.Hover; }; b.PointerExited += (s, e) => { if (n != _at) b.Background = T.Clear; }; Avalonia.Automation.AutomationProperties.SetName(b, n.Leaf); return b;
        }
        void FillTree() { if (_tree == null || _root == null) return; var l = new List<Node>(); void Walk(Node n) { l.Add(n); if (n.Open) foreach (var d in n.Dirs.Values) Walk(d); } Walk(_root); _sync = true; _tree.ItemsSource = l; _tree.SelectedItem = _at; _tree.ScrollIntoView(_at); _sync = false; }

        List<string> Selected() { var r = new List<string>(); foreach (var row in _list.SelectedRows) if (row.Tag is ZEntry z) r.Add(z.Name); else if (row.Tag is Node n) r.Add(n.Path + "/"); return r; }
        async Task Info() { string nt = ""; if (_arc.Kind == ArcKind.Zip && File.Exists(_arc.Path)) try { nt = Zip.Note(_arc.Path).Replace("\r", ""); } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { } string more = (nt.Length > 0 ? "\n\n" + I18n.T("메모") + ": " + (nt.Length > 600 ? nt.Substring(0, 600) + "…" : nt).Replace("\n\n", "\n") : "") + "\n\n" + (_arc.Finds?.Count > 0 ? I18n.T("살펴본 결과") + "\n" + Look.Text(_arc.Finds) : I18n.T("살펴본 결과: 눈에 띄는 것이 없습니다 (바이러스 검사는 아님)")); long dirs = _arc.Entries.Where(e => e.IsDir).Count(); int enc = _arc.Entries.Count(x => x.Encrypted), links = _arc.Entries.Count(x => x.IsLink); await Dialogs.Info(this, I18n.F("형식: {0}\n파일 {1}개 · 폴더 {2}개\n원래 크기 {3} → 압축 {4} ({5}%)\n암호 걸린 파일 {6}개", Kind(_arc), _arc.FileCount.ToString("N0"), dirs, Kit.Size(_arc.Total), Kit.Size(_arc.Packed), _arc.Total > 0 ? _arc.Packed * 100 / _arc.Total : 100, enc) + (links > 0 ? "\n" + I18n.F("심볼릭 링크 {0}개", links) : "") + "\n\n" + Tilde(_arc.Path) + more, Path.GetFileName(_arc.Path)); }
        async Task ExtractAll() { var r = await Ops.Extract(this, _arc.Path, null, null, null, true, _arc); if (r == null) return; if (!File.Exists(_arc.Path)) { _arc = null; RefreshPage(); } Told(I18n.F("풀었음 — {0}", Ops.Summary(r)), r.Output); }
        async Task ExtractSelected()
        {
            var names = Selected(); if (names.Count == 0) { await Dialogs.Info(this, "풀 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; } if (await Files.Folder(this, I18n.F("{0}개 항목을 풀 폴더", names.Count), Path.GetDirectoryName(_arc.Path)) is not { } d) return;
            if (await Ops.Extract(this, _arc.Path, "here", d, names, true, _arc) is { } r) Told(I18n.F("풀었음 — {0}", Ops.Summary(r)), r.Output);
        }
        async Task Add(IList<string> files) { if (!Editable) return; string path = _arc.Path; if (!await Ops.Update(this, path, files, _at.Path, null)) return; Reopen(); Banner(I18n.F("{0}개 항목을 {1} 에 넣었습니다", files.Count, Path.GetFileName(path)), ("닫기", () => Banner(null), false)); }
        async Task Delete()
        {
            if (!Editable) return; var names = Selected(); if (names.Count == 0) { await Dialogs.Info(this, "지울 항목을 고르세요 (Ctrl · Shift 로 여러 개)."); return; } if (!await Dialogs.Confirm(this, I18n.F("{0} 에서 {1}개 항목을 지울까요? 되돌릴 수 없습니다.", Path.GetFileName(_arc.Path), names.Count), "지우기", danger: true)) return;
            string path = _arc.Path; if (!await Ops.Update(this, path, null, null, names)) return; Reopen(); Banner(I18n.F("{0} 에서 {1}개 항목을 지웠습니다", Path.GetFileName(path), names.Count), ("닫기", () => Banner(null), false));
        }
        void Reopen() { string at = _at.Path; try { var a = Archive.Open(_arc.Path); a.Finds = Look.Scan(a); Set(a, at); } catch (Exception ex) { _ = Dialogs.Error(this, Nix.Say(ex)); _arc = null; } RefreshPage(); }
        async Task ConvertTo(string ext) { if (await Ops.Convert(this, _arc, ext, Presets.Saved, Lv) is not { } r || !File.Exists(r.Output)) return; string msg = Made(r, new FileInfo(_arc.Path).Length), o = r.Output; _recent.Add((msg, o)); Banner(msg, ("열기", () => Do(() => OpenArchive(o)), true), ("폴더에서 보기", () => Kit.Reveal(o), false), ("닫기", () => Banner(null), false)); }

        static string TempFor(string what) => Kit.Private(Path.Combine(Kit.Private(Path.Combine(Kit.CacheDir, what)), Guid.NewGuid().ToString("N").Substring(0, 8)));
        /// <summary>항목 하나를 임시 폴더에 풀어서 연결된 프로그램으로 열기</summary>
        async Task OpenEntry(ZEntry e) { string tmp = Edits.NewDir(); if (await Ops.Extract(this, _arc.Path, "here", tmp, new[] { e.Name }, false, _arc) is { Errors.Count: 0 } && Zip.SafeJoin(tmp, e.Name) is { } f && File.Exists(f)) { try { Edits.Track(tmp, _arc.Path, e.Name, f, Editable); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Kit.Log("연 파일 기억 실패: " + ex.Message); } Kit.Open(f); } else Disk.Wipe(tmp); }

        /// <summary>목록에서 파일 관리자로 끌어 내기: 임시 폴더에 푼 뒤 끌기를 시작</summary>
        void DragOut(TList list)
        {
            PointerPressedEventArgs down = null; Point at = default; list.Box.AddHandler(PointerPressedEvent, (s, e) => { down = e.GetCurrentPoint(list).Properties.IsLeftButtonPressed && (e.Source as Control)?.DataContext is TRow ? e : null; at = e.GetPosition(list); }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            list.Box.AddHandler(PointerMovedEvent, (s, e) =>
            {
                if (down == null || _dragging || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return; var p = e.GetPosition(list); if (Math.Abs(p.X - at.X) + Math.Abs(p.Y - at.Y) < 10) return; var from = down; down = null; var names = Selected(); if (names.Count == 0) return; _dragging = true;
                Safe(async () =>
                {
                    try
                    {
                        string tmp = TempFor("drag"); var sel = Archive.Selector(names); if (_arc.Entries.Where(x => !x.IsDir && sel(x)).Sum(x => x.USize) > 512L << 20) { Toast("큰 항목은 '골라 풀기' 를 쓰세요 (끌기는 512 MB 까지)."); return; } var arc = _arc; var r = await Task.Run(() => Archive.Extract(arc, tmp, names, Conflict.Overwrite, null, default)); if (r.Errors.Count > 0) { await Dialogs.Error(this, I18n.T(r.Errors[0])); return; }
                        var d = new DataTransfer(); foreach (var n in names) { string f = Zip.SafeJoin(tmp, n); Avalonia.Platform.Storage.IStorageItem it = Directory.Exists(f) ? await StorageProvider.TryGetFolderFromPathAsync(new Uri(f)) : await StorageProvider.TryGetFileFromPathAsync(new Uri(f)); if (it != null) d.Add(DataTransferItem.CreateFile(it)); } await DragDrop.DoDragDropAsync(from, d, DragDropEffects.Copy);
                    }
                    finally { _dragging = false; }
                });
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        }

        // ── 처음 설정 · 설정 ──
        public override IEnumerable<WizardStep> WizardSteps() => new[]
        {
            Wizard.Look(),
            new WizardStep("파일 관리자와 함께 쓰기", "파일을 오른쪽 클릭해서 바로 압축하고 풉니다. 내 계정에만 등록하고 관리자 권한은 쓰지 않습니다.", p => { _wm ??= Shell.MenuOn; _wd ??= Shell.OpenWithOn; var m = new TCheck("오른쪽 클릭 메뉴에 넣기") { Checked = _wm.Value }; m.CheckedChanged += (s, e) => _wm = m.Checked; var d = new TCheck("압축 파일을 두 번 누르면 PackRat 으로 열기") { Checked = _wd.Value }; d.CheckedChanged += (s, e) => _wd = d.Checked; p.Children.Add(new TCard().Full(m, Sub(FoundText()), d)); }, async () => { bool m = _wm == true, d = _wd == true; await Task.Run(() => { Shell.PrefMenu = m; if (d) Shell.PrefOpenWith = true; }); return null; }),
            new WizardStep("압축", "끌어다 놓거나 파일 관리자 메뉴로 압축할 때 쓸 형식입니다.", p => p.Children.Add(FormatCard(true))),
            new WizardStep("풀기", "압축 파일을 어디에 풀지 정합니다.", p => p.Children.Add(ExtractCard(true))),
            Wizard.System_(),
        };
        bool? _wm, _wd; static string FoundText() { var f = FileMenu.Found; return f.Count > 0 ? I18n.F("이 컴퓨터의 파일 관리자: {0}", string.Join(", ", f)) : I18n.T("아는 파일 관리자를 찾지 못했습니다. Nautilus · Nemo · Caja · Dolphin · Thunar · PCManFM 을 쓰면 메뉴가 생깁니다."); }
        static TCheck Sw(string text, bool on, Action<TCheck> set) { var c = new TCheck(text) { Checked = on }; c.CheckedChanged += (s, e) => set(c); return c; }
        static TCombo Pick(string key, string def, double w, params (string v, string text)[] o) { var c = new TCombo(w, o.Select(x => (object)x.text).ToArray()) { SelectedIndex = Math.Max(0, Array.FindIndex(o, x => x.v == Kit.Get(key, def))) }; c.SelectedIndexChanged += (s, e) => { if (c.SelectedIndex >= 0) Kit.Set(key, o[c.SelectedIndex].v); }; return c; }
        TCard ExtractCard(bool wizard)
        {
            var x = new TCard(wizard ? null : "풀기"); x.Row("풀 위치", Pick("extract.mode", "smart", 340, ("smart", "똑똑하게 (맨 위 항목이 여럿이면 새 폴더)"), ("folder", "항상 새 폴더에"), ("here", "항상 압축 파일이 있는 곳에"))).Row("같은 이름이 있으면", Pick("conflict", "ask", 340, ("ask", "물어보기"), ("overwrite", "덮어쓰기"), ("skip", "건너뛰기"), ("rename", "이름 바꾸기")));
            return x.Full(Sw("다 풀면 폴더 열기", Ops.OpenAfter, c => Kit.Set("open.after", c.Checked)), wizard ? null : Sw("다 푼 뒤 압축 파일을 휴지통으로 (오류 없이 다 풀었을 때만)", Ops.RecycleArchive, c => Kit.Set("after.extract.recycle", c.Checked ? true : null)));
        }
        void More(StackPanel f)
        {
            async void Apply(TCheck c, Action a) { c.IsEnabled = false; try { await Task.Run(a); } catch (Exception ex) { await Dialogs.Error(this, Nix.Say(ex)); } finally { c.IsEnabled = true; } }
            var m = new TCheck("오른쪽 클릭 메뉴 (압축 · 풀기 · 풀고 삭제 · 형식 바꾸기 · 검사)") { Checked = Shell.MenuOn }; m.CheckedChanged += (s, e) => { bool on = m.Checked; Apply(m, () => Shell.PrefMenu = on); }; var o = new TCheck("압축 파일을 두 번 누르면 PackRat 으로 열기 (기본 앱)") { Checked = Shell.OpenWithOn }; o.CheckedChanged += (s, e) => { bool on = o.Checked; Apply(o, () => Shell.PrefOpenWith = on); };
            f.Children.Add(new TCard("파일 관리자 연결", "내 계정에만 등록합니다 (관리자 권한 필요 없음). 끄면 원래대로 돌아갑니다.").Full(m, Sub(FoundText()), o)); f.Children.Add(ExtractCard(false));
            var ex = new TInput(420, null, Ops.ExcludeText); void Keep() { var v = (ex.Text ?? "").Trim(); Kit.Set("exclude", v == Ops.DefaultExclude ? null : v); } ex.TextChanged += (s, e) => Keep(); var z = new TCard("압축", "끌어다 놓기 · 파일 관리자 메뉴로 압축할 때").Row("빼고 압축할 이름", L.Row(ex, new TButton("기본값", BtnKind.Normal, null, () => { ex.Text = Ops.DefaultExclude; Kit.Set("exclude", null); }))).Full(Sub("; 로 구분, * ? 를 쓸 수 있습니다. 예: *.tmp; node_modules; .git; build/*.obj — 폴더 안에서 찾은 항목에만 적용 (직접 고른 파일은 그대로)."), Sw("압축한 뒤 바로 검사 (다시 읽어 CRC 확인)", Ops.VerifyAfter, c => Kit.Set("verify.after", c.Checked ? true : null)));
            var rc = new TCheck("압축한 뒤 원본을 휴지통으로 (오류 없이 끝났을 때만, 검사를 켰으면 통과했을 때만)") { Checked = Ops.RecycleInputs }; rc.CheckedChanged += async (s, e) => { if (rc.Checked && !Ops.RecycleInputs && !await Dialogs.Confirm(this, "압축이 끝나면 원본 파일 · 폴더를 휴지통으로 보냅니다. 휴지통에서 되살릴 수 있지만, 휴지통을 비우면 되돌릴 수 없습니다. 켤까요?", "켜기", danger: true)) { rc.Checked = false; return; } Kit.Set("after.compress.recycle", rc.Checked ? true : null); }; var wishes = new[] { 0, 10, 30, 60, 300, 1800 }; var wish = new TCombo(200, wishes.Select(v => (object)(v == 0 ? I18n.T("정하지 않음") : I18n.F("{0} 안에", Presets.Long(v)))).ToArray()) { SelectedIndex = Math.Max(0, Array.IndexOf(wishes, Presets.Wish)) }; wish.SelectedIndexChanged += (s, e) => { if (wish.SelectedIndex >= 0) Presets.Wish = wishes[wish.SelectedIndex]; }; f.Children.Add(z.Full(rc).Row("자동일 때 바라는 시간", wish).Full(Sub("어림한 시간이 이보다 길면 '자동' 이 더 가볍게 압축합니다. 어림이라 조금 넘을 수 있습니다."), Sw("파일 관리자 메뉴로 압축할 때도 크기와 시간을 보고 고르기", PackUi.AskMenu, c => PackUi.AskMenu = c.Checked)));
            int cores = Environment.ProcessorCount; var opts = new List<int> { 0 }; for (int n = 1; n <= cores; n *= 2) opts.Add(n); if (!opts.Contains(cores)) opts.Add(cores); var th = new TCombo(200, opts.Select(n => (object)(n == 0 ? I18n.F("자동 ({0}개)", cores) : I18n.F("{0}개", n))).ToArray()) { SelectedIndex = Math.Max(0, opts.IndexOf((int)Kit.GetNum("threads", 0))) }; th.SelectedIndexChanged += (s, e) => { if (th.SelectedIndex >= 0) Kit.Set("threads", opts[th.SelectedIndex] == 0 ? null : opts[th.SelectedIndex]); };
            f.Children.Add(new TCard("성능과 형식").Row("동시에 쓸 코어", th).Full(L.Split(L.Text("형식과 세기마다 빠르기를 잽니다", true), new TButton("성능 테스트…", BtnKind.Normal, null, () => Do(() => PackUi.Bench_(this))))).Full(Sub(I18n.F("ZIP · tar · tar.gz 는 PackRat 자체 엔진, 그 밖의 형식은 {0}", La.Ok ? string.Join(" ", La.Version.Split(' ').Take(2)) : I18n.T("앱에 들어 있는 엔진 (libarchive 를 설치하면 7z 만들기 · ISO · CAB · LZH 풀기가 더해짐)"))), Sub(I18n.F("만들 수 있는 형식: {0}", string.Join(" · ", Tar.Formats().Select(x => x.name))))));
        }
        void LabCard(TCard c)
        {
            var all = new List<(Labs.Lab, TCheck)>(); foreach (var it in ZipNow.Labs.All)
            {
                var cb = new TCheck(it.Name) { Checked = ZipNow.Labs.On(it.Id) }; all.Add((it, cb)); cb.CheckedChanged += async (s, e) => { if (cb.Checked == ZipNow.Labs.On(it.Id)) return; if (cb.Checked && it.Risky && !await Dialogs.Confirm(this, I18n.T(it.Desc) + "\n\n" + I18n.T(ZipNow.Labs.Warning), "켜기", danger: true, title: it.Name)) { cb.Checked = false; return; } ZipNow.Labs.Set(it.Id, cb.Checked); if (it.Id == "watch") SyncWatch(); }; c.Full(L.Stack(cb, Sub(it.Desc)));
                if (it.Id == "watch") { var wd = Sub(I18n.F("감시할 폴더: {0}", Tilde(ZipNow.Labs.WatchDir))); c.Full(L.Row(new TButton("폴더 바꾸기…", BtnKind.Normal, "folder", () => Do(async () => { if (await Files.Folder(this, "새로 생긴 압축 파일을 자동으로 풀 폴더", ZipNow.Labs.WatchDir) is { } d) { ZipNow.Labs.WatchDir = d; wd.Text = I18n.F("감시할 폴더: {0}", Tilde(d)); SyncWatch(); } })), wd)); }
            }
            c.Full(L.Row(new TButton("모두 끄기", BtnKind.Normal, null, () => { foreach (var (l, cb) in all) { ZipNow.Labs.Set(l.Id, false); cb.Checked = false; } SyncWatch(); })));
        }

        // ── 실험실: 받은 압축 파일 자동으로 풀기 ──
        FileSystemWatcher _fsw; DispatcherTimer _wt; readonly Dictionary<string, (long size, int stable)> _pend = new(); bool _watching;
        void SyncWatch()
        {
            if (Shot.On) return; bool on = ZipNow.Labs.On("watch"); string dir = ZipNow.Labs.WatchDir; if (_fsw != null && (!on || _fsw.Path != dir)) { _fsw.Dispose(); _fsw = null; } if (!on) { lock (_pend) _pend.Clear(); _wt?.Stop(); return; }
            if (_fsw == null && Directory.Exists(dir)) try { _fsw = new FileSystemWatcher(dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite }; _fsw.Created += (s, e) => Queue(e.FullPath); _fsw.Changed += (s, e) => Queue(e.FullPath); _fsw.Renamed += (s, e) => Queue(e.FullPath); _fsw.EnableRaisingEvents = true; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Kit.Log("폴더 감시 실패: " + ex.Message); _fsw = null; }
            if (_wt == null) { _wt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; _wt.Tick += (s, e) => Safe(Tick); } _wt.Start();
        }
        void Queue(string p) { string n = Path.GetFileName(p); if (n.StartsWith('.') || !ZipNow.Labs.ArchiveName(n)) return; lock (Ops.Made) if (Ops.Made.Contains(p)) return; lock (_pend) _pend.TryAdd(p, (-1, 0)); }
        async Task Tick()
        {
            if (_watching || Ops.Busy > 0 || !Body.IsEnabled) return; string ready = null;
            lock (_pend) { foreach (var k in _pend.Keys.ToList()) { var fi = new FileInfo(k); if (!fi.Exists || fi.LastWriteTime < DateTime.Now.AddMinutes(-10)) { _pend.Remove(k); continue; } var (old, st) = _pend[k]; st = fi.Length > 0 && fi.Length == old ? st + 1 : 0; _pend[k] = (fi.Length, st); if (ready == null && st >= 2) ready = k; } if (ready != null) _pend.Remove(ready); }
            if (ready == null) return; _watching = true; try { if (await Ops.Extract(this, ready, null, null, null, false) is { Errors.Count: 0 } r) Told(I18n.F("받은 {0} 을(를) 자동으로 풀었습니다 — {1}", Path.GetFileName(ready), Ops.Summary(r)), r.Output); } finally { _watching = false; }
        }

#if NOWSHOT
        void Demo()
        {
            var now = new DateTime(2026, 12, 20, 14, 32, 0); var es = new List<ZEntry>(); var rnd = new Random(5); foreach (var n in new[] { "프로젝트/README.md", "프로젝트/LICENSE", "프로젝트/build.sh", "프로젝트/src/Main.cs", "프로젝트/src/Engine.cs", "프로젝트/src/Ui/Window.cs", "프로젝트/assets/logo.png", "프로젝트/assets/intro.mp4", "프로젝트/docs/설계.pdf", "프로젝트/docs/회의록 2026-11.docx", "프로젝트/data/sample.csv", "프로젝트/data/백업.zip", "프로젝트/메모.txt", "프로젝트/음악.flac" }) { long u = rnd.Next(2000, 90000000); es.Add(new ZEntry { Name = n, USize = u, CSize = u * rnd.Next(20, 99) / 100, Time = now.AddHours(-rnd.Next(2000)) }); }
            es.Add(new ZEntry { Name = "프로젝트/최신", Mode = St.Lnk, USize = 6, CSize = 6, Time = now }); Set(new Arc { Path = Path.Combine(Kit.Home, "프로젝트 2026.zip"), Kind = ArcKind.Zip, Native = true, Entries = es }); _recent.Clear(); _recent.Add((I18n.F("{0} 만듦 — {1} → {2} · {3}초", "사진 2026.zip", "3.80 GB", "3.61 GB", "4.1"), "/")); _recent.Add((I18n.F("{0} 만듦 — {1} → {2} · {3}초", "project-src.tar.zst", "812 MB", "96.4 MB", "1.3"), "/")); _recent.Add((I18n.F("{0} 풀었음 — {1}", "드라이버.7z", I18n.F("{0}개 · {1} · {2}초", 214, "1.21 GB", "2.2")), "/"));
        }
#endif
    }
}
