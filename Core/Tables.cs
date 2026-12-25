namespace Mica;

public enum ColumnAlignment { Default, Left, Center, Right }
public enum TableAction { RowAbove, RowBelow, DeleteRow, ColumnLeft, ColumnRight, DeleteColumn, DeleteTable }

// 셀 하나는 편집기의 연속된 블록 하나다. 첫 머리글 셀부터 행 우선 순서로 놓는다.
// 정렬과 구분선은 머리글에만 두며, 행 번호는 현재 문서에서 계산한다.
public sealed record TableCell(int Column, bool Header, ColumnAlignment Alignment = ColumnAlignment.Default)
{
    internal string? Divider { get; init; }
    internal string? Extra { get; init; }
    public bool First => Header && Column == 0;
}

public readonly record struct TableRange(int Start, int End, int Columns)
{
    public int Rows => (End - Start) / Columns;
    public int Index(int row, int column) => Start + row * Columns + column;
    public int RowOf(int index) => (index - Start) / Columns;

    public static TableRange At(Document doc, int index)
    {
        if (doc.Blocks[index].Cell == null) throw new ArgumentException("표 안의 위치가 아닙니다.", nameof(index));
        int start = index, end = index + 1;
        while (start > 0 && doc.Blocks[start].Cell is { First: false }) start--;
        while (end < doc.Blocks.Count && doc.Blocks[end].Cell is { First: false }) end++;
        int columns = 1;
        while (start + columns < end && doc.Blocks[start + columns].Cell is { Column: > 0 }) columns++;
        return new(start, end, columns);
    }
}

public sealed partial class Editor
{
    private static Block EmptyCell(int col, bool header, string eol) =>
        new(Kind.Cell, Rich.Plain(""), eol) { Cell = new(col, header) };

    public bool CanInsertTable => Composition == null && Current.Kind is not (Kind.Cell or Kind.Code or Kind.Rule) &&
        Doc.Blocks[Doc.Locate(Start).Index].Cell == null && Doc.Blocks[Doc.Locate(End).Index].Cell == null;

