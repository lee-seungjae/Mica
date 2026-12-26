using AwAUI.Graphics.Text;

namespace Oonmo;

public sealed partial class EditorSurface
{
    internal static readonly string[] Fonts =
        ["Mona Sans VF", "Segoe UI", "Noto Sans", "Helvetica", "Arial", "Malgun Gothic",
         "Apple SD Gothic Neo", "Noto Sans CJK KR", "DejaVu Sans"];
    private const float PageMargin = 32, MaxContentWidth = 1012, CodePadding = 16;
    private static readonly Color LinkInk = C("0969DA"), MutedInk = C("59636E"), RuleColor = C("D1D9E0"),
        HeadingRule = C("DFE4E9"), MutedFill = C("F6F8FA");
    private TextEngine Engine => Element!.Root!.TextEngine!;
    private static readonly Color BodyInk = C("1F2328"), CodeInk = C("975336");

    // 자동 줄바꿈 경계에서는 문서의 한 위치가 화면의 두 지점에 대응한다.
    // 캐럿을 어느 쪽에 표시할지는 문서와 실행 취소 기록에 저장하지 않는다.
    private bool upstream;
    private float? preferredX;
    private sealed record LayoutEntry(float Width, TextLayout Layout, InlineLayout? Inline)
    {
        public bool Fenced { get; init; }
        public TextAlign Alignment { get; init; }
        public PlacedImage[] Images { get; init; } = [];
        public PlainUrl[] AutoLinks { get; init; } = [];
    }
    private sealed record Row(Block Block, LayoutEntry Entry, int Start, float X, float Y, float Width, FigureSlot? Figure)
    {
        public TextLayout Layout => Entry.Layout;
        public float CellHeight { get; init; }
        public TableRange? Table { get; init; }
        public float CellImageLimit { get; init; }
        public Rect? TableClip { get; init; }
        public bool StripeRow { get; init; }
        public Rect CellBox => new(X - CellPadding, Y - (CellHeight - Height) / 2, Width + CellPadding * 2, CellHeight);
        public bool Clipped(Point point) => TableClip is { } clip && !clip.Contains(point);
        // 표 바깥의 여백을 누르면 잘려서 보이지 않는 셀 대신 보이는 가장자리로 캐럿을 옮긴다.
        public float PointerX(float x) => TableClip is { } clip ? Math.Clamp(x, clip.Left + 1, clip.Right - 1) : x;
        private int Display(int offset) => Entry.Inline?.Display(offset) ?? offset;
        private int Source(int offset) => Entry.Inline?.Source(offset) ?? offset;
        public int? ImageAt(Point point)
        {
            if (Clipped(point)) return null;
            foreach (var item in Entry.Images)
                if (item.Bounds.Contains(point - new Point(X, Y))) return item.Run.Offset;
            return null;
        }

        public int CharacterAt(Point point, out bool inside)
        {
            var local = point - new Point(X, Y);
            var hit = Layout.HitTest(local);
            int index = hit.Offset;
            inside = false;
            // 캐럿 양옆의 실제 글자 영역을 검사하면 오른쪽 절반이나 양방향 텍스트에서도 링크를 찾을 수 있다.
            foreach (int at in new[] { index, index - 1 })
            {
                if ((uint)at >= (uint)Layout.Text.Length) continue;
                var range = Layout.GetGraphemeAt(at);
                if (!Rects(Layout, range.Start, range.End).Any(r => r.Contains(local))) continue;
                index = range.Start;
                inside = true;
                break;
            }
            return Entry.Inline?.Source(index, character: true) ?? index;
        }

