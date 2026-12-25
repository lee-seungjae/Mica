using System.Collections.Immutable;
using System.Text;

namespace Mica;

public readonly record struct TextMatch(int BlockIndex, int Offset, int Start, int End);

// 검색 위치는 특정 문서의 보이는 글자를 기준으로 한다. 같은 문서에서 선택만 바뀔 때는 재사용한다.
public sealed class SearchResults
{
    public Document Source { get; }
    public ImmutableArray<TextMatch> Matches { get; }

    public SearchResults(Document source, string query, bool matchCase = false, bool wholeWord = false)
    {
        Source = source;
        Matches = [];
        if (query.Length == 0 || query.AsSpan().ContainsAny('\r', '\n', '\uFFFC')) return;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var matches = ImmutableArray.CreateBuilder<TextMatch>();
        int start = 0, index = 0;
        foreach (var block in source.Blocks)
        {
            if (!block.IsMermaid && block.Kind != Kind.Rule)
            {
                var text = block.Text;
                int at = text.IndexOf(query, comparison);
                if (at >= 0)
                {
                    var boundaries = new WordBoundaries(text);
                    while (at >= 0)
                    {
                        int end = at + query.Length;
                        bool valid = boundaries.IsBoundary(at, wholeWord) && boundaries.IsBoundary(end, wholeWord);
                        if (valid) matches.Add(new(index, at, start + at, start + end));
                        at = text.IndexOf(query, valid ? end : at + 1, comparison);
                    }
                }
            }
            start += block.Length + 1;
            index++;
        }
        Matches = matches.ToImmutable();
    }

    public int FirstAtOrAfter(int position)
    {
        int low = 0, high = Matches.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (Matches[mid].Start < position) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    internal (Document Document, int Changed, int Caret) Replace(string replacement, int? index)
    {
        if (index is int selected && (uint)selected >= (uint)Matches.Length) return (Source, 0, 0);
        var blocks = Source.Blocks.ToBuilder();
        int count = 0, caret = 0;
        int i = index ?? 0, limit = index.HasValue ? i + 1 : Matches.Length;
        // 같은 블록의 결과를 한 번에 처리한다. 새로 삽입된 글자는 이번 검색에 포함되지 않는다.
        while (i < limit)
        {
            int row = Matches[i].BlockIndex;
            var block = blocks[row];
            var text = new StringBuilder(block.Length);
            var styles = ImmutableArray.CreateBuilder<Ink>(block.Length);
            var lines = ImmutableArray.CreateBuilder<SourceLine>();
            int cursor = 0, lineIndex = 0;
            void CopyUntil(int end)
            {
                // 한 문단의 여러 곳을 바꿔도 그 사이에서 양쪽 줄 경계가 온전한 원문은 보존한다.
                while (lineIndex < block.Lines.Length && block.Lines[lineIndex].Start < end)
                {
                    var line = block.Lines[lineIndex++];
                    if (cursor > 0 && line.Start <= cursor) continue;
                    if (line.Start + line.Length + (line.Eol.Length == 0 ? 0 : 1) > end) continue;
                    lines.Add(line with { Start = line.Start + text.Length - cursor });
                }
                text.Append(block.Text, cursor, end - cursor);
                styles.AddRange(block.Content.Styles.AsSpan(cursor, end - cursor));
            }
            while (i < limit && Matches[i].BlockIndex == row)
            {
                var hit = Matches[i++];
                int length = hit.End - hit.Start;
                if (block.Text.AsSpan(hit.Offset, length).SequenceEqual(replacement)) continue;
                if (count++ == 0) caret = hit.Start + replacement.Length;
                CopyUntil(hit.Offset);
                text.Append(replacement);
                cursor = hit.Offset + length;
                // 일치 구간 전체에 공통인 서식과 링크만 바뀐 글자에 이어 준다.
                var ink = block.Content.Styles[hit.Offset];
                for (int k = hit.Offset + 1; k < cursor; k++)
                {
                    var other = block.Content.Styles[k];
                    ink = new(ink.Marks & other.Marks, ink.Link == other.Link ? ink.Link : null);
                }
                for (int k = 0; k < replacement.Length; k++) styles.Add(ink);
            }
            if (cursor == 0) continue;
            CopyUntil(block.Length);
            blocks[row] = block with
            {
                Content = new(text.ToString(), styles.ToImmutable()), Source = null, Lines = lines.ToImmutable()
            };
        }
        if (count == 0) return (Source, 0, 0);
        var result = Source.IsSource ? Document.SourceLines(blocks.ToImmutable(), Source.NewLine, Source.SourceImages)
            : new Document(blocks.ToImmutable(), Source.NewLine, Source.Preamble);
        return (result, count, caret);
    }
}
