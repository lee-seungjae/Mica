using System.Collections.Immutable;

namespace Mica;

public enum Kind { Body, H1, H2, H3, H4, H5, H6, Bullet, Number, Task, Quote, Code, Rule, Cell }
[Flags] public enum Mark { Plain = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8 }

public readonly record struct Ink(Mark Marks, string? Link = null, DocumentImage? Image = null)
{
    public bool Has(Mark flag) => (Marks & flag) != 0;
    public Ink Set(Mark flag, bool on) => this with { Marks = on ? Marks | flag : Marks & ~flag };
}

// 위치는 .NET 문자열과 입력기가 쓰는 UTF-16 단위로 센다. 마크다운 서식 기호는 위치 계산에서 제외한다.
public sealed record Rich(string Text, ImmutableArray<Ink> Styles)
{
    public static Rich Plain(string text, Ink ink = default) =>
        new(text, [.. Enumerable.Repeat(ink with { Image = null }, text.Length)]);
    public int Length => Text.Length;
    public DocumentImage? OnlyImage => Length == 1 ? Styles[0].Image : null;
    public bool HasImages => Text.Contains('\uFFFC') && Styles.Any(s => s.Image != null);
    public IEnumerable<(int Offset, DocumentImage Image)> Images()
    {
        for (int i = Text.IndexOf('\uFFFC'); i >= 0; i = Text.IndexOf('\uFFFC', i + 1))
            if (Styles[i].Image is { } image) yield return (i, image);
    }
    public string PlainText => HasImages
        ? string.Concat(Runs().Select(r => r.Style.Image?.Alt ?? Text[r.Start..r.End])) : Text;
    public Rich Slice(int start, int length) => new(Text.Substring(start, length), Styles.Slice(start, length));
    public Rich Tail(int start) => Slice(start, Length - start);
    public static Rich operator +(Rich a, Rich b) => new(a.Text + b.Text, a.Styles.AddRange(b.Styles));
    public IEnumerable<(int Start, int End, Ink Style)> Runs()
    {
        for (int i = 0, end; i < Length; i = end)
        {
            for (end = i + 1; end < Length && Styles[i].Image == null && Styles[i] == Styles[end]; end++) { }
            yield return (i, end, Styles[i]);
        }
    }
}

// 한 문단 안에서 원문의 줄 경계는 화면에 공백이나 줄바꿈 한 글자로 표시한다.
// 같은 문단의 다른 줄을 편집해도 수정하지 않은 줄은 원문 그대로 보존한다.
internal readonly record struct SourceLine(int Start, int Length, string Raw, string Eol);

// 저장 전에는 원본 파일 바이트를 공유한다. 저장 후에는 문서를 옮기거나 실행 취소해도
// 상대 경로의 기준과 같은 폴더 안의 원본 문서를 구분할 수 있도록 폴더와 문서 이름을 기억한다.
public sealed record DocumentImage(string Alt, string Target)
{
    public int? Width { get; init; }
    public const int MinimumWidth = 16;
    public ImmutableArray<byte> Data { get; init; } = [];
    public string? Directory { get; init; }
    public string? DocumentName { get; init; }
    internal string Title { get; init; } = "";

    // 개체 대체 문자는 이미지 앞뒤의 두 캐럿 위치를 구분할 때만 쓴다.
    public Rich AsRich(Ink parent = default) => new("\uFFFC", [parent with { Image = this }]);
}

