// 여러 열 목록 (수만 줄도 되게 보이는 줄만 만듦): 열 폭 끌기 · 머리글 눌러 정렬 · 여러 개 고르기 · 체크 · 아이콘.
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace NowKit.UI
{
    public sealed class TRow
    {
        public object Tag; public string[] Cells; public IComparable[] Keys; public IBrush Fore; public bool Checked; 
        /// <summary>첫 열 앞의 아이콘: Ic 이름 · 또는 그림</summary>
        public string Icon; public IBrush IconBrush; public IImage Image;
        /// <summary>항상 맨 위에 두는 줄 (상위 폴더 ..)</summary>
        public bool Top;
        public TRow(object tag, params string[] cells) { Tag = tag; Cells = cells; } public TRow K(params IComparable[] keys) { Keys = keys; return this; }
    }

    public class TList : Border
    {
        internal sealed class Column { public string Text; public double Width; public int Align; }
        internal readonly List<Column> Cols = new(); readonly ListBox _box; readonly Head _head; List<TRow> _rows = new(); int _sort = -1; bool _desc; double _rowH = 32; internal double ScrollX;
        /// <summary>첫 열 앞에 체크 칸</summary>
        public bool Checks; public bool Sortable = true; public event Action CheckedChanged, SelectionChanged; public event Action<TRow> RowActivated; public string EmptyText = "비어 있습니다"; readonly TextBlock _empty;
        public TList()
        {
            Background = T.Surface; BorderBrush = T.Border; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(T.CardRadius); ClipToBounds = true; _head = new Head(this) { Height = 34 };
            _box = new ListBox { SelectionMode = SelectionMode.Multiple, Background = T.Clear, Padding = new Thickness(0), BorderThickness = new Thickness(0), ItemTemplate = new FuncDataTemplate<TRow>((r, _) => new RowView(this), true) }; ScrollViewer.SetHorizontalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
            _box.ItemContainerTheme = new Avalonia.Styling.ControlTheme(typeof(ListBoxItem)) { Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(0)), new Avalonia.Styling.Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBoxItem>((o, s) => new Avalonia.Controls.Presenters.ContentPresenter { Name = "PART_ContentPresenter", [!Avalonia.Controls.Presenters.ContentPresenter.ContentProperty] = o[!ContentControl.ContentProperty], [!Avalonia.Controls.Presenters.ContentPresenter.ContentTemplateProperty] = o[!ContentControl.ContentTemplateProperty] }.RegisterInNameScope(s))) } };
            _box.SelectionChanged += (s, e) => SelectionChanged?.Invoke(); _box.DoubleTapped += (s, e) => { if ((e.Source as Control)?.DataContext is TRow r) RowActivated?.Invoke(r); };
            _box.AddHandler(KeyDownEvent, (s, e) => { if (e.Key == Key.Enter && _box.SelectedItem is TRow r) { e.Handled = true; RowActivated?.Invoke(r); } else if (e.Key == Key.Space && Checks) { e.Handled = true; foreach (var x in SelectedRows) x.Checked = !x.Checked; RefreshRows(); CheckedChanged?.Invoke(); } }, RoutingStrategies.Tunnel);
            _box.AddHandler(ScrollViewer.ScrollChangedEvent, (s, e) => { if (e.Source is ScrollViewer v && v.Offset.X != ScrollX) { ScrollX = v.Offset.X; _head.InvalidateVisual(); } });
            _empty = new TextBlock { Foreground = T.SubText, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(20), IsHitTestVisible = false }; DockPanel.SetDock(_head, Dock.Top); Child = new DockPanel { Children = { _head, new Panel { Children = { _box, _empty } } } };
        }
        /// <param name="align">0 왼쪽 · 1 오른쪽 · 2 가운데</param>
        public TList Col(string text, double width, int align = 0) { Cols.Add(new Column { Text = I18n.T(text), Width = width, Align = align }); return this; }
        /// <summary>열 폭을 바꿈 (창 크기에 맞출 때)</summary>
        public void SetWidth(int col, double w) { if (col >= Cols.Count || Cols[col].Width == w) return; Cols[col].Width = w; RefreshRows(); }
        public void SetRowHeight(double h) { _rowH = h; RefreshRows(); } internal double RowH => _rowH;
        public void SetRows(IEnumerable<TRow> rows) { _rows = rows.ToList(); Fill(); }
        void Fill()
        {
            if (_sort >= 0)
            {
                int c = _sort; int Cmp(TRow a, TRow b) { if (a.Top != b.Top) return a.Top ? -1 : 1; int r = a.Keys != null && b.Keys != null && c < a.Keys.Length && c < b.Keys.Length ? Comparer<IComparable>.Default.Compare(a.Keys[c], b.Keys[c]) : Natural(a.Cells.ElementAtOrDefault(c) ?? "", b.Cells.ElementAtOrDefault(c) ?? ""); return _desc ? -r : r; }
                _rows = _rows.Select((r, i) => (r, i)).OrderBy(x => x, Comparer<(TRow r, int i)>.Create((x, y) => { int k = Cmp(x.r, y.r); return k != 0 ? k : x.i.CompareTo(y.i); })).Select(x => x.r).ToList();
            }
            _box.ItemsSource = _rows; _empty.Text = I18n.T(EmptyText); _empty.IsVisible = _rows.Count == 0;
        }
        /// <summary>숫자를 숫자로 보는 이름 비교 (파일 2 &lt; 파일 10)</summary>
        public static int Natural(string a, string b)
        {
            int i = 0, j = 0; while (i < a.Length && j < b.Length) { if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j])) { int s = i, t = j; while (i < a.Length && char.IsAsciiDigit(a[i])) i++; while (j < b.Length && char.IsAsciiDigit(b[j])) j++; string x = a.Substring(s, i - s).TrimStart('0'), y = b.Substring(t, j - t).TrimStart('0'); int c = x.Length != y.Length ? x.Length.CompareTo(y.Length) : string.CompareOrdinal(x, y); if (c != 0) return c; } else { int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j])); if (c != 0) return c; i++; j++; } }
            return (a.Length - i).CompareTo(b.Length - j);
        }
        public void SortBy(int col, bool desc = false) { _sort = col; _desc = desc; Fill(); _head.InvalidateVisual(); }
        public IReadOnlyList<TRow> Rows => _rows; public IEnumerable<TRow> CheckedRows => _rows.Where(r => r.Checked); public List<TRow> SelectedRows => _box.SelectedItems.OfType<TRow>().ToList(); public TRow SelectedRow { get => _box.SelectedItem as TRow; set => _box.SelectedItem = value; } public ListBox Box => _box;
        public void CheckAll(bool on) { foreach (var r in _rows) if (!r.Top) r.Checked = on; RefreshRows(); CheckedChanged?.Invoke(); }
        public void SelectAll() => _box.SelectAll();
        public void RefreshRows() { foreach (var c in _box.GetRealizedContainers()) if (c is ListBoxItem i && Find(i) is { } v) { v.InvalidateMeasure(); v.InvalidateVisual(); } _head.InvalidateVisual(); }
        static RowView Find(Visual v) { foreach (var c in Avalonia.VisualTree.VisualExtensions.GetVisualChildren(v)) { if (c is RowView r) return r; if (Find(c) is { } x) return x; } return null; }
        internal double Total => Cols.Sum(c => c.Width) + (Checks ? 38 : 0);
        internal static FormattedText Ft(string s, double w, IBrush b, FontWeight weight, int align) { var f = new FormattedText(s ?? "", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, FontStyle.Normal, weight), 13.5, b) { MaxTextWidth = Math.Max(1, w), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis }; if (align > 0) f.TextAlignment = align == 1 ? TextAlignment.Right : TextAlignment.Center; return f; }

        /// <summary>손으로 그은 듯한 체크 (굽은 선 두 개, 오른쪽 위로 살짝 벗어남)</summary>
        static Geometry InkTick(Rect r) { string P(double x, double y) => FormattableString.Invariant($"{r.X + r.Width * x},{r.Y + r.Height * y}"); return StreamGeometry.Parse($"M{P(.22, .48)}C{P(.30, .56)} {P(.36, .66)} {P(.42, .76)}C{P(.52, .48)} {P(.70, .22)} {P(.98, .02)}"); }
        sealed class RowView : Control
        {
            readonly TList _l; ListBoxItem _i; public RowView(TList l) { _l = l; }
            protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _i = Parent as ListBoxItem ?? Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(this); if (_i != null) _i.PropertyChanged += Ch; T.Changed += InvalidateVisual; }
            protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); if (_i != null) _i.PropertyChanged -= Ch; T.Changed -= InvalidateVisual; }
            void Ch(object s, AvaloniaPropertyChangedEventArgs e) { if (e.Property == ListBoxItem.IsSelectedProperty || e.Property == IsPointerOverProperty) InvalidateVisual(); }
            protected override void OnDataContextChanged(EventArgs e) { base.OnDataContextChanged(e); if (DataContext is TRow r) Avalonia.Automation.AutomationProperties.SetName(this, string.Join(", ", r.Cells)); InvalidateVisual(); }
            protected override Size MeasureOverride(Size a) => new(Math.Max(_l.Total, double.IsInfinity(a.Width) ? 0 : a.Width), _l.RowH);
            protected override void OnPointerPressed(PointerPressedEventArgs e) { if (_l.Checks && e.GetPosition(this).X < 38 && DataContext is TRow r) { r.Checked = !r.Checked; InvalidateVisual(); _l.CheckedChanged?.Invoke(); e.Handled = true; return; } base.OnPointerPressed(e); }
            public override void Render(DrawingContext c)
            {
                if (DataContext is not TRow r) return; double h = Bounds.Height, x = 0; bool sel = _i?.IsSelected == true; c.FillRectangle(sel ? T.Marker : _i?.IsPointerOver == true ? T.Hover : T.Clear, new Rect(Bounds.Size)); if (T.Notebook) c.FillRectangle(T.Border, new Rect(8, h - 1, Math.Max(0, Bounds.Width - 16), 1)); if (sel) c.FillRectangle(T.Accent, new Rect(0, T.Notebook ? 0 : 4, 3, T.Notebook ? h : h - 8));
                if (_l.Checks) { var b = new Rect(13, h / 2 - 8, 16, 16); c.DrawRectangle(r.Checked ? T.Accent : T.Input, new Pen(r.Checked ? T.Accent : T.InputBorder, 1.5), b, T.Notebook ? 2 : 4, T.Notebook ? 2 : 4); if (r.Checked && T.Notebook) { var q = new Pen(T.AccentText, 2.2, null, PenLineCap.Round, PenLineJoin.Round); c.DrawGeometry(null, q, InkTick(b)); } else if (r.Checked) { var g = Ic.Get("check").g; using (c.PushTransform(Matrix.CreateScale(0.6, 0.6) * Matrix.CreateTranslation(b.X + 0.8, b.Y + 0.8))) c.DrawGeometry(null, new Pen(T.AccentText, 3, null, PenLineCap.Round, PenLineJoin.Round), g); } x = 38; }
                for (int i = 0; i < _l.Cols.Count; i++)
                {
                    var col = _l.Cols[i]; double cw = i == _l.Cols.Count - 1 ? Math.Max(col.Width, Bounds.Width - x) : col.Width, tx = x + 12, tw = cw - 20;
                    if (i == 0 && (r.Icon != null || r.Image != null)) { if (r.Image != null) c.DrawImage(r.Image, new Rect(tx, h / 2 - 9, 18, 18)); else { var (g, fill) = Ic.Get(r.Icon); var ib = r.IconBrush ?? T.SubText; using (c.PushTransform(Matrix.CreateScale(0.75, 0.75) * Matrix.CreateTranslation(tx, h / 2 - 9))) c.DrawGeometry(fill ? ib : null, fill ? null : new Pen(ib, 2, null, PenLineCap.Round, PenLineJoin.Round), g); } tx += 26; tw -= 26; }
                    if (i < r.Cells.Length && tw > 4) { var f = Ft(r.Cells[i], tw, r.Fore ?? (i == 0 ? T.Text : T.SubText), FontWeight.Normal, col.Align); c.DrawText(f, new Point(tx, (h - f.Height) / 2)); } x += cw;
                }
            }
        }

        sealed class Head : Control
        {
            readonly TList _l; int _drag = -1; double _x0, _w0; public Head(TList l) { _l = l; T.Changed += InvalidateVisual; }
            int Edge(double px) { double x = -_l.ScrollX + (_l.Checks ? 38 : 0); for (int i = 0; i < _l.Cols.Count; i++) { x += _l.Cols[i].Width; if (i < _l.Cols.Count - 1 && Math.Abs(px - x) < 5) return i; } return -1; }
            int At(double px) { double x = -_l.ScrollX + (_l.Checks ? 38 : 0); if (px < x) return -2; for (int i = 0; i < _l.Cols.Count; i++) { x += _l.Cols[i].Width; if (px < x || i == _l.Cols.Count - 1) return i; } return -1; }
            protected override void OnPointerPressed(PointerPressedEventArgs e)
            {
                double x = e.GetPosition(this).X; _drag = Edge(x); if (_drag >= 0) { _x0 = x; _w0 = _l.Cols[_drag].Width; e.Pointer.Capture(this); return; } int c = At(x);
                if (c == -2) { _l.CheckAll(!_l.Rows.All(r => r.Checked || r.Top)); return; } if (!_l.Sortable || c < 0) return; if (_l._sort == c) _l.SortBy(c, !_l._desc); else _l.SortBy(c);
            }
            protected override void OnPointerMoved(PointerEventArgs e) { double x = e.GetPosition(this).X; Cursor = new Cursor(_drag >= 0 || Edge(x) >= 0 ? StandardCursorType.SizeWestEast : StandardCursorType.Arrow); if (_drag < 0) return; _l.Cols[_drag].Width = Math.Max(48, _w0 + x - _x0); _l.RefreshRows(); }
            protected override void OnPointerReleased(PointerReleasedEventArgs e) { _drag = -1; e.Pointer.Capture(null); }
            public override void Render(DrawingContext c)
            {
                c.FillRectangle(T.Notebook ? T.Surface : T.Surface2, new Rect(Bounds.Size)); c.FillRectangle(T.Notebook ? T.InputBorder : T.Border, new Rect(0, Bounds.Height - 1, Bounds.Width, 1)); double x = -_l.ScrollX;
                if (_l.Checks) { bool all = _l.Rows.Count > 0 && _l.Rows.All(r => r.Checked || r.Top); c.DrawRectangle(all ? T.Accent : T.Input, new Pen(all ? T.Accent : T.InputBorder, 1.5), new Rect(x + 13, 9, 16, 16), 4, 4); x += 38; }
                for (int i = 0; i < _l.Cols.Count; i++)
                {
                    var col = _l.Cols[i]; double w = i == _l.Cols.Count - 1 ? Math.Max(col.Width, Bounds.Width - x) : col.Width; bool s = _l._sort == i; var f = Ft(col.Text, w - 20 - (s ? 16 : 0), s ? T.Text : T.SubText, FontWeight.Medium, col.Align); c.DrawText(f, new Point(x + 12, (Bounds.Height - f.Height) / 2));
                    if (s) using (c.PushTransform(Matrix.CreateScale(0.6, 0.6) * Matrix.CreateTranslation(x + w - 22, Bounds.Height / 2 - 7))) c.DrawGeometry(null, new Pen(T.SubText, 2.4, null, PenLineCap.Round, PenLineJoin.Round), Ic.Get(_l._desc ? "down" : "up").g); if (i < _l.Cols.Count - 1) c.FillRectangle(T.Border, new Rect(x + w - 1, 8, 1, Bounds.Height - 16)); x += w;
                }
            }
        }
    }
}
