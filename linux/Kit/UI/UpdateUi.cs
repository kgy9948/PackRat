// 업데이트 창: 확인 → 달라진 점 → 받기 → 설치 → 다시 열기까지 앱 안에서. deb · rpm · pacman 은 관리자 암호 창(pkexec), 그것도 없으면 명령 한 줄.
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace NowKit.UI
{
    public static class UpdateUi
    {
        static bool _open; public static void Open(KitWindow w) => _ = Show(w, null, false);
        internal static void Demo(KitWindow w) => _ = Show(w, new ReleaseInfo { Ver = new Version(9, 9, 9), Tag = "v9.9.9", Notes = "### 예시\n\n- **달라진 점**: 이 앱의 변경 내역이 여기에 나옵니다\n- 두 번째 줄\n\n---\n\n### Example\n\n- **What changed**: this app's changelog appears here\n- A second line" }, true);
        static async Task Show(KitWindow w, ReleaseInfo known, bool demo)
        {
            if (_open) return; _open = true; var cts = new CancellationTokenSource(); var head = L.Bold("", 17); var sub = L.Text("", true); var note = L.Note((I18n.En ? Kit.Meta.UpdateEn : Kit.Meta.UpdateKo) ?? "끝나면 저절로 다시 열립니다."); note.IsVisible = false; var notes = new ContentControl(); var bar = new TProgress { IsVisible = false }; var status = L.Text("", true); ReleaseInfo r = known; TButton go = null, later = null, skip = null; bool working = false;
            try
            {
                await Dialogs.Custom(w, I18n.F("{0} 업데이트", Kit.Meta.Title), null, Array.Empty<string>(), b =>
                {
                    b.Body.Children.Add(L.Stack(head, sub)); b.Body.Children.Add(note); b.Body.Children.Add(notes); b.Body.Children.Add(bar); b.Body.Children.Add(status);
                    void Text(string s, bool warn = false) { status.Text = I18n.T(s); status.IsVisible = s.Length > 0; status.Foreground = warn ? T.Warn : T.SubText; }
                    void New()
                    {
                        head.Text = I18n.F("{0} {1} 버전이 나왔습니다", Kit.Meta.Title, r.VerText); string f = r.Match(Updater.AssetPattern); long size = f != null && r.Info.TryGetValue(f, out var i) ? i.size : 0; sub.Text = I18n.F("지금 버전 v{0} → 새 버전 v{1}", Kit.Version, r.VerText) + (size > 0 ? "  ·  " + Kit.Size(size) : ""); note.IsVisible = true; notes.Content = Markdown(r.Notes);
                        go.Text = "지금 업데이트"; go.IsVisible = demo || f != null; skip.IsVisible = true; later.Text = "나중에"; Text(go.IsVisible ? w.UpdateBlock ?? "" : "이 릴리스에 이 시스템용 파일이 없습니다", true);
                    }
                    async Task Check()
                    {
                        go.IsVisible = skip.IsVisible = false; head.Text = I18n.T("새 버전을 확인하는 중…"); sub.Text = I18n.F("지금 버전 v{0}", Kit.Version); Text(""); bar.IsVisible = true; bar.Value = -1; var x = await Updater.LatestAsync(Kit.Meta.Repo); bar.IsVisible = false; bar.Value = 0; if (b.Done.Task.IsCompleted) return;
                        if (x.Error != null) { head.Text = I18n.F("{0} 의 새 버전을 확인하지 못했습니다", Kit.Meta.Title); Text(I18n.T(x.Error) + "\n" + I18n.T("인터넷 연결을 확인하고 다시 해 보세요.")); r = null; go.Text = "다시 확인"; go.IsVisible = true; return; }
                        if (x.Ver > Updater.Current) { r = x; New(); return; } head.Text = I18n.F("{0} 최신 버전을 쓰고 있습니다", Kit.Meta.Title); if (x.Ver == Updater.Current) notes.Content = Markdown(x.Notes);
                    }
                    async Task Go()
                    {
                        if (working || demo) return; if (w.UpdateBlock is { } why) { Text(why, true); return; } working = true; go.IsEnabled = false; skip.IsVisible = false; later.Text = "취소"; bar.IsVisible = true; bar.Value = 0; string name = Kit.Meta.Title + " " + r.VerText;
                        try
                        {
                            Text(I18n.F("{0} 받는 중…", name)); await Updater.FetchAsync(r, new Progress<double>(p => { if (!working) return; bar.Value = p; Text(I18n.F("{0} 받는 중… {1}%", name, (int)(p * 100))); }), cts.Token); if (w.UpdateBlock is { } y) { Text(y, true); Reset(false); return; }
                            if (Updater.PackageCommand is { } cmd && !Updater.CanElevate) { working = false; b.Close(0); await Dialogs.Command(w, "이 앱은 시스템 꾸러미로 설치되어 있습니다. 새 버전을 받아 두었으니 터미널에서 아래 명령을 실행한 뒤 앱을 다시 켜세요.", cmd, I18n.F("{0} 업데이트", Kit.Meta.Title)); return; }
                            working = false; later.IsEnabled = false; bar.Value = -1; Text(I18n.F("{0} 새 버전을 설치하는 중… 끝나면 다시 열립니다.", Kit.Meta.Title)); string e = await Updater.InstallAsync(() => w.QuitForUpdate()); if (e != null) { Text(I18n.F("업데이트하지 못했습니다: {0}", I18n.T(e)), true); Reset(true); }
                        }
                        catch (OperationCanceledException) { } catch (Exception ex) { Text(I18n.F("받지 못했습니다: {0}", ex.GetBaseException().Message), true); Reset(true); }
                    }
                    void Reset(bool retry) { working = false; bar.IsVisible = false; go.IsEnabled = later.IsEnabled = true; later.Text = "나중에"; if (retry) go.Text = "다시 시도"; }
                    skip = b.AddButton("이 버전 건너뛰기", -3, BtnKind.Ghost); skip.IsVisible = false; skip.Click += (s, e) => Updater.Skip(r); later = b.AddButton("닫기", -1); go = b.AddButton("지금 업데이트", 0, BtnKind.Primary); go.IsVisible = false; b.CanClose = x => { if (r?.Ver == null) _ = Check(); else _ = Go(); return false; }; b.FirstFocus = later; if (r != null) New(); else _ = Check();
                }, 560);
            }
            finally { cts.Cancel(); _open = false; }
        }

        /// <summary>릴리스 글에서 지금 언어 부분만 (한국어 --- 영어)</summary>
        public static string PickLang(string md)
        {
            md = (md ?? "").Replace("\r", ""); var parts = Regex.Split(md, @"\n\s*(?:---+|\*\*\*+)\s*\n").Where(p => p.Trim().Length > 0).ToArray(); if (parts.Length < 2) return md;
            bool Ko(string p) => p.Count(c => c >= 0xAC00 && c <= 0xD7A3) * 2 > p.Count(char.IsAsciiLetter); var pick = parts.Where(p => Ko(p) != I18n.En).ToArray(); return pick.Length > 0 ? string.Join("\n\n", pick) : md;
        }
        /// <summary>아주 간단한 마크다운 (제목 · 목록 · 굵게)</summary>
        public static Control Markdown(string md)
        {
            var p = new StackPanel { Spacing = 4 };
            foreach (var raw in PickLang(md).Split('\n'))
            {
                string b = raw.Trim(); int pad = raw.Length - raw.TrimStart().Length; if (b.Length == 0) continue; bool h = b.StartsWith('#'); if (h) b = b.TrimStart('#', ' '); bool li = b.StartsWith("- ") || b.StartsWith("* "); if (li) b = b.Substring(2);
                b = Regex.Replace(Regex.Replace(b, @"!\[[^\]]*\]\([^)]*\)", ""), @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("`", ""); if (b.Length == 0) continue; var t = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = h ? 15.5 : 13.5, LineHeight = 20, Foreground = T.Text, Margin = new Thickness(0, h ? 6 : 0, 0, 0) }; var seg = b.Split("**"); for (int k = 0; k < seg.Length; k++) if (seg[k].Length > 0) t.Inlines.Add(new Run(seg[k]) { FontWeight = k % 2 == 1 || h ? FontWeight.SemiBold : FontWeight.Normal });
                if (!li) { p.Children.Add(t); continue; } var d = new DockPanel { Margin = new Thickness(4 + pad * 6, 0, 0, 0) }; var dot = new TextBlock { Text = "•", Foreground = T.Accent, Margin = new Thickness(0, 0, 8, 0), LineHeight = 20 }; DockPanel.SetDock(dot, Dock.Left); d.Children.Add(dot); d.Children.Add(t); p.Children.Add(d);
            }
            return p;
        }
    }
}