// Eol에는 다음 블록까지의 줄바꿈과 빈 줄이 모두 들어 있다.
public sealed record Block(Kind Kind, Rich Content, string Eol, string? Source = null,
    bool Done = false, int Number = 1, string Language = "", int Depth = 0)
{
    internal ImmutableArray<SourceLine> Lines { get; init; } = [];
    public TableCell? Cell { get; init; }
    public bool IsImageParagraph => Kind == Kind.Body && Content.OnlyImage != null;
    internal string? UnclosedFence { get; init; }
    internal char NumberDelimiter { get; init; } = '.';
    // 원문에 모두 1을 쓴 목록도 있으므로 열었을 때의 표시 번호를 기준으로 변경 여부를 판단한다.
    internal int OriginalNumber { get; init; } = Number;
    internal int OriginalParentColumn { get; init; }
    internal bool OriginalTightStart { get; init; }
    internal bool IsNumbered(char delimiter) => Kind == Kind.Number && NumberDelimiter == delimiter;
    public string NumberMarker => $"{Number}{NumberDelimiter}";
    public string Text => Content.Text;
    public int Length => Content.Length;
    public bool IsMermaid => Kind == Kind.Code && Language.Equals("mermaid", StringComparison.OrdinalIgnoreCase);
    public bool IsList => Kind is Kind.Number or Kind.Bullet or Kind.Task;
    public Block Edit(Rich value)
    {
        var next = this with { Content = value, Source = null };
        if (Lines.IsEmpty) return next;
        int delta = value.Length - Length;
        bool Same(int a, int b) => Text[a] == value.Text[b] && Content.Styles[a] == value.Styles[b];
        int prefix = 0, end = Length;
        while (prefix < Math.Min(Length, value.Length) && Same(prefix, prefix)) prefix++;
        while (end > prefix && end + delta > prefix && Same(end - 1, end - 1 + delta)) end--;
        var kept = ImmutableArray.CreateBuilder<SourceLine>();
        foreach (var line in Lines)
        {
            // 두 줄을 합칠 때 양쪽 줄의 원문을 모두 무효화하도록 경계 문자까지 포함한다.
            if (line.Eol.Length > 0 && line.Start + line.Length < prefix) kept.Add(line);
            else if (line.Start > end) kept.Add(line with { Start = line.Start + delta });
        }
        return next with { Lines = kept.ToImmutable() };
    }
    public Block WithImage(int at, DocumentImage image)
    {
        var ink = Content.Styles[at];
        if (ink.Image == null) throw new ArgumentException("이미지 위치가 아닙니다.", nameof(at));
        var content = Content with { Styles = Content.Styles.SetItem(at, ink with { Image = image }) };
        // 파일을 읽은 디렉터리나 임시 바이트만 바뀌면 원본 마크다운은 여전히 유효하다.
        return ink.Image.Target == image.Target && ink.Image.Alt == image.Alt && ink.Image.Title == image.Title &&
               ink.Image.Width == image.Width
            ? this with { Content = content } : Edit(content);
    }
    public Block As(Kind kind) => new(kind, kind == Kind.Code ? Rich.Plain(Text) : Content, Eol,
        Depth: kind is Kind.Bullet or Kind.Number or Kind.Task ? Depth : 0);
}

// 문서 순서로 읽을 때 각 깊이에서 마지막으로 만난 항목만 기억한다.
// 부모가 바뀌면 이전 부모의 자식 번호와 들여쓰기 기준도 함께 버린다.
internal sealed class ListPath
{
    private readonly List<(Block Item, int Column)> path = [];
    public int Count => path.Count;
    public int ParentColumn(int depth) => depth == 0 ? 0 : path[depth - 1].Column;
    public int DepthAt(int column)
    {
        int depth = Count;
        // GitHub에서는 빈 항목 뒤에 빈 줄까지 있으면 그 항목이 끝난다.
        if (depth > 0 && path[^1].Item is { Length: 0, Eol: not ("\n" or "\r\n" or "\r") })
            depth--;
        while (depth > 0 && column < ParentColumn(depth)) depth--;
        return depth;
    }
    public bool ContinuesNumber(int depth, char delimiter) =>
        depth < Count && path[depth].Item.IsNumbered(delimiter);
    public int Number(int depth, char delimiter, int start) =>
        ContinuesNumber(depth, delimiter) ? path[depth].Item.Number + 1 : start;

    public void Visit(Block block, int column = 0)
    {
        if (!block.IsList) { path.Clear(); return; }
        if (block.Depth < Count) path.RemoveRange(block.Depth, Count - block.Depth);
        path.Add((block, column));
    }
}

