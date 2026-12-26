using System.Collections.Immutable;
using System.Text;

namespace Oonmo;

public static partial class Markdown
{
    // 서식이나 링크로 이어진 줄은 여는 기호와 닫는 기호를 함께 보존한다.
    private sealed class ParagraphSource(string text, int leading)
    {
        private int from, start;
        private readonly ImmutableArray<SourceLine>.Builder groups = ImmutableArray.CreateBuilder<SourceLine>();

        public void Boundary(int position, int visible, int eolLength)
        {
            position += leading;
            groups.Add(new(start, visible - start, text[from..position], text.Substring(position, eolLength)));
            from = position + eolLength;
            start = visible + 1;
        }

        public ImmutableArray<SourceLine> Finish(int visible)
        {
            groups.Add(new(start, visible - start, text[from..], ""));
            return groups.ToImmutable();
        }
    }

    // cmark-gfm은 공백과 유니코드 구두점 외에 ASCII 기호만 경계로 본다.
    // 이모지나 ∑, ₩ 같은 기호에 바로 붙은 밑줄은 글자로 남긴다.
    internal static bool EmphasisBoundary(string text, int outside)
    {
        if ((uint)outside >= (uint)text.Length) return true;
        if (outside > 0 && char.IsSurrogatePair(text, outside - 1)) outside--;
        return char.IsWhiteSpace(text, outside) || char.IsPunctuation(text, outside) ||
            char.IsAscii(text[outside]) && char.IsSymbol(text[outside]);
    }

    // 별표 묶음 안쪽이 구두점이면 바깥쪽도 구두점이나 공백, 문장 경계여야 한다.
    internal static bool AsteriskFlanks(string text, int outside, int inside) =>
        (uint)inside < (uint)text.Length && !char.IsWhiteSpace(text[inside]) &&
        (!EmphasisBoundary(text, inside) || EmphasisBoundary(text, outside));

    private readonly record struct Opening(char Marker, int End, int Remaining, int Length, bool CanClose);
    private readonly record struct InlinePair(int Close, int Width, Mark Mark);

    public static Rich Parse(string text, Ink parent = default, int depth = 0) => Parse(text, parent, depth, default);

    private static Rich Parse(string text, Ink parent, int depth, ImageOffsets images, ParagraphSource? source = null, ReferenceTable? references = null)
    {
        // 서식이나 링크가 공백 사이에서 열리고 닫힐 수 있으므로 표시할 글자를 모두 읽고 판단한다.
        // 원문에 직접 들어 있던 줄 바꿈 방지 공백과 코드 안의 글자는 변환 대상에서 뺀다.
        List<int>? entities = text.Contains(SpaceEntity, StringComparison.Ordinal) ? [] : null;
        var result = ParseInline(text, parent, depth, entities, 0, images, source, references: references);
        if (parent.Link == null && (text.Contains('&') ||
            result.Text.Contains("www.", StringComparison.Ordinal)))
            result = RestorePlainUrls(result);
        if (entities is not { Count: > 0 }) return result;
        var chars = result.Text.ToCharArray();
        foreach (int i in entities)
        {
            // 앞에서 복원한 공백도 이웃이므로 예전 파일의 연속된 선두 엔티티까지 복원된다.
            if (i == 0 || chars[i - 1] is ' ' or '\n' || i + 1 == chars.Length || chars[i + 1] is ' ' or '\n')
                chars[i] = ' ';
        }
        return result with { Text = new string(chars) };
    }

