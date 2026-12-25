using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Mica;

public sealed partial class EditorSurface
{
    internal static readonly FontFamily Fonts = new(
        "Pretendard, Malgun Gothic, Apple SD Gothic Neo, Noto Sans CJK KR, Segoe UI, DejaVu Sans");
    private static readonly FontFamily Mono = new(
        "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, " + Fonts.Name);
    private static readonly IBrush BodyInk = C("354244"), CodeInk = C("975336"), DoneInk = C("86918E");

    // 자동 줄바꿈 경계에서는 문서의 한 위치가 화면의 두 지점에 대응한다.
    // 캐럿을 어느 쪽에 표시할지는 문서와 실행 취소 기록에 저장하지 않는다.
    private bool upstream;
    private double? preferredX;
    private sealed record LayoutEntry(double Width, TextLayout Layout, InlineCode? Code)
    {
        public TextAlignment Alignment { get; init; }
        public PlacedImage[] Images { get; init; } = [];
    }
    private sealed record Row(Block Block, LayoutEntry Entry, int Start, double X, double Y, double Width, FigureSlot? Figure)
    {
        public TextLayout Layout => Entry.Layout;
        public double CellHeight { get; init; }
        public bool StripeRow { get; init; }
        public Rect CellBox => new(X - CellPadding, Y - 6, Width + CellPadding * 2, CellHeight);
        private int Display(int offset) => Entry.Code?.Display(offset) ?? offset;
        private int Source(int offset) => Entry.Code?.Source(offset) ?? offset;
        public int? ImageAt(Point point)
        {
            foreach (var item in Entry.Images)
                if (item.Bounds.Contains(point - new Vector(X, Y))) return item.Run.Offset;
            return null;
        }

        public int CharacterAt(Point point, out bool inside)
        {
            var hit = Layout.HitTestPoint(new Point(point.X - X, point.Y - Y));
            inside = hit.IsInside;
            int index = hit.CharacterHit.FirstCharacterIndex;
            return Entry.Code?.Source(index, character: true) ?? index;
        }

        public double Height => Figure == null ? Layout.Height :
            Figure.Error != null ? Layout.Height + 50 : Figure.Ratio > 0 ? Math.Ceiling(Width * Figure.Ratio) : 62;
        public double Bottom => CellHeight == 0 ? Y + Height : CellBox.Bottom;
        public double MarkerY => Entry.Images.Length == 0 ? Y + 15 : Y + Layout.TextLines[0].Baseline - 6;
        public Rect Box => new(X, Y, Width, Height);
        public int LineAt(int offset, bool trailing) => Figure != null ? 0 :
            Layout.GetLineIndexFromCharacterIndex(Display(Math.Clamp(offset - Start, 0, Block.Length)), trailing);

        public Rect Caret(int offset, bool trailing = false)
        {
            if (Figure != null) return new Rect(offset <= Start ? X : X + Width, Y, 1.8, Math.Min(Height, 28));
            var index = LineAt(offset, trailing);
            var lines = Layout.TextLines;
            var line = lines[index];
            double top = Y;
            for (int i = 0; i < index; i++) top += lines[i].Height;
            var x = line.GetDistanceFromCharacterHit(new CharacterHit(Display(offset - Start)));
            if (Entry.Images.Length > 0)
            {
                // 큰 그림이 있는 줄에서도 캐럿은 글자 기준선에 맞춘다.
                double em = StyleFor(Block, default).FontRenderingEmSize;
                double above = Math.Min(line.Baseline, 1.2 * em);
                return new Rect(X + x, top + line.Baseline - above, 1.8, above + Math.Min(line.Height - line.Baseline, em * 0.45));
            }
            return new Rect(X + x, top, 1.8, line.Height);
        }

        public IEnumerable<Rect> Boxes(int a, int b)
        {
            int from = Math.Max(0, a - Start), to = Math.Min(b - Start, Block.Length);
            if (from >= to) yield break;
            if (Figure != null) { yield return Box; yield break; }
            if (to == from + 1 && Block.Content.Styles[from].Image != null)
            {
                foreach (var item in Entry.Images)
                    if (item.Run.Offset == from) yield return item.Bounds.Translate(new Vector(X, Y));
                yield break;
            }
            int first = Display(from);
            foreach (var rect in Layout.HitTestTextRange(first, Display(to) - first))
                yield return rect.Translate(new Vector(X, Y));
        }

        public int StartOf(TextLine line) => Source(line.FirstTextSourceIndex);
        public int EndOf(TextLine line) =>
            Math.Min(Block.Length, Source(line.FirstTextSourceIndex + line.Length - line.NewLineLength));

