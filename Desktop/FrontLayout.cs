using AwAUI.Graphics.Text;

namespace Oonmo;

public sealed partial class EditorSurface
{
    // 본문 선택과 분리된 메타데이터 표다. 화면에서는 헤더와 값이 두 줄이지만 원문에서는 한 쌍이다.
    private sealed class PropertyBox(FrontValue node, int column)
    {
        public readonly FrontValue Node = node;
        public readonly int Column = column;
        public PropertyBox[] Children = [];
        public TextLayout? Text;
        public float Min, Ideal, Height;
        public Rect Bounds;
        public bool Chip;
        public bool Map => Node.Kind == FrontKind.Mapping && Children.Length != 0;
        public bool List => Node.Kind == FrontKind.Sequence && Children.Length != 0;
    }

    private Frontmatter? front;
    private PropertyBox[] properties = [];
    private readonly List<PropertyBox> frontCells = [];
    private Rect frontClip, addBox;
    private float frontWidth, frontHeight, totalWidth;
    private float FrontOffset => pans.GetValueOrDefault(-1)?.Offset ?? 0;
    internal event Action<FrontValue?, int, bool>? PropertyPressed;

    private PropertyBox MeasureProperty(FrontValue node, int column, bool chip = false)
    {
        var box = new PropertyBox(node, column) { Chip = chip };
        if (!node.Children.IsEmpty)
        {
            box.Children = node.Children.Select(n => MeasureProperty(n, column, node.Kind == FrontKind.Sequence)).ToArray();
            if (box.Map)
            {
                var (min, ideal) = GridWidths(box.Children);
                box.Min = min.Sum() + 18;
                box.Ideal = ideal.Sum() + 18;
            }
            else
            {
                box.Min = box.Children.Max(c => c.Min) + 22;
                box.Ideal = box.Children.Sum(c => c.Ideal + 5) + 17;
            }
        }
        else if (node.Kind == FrontKind.Boolean) box.Min = box.Ideal = 53;
        else
        {
            string text = node.Text.TrimEnd('\r', '\n');
            box.Text = Engine.CreateLayout(text.Length == 0 ? "—" : text, new ParagraphStyle
            {
                TextStyle = new() { FontFamilies = Fonts, FontSize = chip ? 14 : 16,
                    Color = text.Length == 0 ? MutedInk : BodyInk,
                    FontWeight = node.IsKey ? FontWeight.SemiBold : FontWeight.Normal },
                LineHeight = LineHeight.Pixels(chip ? 20 : 24),
                WhiteSpace = WhiteSpace.BreakSpaces, OverflowWrap = OverflowWrap.BreakWord,
                TextAlign = node.IsKey ? TextAlign.Center : TextAlign.Left
            }, 16384);
            float pad = chip ? 16 : CellPadding * 2;
            box.Min = Math.Clamp(CellMinimum(box.Text.MinIntrinsicWidth, box.Text.MaxIntrinsicWidth),
                18, Math.Max(40, frontWidth - 48)) + pad;
            box.Ideal = Math.Max(box.Min, box.Text.MaxIntrinsicWidth + pad);
        }
        return box;
    }

    private static (float[] Minimum, float[] Ideal) GridWidths(PropertyBox[] items)
    {
        float[] min = new float[items.Length / 2], ideal = new float[min.Length];
        for (int i = 0; i < min.Length; i++)
        {
            min[i] = Math.Max(items[2 * i].Min, items[2 * i + 1].Min);
            ideal[i] = Math.Max(items[2 * i].Ideal, items[2 * i + 1].Ideal);
        }
        return (min, ideal);
    }

    private static float ArrangeGrid(PropertyBox[] items, float width)
    {
        var (min, ideal) = GridWidths(items);
        var widths = FitColumns(min, ideal, width);
        float y = 0;
        for (int r = 0; r < 2; r++)
        {
            float h = 37;
            for (int c = 0; c < widths.Length; c++)
                h = Math.Max(h, ArrangeProperty(items[2 * c + r], widths[c]));
            float x = 0;
            for (int c = 0; c < widths.Length; c++)
            {
                items[2 * c + r].Bounds = new(x, y, widths[c], h);
                x += widths[c];
            }
            y += h;
        }
        return y;
    }

    private static float ArrangeProperty(PropertyBox box, float width)
    {
        if (box.Map) box.Height = ArrangeGrid(box.Children, width - 18) + 16;
        else if (box.List)
        {
            float left = 11, y = 6, height = 0;
            foreach (var child in box.Children)
            {
                float w = Math.Min(width - 22, child.Ideal);
                if (left > 11 && left + w > width - 10) { left = 11; y += height + 5; height = 0; }
                float h = ArrangeProperty(child, w);
                child.Bounds = new(left, y, w, h);
                height = Math.Max(height, h);
                left += w + 5;
            }
            box.Height = y + height + 6;
        }
        else if (box.Text is { } text)
        {
            text.Layout(Math.Max(1, width - (box.Chip ? 16 : CellPadding * 2)));
            box.Height = box.Chip ? text.Height + 4 : text.LineCount == 1 ? 37 : text.Height + 13;
        }
        else box.Height = box.Chip ? 24 : 37;
        return box.Height;
    }