    // 문자 참조와 경계를 나누려고 저장한 링크는 주소를 편집할 때 목적지도 함께 바뀌어야 한다.
    private static Rich RestorePlainUrls(Rich rich)
    {
        ImmutableArray<Ink>.Builder? styles = null;
        foreach (var (start, end, ink) in rich.Runs())
        {
            if (ink.Target is not { Title: null } target || ink.Has(Mark.Code)) continue;
            bool www = rich.Text.AsSpan(start, end - start).StartsWith("www.");
            if (target.Reference != null || !target.AutoLink && !www) continue;
            var plain = ink with { Target = null };
            int limit = end;
            while (limit < rich.Length && !char.IsWhiteSpace(rich.Text[limit]) && rich.Styles[limit] == plain) limit++;
            // 링크 서식을 벗긴 뒤에도 앞 글자와 서식이 다르면 새 구간에서 주소가 시작한다.
            int runStart = start > 0 && rich.Styles[start - 1] == plain ? 0 : start;
            if (PlainUrl.At(rich.Text, start, limit, runStart: runStart) is not { } url) continue;
            // 직접 입력한 &copy;는 평문으로 돌아가도 주소와 분리된다. 이미 ©로 풀린 경우에는
            // www. 주소도 꺾쇠 자동 링크처럼 표시 범위를 유지한다.
            Ink replacement;
            if ((url.TrailingReference || www && target.AutoLink) && url.End == end && url.Address == target.Url && url.CanWrap)
                replacement = plain;
            else if (target is { Angled: true, AutoLink: false } && url.End > end &&
                target.Url == "http://" + rich.Text[start..end])
                replacement = ink with { Target = target with { AutoLink = true } };
            else continue;
            styles ??= rich.Styles.ToBuilder();
            for (int i = start; i < end; i++) styles[i] = replacement;
        }
        return styles == null ? rich : rich with { Styles = styles.ToImmutable() };
    }