        public int HitLine(int index, double x, out bool trailing)
        {
            if (Figure != null)
            {
                trailing = false;
                return x < Box.Center.X ? Start : Start + Block.Length;
            }
            var line = Layout.TextLines[index];
            var hit = line.GetCharacterHitFromDistance(x - X);
            int pos = Math.Min(Source(hit.FirstCharacterIndex + hit.TrailingLength), EndOf(line));
            trailing = index + 1 < Layout.TextLines.Count && pos == StartOf(Layout.TextLines[index + 1]);
            return Start + pos;
        }
    }

    private readonly List<Row> rows = [];
    private readonly Dictionary<Block, LayoutEntry> cache = new(ReferenceEqualityComparer.Instance);
    private Document? arranged;
    private Size arrangedSize;
    private Rect viewport;
    private double searchInset;
    private readonly List<(int Start, int End, Rect Box)> quotes = [];
    private readonly List<(int Index, ItemMarker Marker, double X)> markers = [];

    // 경로 순서대로 여백을 배정하고 시작 블록에서만 장식을 배치한다.
    private (double Left, double Width) ContainerBounds(int index, double x, double width)
    {
        var block = Editor.Doc.Blocks[index];
        double end = x + width;
        int item = 0;
        for (int d = 0; d < block.Path.Length; d++)
        {
            var step = block.Path[d];
            if (step.Kind == ContainerKind.Quote)
            {
                if (step.IsStart)
                    quotes.Add((index, Editor.Doc.ContainerEnd(index, d), new Rect(x, 0, Math.Max(40, end - x), 0)));
                x += 19;
                end -= 19;
            }
            if (step.Kind == ContainerKind.Item)
            {
                var marker = block.Markers[item++];
                x += marker.Ordered ? Math.Max(31, marker.Number.ToString().Length * 10 + 16) : 31;
                if (step.IsStart) markers.Add((index, marker, x));
            }
        }
        return (x, Math.Max(40, end - x));
    }

    private double scroll, maxScroll, publishedOffset, publishedMaximum;
    private bool reveal = true;

    public static readonly DirectProperty<EditorSurface, double> ScrollMaximumProperty =
        AvaloniaProperty.RegisterDirect<EditorSurface, double>(nameof(ScrollMaximum), s => s.ScrollMaximum);
    public static readonly DirectProperty<EditorSurface, double> ScrollOffsetProperty =
        AvaloniaProperty.RegisterDirect<EditorSurface, double>(nameof(ScrollOffset),
            s => s.ScrollOffset, (s, v) => s.ScrollOffset = v);

    public double ScrollMaximum => publishedMaximum;
    public double ScrollOffset
    {
        get => publishedOffset;
        set
        {
            double next = Math.Clamp(value, 0, maxScroll);
            if (next == scroll) return;
            scroll = next;
            arranged = null;
            Refresh(follow: false);
        }
    }

    private static bool IsHeading(Block b) => b.Kind is >= Kind.H1 and <= Kind.H6;
    private static GenericTextRunProperties StyleFor(Block b, Ink ink)
    {
        bool inline = b.Kind != Kind.Code && ink.Has(Mark.Code);
        double size = b.Kind switch
        {
            Kind.H1 => 34, Kind.H2 => 23, Kind.H3 => 20,
            Kind.H4 => 18, Kind.H5 => 16, Kind.H6 => 15,
            _ => b.Kind == Kind.Code ? 15 : 17
        };
        if (inline) size = InlineCode.FontSize(size * InlineCode.Scale);
        var family = inline ? InlineCode.Font : b.Kind == Kind.Code ? Mono : Fonts;
        var face = new Typeface(family, ink.Has(Mark.Italic) ? FontStyle.Italic : FontStyle.Normal,
            IsHeading(b) || b.Cell is { Header: true } || ink.Has(Mark.Bold) ? FontWeight.Bold : FontWeight.Normal);
        var brush = ink.Link != null ? Accent : b.Done ? DoneInk : inline ? InlineCode.Foreground :
            b.Kind == Kind.Quote ? Accent : b.Kind == Kind.Code ? CodeInk : IsHeading(b) ? InkColor : BodyInk;
        return new GenericTextRunProperties(face, size, foregroundBrush: brush,
            textDecorations: b.Done || ink.Has(Mark.Strike) ? TextDecorations.Strikethrough :
                ink.Link != null ? TextDecorations.Underline : null);
    }

