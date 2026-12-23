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
            _played = true; try { w.Top_.Children.Add(new BootCover(w, done)); } catch (Exception ex) { Kit.Log("부팅 애니메이션 실패: " + ex.Message); done?.Invoke(); }
        }
    }

    sealed class BootCover : Control
    {
        const float OpenMs = 420, LogoDp = 76; readonly BootLogo _l; readonly KitWindow _w; readonly Action _done; TimeSpan? _last; internal float Ms; bool _end;
        public BootCover(KitWindow w, Action done) { _w = w; _done = done; var (a, b, ms, p) = Kit.Meta.Boot(); _l = new BootLogo(a, b, ms, p); Focusable = false; AttachedToVisualTree += (s, e) => Next(); PointerPressed += (s, e) => { e.Handled = true; End(); }; w.AddHandler(InputElement.KeyDownEvent, Key_, Avalonia.Interactivity.RoutingStrategies.Tunnel); }
        void Key_(object s, KeyEventArgs e) => End();
        void Next()
        {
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
                    if (hole <= 0) g.DrawRect(0, 0, w, h, back);
                    else { g.Save(); using var p = new SKPath(); p.AddCircle(cx, cy, hole); g.ClipPath(p, SKClipOperation.Difference, true); g.DrawRect(0, 0, w, h, back); g.Restore(); using var ring = new SKPaint { Color = _l.Light.WithAlpha((byte)(255 * 0.95f * (1 - open))), Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, u * 5 * (1 - open)), IsAntialias = true }; g.DrawCircle(cx, cy, hole, ring); }
                float leave = BootLogo.Seg(_ms, _l.LogoMs, _l.LogoMs + OpenMs * 0.42f), a = BootLogo.Seg(_ms, 0, 130) * (1 - leave), scale = (0.7f + 0.3f * BootLogo.Back(BootLogo.Seg(_ms, 0, 280))) * (1 + 0.25f * BootLogo.Out(leave)); if (a <= 0) return;
                using var layer = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * a)) }; g.SaveLayer(new SKRect(cx - 160, cy - 160, cx + 160, cy + 160), layer); g.Translate(cx, cy); g.Scale(u * scale); g.Translate(-54, -54); _l.Draw(g, _ms); g.Restore();
            }
        }
    }

    /// <summary>장면 형식 설명은 NowKit/Kit/NowBoot.cs 의 BootLogo 참고 (같은 데이터)</summary>
    sealed class BootLogo
    {
        sealed class Anim { public string K, Ease = "o"; public float A, B, From, To; } sealed class Part { public char Kind; public SKPath Path; public float Px = 54, Py = 54, At; public List<Anim> Anims = new(); }
        public readonly SKColor Light, Dark; public readonly float LogoMs; readonly List<Part> _p = new();
        public static float Seg(float ms, float a, float b) => Math.Clamp((ms - a) / (b - a), 0, 1); public static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t); public static float InOut(float t) => t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2; public static float Back(float t) { const float s = 1.5f; t -= 1; return t * t * ((s + 1) * t + s) + 1; }
        static float Ease(string e, float t) => e == "l" ? t : e == "i" ? t * t * t : e == "io" ? InOut(t) : e == "b" ? Back(t) : Out(t); static float N(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        public BootLogo(int light, int dark, int ms, string[] parts)
        {
            Light = new SKColor(0xFF000000 | (uint)light); Dark = new SKColor(0xFF000000 | (uint)dark); LogoMs = ms;
            foreach (var line in parts)
            {
                var c = line.Split('|'); var p = new Part { Kind = c[0][0] }; _p.Add(p); if (p.Kind == 'W') { p.At = N(c[1]); continue; } p.Path = SKPath.ParseSvgPathData(c[1]);
                foreach (var a in c[2].Split(';', StringSplitOptions.RemoveEmptyEntries)) { var w = a.Trim().Split(' '); if (w[0] == "p") { p.Px = N(w[1]); p.Py = N(w[2]); } else p.Anims.Add(new Anim { K = w[0], A = N(w[1]), B = N(w[2]), From = N(w[3]), To = w.Length > 4 ? N(w[4]) : 0, Ease = w.Length > 5 ? w[5] : "o" }); }
            }
        }
        public void Draw(SKCanvas g, float ms)
        {
            foreach (var w in _p) if (w.Kind == 'W') { float k = Seg(ms, w.At, w.At + 330); if (k <= 0 || k >= 1) continue; float r = 36 + 30 * Out(k); using var p = new SKPaint { Color = Light.WithAlpha((byte)(255 * 0.7f * (1 - k))), Style = SKPaintStyle.Stroke, StrokeWidth = 4.5f * (1 - k * 0.6f), IsAntialias = true }; float q = 16 + (r - 36) * 0.9f; g.DrawRoundRect(54 - r, 54 - r, r * 2, r * 2, q, q, p); }
            using (var sh = SKShader.CreateLinearGradient(new SKPoint(18, 18), new SKPoint(90, 90), new[] { Light, Dark }, null, SKShaderTileMode.Clamp)) using (var p = new SKPaint { Shader = sh, IsAntialias = true }) g.DrawRoundRect(18, 18, 72, 72, 16, 16, p);
            g.Save(); g.ClipRect(new SKRect(18, 18, 90, 90)); g.Translate(54, 54); g.Scale(0.88f); g.Translate(-54, -54);
            foreach (var p in _p)
            {
                if (p.Kind == 'W') continue; float x = 0, y = 0, r = 0, sx = 1, sy = 1, a = 1, tr = 1;
                foreach (var n in p.Anims)
                {
                    float t = Seg(ms, n.A, n.B), v = n.From + (n.To - n.From) * Ease(n.Ease, t);
                    switch (n.K) { case "x": x += v; break; case "y": y += v; break; case "r": r += v; break; case "s": sx *= v; sy *= v; break; case "sx": sx *= v; break; case "sy": sy *= v; break; case "a": a *= v; break; case "tr": tr *= v; break; case "sh": if (t > 0 && t < 1) r += (float)Math.Sin((ms - n.A) / 1000 * Math.PI * 22) * n.From * (1 - t); break; case "bo": if (t > 0 && t < 1) y -= (float)Math.Abs(Math.Sin(t * Math.PI * 2)) * n.From * (1 - t); break; }
                }
                if (a <= 0.004f || tr <= 0.002f || Math.Abs(sx) < 0.01f || Math.Abs(sy) < 0.01f) continue; g.Save(); g.Translate(p.Px + x, p.Py + y); g.RotateDegrees(r); g.Scale(sx, sy); g.Translate(-p.Px, -p.Py);
                using (var q = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(a, 0, 1))), IsAntialias = true }) if (p.Kind == 'F') g.DrawPath(p.Path, q); else { q.Style = SKPaintStyle.Stroke; q.StrokeWidth = 6; q.StrokeCap = SKStrokeCap.Round; q.StrokeJoin = SKStrokeJoin.Round; if (tr >= 1) g.DrawPath(p.Path, q); else using (var part = Trim(p.Path, tr)) g.DrawPath(part, q); }
                g.Restore();
            }
            g.Restore();
        }
        static SKPath Trim(SKPath src, float k) { var r = new SKPath(); using var m = new SKPathMeasure(src, false); do m.GetSegment(0, m.Length * k, r, true); while (m.NextContour()); return r; }
    }
}
