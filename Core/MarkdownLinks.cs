using System.Text.RegularExpressions;

namespace Oonmo;

public static partial class Markdown
{
    private static readonly Regex ImageLabel = new(
        @"\G!\[(?:\\[^\r\n]|[^\[\]\\\r\n]|\[(?:\\[^\r\n]|[^\[\]\\\r\n])*\])*\](?=\()");

    // 구분 기호를 찾는 동안 원문을 해석하지 않는다. 서식 경계를 찾을 때도 같은 범위를 건너뛴다.
    private readonly record struct Destination(int LabelEnd, int Start, int Length, bool Angled, int TitleEnd, int End)
    {
        public LinkTarget Read(string text)
        {
            int after = Start + Length + (Angled ? 1 : 0);
            string? title = TitleEnd > after ? text[after..TitleEnd] : null;
            return ReadLinkTarget(text.Substring(Start, Length), title, Angled);
        }
    }

    private static Destination? LinkAt(string text, int start)
    {
        if (start > 0 && text[start - 1] == '!' && (start == 1 || text[start - 2] != '\\')) return null;
        int end = FindDelimiter(text, start + 1, "]");
        return end > start + 1 ? ReadDestination(text, end) : null;
    }

    private static Destination? ImageAt(string text, int start) =>
        ImageLabel.Match(text, start) is { Success: true } label
            ? ReadDestination(text, start + label.Length - 1) : null;

    private static readonly Regex BlankLinkLine = new(@"(?:\n|\r(?!\n))[ \t]*[\r\n]");
    private static bool LinkSpace(char c) => c is ' ' or '\t' or '\r' or '\n' or '\f' or '\v';
    private static bool EscapedPunctuation(string text, int at) =>
        text[at] == '\\' && at + 1 < text.Length && text[at + 1] is >= '!' and <= '~' &&
        !char.IsAsciiLetterOrDigit(text[at + 1]);

    // GFM §6.6. 꺾쇠 밖의 괄호만 짝을 센다. GitHub와 같이 중첩은 32단계까지 허용한다.
    private static int BareEnd(string text, int at)
    {
        int depth = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (c <= ' ' || c == '\x7f' || c == ')' && depth == 0) break;
            if (c == '(' && ++depth > 32) return -1;
            if (c == ')') depth--;
            at += EscapedPunctuation(text, at) ? 2 : 1;
        }
        return depth == 0 ? at : -1;
    }

    private static Destination? ReadDestination(string text, int labelEnd)
    {
        int i = labelEnd + 1;
        if (i >= text.Length || text[i++] != '(') return null;
        while (i < text.Length && LinkSpace(text[i])) i++;
        if (i == text.Length) return null;

        bool angled = text[i] == '<';
        if (angled) i++;
        int start = i;
        if (angled)
        {
            while (i < text.Length && text[i] != '>')
            {
                if (text[i] is '\r' or '\n' or '<') return null;
                i += EscapedPunctuation(text, i) ? 2 : 1;
            }
            if (i == text.Length) return null;
        }
        else
        {
            i = BareEnd(text, i);
            if (i < 0 || i == start && text[i] != ')') return null;
        }
        int length = i - start;
        if (angled) i++;

        int titleEnd = i;
        while (i < text.Length && LinkSpace(text[i])) i++;
        if (i > titleEnd && i < text.Length && text[i] is '"' or '\'' or '(')
        {
            char close = text[i] == '(' ? ')' : text[i];
            i++;
            while (i < text.Length && text[i] != close)
            {
                if (close == ')' && text[i] == '(') return null;
                i += EscapedPunctuation(text, i) ? 2 : 1;
            }
            if (i == text.Length) return null;
            titleEnd = ++i;
            while (i < text.Length && LinkSpace(text[i])) i++;
        }
        if (i >= text.Length || text[i] != ')') return null;
        // Read는 이미 문단 경계를 나누지만 Parse는 여러 줄을 직접 받기도 한다.
        if (BlankLinkLine.IsMatch(text.AsSpan(labelEnd, i - labelEnd))) return null;
        return new(labelEnd, start, length, angled, titleEnd, i + 1);
    }

    // 문자 참조에서 나온 역슬래시나 &를 두 번째 이스케이프로 해석하지 않는다.
    private static readonly Regex LinkEscape = new(@"\\[!-/:-@\x5B-\x60{-~]|" + CharacterReference);
    private static string DecodeLinkValue(string raw) => raw.AsSpan().IndexOfAny('\\', '&') < 0 ? raw :
        LinkEscape.Replace(raw, m => m.ValueSpan[0] == '\\' ? m.Value[1..] : DecodeReference(m));

    internal static string? DecodeLinkTitle(string? title)
    {
        if (title == null || title.TrimStart() is not { Length: >= 2 } token) return null;
        return DecodeLinkValue(token[1..^1]).ReplaceLineEndings("\n");
    }

    private static LinkTarget ReadLinkTarget(string raw, string? title = null, bool angled = false, bool autoLink = false)
    {
        string url = autoLink ? LinkReference.Replace(raw, DecodeReference) : DecodeLinkValue(raw);
        return new(url, title, angled, autoLink, url != raw || raw.Contains('\\') ? raw : null);
    }

    // 직접 지정한 주소나 제목은 마크다운으로 다시 읽어도 같은 글자가 되도록 보호한다.
    private static string ProtectReferences(string text) => !text.Contains('&') ? text :
        LinkReference.Replace(text, m => DecodeReference(m) == m.Value ? m.Value : "&amp;" + m.Value[1..]);

    private static string QuoteTitle(string text) =>
        " \"" + ProtectReferences(text).Replace("\\", "\\\\").Replace("\"", "\\\"").ReplaceLineEndings("&#10;") + "\"";

    private static string WritePath(string url, string? source, bool angled)
    {
        string raw = source ?? ProtectReferences(url.Replace("\\", "\\\\"));
        if (angled || raw.StartsWith('<') || BareEnd(raw, 0) != raw.Length)
        {
            if (source == null) raw = raw.Replace("<", @"\<").Replace(">", @"\>");
            raw = "<" + raw + ">";
        }
        return raw;
    }

    private static string WriteDestination(string url, string? source, bool angled, string? title, bool singleLine)
    {
        // 표 셀이나 ATX 제목으로 옮긴 링크가 다음 행 또는 문단으로 잘리지 않게 한다.
        if (singleLine && title != null && title.AsSpan().ContainsAny('\r', '\n') && DecodeLinkTitle(title) is { } value)
            title = QuoteTitle(value);
        return WritePath(url, source, angled || url.Length == 0 && title != null) + title;
    }
}