    private LayoutEntry Layout(Block block, double width, TextAlignment alignment = TextAlignment.Left)
    {
        if (cache.TryGetValue(block, out var entry))
        {
            if (entry.Width == width && entry.Alignment == alignment) return entry;
            entry.Layout.Dispose();
        }
        var style = StyleFor(block, default);
        var (display, overrides, code) = PrepareText(block, style.FontRenderingEmSize);
        if (block.Content.HasImages)
            return cache[block] = LayoutImages(block, width, style, display, overrides, code, alignment);
        if (block.IsMermaid)
        {
            if (figures[block].Error == null) display = "";
            else if (display.Length > 50000) display = display[..1000] + "…";
        }
        var layout = new TextLayout(display, style.Typeface, style.FontRenderingEmSize, style.ForegroundBrush,
            textAlignment: alignment, textWrapping: TextWrapping.Wrap, maxWidth: width, textDecorations: style.TextDecorations,
            lineHeight: style.FontRenderingEmSize * (IsHeading(block) ? 1.4 : 1.72), textStyleOverrides: overrides);
        return cache[block] = new(width, layout, code) { Alignment = alignment };
    }

    internal void ClearLayoutCache()
    {
        foreach (var entry in cache.Values) entry.Layout.Dispose();
        cache.Clear();
        rows.Clear();
        arranged = null;
    }

    // 다음 화면을 그리기 전에도 IME와 키보드 입력 처리에 최신 줄 배치가 필요하다.
    private void EnsureRows()
    {
        var size = Bounds.Size;
        if (ReferenceEquals(arranged, Editor.Doc) && arrangedSize == size && !reveal) return;
        if (cache.Count > Editor.Doc.Blocks.Count * 2 + 30) ClearLayoutCache();
        viewport = new Rect(size);
        double width = Math.Max(40, Math.Min(710, viewport.Width - 88));
        double x = Math.Round(viewport.Center.X - width / 2);
        double y = viewport.Top + Math.Max(39, searchInset + 15);
        rows.Clear();
        quotes.Clear();
        markers.Clear();
        int pos = 0;
        for (int index = 0; index < Editor.Doc.Blocks.Count; index++)
        {
            var block = Editor.Doc.Blocks[index];
            var (left, available) = ContainerBounds(index, x, width);
            if (Editor.ListGapBefore(index) == ListGap.Loose) y += 16;
            if (block.Path.Any(s => s is { Kind: ContainerKind.Quote, IsStart: true })) y += 14;
            if (block.Cell != null)
            {
                var table = TableRange.At(Editor.Doc, index);
                LayoutTable(table, left, available, ref pos, ref y);
                index = table.End - 1;
                continue;
            }
            bool panel = block.Kind == Kind.Code;
            var figure = SlotFor(block);
            // 글머리와 본문, 캐럿, 선택 영역과 체크박스의 클릭 위치가 같은 원점을 쓴다.
            double indent = panel && figure == null ? 19 : 0;
            double w = Math.Max(40, available - indent * 2);
            var layout = Layout(block, figure == null ? w : Math.Max(20, w - 24));
            if (panel) y += 14;
            if (IsHeading(block) && pos > 0) y += 20;
            rows.Add(new(block, layout, pos, left + indent, y, w, figure));
            // 목록 안에서는 다음 블록 앞에 목록 간격만 둔다. 목록을 벗어날 때는 원래 문단 여백을 쓴다.
            bool listBoundary = block.Leaf == Kind.Body && block.Path is [.., { Kind: ContainerKind.Item }] &&
                index + 1 < Editor.Doc.Blocks.Count && Editor.ListGapBefore(index + 1) != ListGap.None;
            double margin = listBoundary ? 0 : panel || block.Quoted ? 21 : block.Kind == Kind.Body ? 16 : block.IsList ? 7 : 10;
            y += Math.Ceiling(rows[^1].Height) + margin;
            pos += block.Length + 1;
        }
        double maximum = Math.Max(0, y + 80 - viewport.Bottom);
        double offset = scroll;
        // 세로로 긴 도표의 아래쪽을 더블클릭해도 첫 클릭이 스크롤을 옮기지 않게 한다.
        var active = rows[Editor.Row];
        bool selectedVisible = Editor.SelectedImage != null &&
            active.Boxes(Editor.Start, Editor.End).Any(box => box.Top < viewport.Bottom + offset && box.Bottom > offset);
        if (reveal && !selectedVisible && !(active.Figure != null && active.Y < viewport.Bottom + offset && active.Bottom > offset))
        {
            var caret = active.Caret(Editor.Caret, upstream);
            if (caret.Bottom - offset > viewport.Bottom - 15) offset = caret.Bottom - viewport.Bottom + 15;
            // 검색창 바로 밑까지 스크롤해 선택한 결과의 첫 줄이 가려지지 않게 한다.
            double top = caret.Top;
            if (Model.Search.CanReplace)
            {
                var first = active.Caret(Editor.Start);
                if (caret.Bottom - first.Top <= viewport.Height - searchInset - 30) top = first.Top;
            }
            if (top - offset < viewport.Top + searchInset + 15) offset = top - viewport.Top - searchInset - 15;
        }
        offset = Math.Clamp(offset, 0, maximum);
        if (offset != 0)
            for (int i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Y = rows[i].Y - offset };
        // 멀어진 그림은 높이만 유지한다. 다시 보이면 디스크 캐시에서 읽는다.
        foreach (var row in rows)
            if (row.Figure != null && (row.Bottom < -size.Height || row.Y > size.Height * 2))
                row.Figure.Dispose();
        if (images.Count > 0)
        {
            var near = rows.Where(r => r.Bottom >= -size.Height && r.Y <= size.Height * 2)
                .SelectMany(r => r.Entry.Images).Select(item => item.Run.Slot).ToHashSet();
            foreach (var slot in images.Values)
                if (!near.Contains(slot)) slot.Dispose();
        }
        arranged = Editor.Doc;
        arrangedSize = size;
        reveal = false;
        maxScroll = maximum;
        scroll = offset;
    }

