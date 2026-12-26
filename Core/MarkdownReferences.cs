using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Oonmo;

// 정의는 앞뒤 블록 사이의 원문이다. 같은 이름의 뒤쪽 정의와 사용하지 않는 정의도 남긴다.
internal sealed record DefinitionGap(int Before, string Raw, int ItemDepth = 0, bool Placeholder = false);

// 링크 문구의 글자와 서식이 모두 같을 때만 원래 참조 문법을 다시 쓴다.
// 파일을 열고 나서 연결하는 이미지 디렉터리나 메모리 버퍼는 비교하지 않는다.
internal sealed record ReferenceUse(string Raw, string Text, Mark Outer, bool OuterKey, ImmutableArray<ReferenceUse.Span> Spans)
{
    internal record struct Span(int Length, Mark Marks, bool Key, string? Alt, string? Path, int? Width);

    private static IEnumerable<Span> Describe(Rich label)
    {
        foreach (var (a, z, ink) in label.Runs())
            yield return new(z - a, ink.Marks, ink.IsKeycap, ink.Image?.Alt, ink.Image?.Target, ink.Image?.Width);
    }

    internal static ReferenceUse Capture(string raw, Rich label, Ink parent) =>
        new(raw, label.Text, parent.Marks, parent.IsKeycap, [.. Describe(label)]);

    internal bool Matches(Rich label) => Text == label.Text && Spans.SequenceEqual(Describe(label));
}

public static partial class Markdown
{
    private sealed class ReferenceTable
    {
        public readonly Dictionary<string, LinkTarget> Targets = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<int, int> LastLine = [];
    }

    private static readonly Regex LabelSpace = new(@"[ \t\r\n\f]+");
    private static string LabelKey(string name) =>
        LabelSpace.Replace(name, " ").Trim(' ').Replace("ẞ", "ss").Replace("ß", "ss");

    // 대괄호는 이스케이프된 경우만 이름에 들어갈 수 있다. 비교 전에 역슬래시를 풀지 않는다.
    private static int LabelEnd(string text, int open)
    {
        for (int i = open + 1; i < text.Length && i - open <= 1000; i++)
        {
            if (text[i] == ']') return i;
            if (text[i] == '[') break;
            if (EscapedPunctuation(text, i)) i++;
        }
        return -1;
    }

    private static Destination? ReadReference(string text, int start, int close, ReferenceTable? table)
    {
        if (table == null) return null;
        int open = text[start] == '!' ? start + 1 : start;
        int end = close + 1;
        string name;
        int last = end < text.Length && text[end] == '[' ? LabelEnd(text, end) : -1;
        if (last >= 0)
        {
            name = text[(end + 1)..last];
            end = last + 1;
            if (name.Length == 0)
            {
                if (LabelEnd(text, open) != close) return null;
                name = text[(open + 1)..close];
            }
        }
        else
        {
            if (LabelEnd(text, open) != close) return null;
            name = text[(open + 1)..close];
        }
        return table.Targets.TryGetValue(LabelKey(name), out var target)
            ? new(close, 0, 0, target.Angled, 0, end, target) : null;
    }

    // 블록을 여는 위치에서만 호출한다. 인용과 목록의 바깥 기호는 이미 제거된 상태다.
    private static bool CollectDefinition(InputLine[] lines, int start, int end, ReferenceTable table)
    {
        string line = lines[start].Text.TrimStart(' ', '\t');
        // GitHub 각주를 링크 정의로 오인하면 본문에서 각주 내용이 사라진다.
        if (!line.StartsWith('[') || line.StartsWith("[^", StringComparison.Ordinal)) return false;
        int row = start;
        int close;
        while ((close = LabelEnd(line, 0)) < 0)
        {
            if (line.Length > 1000 || row + 1 >= end || lines[row + 1].Blank ||
                line.AsSpan(1).Contains('[') && !line.Contains('\\')) return false;
            line += "\n" + lines[++row].Text;
        }
        if (close + 1 >= line.Length || line[close + 1] != ':') return false;
        string name = LabelKey(line[1..close]);
        if (name.Length == 0) return false;
        line = line[(close + 2)..].TrimStart(' ', '\t');
        if (line.Length == 0 && row + 1 < end) line = lines[++row].Text.TrimStart(' ', '\t');
        if (line.Length == 0) return false;

        bool angled = line[0] == '<';
        int at = 0;
        if (angled)
        {
            at++;
            while (at < line.Length && line[at] != '>')
            {
                if (line[at] == '<') return false;
                at += EscapedPunctuation(line, at) ? 2 : 1;
            }
            if (at == line.Length) return false;
        }
        else if ((at = BareEnd(line, 0)) <= 0) return false;
        string path = line[(angled ? 1 : 0)..at];
        if (angled) at++;
        if (at < line.Length && line[at] is not (' ' or '\t')) return false;

        string rest = line[at..].TrimStart(' ', '\t');
        bool sameLine = rest.Length > 0;
        int titleRow = row;
        if (!sameLine && row + 1 < end) rest = lines[++titleRow].Text.TrimStart(' ', '\t');
        string? title = null;
        if (rest is ['"' or '\'' or '(', ..])
        {
            char terminator = rest[0] == '(' ? ')' : rest[0];
            var value = new StringBuilder(" ");
            int p = 1;
            while (true)
            {
                while (p < rest.Length && rest[p] != terminator && !(terminator == ')' && rest[p] == '('))
                    p += EscapedPunctuation(rest, p) ? 2 : 1;
                value.Append(rest);
                if (p < rest.Length)
                {
                    if (rest[p] == terminator && rest.AsSpan(p + 1).Trim(" \t").IsEmpty)
                    {
                        value.Length -= rest.Length - p - 1;
                        title = value.ToString();
                        row = titleRow;
                    }
                    break;
                }
                if (titleRow + 1 >= end || lines[titleRow + 1].Blank) break;
                value.Append(lines[titleRow].Eol);
                rest = lines[++titleRow].Text;
                p = 0;
            }
        }
        if (sameLine && title == null) return false;
        table.Targets.TryAdd(name, ReadLinkTarget(path, title, angled));
        table.LastLine.Add(start, row);
        return true;
    }
}
