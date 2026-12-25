namespace Mica;

// 자동 링크는 서식이나 저장 데이터가 아니다. 파서와 편집기, 화면이 같은 글자 범위를 사용한다.
public readonly record struct PlainUrl(int Start, int End, string Address)
{
    // 문장 끝의 밑줄도 이스케이프하면 역슬래시가 주소에 붙는다. 클릭 범위와 별도로 보존한다.
    internal int LiteralEnd { get; init; }
    internal bool SplitByStyle { get; init; }

    public static IEnumerable<PlainUrl> Find(string text, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (At(text, i, end) is not { } url) continue;
            if (!url.SplitByStyle) yield return url;
            i = url.LiteralEnd - 1;
        }
    }

    internal static PlainUrl? At(string text, int start, int limit)
    {
        if (text[start] is not ('h' or 'H' or 'w')) return null;
        var rest = text.AsSpan(start, limit - start);
        bool www = rest.StartsWith("www.");
        int prefix = www ? "www.".Length :
            rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https://".Length :
            rest.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "http://".Length : 0;
        if (prefix == 0) return null;
        if (start > 0)
        {
            char prev = text[start - 1];
            if (www && !char.IsWhiteSpace(prev) && prev is not ('(' or '*' or '_' or '~')) return null;
            if (!www && (char.IsAsciiLetter(prev) || prev == '[')) return null;
        }

        int end = start + prefix, balance = 0;
        for (; end < limit; end++)
        {
            char c = text[end];
            if (char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '\\' or '\uFFFC') break;
            if (c == '(') balance++;
            if (c == ')') balance--;
        }
        int literalEnd = end;
        // GFM은 짝이 있는 괄호를 경로에 남기고, 주소를 감싼 괄호와 끝의 문장부호는 제외한다.
        while (end > start)
        {
            char c = text[end - 1];
            if (c == ')' && balance < 0) balance++;
            else if (c == ';')
            {
                int i = end - 1;
                while (i > start && char.IsAsciiLetter(text[i - 1])) i--;
                if (i > start && i < end - 1 && text[i - 1] == '&')
                {
                    literalEnd = end = i - 1;
                    continue;
                }
            }
            else if (c is not ('.' or ',' or ':' or '!' or '?' or '\'' or '"' or '*' or '_' or '~')) break;
            end--;
        }
        if (end <= start + prefix) return null;
        string address = text[start..end];
        if (www) address = "http://" + address;
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        // 서식을 직접 지정해 도중에 끊긴 주소는 일부만 클릭 대상으로 만들지 않는다.
        return new(start, end, address)
        {
            LiteralEnd = literalEnd,
            SplitByStyle = literalEnd == limit && limit < text.Length && !char.IsWhiteSpace(text[limit])
        };
    }
}
