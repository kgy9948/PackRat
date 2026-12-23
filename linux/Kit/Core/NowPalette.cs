// Now 테마 공용 자료 (PC WinForms · Linux Avalonia 가 같이 씀): 클로드 에디션 색, 플러스 팔레트, OKLCH 색 만들기, 대비 검사 · 고치기, 공유 코드.
// 화면 라이브러리를 쓰지 않는 순수 C#. 같은 계산이 Kotlin(NowPalette.kt) · JS(nowtheme.js) 에도 있고, Themes/test/vectors.json 으로 셋이 똑같은지 확인한다.
#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace NowKit.Themes
{
    /// <summary>색 계산 (색은 0xRRGGBB 정수)</summary>
    public static class Clr
    {
        public static int Rgb(int r, int g, int b) => (r << 16) | (g << 8) | b;
        public static string Hex(int c) => "#" + (c & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        public static bool TryHex(string s, out int c)
        {
            c = 0; if (s == null) return false; s = s.Trim(); if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length == 3) s = "" + s[0] + s[0] + s[1] + s[1] + s[2] + s[2];
            return s.Length == 6 && s.All(IsHex) && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c);
        }
        internal static bool IsHex(char x) => (x >= '0' && x <= '9') || (x >= 'a' && x <= 'f') || (x >= 'A' && x <= 'F');

        static double Lin(int v) { double c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Gam(double c) => c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        static double Cbrt(double x) => x < 0 ? -Math.Pow(-x, 1.0 / 3) : Math.Pow(x, 1.0 / 3);

        /// <summary>OKLab (밝기 0~1, a, b)</summary>
        public static void ToLab(int rgb, out double L, out double a, out double b)
        {
            double r = Lin((rgb >> 16) & 255), g = Lin((rgb >> 8) & 255), bl = Lin(rgb & 255);
            double l = Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * bl);
            double m = Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * bl);
            double s = Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * bl);
            L = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
            a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
            b = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        }
        /// <summary>OKLCH: 밝기(0~1) · 채도(0~약 0.37) · 색상(0~360)</summary>
        public static void ToLch(int rgb, out double L, out double c, out double h)
        {
            ToLab(rgb, out L, out double a, out double b);
            c = Math.Sqrt(a * a + b * b);
            h = c < 0.0005 ? 0 : Math.Atan2(b, a) * 180 / Math.PI; if (h < 0) h += 360;
        }
        static bool LabRgb(double L, double a, double b, out int rgb)
        {
            double l = L + 0.3963377774 * a + 0.2158037573 * b, m = L - 0.1055613458 * a - 0.0638541728 * b, s = L - 0.0894841775 * a - 1.2914855480 * b;
            l = l * l * l; m = m * m * m; s = s * s * s;
            double r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, bl = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
            const double e = 0.0005;
            bool ok = r >= -e && g >= -e && bl >= -e && r <= 1 + e && g <= 1 + e && bl <= 1 + e;
            rgb = Rgb(Byte(r), Byte(g), Byte(bl));
            return ok;
        }
        static int Byte(double v) { v = Gam(Math.Max(0, Math.Min(1, v))); return (int)Math.Floor(v * 255 + 0.5); }
        /// <summary>OKLCH → sRGB. 화면에 없는 색이면 밝기 · 색상은 두고 채도만 줄인다 (이분 탐색 16번: 어느 언어에서나 같은 값)</summary>
        public static int FromLch(double L, double c, double h)
        {
            L = Math.Max(0, Math.Min(1, L)); double x = Math.Cos(h * Math.PI / 180), y = Math.Sin(h * Math.PI / 180);
            if (LabRgb(L, c * x, c * y, out int rgb)) return rgb;
            double lo = 0, hi = c;
            for (int i = 0; i < 16; i++) { double mid = (lo + hi) / 2; if (LabRgb(L, mid * x, mid * y, out _)) lo = mid; else hi = mid; }
            LabRgb(L, lo * x, lo * y, out rgb); return rgb;
        }
        public static int Mix(int a, int b, double t)
        {
            int M(int sh) { int p = (a >> sh) & 255, q = (b >> sh) & 255; return (int)Math.Floor(p + (q - p) * t + 0.5); }
            return Rgb(M(16), M(8), M(0));
        }
        public static double Luminance(int c) => 0.2126 * Lin((c >> 16) & 255) + 0.7152 * Lin((c >> 8) & 255) + 0.0722 * Lin(c & 255);
        /// <summary>WCAG 대비 (1~21)</summary>
        public static double Contrast(int a, int b) { double x = Luminance(a), y = Luminance(b); if (x < y) { var t = x; x = y; y = t; } return (x + 0.05) / (y + 0.05); }
        public static double MinContrast(int fg, params int[] bgs) => bgs.Min(b => Contrast(fg, b));
        /// <summary>밝기만 0.01 씩 옮겨 모든 바탕에서 min 이상이 되게 (dir: +1 밝게 · -1 어둡게). 끝까지 안 되면 흰색/검은색</summary>
        public static int Push(int fg, double min, int dir, params int[] bgs)
        {
            if (MinContrast(fg, bgs) >= min) return fg;
            ToLch(fg, out double L, out double c, out double h);
            for (int i = 1; i <= 100; i++)
            {
                double l = L + dir * 0.01 * i; if (l <= 0 || l >= 1) break;
                int v = FromLch(l, c, h); if (MinContrast(v, bgs) >= min) return v;
            }
            return dir > 0 ? 0xFFFFFF : 0;
        }
        /// <summary>글자색: 검은 글자가 나은 바탕인가</summary>
        public static bool IsLight(int bg) => Contrast(0, bg) >= Contrast(0xFFFFFF, bg);
    }

    /// <summary>팔레트의 색 자리 (공유 코드의 차례와 같음)</summary>
    public enum Role { Window, Surface, Surface2, Line, Text, Sub, Accent, OnAccent, Accent2, Good, Warn, Danger }

    /// <summary>대비가 모자란 곳</summary>
    public struct ContrastIssue { public Role Fore, Back; public double Ratio, Need; }

    /// <summary>플러스 테마의 팔레트 하나</summary>
    public sealed class Palette
    {
        public const int Roles = 12, MaxName = 40, MaxCode = 1200;
        public const string Prefix = "NOWP1.";
        /// <summary>기본 팔레트 id 는 "l1"~"l12" · "d1"~"d12", 사용자 팔레트는 임의 8자</summary>
        public string Id = "";
        public string Name = "", NameEn;
        public bool Dark;
        public int[] C = new int[Roles];
        /// <summary>모서리 0~20 · 촘촘함 0 촘촘 1 보통 2 넉넉 · 글자 크기 퍼센트 80~150</summary>
        public int Radius = 8, Density = 1, FontScale = 100;
        /// <summary>주 버튼 · 고른 항목을 accent → accent2 로 칠함</summary>
        public bool Gradient;
        public bool BuiltIn => NameEn != null;

        public int this[Role r] { get => C[(int)r]; set => C[(int)r] = value & 0xFFFFFF; }
        public string Title(bool en) => en && NameEn != null ? NameEn : Name;
        public Palette Copy() { var p = (Palette)MemberwiseClone(); p.C = (int[])C.Clone(); return p; }
        /// <summary>색과 모양이 같은가 (이름 · id 는 안 봄)</summary>
        public bool SameLook(Palette o) => o != null && Dark == o.Dark && Radius == o.Radius && Density == o.Density && Gradient == o.Gradient && FontScale == o.FontScale && C.SequenceEqual(o.C);

        // ── 대비 ──
        // 글자 4.5 · 버튼 같은 조작 요소 3
        static readonly (Role f, Role b, double min)[] Rules =
        {
            (Role.Text, Role.Window, 4.5), (Role.Text, Role.Surface, 4.5), (Role.Text, Role.Surface2, 4.5),
            (Role.Sub, Role.Window, 4.5), (Role.Sub, Role.Surface, 4.5), (Role.Sub, Role.Surface2, 4.5),
            (Role.OnAccent, Role.Accent, 4.5),
            (Role.Accent, Role.Window, 3), (Role.Accent, Role.Surface, 3),
            (Role.Accent2, Role.Window, 3), (Role.Accent2, Role.Surface, 3),
            (Role.Good, Role.Window, 4.5), (Role.Good, Role.Surface, 4.5),
            (Role.Warn, Role.Window, 4.5), (Role.Warn, Role.Surface, 4.5),
            (Role.Danger, Role.Window, 4.5), (Role.Danger, Role.Surface, 4.5),
        };
        public List<ContrastIssue> Issues()
        {
            var r = new List<ContrastIssue>();
            foreach (var x in Rules) { double v = Clr.Contrast(this[x.f], this[x.b]); if (v < x.min) r.Add(new ContrastIssue { Fore = x.f, Back = x.b, Ratio = v, Need = x.min }); }
            if (Gradient) { double v = Clr.Contrast(this[Role.OnAccent], this[Role.Accent2]); if (v < 4.5) r.Add(new ContrastIssue { Fore = Role.OnAccent, Back = Role.Accent2, Ratio = v, Need = 4.5 }); }
            return r;
        }
        /// <summary>모자란 색만 조금씩 밝게/어둡게 해서 모두 읽히게 (색상 · 채도는 그대로). 이미 괜찮은 색은 건드리지 않음</summary>
        public Palette Fixed()
        {
            var p = Copy(); if (p.Issues().Count == 0) return p;
            bool light = Clr.IsLight(p[Role.Window]); int dir = light ? -1 : 1, ink = light ? 0 : 0xFFFFFF;
            // 바탕끼리 너무 다르면 (밝은 창 + 어두운 칸) 어떤 글자색도 안 되므로 바탕부터 창 쪽으로
            foreach (var r in new[] { Role.Window, Role.Surface, Role.Surface2 })
            {
                if (Clr.Contrast(ink, p[r]) >= 6) continue;
                p[r] = Clr.Push(p[r], 6, -dir, ink);
            }
            int w = p[Role.Window], s = p[Role.Surface], s2 = p[Role.Surface2];
            p[Role.Text] = Clr.Push(p[Role.Text], 4.5, dir, w, s, s2);
            p[Role.Sub] = Clr.Push(p[Role.Sub], 4.5, dir, w, s, s2);
            p[Role.Accent] = Clr.Push(p[Role.Accent], 3, dir, w, s);
            p[Role.Accent2] = Clr.Push(p[Role.Accent2], 3, dir, w, s);
            p[Role.Good] = Clr.Push(p[Role.Good], 4.5, dir, w, s);
            p[Role.Warn] = Clr.Push(p[Role.Warn], 4.5, dir, w, s);
            p[Role.Danger] = Clr.Push(p[Role.Danger], 4.5, dir, w, s);
            var fills = p.Gradient ? new[] { p[Role.Accent], p[Role.Accent2] } : new[] { p[Role.Accent] };
            if (Clr.MinContrast(p[Role.OnAccent], fills) < 4.5)
            {
                // 검정 · 흰색 중 나은 쪽으로. 그러데이션 양 끝이 서로 달라 안 되면 두 번째 색을 첫 번째 색 쪽으로
                bool dark = Clr.MinContrast(0, fills) >= Clr.MinContrast(0xFFFFFF, fills);
                p[Role.OnAccent] = Clr.Push(p[Role.OnAccent], 4.5, dark ? -1 : 1, fills);
                if (p.Gradient && Clr.MinContrast(p[Role.OnAccent], fills) < 4.5)
                {
                    p[Role.OnAccent] = Clr.Contrast(0, p[Role.Accent]) >= Clr.Contrast(0xFFFFFF, p[Role.Accent]) ? 0 : 0xFFFFFF;
                    for (int i = 1; i <= 20 && Clr.Contrast(p[Role.OnAccent], p[Role.Accent2]) < 4.5; i++) p[Role.Accent2] = Clr.Mix(p[Role.Accent2], p[Role.Accent], i / 20.0);
                }
            }
            return p;
        }
        /// <summary>실제로 화면에 쓸 때: 글자가 도저히 안 보이는 팔레트면 고친 것을 쓴다 (설정 화면을 못 쓰게 되는 일이 없게)</summary>
        public Palette Safe() => Clr.MinContrast(this[Role.Text], this[Role.Window], this[Role.Surface], this[Role.Surface2]) < 3 || Clr.Contrast(this[Role.OnAccent], this[Role.Accent]) < 2 ? Fixed() : this;

        // ── 만들기 ──
        /// <summary>한 가지 색에서 팔레트 전체 (OKLCH). tint 0~1 = 바탕에 색이 배는 정도, shift = 두 번째 색의 색상 차이(도)</summary>
        public static Palette FromColor(int rgb, bool dark, double tint = 0.35, double shift = 60)
        {
            Clr.ToLch(rgb, out double L, out double c, out double h);
            double k = c < 0.02 ? 0 : Math.Max(0, Math.Min(1, tint));   // 회색에서 만들면 바탕도 회색
            var p = new Palette { Dark = dark };
            if (dark)
            {
                p[Role.Window] = Clr.FromLch(0.165, 0.045 * k, h); p[Role.Surface] = Clr.FromLch(0.215, 0.05 * k, h); p[Role.Surface2] = Clr.FromLch(0.265, 0.055 * k, h);
                p[Role.Line] = Clr.FromLch(0.345, 0.055 * k, h); p[Role.Text] = Clr.FromLch(0.945, 0.02 * k, h); p[Role.Sub] = Clr.FromLch(0.735, 0.045 * k, h);
                p[Role.Accent] = Clr.FromLch(Math.Max(0.66, Math.Min(0.86, L)), c, h);
                p[Role.Accent2] = Clr.FromLch(0.78, Math.Min(c, 0.14), h + shift);
                p[Role.Good] = Clr.FromLch(0.77, 0.14, 150); p[Role.Warn] = Clr.FromLch(0.82, 0.13, 80); p[Role.Danger] = Clr.FromLch(0.72, 0.16, 20);
            }
            else
            {
                p[Role.Window] = Clr.FromLch(0.968, 0.03 * k, h); p[Role.Surface] = Clr.FromLch(0.993, 0.01 * k, h); p[Role.Surface2] = Clr.FromLch(0.935, 0.045 * k, h);
                p[Role.Line] = Clr.FromLch(0.875, 0.055 * k, h); p[Role.Text] = Clr.FromLch(0.225, 0.035 * k, h); p[Role.Sub] = Clr.FromLch(0.475, 0.05 * k, h);
                p[Role.Accent] = Clr.FromLch(Math.Max(0.38, Math.Min(0.62, L)), c, h);
                p[Role.Accent2] = Clr.FromLch(0.52, Math.Min(c, 0.13), h + shift);
                p[Role.Good] = Clr.FromLch(0.50, 0.13, 150); p[Role.Warn] = Clr.FromLch(0.52, 0.11, 75); p[Role.Danger] = Clr.FromLch(0.51, 0.18, 24);
            }
            p[Role.OnAccent] = Clr.Contrast(0xFFFFFF, p[Role.Accent]) >= 4.5 ? 0xFFFFFF : Clr.FromLch(0.2, Math.Min(c, 0.04), h);
            return p.Fixed();
        }
        /// <summary>무작위 (같은 seed 면 같은 팔레트)</summary>
        public static Palette Random(int seed, bool dark)
        {
            uint x = (uint)seed * 2654435761u + 0x9E3779B9u; double N() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x / 4294967296.0; }
            double h = N() * 360, c = 0.05 + N() * 0.17, l = 0.45 + N() * 0.35, t = N() * N() * 1.1, sh = new double[] { 30, 60, 120, 150, 180, 210, 300, 330 }[(int)(N() * 8) & 7];
            var p = FromColor(Clr.FromLch(l, c, h), dark, t, sh);
            p.Radius = new[] { 0, 4, 6, 8, 8, 10, 12, 16 }[(int)(N() * 8) & 7]; p.Gradient = N() < 0.3;
            return p.Fixed();
        }
        /// <summary>사진의 대표 색 (픽셀 목록 → 서로 다른 색 최대 n 개, 눈에 띄는 순)</summary>
        public static int[] Dominant(int[] px, int n = 6)
        {
            var cnt = new int[4096]; var sr = new long[4096]; var sg = new long[4096]; var sb = new long[4096];
            foreach (int p in px) { int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255, k = (r >> 4 << 8) | (g >> 4 << 4) | (b >> 4); cnt[k]++; sr[k] += r; sg[k] += g; sb[k] += b; }
            var cand = new List<(double score, int rgb)>();
            for (int k = 0; k < 4096; k++)
            {
                if (cnt[k] == 0) continue; int q = cnt[k], rgb = Clr.Rgb((int)((sr[k] + q / 2) / q), (int)((sg[k] + q / 2) / q), (int)((sb[k] + q / 2) / q));
                Clr.ToLch(rgb, out double L, out double c, out _);
                cand.Add((Math.Sqrt(q / (double)px.Length) * (0.03 + c) * (L < 0.2 || L > 0.95 ? 0.3 : 1), rgb));
            }
            var res = new List<int>();
            foreach (var x in cand.OrderByDescending(v => v.score).ThenBy(v => v.rgb))
            {
                Clr.ToLab(x.rgb, out double L, out double a, out double b);
                if (res.Any(o => { Clr.ToLab(o, out double l2, out double a2, out double b2); return Math.Sqrt((L - l2) * (L - l2) + 4 * ((a - a2) * (a - a2) + (b - b2) * (b - b2))) < 0.16; })) continue;
                res.Add(x.rgb); if (res.Count >= n) break;
            }
            return res.ToArray();
        }

        // ── 공유 코드 ──
        /// <summary>{"v":1,"n":"이름","d":true,"c":["#RRGGBB" 12개],"r":8,"g":0,"m":1} (글자 크기가 100% 가 아니면 "f":110 추가)</summary>
        public string ToJson(string id = null)
        {
            var sb = new StringBuilder("{");
            if (id != null) sb.Append("\"id\":").Append(MiniJ.Str(id)).Append(',');
            sb.Append("\"v\":1,\"n\":").Append(MiniJ.Str(CleanName(Name))).Append(",\"d\":").Append(Dark ? "true" : "false").Append(",\"c\":[").Append(string.Join(",", C.Select(x => "\"" + Clr.Hex(x) + "\""))).Append("],\"r\":").Append(Radius).Append(",\"g\":").Append(Gradient ? 1 : 0).Append(",\"m\":").Append(Density);
            if (FontScale != 100) sb.Append(",\"f\":").Append(FontScale);
            return sb.Append('}').ToString();
        }
        public string ToCode() => Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(ToJson())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        /// <summary>줄 바꿈 · 앞뒤 글자가 섞여 있어도 코드 부분만 찾아 읽음. 잘못되면 null</summary>
        public static Palette FromCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length > 20000) return null;
            int i = code.IndexOf(Prefix, StringComparison.Ordinal); if (i < 0) return null;
            var sb = new StringBuilder();
            for (i += Prefix.Length; i < code.Length; i++)
            {
                char x = code[i]; if (x == '\r' || x == '\n') continue;
                if (!((x >= 'A' && x <= 'Z') || (x >= 'a' && x <= 'z') || (x >= '0' && x <= '9') || x == '-' || x == '_')) break;
                sb.Append(x);
            }
            if (sb.Length < 40 || sb.Length > MaxCode) return null;
            string b = sb.ToString().Replace('-', '+').Replace('_', '/'); while (b.Length % 4 != 0) b += "=";
            try { return FromJson(new UTF8Encoding(false, true).GetString(Convert.FromBase64String(b))); } catch { return null; }
        }
        public static Palette FromJson(string json) { try { return FromObj(MiniJ.Parse(json) as Dictionary<string, object>); } catch (FormatException) { return null; } }
        internal static Palette FromObj(Dictionary<string, object> o)
        {
            if (o == null || !(o.TryGetValue("v", out var v) && v is double vd && vd == 1)) return null;
            if (!(o.TryGetValue("d", out var d) && d is bool dark) || !(o.TryGetValue("c", out var c) && c is List<object> cl && cl.Count == Roles)) return null;
            var p = new Palette { Dark = dark, Name = CleanName(o.TryGetValue("n", out var n) ? n as string : "") };
            for (int i = 0; i < Roles; i++) { if (!(cl[i] is string h) || h.Length != 7 || h[0] != '#' || !Clr.TryHex(h, out int rgb)) return null; p.C[i] = rgb; }
            bool Int(string k, int lo, int hi, int def, out int r) { r = def; if (!o.TryGetValue(k, out var q)) return true; if (!(q is double z) || z != Math.Floor(z) || z < lo || z > hi) return false; r = (int)z; return true; }
            if (!Int("r", 0, 20, 8, out p.Radius) || !Int("g", 0, 1, 0, out int g) || !Int("m", 0, 2, 1, out p.Density) || !Int("f", 80, 150, 100, out p.FontScale)) return null;
            p.Gradient = g == 1;
            if (o.TryGetValue("id", out var id) && id is string ids && ids.Length >= 4 && ids.Length <= 16 && ids.All(x => (x >= 'a' && x <= 'z') || (x >= '0' && x <= '9'))) p.Id = ids;
            return p;
        }
        /// <summary>이름: 제어 문자 · 앞뒤 공백 빼고 40자까지</summary>
        public static string CleanName(string s)
        {
            s = new string((s ?? "").Where(x => !char.IsControl(x) && x != '\u2028' && x != '\u2029' && !(x >= '\u202A' && x <= '\u202E') && !(x >= '\u2066' && x <= '\u2069')).ToArray()).Trim();
            if (s.Length > MaxName) s = s.Substring(0, char.IsHighSurrogate(s[MaxName - 1]) ? MaxName - 1 : MaxName).Trim();
            return s;
        }

        // ── 기본 팔레트 (밝은 쪽 12 · 어두운 쪽 12) ──
        static Palette P(string id, string ko, string en, bool dark, int r, bool grad, params int[] c) => new Palette { Id = id, Name = ko, NameEn = en, Dark = dark, Radius = r, Gradient = grad, C = c };
        /// <summary>차례: 창 · 칸 · 칸2 · 선 · 글자 · 보조 글자 · 포인트 · 포인트 위 글자 · 포인트2 · 좋음 · 주의 · 위험</summary>
        public static readonly Palette[] Light =
        {
            P("l1", "먹", "Ink", false, 6, false,            0xF7F7F5, 0xFFFFFF, 0xEDEDEA, 0xD8D8D3, 0x1A1A18, 0x5E5E59, 0x2B2B28, 0xFFFFFF, 0x6B6B64, 0x2F6B3A, 0x7A5A00, 0xA62B2B),
            P("l2", "살구", "Apricot", false, 12, false,     0xFFF6EE, 0xFFFDFA, 0xFBE8D8, 0xEFD2BA, 0x3A2417, 0x7A5641, 0xC2521B, 0xFFFFFF, 0x9A6A00, 0x3E7032, 0x8A5A00, 0xB3261E),
            P("l3", "새벽", "Daybreak", false, 8, false,     0xF1F6FB, 0xFFFFFF, 0xE1ECF6, 0xC7D8E8, 0x13253A, 0x4B6179, 0x1F6FB8, 0xFFFFFF, 0x5A6BC0, 0x1E7150, 0x865800, 0xB42C3F),
            P("l4", "또렷", "Sharp", false, 4, false,        0xFFFFFF, 0xFFFFFF, 0xEFEFEF, 0x5A5A5A, 0x000000, 0x2E2E2E, 0x0033CC, 0xFFFFFF, 0x7A00B8, 0x005C1F, 0x6B4300, 0xB00000),
            P("l5", "누구나", "For every eye", false, 8, false, 0xF7F8FA, 0xFFFFFF, 0xE9ECF1, 0xCFD5DE, 0x16202C, 0x4F5B69, 0x005F99, 0xFFFFFF, 0xB34E00, 0x00705A, 0x805900, 0xA83E00),
            P("l6", "솜사탕", "Cotton candy", false, 16, true, 0xFFF5FB, 0xFFFFFF, 0xF3E9FF, 0xE4D3F2, 0x38264A, 0x715B87, 0xB43C8C, 0xFFFFFF, 0x5E5FC9, 0x2D7560, 0x8D5A14, 0xBD2A4E),
            P("l7", "형광펜", "Highlighter", false, 6, false, 0xFAFBF2, 0xFFFFFF, 0xEFF5CF, 0xD7E29A, 0x1C2107, 0x565F33, 0x5E7D00, 0xFFFFFF, 0xC21F73, 0x2C7223, 0x8A5A00, 0xBA2323),
            P("l8", "신문", "Newsprint", false, 0, false,    0xEFEDE8, 0xF8F7F3, 0xE2DFD8, 0xBDB9AF, 0x171614, 0x54514A, 0x7A1F1F, 0xFFFFFF, 0x3F4C5C, 0x35603A, 0x735300, 0x96231F),
            P("l9", "숲", "Forest", false, 10, false,        0xF1F6EF, 0xFCFEFB, 0xDFEBDA, 0xC2D6BB, 0x18291A, 0x4B634C, 0x2F6B3C, 0xFFFFFF, 0x7C5B1E, 0x21704A, 0x7D5C00, 0xA83A2A),
            P("l10", "바다", "Ocean", false, 10, true,       0xEDF7F8, 0xFBFFFF, 0xD6ECEF, 0xB4D6DB, 0x0C2A31, 0x3F626A, 0x006D7F, 0xFFFFFF, 0x2A62B8, 0x1B7150, 0x835A00, 0xB0353B),
            P("l11", "노을", "Sunset", false, 14, true,      0xFFF4F0, 0xFFFCFA, 0xFFE3D8, 0xF5C9B8, 0x3C1B22, 0x80505A, 0xC43E32, 0xFFFFFF, 0x9B3FA0, 0x4A6D1F, 0x915600, 0xB41F3C),
            P("l12", "벚꽃", "Sakura", false, 16, false,     0xFFF6F7, 0xFFFFFF, 0xFDE6EA, 0xF2CBD3, 0x3B2129, 0x7C5862, 0xBE3F66, 0xFFFFFF, 0x557A3C, 0x3F7336, 0x8C5A12, 0xB3261E),
        };
        public static readonly Palette[] Darks =
        {
            P("d1", "먹물", "Ink wash", true, 6, false,      0x121212, 0x1C1C1B, 0x282826, 0x3B3B38, 0xEFEEEA, 0xA8A69F, 0xE4E1D8, 0x1A1A18, 0x9FB0B8, 0x8CC495, 0xE0BC6A, 0xF08C84),
            P("d2", "모닥불", "Campfire", true, 12, false,   0x1A120D, 0x261A13, 0x34241A, 0x4B3526, 0xF7E9DC, 0xC4A48C, 0xF08A3C, 0x2A1200, 0xE8C25A, 0x9CC47A, 0xF0B84C, 0xFF8672),
            P("d3", "한밤", "Midnight", true, 8, false,      0x0D1420, 0x141E2E, 0x1D2A3E, 0x2C3D57, 0xE6EEF9, 0x97A9C2, 0x6FA8FF, 0x06172E, 0x9C93FF, 0x64CBA0, 0xE8BE62, 0xFF8792),
            P("d4", "또렷", "Sharp", true, 4, false,         0x000000, 0x000000, 0x1C1C1C, 0x9A9A9A, 0xFFFFFF, 0xDADADA, 0xFFE100, 0x000000, 0x5CE1FF, 0x5CFF8A, 0xFFC04A, 0xFF8A8A),
            P("d5", "누구나", "For every eye", true, 8, false, 0x11161D, 0x1A212A, 0x25303C, 0x384655, 0xEDF2F7, 0xA6B3C1, 0x56B4E9, 0x04202F, 0xF0A33C, 0x3FC7A2, 0xF0E442, 0xFF9150),
            P("d6", "달빛", "Moonlight", true, 16, true,     0x1B1826, 0x262235, 0x332D46, 0x494163, 0xF0EAFB, 0xB6AACB, 0xD3B4FF, 0x25123F, 0xA9D0FF, 0x9BD8B8, 0xF2CD94, 0xFFA3B1),
            P("d7", "네온", "Neon", true, 6, true,           0x08080F, 0x11111C, 0x1B1B2B, 0x31314C, 0xF0F0FF, 0xA2A2C6, 0x00F0C8, 0x00231C, 0xFF5CD6, 0x5CFF7A, 0xFFE14A, 0xFF6B8A),
            P("d8", "흑백 영화", "Silver screen", true, 0, false, 0x151515, 0x1F1F1F, 0x2C2C2C, 0x454545, 0xE8E8E8, 0xA3A3A3, 0xC9C9C9, 0x151515, 0x8F8F8F, 0xA9C9A9, 0xD8C89A, 0xE39A9A),
            P("d9", "밤숲", "Night forest", true, 10, false, 0x0E1610, 0x16211A, 0x213026, 0x334639, 0xE6F1E6, 0x9DB5A0, 0x7CCB84, 0x0A2410, 0xD6B46A, 0x6FD3A0, 0xE6BF5E, 0xF58F7C),
            P("d10", "심해", "Deep sea", true, 10, true,     0x07161B, 0x0E2229, 0x16313A, 0x264954, 0xE0F4F6, 0x8FB4BC, 0x35C9D8, 0x00252B, 0x6EA3FF, 0x58D0A0, 0xE9C265, 0xFF8C86),
            P("d11", "불꽃놀이", "Fireworks", true, 14, true, 0x1A0F1C, 0x26172A, 0x35213A, 0x4F3355, 0xFBEAF6, 0xC5A3BF, 0xFF8A5C, 0x2E0E00, 0xFF7EB6, 0x9FD07C, 0xFFC857, 0xFF8080),
            P("d12", "밤벚꽃", "Night sakura", true, 16, false, 0x1C1418, 0x281D22, 0x372830, 0x523B46, 0xFAECF0, 0xC7A7B1, 0xFF9DB8, 0x3A0A1C, 0xA9CC8C, 0x95CC8F, 0xECC078, 0xFF8E86),
        };
        public static Palette[] Presets(bool dark) => dark ? Darks : Light;
        public static Palette Preset(string id) => Light.Concat(Darks).FirstOrDefault(p => p.Id == id);
    }

    /// <summary>클로드 에디션 '책상 위의 공책' 의 색 · 치수. 모든 플랫폼이 같은 값을 쓴다 (THEMES.md 2절)</summary>
    public sealed class ClaudeLook
    {
        public bool Dark;
        public int Window, Surface, Surface2, Line, Ctl, Text, Sub, Accent, OnAccent, Accent2, Marker, Good, Warn, Danger;
        /// <summary>종이 (밝음)</summary>
        public static readonly ClaudeLook Paper = new ClaudeLook { Window = 0xF3EFE6, Surface = 0xFBF8F1, Surface2 = 0xEAE4D7, Line = 0xD5CCBA, Ctl = 0x877C69, Text = 0x26242C, Sub = 0x625C58, Accent = 0xA8492A, OnAccent = 0xFFFAF2, Accent2 = 0x2A6468, Marker = 0xF0D68A, Good = 0x3A6B3C, Warn = 0x855600, Danger = 0xA32B34 };
        /// <summary>등불 (어두움)</summary>
        public static readonly ClaudeLook Lamp = new ClaudeLook { Dark = true, Window = 0x1D1B20, Surface = 0x27242A, Surface2 = 0x332F36, Line = 0x443F46, Ctl = 0x857C80, Text = 0xEEE6D8, Sub = 0xB5AAA0, Accent = 0xEB9670, OnAccent = 0x2A1409, Accent2 = 0x8AC2BC, Marker = 0x5C4A1E, Good = 0x93C48C, Warn = 0xE3B45F, Danger = 0xF2938F };
        public static ClaudeLook Get(bool dark) => dark ? Lamp : Paper;

        // 치수 (96 dpi · dp)
        public const int Margin = 72, MarginMax = 96, TabOver = 10, TabRadius = 10, Column = 760, HangFrom = 900, HangHead = 264, HangGap = 32, PageTop = 32, SectionGap = 28;
        public const int DockRadius = 18, ObjectRadius = 14, ControlRadius = 10, ControlHeight = 36, TouchHeight = 48;
        public const int SwitchW = 40, SwitchH = 22, SettleMs = 160, SettlePx = 6, TabMs = 180;
        /// <summary>글자 크기 (px · sp): 제목 28 · 절 20 · 본문 15 · 작은 글 13</summary>
        public const int Title = 28, Heading = 20, Body = 15, Small = 13;
        public static readonly string[] SerifWindows = { "Noto Serif KR", "Noto Serif CJK KR", "Nanum Myeongjo", "NanumMyeongjo", "나눔명조", "Batang", "바탕" };
        public static readonly string[] SerifLinux = { "Noto Serif CJK KR", "Noto Serif KR", "Nanum Myeongjo", "NanumMyeongjo", "Source Han Serif K" };
    }

    /// <summary>설정에 저장하는 테마 이름 (모든 앱 · 플랫폼 공통 차례)</summary>
    public static class ThemeIds
    {
        public const string Auto = "auto", Light = "light", Dark = "dark", LightPlus = "light-plus", DarkPlus = "dark-plus", ClaudeLight = "claude-light", ClaudeDark = "claude-dark";
        public static readonly string[] All = { Auto, Light, Dark, LightPlus, DarkPlus, ClaudeLight, ClaudeDark };
        public static readonly string[] LightSide = { Light, LightPlus, ClaudeLight }, DarkSide = { Dark, DarkPlus, ClaudeDark };
        /// <summary>다른 표기(simple-light 등) → 저장 이름</summary>
        public static string Canon(string s) => s == "simple-light" ? Light : s == "simple-dark" ? Dark : s;
        public static bool IsPlus(string s) => s == LightPlus || s == DarkPlus;
        public static bool IsClaude(string s) => s == ClaudeLight || s == ClaudeDark;
        public static bool IsDark(string s) => s == Dark || s == DarkPlus || s == ClaudeDark;
        public static string Ko(string s) { switch (Canon(s)) { case Auto: return "자동"; case Light: return "심플 라이트"; case Dark: return "심플 다크"; case LightPlus: return "라이트 플러스"; case DarkPlus: return "다크 플러스"; case ClaudeLight: return "클로드 에디션 라이트"; case ClaudeDark: return "클로드 에디션 다크"; default: return s; } }
        public static string En(string s) { switch (Canon(s)) { case Auto: return "Auto"; case Light: return "Simple light"; case Dark: return "Simple dark"; case LightPlus: return "Light Plus"; case DarkPlus: return "Dark Plus"; case ClaudeLight: return "Claude Edition light"; case ClaudeDark: return "Claude Edition dark"; default: return s; } }
    }

    /// <summary>사용자 팔레트 보관 (PC 의 Now 앱들이 한 파일을 같이 씀). 쓸 때마다 다시 읽고 임시 파일로 바꿔 써서 다른 앱이 저장한 것을 지우지 않는다</summary>
    public sealed class PaletteBook
    {
        public const int Max = 50;
        public readonly string File_;
        public PaletteBook(string path) { File_ = path; }

        /// <summary>모든 앱이 같이 쓰는 파일 위치 (Windows %APPDATA%\NAMU.LABS\Shared\palettes.json · Linux $XDG_CONFIG_HOME/NAMU.LABS/palettes.json)</summary>
        public static string SharedPath
        {
            get
            {
                string b = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);   // Linux 에서는 $XDG_CONFIG_HOME (없으면 ~/.config)
                return Path.DirectorySeparatorChar == '\\' ? Path.Combine(b, "NAMU.LABS", "Shared", "palettes.json") : Path.Combine(b, "NAMU.LABS", "palettes.json");
            }
        }
        List<Palette> _list; DateTime _time; int _checked;
        /// <summary>목록 (다른 앱이 바꿨으면 다시 읽음, 1초에 한 번만 확인)</summary>
        public IReadOnlyList<Palette> List
        {
            get
            {
                if (_list != null && unchecked(Environment.TickCount - _checked) < 1000) return _list;
                _checked = Environment.TickCount; DateTime t = Stamp(); if (_list != null && t == _time) return _list;
                _list = Read(out _); _time = t; return _list;
            }
        }
        DateTime Stamp() { try { return File.Exists(File_) ? File.GetLastWriteTimeUtc(File_) : DateTime.MinValue; } catch { return DateTime.MinValue; } }
        List<Palette> Read(out bool broken)
        {
            broken = false; var r = new List<Palette>();
            string s; try { if (!File.Exists(File_)) return r; if (new FileInfo(File_).Length > 1 << 20) { broken = true; return r; } s = File.ReadAllText(File_, Encoding.UTF8); } catch { return _list ?? r; }
            try
            {
                var o = MiniJ.Parse(s) as Dictionary<string, object>;
                if (o == null || !o.TryGetValue("p", out var p) || !(p is List<object> l)) { broken = true; return r; }
                foreach (var x in l) { var q = Palette.FromObj(x as Dictionary<string, object>); if (q != null && q.Id.Length > 0 && Palette.Preset(q.Id) == null && r.All(z => z.Id != q.Id) && r.Count < Max) r.Add(q); }
            }
            catch (FormatException) { broken = true; }
            return r;
        }
        /// <summary>목록을 바꿔 저장. 다른 앱과 겹치지 않게 잠그고 최신 목록에 적용. 실패하면 false</summary>
        bool Change(Func<List<Palette>, bool> edit)
        {
            FileStream lk = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File_));
                for (int i = 0; lk == null; i++)
                    try { lk = new FileStream(File_ + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { if (i >= 40) return false; Thread.Sleep(50); }
                var l = Read(out bool broken); if (broken) try { File.Copy(File_, File_ + ".broken", true); } catch { }
                if (!edit(l)) return false;
                string tmp = File_ + ".tmp";
                File.WriteAllText(tmp, "{\"v\":1,\"p\":[" + (l.Count == 0 ? "" : "\n" + string.Join(",\n", l.Select(p => p.ToJson(p.Id))) + "\n") + "]}", new UTF8Encoding(false));
                if (File.Exists(File_)) File.Replace(tmp, File_, null); else File.Move(tmp, File_);
                _list = l; _time = Stamp(); _checked = Environment.TickCount; return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
            finally { lk?.Dispose(); }
        }
        public Palette Find(string id) => string.IsNullOrEmpty(id) ? null : Palette.Preset(id) ?? List.FirstOrDefault(p => p.Id == id);
        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 8);
        /// <summary>새로 저장하거나 (id 없음) 고쳐서 저장. 50개가 넘으면 false. 저장한 것에 id 를 넣어 줌</summary>
        public bool Save(Palette p)
        {
            if (p.Id.Length == 0 || Palette.Preset(p.Id) != null) p.Id = NewId();
            p.NameEn = null; p.Name = Palette.CleanName(p.Name); if (p.Name.Length == 0) p.Name = "#" + p.Id.Substring(0, 4);
            return Change(l => { int i = l.FindIndex(x => x.Id == p.Id); if (i >= 0) l[i] = p.Copy(); else if (l.Count >= Max) return false; else l.Add(p.Copy()); return true; });
        }
        public bool Delete(string id) => Change(l => l.RemoveAll(x => x.Id == id) > 0);
        /// <summary>순서 바꾸기 (같은 밝기 쪽 안에서 delta 칸)</summary>
        public bool Move(string id, int delta) => Change(l =>
        {
            int i = l.FindIndex(x => x.Id == id); if (i < 0) return false; var p = l[i]; int j = i, step = Math.Sign(delta);
            for (int n = Math.Abs(delta); n > 0; n--) { int k = j + step; while (k >= 0 && k < l.Count && l[k].Dark != p.Dark) k += step; if (k < 0 || k >= l.Count) break; j = k; }
            if (j == i) return false; l.RemoveAt(i); l.Insert(j, p); return true;
        });
    }

    /// <summary>작은 JSON 읽기 (엄격함: 깊이 · 길이 제한, 틀리면 FormatException)</summary>
    static class MiniJ
    {
        public static string Str(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char c in s) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < 32) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture)); else b.Append(c); }
            return b.Append('"').ToString();
        }
        public static object Parse(string s) { int i = 0; var v = Val(s, ref i, 0); Ws(s, ref i); if (i != s.Length) throw new FormatException(); return v; }
        static void Ws(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n' || s[i] == '\uFEFF')) i++; }
        static object Val(string s, ref int i, int d)
        {
            if (d > 8) throw new FormatException(); Ws(s, ref i); if (i >= s.Length) throw new FormatException(); char c = s[i];
            if (c == '{')
            {
                var o = new Dictionary<string, object>(); i++; Ws(s, ref i); if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true) { Ws(s, ref i); string k = Text(s, ref i); Ws(s, ref i); if (i >= s.Length || s[i++] != ':') throw new FormatException(); o[k] = Val(s, ref i, d + 1); Ws(s, ref i); if (i >= s.Length) throw new FormatException(); char e = s[i++]; if (e == '}') return o; if (e != ',') throw new FormatException(); }
            }
            if (c == '[')
            {
                var l = new List<object>(); i++; Ws(s, ref i); if (i < s.Length && s[i] == ']') { i++; return l; }
                while (true) { l.Add(Val(s, ref i, d + 1)); Ws(s, ref i); if (i >= s.Length) throw new FormatException(); char e = s[i++]; if (e == ']') return l; if (e != ',') throw new FormatException(); }
            }
            if (c == '"') return Text(s, ref i);
            foreach (var w in new[] { "true", "false", "null" }) if (string.CompareOrdinal(s, i, w, 0, w.Length) == 0) { i += w.Length; return w == "null" ? null : (object)(w == "true"); }
            int st = i; while (i < s.Length && "+-.eE0123456789".IndexOf(s[i]) >= 0) i++;
            if (st == i || !double.TryParse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture, out double r)) throw new FormatException(); return r;
        }
        static string Text(string s, ref int i)
        {
            if (i >= s.Length || s[i++] != '"') throw new FormatException(); var b = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException(); char c = s[i++]; if (c == '"') return b.ToString(); if (c < 32) throw new FormatException(); if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) throw new FormatException(); c = s[i++]; int k = "\"\\/bfnrt".IndexOf(c);
                if (k >= 0) b.Append("\"\\/\b\f\n\r\t"[k]);
                else if (c == 'u' && i + 4 <= s.Length && s.Substring(i, 4).All(Clr.IsHex)) { b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; }
                else throw new FormatException();
            }
        }
    }
}