    // 짝이 없는 서식 기호는 문자 그대로 두고 인라인 코드 안의 서식은 해석하지 않는다.
    private static Rich ParseInline(string text, Ink parent, int depth, List<int>? entities, int offset,
        ImageOffsets images, ParagraphSource? source = null, bool inAlt = false, ReferenceTable? references = null)
    {
        if (depth > 12 || parent.Has(Mark.Code)) return Rich.Plain(text, parent);
        var value = new StringBuilder();
        var styles = ImmutableArray.CreateBuilder<Ink>();
        var scanner = new InlineScanner(text, inAlt, references);
        int lineStart = 0, referenceBreakEnd = -1;
        Dictionary<int, InlinePair>? pairs = null;
        Stack<(InlinePair Pair, Ink Parent)>? active = null;
        void Add(Rich r) { value.Append(r.Text); styles.AddRange(r.Styles); }
        void Nested(int start, string body, Ink ink) =>
            Add(ParseInline(body, ink, depth + 1, entities, offset + value.Length, images.At(start), inAlt: inAlt, references: references));
        for (int i = 0; i < text.Length;)
        {
            if (active is { Count: > 0 } && i == active.Peek().Pair.Close)
            {
                var done = active.Pop();
                parent = done.Parent;
                i += done.Pair.Width;
                continue;
            }
            char c = text[i];
            if (c == '<' && scanner.CommentEnd(i) is int commentEnd)
            {
                // 주석 자체를 표시하고 그 안의 키 표시나 이미지 문법을 해석하지 않는다.
                Add(Rich.Plain(text[i..commentEnd], parent));
                i = commentEnd;
                continue;
            }
            if (c is '*' or '_' or '~')
            {
                pairs ??= scanner.MatchEmphasis(i);
                if (pairs.TryGetValue(i, out var pair))
                {
                    (active ??= new()).Push((pair, parent));
                    parent = parent.Set(pair.Mark, true);
                    i += pair.Width;
                    continue;
                }
            }
            if (c == '`')
            {
                int end = i + 1;
                while (end < text.Length && text[end] == c) end++;
                int width = end - i;
                int close = scanner.FindCodeClose(end, width);
                if (close < 0)
                {
                    // 실패한 묶음의 두 번째 백틱부터 다시 열지 않는다.
                    value.Append(c, width);
                    for (; i < end; i++) styles.Add(parent);
                }
                else
                {
                    string body = LineEnding.Replace(text[end..close], " ");
                    if (HasCodePadding(body)) body = body[1..^1];
                    Add(Rich.Plain(body, parent.Set(Mark.Code, true)));
                    i = close + width;
                }
                continue;
            }
            if (source != null && c is '\r' or '\n')
            {
                c = LineBreak(text, i, lineStart, value, styles);
                lineStart = value.Length + 1;
                int eolLength = text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                if (active is not { Count: > 0 }) source.Boundary(i, value.Length, eolLength);
                i += eolLength - 1;
                while (i + 1 < text.Length && text[i + 1] is ' ' or '\t') i++;
            }
            int limit = active is { Count: > 0 } ? active.Peek().Pair.Close : text.Length;
            if (!inAlt && parent.Link == null && PlainUrl.At(text, i, limit, source: true) is { } url)
            {
                // 주소 뒤의 &copy;를 ©로 풀어도 클릭 범위가 늘어나지 않도록 원래 주소를 고정한다.
                // www.는 꺾쇠 안에 스킴이 필요하므로 [www.…](<http://www.…>)로 보존한다.
                var ink = parent;
                if (url.TrailingReference && url.CanWrap)
                    ink = parent with { Target = ReadLinkTarget(ProtectReferences(url.Address), angled: c == 'w', autoLink: true) };
                value.Append(text, i, url.LiteralEnd - i);
                while (i < url.LiteralEnd) { styles.Add(i < url.End ? ink : parent); i++; }
                continue;
            }
            if (EscapedPunctuation(text, i))
                c = text[++i];
            else if (c == '<' && parent.Link == null && AutoLinkAt(text, i) is { } auto)
            {
                Add(Rich.Plain(auto.Url, parent with { Target = auto }));
                i += auto.SourceLength + 2;
                continue;
            }
            // GFM은 대체 텍스트에 포함된 HTML 태그를 글자 그대로 표시한다.
            else if (c == '<' && !inAlt && BreakTag.Match(text, i) is { Success: true } tag)
            {
                c = '\n';
                i += tag.Length - 1;
            }
            else if (c == '<' && !inAlt && MarkTag.Match(text, i) is { Success: true } open && !open.Groups["closing"].Success)
            {
                string name = open.Groups["name"].Value;
                string close = $"</{name}>";
                int start = i + open.Length;
                int end = scanner.FindDelimiter(start, close);
                if (end > start || end == start && name is "strong" or "em" or "del")
                {
                    var ink = name switch
                    {
                        "kbd" => parent with { Key = new() },
                        "sup" => parent.Set(Mark.Subscript, false).Set(Mark.Superscript, true),
                        "sub" => parent.Set(Mark.Superscript, false).Set(Mark.Subscript, true),
                        "strong" => parent.Set(Mark.Bold, true),
                        "em" => parent.Set(Mark.Italic, true),
                        _ => parent.Set(Mark.Strike, true)
                    };
                    Nested(start, text[start..end], ink);
                    i = end + close.Length;
                    continue;
                }
            }
            else if (c == '&' && LiteralHtml.Match(text, i) is { Success: true } reference)
            {
                // 원문에서 짝을 찾은 뒤 표시 글자만 추가한다. 복원한 별표나 역슬래시는 다시 해석하지 않는다.
                if (reference.ValueSpan.SequenceEqual(SpaceEntity)) entities?.Add(offset + value.Length);
                string decoded = DecodeReference(reference);
                if (decoded is "\r" or "\n")
                {
                    // 문자 참조로 생긴 연속 개행은 HTML 문단 안에서 공백 한 칸으로 보인다.
                    decoded = i == referenceBreakEnd ? "" : " ";
                    referenceBreakEnd = i + reference.Length;
                }
                value.Append(decoded);
                for (int j = 0; j < decoded.Length; j++) styles.Add(parent);
                i += reference.Length;
                continue;
            }
            else if (c == '<' && ReadImageTag(text, i, out int length, images) is { } htmlImage)
            {
                Add(inAlt ? Rich.Plain(text.Substring(i, length), parent) : htmlImage.AsRich(parent));
                i += length;
                continue;
            }
            else if (c == '!' && scanner.DestinationAt(i) is { } image)
            {
                // 설명 안의 링크와 이미지는 표시 글자만 쓰고 문서의 이미지 경로에는 등록하지 않는다.
                string alt = ParseInline(text[(i + 2)..image.LabelEnd], default, depth + 1, null, 0, default,
                    inAlt: true, references: references).PlainText;
                if (image.Reference != null) images.Add(i, image.End - i);
                else images.Add(image.Angled ? image.Start - 1 : image.Start, image.Angled ? image.Length + 2 : image.Length);
                var path = image.Read(text);
                Add(new DocumentImage(alt, path.Url)
                {
                    Reference = image.Reference != null ? text[i..image.End] : null,
                    Title = path.Title ?? "", SourceTarget = path.SourceUrl, Angled = path.Angled
                }.AsRich(parent));
                i = image.End;
                continue;
            }
            else if (c == '[' && scanner.DestinationAt(i) is { } link)
            {
                string label = text[(i + 1)..link.LabelEnd];
                if (link.Reference is { } target)
                {
                    var inner = ParseInline(label, parent with { Target = target }, depth + 1, entities, offset + value.Length,
                        images.At(i + 1), label.AsSpan().ContainsAny('\r', '\n') ? new ParagraphSource(label, 0) : null,
                        inAlt, references);
                    var use = ReferenceUse.Capture(text[i..link.End], inner, parent);
                    var linked = target with { Reference = use };
                    Add(inner with { Styles = [.. inner.Styles.Select(s => s with { Target = linked })] });
                }
                else Nested(i + 1, label, parent with { Target = link.Read(text) });
                i = link.End;
                continue;
            }
            value.Append(c);
            styles.Add(parent);
            i++;
        }
        return new(value.ToString(), styles.ToImmutable());
    }

