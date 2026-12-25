using System.Collections.Immutable;

namespace Mica;

public enum Kind { Body, H1, H2, H3, H4, H5, H6, Bullet, Number, Task, Quote, Code, Rule }
[Flags] public enum Mark { Plain = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8 }

public readonly record struct Ink(Mark Marks, string? Link = null)
{
    public bool Has(Mark flag) => (Marks & flag) != 0;
    public Ink Set(Mark flag, bool on) => this with { Marks = on ? Marks | flag : Marks & ~flag };
}

// UTF-16 offsets match .NET strings and the text input client. No delimiter offsets.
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

// Physical lines within a paragraph share one visible separator (space or LF).
// Preserve their spelling even when another line in the same paragraph changes.
internal readonly record struct SourceLine(int Start, int Length, string Raw, string Eol);

// Eol includes the original gap up to the next block, including any blank lines.
public sealed record Block(Kind Kind, Rich Content, string Eol, string? Source = null,
    bool Done = false, int Number = 1, string Language = "")
{
    internal ImmutableArray<SourceLine> Lines { get; init; } = [];
    public string Text => Content.Text;
    public int Length => Content.Length;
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
            // Include the boundary character so a merge invalidates both adjoining lines.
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

    public Document Change(int start, int count, params IEnumerable<Block> replacement) =>
        new(Blocks.RemoveRange(start, count).InsertRange(start, replacement), NewLine, Preamble);
}