    public Rect GetCaretRect()
    {
        EnsureRows();
        return rows[Editor.Row].Caret(Editor.Caret, upstream);
    }

    internal Rect GetTextBounds(int start, int length = 0)
    {
        EnsureRows();
        var row = rows[Editor.Doc.Locate(start).Index];
        return row.Boxes(start, start + length).FirstOrDefault(row.Caret(start));
    }

    private Row NearestRow(Point point)
    {
        EnsureRows();
        return rows.MinBy(r =>
        {
            if (r.Block.Cell == null) return (Math.Max(0, Math.Max(r.Y - point.Y, point.Y - r.Bottom)), 0d);
            var rect = r.CellBox;
            double dx = Math.Max(0, Math.Max(rect.Left - point.X, point.X - rect.Right));
            double dy = Math.Max(0, Math.Max(rect.Top - point.Y, point.Y - rect.Bottom));
            return (dy, dx);
        })!;
    }

    private int Hit(Point point, out bool trailing)
    {
        var row = NearestRow(point);
        var lines = row.Layout.TextLines;
        double y = point.Y - row.Y;
        int index = 0;
        while (index + 1 < lines.Count && y >= lines[index].Height) y -= lines[index++].Height;
        return row.HitLine(index, point.X, out trailing);
    }

    private (int Start, int End) HitRange(Point point, bool paragraph)
    {
        var row = NearestRow(point);
        if (paragraph || row.Figure != null) return (row.Start, row.Start + row.Block.Length);
        // 글자의 오른쪽 절반도 같은 단어에 속한다. 캐럿의 반올림된 위치를 쓰지 않는다.
        int offset = Math.Clamp(row.CharacterAt(point, out _), 0, row.Block.Length);
        return Editor.WordAt(row.Start + offset);
    }

    private void MoveVisualCaret(int target, bool extend, bool trailing)
    {
        // 자동 줄바꿈 경계를 넘을 때 문서 위치는 그대로이고 화면의 캐럿만 이동할 수 있다.
        // 이때는 편집기에서 변경 알림이 오지 않으므로 화면에서 직접 위치를 갱신한다.
        bool sideOnly = upstream != trailing && target == Editor.Caret && (extend || !Editor.HasSelection);
        upstream = trailing;
        Editor.Move(target, extend);
        if (sideOnly) Refresh();
    }

    private void MoveVertical(bool down, bool extend)
    {
        EnsureRows();
        int index = Editor.Row;
        var row = rows[index];
        double x = preferredX ??= GetCaretRect().X;
        int step = down ? 1 : -1;
        int line = row.LineAt(Editor.Caret, upstream) + step;
        if (row.Figure != null || line < 0 || line >= row.Layout.TextLines.Count)
        {
            index = AdjacentRow(index, step, x);
            if (index < 0 || index >= rows.Count) return;
            row = rows[index];
            line = down ? 0 : row.Layout.TextLines.Count - 1;
        }
        int target = row.HitLine(line, x, out bool trailing);
        MoveVisualCaret(target, extend, trailing);
    }

    private void MoveToEdge(bool end, bool document, bool extend)
    {
        EnsureRows();
        var row = rows[Editor.Row];
        var line = row.Layout.TextLines[row.LineAt(Editor.Caret, upstream)];
        int target = document ? (end ? Length : 0) :
            row.Start + (row.Figure != null ? (end ? row.Block.Length : 0) : (end ? row.EndOf(line) : row.StartOf(line)));
        bool trailing = !document && end && line.NewLineLength == 0 && target < row.Start + row.Block.Length;
        MoveVisualCaret(target, extend, trailing);
    }
}