    // GFM은 일반 공백(U+0020)만으로 된 코드가 아니면 양끝의 일반 공백을 한 칸씩 걷어 낸다.
    // 탭이나 줄 바꿈 방지 공백도 코드 내용이므로 읽기와 쓰기에 같은 기준을 적용한다.
    private static bool HasCodePadding(string text) =>
        text.StartsWith(' ') && text.EndsWith(' ') && !text.AsSpan().Trim(' ').IsEmpty;

    // 코드와 이스케이프를 처리한 뒤, 원문에서 줄바꿈 표시로 사용한 문자만 걷어 낸다.
    private static char LineBreak(string text, int at, int lineStart, StringBuilder value,
        ImmutableArray<Ink>.Builder styles)
    {
        int end = at;
        while (end > 0 && text[end - 1] is ' ' or '\t') end--;
        bool hard = at >= 2 && text[at - 1] == ' ' && text[at - 2] == ' ';
        int remove = at - end;
        if (!hard && end > 0 && text[end - 1] == '\\')
        {
            int escape = end;
            while (escape > 0 && text[escape - 1] == '\\') escape--;
            if ((end - escape) % 2 == 1) { hard = true; remove++; }
        }
        // <br> 바로 뒤의 물리적인 개행을 한 번만 표시한다.
        if (value.Length - remove > lineStart && value[value.Length - remove - 1] == '\n') { hard = true; remove++; }
        value.Length -= remove;
        styles.Count -= remove;
        return hard ? '\n' : ' ';
    }

    private sealed class InlineScanner(string text, bool inAlt = false, ReferenceTable? references = null)
    {
        private int noCommentEnd = int.MaxValue;

        public int? CommentEnd(int start)
        {
            if (start >= noCommentEnd || !text.AsSpan(start).StartsWith("<!--")) return null;
            int end = text.IndexOf("-->", start + 4, StringComparison.Ordinal);
            if (end < 0) noCommentEnd = start;
            return end < 0 || text.AsSpan(start, end - start).ContainsAny('\r', '\n') ? null : end + 3;
        }