public sealed record Document(ImmutableList<Block> Blocks, string NewLine, string Preamble = "")
{
    // 복사한 조각의 양 끝이 문장 중간이었는지 기억한다. 한쪽에 이미지만 남아도
    // 원래부터 독립된 문단이었을 때에만 붙여넣을 문장을 나눈다.
    internal bool StartsInline { get; init; }
    internal bool EndsInline { get; init; }
    public string Text { get; } = string.Join('\n', Blocks.Select(b => b.Text));
    public string PlainText => string.Concat(Blocks.Select((block, i) =>
        (i == 0 ? "" : block.Cell is { Column: > 0 } ? "\t" : "\n") + block.Content.PlainText));
    public int Start(int index) => Blocks.Take(index).Sum(b => b.Length + 1);
    public (int Index, int Offset) Locate(int position)
    {
        position = Math.Clamp(position, 0, Text.Length);
        for (int i = 0; i < Blocks.Count; i++)
        {
            if (position <= Blocks[i].Length) return (i, position);
            position -= Blocks[i].Length + 1;
        }
        throw new InvalidOperationException();
    }

    // 자손은 부모 다음부터 같은 깊이 또는 더 얕은 항목 직전까지 연속해서 놓인다.
    public int SubtreeEnd(int index)
    {
        var parent = Blocks[index];
        int end = index + 1;
        while (end < Blocks.Count && Blocks[end].IsList && Blocks[end].Depth > parent.Depth) end++;
        return end;
    }

    private static void NormalizeLists(ImmutableList<Block>.Builder blocks, int start, int end)
    {
        while (start > 0 && blocks[start - 1].IsList) start--;
        var path = new ListPath();
        int shift = 0, orphanBase = 0;
        for (int i = start; i < blocks.Count && (i < end || blocks[i].IsList); i++)
        {
            var block = blocks[i];
            // 부모가 사라지면 남은 하위 목록의 상대 깊이를 보존한 채 함께 올린다.
            shift = Math.Clamp(block.Depth - orphanBase, 0, shift);
            if (block.Depth - shift > path.Count)
            {
                orphanBase = path.Count;
                shift = block.Depth - orphanBase;
            }
            int depth = block.Depth - shift;
            int number = block.Kind == Kind.Number ? path.Number(depth, block.NumberDelimiter, block.Number) : block.Number;
            if (depth != block.Depth || number != block.Number)
                blocks[i] = block = block with { Depth = depth, Number = number };
            path.Visit(block);
        }
    }

    public Document Change(int start, int count, params IEnumerable<Block> replacement)
    {
        var blocks = Blocks.ToBuilder();
        blocks.RemoveRange(start, count);
        blocks.InsertRange(start, replacement);
        int added = blocks.Count - (Blocks.Count - count);
        int end = start + added;

        // 본문만 편집할 때는 목록 전체를 다시 순회하지 않는다.
        if (count == 1 && added == 1)
        {
            var old = Blocks[start];
            var next = blocks[start];
            if (old.Kind == next.Kind && old.Depth == next.Depth &&
                old.Number == next.Number && old.NumberDelimiter == next.NumberDelimiter)
                return new(blocks.ToImmutable(), NewLine, Preamble);
        }

        // 첫 항목을 자손과 함께 지웠다면 남은 첫 형제가 시작 번호를 이어받는다.
        if (added == 0 && count > 0 && start < blocks.Count && blocks[start].Kind == Kind.Number &&
            Blocks[start].Depth == blocks[start].Depth && Blocks[start].IsNumbered(blocks[start].NumberDelimiter))
        {
            var item = blocks[start];
            if (Blocks.GetRange(start, count).All(b => b.IsList && (b.Depth > item.Depth ||
                b.Depth == item.Depth && b.IsNumbered(item.NumberDelimiter))))
                blocks[start] = item with { Number = Blocks[start].Number };
        }
        NormalizeLists(blocks, start, end);
        return new(blocks.ToImmutable(), NewLine, Preamble);
    }
}