    private void Place(PropertyBox box, float x, float y)
    {
        box.Bounds = box.Bounds.Offset(x, y);
        frontCells.Add(box);
        float top = box.Bounds.Center.Y - box.Height / 2;
        foreach (var child in box.Children)
            Place(child, box.Bounds.Left + (box.Map ? 9 : 0), top + (box.Map ? 8 : 0));
    }

    private void LayoutFront(float x, float width, ref float y)
    {
        var meta = Editor.Doc.Frontmatter;
        if (front != meta || frontWidth != width)
        {
            front = meta;
            frontWidth = width;
            properties = [];
            frontCells.Clear();
            if (meta == null) return;
            properties = meta.Items.Select((v, i) => MeasureProperty(v, i / 2)).ToArray();
            var (min, ideal) = GridWidths(properties);
            float add = meta.CanArrange ? 38 : 0;
            float w = Math.Clamp(width - add - 1, min.Sum(), ideal.Sum());
            frontHeight = meta.Error == null ? ArrangeGrid(properties, w) : 42;
            totalWidth = w + add + 1;
            foreach (var item in properties) Place(item, 0.5f, 0.5f);
            addBox = new(w + 4, 3, 32, 32);
        }
        if (front == null) return;
        frontClip = new(x, y, width, frontHeight + 1);
        var pan = Pan(-1, x, y, width, totalWidth);
        y += frontHeight + 1;
        FinishPan(pan, ref y);
        y += 16;
    }

    private Rect Position(Rect box) => box.Offset(frontClip.X - FrontOffset, frontClip.Y - scroll);

    private void DrawFront()
    {
        if (front == null) return;
        var clip = frontClip.Offset(0, -scroll);
        if (clip.Bottom < 0 || clip.Top > viewport.Bottom) return;
        using var mask = Clip(clip);
        if (front.Error is { } message)
        {
            Round(clip, 6, C("FFF1CF"));
            Label(message + "   ·   소스에서 편집", clip.Left + 12, clip.Center.Y, 14, C("8A450F"));
            return;
        }
        foreach (var cell in frontCells)
        {
            var box = Position(cell.Bounds);
            if (box.Right < clip.Left || box.Left > clip.Right || box.Bottom < 0 || box.Top > viewport.Bottom) continue;
            if (cell.Chip) Round(box, 5, C("EFF2F5"));
            else
            {
                Fill(box, Paper);
                dc.StrokeRect(box, RuleColor, new(1));
            }
            if (cell.Text is { } text)
                text.Paint(dc, new Point(box.X + (cell.Chip ? 8 : CellPadding), box.Center.Y - text.Height / 2));
            else if (cell.Node.Kind == FrontKind.Boolean)
                CheckBox(new(box.Center.X - 9, box.Center.Y - 9, 18, 18), cell.Node.Checked);
        }
        if (front.CanArrange)
        {
            var box = Position(addBox);
            Round(box, 5, MutedFill);
            Line(box.Center.X - 6, box.Center.Y, box.Center.X + 6, box.Center.Y, Accent, 1.6f);
            Line(box.Center.X, box.Center.Y - 6, box.Center.X, box.Center.Y + 6, Accent, 1.6f);
        }
    }

    internal Rect PropertyBounds(FrontValue node) =>
        Position(frontCells.First(c => ReferenceEquals(c.Node, node)).Bounds);

    internal Rect AddPropertyBounds => Position(addBox);

    internal void RevealProperty(FrontValue node)
    {
        var box = frontCells.First(c => ReferenceEquals(c.Node, node)).Bounds;
        if (pans.TryGetValue(-1, out var pan)) pan.Reveal(box.Left - 0.5f, box.Right + 0.5f);
        var area = Position(box);
        if (area.Top < searchInset || area.Bottom > viewport.Bottom)
            ScrollOffset += area.Top - searchInset - 16;
        InvalidateVisual();
    }

    private bool FrontContains(Point p) => front != null && frontClip.Offset(0, -scroll).Contains(p) &&
        (front.Error != null || p.X < frontClip.Left + totalWidth - FrontOffset);

    private bool FrontPressed(PointerEvent e)
    {
        var point = Local(e.Position);
        if (!FrontContains(point)) return false;
        e.PreventDefault();
        ime.Finish();
        Focus();
        if (front!.Error != null) PropertyPressed?.Invoke(null, -1, false);
        else if (front.CanArrange && Position(addBox).Contains(point)) PropertyPressed?.Invoke(null, front.Columns, false);
        else if (frontCells.LastOrDefault(c => Position(c.Bounds).Contains(point)) is { } hit)
        {
            // 우클릭으로 연 메뉴가 같은 이벤트의 버블링으로 곧바로 닫히지 않게 한다.
            if (e.Button == PointerButtons.Right) e.StopPropagation();
            PropertyPressed?.Invoke(hit.Node, hit.Column, e.Button == PointerButtons.Right);
        }
        return true;
    }
}
