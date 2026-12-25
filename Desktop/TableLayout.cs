namespace Mica;

public sealed partial class EditorSurface
{
    private const float CellPadding = 11;
    private static readonly Color HeaderFill = C("EAF3F0"), GridLine = C("CFDEDA"), Stripe = C("F7FAF9");

    // 각 셀의 원점, 줄바꿈과 클릭 위치는 본문과 같은 Row를 사용한다.
    // 행 높이는 이미지와 자동 줄바꿈까지 배치한 뒤 가장 높은 셀에 맞춘다.
    private void LayoutTable(TableRange table, float x, float width, ref int pos, ref float y)
    {
        float columnWidth = Math.Max(62, width / table.Columns);
        float total = columnWidth * table.Columns;
        if (total > width)
        {
            int column = Editor.Row >= table.Start && Editor.Row < table.End ? Editor.Current.Cell!.Column : 0;
            x -= Math.Clamp((column + 0.5f) * columnWidth - width / 2, 0, total - width);
        }
        for (int r = 0; r < table.Rows; r++)
        {
            float height = 42;
            for (int c = 0; c < table.Columns; c++)
            {
                var cell = Editor.Doc.Blocks[table.Index(r, c)];
                var alignment = Editor.Doc.Blocks[table.Start + c].Cell!.Alignment switch
                {
                    ColumnAlignment.Right => TextAlign.Right,
                    ColumnAlignment.Center => TextAlign.Center,
                    _ => TextAlign.Left
                };
                float w = columnWidth - CellPadding * 2;
                var entry = Layout(cell, w, alignment);
                height = Math.Max(height, MathF.Ceiling(entry.Layout.Height) + 12);
                rows.Add(new(cell, entry, pos, x + c * columnWidth + CellPadding, y + 6, w, null));
                pos += cell.Length + 1;
            }
            for (int i = rows.Count - table.Columns; i < rows.Count; i++)
                rows[i] = rows[i] with { CellHeight = height, StripeRow = r > 0 && r % 2 == 0 };
            y += height;
        }
        y += 20;
    }

    private void DrawCell(Row row)
    {
        var fill = row.Block.Cell!.Header ? HeaderFill : row.StripeRow ? Stripe : Paper;
        Fill(row.CellBox, fill);
        dc.StrokeRect(row.CellBox, GridLine, new(1));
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
        var box = rows[first].CellBox;
        int col = (int)MathF.Floor((x - box.Left) / box.Width);
        return first + Math.Clamp(col, 0, other.Columns - 1);
    }
}
