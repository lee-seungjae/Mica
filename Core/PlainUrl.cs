using System.Text.RegularExpressions;

namespace Oonmo;

// 평문 자동 링크는 서식을 추가하지 않고 화면과 편집기에서 같은 글자 범위를 사용한다.
public readonly record struct PlainUrl(int Start, int End, string Address)
{
    // 문장 끝의 밑줄도 이스케이프하면 역슬래시가 주소에 붙는다. 클릭 범위와 별도로 보존한다.
    internal int LiteralEnd { get; init; }
    internal bool SplitByStyle { get; init; }
    internal bool TrailingReference { get; init; }
    public bool TrailingEscape { get; init; }

    // 문자 참조와 구분하려고 꺾쇠로 감쌀 때 주소가 끊기거나 역슬래시가 %5C로 바뀌면 안 된다.
    internal bool CanWrap => !Address.AsSpan().ContainsAny('<', '>', '\\');

    // GFM §6.8의 꺾쇠 안에서는 등록되지 않은 스킴이나 역슬래시도 허용한다.
    private static readonly Regex AbsoluteUri = new(@"\A[A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\x00-\x20\x7f<>]*\z");
    private const string DomainLabel = @"[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?";
    private const string Domain = "@" + DomainLabel + @"(?:\." + DomainLabel + @")*\z";
    private static readonly Regex Email = new(
        @"\A[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+" + Domain);
    private static readonly Regex SingleRecipient = new(@"\A[A-Za-z0-9_+-]+(?:\.[A-Za-z0-9_+-]+)*" + Domain);

    internal static bool IsAngleAddress(ReadOnlySpan<char> text) =>
        AbsoluteUri.IsMatch(text) || Email.IsMatch(text);

    // GitHub에서 링크를 제거하는 URI도 꺾쇠 표기는 저장할 수 있게 목적지만 생략한다.
    internal static string? AngleDestination(string label)
    {
        if (!label.Contains(':')) return "mailto:" + label;
        if (label.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
            label.StartsWith("xmpp:", StringComparison.OrdinalIgnoreCase)) return label;
        if (!label.StartsWith("https:", StringComparison.OrdinalIgnoreCase) &&
            !label.StartsWith("http:", StringComparison.OrdinalIgnoreCase)) return null;
        // 브라우저가 경로의 역슬래시를 슬래시로 바꾸지 않도록 전달할 때만 인코딩한다.
        int slash = label.IndexOf('\\');
        if (slash < 0) return label;
        int authority = label.IndexOf("://", StringComparison.Ordinal);
        if (authority < 0 || slash < authority + 3 ||
            !label.AsSpan(authority + 3, slash - authority - 3).ContainsAny('/', '?', '#')) return label;
        return label.Replace("\\", "%5C");
    }

    // 외부 메일 앱에는 매개변수나 인코딩한 구분자가 없는 수신자 한 명만 넘긴다.
    public static Uri? MailAddress(string address)
    {
        const string scheme = "mailto:";
        if (!address.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;
        if (!SingleRecipient.IsMatch(address.AsSpan(scheme.Length))) return null;
        return Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri : null;
    }

    // 표시용 자동 링크와 달리 실제로 열 주소는 전체를 검사한다.
    public static Uri? WebAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length != 0 && !address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '\\')
            ? uri : null;

    public static IEnumerable<PlainUrl> Find(string text, int start, int end)
    {
        int runStart = start;
        for (int i = start; i < end; i++)
        {
            var found = text[i] == '@' ? EmailAt(text, start, i, end) : At(text, i, end, runStart: runStart);
            if (found is not { } url) continue;
            if (!url.SplitByStyle) yield return url;
            i = url.LiteralEnd - 1;
            start = url.LiteralEnd;
        }
    }

    // GFM §6.9의 평문 이메일은 꺾쇠 안과 달리 도메인에 점이 필요하다.
    // @에서만 앞뒤로 훑어 긴 영문 문장을 글자마다 다시 검사하지 않는다.
    private static PlainUrl? EmailAt(string text, int from, int at, int limit)
    {
        static bool DomainChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
        static bool LocalChar(char c) => DomainChar(c) || c is '.' or '+';
        int start = at;
        while (start > from && LocalChar(text[start - 1])) start--;
        if (start == at) return null;
        // 서식이나 퍼센트 인코딩으로 잘린 주소의 뒷부분만 다른 수신자로 열지 않는다.
        if (start > 0 && (text[start - 1] == '%' || start == from && LocalChar(text[start - 1]))) return null;
        int end = at + 1;
        bool dot = false;
        while (end < limit && DomainChar(text[end]))
        {
            while (end < limit && DomainChar(text[end])) end++;
            if (end + 1 >= limit || text[end] != '.' || !DomainChar(text[end + 1])) break;
            dot = true;
            end++;
        }
        if (!dot || text[end - 1] is '-' or '_') return null;
        if (end == limit && limit < text.Length && (DomainChar(text[end]) || text[end] == '.')) return null;

        var before = text.AsSpan(0, start);
        bool xmpp = before.EndsWith("xmpp:", StringComparison.OrdinalIgnoreCase);
        bool mailto = before.EndsWith("mailto:", StringComparison.OrdinalIgnoreCase);
        if (xmpp) start -= "xmpp:".Length;
        if (mailto) start -= "mailto:".Length;
        if (start < from) return null;
        int addressStart = start;
        if (xmpp && end < limit && text[end] == '/')
        {
            // GitHub는 연속된 경로를 포함하고, @가 있는 리소스는 그 부분만 링크로 표시한다.
            int resource = ++end;
            while (end < limit && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '@' or '.' or '/')) end++;
            while (end > resource && text[end - 1] == '.') end--;
            if (text.AsSpan(resource, end - resource).Contains('@')) start = resource;
        }
        int literalEnd = end;
        // 평문에서는 ? 앞까지만 밑줄을 긋되, 실행 검사에서 매개변수나 추가 수신자를 놓치지 않는다.
        if (mailto && end + 1 < limit && text[end] is '?' or ',' or ';' or '%' or '#' && !char.IsWhiteSpace(text[end + 1]))
        {
            while (literalEnd < limit && !char.IsWhiteSpace(text[literalEnd])) literalEnd++;
        }
        string address = xmpp || mailto ? text[addressStart..literalEnd] : "mailto:" + text[start..end];
        return new(start, end, address) { LiteralEnd = literalEnd };
    }

    // GFM §6.9. 호스트가 시작되면 뒤의 구두점도 주소에 포함될 수 있다.
    // 도메인 마지막 두 부분에는 밑줄을 허용하지 않는다. 실제 열기는 WebAddress에서 검사한다.
    private static bool HasDomain(string text, int start, int end)
    {
        if (start >= end || Markdown.EmphasisBoundary(text, start)) return false;
        bool previous = false, current = false;
        for (int i = start + 1; i < end; i++)
        {
            if (text[i] == '\\' && i + 1 < end) i++;
            if (text[i] == '_') current = true;
            else if (text[i] == '.') (previous, current) = (current, false);
            else if (text[i] != '-' && Markdown.EmphasisBoundary(text, i)) break;
        }
        return !previous && !current;
    }

    private static bool TrailingPunctuation(char c) => c is '.' or ',' or ':' or '!' or '?' or '\'' or '"' or '*' or '_' or '~';

    // 주소 뒤에 서식이 다른 문장 부호만 붙었으면 주소 중간을 나눈 것이 아니다.
    private static bool ContinuesAfter(string text, int limit)
    {
        while (limit < text.Length && TrailingPunctuation(text[limit])) limit++;
        return limit < text.Length && !char.IsWhiteSpace(text[limit]);
    }

    internal static PlainUrl? At(string text, int start, int limit, bool source = false, int runStart = 0)
    {
        if (text[start] is not ('h' or 'H' or 'w')) return null;
        var rest = text.AsSpan(start, limit - start);
        bool www = rest.StartsWith("www.");
        int prefix = www ? "www.".Length :
            rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https://".Length :
            rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "http://".Length : 0;
        if (prefix == 0) return null;
        // 서식이 시작되는 자리에는 원문에 여는 기호가 있다. 그 앞의 본문 글자는 주소와 붙어 있지 않다.
        if (start > runStart)
        {
            char prev = text[start - 1];
            if (www && !char.IsWhiteSpace(prev) && prev is not ('(' or '*' or '_' or '~')) return null;
            if (!www && (char.IsAsciiLetter(prev) || prev == '[')) return null;
        }

        // <주소>로 감싼 경우에만 >가 경계다. 평문에서는 따옴표나 > 뒤의 글자도 주소에 포함된다.
        bool angled = !www && start > runStart && text[start - 1] == '<';
        int end = start + prefix, balance = 0;
        for (; end < limit; end++)
        {
            char c = text[end];
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '\uFFFC' || angled && c == '>') break;
            if (c == '(') balance++;
            if (c == ')') balance--;
        }
        // GFM은 < 직전의 이스케이프까지 링크로 표시한다. 원문을 읽을 때는 인라인 파서가
        // 역슬래시와 <를 함께 처리하도록 남겨 두어, 편집할 때마다 역슬래시가 늘지 않게 한다.
        bool escape = end < limit && text[end] == '<' && Markdown.EscapesAfterUrl(text, end) &&
            (!source || text[end - 1] == '\\');
        if (escape && source) end--;
        int literalEnd = end;
        bool trailingReference = false;
        // GFM은 짝이 있는 괄호를 경로에 남기고, 주소를 감싼 괄호와 끝의 문장부호는 제외한다.
        while (!escape && end > start)
        {
            char c = text[end - 1];
            if (c == ')' && balance < 0) balance++;
            else if (c == ';')
            {
                int i = end - 1;
                while (i > start && char.IsAsciiLetter(text[i - 1])) i--;
                if (i > start && i < end - 1 && text[i - 1] == '&')
                {
                    trailingReference = true;
                    literalEnd = end = i - 1;
                    continue;
                }
            }
            else if (!TrailingPunctuation(c)) break;
            end--;
        }
        if (literalEnd <= start + prefix || !HasDomain(text, www ? start : start + prefix, end)) return null;
        string address = text[start..end];
        if (www) address = "http://" + address;
        if (escape) address += "\\";
        // 서식을 직접 지정해 도중에 끊긴 주소는 일부만 클릭 대상으로 만들지 않는다.
        return new(start, end, address)
        {
            LiteralEnd = literalEnd,
            TrailingReference = trailingReference,
            TrailingEscape = escape,
            SplitByStyle = !source && literalEnd == limit && ContinuesAfter(text, limit)
        };
    }
}
