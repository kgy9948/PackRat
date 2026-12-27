// 부팅 장면(BootScene.cs)을 그리는 곳. Skia 말고는 기대는 것이 없어 test/boots 에서 Windows 의 그림과 나란히 견줄 수 있음
using System;
using System.Collections.Generic;
using System.Globalization;
using SkiaSharp;

namespace NowKit.UI
{
    /// <summary>장면 형식 설명은 NowKit/Kit/NowBoot.cs 의 BootLogo 참고 (같은 데이터)</summary>
    sealed class BootLogo
    {
        // 그릴 줄 아는 조각과 움직임. test/boots.py 가 이 두 줄을 읽어, 장면에 모르는 것이 있으면 꾸러미 만들기를 멈춤
        public const string Kinds = "T# # F S W", Moves = "p x y r s sx sy a tr sh bo";
        sealed class Anim { public string K, Ease = "o"; public float A, B, From, To; } sealed class Part { public char Kind; public SKColor Col = SKColors.White; public SKPath Path; public float Px = 54, Py = 54, At; public List<Anim> Anims = new(); }
        public readonly SKColor Light, Dark; public readonly float LogoMs; readonly List<Part> _p = new(); readonly Part _tile;
        /// <summary>색이 있는 새 장면 (T# = 바탕 판, #RRGGBB = 그 색으로 채운 모양). 없으면 옛 장면 (F 흰 채움 · S 흰 획, 바탕은 그러데이션)</summary>
        public bool Rings => _tile != null;
        public static float Seg(float ms, float a, float b) => Math.Clamp((ms - a) / (b - a), 0, 1); public static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t); public static float InOut(float t) => t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2; public static float Back(float t) { const float s = 1.5f; t -= 1; return t * t * ((s + 1) * t + s) + 1; }
        static float Ease(string e, float t) => e == "l" ? t : e == "i" ? t * t * t : e == "io" ? InOut(t) : e == "b" ? Back(t) : Out(t); static float N(string s) => float.Parse(s, CultureInfo.InvariantCulture);
        public BootLogo(int light, int dark, int ms, string[] parts)
        {
            Light = new SKColor(0xFF000000 | (uint)light); Dark = new SKColor(0xFF000000 | (uint)dark); LogoMs = ms;
            foreach (var line in parts)
            {
                var c = line.Split('|'); var p = new Part { Kind = c[0][0] }; _p.Add(p); if (p.Kind == 'W') { p.At = N(c[1]); continue; } p.Path = SKPath.ParseSvgPathData(c[1]);
                int hash = c[0].IndexOf('#'); if (hash >= 0) { p.Col = new SKColor(0xFF000000 | uint.Parse(c[0].Substring(hash + 1), NumberStyles.HexNumber)); p.Path.FillType = SKPathFillType.EvenOdd; }
                if (p.Kind == 'T') { _tile = p; continue; } if (p.Kind is not ('F' or 'S' or '#')) { _p.RemoveAt(_p.Count - 1); Kit.Log("부팅 장면: 모르는 조각 " + c[0]); continue; }   // 모르는 것을 획으로 그리지 않음
                foreach (var a in c[2].Split(';', StringSplitOptions.RemoveEmptyEntries)) { var w = a.Trim().Split(' '); if (w[0] == "p") { p.Px = N(w[1]); p.Py = N(w[2]); } else p.Anims.Add(new Anim { K = w[0], A = N(w[1]), B = N(w[2]), From = N(w[3]), To = w.Length > 4 ? N(w[4]) : 0, Ease = w.Length > 5 ? w[5] : "o" }); }
            }
        }
        public void Draw(SKCanvas g, float ms)
        {
            foreach (var w in _p) if (w.Kind == 'W') { float k = Seg(ms, w.At, w.At + 330); if (k <= 0 || k >= 1) continue; float r = 36 + 30 * Out(k); using var p = new SKPaint { Color = Light.WithAlpha((byte)(255 * 0.7f * (1 - k))), Style = SKPaintStyle.Stroke, StrokeWidth = 4.5f * (1 - k * 0.6f), IsAntialias = true }; if (_tile != null) { using var z = new SKPath(); _tile.Path.Transform(SKMatrix.CreateScale(r / 36, r / 36, 54, 54), z); g.DrawPath(z, p); } else { float q = 16 + (r - 36) * 0.9f; g.DrawRoundRect(54 - r, 54 - r, r * 2, r * 2, q, q, p); } }
            if (_tile != null) using (var b = new SKPaint { Color = _tile.Col, IsAntialias = true }) g.DrawPath(_tile.Path, b);
            else using (var sh = SKShader.CreateLinearGradient(new SKPoint(18, 18), new SKPoint(90, 90), new[] { Light, Dark }, null, SKShaderTileMode.Clamp)) using (var p = new SKPaint { Shader = sh, IsAntialias = true }) g.DrawRoundRect(18, 18, 72, 72, 16, 16, p);
            g.Save(); if (_tile == null) { g.ClipRect(new SKRect(18, 18, 90, 90), SKClipOperation.Intersect, true); g.Translate(54, 54); g.Scale(0.88f); g.Translate(-54, -54); }
            foreach (var p in _p)
            {
                if (p.Kind is 'W' or 'T') continue; float x = 0, y = 0, r = 0, sx = 1, sy = 1, a = 1, tr = 1;
                foreach (var n in p.Anims)
                {
                    float t = Seg(ms, n.A, n.B), v = n.From + (n.To - n.From) * Ease(n.Ease, t);
                    switch (n.K) { case "x": x += v; break; case "y": y += v; break; case "r": r += v; break; case "s": sx *= v; sy *= v; break; case "sx": sx *= v; break; case "sy": sy *= v; break; case "a": a *= v; break; case "tr": tr *= v; break; case "sh": if (t > 0 && t < 1) r += (float)Math.Sin((ms - n.A) / 1000 * Math.PI * 22) * n.From * (1 - t); break; case "bo": if (t > 0 && t < 1) y -= (float)Math.Abs(Math.Sin(t * Math.PI * 2)) * n.From * (1 - t); break; }
                }
                if (a <= 0.004f || tr <= 0.002f || Math.Abs(sx) < 0.01f || Math.Abs(sy) < 0.01f) continue; g.Save(); if (_tile != null && (x != 0 || y != 0)) g.ClipPath(_tile.Path, SKClipOperation.Intersect, true); g.Translate(p.Px + x, p.Py + y); g.RotateDegrees(r); g.Scale(sx, sy); g.Translate(-p.Px, -p.Py);
                using (var q = new SKPaint { Color = p.Col.WithAlpha((byte)(255 * Math.Clamp(a, 0, 1))), IsAntialias = true }) if (p.Kind is 'F' or '#') g.DrawPath(p.Path, q); else { q.Style = SKPaintStyle.Stroke; q.StrokeWidth = 6; q.StrokeCap = SKStrokeCap.Round; q.StrokeJoin = SKStrokeJoin.Round; if (tr >= 1) g.DrawPath(p.Path, q); else using (var part = Trim(p.Path, tr)) g.DrawPath(part, q); }
                g.Restore();
            }
            g.Restore();
        }
        static SKPath Trim(SKPath src, float k) { var r = new SKPath(); using var m = new SKPathMeasure(src, false); do m.GetSegment(0, m.Length * k, r, true); while (m.NextContour()); return r; }
    }
}
