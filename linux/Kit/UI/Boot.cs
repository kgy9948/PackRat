// 부팅 애니메이션: Windows 판 NowBoot.cs 와 같은 장면(BootScene.cs)을 같은 시간 · 같은 빠르기로. 로고가 움직인 뒤 그 자리에서 원이 열리며 화면이 드러남.
// 클릭 · 키 · 크기 바꾸기로 건너뜀. 설정에서 껐거나 시스템이 '움직임 줄이기' 면 나오지 않음.
using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace NowKit.UI
{
    public static class NowBoot
    {
        public static bool Available => Kit.Meta.Boot != null; public static bool Wanted { get => Kit.GetBool("boot.anim", true); set => Kit.Set("boot.anim", value); }
        static bool _played;
        public static void Play(KitWindow w, Action done = null)
        {
            if (_played || !Available || !Wanted || !SystemTheme.Motion || Shot.On && !Shot.Boot || w.WindowState == WindowState.Minimized) { _played = true; done?.Invoke(); return; }
            _played = true; Over(w, w.Top_, done);
        }
        /// <summary>킷의 창이 아닌 창(CutSmith)에: top 은 창 전체를 덮는 판</summary>
        public static void Over(Window w, Panel top, Action done = null)
        {
            if (!Available || !Wanted || !SystemTheme.Motion) { done?.Invoke(); return; } try { top.Children.Add(new BootCover(w, done)); } catch (Exception ex) { Kit.Log("부팅 애니메이션 실패: " + ex.Message); done?.Invoke(); }
        }
    }

    sealed class BootCover : Control
    {
        const float OpenMs = 420, LogoDp = 76; readonly BootLogo _l; readonly Window _w; readonly Action _done; TimeSpan? _last; internal float Ms; bool _end;
        public BootCover(Window w, Action done) { _w = w; _done = done; var (a, b, ms, p) = Kit.Meta.Boot(); _l = new BootLogo(a, b, ms, p); Focusable = false; AttachedToVisualTree += (s, e) => Next(); PointerPressed += (s, e) => { e.Handled = true; End(); }; w.AddHandler(InputElement.KeyDownEvent, Key_, Avalonia.Interactivity.RoutingStrategies.Tunnel); }
        void Key_(object s, KeyEventArgs e) => End();
        void Next()
        {
#if NOWSHOT
            // (검수용) NOW_BOOT_AT=ms: 그 순간에 멈춘 진짜 창을 찍을 수 있게
            if (float.TryParse(Environment.GetEnvironmentVariable("NOW_BOOT_AT"), NumberStyles.Float, CultureInfo.InvariantCulture, out var at)) { Ms = at; return; }
#endif
            if (Shot.On || _end) return; TopLevel.GetTopLevel(this)?.RequestAnimationFrame(t =>
            {
                if (_end) return; if (_last is { } l) Ms += (float)Math.Min((t - l).TotalMilliseconds, 33); _last = t; if (Ms >= _l.LogoMs + OpenMs) { End(); return; } InvalidateVisual(); Next();
            });
        }
        void End() { if (_end) return; _end = true; _w.RemoveHandler(InputElement.KeyDownEvent, Key_); (Parent as Panel)?.Children.Remove(this); _done?.Invoke(); }
        internal float Total => _l.LogoMs + OpenMs;
        public override void Render(DrawingContext c) => c.Custom(new Op(this, new Rect(Bounds.Size), T.Window.Color));
        sealed class Op : ICustomDrawOperation
        {
            readonly BootLogo _l; readonly float _ms; readonly Color _bg; public Rect Bounds { get; } public Op(BootCover c, Rect r, Color bg) { _l = c._l; _ms = c.Ms; Bounds = r; _bg = bg; }
            public void Dispose() { } public bool HitTest(Point p) => Bounds.Contains(p); public bool Equals(ICustomDrawOperation o) => false;
            public void Render(ImmediateDrawingContext x) { var f = x.TryGetFeature<ISkiaSharpApiLeaseFeature>(); if (f == null) return; using var lease = f.Lease(); Paint(lease.SkCanvas); }
            void Paint(SKCanvas g)
            {
                float w = (float)Bounds.Width, h = (float)Bounds.Height, cx = w / 2, cy = h / 2, u = LogoDp / 72, open = BootLogo.InOut(BootLogo.Seg(_ms, _l.LogoMs, _l.LogoMs + OpenMs)), hole = open <= 0 ? 0 : LogoDp * 0.3f + open * ((float)Math.Sqrt(w * w + h * h) / 2 + LogoDp * 0.2f);
                using (var back = new SKPaint { Color = new SKColor(_bg.R, _bg.G, _bg.B), IsAntialias = true })
                    if (hole <= 0) g.DrawRect(-2, -2, w + 4, h + 4, back);
                    else { g.Save(); using var p = new SKPath(); p.AddCircle(cx, cy, hole); g.ClipPath(p, SKClipOperation.Difference, true); g.DrawRect(-2, -2, w + 4, h + 4, back); g.Restore(); using var ring = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, u * 5 * (1 - open)), IsAntialias = true }; for (int i = 0; i < (_l.Rings ? 3 : 1); i++) { ring.Color = (i == 0 ? _l.Light : _l.Dark).WithAlpha((byte)(255 * (0.95f - 0.28f * i) * (1 - open))); g.DrawCircle(cx, cy, hole + i * u * 9, ring); } }
                float leave = BootLogo.Seg(_ms, _l.LogoMs, _l.LogoMs + OpenMs * 0.42f), a = BootLogo.Seg(_ms, 0, 130) * (1 - leave), scale = (0.7f + 0.3f * BootLogo.Back(BootLogo.Seg(_ms, 0, 280))) * (1 + 0.25f * BootLogo.Out(leave)); if (a <= 0) return;
                using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * a)) }; g.SaveLayer(new SKRect(cx - 160, cy - 160, cx + 160, cy + 160), layer); g.Translate(cx, cy); g.Scale(u * scale); g.Translate(-54, -54); _l.Draw(g, _ms); g.Restore();
            }
        }
    }
}