        public Dictionary<int, InlinePair> MatchEmphasis(int start)
        {
            var pairs = new Dictionary<int, InlinePair>();
            var openings = new List<Opening>();
            // 같은 조건으로 이미 실패한 구간을 다시 훑지 않는다.
            var bottom = new Dictionary<(char Marker, bool CanOpen, int Remainder), int>();
            for (int i = start; i >= 0;)
            {
                char c = text[i];
                int end = i + 1;
                while (end < text.Length && text[end] == c) end++;
                int length = end - i;
                if (c != '~' || length <= 2)
                {
                    bool canOpen = AsteriskFlanks(text, i - 1, end) && (c != '_' || EmphasisBoundary(text, i - 1));
                    bool canClose = AsteriskFlanks(text, end, i - 1) && (c != '_' || EmphasisBoundary(text, end));
                    int close = i;
                    var key = (c, canOpen, length % 3);
                    int limit = bottom.GetValueOrDefault(key);
                    for (int k = openings.Count - 1; canClose && k >= 0 && close < end; k--)
                    {
                        var open = openings[k];
                        if (open.End <= limit) break;
                        if (open.Marker != c) continue;
                        if (c == '~')
                        {
                            if (open.Length != length) continue;
                        }
                        // 양쪽 역할을 할 수 있는 별표와 밑줄에는 GFM의 3의 배수 규칙을 적용한다.
                    else if ((open.CanClose || canOpen) && (open.Length + length) % 3 == 0 && open.Length % 3 != 0)
                            continue;

                        // 같은 두 묶음에서 겹치는 굵게·기울임은 한 번에 적용한다.
                        int width = Math.Min(open.Remaining, end - close);
                        var mark = c == '~' ? Mark.Strike : width == 1 ? Mark.Italic :
                            width % 2 == 0 ? Mark.Bold : Mark.Bold | Mark.Italic;
                        pairs.Add(open.End - width, new(close, width, mark));
                        close += width;
                        // 안쪽에서 짝을 찾지 못한 기호는 바깥 서식과 교차할 수 없다.
                        openings.RemoveRange(k, openings.Count - k);
                        if (open.Remaining > width)
                            openings.Add(open with { End = open.End - width, Remaining = open.Remaining - width });
                    }
                    if (canClose && close < end) bottom[key] = i;
                    if (canOpen && close < end) openings.Add(new(c, end, end - close, length, canClose));
                }
                i = FindDelimiter(end, null);
            }
            return pairs;
        }

        // 같은 길이의 백틱 묶음만 짝을 짓는다. 역슬래시도 코드 안에서는 문자다.
        // 길이가 전부 다른 묶음에서 매번 문단 끝까지 다시 찾지 않도록 첫 실패 때만
        // 남은 묶음의 길이별 마지막 위치를 기록한다.
        private Dictionary<int, int>? lastTicks;

        public int FindCodeClose(int start, int width)
        {
            if (lastTicks != null && lastTicks.GetValueOrDefault(width) < start) return -1;
            for (int i = text.IndexOf('`', start); i >= 0;)
            {
                int end = i + 1;
                while (end < text.Length && text[end] == '`') end++;
                if (end - i == width) return i;
                i = text.IndexOf('`', end);
            }
            if (lastTicks == null)
            {
                lastTicks = [];
                for (int i = text.LastIndexOf('`'); i >= 0;)
                {
                    int end = i + 1;
                    while (i >= 0 && text[i] == '`') i--;
                    lastTicks.TryAdd(end - i - 1, i + 1);
                    if (i >= 0) i = text.LastIndexOf('`', i);
                }
            }
            return -1;
        }

        private Dictionary<int, Destination>? destinations;

        public Destination? DestinationAt(int start)
        {
            if (text[start] == '!' && (start + 1 == text.Length || text[start + 1] != '[')) return null;
            destinations ??= MatchDestinations();
            return destinations.TryGetValue(start, out var found) ? found : null;
        }

