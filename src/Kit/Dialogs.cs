// 테마 대화상자: 알림 · 확인 · 오류 · 글 입력 · 선택 · 진행 (Windows 기본 MessageBox 는 다크 테마를 못 따르므로 직접 그림)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using NowKit.UI;

namespace NowKit
{
    public static class Dialogs
    {
        public sealed class Box : ThemedForm
        {
            public int Result = -1;
            /// <summary>버튼을 눌렀을 때 닫아도 되는지 (false 면 그대로 둠)</summary>
            public Func<int, bool> CanClose;
            public readonly FlowLayoutPanel Body;
            readonly FlowLayoutPanel _btns;
            public Box(string title, int width)
            {
                T.DpiScale = T.FormScale(this);
                var t = T.Cur;
                Text = title ?? Kit.Meta?.Title ?? "";
                ShowMinMax = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
                MinimizeBox = MaximizeBox = false;
                try { Icon = Icon.ExtractAssociatedIcon(Kit.ExePath); } catch { }
                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = t.Window, Padding = new Padding(T.Dpi(22), T.Dpi(14), T.Dpi(22), T.Dpi(14)) };
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill, BackColor = t.Window, AutoScroll = true };
                _btns = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, BackColor = t.Window, Margin = new Padding(0, T.Dpi(12), 0, 0) };
                root.Controls.Add(Body, 0, 0); root.Controls.Add(_btns, 0, 1);
                Controls.Add(root);
                Width = T.Dpi(width);
                KeyPreview = true;
                KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { Result = -1; Close(); } };
            }
            public TButton AddButton(string text, int result, BtnKind kind)
            {
                var b = new TButton(text, kind == BtnKind.Normal && T.Cur.Claude ? BtnKind.Ghost : kind) { Margin = new Padding(T.Dpi(6), 0, 0, 0) };
                b.Click += (s, e) => { if (result >= 0 && CanClose != null && !CanClose(result)) return; Result = result; Close(); };
                _btns.Controls.Add(b);
                return b;
            }
            /// <summary>클로드 에디션: 채운 버튼 하나가 맨 오른쪽. 처음 포커스는 주 버튼 (위험한 일이면 그만두는 쪽)</summary>
            protected override void OnLoad(EventArgs e)
            {
                var all = _btns.Controls.OfType<TButton>().ToList(); var main = all.FirstOrDefault(x => x.Kind == BtnKind.Primary || x.Kind == BtnKind.Danger);
                if (T.Cur.Claude && main != null) _btns.Controls.SetChildIndex(main, 0);
                base.OnLoad(e);
                if (main != null && (ActiveControl == null || ActiveControl is TButton)) ActiveControl = main.Kind == BtnKind.Danger ? all.FirstOrDefault(x => x != main) ?? main : main;
            }
            public void FitHeight()
            {
                int w = ClientSize.Width - T.Dpi(44);
                // 스위치 · 줄이 창보다 넓으면 (큰 글자 · 영어) 창을 넓힘
                int need = Body.Controls.Cast<Control>().Where(c => !(c is Label) && (c is TCheck || c is FlowLayoutPanel)).Select(c => c.PreferredSize.Width + c.Margin.Horizontal).DefaultIfEmpty(0).Max() + T.Dpi(6);
                if (need > w) { ClientSize = new Size(Math.Min(need, T.Dpi(760)) + T.Dpi(44), ClientSize.Height); w = ClientSize.Width - T.Dpi(44); }
                foreach (Control c in Body.Controls) if (c is Label l) l.MaximumSize = new Size(w, 0); else if (c.Dock == DockStyle.None && !(c is FlowLayoutPanel)) c.Width = Math.Min(c.Width, w);
                Body.PerformLayout();
                int h = Body.PreferredSize.Height + _btns.PreferredSize.Height + T.Dpi(70) + T.Dpi(T.Cur.TitleHeight);
                var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                ClientSize = new Size(ClientSize.Width, Math.Min(h, wa.Height - 80));
            }
        }

        static IWin32Window Owner(IWin32Window o) => o ?? Form.ActiveForm;

        static int Show(IWin32Window owner, string title, string text, string[] buttons, int primary, bool danger = false, int width = 460, Action<Box> extra = null)
        {
            if (Application.MessageLoop == false && Form.ActiveForm == null && owner == null && Kit.Meta == null) { MessageBox.Show(text); return 0; }
            using (var b = new Box(title, width))
            {
                var t = T.Cur;
                foreach (var para in (text ?? "").Split(new[] { "\n\n" }, StringSplitOptions.None))
                    b.Body.Controls.Add(new Label { Text = para, AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Font = t.Font, Margin = new Padding(0, 0, 0, T.Dpi(8)) });
                extra?.Invoke(b);
                for (int i = buttons.Length - 1; i >= 0; i--) b.AddButton(buttons[i], i, i == primary ? (danger ? BtnKind.Danger : BtnKind.Primary) : BtnKind.Normal);
                b.FitHeight();
                var o = Owner(owner);
                if (o == null) { b.StartPosition = FormStartPosition.CenterScreen; b.ShowInTaskbar = true; b.ShowDialog(); }
                else b.ShowDialog(o);
                return b.Result;
            }
        }

        /// <summary>직접 꾸미는 대화 상자 (build 에서 b.Body 에 컨트롤을 넣음). 첫 버튼이 기본</summary>
        public static int Custom(IWin32Window owner, string title, string text, string[] buttons, Action<Box> build, int width = 560) => Show(owner, title, text, buttons, 0, false, width, build);

        public static void Info(IWin32Window owner, string text, string title = null) => Show(owner, title, text, new[] { "확인" }, 0);
        public static void Error(IWin32Window owner, string text, string title = null) => Show(owner, title ?? "오류", text, new[] { "확인" }, 0);
        public static bool Confirm(IWin32Window owner, string text, string yes = "확인", string no = "취소", bool danger = false, string title = null) => Show(owner, title, text, new[] { yes, no }, 0, danger) == 0;
        /// <summary>버튼 여러 개 중 고르기 (취소 = -1)</summary>
        public static int Choose(IWin32Window owner, string text, params string[] buttons) => Show(owner, null, text, buttons, 0);

        /// <summary>한 줄 입력 (취소 = null)</summary>
        public static string Input(IWin32Window owner, string text, string value = "", string title = null, bool password = false)
        {
            TInput inp = null;
            int r = Show(owner, title, text, new[] { "확인", "취소" }, 0, false, 460, b =>
            {
                inp = new TInput(400) { Margin = new Padding(0, T.Dpi(4), 0, 0) };
                inp.Box.Text = value ?? ""; inp.Box.UseSystemPasswordChar = password;
                inp.Box.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { b.Result = 0; b.Close(); e.SuppressKeyPress = true; } };
                b.Body.Controls.Add(inp);
                b.Shown += (s, e) => { inp.Box.Focus(); inp.Box.SelectAll(); };
            });
            return r == 0 ? inp.Box.Text : null;
        }

        /// <summary>여러 항목 중 하나 고르기 (취소 = -1)</summary>
        public static int Pick(IWin32Window owner, string text, IList<string> items, int sel = 0, string title = null)
        {
            var checks = new List<TCheck>();
            string grp = "pick" + Environment.TickCount;
            int r = Show(owner, title, text, new[] { "확인", "취소" }, 0, false, 480, b =>
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var c = new TCheck(items[i], true, grp) { Checked = i == sel, Margin = new Padding(0, T.Dpi(2), 0, T.Dpi(2)) };
                    checks.Add(c); b.Body.Controls.Add(c);
                }
            });
            return r == 0 ? checks.FindIndex(c => c.Checked) : -1;
        }

        /// <summary>작업이 끝나기 전에 창이 닫힘 (Windows 종료 · 작업 관리자): 앱이 뒤처리를 기다릴 자리</summary>
        public static Action Interrupted;
        /// <summary>오래 걸리는 작업을 진행 창과 함께 (취소 가능). work(progress(0~1, 글), token)</summary>
        public static bool Progress(IWin32Window owner, string title, Func<Action<double, string>, CancellationToken, Task> work, bool cancellable = true)
        {
            using (var b = new Box(title, 480))
            using (var cts = new CancellationTokenSource())
            {
                var t = T.Cur;
                var lbl = new Label { AutoSize = true, ForeColor = t.Text, BackColor = Color.Transparent, Text = "준비 중…", Margin = new Padding(0, 0, 0, T.Dpi(8)) };
                var bar = new TProgress(420);
                b.Body.Controls.Add(lbl); b.Body.Controls.Add(bar);
                bool ok = false, running = true; Exception err = null; TButton stop = null;
                // 취소를 눌러도 하던 일이 정말 멈출 때까지 창을 둔다: 먼저 닫으면 뒤에서 설치가 계속되는데 끝난 것처럼 보임
                b.CanClose = _ => !running;
                if (cancellable) { stop = b.AddButton("취소", 0, BtnKind.Normal); stop.Click += (s, e) => Stop(); }
                void Stop() { if (!running || !cancellable || cts.IsCancellationRequested) return; cts.Cancel(); stop.Enabled = false; lbl.Text = I18n.T("취소하는 중… 지금 하던 것만 마치고 멈춥니다."); }
                b.FitHeight();
                b.Shown += async (s, e) =>
                {
                    try
                    {
                        await work((p, m) => { try { b.BeginInvoke(new Action(() => { if (p >= 0) bar.Value = p; if (m != null && !cts.IsCancellationRequested) lbl.Text = I18n.T(m); })); } catch { } }, cts.Token);
                        ok = !cts.IsCancellationRequested;
                    }
                    catch (OperationCanceledException) { }
                    catch (Exception ex) { if (cts.IsCancellationRequested) Kit.Log("취소한 뒤: " + ex.Message); else err = ex; }
                    running = false;
                    try { if (!b.IsDisposed) { b.Result = ok ? 0 : -1; b.Close(); } } catch { }
                };
                b.FormClosing += (s, e) => { if (!running || e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing) return; e.Cancel = true; Stop(); };
                var o = Owner(owner);
                if (o == null) b.ShowDialog(); else b.ShowDialog(o);
                if (running) { cts.Cancel(); Interrupted?.Invoke(); }   // Windows 가 꺼지는 중: 하던 일이 만들던 파일을 치울 시간을 잠깐 줌
                if (err != null) { Kit.Log("작업 실패: " + err); Error(owner, err.GetBaseException().Message); }
                return ok;
            }
        }
    }
}
