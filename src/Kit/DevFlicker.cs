// 개발용: 화면을 바꿀 때 깜빡이는지 숫자로 잰다.  <앱>.exe --shot <폴더> [페이지,…] --flicker
//  - 창을 완전히 투명하게 띄우므로 쓰는 사람의 화면 · 포커스를 건드리지 않음
//  - 페이지를 바꾸는 동안 창의 실제 그림을 따로 계속 읽어, 앞 화면도 새 화면도 아닌 '중간 모습'이 몇 번 · 몇 ms 보였는지 셈
//  - 창을 다시 만들 때(테마 · 배율) 보이는 창이 하나도 없는 틈이 몇 ms 인지 셈
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace NowKit
{
    public static class DevFlicker
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BMI bmi, uint usage, out IntPtr bits, IntPtr sec, uint off);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [StructLayout(LayoutKind.Sequential)] struct BMI { public int size, w, h; public short planes, bits; public int comp, img, x, y, used, imp; public int c0; }

        /// <summary>--onscreen: 투명하게 하지 않고 모니터에 실제로 나오는 화면을 읽음 (가림막까지 포함한 최종 확인)</summary>
        public static bool OnScreen;

        /// <summary>창 그림을 계속 읽는 실. 바뀔 때마다 (시각, 해시) 를 남김</summary>
        sealed class Sampler : IDisposable
        {
            public readonly List<KeyValuePair<double, ulong>> Seen = new List<KeyValuePair<double, ulong>>();
            readonly Thread _t; volatile bool _stop; public int Count; readonly Stopwatch _sw;
            public Sampler(IntPtr hwnd, Size sz, Stopwatch sw, Point at)
            {
                _sw = sw;
                _t = new Thread(() =>
                {
                    var wdc = GetDC(OnScreen ? IntPtr.Zero : hwnd); var mdc = CreateCompatibleDC(wdc);
                    var bi = new BMI { size = 40, w = sz.Width, h = -sz.Height, planes = 1, bits = 32 };
                    var bmp = CreateDIBSection(wdc, ref bi, 0, out var bits, IntPtr.Zero, 0);
                    var old = SelectObject(mdc, bmp);
                    ulong last = 0;
                    while (!_stop)
                    {
                        bool hid = NoFlicker.CurtainUp;   // 가림막 밑에서 그리는 중이면 사람 눈에는 앞 화면 그대로
                        BitBlt(mdc, 0, 0, sz.Width, sz.Height, wdc, at.X, at.Y, 0x00CC0020);
                        ulong h = Hash(bits, sz.Width * sz.Height); Count++;
                        if (!OnScreen && (hid || NoFlicker.CurtainUp)) continue;
                        if (h != last) { if (OnScreen) { var df = Diff(bits, sz.Width, sz.Height); lock (Seen) Where.Add(df); } lock (Seen) Seen.Add(new KeyValuePair<double, ulong>(_sw.Elapsed.TotalMilliseconds, h)); last = h; }
                    }
                    SelectObject(mdc, old); DeleteObject(bmp); DeleteDC(mdc); ReleaseDC(OnScreen ? IntPtr.Zero : hwnd, wdc);
                }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
                _t.Start();
            }
            /// <summary>바뀐 곳 (앞 그림과 다른 부분을 감싼 네모 · 가장 큰 색 차이)</summary>
            public readonly List<string> Where = new List<string>();
            int[] _prev, _now;
            string Diff(IntPtr p, int w, int h)
            {
                if (_now == null) _now = new int[w * h];
                Marshal.Copy(p, _now, 0, w * h); var pr = _prev; _prev = (int[])_now.Clone();
                if (pr == null) return "";
                int l = w, t = h, rr = -1, b = -1, n = 0, mx = 0;
                for (int y = 0, i = 0; y < h; y++) for (int x = 0; x < w; x++, i++)
                {
                    int a = pr[i], c = _now[i]; if (((a ^ c) & 0xFFFFFF) == 0) continue;
                    n++; l = Math.Min(l, x); rr = Math.Max(rr, x); t = Math.Min(t, y); b = Math.Max(b, y);
                    mx = Math.Max(mx, Math.Max(Math.Abs((a & 255) - (c & 255)), Math.Max(Math.Abs((a >> 8 & 255) - (c >> 8 & 255)), Math.Abs((a >> 16 & 255) - (c >> 16 & 255)))));
                }
                return n == 0 ? "" : $"[{l},{t}-{rr},{b} {n}px d{mx}]";
            }
            long[] _buf;
            ulong Hash(IntPtr p, int n)
            {
                n /= 2; if (_buf == null) _buf = new long[n];
                Marshal.Copy(p, _buf, 0, n);
                ulong h = 14695981039346656037UL;
                for (int i = 0; i < n; i += 5) h = (h ^ ((ulong)_buf[i] & 0x00FFFFFF00FFFFFFUL)) * 1099511628211UL;
                return h;
            }
            public void Dispose() { _stop = true; _t.Join(); }
        }

        public static void Run(string dir, string[] only, Func<KitForm> make)
        {
            var sb = new StringBuilder();
            var f = make(); Place(f); f.Show(); Pump(700);
            var keys = f.NavKeys().Where(k => only == null || only.Contains(k)).ToList();
            sb.AppendLine("page\tbuild_ms\ttotal_ms\tchanges\tmid_states\tmid_ms\tsamples");
            int bad = 0; bool saw = false; double worst = 0;
            foreach (var k in keys.Concat(keys.Take(1)))
            {
                var sw = Stopwatch.StartNew();
                using (var s = new Sampler(f.Handle, f.ClientSize, sw, OnScreen ? f.PointToScreen(Point.Empty) : Point.Empty))
                {
                    Pump(60); int before = s.Seen.Count; double t0 = sw.Elapsed.TotalMilliseconds;
                    f.ShowPage(k); double t1 = sw.Elapsed.TotalMilliseconds;
                    Application.DoEvents(); double t2 = sw.Elapsed.TotalMilliseconds; Pump(120);
                    KeyValuePair<double, ulong>[] a; lock (s.Seen) a = s.Seen.Skip(before).Where(x => x.Key <= t2 + 25).ToArray();
                    int mid = Math.Max(0, a.Length - 1); double ms = mid > 0 ? a[a.Length - 1].Key - a[0].Key : 0;
                    if (a.Length > 0) saw = true; if (mid > 0) bad++; worst = Math.Max(worst, ms);
                    sb.AppendLine($"{k}\t{t1 - t0:0}\t{t2 - t0:0}\t{a.Length}\t{mid}\t{ms:0.0}\t{s.Count}\t{(OnScreen ? string.Join(" ", s.Where.Skip(before)) : "")}");
                }
            }
            if (!saw) sb.AppendLine("# 잘못된 측정: 화면이 바뀌는 것을 한 번도 읽지 못함");
            sb.AppendLine($"# 중간 모습이 보인 페이지 {bad}/{keys.Count + 1} · 가장 긴 것 {worst:0.0}ms");
            // 창 다시 만들기: 보이는 창이 없는 틈
            var hs = new List<IntPtr> { f.Handle }; double gap = 0; bool stop = false; var w2 = Stopwatch.StartNew();
            var th = new Thread(() =>
            {
                double from = -1;
                while (!stop)
                {
                    bool any; lock (hs) any = hs.Any(Shown);
                    double now = w2.Elapsed.TotalMilliseconds;
                    if (!any && from < 0) from = now; else if (any && from >= 0) { gap += now - from; from = -1; }
                    Thread.Sleep(0);
                }
                if (from >= 0) gap += w2.Elapsed.TotalMilliseconds - from;
            }) { IsBackground = true };
            th.Start(); Pump(80);
            Form nf = null; double r0 = w2.Elapsed.TotalMilliseconds;
            Kit.Swap(f, () => { var x = make(); Place(x); x.HandleCreated += (s, e) => { lock (hs) hs.Add(x.Handle); }; return nf = x; }, null);
            double r1 = w2.Elapsed.TotalMilliseconds; Pump(600); stop = true; th.Join();
            sb.AppendLine($"# 창 다시 만들기 {r1 - r0:0}ms · 창이 안 보인 틈 {gap:0.0}ms");
            File.WriteAllText(Path.Combine(dir, Kit.Meta.Name + (OnScreen ? "-onscreen" : "") + "-flicker.txt"), sb.ToString());
            if (nf is KitForm k2) k2.MarkRebuilding();
            nf?.Close();
        }
        static bool Shown(IntPtr h) { if (!IsWindowVisible(h)) return false; DwmGetWindowAttribute(h, 14, out int c, 4); return (c & 1) == 0; }
        static void Place(Form f) { f.StartPosition = FormStartPosition.Manual; f.Location = new Point(40, 40); if (OnScreen) f.TopMost = true; else f.Opacity = 0; f.ShowInTaskbar = false; if (f is NowKit.UI.ThemedForm t) t.NoActivateOnShow = true; }
        static void Pump(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < end) { Application.DoEvents(); Thread.Sleep(5); } }
    }
}
