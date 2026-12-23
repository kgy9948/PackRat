// 선 아이콘 (24 격자, 선 1.8, 둥근 끝). 새 아이콘은 이 표에 한 줄: 이름 → SVG path. "f:" 로 시작하면 채움
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NowKit.UI
{
    public static class Ic
    {
        static readonly Dictionary<string, string> P = new()
        {
            ["home"] = "M4,11L12,4L20,11M6,9.5V20H18V9.5M10,20V14H14V20", ["apps"] = "M4,4H10V10H4ZM14,4H20V10H14ZM4,14H10V20H4ZM14,14H20V20H14Z", ["list"] = "M8,6H20M8,12H20M8,18H20M4,6H4.01M4,12H4.01M4,18H4.01",
            ["settings"] = "M12,9A3,3 0 1,0 12,15A3,3 0 1,0 12,9ZM19,12A7,7 0 0,0 18.8,10.4L20.6,9L18.8,5.9L16.6,6.8A7,7 0 0,0 13.9,5.2L13.6,3H10.4L10.1,5.2A7,7 0 0,0 7.4,6.8L5.2,5.9L3.4,9L5.2,10.4A7,7 0 0,0 5.2,13.6L3.4,15L5.2,18.1L7.4,17.2A7,7 0 0,0 10.1,18.8L10.4,21H13.6L13.9,18.8A7,7 0 0,0 16.6,17.2L18.8,18.1L20.6,15L18.8,13.6A7,7 0 0,0 19,12Z",
            ["refresh"] = "M20,5V10H15M4,19V14H9M19.2,10A8,8 0 0,0 5.5,7.5M4.8,14A8,8 0 0,0 18.5,16.5", ["download"] = "M12,4V15M7,10.5L12,15.5L17,10.5M5,20H19", ["upload"] = "M12,16V5M7,9.5L12,4.5L17,9.5M5,20H19", ["play"] = "M7,4.5L19,12L7,19.5Z", ["pause"] = "M8,5V19M16,5V19", ["stop"] = "M6,6H18V18H6Z",
            ["more"] = "M5,12H5.01M12,12H12.01M19,12H19.01", ["trash"] = "M4,7H20M9,7V4H15V7M6,7L7,20H17L18,7M10,11V16M14,11V16", ["folder"] = "M3,6.5A1.5,1.5 0 0,1 4.5,5H9L11,7.5H19.5A1.5,1.5 0 0,1 21,9V17.5A1.5,1.5 0 0,1 19.5,19H4.5A1.5,1.5 0 0,1 3,17.5Z", ["file"] = "M6,3H14L19,8V21H6ZM14,3V8H19",
            ["archive"] = "M4,8H20V20H4ZM3,4H21V8H3ZM10,12H14", ["lock"] = "M6,11H18V20H6ZM8.5,11V7.5A3.5,3.5 0 0,1 15.5,7.5V11", ["unlock"] = "M6,11H18V20H6ZM8.5,11V7.5A3.5,3.5 0 0,1 15,6", ["key"] = "M8,12A4,4 0 1,0 8,20A4,4 0 1,0 8,12ZM11,13L20,4M16,8L19,11", ["search"] = "M11,4A7,7 0 1,0 11,18A7,7 0 1,0 11,4ZM16.2,16.2L20.5,20.5",
            ["close"] = "M6,6L18,18M18,6L6,18", ["check"] = "M5,12.5L10,17.5L19.5,7", ["plus"] = "M12,5V19M5,12H19", ["minus"] = "M5,12H19", ["up"] = "M6,15L12,9L18,15", ["down"] = "M6,9L12,15L18,9", ["left"] = "M15,6L9,12L15,18", ["right"] = "M9,6L15,12L9,18", ["back"] = "M20,12H5M11,6L5,12L11,18", ["forward"] = "M4,12H19M13,6L19,12L13,18",
            ["copy"] = "M9,9H20V20H9ZM5,15H4V4H15V5", ["edit"] = "M4,20H8L19,9L15,5L4,16ZM13,7L17,11", ["save"] = "M4,4H16L20,8V20H4ZM8,4V9H15V4M8,20V14H16V20", ["globe"] = "M12,3A9,9 0 1,0 12,21A9,9 0 1,0 12,3ZM3,12H21M12,3C8,8 8,16 12,21M12,3C16,8 16,16 12,21", ["link"] = "M10,14A4,4 0 0,0 15.7,14L19,10.7A4,4 0 0,0 13.3,5L12,6.3M14,10A4,4 0 0,0 8.3,10L5,13.3A4,4 0 0,0 10.7,19L12,17.7",
            ["external"] = "M14,4H20V10M20,4L11,13M18,14V20H4V6H10", ["info"] = "M12,3A9,9 0 1,0 12,21A9,9 0 1,0 12,3ZM12,11V16M12,8H12.01", ["warn"] = "M12,4L21.5,20H2.5ZM12,10V14.5M12,17H12.01", ["error"] = "M12,3A9,9 0 1,0 12,21A9,9 0 1,0 12,3ZM9,9L15,15M15,9L9,15", ["ok"] = "M12,3A9,9 0 1,0 12,21A9,9 0 1,0 12,3ZM8,12.5L11,15.5L16.5,9.5", ["history"] = "M4,5V10H9M4.8,10A8,8 0 1,1 4.5,14M12,8V12.5L15,14.5",
            ["mail"] = "M3,6H21V18H3ZM3.5,6.5L12,13L20.5,6.5", ["bug"] = "M8,9A4,4 0 0,1 16,9V15A4,4 0 0,1 8,15ZM12,9V19M8,12H3M21,12H16M8.5,16L5,19M15.5,16L19,19M8.5,8L5.5,5M15.5,8L18.5,5", ["heart"] = "M12,20L4.5,12.5A4.7,4.7 0 0,1 11.2,6L12,6.8L12.8,6A4.7,4.7 0 0,1 19.5,12.5Z", ["terminal"] = "M3,5H21V19H3ZM7,9.5L10,12L7,14.5M12,15H16", ["power"] = "M12,3V11M7,6.5A7.5,7.5 0 1,0 17,6.5",
            ["user"] = "M12,4A4,4 0 1,0 12,12A4,4 0 1,0 12,4ZM4.5,20C5,16 8,14.5 12,14.5C16,14.5 19,16 19.5,20", ["users"] = "M9,5A3.5,3.5 0 1,0 9,12A3.5,3.5 0 1,0 9,5ZM2.5,19.5C3,16 5.5,14.5 9,14.5C12.5,14.5 15,16 15.5,19.5M15.5,5.3A3.5,3.5 0 0,1 15.5,11.7M18,14.8C20,15.5 21.2,17 21.5,19.5", ["cloud"] = "M7,18.5A4.5,4.5 0 0,1 6.6,9.5A6,6 0 0,1 18,10.5A4,4 0 0,1 17.5,18.5Z", ["server"] = "M4,4H20V10H4ZM4,14H20V20H4ZM8,7H8.01M8,17H8.01M12,7H16M12,17H16", ["monitor"] = "M3,4H21V16H3ZM9,20H15M12,16V20", ["phone"] = "M7,2.5H17V21.5H7ZM11,18.5H13", ["cpu"] = "M7,7H17V17H7ZM10,3V7M14,3V7M10,17V21M14,17V21M3,10H7M3,14H7M17,10H21M17,14H21",
            ["share"] = "M18,3A2.5,2.5 0 1,0 18,8A2.5,2.5 0 1,0 18,3ZM6,9.5A2.5,2.5 0 1,0 6,14.5A2.5,2.5 0 1,0 6,9.5ZM18,16A2.5,2.5 0 1,0 18,21A2.5,2.5 0 1,0 18,16ZM8.2,10.8L15.8,6.7M8.2,13.2L15.8,17.3", ["send"] = "M21,3L3,10.5L10.5,13.5L13.5,21ZM21,3L10.5,13.5", ["wifi"] = "M3,9A13,13 0 0,1 21,9M6,12.5A8.5,8.5 0 0,1 18,12.5M9,16A4,4 0 0,1 15,16M12,19.5H12.01", ["shield"] = "M12,3L20,6V11C20,16 16.5,19.5 12,21C7.5,19.5 4,16 4,11V6ZM8.5,12L11,14.5L15.5,10",
            ["image"] = "M3,4H21V20H3ZM8,8A1.5,1.5 0 1,0 8,11A1.5,1.5 0 1,0 8,8ZM3.5,18L9,13L13,17L16,14L20.5,18", ["music"] = "M9,18V5L20,3V16M6.5,15.5A2.5,2.5 0 1,0 6.5,20.5A2.5,2.5 0 1,0 6.5,15.5ZM17.5,13.5A2.5,2.5 0 1,0 17.5,18.5A2.5,2.5 0 1,0 17.5,13.5Z", ["video"] = "M3,6H15V18H3ZM15,10.5L21,7V17L15,13.5", ["star"] = "M12,3.5L14.6,9L20.5,9.7L16.1,13.8L17.3,19.7L12,16.8L6.7,19.7L7.9,13.8L3.5,9.7L9.4,9Z", ["pin"] = "M9,4H15L14.5,10L17.5,13.5H6.5L9.5,10ZM12,13.5V20.5", ["eye"] = "M2.5,12C5,7.5 8.5,5.5 12,5.5C15.5,5.5 19,7.5 21.5,12C19,16.5 15.5,18.5 12,18.5C8.5,18.5 5,16.5 2.5,12ZM12,9A3,3 0 1,0 12,15A3,3 0 1,0 12,9Z", ["flask"] = "M9.5,3H14.5M10.5,3V9L4.5,19A1.3,1.3 0 0,0 5.6,21H18.4A1.3,1.3 0 0,0 19.5,19L13.5,9V3M7.5,15H16.5",
            ["sun"] = "M12,8A4,4 0 1,0 12,16A4,4 0 1,0 12,8ZM12,2.5V4.5M12,19.5V21.5M2.5,12H4.5M19.5,12H21.5M5.3,5.3L6.7,6.7M17.3,17.3L18.7,18.7M18.7,5.3L17.3,6.7M6.7,17.3L5.3,18.7", ["moon"] = "M20,14.5A8.5,8.5 0 1,1 9.5,4A7,7 0 0,0 20,14.5Z", ["bell"] = "M6,16.5V11A6,6 0 0,1 18,11V16.5L19.5,18H4.5ZM10,20.5H14", ["clock"] = "M12,3A9,9 0 1,0 12,21A9,9 0 1,0 12,3ZM12,7V12.5L15.5,14.5", ["sort"] = "M7,4V20M3.5,16.5L7,20L10.5,16.5M17,20V4M13.5,7.5L17,4L20.5,7.5", ["filter"] = "M4,5H20L14,12.5V19L10,17V12.5Z", ["text"] = "M5,6V4H19V6M12,4V20M9,20H15",
            ["disk"] = "M12,4C16.5,4 20,5.3 20,7C20,8.7 16.5,10 12,10C7.5,10 4,8.7 4,7C4,5.3 7.5,4 12,4ZM4,7V17C4,18.7 7.5,20 12,20C16.5,20 20,18.7 20,17V7M4,12C4,13.7 7.5,15 12,15C16.5,15 20,13.7 20,12", ["extract"] = "M4,9V20H20V9M12,15V3.5M8,7.5L12,3.5L16,7.5", ["compress"] = "M4,9V20H20V9M12,3.5V15M8,11L12,15L16,11", ["package"] = "M12,3L20.5,7.5V16.5L12,21L3.5,16.5V7.5ZM3.5,7.5L12,12L20.5,7.5M12,12V21", ["dot"] = "f:M12,8A4,4 0 1,0 12,16A4,4 0 1,0 12,8Z",
        };
        static readonly Dictionary<string, Geometry> G = new();
        public static bool Has(string name) => name != null && P.ContainsKey(name);
        /// <summary>앱만의 아이콘 더하기</summary>
        public static void Add(string name, string path) { P[name] = path; G.Remove(name); }
        internal static (Geometry g, bool fill) Get(string name)
        {
            string p = P.TryGetValue(name ?? "", out var v) ? v : P["dot"]; bool f = p.StartsWith("f:"); if (!G.TryGetValue(name ?? "", out var g)) G[name ?? ""] = g = StreamGeometry.Parse(f ? p.Substring(2) : p); return (g, f);
        }
    }

    /// <summary>아이콘 하나. Brush 를 주지 않으면 글자색을 따라감</summary>
    public class TIcon : Control
    {
        public static readonly StyledProperty<string> IconProperty = AvaloniaProperty.Register<TIcon, string>(nameof(Icon)); public static readonly StyledProperty<IBrush> BrushProperty = AvaloniaProperty.Register<TIcon, IBrush>(nameof(Brush));
        public string Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); } public IBrush Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }
        static TIcon() { AffectsRender<TIcon>(IconProperty, BrushProperty, Avalonia.Controls.Documents.TextElement.ForegroundProperty); }
        public TIcon(string icon, double size = 18, IBrush brush = null) { Icon = icon; Width = Height = size; Brush = brush; VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center; IsHitTestVisible = false; }
        public override void Render(DrawingContext c)
        {
            var (g, fill) = Ic.Get(Icon); var b = Brush ?? GetValue(Avalonia.Controls.Documents.TextElement.ForegroundProperty) ?? T.Text; double k = Math.Min(Bounds.Width, Bounds.Height) / 24;
            using (c.PushTransform(Matrix.CreateScale(k, k))) c.DrawGeometry(fill ? b : null, fill ? null : new Pen(b, Icon == "more" || Icon == "list" ? 2.4 : 1.8, null, PenLineCap.Round, PenLineJoin.Round), g);
        }
    }
}