        // 닫는 대괄호마다 가장 가까운 여는 기호 하나를 소모한다. 목적지가 없으면 두 기호는
        // 문구의 일부다. 강조 범위와 표시 글자를 읽을 때도 같은 짝을 사용한다.
        private Dictionary<int, Destination> MatchDestinations()
        {
            var matches = new Dictionary<int, Destination>();
            var openings = new Stack<int>();
            int lastLink = -1;
            for (int i = 0; i < text.Length; i++)
            {
                int end = LiteralEnd(i);
                if (end > i)
                {
                    if (text.AsSpan(i, end - i).ContainsAny('\r', '\n')) openings.Clear();
                    i = end - 1;
                    continue;
                }
                if (references == null && text[i] is '\r' or '\n') openings.Clear();
                else if (text[i] == '!' && i + 1 < text.Length && text[i + 1] == '[') openings.Push(i++);
                else if (text[i] == '[') openings.Push(i);
                else if (text[i] == ']' && openings.TryPop(out int start))
                {
                    // 안쪽 링크가 성립하면 그보다 먼저 열린 링크는 무효다. 이미지는 양쪽 모두 허용한다.
                    bool image = text[start] == '!';
                    if (!image && start < lastLink) continue;
                    // 본문에서 빈 문구는 편집할 수 있게 원문으로 두되, 대체 텍스트에는 남기지 않는다.
                    if (!image && i == start + 1 && !inAlt) continue;
                    var match = references != null && text.AsSpan(start, i - start).ContainsAny('\r', '\n')
                        ? null : ReadDestination(text, i);
                    match ??= ReadReference(text, start, i, references);
                    if (match is not { } destination) continue;
                    matches.Add(start, destination);
                    if (!image) lastLink = start;
                    i = destination.End - 1;
                }
            }
            return matches;
        }

        // 이스케이프, 자동 링크, 이미지 태그, 코드 안의 기호는 대괄호나 강조를 닫지 않는다.
        private int LiteralEnd(int start)
        {
            if (EscapedPunctuation(text, start)) return start + 2;
            if (text[start] == '<')
            {
                if (CommentEnd(start) is int commentEnd) return commentEnd;
                if (AutoLinkAt(text, start) is { } auto) return start + auto.SourceLength + 2;
                if (ReadImageTag(text, start, out int length) != null) return start + length;
            }
            if (text[start] != '`') return start;
            int ticks = 1;
            while (start + ticks < text.Length && text[start + ticks] == '`') ticks++;
            int close = FindCodeClose(start + ticks, ticks);
            return (close >= 0 ? close : start) + ticks;
        }

        // token이 없으면 보호된 구간 밖의 다음 강조 기호를 찾는다.
        public int FindDelimiter(int start, string? token)
        {
            for (int j = start; j < text.Length; j++)
            {
                // 표시 글자나 태그는 줄 끝에서 멈추고 목적지·제목은 통째로 건너뛴다.
                if (token != null && text[j] is '\r' or '\n') return token == "\n" ? j : -1;
                // 주소 속 기호는 바깥 서식을 닫지 않는다. 주소 바로 뒤의 닫는 기호는 남겨 둔다.
                if (!inAlt && token is null or "\n" && PlainUrl.At(text, j, text.Length, source: true) is { } url)
                {
                    j = url.End - 1;
                    continue;
                }
                int end = LiteralEnd(j);
                if (end > j)
                {
                    if (token is not (null or "\n") && text.AsSpan(j, end - j).ContainsAny('\r', '\n')) return -1;
                    j = end - 1;
                    continue;
                }
                // 링크와 이미지의 문구나 제목 안에 있는 기호는 바깥 서식을 닫지 않는다.
                if (text[j] is '[' or '!' && DestinationAt(j) is { } link)
                {
                    j = link.End - 1;
                    continue;
                }
                if (token == null)
                {
                    if (text[j] is '*' or '_' or '~') return j;
                    if (text[j] == '<' && !inAlt && MarkTag.Match(text, j) is { Success: true } tag && !tag.Groups["closing"].Success)
                    {
                        string closeTag = $"</{tag.Groups["name"].Value}>";
                        int close = FindDelimiter(j + tag.Length, closeTag);
                        if (close >= 0) j = close + closeTag.Length - 1;
                    }
                }
                else if (text.AsSpan(j).StartsWith(token, StringComparison.Ordinal)) return j;
            }
            return -1;
        }
    }
}
