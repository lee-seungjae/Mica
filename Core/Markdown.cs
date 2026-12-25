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
    private const string Escapable = @"\`*_~[]#>-+.!()|";

    public static Document Read(string source)
    {
        string newline = Regex.Match(source, @"\r\n|\n|\r").Value;
        if (newline == "") newline = "\n";
        var lines = Regex.Matches(source, @"([^\r\n]*)(\r\n|\n|\r|$)");
        int count = lines.Count;
        if (count > 1 && lines[count - 2].Groups[2].Length == 0) count--;
        var blocks = ImmutableList.CreateBuilder<Block>();
        for (int i = 0; i < count; i++)
        {
            string raw = lines[i].Groups[1].Value, eol = lines[i].Groups[2].Value;
            var fence = Fence.Match(raw);
            if (fence.Success)
            {
                string marker = fence.Groups[1].Value;
                int end = i + 1;
                for (; end < count; end++)
                {
                    var close = lines[end].Groups[1].Value.Trim();
                    if (close.Length >= marker.Length && close.All(c => c == marker[0])) break;
                }
                if (end < count)
                {
                    string body = string.Join('\n', lines.Skip(i + 1).Take(end - i - 1).Select(m => m.Groups[1].Value));
                    string original = source[lines[i].Index..(lines[end].Index + lines[end].Groups[1].Length)];
                    blocks.Add(new(Kind.Code, Rich.Plain(body), lines[end].Groups[2].Value, original,
                        Language: fence.Groups[2].Value.Trim()));
                    i = end;
                    continue;
                }
            }
            if (Rule.IsMatch(raw))
            {
                blocks.Add(new(Kind.Rule, Rich.Plain(""), eol, raw));
                continue;
            }
            var m = Prefix.Match(raw);
            var g = m.Groups;
            Kind kind = g["title"].Success ? Kind.H1 + g["title"].Length - 1 :
                g["quote"].Success ? Kind.Quote : g["task"].Success ? Kind.Task :
                g["bullet"].Success ? Kind.Bullet : g["number"].Success ? Kind.Number : Kind.Body;
            string text = raw[m.Length..];
            if (kind is >= Kind.H1 and <= Kind.H6) text = Regex.Replace(text, @"[ \t]+#+[ \t]*$", "");
            blocks.Add(new(kind, Parse(text), eol, raw, g["task"].Value is "x" or "X",
                g["number"].Success ? int.Parse(g["number"].Value) : 1));
        }
        return new(blocks.ToImmutable(), newline);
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

    public static string Write(Document doc) => string.Concat(doc.Blocks.Select(b =>
        (b.Source ?? Serialize(b, doc.NewLine)) + b.Eol));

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
            Kind.Task => b.Done ? "- [x] " : "- [ ] ",
            _ => ""
        };
        string result = Inline(b.Content);
        if (b.Kind == Kind.Body && (Prefix.IsMatch(result) || Rule.IsMatch(result)))
        {
            int at = Regex.Match(result, @"^ *(?:\d+)?").Length;
            result = result.Insert(at, "\\");
        }
        return prefix + result;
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
                foreach (char c in s)
                {
                    if ("\\*`_~[]".Contains(c)) output.Append('\\');
                    output.Append(c);
                }
            }
        }
        Update([]);
        return output.ToString();
    }
}