        public float Height => Figure == null ? Layout.Height :
            Figure.Error != null ? Layout.Height + 50 : Figure.Ratio > 0 ? MathF.Ceiling(Width * Figure.Ratio) : 62;
        public float Bottom => CellHeight == 0 ? Y + Height : CellBox.Bottom;
        public float MarkerY => Entry.Images.Length == 0 ? Y + Layout.GetLine(0).Height / 2 : Y + Layout.GetLine(0).Baseline - 6;
        public float PanelInset => Block.Kind == Kind.Code && Figure == null ? CodePadding : 0;
        public float RuleInset => Block.Kind is Kind.H1 or Kind.H2 ? SizeFor(Block) * 0.3f + 1 : 0;
        public float OuterTop => CellHeight == 0 ? Y - PanelInset : CellBox.Top;
        public float OuterBottom => Bottom + PanelInset + RuleInset;
        public Rect Box => new(X, Y, Width, Height);
        public int LineAt(int offset, bool trailing) => Figure != null ? 0 :
            LineIndex(Layout, Display(Math.Clamp(offset - Start, 0, Block.Length)), trailing);

        public Rect Caret(int offset, bool trailing = false)
        {
            if (Figure != null) return new Rect(offset <= Start ? X : X + Width, Y, 1.8f, Math.Min(Height, 28));
            var caret = Layout.GetCaretRect(new(Display(Math.Clamp(offset - Start, 0, Block.Length)),
                trailing ? TextAffinity.Upstream : TextAffinity.Downstream));
            if (Entry.Images.Length == 0) return new Rect(X + caret.X, Y + caret.Y, 1.8f, caret.Height);
            var line = Layout.GetLine(LineAt(offset, trailing));
            // Top과 Baseline은 모두 문단 기준이다. 그림이 커도 캐럿은 글자 높이로 제한한다.
            float em = SizeFor(Block);
            float top = Math.Max(line.Top, line.Baseline - 1.2f * em);
            float bottom = Math.Min(line.Top + line.Height, line.Baseline + 0.45f * em);
            return new Rect(X + caret.X, Y + top, 1.8f, bottom - top);
        }

        public IEnumerable<Rect> Boxes(int a, int b)
        {
            int from = Math.Max(0, a - Start), to = Math.Min(b - Start, Block.Length);
            if (from >= to) yield break;
            if (Figure != null) { yield return Box; yield break; }
            if (to == from + 1 && Block.Content.Styles[from].Image != null)
            {
                foreach (var item in Entry.Images)
                    if (item.Run.Offset == from) yield return item.Bounds.Offset(X, Y);
                yield break;
            }
            int first = Display(from);
            foreach (var rect in Rects(Layout, first, Display(to)))
                yield return rect.Offset(X, Y);
        }

        public int StartOf(LineMetrics line) => Source(line.StartOffset);
        public int EndOf(LineMetrics line) => Math.Min(Block.Length, Source(line.EndExcludingBreak));

        public int LineAtY(float y)
        {
            int index = 0;
            while (index + 1 < Layout.LineCount && y - Y >= Layout.GetLine(index + 1).Top) index++;
            return index;
        }

        public int HitLine(int index, float x, out bool trailing)
        {
            if (Figure != null)
            {
                trailing = false;
                return x < Box.Center.X ? Start : Start + Block.Length;
            }
            var line = Layout.GetLine(index);
            var hit = Layout.HitTestLine(index, x - X);
            int pos = Math.Min(Source(hit.Offset), EndOf(line));
            trailing = index + 1 < Layout.LineCount && pos == StartOf(Layout.GetLine(index + 1));
            return Start + pos;
        }
    }

