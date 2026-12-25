using System.Collections.Immutable;

namespace Mica;

public enum Kind { Body, H1, H2, H3, H4, H5, H6, Bullet, Number, Task, Quote, Code, Rule }
[Flags] public enum Mark { Plain = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8 }

public readonly record struct Ink(Mark Marks, string? Link = null)
{
    public bool Has(Mark flag) => (Marks & flag) != 0;
    public Ink Set(Mark flag, bool on) => this with { Marks = on ? Marks | flag : Marks & ~flag };
}

// 위치는 .NET 문자열과 입력기가 쓰는 UTF-16 단위로 센다. 마크다운 서식 기호는 위치 계산에서 제외한다.
public sealed record Rich(string Text, ImmutableArray<Ink> Styles)
{
    public static Rich Plain(string text, Ink ink = default) =>
        new(text, [.. Enumerable.Repeat(ink, text.Length)]);
    public int Length => Text.Length;
    public Rich Slice(int start, int length) => new(Text.Substring(start, length), Styles.Slice(start, length));
    public Rich Tail(int start) => Slice(start, Length - start);
    public static Rich operator +(Rich a, Rich b) => new(a.Text + b.Text, a.Styles.AddRange(b.Styles));
    public IEnumerable<(int Start, int End, Ink Style)> Runs()
    {
        for (int i = 0, end; i < Length; i = end)
        {
            for (end = i + 1; end < Length && Styles[i] == Styles[end]; end++) { }
            yield return (i, end, Styles[i]);
        }
    }
}

// 한 문단 안에서 원문의 줄 경계는 화면에 공백이나 줄바꿈 한 글자로 표시한다.
// 같은 문단의 다른 줄을 편집해도 수정하지 않은 줄은 원문 그대로 보존한다.
internal readonly record struct SourceLine(int Start, int Length, string Raw, string Eol);

// Eol에는 다음 블록까지의 줄바꿈과 빈 줄이 모두 들어 있다.
public sealed record Block(Kind Kind, Rich Content, string Eol, string? Source = null,
    bool Done = false, int Number = 1, string Language = "")
{
    internal ImmutableArray<SourceLine> Lines { get; init; } = [];
    internal string? UnclosedFence { get; init; }
    internal char NumberDelimiter { get; init; } = '.';
    // 원문에 모두 1을 쓴 목록도 있으므로 열었을 때의 표시 번호를 기준으로 변경 여부를 판단한다.
    internal int OriginalNumber { get; init; } = Number;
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
    public Block As(Kind kind) => new(kind, kind == Kind.Code ? Rich.Plain(Text) : Content, Eol);
}

public sealed record Document(ImmutableList<Block> Blocks, string NewLine, string Preamble = "")
{
    public string Text { get; } = string.Join('\n', Blocks.Select(b => b.Text));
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

    public Document Change(int start, int count, params IEnumerable<Block> replacement)
    {
        var blocks = Blocks.ToBuilder();
        blocks.RemoveRange(start, count);
        blocks.InsertRange(start, replacement);
        int added = blocks.Count - (Blocks.Count - count);
        int end = start + added;

        // 첫 항목부터 통째로 지웠다면 남은 첫 항목이 기존 목록의 시작 번호를 이어받는다.
        if (added == 0 && count > 0 && start < blocks.Count && blocks[start].Kind == Kind.Number &&
            (start == 0 || !blocks[start - 1].IsNumbered(blocks[start].NumberDelimiter)) &&
            Blocks.GetRange(start, count).All(b => b.IsNumbered(blocks[start].NumberDelimiter)))
        {
            blocks[start] = blocks[start] with { Number = Blocks[start].Number };
            end++;
        }

        // 교체한 범위와 그 뒤에 이어지는 번호 목록만 갱신한다. 변경 범위 밖에서
        // 번호가 일치하면 이후 항목도 그대로이므로 일반 글자 입력은 목록을 순회하지 않는다.
        for (int i = Math.Max(1, start); i < blocks.Count; i++)
        {
            var current = blocks[i];
            var previous = blocks[i - 1];
            if (current.Kind == Kind.Number && previous.IsNumbered(current.NumberDelimiter) &&
                current.Number != previous.Number + 1)
                blocks[i] = current with { Number = previous.Number + 1 };
            else if (i >= end) break;
        }
        return new(blocks.ToImmutable(), NewLine, Preamble);
    }
}
