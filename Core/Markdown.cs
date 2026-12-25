using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;

namespace Mica;

public static class Markdown
{
    private static readonly Regex Prefix = new(
        @"^ {0,3}(?:(?<title>#{1,6})(?:[ \t]+|$)|(?<quote>>)[ \t]?|(?<bullet>[-*+])[ \t]+(?:\[(?<task>[ xX])\](?:[ \t]+|$))?|(?<number>\d{1,9})[.)][ \t]+)");
    private static readonly Regex Fence = new(@"^ {0,3}(`{3,}|~{3,})(.*)$");
    private static readonly Regex Rule = new(@"^ {0,3}(-{3,}|\*{3,}|_{3,})[ \t]*$");
    private static readonly Regex Link = new(@"\G\[([^\]\n]+)\]\(([^)\n]+)\)");
    private const string Escapable = @"\`*_~[]#>-+.!()|<&";

    private static readonly Regex BreakTag = new(@"\G<br[ \t]*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Lines = new(@"([^\r\n]*)(\r\n|\n|\r|$)");

    public static Document Read(string source)
    {
        string newline = Regex.Match(source, @"\r\n|\n|\r").Value;
        if (newline == "") newline = "\n";
        var lines = Lines.Matches(source);
        int count = lines.Count - 1; // The final zero-length match is not an editable paragraph.
        string Raw(int index) => lines[index].Groups[1].Value;
        string Eol(int index) => lines[index].Groups[2].Value;
        bool Blank(int index) => Raw(index).AsSpan().Trim(" \t").IsEmpty;
        int i = 0;
        while (i < count && Blank(i)) i++;
        string preamble = source[..lines[i].Index];
        var blocks = ImmutableList.CreateBuilder<Block>();
        while (i < count)
        {
            int start = lines[i].Index;
            string raw = Raw(i);
            Block block;
            var fence = Fence.Match(raw);
            if (fence.Success)
            {
                string marker = fence.Groups[1].Value;
                int end = i + 1;
                for (; end < count; end++)
                {
                    var close = Raw(end).Trim();
                    if (close.Length >= marker.Length && close.All(c => c == marker[0])) break;
                }
                int stop = Math.Min(count, end);
                string body = string.Join('\n', Enumerable.Range(i + 1, stop - i - 1).Select(Raw));
                block = new(Kind.Code, Rich.Plain(body), "", Language: fence.Groups[2].Value.Trim());
                i = Math.Min(end, count - 1);
            }
            else if (Rule.IsMatch(raw))
                block = new(Kind.Rule, Rich.Plain(""), "");
            else
            {
                var m = Prefix.Match(raw);
                var g = m.Groups;
                Kind kind = g["title"].Success ? Kind.H1 + g["title"].Length - 1 :
                    g["quote"].Success ? Kind.Quote : g["task"].Success ? Kind.Task :
                    g["bullet"].Success ? Kind.Bullet : g["number"].Success ? Kind.Number : Kind.Body;
                string text = raw[m.Length..];
                if (kind is >= Kind.H1 and <= Kind.H6) text = Regex.Replace(text, @"[ \t]+#+[ \t]*$", "");
                var map = ImmutableArray.CreateBuilder<SourceLine>();
                var visible = new StringBuilder();
                var ink = ImmutableArray.CreateBuilder<Ink>();
                while (true)
                {
                    bool more = i + 1 < count && !Blank(i + 1) && Continues(kind, Raw(i), Raw(i + 1));
                    string part = text;
                    bool hard = false;
                    if (more)
                    {
                        hard = part.EndsWith("  ", StringComparison.Ordinal);
                        part = part.TrimEnd(' ', '\t');
                        if (!hard && part.EndsWith('\\') && (part.Length - part.TrimEnd('\\').Length) % 2 == 1)
                        {
                            part = part[..^1];
                            hard = true;
                        }
                    }
                    var content = kind == Kind.Body && part.Trim() == "&nbsp;" && !more && map.Count == 0
                        ? Rich.Plain("") : Parse(part);
                    // A physical newline immediately after an HTML break adds no extra line.
                    if (more && content.Text.EndsWith('\n'))
                    {
                        content = content.Slice(0, content.Length - 1);
                        hard = true;
                    }
                    if (kind == Kind.Body && (more || map.Count > 0))
                        map.Add(new(visible.Length, content.Length, Raw(i), more ? Eol(i) : ""));
                    visible.Append(content.Text);
                    ink.AddRange(content.Styles);
                    if (!more) break;
                    visible.Append(hard ? '\n' : ' ');
                    ink.Add(default);
                    text = Raw(++i);
                    if (kind == Kind.Quote) text = text[Prefix.Match(text).Length..];
                    else text = text.TrimStart(' ', '\t');
                }
                block = new(kind, new Rich(visible.ToString(), ink.ToImmutable()), "",
                    Done: g["task"].Value is "x" or "X", Number: g["number"].Success ? int.Parse(g["number"].Value) : 1)
                    { Lines = map.ToImmutable() };
            }
            int contentEnd = lines[i].Index + Raw(i).Length;
            i++;
            while (i < count && Blank(i)) i++;
            blocks.Add(block with { Source = source[start..contentEnd], Eol = source[contentEnd..lines[i].Index] });
        }
        if (blocks.Count == 0) blocks.Add(new(Kind.Body, Rich.Plain(""), "", ""));
        return new(blocks.ToImmutable(), newline, preamble);
    }

    private static bool Continues(Kind kind, string current, string next)
    {
        if (kind == Kind.Quote) return Prefix.Match(next).Groups["quote"].Success;
        if (kind is Kind.Bullet or Kind.Task or Kind.Number)
            return next.StartsWith("  ", StringComparison.Ordinal) && !Prefix.IsMatch(next.TrimStart());
        if (kind != Kind.Body || Prefix.IsMatch(next) || Fence.IsMatch(next) || Rule.IsMatch(next)) return false;
        // Keep unsupported table rows and indented code separate when editing nearby text.
        return !current.TrimStart().StartsWith('|') && !next.TrimStart().StartsWith('|') &&
            !current.StartsWith("    ", StringComparison.Ordinal) && !next.StartsWith("    ", StringComparison.Ordinal);
    }

    // An unmatched delimiter stays literal. Code spans are opaque.
    public static Rich Parse(string text, Ink parent = default, int depth = 0)
    {
        if (depth > 12 || parent.Has(Mark.Code)) return Rich.Plain(text, parent);
        var value = new StringBuilder();
        var styles = ImmutableArray.CreateBuilder<Ink>();
        void Add(Rich r) { value.Append(r.Text); styles.AddRange(r.Styles); }
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && Escapable.Contains(text[i + 1]))
                c = text[++i];
            else if (c == '<' && BreakTag.Match(text, i) is { Success: true } tag)
            {
                c = '\n';
                i += tag.Length - 1;
            }
            else if (c == '&' && text.AsSpan(i).StartsWith("&nbsp;"))
            {
                c = '\u00a0';
                i += 5;
            }
            else if (c == '[' && (i == 0 || text[i - 1] != '!') && Link.Match(text, i) is { Success: true } link)
            {
                Add(Parse(link.Groups[1].Value, parent with { Link = link.Groups[2].Value }, depth + 1));
                i += link.Length;
                continue;
            }
            else if (c is '*' or '_' or '~' or '`')
            {
                int n = 1;
                while (i + n < text.Length && text[i + n] == c) n++;
                int width = c == '`' ? n : Math.Min(n, c == '~' ? 2 : 3);
                if (c == '~' && width < 2) width = 0;
                bool found = false;
                for (; width > 0; width--)
                {
                    if ((c == '~' || c == '`') && width != n) break;
                    int start = i + width;
                    if (start >= text.Length || (c != '`' && char.IsWhiteSpace(text[start]))) break;
                    int end = FindClose(text, start, text.Substring(i, width));
                    if (end <= start) continue;
                    var flag = c == '`' ? Mark.Code : c == '~' ? Mark.Strike :
                        width == 3 ? Mark.Bold | Mark.Italic : width == 2 ? Mark.Bold : Mark.Italic;
                    string body = text[start..end];
                    if (flag == Mark.Code && body.StartsWith(' ') && body.EndsWith(' ') && body.Trim().Length > 0)
                        body = body[1..^1];
                    Add(Parse(body, parent.Set(flag, true), depth + 1));
                    i = end + width;
                    found = true;
                    break;
                }
                if (found) continue;
            }
            value.Append(c);
            styles.Add(parent);
            i++;
        }
        return new(value.ToString(), styles.ToImmutable());
    }

    private static int FindClose(string text, int start, string token)
    {
        for (int j = start; (j = text.IndexOf(token, j, StringComparison.Ordinal)) >= 0; j++)
        {
            int end = j + token.Length;
            if (token[0] == '`')
            {
                if (end == text.Length || text[end] != '`') return j;
                continue;
            }
            if (text[j - 1] == '\\' || char.IsWhiteSpace(text[j - 1])) continue;
            if (token.Length == 1 && end < text.Length && text[end] == token[0]) { j++; continue; }
            if (token.Length == 2 && end < text.Length && text[end] == token[0] &&
                text.AsSpan(start, j - start).Contains(token[0])) return j + 1;
            return j;
        }
        return -1;
    }

    public static string Write(Document doc)
    {
        var output = new StringBuilder(doc.Preamble);
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            var block = doc.Blocks[i];
            bool last = i == doc.Blocks.Count - 1;
            if (!last && block.Kind == Kind.Body && block.Length == 0 && string.IsNullOrEmpty(block.Source))
                output.Append("&nbsp;");
            else
                output.Append(block.Source ?? Serialize(block, doc.NewLine));
            output.Append(block.Eol);
            // A single newline that used to follow a heading or list marker may
            // now sit between two ordinary paragraphs after a split or outdent.
            if (!last && block.Eol is "\n" or "\r\n" or "\r" &&
                (block.Kind is Kind.Body or Kind.Quote || block.IsList) &&
                doc.Blocks[i + 1] is { Kind: Kind.Body } next &&
                (block.Source == null || next.Source == null))
                output.Append(block.Eol);
        }
        return output.ToString();
    }

    private static string Serialize(Block b, string nl)
    {
        if (b.Kind == Kind.Rule) return "---";
        if (b.Kind == Kind.Code)
        {
            string fence = new('`', Math.Max(3, LongestTick(b.Text) + 1));
            return fence + b.Language + nl + b.Text.Replace("\n", nl) + nl + fence;
        }
        string prefix = b.Kind switch
        {
            >= Kind.H1 and <= Kind.H6 => new string('#', b.Kind - Kind.H1 + 1) + " ",
            Kind.Quote => "> ",
            Kind.Bullet => "- ",
            Kind.Number => b.Number + ". ",
            Kind.Task => b.Done ? "- [x] " : "- [ ] ", _ => ""
        };
        string continuation = b.Kind switch
        {
            Kind.Quote => "> ", Kind.Bullet or Kind.Task => "  ",
            Kind.Number => new string(' ', prefix.Length), _ => ""
        };
        var output = new StringBuilder(prefix);
        int start = 0;
        foreach (var line in b.Lines)
        {
            // Editing next to a preserved line can leave a leading, trailing
            // or repeated break. Serialize the affected boundary together.
            int end = line.Start + line.Length;
            if (line.Eol.Length > 0 && (end + 1 >= b.Length || char.IsWhiteSpace(b.Text[end + 1]))) continue;
            if (start < line.Start)
            {
                // Restore the physical boundary before an untouched line.
                int boundary = line.Start - 1;
                if (boundary == start || char.IsWhiteSpace(b.Text[boundary - 1])) continue;
                WriteInline(output, b.Content.Slice(start, boundary - start), nl, b.Kind, continuation);
                if (b.Text[boundary] == '\n') output.Append("  ");
                output.Append(nl);
            }
            output.Append(line.Raw).Append(line.Eol);
            start = line.Start + line.Length + (line.Eol.Length > 0 ? 1 : 0);
        }
        if (start < b.Length) WriteInline(output, b.Content.Tail(start), nl, b.Kind, continuation);
        return output.ToString();
    }

    private static void WriteInline(StringBuilder output, Rich value, string nl, Kind kind, string continuation)
    {
        int start = 0;
        while (start < value.Length)
        {
            int end = value.Text.IndexOf('\n', start);
            if (end < 0) end = value.Length;
            string part = Inline(value.Slice(start, end - start));
            if ((kind == Kind.Body || start > 0) && (Prefix.IsMatch(part) || Rule.IsMatch(part)))
            {
                int at = Regex.Match(part, @"^ *(?:\d+)?").Length;
                part = part.Insert(at, "\\");
            }
            output.Append(part);
            if (end == value.Length) break;
            int next = end + 1;
            while (next < value.Length && value.Text[next] == '\n') next++;
            // Two spaces require text on both sides within the same Markdown block.
            if (end > start && !char.IsWhiteSpace(value.Text[end - 1]) && next == end + 1 && next < value.Length &&
                kind is not (>= Kind.H1 and <= Kind.H6) && !char.IsWhiteSpace(value.Text[next]))
                output.Append("  ").Append(nl).Append(continuation);
            else
                for (int i = end; i < next; i++) output.Append("<br>");
            start = next;
        }
    }

    private static int LongestTick(string s) => Regex.Matches(s, @"`+").Select(m => m.Length).DefaultIfEmpty().Max();

    // Whitespace outside a mark must sit outside its delimiters too. Otherwise
    // e.g. typing a space after bold would reopen with literal asterisks.
    private static Rich TrimMarkEdges(Rich rich)
    {
        var styles = rich.Styles.ToBuilder();
        for (int i = 0; i < rich.Length; i++)
        {
            if (!char.IsWhiteSpace(rich.Text[i])) continue;
            int start = i;
            while (i + 1 < rich.Length && char.IsWhiteSpace(rich.Text[i + 1])) i++;
            var shared = start == 0 || i + 1 == rich.Length ? Mark.Plain :
                styles[start - 1].Marks & styles[i + 1].Marks;
            for (int j = start; j <= i; j++)
                styles[j] = styles[j] with { Marks = styles[j].Marks & (shared | Mark.Code) };
        }
        return rich with { Styles = styles.ToImmutable() };
    }

    // Keep shared outer marks open when an inner mark starts or ends.
    private static string Inline(Rich rich)
    {
        var output = new StringBuilder();
        var active = new List<(string Open, string Close)>();
        void Update(List<(string Open, string Close)> next)
        {
            int shared = 0;
            while (shared < active.Count && shared < next.Count && active[shared] == next[shared]) shared++;
            for (int i = active.Count - 1; i >= shared; i--) output.Append(active[i].Close);
            for (int i = shared; i < next.Count; i++) output.Append(next[i].Open);
            active = next;
        }
        foreach (var (a, z, ink) in TrimMarkEdges(rich).Runs())
        {
            var marks = new List<(string, string)>();
            if (ink.Link is { } url) marks.Add(("[", "](" + url + ")"));
            if (ink.Has(Mark.Bold)) marks.Add(("**", "**"));
            if (ink.Has(Mark.Italic)) marks.Add(("_", "_"));
            if (ink.Has(Mark.Strike)) marks.Add(("~~", "~~"));
            string s = rich.Text[a..z];
            Update(marks);
            if (ink.Has(Mark.Code))
            {
                string ticks = new('`', LongestTick(s) + 1);
                bool pad = s.StartsWith('`') || s.EndsWith('`') || s.StartsWith(' ') && s.EndsWith(' ') && s.Trim().Length > 0;
                output.Append(ticks).Append(pad ? " " : "").Append(s).Append(pad ? " " : "").Append(ticks);
            }
            else
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if ((c == '<' && BreakTag.IsMatch(s, i)) ||
                        (c == '&' && s.AsSpan(i).StartsWith("&nbsp;"))) output.Append('\\');
                    if ("\\*`_~[]".Contains(c)) output.Append('\\');
                    output.Append(c);
                }
            }
        }
        Update([]);
        return output.ToString();
    }
}