    private static int LineIndex(TextLayout layout, int offset, bool trailing = false)
    {
        int lo = 0, hi = layout.LineCount;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) / 2;
            var line = layout.GetLine(mid);
            if (offset < line.StartOffset || trailing && offset == line.StartOffset && !layout.GetLine(mid - 1).HardBreak)
                hi = mid;
            else lo = mid;
        }
        return lo;
    }

    private static List<Rect> Rects(TextLayout layout, int start, int end)
    {
        List<Rect> rects = [];
        layout.GetSelectionRects(new(start, end), rects);
        return rects;
    }

    private readonly List<Row> rows = [];
    private readonly Dictionary<Block, LayoutEntry> cache = new(ReferenceEqualityComparer.Instance);
    private Document? arranged;
    private Size arrangedSize;
    private Rect viewport;
    private float searchInset;
    private readonly List<(int Start, int End, Rect Box)> quotes = [];
    private readonly List<(int Index, ItemMarker Marker, float X)> markers = [];

    // 경로 순서대로 여백을 배정하고 시작 블록에서만 장식을 배치한다.
    private (float Left, float Width) ContainerBounds(int index, float x, float width)
    {
        var block = Editor.Doc.Blocks[index];
        float end = x + width;
        int item = 0;
        for (int d = 0; d < block.Path.Length; d++)
        {
            var step = block.Path[d];
            if (step.Kind == ContainerKind.Quote)
            {
                if (step.IsStart)
                    quotes.Add((index, Editor.Doc.ContainerEnd(index, d), new Rect(x, 0, Math.Max(40, end - x), 0)));
                x += 20;
                end -= 16;
            }
            if (step.Kind == ContainerKind.Item)
            {
                var marker = block.Markers[item++];
                x += marker.Ordered ? Math.Max(32, marker.Number.ToString().Length * 10 + 16) : 32;
                if (step.IsStart) markers.Add((index, marker, x));
            }
        }
        return (x, Math.Max(40, end - x));
    }

    private float scroll, maxScroll;
    private bool reveal = true;
    private readonly record struct ResizeAnchor(int Index, int Offset, float Top, bool FollowCaret);
    private ResizeAnchor? resizeAnchor;

    // 창을 줄이면 같은 스크롤 거리에서도 줄바꿈 때문에 전혀 다른 문단이 보일 수 있다.
    // 캐럿이 화면 밖이면 사용자가 읽고 있던 첫 줄을 기준으로 삼는다.
    private ResizeAnchor? CaptureResizeAnchor()
    {
        int index = Editor.Row;
        var caret = rows[index].Caret(Editor.Caret, upstream);
        bool visible = caret.Bottom > searchInset && caret.Top < viewport.Bottom;
        if (scroll == 0)
        {
            // 맨 위에서는 첫 행의 셀이나 그림 높이가 바뀌어도 문서 시작점을 고정한다.
            reveal = visible;
            return null;
        }
        if (visible) return new(index, Editor.Caret, caret.Top, true);
        index = rows.FindIndex(row => row.OuterBottom > searchInset);
        if (index < 0) return null;
        // 짧은 셀은 세로 가운데에 있으므로 같은 행에서 가장 위부터 보이는 글자를 찾는다.
        for (int i = index + 1; i < rows.Count && rows[i].Block.Cell is { Column: > 0 }; i++)
            if (rows[i].Y < rows[index].Y) index = i;
        var row = rows[index];
        int offset = row.Start;
        if (row.Figure == null && row.Y < searchInset)
            offset += row.StartOf(row.Layout.GetLine(row.LineAtY(searchInset)));
        return new(index, offset, row.Caret(offset).Top, false);
    }

    public float ScrollMaximum => maxScroll;
    public float ScrollOffset
    {
        get => scroll;
        set
        {
            float next = Math.Clamp(value, 0, maxScroll);
            if (next == scroll) return;
            scroll = next;
            arranged = null;
            Refresh(follow: false);
        }
    }

    private static bool IsHeading(Block b) => b.Kind is >= Kind.H1 and <= Kind.H6;
    private static float SizeFor(Block b) => b.Kind switch
    {
        Kind.H1 => 32, Kind.H2 => 24, Kind.H3 => 20,
        Kind.H5 => 14, Kind.H6 or Kind.Code => 13.6f,
        _ => 16
    };

    private static bool SameBox(Ink a, Ink b) =>
        a.IsKeycap || b.IsKeycap ? a.SharesKey(b) : a.Has(Mark.Code) == b.Has(Mark.Code);

    internal static TextStyle StyleFor(Block b, Ink ink)
    {
        bool inline = b.Kind != Kind.Code && (ink.IsKeycap || ink.Has(Mark.Code));
        float size = SizeFor(b);
        float fontSize = ink.IsKeycap ? 11 : inline && !IsHeading(b) ? size * InlineLayout.CodeScale : size;
        if (ink.Has(Mark.Superscript | Mark.Subscript)) fontSize *= 0.75f;
        return new TextStyle
        {
            FontFamilies = inline || b.Kind == Kind.Code ? InlineLayout.CodeFonts : Fonts,
            FontSize = fontSize,
            BaselineShift = ink.Has(Mark.Superscript) ? fontSize * 0.5f : ink.Has(Mark.Subscript) ? -fontSize * 0.25f : 0,
            LineHeight = inline ? LineHeight.Multiple(IsHeading(b) ? 1.25f : 1.5f) : null,
            FontStyle = ink.Has(Mark.Italic) ? FontStyle.Italic : FontStyle.Normal,
            FontWeight = IsHeading(b) || b.Cell is { Header: true } || ink.Has(Mark.Bold) ? FontWeight.SemiBold : FontWeight.Normal,
            Color = ink.Link != null ? LinkInk : b.Quoted || b.Kind == Kind.H6 ? MutedInk : BodyInk,
            Decoration = ink.Has(Mark.Strike) ? TextDecorationLine.LineThrough :
                ink.Link != null ? TextDecorationLine.Underline : TextDecorationLine.None
        };
    }

    private LayoutEntry Layout(Block block, float width, TextAlign alignment = TextAlign.Left)
    {
        if (cache.TryGetValue(block, out var entry) && entry.Width == width && entry.Alignment == alignment)
            return entry;
        var style = StyleFor(block, default);
        var builder = Engine.CreateParagraphBuilder(new ParagraphStyle
        {
            TextStyle = style,
            TextAlign = alignment,
            LineHeight = LineHeight.Pixels(style.FontSize * (IsHeading(block) ? 1.25f : block.Kind == Kind.Code ? 1.45f : 1.5f)),
            WhiteSpace = WhiteSpace.BreakSpaces,
            OverflowWrap = OverflowWrap.BreakWord
        });
        InlineLayout? extras = null;
        InlineLayout Extras() => extras ??= new(StyleFor(block, new(Mark.Code)).FontSize, CellWidth, IsHeading(block));
        List<ImageRun>? runs = null;
        List<PlainUrl>? links = null;

        // 화면에만 링크 서식을 입히고, 마우스 판정도 실제로 그린 범위를 사용한다.
        IEnumerable<(int Start, int End, Ink Style, bool Escape)> DisplayRuns()
        {
            foreach (var (start, end, ink) in block.Content.Runs())
            {
                int pos = start;
                if (!ink.HasLinkSyntax && ink.Image == null && !ink.Has(Mark.Code))
                {
                    foreach (var url in PlainUrl.Find(block.Text, start, end))
                    {
                        if (pos < url.Start) yield return (pos, url.Start, ink, false);
                        (links ??= []).Add(url);
                        yield return (url.Start, url.End, ink with { Link = url.Address }, url.TrailingEscape);
                        pos = url.End;
                    }
                }
                if (pos < end) yield return (pos, end, ink, false);
            }
        }

        void AddText(int start, int end, bool escape)
        {
            // 표에서는 GitHub처럼 슬래시 등으로 이어진 영문 경로를 한 덩어리로 측정하고 그린다.
            // 서식이 바뀌는 곳도 포함하되 코드 여백이나 역슬래시가 들어가는 경계는 제외한다.
            if (block.Cell != null)
            {
                for (int i = start + 1; i <= end && i < block.Length; i++)
                {
                    if (block.Text[i - 1] is not ('/' or '!' or '|' or '}') || block.Text[i] is < '!' or > '~') continue;
                    if (i == end && (escape ||
                        !SameBox(block.Content.Styles[i - 1], block.Content.Styles[i]))) break;
                    builder.AddText(block.Text.AsSpan(start, i - start));
                    Extras().AddSuffix(i, builder, '\u2060');
                    start = i;
                }
            }
            if (start < end) builder.AddText(block.Text.AsSpan(start, end - start));
            if (escape) Extras().AddSuffix(end, builder, '\\');
        }

        if (block.IsMermaid)
        {
            if (figures[block].Error != null)
                builder.AddText(block.Length > 50000 ? block.Text[..1000] + "…" : block.Text);
        }
        else if (block.Kind == Kind.Code) builder.AddText(block.Text);
        else foreach (var (start, end, ink, escape) in DisplayRuns())
        {
            bool inline = ink.IsKeycap || ink.Has(Mark.Code);
            if (inline && (start == 0 || !SameBox(block.Content.Styles[start - 1], ink)))
                Extras().AddSpace(start, builder, ink.IsKeycap);
            if (ink.Image is { } image)
            {
                runs ??= [];
                for (int i = start; i < end; i++)
                    runs.Add(AddImage(builder, block, i, image, width));
            }
            else
            {
                if (ink != default) builder.PushStyle(StyleFor(block, ink));
                AddText(start, end, escape);
                if (ink != default) builder.Pop();
            }
            if (inline && (end == block.Length || !SameBox(block.Content.Styles[end], ink)))
                Extras().AddSpace(end, builder, ink.IsKeycap);
        }
        var layout = builder.Build();
        layout.Layout(width);
        return cache[block] = new(width, layout, extras)
        {
            Alignment = alignment,
            AutoLinks = links?.ToArray() ?? [],
            Images = runs?.Select((run, i) => new PlacedImage(run, layout.GetPlaceholderRect(i))).ToArray() ?? []
        };
    }

    internal void ClearLayoutCache()
    {
        cache.Clear();
        rows.Clear();
        arranged = null;
    }

    // GitHub의 인접 블록 바깥 여백은 한 번만 적용한다. 촘촘한 목록에서는 형제 사이에만 0.25em을 둔다.
    private float GapBefore(int index, Block block)
    {
        if (index == 0) return 0;
        if (Editor.ListGapBefore(index) == ListGap.Tight)
            return block.Path.FirstOrDefault(step => step.IsStart).Kind == ContainerKind.Item ? 4 : 0;
        if (block.Kind == Kind.Rule || rows[^1].Block.Kind == Kind.Rule) return 12;
        return IsHeading(block) && !block.Path.Any(step => step.IsStart) ? 24 : 16;
    }

    // 다음 화면을 그리기 전에도 IME와 키보드 입력 처리에 최신 줄 배치가 필요하다.
    private void EnsureRows()
    {
        var size = Bounds.Size;
        if (!ReferenceEquals(arranged, Editor.Doc) || reveal)
        {
            resizeAnchor = ModeAnchor();
            if (resizeAnchor.HasValue) reveal = resizeAnchor.Value.FollowCaret;
        }
        else if (arrangedSize == size) return;
        // 드래그 중에는 처음의 글자 위치를 유지해야 크기가 바뀔 때마다 한 줄씩 밀리지 않는다.
        else resizeAnchor ??= CaptureResizeAnchor();
        if (arrangedSize != size) ResetNavigation();
        if (cache.Count > Editor.Doc.Blocks.Count * 2 + 30) ClearLayoutCache();
        viewport = new Rect(default, size);
        float width = Math.Max(40, Math.Min(MaxContentWidth, viewport.Width - 2 * PageMargin));
        float x = MathF.Round(viewport.Center.X - width / 2);
        float y = viewport.Top + Math.Max(PageMargin, searchInset + 15);
        BeginTables();
        rows.Clear();
        quotes.Clear();
        markers.Clear();
        codePanels.Clear();
        int pos = 0;
        LayoutFront(x, width, ref y);
        if (Editor.SourceMode) LayoutSource(x, width, ref y);
        else for (int index = 0; index < Editor.Doc.Blocks.Count; index++)
        {
            var block = Editor.Doc.Blocks[index];
            var (left, available) = ContainerBounds(index, x, width);
            y += GapBefore(index, block);
            if (block.Cell != null)
            {
                var table = TableRange.At(Editor.Doc, index);
                LayoutTable(table, left, available, ref pos, ref y);
                index = table.End - 1;
                continue;
            }
            var figure = SlotFor(block);
            bool panel = block.Kind == Kind.Code && figure == null;
            if (panel) codePanels.Add(index);
            // 글머리와 본문, 캐럿, 선택 영역과 체크박스의 클릭 위치가 같은 원점을 쓴다.
            float indent = panel ? CodePadding : 0;
            float w = Math.Max(40, available - indent * 2);
            // 패널 폭은 그대로 두고 줄바꿈 폭에서만 복사 버튼 자리를 뺀다.
            float reserve = panel ? CopyButtonSize : figure != null ? 24 : 0;
            var layout = Layout(block, Math.Max(20, w - reserve));
            rows.Add(new(block, layout, pos, left + indent, y + indent, w, figure));
            y = rows[^1].OuterBottom;
            pos += block.Length + 1;
        }
        float maximum = Math.Max(0, y + 80 - viewport.Bottom);
        float offset = resizeAnchor is { } anchor
            ? rows[anchor.Index].Caret(anchor.Offset).Top - anchor.Top : scroll;
        // 세로로 긴 도표의 아래쪽을 더블클릭해도 첫 클릭이 스크롤을 옮기지 않게 한다.
        var active = rows[Editor.Row];
        bool selectedVisible = Editor.SelectedImage != null &&
            active.Boxes(Editor.Start, Editor.End).Any(box => box.Top < viewport.Bottom + offset && box.Bottom > offset);
        if ((reveal || resizeAnchor is { FollowCaret: true }) && !selectedVisible &&
            !(active.Figure != null && active.Y < viewport.Bottom + offset && active.Bottom > offset))
        {
            var caret = active.Caret(Editor.Caret, upstream);
            if (caret.Bottom - offset > viewport.Bottom - 15) offset = caret.Bottom - viewport.Bottom + 15;
            // 검색창 바로 밑까지 스크롤해 선택한 결과의 첫 줄이 가려지지 않게 한다.
            float top = caret.Top;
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
        lastCaret = Editor.Caret;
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

    internal Rect GetBlockBounds(int index)
    {
        EnsureRows();
        var row = rows[index];
        if (row.Block.Cell != null) return row.CellBox;
        return new(row.X - row.PanelInset, row.OuterTop, row.Width + 2 * row.PanelInset, row.OuterBottom - row.OuterTop);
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
            if (r.Block.Cell == null) return (Math.Max(0, Math.Max(r.Y - point.Y, point.Y - r.Bottom)), 0f);
            var rect = r.CellBox;
            float x = r.PointerX(point.X);
            float dx = Math.Max(0, Math.Max(rect.Left - x, x - rect.Right));
            float dy = Math.Max(0, Math.Max(rect.Top - point.Y, point.Y - rect.Bottom));
            return (dy, dx);
        })!;
    }

    private int Hit(Point point, out bool trailing)
    {
        var row = NearestRow(point);
        return row.HitLine(row.LineAtY(point.Y), row.PointerX(point.X), out trailing);
    }

    private (int Start, int End) HitRange(Point point, bool paragraph)
    {
        var row = NearestRow(point);
        if (paragraph || row.Figure != null) return (row.Start, row.Start + row.Block.Length);
        // 글자의 오른쪽 절반도 같은 단어에 속한다. 캐럿의 반올림된 위치를 쓰지 않는다.
        var visible = new Point(row.PointerX(point.X), point.Y);
        int offset = Math.Clamp(row.CharacterAt(visible, out _), 0, row.Block.Length);
        return Editor.WordAt(row.Start + offset);
    }

    private void MoveVisualCaret(int target, bool extend, bool trailing, Point? pointer = null)
    {
        // 자동 줄바꿈 경계를 넘을 때 문서 위치는 그대로이고 화면의 캐럿만 이동할 수 있다.
        // 이때는 편집기에서 변경 알림이 오지 않으므로 화면에서 직접 위치를 갱신한다.
        bool sideOnly = upstream != trailing && target == Editor.Caret && (extend || !Editor.HasSelection);
        upstream = trailing;
        if (extend && pointer is { } point) SelectByPointer(Editor.SelectionOrigin, target, point);
        else Editor.Move(target, extend);
        if (sideOnly) Refresh();
    }

    private void MoveVertical(bool down, bool extend)
    {
        EnsureRows();
        int index = Editor.Row;
        var row = rows[index];
        float x = preferredX ??= GetCaretRect().X;
        int step = down ? 1 : -1;
        int line = row.LineAt(Editor.Caret, upstream) + step;
        if (row.Figure != null || line < 0 || line >= row.Layout.LineCount)
        {
            index = AdjacentRow(index, step, x);
            if (index < 0 || index >= rows.Count) return;
            row = rows[index];
            line = down ? 0 : row.Layout.LineCount - 1;
        }
        int target = row.HitLine(line, x, out bool trailing);
        MoveVisualCaret(target, extend, trailing);
    }

    private void MovePage(bool down, bool extend)
    {
        var caret = GetCaretRect();
        float x = preferredX ??= caret.X;
        float height = Math.Max(1, viewport.Height - searchInset);
        float overlap = Math.Min(caret.Height, height / 2);
        float delta = (down ? 1 : -1) * (height - overlap);
        // 휠로 캐럿을 화면 밖에 둔 경우에는 지금 읽고 있는 화면을 기준으로 이동한다.
        float y = caret.Center.Y;
        if (y < searchInset || y > viewport.Bottom) y = searchInset + height / 2;
        float destination = y + delta;
        int target;
        bool trailing = false;
        if (down ? scroll >= maxScroll || destination >= rows[^1].Bottom
                 : scroll <= 0 || destination <= rows[0].Y)
        {
            target = down ? Length : 0;
            delta = down ? maxScroll - scroll : -scroll;
        }
        else
        {
            target = Hit(new(x, destination), out trailing);
            // 줄 사이 여백만큼 캐럿이 매번 밀리지 않게 실제 도착한 줄에 스크롤을 맞춘다.
            var row = rows[Editor.Doc.Locate(target).Index];
            float center = row.Caret(target, trailing).Center.Y;
            if (Math.Abs(center - destination) < overlap) delta = center - y;
        }

        // 캐럿 변경 알림에서 한 번만 배치한다. 긴 그림 안에서 위치가 같으면 화면만 이동한다.
        int before = Editor.Caret;
        float previous = scroll;
        scroll = Math.Clamp(scroll + delta, 0, maxScroll);
        MoveVisualCaret(target, extend, trailing);
        if (Editor.Caret == before && scroll != previous)
        {
            arranged = null;
            Refresh(follow: false);
        }
    }

    private void MoveToEdge(bool end, bool document, bool extend)
    {
        EnsureRows();
        var row = rows[Editor.Row];
        var line = row.Layout.GetLine(row.LineAt(Editor.Caret, upstream));
        int target = document ? (end ? Length : 0) :
            row.Start + (row.Figure != null ? (end ? row.Block.Length : 0) : (end ? row.EndOf(line) : row.StartOf(line)));
        bool trailing = !document && end && !line.HardBreak && target < row.Start + row.Block.Length;
        MoveVisualCaret(target, extend, trailing);
    }
}
