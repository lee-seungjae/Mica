namespace Oonmo;

public sealed partial class EditorSurface
{
    // 겹치는 1px 테두리는 양쪽 셀이 반씩 차지하고, 표의 양 끝에 반 픽셀씩 더한다.
    private const float CellPadding = 13 + 0.5f, VerticalPadding = 6 + 0.5f;

    private TextAlign CellAlignment(TableRange table, TableCell cell) =>
        Editor.Doc.Blocks[table.Start + cell.Column].Cell!.Alignment switch
        {
            ColumnAlignment.Right => TextAlign.Right,
            ColumnAlignment.Center => TextAlign.Center,
            ColumnAlignment.Default when cell.Header => TextAlign.Center,
            _ => TextAlign.Left
        };

    // 한글처럼 글자마다 줄을 나눌 수 있어도 폭이 좁은 표에서 한 글자씩 세로로 쌓이지 않도록 한다.
    private static float CellMinimum(float min, float ideal) => Math.Max(min, Math.Min(64, ideal));

    private static float[] FitColumns(float[] minimum, float[] preferred, float space)
    {
        float minTotal = minimum.Sum(), ideal = preferred.Sum();
        float ratio = ideal > minTotal ? Math.Clamp((space - minTotal) / (ideal - minTotal), 0, 1) : 0;
        var widths = new float[minimum.Length];
        for (int c = 0; c < widths.Length; c++)
            widths[c] = minimum[c] + (preferred[c] - minimum[c]) * ratio;
        return widths;
    }

    private void LayoutTable(TableRange table, float x, float width, ref int pos, ref float y)
    {
        var minimum = new float[table.Columns];
        var preferred = new float[table.Columns];
        float limit = Math.Max(1, width - 1 - CellPadding * 2);
        // 브라우저의 자동 표 배치처럼 각 열의 최소 폭과 줄을 접지 않은 폭을 모든 행에서 구한다.
        // 측정할 때는 표 전체의 가용 폭으로 그림만 제한한다. 이전 셀 폭을 쓰면 창을 키워도 그림이 작게 남는다.
        for (int i = table.Start; i < table.End; i++)
        {
            var block = Editor.Doc.Blocks[i];
            var cell = block.Cell!;
            var layout = Layout(block, limit, CellAlignment(table, cell)).Layout;
            int c = cell.Column;
            float min = Math.Max(1, CellMinimum(layout.MinIntrinsicWidth, layout.MaxIntrinsicWidth));
            minimum[c] = Math.Max(minimum[c], min);
            preferred[c] = Math.Max(preferred[c], Math.Max(min, layout.MaxIntrinsicWidth));
        }

        float space = width - 1 - 2 * CellPadding * table.Columns;
        float minTotal = minimum.Sum();
        var widths = FitColumns(minimum, preferred, space);

        Rect? clip = null;
        var pan = Pan(table.Start, x, y, width, minTotal - space + width);
        if (pan != null)
        {
            clip = new Rect(x, viewport.Top, width, viewport.Height);
            x -= pan.Offset;
        }

        y += 0.5f;
        for (int r = 0; r < table.Rows; r++)
        {
            float left = x + 0.5f;
            float height = 24;
            for (int c = 0; c < table.Columns; c++)
            {
                var block = Editor.Doc.Blocks[table.Index(r, c)];
                var entry = cache[block];
                float w = widths[c];
                // 같은 문단의 글꼴·서식 측정을 재사용하고 최종 너비가 바뀔 때만 줄과 그림 위치를 다시 잡는다.
                if (entry.Layout.MaxWidth != w)
                {
                    entry.Layout.Layout(w);
                    for (int i = 0; i < entry.Images.Length; i++)
                        entry.Images[i] = entry.Images[i] with { Bounds = entry.Layout.GetPlaceholderRect(i) };
                }
                // 한 줄의 일반 셀은 대체 글꼴의 위아래 여분이 행마다 누적되지 않게 24px 줄 상자에 맞춘다.
                if (entry.Layout.LineCount != 1 || entry.Images.Length != 0 || entry.Inline != null)
                    height = Math.Max(height, entry.Layout.Height);
                rows.Add(new(block, entry, pos, left + CellPadding, y, w, null)
                {
                    Table = table,
                    StripeRow = r > 0 && r % 2 == 0,
                    TableClip = clip,
                    CellImageLimit = Math.Max(w, space - minTotal + minimum[c])
                });
                pos += block.Length + 1;
                left += w + CellPadding * 2;
            }
            height += VerticalPadding * 2;
            for (int i = rows.Count - table.Columns; i < rows.Count; i++)
                rows[i] = rows[i] with { CellHeight = height, Y = y + (height - rows[i].Height) / 2 };
            y += height;
        }
        if (pan != null && (reveal || arrangedSize != viewport.Size) && Editor.Row >= table.Start && Editor.Row < table.End)
        {
            // 셀 전체가 들어가지 않으면 최종 줄바꿈과 정렬이 반영된 캐럿 위치를 따라간다.
            var active = rows[Editor.Row];
            var box = active.CellBox;
            float margin = 0.5f;
            if (box.Width + 1 > width)
            {
                box = active.Caret(Editor.Caret, upstream);
                margin = dragging ? 0 : CellPadding + 0.5f;
            }
            float before = pan.Offset;
            pan.Reveal(box.Left - x - margin, box.Right - x + margin);
            if (pan.Offset != before)
                for (int i = table.Start; i < table.End; i++)
                    rows[i] = rows[i] with { X = rows[i].X + (before - pan.Offset) };
        }
        y += 0.5f;
        FinishPan(pan, ref y);
    }

    private void SelectByPointer(int anchor, int caret, Point point)
    {
        // 마지막 셀 안의 여백과 표를 완전히 지나친 위치가 같은 글자 위치로 잡힐 수 있다.
        var row = rows[Editor.Doc.Locate(caret).Index];
        bool passed = row.Table is { } table && (anchor < caret
            ? point.Y >= rows[table.End - 1].CellBox.Bottom
            : point.Y < rows[table.Start].CellBox.Top);
        Editor.Select(anchor, caret, passed);
    }

    private bool TableSelected(Row row)
    {
        if (row.Table is not { } table || !Editor.HasSelection) return false;
        var last = rows[table.End - 1];
        return Editor.Start <= rows[table.Start].Start && Editor.End >= last.Start + last.Block.Length;
    }

    private void DrawCell(Row row, bool selected)
    {
        var box = row.CellBox;
        Fill(box, selected ? SelectionColor : row.StripeRow ? MutedFill : Paper);
        dc.StrokeRect(box, RuleColor, new(1));
    }

    // 같은 열의 이전·다음 행으로 이동하고, 표 밖에서 들어올 때는 기존 가로 위치를 따른다.
    private int AdjacentRow(int index, int step, float x)
    {
        if (rows[index].Block.Cell != null)
        {
            var table = TableRange.At(Editor.Doc, index);
            int target = index + table.Columns * step;
            if (target >= table.Start && target < table.End) return target;
            index = step < 0 ? table.Start : table.End - 1;
        }
        index += step;
        if (index < 0 || index >= rows.Count || rows[index].Block.Cell == null) return index;
        var other = TableRange.At(Editor.Doc, index);
        int first = step < 0 ? other.End - other.Columns : other.Start;
        int last = first + other.Columns - 1;
        for (int i = first; i < last; i++)
            if (x < rows[i].CellBox.Right) return i;
        return last;
    }
}