    public void InsertTable(int rows, int columns)
    {
        if (!CanInsertTable || rows < 1 || columns < 1) return;
        var cells = new List<Block>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < columns; c++)
                cells.Add(EmptyCell(c, r == 0, c == columns - 1 ? Doc.NewLine : ""));
        Paste(new Document([.. cells], Doc.NewLine), focusTable: true);
    }

    public ColumnAlignment CurrentAlignment => Current.Cell is { } cell
        ? Doc.Blocks[TableRange.At(Doc, Row).Start + cell.Column].Cell!.Alignment : ColumnAlignment.Default;

    public void AlignColumn(ColumnAlignment alignment)
    {
        if (Current.Cell is not { } cell || Composition != null || alignment == CurrentAlignment) return;
        var table = TableRange.At(Doc, Row);
        var blocks = Doc.Blocks.ToBuilder();
        var head = blocks[table.Start];
        blocks[table.Start] = head with { Cell = head.Cell! with { Divider = null } };
        int i = table.Start + cell.Column;
        blocks[i] = blocks[i] with { Cell = blocks[i].Cell! with { Alignment = alignment } };
        Apply(Snapshot with { Doc = new(blocks.ToImmutable(), Doc.NewLine, Doc.Preamble) });
    }

    // 행과 열의 삽입, 삭제, 머리글 승격과 캐럿 이동은 하나의 실행 취소 단위다.
    public void ChangeTable(TableAction action)
    {
        if (Current.Cell is not { } cell || Composition != null) return;
        var table = TableRange.At(Doc, Row);
        int row = table.RowOf(Row), col = cell.Column;
        var rows = Enumerable.Range(0, table.Rows)
            .Select(r => Doc.Blocks.GetRange(table.Index(r, 0), table.Columns).ToList()).ToList();
        var alignments = rows[0].Select(b => b.Cell!.Alignment).ToList();
        var divider = rows[0][0].Cell!.Divider;
        var extras = rows.Select(items => items[0].Cell!.Extra).ToList();
        bool columnsChanged = false;
        switch (action)
        {
            case TableAction.RowAbove:
            case TableAction.RowBelow:
                if (action == TableAction.RowBelow) row++;
                extras.Insert(row, null);
                rows.Insert(row, Enumerable.Range(0, table.Columns).Select(c => EmptyCell(c, false, "")).ToList());
                break;
            case TableAction.DeleteRow:
                extras.RemoveAt(row);
                rows.RemoveAt(row);
                row = Math.Min(row, rows.Count - 1);
                break;
            case TableAction.ColumnLeft:
            case TableAction.ColumnRight:
                if (action == TableAction.ColumnRight) col++;
                foreach (var items in rows) items.Insert(col, EmptyCell(col, false, ""));
                alignments.Insert(col, ColumnAlignment.Default);
                columnsChanged = true;
                break;
            case TableAction.DeleteColumn:
                foreach (var items in rows) items.RemoveAt(col);
                alignments.RemoveAt(col);
                col = Math.Min(col, alignments.Count - 1);
                columnsChanged = true;
                break;
            case TableAction.DeleteTable:
                rows.Clear();
                break;
        }
        string tail = Doc.Blocks[table.End - 1].Eol;
        if (rows.Count == 0 || alignments.Count == 0)
        {
            RemoveTable(table);
            return;
        }
        var replacement = new List<Block>();
        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < alignments.Count; c++)
            {
                var item = rows[r][c];
                var metadata = new TableCell(c, r == 0, r == 0 ? alignments[c] : ColumnAlignment.Default)
                {
                    Divider = !columnsChanged && r == 0 && c == 0 ? divider : null,
                    Extra = r > 0 && c == 0 ? extras[r] : null
                };
                string eol = c + 1 < alignments.Count ? "" : r + 1 < rows.Count ? Doc.NewLine : tail;
                bool rewrite = columnsChanged || item.Cell!.Header != metadata.Header;
                replacement.Add(item with { Cell = metadata, Eol = eol, Source = rewrite ? null : item.Source });
            }
        }
        var next = Doc.Change(table.Start, table.End - table.Start, replacement);
        int pos = next.Start(table.Start + row * alignments.Count + col);
        Apply(new(next, pos, pos));
    }

    private void RemoveTable(TableRange table)
    {
        var doc = table.End - table.Start == Doc.Blocks.Count
            ? Doc.Change(0, table.End, new Block(Kind.Body, Rich.Plain(""), ""))
            : Doc.Change(table.Start, table.End - table.Start, []);
        int pos = Math.Min(Doc.Start(table.Start), doc.Text.Length);
        Apply(new(doc, pos, pos));
    }

    private State ReplaceCells(int first, int from, int last, int to, Rich inserted)
    {
        var start = Doc.Blocks[first];
        int at = Doc.Start(first) + from;
        if (first == last)
        {
            var updated = start.Content.Slice(0, from) + inserted + start.Content.Tail(to);
            int pos = at + inserted.Length;
            return new(Doc.Change(first, 1, start.Edit(updated)), pos, pos, Snapshot.Pending);
        }

        // 경계만 지우면 셀이 합쳐지는 일이 없도록 한다. 양옆의 빈 본문은 제거할 수 있다.
        if (first + 1 == last && from == start.Length && to == 0 && inserted.Length == 0)
        {
            if (start is { Kind: Kind.Body, Length: 0 }) return new(Doc.Change(first, 1, []), at, at);
            if (Doc.Blocks[last] is { Kind: Kind.Body, Length: 0 } blank)
                return new(Doc.Change(first, 2, start with { Eol = blank.Eol }), at, at);
            return Snapshot;
        }
        // 부분 선택된 표는 셀의 내용만 지운다. 선택에 통째로 포함된 표와 문단은 제거한다.
        var kept = new List<Block>();
        for (int i = first; i <= last; i++)
        {
            var block = Doc.Blocks[i];
            if (block.Cell is { First: true } && (i > first || from == 0))
            {
                var table = TableRange.At(Doc, i);
                if (table.End <= last || table.End == last + 1 && to == Doc.Blocks[last].Length)
                {
                    if (i == first && inserted.Length > 0)
                        kept.Add(new Block(Kind.Body, inserted, ParagraphGap));
                    i = table.End - 1;
                    continue;
                }
            }
            int a = i == first ? from : 0;
            int b = i == last ? to : block.Length;
            if (block.Cell == null && a == 0 && b == block.Length && (i != first || inserted.Length == 0))
                continue;
            if (a == b && (i != first || inserted.Length == 0)) kept.Add(block);
            else
            {
                var content = block.Content.Slice(0, a);
                if (i == first) content += inserted;
                kept.Add(block.Edit(content + block.Content.Tail(b)));
            }
        }
        if (kept.Count == 0 && first == 0 && last + 1 == Doc.Blocks.Count)
            kept.Add(new Block(Kind.Body, Rich.Plain(""), ""));
        if (kept.Count > 0) kept[^1] = kept[^1] with { Eol = Doc.Blocks[last].Eol };
        var next = Doc.Change(first, last - first + 1, kept);
        int caret = Math.Min(at + inserted.Length, next.Text.Length);
        return new(next, caret, caret);
    }

    public void TabCell(bool backward)
    {
        if (Current.Cell == null || Composition != null) return;
        int index = Row;
        var table = TableRange.At(Doc, index);
        if (!backward && index + 1 == table.End)
        {
            using var batch = new ChangeBatch(this);
            ChangeTable(TableAction.RowBelow);
            Move(Doc.Start(table.End));
        }
        else if (backward && index == table.Start)
        {
            if (index > 0) Move(Doc.Start(index) - 1);
            else Move(0);
        }
        else Move(Doc.Start(index + (backward ? -1 : 1)));
    }

    private void EnterCell(bool after)
    {
        var table = TableRange.At(Doc, Row);
        if (!after && Row + table.Columns < table.End)
        {
            Move(Doc.Start(Row + table.Columns));
            return;
        }
        if (table.End < Doc.Blocks.Count && Doc.Blocks[table.End].Kind == Kind.Body)
        {
            Move(Doc.Start(table.End));
            return;
        }
        var last = Doc.Blocks[table.End - 1];
        var doc = Doc.Change(table.End - 1, 1, last with { Eol = ParagraphGap }, new Block(Kind.Body, Rich.Plain(""), last.Eol));
        int at = doc.Start(table.End);
        Apply(new(doc, at, at));
    }
}
