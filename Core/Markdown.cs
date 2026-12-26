using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Oonmo;

public static partial class Markdown
{
    private const string ListMarker =
        @"(?:(?<bullet>[-*+])|(?<number>\d{1,9})[.)])(?<gap>[ \t]+|$)(?:\[(?<task>[ xX])\](?:[ \t]+|$))?";
    private static readonly Regex Prefix = new(
        @"^ {0,3}(?:(?<title>#{1,6})(?:[ \t]+|$)|(?<quote>>)[ \t]?|" + ListMarker + ")");
    private static readonly Regex ListPrefix = new(@"^(?<indent>[ \t]*)" + ListMarker);
    private static readonly Regex LastListMarker = new(ListMarker + @"\z");
    // 백틱 펜스의 정보 문자열에는 백틱이 올 수 없다. 한 줄에서 닫힌 인라인 코드와 구별한다.
    private static readonly Regex Fence = new(@"^ {0,3}(`{3,}(?=[^`]*$)|~{3,})(.*)$");
    private static readonly Regex ClosingHashes = new(@"(?<![^ \t])#+[ \t]*$");
    private static readonly Regex Rule = new(
        @"^ {0,3}(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$");
    private static readonly Regex Underline = new(@"^(?:=+|(?:\|[ \t]*)?:?-[-:| \t]*)$");
    private const string OptionalTitle =
        """(?<title>[ \t]+(?:"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])*'|\((?:\\.|[^()\\\r\n])*\)))?""";
    private static readonly Regex ImageSyntax = new(
        """\G!\[(?<alt>(?:\\.|[^\[\]\\]|\[(?:\\.|[^\[\]\\])*\])*)\]\([ \t]*""" +
        """(?:<(?<path>[^<>]*)>|(?<path>(?:\\.|[^\s()\\]|\([^()]*\))+)|(?=\)))""" +
        OptionalTitle + @"[ \t]*\)");
    private static readonly Regex LinkDestination = new(
        @"\G\]\([ \t]*(?:(?<angled><(?<url>[^<>\r\n]+)>)|(?<url>(?:\\.|[^\s()\\<>]|\([^()\r\n]*\))+))" +
        OptionalTitle + @"[ \t]*\)");
    private const string Escapable = @"\`*_~[]#>-+.!()|<&:=";

    private static readonly Regex BreakTag = new(@"\G<br[ \t]*/?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MarkTag = new(@"\G<(?<closing>/)?(?<name>strong|em|del)>");
    // 글자로 입력한 태그와 문자 참조는 GitHub가 HTML로 소비하지 않도록 시작 문자만 보호한다.
    // 비교식과 URL의 쿼리 문자열은 그대로 둔다. 편집기가 만드는 태그·엔티티는 이 경로를 지나지 않는다.
    private const string CharacterReference = @"&(?:[A-Za-z][A-Za-z0-9]{1,31}|#[0-9]{1,7}|#[xX][A-Fa-f0-9]{1,6});";
    private static readonly Regex LiteralHtml = new(
        @"\G(?:<(?:/?[A-Za-z][A-Za-z0-9-]*(?=[ \t/>])|[!?])|" + CharacterReference + ")");
    private static readonly Regex LinkReference = new(CharacterReference);
    private static readonly Regex Lines = new(@"([^\r\n]*)(\r\n|\n|\r|$)");
    private static readonly Regex LineEnding = new(@"\r\n|\n|\r");
    internal static string FirstNewLine(string text, string fallback = "\n") =>
        LineEnding.Match(text) is { Success: true } match ? match.Value : fallback;
    private const string SpaceEntity = "&nbsp;";

    internal static bool EscapesLiteral(string text, int i) =>
        text[i] is '<' or '&' && (LiteralHtml.IsMatch(text, i) || AutoLinkAt(text, i) != null);

    // LinkReference가 자릿수와 진법을 검사한다. GFM에서는 0과 유효하지 않은 코드 포인트를 대체한다.
    private static string DecodeReference(Match match)
    {
        var value = match.ValueSpan;
        if (value[1] != '#') return HtmlEntities.Lookup(match.Value) ?? match.Value;
        bool hex = value[2] is 'x' or 'X';
        int code = int.Parse(value[(hex ? 3 : 2)..^1], hex ? NumberStyles.HexNumber : NumberStyles.None,
            CultureInfo.InvariantCulture);
        return code != 0 && Rune.TryCreate(code, out var rune) ? rune.ToString() : "\uFFFD";
    }

    // 마크다운의 링크 목적지에서만 문자 참조를 한 번 푼다. 표시 글자만 바꾸면 원래 표기를 쓴다.
    private static LinkTarget ReadLinkTarget(string raw, string? title = null, bool angled = false, bool autoLink = false)
    {
        string url = raw.Contains('&') ? LinkReference.Replace(raw, DecodeReference) : raw;
        return new(url, title, angled, autoLink, url == raw ? null : raw);
    }

    // Ctrl+K로 입력한 주소에서 문자 참조로 읽힐 &만 보호한다. 쿼리 구분자와 미등록 이름은 유지한다.
    private static string WriteLinkUrl(LinkTarget target)
    {
        if (target.SourceUrl != null) return target.SourceUrl;
        if (!target.Url.Contains('&')) return target.Url;
        return LinkReference.Replace(target.Url, m =>
            DecodeReference(m) == m.Value ? m.Value : "&amp;" + m.Value[1..]);
    }

    // 꺾쇠 안에서는 문장 부호도 주소에 포함되므로 평문 URL의 끝을 추정하지 않는다.
    internal static LinkTarget? AutoLinkAt(string text, int start)
    {
        if (!text.AsSpan(start).StartsWith("<http", StringComparison.OrdinalIgnoreCase)) return null;
        int end = text.AsSpan(start + 1).IndexOfAny('<', '>');
        if (end < 0 || text[start + 1 + end] != '>') return null;
        var target = ReadLinkTarget(text.Substring(start + 1, end), autoLink: true);
        return PlainUrl.WebAddress(target.Url) != null ? target : null;
    }

    private static int Columns(ReadOnlySpan<char> spaces, int column = 0)
    {
        foreach (char c in spaces) column += c == '\t' ? 4 - column % 4 : 1;
        return column;
    }

    // 닫는 펜스도 세 칸까지만 들여쓸 수 있다. 탭 폭은 목록·인용 기호를 포함한 원래 열에서 센다.
    private static bool ClosesFence(ReadOnlySpan<char> line, string marker, ReadOnlySpan<char> margin = default)
    {
        var content = line.TrimStart(" \t");
        if (content.Length < marker.Length || content[0] != marker[0]) return false;
        var indent = line[..(line.Length - content.Length)];
        int column = Columns(margin);
        if (Columns(indent, column) - column > 3) return false;
        content = content.TrimEnd(" \t");
        return content.Length >= marker.Length && !content.ContainsAnyExcept(marker[0]);
    }

    // 자식 목록의 기준은 부모의 본문 시작 열이다. 체크박스는 본문에 속한다.
    private static int ContentColumn(Match marker, int start, out bool excess, bool markerOnly = false)
    {
        var gap = marker.Groups["gap"];
        var indent = marker.Groups["indent"];
        int end = Columns(indent.ValueSpan, start) + gap.Index - indent.Length;
        // 글머리만 있는 줄의 후행 공백은 다음 줄에 필요한 들여쓰기를 늘리지 않는다.
        int padding = markerOnly ? 1 : Columns(gap.ValueSpan, end) - end;
        // 글머리 뒤 공백이 네 칸을 넘으면 한 칸만 구분자로 쓴다.
        excess = padding > 4;
        return end - start + (padding is >= 1 and <= 4 ? padding : 1);
    }

    private static int ListIndentLength(ReadOnlySpan<char> line, int width, out int indent, int column = 0)
    {
        int cut = 0;
        indent = 0;
        while (indent < width && cut < line.Length && line[cut] is ' ' or '\t')
            indent += line[cut++] == '\t' ? 4 - (column + indent) % 4 : 1;
        return cut;
    }

    // AI 답변의 바깥 울타리는 완전한 Mermaid 블록 하나를 붙여 넣을 때만 벗긴다.
    public static string DiagramSource(string text)
    {
        string input = text.ReplaceLineEndings("\n").Trim('\n');
        int line = input.IndexOf('\n');
        if (line < 0) return text;
        var open = Fence.Match(input[..line]);
        if (!open.Success || !open.Groups[2].Value.Trim().Equals("mermaid", StringComparison.OrdinalIgnoreCase))
            return text;
        string marker = open.Groups[1].Value;
        if (!ClosesFence(input.AsSpan(input.LastIndexOf('\n') + 1), marker)) return text;
        var doc = Read(input);
        return doc.Blocks is [{ IsMermaid: true } block] && block.Source == input ? block.Text : text;
    }

    // 바깥 기호를 제거한 뒤에도 원문과 줄 위치는 그대로 둔다.
    private sealed class InputLine(Match match)
    {
        public int Start { get; } = match.Index;
        public int? OpeningLine { get; set; }
        public string Raw { get; } = match.Groups[1].Value;
        public string Text { get; private set; } = match.Groups[1].Value;
        public string Eol { get; } = match.Groups[2].Value;
        public string Margin => Raw[..(Raw.Length - Text.Length)];
        public bool Blank => Text.AsSpan().Trim(" \t").IsEmpty;
        public bool Closes(string marker) => ClosesFence(Text, marker, Raw.AsSpan(0, Raw.Length - Text.Length));

        // 목록이나 인용이 탭의 일부만 차지하면 나머지 칸은 안쪽 블록의 들여쓰기다.
        public int MarginColumn => Columns(Raw.AsSpan(0, Raw.Length - Text.Length));
        public int RemainingSpaces { get; private set; }

        public void StripMarker(int length, bool singleSpace)
        {
            RemainingSpaces = singleSpace && Text[length - 1] == '\t' ?
                3 - Columns(Raw.AsSpan(0, Raw.Length - Text.Length + length - 1)) % 4 : 0;
            Text = Text[length..];
        }

        public bool StripIndent(int width)
        {
            int cut = ListIndentLength(Text, width - RemainingSpaces, out int indent, MarginColumn);
            if (RemainingSpaces + indent < width) return false;
            RemainingSpaces += indent - width;
            Text = Text[cut..];
            return true;
        }

        public bool Indented
        {
            get
            {
                if (Text is not [' ' or '\t', ..]) return false;
                ListIndentLength(Text, 4 - RemainingSpaces, out int indent, MarginColumn);
                return indent + RemainingSpaces >= 4;
            }
        }

        // 목록을 읽을 때 건너뛴 빈 줄에는 바깥 목록의 들여쓰기도 남아 있다.
        public string CodeText(int listIndent, bool indented = false)
        {
            int width = (listIndent > 0 && Blank ? listIndent : 0) + (indented ? 4 - RemainingSpaces : 0);
            if (width == 0 || Text.Length == 0) return Text;
            int cut = ListIndentLength(Text, width, out int indent, MarginColumn);
            return indent > width ? new string(' ', indent - width) + Text[cut..] : Text[cut..];
        }
    }

    // 직접 입력한 소스는 본문에서 실제 편집이 일어나기 전까지 다시 직렬화하지 않는다.
    public static Document ReadFile(string source) => Read(source) with { Verbatim = source };

    public static Document Read(string source) => Read(source, default);

    internal static Document ReadFragment(string source) => Read(source, default, false);

    private static Document Read(string source, ImageOffsets images, bool document = true, List<int>? fenceEnds = null)
    {
        string newline = FirstNewLine(source);
        var lines = Lines.Matches(source).Where(m => m.Length > 0).Select(m => new InputLine(m)).ToArray();
        var blocks = ImmutableList.CreateBuilder<Block>();
        string Raw(int i) => lines[i].Text;
        string Eol(int i) => lines[i].Eol;
        ImageOffsets LineOffsets(int i) => images.At(lines[i].Start + lines[i].Raw.Length - Raw(i).Length);
        int front = document ? Frontmatter.Fence(source).After : 0;
        int first = 0;
        while (first < lines.Length && (lines[first].Start < front || lines[first].Blank)) first++;
        var preamble = first == 0 ? "" : source[..(first == lines.Length ? source.Length : lines[first].Start)];
        // 단순 구분선 사이의 본문과 최상위 스칼라는 일반 마크다운으로 둔다.
        if (front != 0 && Frontmatter.From(preamble) is { Columns: 0, Error: null })
        {
            first = 0;
            preamble = "";
        }
        int consumed = first;

        void Finish(int before, int start, int last, ImmutableArray<PathStep> outer, bool markerLine = false)
        {
            int head = markerLine ? start - 1 : start;
            int firstLine = lines[head].OpeningLine ?? head;
            if (consumed < firstLine && before > 0)
                blocks[before - 1] = blocks[before - 1] with
                {
                    Eol = blocks[before - 1].Eol + string.Concat(lines[consumed..firstLine].Select(l => l.Raw + l.Eol))
                };
            int line = start;
            var continued = outer.Continued();
            // 외부에서 붙여넣은 목록은 원래 들여쓰기를 재사용하면 항목의 깊이가 바뀔 수 있다.
            // 하위 항목과 후속 문단까지 붙여넣은 위치의 경로에 맞춰 들여쓴다.
            bool pastedList = !document && outer.Any(step => step.Kind == ContainerKind.List);
            for (int j = before; j < blocks.Count; j++)
            {
                var b = blocks[j];
                int end = b.Leaf == Kind.Cell ? line + (b.Divider == null ? 0 : 1) : last;
                ImmutableArray<string> margins = pastedList || b.Leaf == Kind.Cell && b.Source == "" ? [] :
                    [.. lines[line..(end + 1)].Select(l => l.Margin)];
                // 인용의 첫 빈 줄과 별도 줄의 글머리는 첫 내용 줄의 여백으로만 보존한다.
                if (firstLine < start && j == before && !margins.IsEmpty)
                    margins = margins.SetItem(0, source[lines[firstLine].Start..lines[start].Start] + margins[0]);
                blocks[j] = b with
                {
                    Path = [.. (j == before ? outer : continued), .. b.Path],
                    Margins = margins
                };
                if (b.Leaf == Kind.Cell && b.Eol != "") line += line == start ? 2 : 1;
            }
            consumed = last + 1;
        }

        int ReadRange(int begin, int end, ImmutableArray<PathStep> outer, int listIndent = 0,
            Func<int, int>? extend = null)
        {
            if (!System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
                throw new InvalidDataException("마크다운이 너무 깊이 중첩되어 있습니다.");
            // 인용과 목록은 우선 기호나 들여쓰기가 명시된 줄까지만 읽는다.
            // 가장 안쪽의 본문이 연속 줄을 받아들이면, 같은 위치에서 멈춘 바깥
            // 컨테이너부터 그 다음 줄의 기호를 다시 읽는다. 이미 읽은 줄은 건드리지 않는다.
            int ReadChild(int start, int scanFrom, ImmutableArray<PathStep> path, int indent, Func<int, int> scan)
            {
                int Extend(int next)
                {
                    if (next == end && extend != null) end = extend(next);
                    return scan(next + 1);
                }
                return ReadRange(start, scan(scanFrom), path, indent, Extend);
            }

            int initial = blocks.Count;
            if (outer is [.., { Kind: ContainerKind.Quote }] && lines[begin].Blank)
            {
                int content = begin + 1;
                while (content < end && lines[content].Blank) content++;
                if (content < end)
                {
                    lines[content].OpeningLine = lines[begin].OpeningLine ?? begin;
                    begin = content;
                }
            }
            char previousMarker = '\0';
            for (int i = begin; i < end;)
            {
                var path = blocks.Count == initial ? outer : outer.Continued();
                // 다음 줄의 본문과 코드는 항목의 첫 블록이다. 체크박스와 자식
                // 컨테이너 앞의 빈 부모 항목은 편집 가능한 문단으로 남긴다.
                bool markerLine = i == begin && i + 1 < end && lines[i].Blank &&
                    outer is [.., { Kind: ContainerKind.Item, Done: null }] &&
                    (lines[i + 1].Indented || !Prefix.IsMatch(Raw(i + 1)) && !Rule.IsMatch(Raw(i + 1)) &&
                        (i + 2 >= end || TableHeader(Raw(i + 1), Raw(i + 2)) == null));
                if (markerLine) i++;
                int start = i, before = blocks.Count;
                if (lines[i].Blank)
                {
                    if (i == begin && (begin + 1 == end || outer is [.., { Kind: ContainerKind.Item }]))
                    {
                        blocks.Add(new(Kind.Body, Rich.Plain(""), Eol(i), Raw(i)));
                        Finish(before, i, i, path);
                    }
                    i++;
                    continue;
                }
                // 체크박스와 같은 줄은 이미 시작된 문단이다. 다음 줄부터 다시 하위 블록을 허용한다.
                bool taskLine = i == begin && outer is [.., { Done: not null }];
                bool indented = !taskLine && lines[i].Indented;
                string head = taskLine || indented ? "" : Raw(i);
                var m = Prefix.Match(head);
                if (m.Groups["quote"].Success)
                {
                    previousMarker = '\0';
                    int ScanQuote(int at)
                    {
                        while (at < end && !lines[at].Indented)
                        {
                            var q = Prefix.Match(Raw(at));
                            if (!q.Groups["quote"].Success) break;
                            lines[at].StripMarker(q.Length, singleSpace: true);
                            at++;
                        }
                        return at;
                    }
                    // 인용 기호 앞의 목록 여백은 이미 제거했으므로 빈 줄의 들여쓰기를 새로 센다.
                    i = ReadChild(start, start, [.. path, PathStep.Quote], 0, ScanQuote);
                    continue;
                }
                var list = ListPrefix.Match(head);
                if (list.Success && !Rule.IsMatch(head))
                {
                    int column = lines[i].RemainingSpaces + ContentColumn(list, lines[i].MarginColumn, out bool excess,
                        list.Length == head.Length && !list.Groups["task"].Success);
                    var number = list.Groups["number"];
                    char symbol = number.Success ? Raw(i)[number.Index + number.Length] : list.Groups["bullet"].Value[0];
                    var step = previousMarker == symbol ? new PathStep(ContainerKind.List) :
                        PathStep.ListStart(new(symbol, number.Success ? int.Parse(number.Value) : 1));
                    previousMarker = symbol;
                    var gap = list.Groups["gap"];
                    bool codeStart = excess && gap.Index + gap.Length < head.Length;
                    var task = list.Groups["task"];
                    bool isTask = !codeStart && task.Success;
                    lines[i].StripMarker(codeStart ? gap.Index + 1 : list.Length, singleSpace: codeStart);
                    bool empty = lines[i].Blank;
                    int ScanItem(int at)
                    {
                        int next = at;
                        while (next < end)
                        {
                            if (lines[next].Blank) { next++; continue; }
                            if ((empty && next > at) || !lines[next].StripIndent(column)) break;
                            at = ++next;
                            empty = false;
                        }
                        return at;
                    }
                    i = ReadChild(start, start + 1, [.. path, step, PathStep.Item(isTask ? task.Value is "x" or "X" : null)],
                        listIndent + column, ScanItem);
                    continue;
                }

                previousMarker = '\0';
                var fence = Fence.Match(head);
                Block block;
                if (indented)
                {
                    // 중간의 빈 줄만 코드에 넣고 마지막 빈 줄은 다음 블록과의 간격으로 남긴다.
                    for (int next = i + 1; next < end; next++)
                    {
                        if (lines[next].Blank) continue;
                        if (!lines[next].Indented) break;
                        i = next;
                    }
                    var body = string.Join('\n', Enumerable.Range(start, i - start + 1)
                        .Select(n => lines[n].CodeText(listIndent, indented: true)));
                    block = new(Kind.Code, Rich.Plain(body), "") { IndentedCode = true };
                }
                else if (fence.Success)
                {
                    string marker = fence.Groups[1].Value;
                    int stop = i + 1;
                    while (stop < end && !lines[stop].Closes(marker)) stop++;
                    var body = string.Join('\n', Enumerable.Range(i + 1, stop - i - 1)
                        .Select(n => lines[n].CodeText(listIndent)));
                    block = new(Kind.Code, Rich.Plain(body), "", Language: fence.Groups[2].Value.Trim())
                        { UnclosedFence = stop == end ? marker : null };
                    i = Math.Min(stop, end - 1);
                    if (stop == end) fenceEnds?.Add(lines[i].Start + lines[i].Raw.Length);
                }
                else if (!taskLine && i + 1 < end && ReadTable(Raw, Eol, end, ref i, blocks, images.Enabled ? LineOffsets : null))
                {
                    Finish(before, start, i, path);
                    i++;
                    continue;
                }
                else if (Rule.IsMatch(head)) block = new(Kind.Rule, Rich.Plain(""), "");
                else
                {
                    Kind kind = m.Groups["title"].Success ? Kind.H1 + m.Groups["title"].Length - 1 : Kind.Body;
                    int column = m.Length;
                    string text = Raw(i)[column..];
                    if (kind != Kind.Body && ClosingHashes.Match(text) is { Success: true } hashes)
                        text = text[..hashes.Index].TrimEnd(' ', '\t');
                    var map = ImmutableArray.CreateBuilder<SourceLine>();
                    var visible = new StringBuilder();
                    var ink = ImmutableArray.CreateBuilder<Ink>();
                    while (true)
                    {
                        bool more = kind == Kind.Body && i + 1 < lines.Length && !lines[i + 1].Blank &&
                            Continues(Raw(i), Raw(i + 1));
                        if (more && i + 1 == end)
                        {
                            // 기호 생략은 본문에만 허용한다. 표나 펜스는 이 경로를 거치지 않는다.
                            if (extend != null && !Interrupts(Raw(i))) end = extend(end);
                            else more = false;
                        }
                        if (more && i + 2 < end && TableHeader(Raw(i + 1), Raw(i + 2)) != null) more = false;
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
                        bool paragraph = path.IsEmpty || path[^1].Kind == ContainerKind.Item &&
                            (!path[^1].IsStart || end - begin > 1) ||
                            path[^1].Kind == ContainerKind.Quote && end - begin > 1;
                        var content = kind == Kind.Body && paragraph && part.Trim(' ', '\t') == SpaceEntity && !more && map.Count == 0
                            ? Rich.Plain("") : Parse(part, default, 0, LineOffsets(i).At(column));
                        if (more && content.Text.EndsWith('\n'))
                        {
                            content = content.Slice(0, content.Length - 1);
                            hard = true;
                        }
                        if (more || map.Count > 0) map.Add(new(visible.Length, content.Length, Raw(i), more ? Eol(i) : ""));
                        visible.Append(content.Text);
                        ink.AddRange(content.Styles);
                        if (!more) break;
                        visible.Append(hard ? '\n' : ' ');
                        ink.Add(default);
                        text = Raw(++i).TrimStart(' ', '\t');
                        column = Raw(i).Length - text.Length;
                    }
                    block = new(kind, new Rich(visible.ToString(), ink.ToImmutable()), "") { Lines = map.ToImmutable() };
                }
                string inner = string.Concat(Enumerable.Range(start, i - start).Select(n => Raw(n) + Eol(n))) + Raw(i);
                blocks.Add(block with { Source = inner, Eol = Eol(i) });
                Finish(before, start, i, path, markerLine);
                i++;
            }
            if (blocks.Count == initial)
            {
                blocks.Add(new(Kind.Body, Rich.Plain(""), Eol(begin), ""));
                Finish(initial, begin, begin, outer);
            }
            return end;
        }

        if (first < lines.Length) ReadRange(first, lines.Length, []);
        if (blocks.Count == 0) blocks.Add(new(Kind.Body, Rich.Plain(""), "", ""));
        else if (consumed < lines.Length)
            blocks[^1] = blocks[^1] with { Eol = blocks[^1].Eol + string.Concat(lines[consumed..].Select(l => l.Raw + l.Eol)) };
        return WithOriginalPrefixes(new(blocks.ToImmutable(), newline, preamble));
    }

    // GFM에서 한 줄짜리 img 태그는 표를 끝내지만 이미 시작된 문단은 끊지 않는다.
    private static bool Interrupts(string text) =>
        Prefix.IsMatch(text) || Fence.IsMatch(text) || Rule.IsMatch(text) ||
        TableBoundary.IsMatch(text) && !IsImageLine(text);

    // 네 칸 들여쓰기는 문단을 끊지 않는다. 표처럼 보이는 내용도 문단 안에서는 그대로 이어진다.
    private static bool Continues(string current, string next) => !Interrupts(next) &&
        !StartsWithPipe(current) && !StartsWithPipe(next);

    private static bool StartsWithPipe(string line) =>
        line.AsSpan(0, Math.Min(line.Length, 4)).TrimStart(' ') is ['|', ..];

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

    // **+**로 **다음**처럼 앞의 별표가 닫히지 않으면 뒤의 강조부터 짝을 짓는다.
    private static Dictionary<int, (int Close, int Width)> MatchAsterisks(string text, int start)
    {
        var pairs = new Dictionary<int, (int Close, int Width)>();
        var openings = new List<(int End, int Remaining, int Length, bool CanClose)>();
        for (int i = start; i >= 0;)
        {
            int end = i + 1;
            while (end < text.Length && text[end] == '*') end++;
            bool canOpen = AsteriskFlanks(text, i - 1, end);
            bool canClose = AsteriskFlanks(text, end, i - 1);
            int close = i;
            for (int k = openings.Count - 1; canClose && k >= 0 && close < end; k--)
            {
                var open = openings[k];
                // 양쪽 역할이 가능한 묶음에는 GFM의 3의 배수 규칙을 적용한다.
                if ((open.CanClose || canOpen) && (open.Length + end - i) % 3 == 0 && open.Length % 3 != 0)
                    continue;
                int width = Math.Min(open.Remaining, end - close);
                pairs.Add(open.End - width, (close, width));
                close += width;
                openings.RemoveRange(k, openings.Count - k);
                if (open.Remaining > width)
                    openings.Add((open.End - width, open.Remaining - width, open.Length, open.CanClose));
            }
            if (canOpen && close < end) openings.Add((end, end - close, end - i, canClose));
            i = FindDelimiter(text, end, "*");
        }
        return pairs;
    }

    public static Rich Parse(string text, Ink parent = default, int depth = 0) => Parse(text, parent, depth, default);

    private static Rich Parse(string text, Ink parent, int depth, ImageOffsets images)
    {
        // 서식이나 링크가 공백 사이에서 열리고 닫힐 수 있으므로 표시할 글자를 모두 읽고 판단한다.
        // 원문에 직접 들어 있던 줄 바꿈 방지 공백과 코드 안의 글자는 변환 대상에서 뺀다.
        List<int>? entities = text.Contains(SpaceEntity, StringComparison.Ordinal) ? [] : null;
        var result = ParseInline(text, parent, depth, entities, 0, images);
        if (parent.Link == null && text.Contains(@"\&", StringComparison.Ordinal))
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

    // 문자 참조와 경계를 나누려고 저장한 링크는 다시 평문으로 편집한다.
    // 표시 범위와 목적지가 자동 인식 결과와 정확히 같을 때만 서식을 걷어 낸다.
    private static Rich RestorePlainUrls(Rich rich)
    {
        ImmutableArray<Ink>.Builder? styles = null;
        foreach (var (start, end, ink) in rich.Runs())
        {
            if (ink.Target is not { Title: null } target || ink.Has(Mark.Code) ||
                !target.AutoLink && !rich.Text.AsSpan(start).StartsWith("www.")) continue;
            var plain = ink with { Target = null };
            int limit = end;
            while (limit < rich.Length && !char.IsWhiteSpace(rich.Text[limit]) && rich.Styles[limit] == plain) limit++;
            if (limit == end || PlainUrl.At(rich.Text, start, limit) is not { TrailingReference: true } url ||
                url.End != end || url.Address != target.Url || PlainUrl.WebAddress(url.Address) == null) continue;
            styles ??= rich.Styles.ToBuilder();
            for (int i = start; i < end; i++) styles[i] = plain;
        }
        return styles == null ? rich : rich with { Styles = styles.ToImmutable() };
    }

    // 짝이 없는 서식 기호는 문자 그대로 두고 인라인 코드 안의 서식은 해석하지 않는다.
    private static Rich ParseInline(string text, Ink parent, int depth, List<int>? entities, int offset,
        ImageOffsets images)
    {
        if (depth > 12 || parent.Has(Mark.Code)) return Rich.Plain(text, parent);
        var value = new StringBuilder();
        var styles = ImmutableArray.CreateBuilder<Ink>();
        Dictionary<int, (int Close, int Width)>? asterisks = null;
        void Add(Rich r) { value.Append(r.Text); styles.AddRange(r.Styles); }
        void Nested(int start, string body, Ink ink) =>
            Add(ParseInline(body, ink, depth + 1, entities, offset + value.Length, images.At(start)));
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (parent.Link == null && PlainUrl.At(text, i, text.Length, source: true) is { } url)
            {
                value.Append(text, i, url.LiteralEnd - i);
                while (i < url.LiteralEnd) { styles.Add(parent); i++; }
                continue;
            }
            if (c == '\\' && i + 1 < text.Length && Escapable.Contains(text[i + 1]))
                c = text[++i];
            else if (c == '<' && parent.Link == null && AutoLinkAt(text, i) is { } auto)
            {
                Add(Rich.Plain(auto.Url, parent with { Target = auto }));
                i += auto.SourceLength + 2;
                continue;
            }
            else if (c == '<' && BreakTag.Match(text, i) is { Success: true } tag)
            {
                c = '\n';
                i += tag.Length - 1;
            }
            else if (c == '<' && MarkTag.Match(text, i) is { Success: true } open && !open.Groups["closing"].Success)
            {
                string name = open.Groups["name"].Value;
                string close = $"</{name}>";
                int start = i + open.Length;
                int end = FindDelimiter(text, start, close);
                if (end >= start)
                {
                    var mark = name switch { "strong" => Mark.Bold, "em" => Mark.Italic, _ => Mark.Strike };
                    Nested(start, text[start..end], parent.Set(mark, true));
                    i = end + close.Length;
                    continue;
                }
            }
            else if (c == '&' && text.AsSpan(i).StartsWith(TabEntity))
            {
                c = '\t';
                i += TabEntity.Length - 1;
            }
            else if (c == '&' && text.AsSpan(i).StartsWith(SpaceEntity))
            {
                entities?.Add(offset + value.Length);
                c = '\u00a0';
                i += SpaceEntity.Length - 1;
            }
            else if (c == '<' && ReadImageTag(text, i, out int length, images) is { } htmlImage)
            {
                Add(htmlImage.AsRich(parent));
                i += length;
                continue;
            }
            else if (c == '!' && ImageSyntax.Match(text, i) is { Success: true } image)
            {
                string alt = Regex.Replace(image.Groups["alt"].Value, @"\\([\\\[\]*_`~<&])", "$1");
                images.Add(image.Groups["path"]);
                Add(new DocumentImage(alt, image.Groups["path"].Value)
                    { Title = image.Groups["title"].Value }.AsRich(parent));
                i += image.Length;
                continue;
            }
            else if (c == '[' && LinkAt(text, i) is { } link)
            {
                var title = link.Groups["title"];
                var target = ReadLinkTarget(link.Groups["url"].Value, title.Success ? title.Value : null,
                    title.Success && link.Groups["angled"].Success);
                Nested(i + 1, text[(i + 1)..link.Index], parent with { Target = target });
                i = link.Index + link.Length;
                continue;
            }
            else if (c == '*')
            {
                asterisks ??= MatchAsterisks(text, i);
                if (asterisks.TryGetValue(i, out var pair))
                {
                    var mark = pair.Width == 1 ? Mark.Italic : pair.Width % 2 == 0 ? Mark.Bold : Mark.Bold | Mark.Italic;
                    int start = i + pair.Width;
                    Nested(start, text[start..pair.Close], parent.Set(mark, true));
                    i = pair.Close + pair.Width;
                    continue;
                }
            }
            else if (c is '_' or '~' or '`')
            {
                int n = 1;
                while (i + n < text.Length && text[i + n] == c) n++;
                if (c == '_' && !EmphasisBoundary(text, i - 1))
                {
                    // 두 번째 밑줄부터 다시 여는 기호로 해석하지 않도록 묶음 전체를 넘긴다.
                    value.Append('_', n);
                    for (int k = 0; k < n; k++) styles.Add(parent);
                    i += n;
                    continue;
                }
                int width = c == '`' ? n : Math.Min(n, c == '~' ? 2 : 3);
                if (c == '~' && width < 2) width = 0;
                bool found = false;
                for (; width > 0; width--)
                {
                    if ((c == '~' || c == '`') && width != n) break;
                    int start = i + width;
                    if (start >= text.Length || (c != '`' && char.IsWhiteSpace(text[start]))) break;
                    int end = FindDelimiter(text, start, text.Substring(i, width));
                    if (end <= start) continue;
                    var flag = c == '`' ? Mark.Code : c == '~' ? Mark.Strike :
                        width == 3 ? Mark.Bold | Mark.Italic : width == 2 ? Mark.Bold : Mark.Italic;
                    string body = text[start..end];
                    if (flag == Mark.Code && HasCodePadding(body))
                        body = body[1..^1];
                    Nested(start, body, parent.Set(flag, true));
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

    // GFM은 일반 공백(U+0020)만으로 된 코드가 아니면 양끝의 일반 공백을 한 칸씩 걷어 낸다.
    // 탭이나 줄 바꿈 방지 공백도 코드 내용이므로 읽기와 쓰기에 같은 기준을 적용한다.
    private static bool HasCodePadding(string text) =>
        text.StartsWith(' ') && text.EndsWith(' ') && !text.AsSpan().Trim(' ').IsEmpty;

    // 인라인 코드 안에서는 역슬래시도 문자 그대로 읽고, 길이가 같은 백틱 묶음만 짝으로 인정한다.
    private static int FindCodeClose(string text, int start, int width)
    {
        for (int i = text.IndexOf('`', start); i >= 0;)
        {
            int end = i + 1;
            while (end < text.Length && text[end] == '`') end++;
            if (end - i == width) return i;
            i = text.IndexOf('`', end);
        }
        return -1;
    }

    private static Match? LinkAt(string text, int start)
    {
        if (start > 0 && text[start - 1] == '!' && (start == 1 || text[start - 2] != '\\')) return null;
        // 표시 글자 안의 이스케이프된 대괄호와 인라인 코드 안의 대괄호는 건너뛴다.
        int end = FindDelimiter(text, start + 1, "]");
        if (end <= start + 1) return null;
        var link = LinkDestination.Match(text, end);
        return link.Success ? link : null;
    }

    private static int FindDelimiter(string text, int start, string token)
    {
        if (token[0] == '`') return FindCodeClose(text, start, token.Length);
        for (int j = start; j < text.Length; j++)
        {
            // 주소 속 기호는 바깥 서식을 닫지 않는다. 주소 바로 뒤의 닫는 기호는 남겨 둔다.
            if (token[0] is '*' or '_' or '~' && PlainUrl.At(text, j, text.Length, source: true) is { } url)
            {
                j = url.End - 1;
                continue;
            }
            // 역슬래시 두 개는 문자 하나이므로 그 뒤의 닫는 기호는 유효하다.
            if (text[j] == '\\' && j + 1 < text.Length && Escapable.Contains(text[j + 1]))
            {
                j++;
                continue;
            }
            if (text[j] == '<' && AutoLinkAt(text, j) is { } auto)
            {
                j += auto.SourceLength + 1;
                continue;
            }
            // 이미지 안의 대괄호나 별표는 바깥 링크와 서식을 닫지 않는다.
            if (text[j] == '<' && ReadImageTag(text, j, out int length) != null)
            {
                j += length - 1;
                continue;
            }
            if (text[j] == '!' && ImageSyntax.Match(text, j) is { Success: true } image)
            {
                j += image.Length - 1;
                continue;
            }
            // 링크의 표시 글자나 제목 안에 있는 기호는 바깥 서식을 닫지 않는다.
            if (token[0] != ']' && text[j] == '[' && LinkAt(text, j) is { } link)
            {
                j = link.Index + link.Length - 1;
                continue;
            }
            if (text[j] == '`')
            {
                int ticks = 1;
                while (j + ticks < text.Length && text[j + ticks] == '`') ticks++;
                // 코드에 들어 있는 별표나 닫는 태그가 바깥 서식을 끝내지 않도록 건너뛴다.
                int close = FindCodeClose(text, j + ticks, ticks);
                j = (close >= 0 ? close : j) + ticks - 1;
                continue;
            }
            if (text[j] != token[0] || !text.AsSpan(j).StartsWith(token, StringComparison.Ordinal)) continue;
            if (token[0] is '<' or ']' or '*') return j;
            int end = j + token.Length;
            if (token[0] == '_')
            {
                int runEnd = end;
                while (runEnd < text.Length && text[runEnd] == '_') runEnd++;
                if (char.IsWhiteSpace(text[j - 1]) || !EmphasisBoundary(text, runEnd))
                {
                    j = runEnd - 1;
                    continue;
                }
            }
            if (char.IsWhiteSpace(text[j - 1])) continue;
            if (token.Length == 1 && end < text.Length && text[end] == token[0]) { j++; continue; }
            if (token.Length == 2 && end < text.Length && text[end] == token[0] &&
                text.AsSpan(start, j - start).Contains(token[0])) return j + 1;
            return j;
        }
        return -1;
    }

    // 첫 줄에는 새 항목의 기호를, 그 뒤에는 같은 폭의 들여쓰기를 쓴다.
    private static (string First, string Following) Prefixes(Block b, int? levels = null, List<int>? widths = null)
    {
        var first = new StringBuilder();
        var rest = new StringBuilder();
        int item = 0;
        for (int d = 0; d < (levels ?? b.Path.Length); d++)
        {
            var step = b.Path[d];
            if (step.Kind == ContainerKind.Quote)
            {
                first.Append("> ");
                rest.Append("> ");
            }
            if (step.Kind != ContainerKind.Item) continue;
            var marker = b.Markers[item++];
            string text = marker.Ordered ? $"{marker.Number}{marker.Symbol} " : $"{marker.Symbol} ";
            int width = (!step.IsStart || levels != null) && widths != null ? widths[item - 1] : text.Length;
            rest.Append(' ', width);
            if (!step.IsStart) first.Append(' ', width);
            else
            {
                first.Append(text);
                if (step.Done is bool done) first.Append(done ? "[x] " : "[ ] ");
            }
        }
        return (first.ToString(), rest.ToString());
    }

    internal static (string Source, ImmutableArray<string> Margins) SplitLegacySource(string source, Kind kind)
    {
        var margins = ImmutableArray.CreateBuilder<string>();
        string inner = Lines.Replace(source, line =>
        {
            string text = line.Groups[1].Value;
            int length = kind == Kind.Quote ? Prefix.Match(text).Length :
                margins.Count == 0 ? ListPrefix.Match(text).Length : text.Length - text.TrimStart(' ', '\t').Length;
            margins.Add(text[..length]);
            return line.Value[length..];
        });
        return (inner, margins.ToImmutable());
    }

    internal static Document WithOriginalPrefixes(Document doc)
    {
        var blocks = doc.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.Path.IsEmpty) continue;
            blocks[i] = b with
            {
                OriginalPrefix = Prefixes(b).First,
                OriginalTightStart = i > 0 && blocks[i - 1].Eol is "\n" or "\r\n" or "\r" &&
                    NeedsListGap(blocks[i - 1], b)
            };
        }
        return new(blocks.ToImmutable(), doc.NewLine, doc.Preamble);
    }

    // 같은 번호를 반복한 원문도 목록이 나뉘면 새 첫 항목에는 실제 번호를 써야 한다.
    private static bool StartNumberChanged(Block b, ItemMarker current, Match marker) =>
        b.Path[current.Level - 1].IsStart && marker.Groups["number"] is { Success: true } number &&
        int.Parse(number.Value) != current.Number;

    // 보존한 글머리의 공백 폭은 새로 추가한 문단과 표 행에도 적용한다.
    private static bool MeasureItems(Block b, string prefix, List<int> widths)
    {
        // 빈 인용 줄을 지나 글머리가 있는 줄에서 폭을 잰다. 글머리만 있으면 뒤 공백은 제외한다.
        if (prefix.AsSpan().ContainsAny('\r', '\n'))
        {
            foreach (Match line in Lines.Matches(prefix))
            {
                if (line.Groups[1].ValueSpan.Trim(" \t>").IsEmpty) continue;
                prefix = line.Groups[1].Value;
                if (line.Groups[2].Length != 0) prefix = prefix.TrimEnd(' ', '\t');
                break;
            }
        }
        bool sameStart = true;
        int cursor = 0, item = 0;
        foreach (var step in b.Path)
        {
            if (step.Kind == ContainerKind.Quote)
            {
                int at = prefix.IndexOf('>', cursor);
                if (at >= 0)
                {
                    cursor = at + 1;
                    if (cursor < prefix.Length && prefix[cursor] is ' ' or '\t') cursor++;
                }
            }
            if (step.Kind != ContainerKind.Item) continue;
            if (step.IsStart)
            {
                var marker = ListPrefix.Match(prefix[cursor..]);
                // 인용이나 부모 글머리 뒤의 번호도 해당 깊이에서 비교한다.
                if (StartNumberChanged(b, b.Markers[item], marker)) sameStart = false;
                int width = marker.Success ? ContentColumn(marker, Columns(prefix.AsSpan(0, cursor)), out _) : 2;
                if (widths.Count == item) widths.Add(width);
                else widths[item] = width;
                cursor += marker.Length;
            }
            else cursor += ListIndentLength(prefix.AsSpan(cursor), widths[item], out _);
            item++;
        }
        return sameStart;
    }

    // 바깥 경로가 같으면 번호나 체크 상태가 바뀌어도 글머리 앞뒤의 공백을 이어받는다.
    private static string EditedItemPrefix(Block b, string canonical, string first)
    {
        if (!b.IsList || b.OriginalPrefix == null || b.Margins.IsEmpty) return first;
        var before = LastListMarker.Match(b.OriginalPrefix);
        var current = LastListMarker.Match(canonical);
        string raw = b.Margins[0];
        var original = LastListMarker.Match(raw);
        if (!before.Success || !current.Success || !original.Success) return first;

        bool sameParent = b.OriginalPrefix.AsSpan(0, before.Index).SequenceEqual(canonical.AsSpan(0, current.Index));
        // 체크만 바꿨다면 원문에 반복해서 쓴 번호와 체크박스 뒤의 공백도 그대로 둔다.
        if (sameParent && original.Groups["task"] is { Success: true } task && current.Groups["task"].Success &&
            before.Groups["number"].Value == current.Groups["number"].Value && !StartNumberChanged(b, b.Markers[^1], original))
            return raw[..task.Index] + current.Groups["task"].Value + raw[(task.Index + 1)..];

        // 항목을 이동했으면 부모의 실제 본문 폭에 맞춰 계산한 들여쓰기를 쓴다.
        string outer = sameParent ? raw[..original.Index] : first[..^current.Length];
        var gap = current.Groups["gap"];
        var padding = original.Groups["gap"].Value;
        return outer + canonical[current.Index..gap.Index] +
            (padding.Length == 0 ? " " : padding) + canonical[(gap.Index + gap.Length)..];
    }

    private static void WriteMargins(StringBuilder output, Block b, string value, List<int> widths)
    {
        bool nestedCodeSource = b.Leaf == Kind.Code && b.Source != null && b.OriginalPrefix != null;
        if (b.Path.IsEmpty && !nestedCodeSource) { output.Append(value); return; }
        var (first, rest) = Prefixes(b, widths: widths);
        string canonical = Prefixes(b).First;
        bool samePrefix = !b.Margins.IsEmpty && b.OriginalPrefix == canonical;
        bool startsItem = b.Path.Any(s => s is { Kind: ContainerKind.Item, IsStart: true });
        if (startsItem)
        {
            // 글머리 폭이 줄면 다음 형제가 자식으로 바뀐다. 본문 편집과 첫 줄 여백의 유효성을 따로 판단한다.
            if (samePrefix) samePrefix = MeasureItems(b, b.Margins[0], widths);
            if (!samePrefix)
            {
                first = EditedItemPrefix(b, canonical, first);
                MeasureItems(b, first, widths);
            }
            rest = Prefixes(b, widths: widths, levels: b.Path.Length).Following;
        }
        bool keep = b.Source != null && samePrefix;
        if (keep || startsItem && samePrefix) first = b.Margins[0];
        // 글머리로 끝나던 빈 줄에 자리 표시자를 쓸 때도 글머리 뒤에는 공백이 필요하다.
        if (b.IsList && value.Length > 0 && first is [.., not (' ' or '\t')]) first += " ";
        // 이동·붙여넣기로 여백을 다시 쓸 때 빈 줄에는 이전 목록의 들여쓰기가 없는 코드 내용만 쓴다.
        var code = !keep && nestedCodeSource ? b.Text.Split('\n') : null;
        int i = 0;
        foreach (Match line in Lines.Matches(value))
        {
            if (line.Length == 0 && i > 0) break;
            output.Append(i == 0 ? first : keep && i < b.Margins.Length ? b.Margins[i] : rest);
            // 글머리까지 합쳐 세 개가 되는 하이픈은 GFM에서 목록보다 구분선으로 먼저 해석한다.
            if (!keep && i == 0 && b.Kind == Kind.Bullet && b.Marker?.Symbol == '-' &&
                line.Groups[1].ValueSpan.TrimEnd().SequenceEqual("--"))
                output.Append('\\');
            if (code != null && i > 0 && i <= code.Length && line.Groups[1].ValueSpan.Trim(" \t").IsEmpty)
                output.Append(code[i - 1]).Append(line.Groups[2].Value);
            else output.Append(line.Value);
            i++;
        }
    }

    // 공통 경로보다 깊은 빈 인용 줄은 앞 블록을 닫기 전까지 그 인용에 속한다.
    private static int ClosingQuoteLevel(Block left, int shared, ReadOnlySpan<char> line)
    {
        int quotes = line.Count('>');
        if (quotes == 0) return 0;
        for (int i = 0; i < left.Path.Length; i++)
            if (left.Path[i].Kind == ContainerKind.Quote && --quotes == 0)
                return i >= shared ? i + 1 : 0;
        return 0;
    }

    // 목록 간격을 계산하거나 바꿀 때는 인용 안의 마지막 빈 줄 뒤부터 센다.
    internal static int OuterGapStart(Block left, int shared)
    {
        if (!left.Eol.Contains('>')) return 0;
        int start = 0;
        foreach (Match line in Lines.Matches(left.Eol))
        {
            if (line.Index == 0) continue;
            if (ClosingQuoteLevel(left, shared, line.Groups[1].ValueSpan) == 0) break;
            start = line.Groups[2].Index;
        }
        return start;
    }

    // 빈 인용 줄도 각 목록의 본문 열을 지나야 같은 인용 안에 남는다.
    // 마지막 인용 기호 뒤에는 더 안쪽 목록의 들여쓰기를 생략할 수 있다.
    private static bool MatchesSeparator(ReadOnlySpan<char> line, ReadOnlySpan<PathStep> shared, List<int> widths)
    {
        int item = 0;
        foreach (var step in shared)
        {
            if (step.Kind == ContainerKind.Item)
            {
                int width = widths[item++];
                int cut = ListIndentLength(line, width, out int indent);
                line = line[cut..];
                if (indent < width && !line.IsEmpty) return false;
            }
            else if (step.Kind == ContainerKind.Quote)
            {
                int marker = line.IndexOf('>');
                if (marker is < 0 or > 3 || line[..marker].ContainsAnyExcept(' ')) return false;
                line = line[(marker + 1)..];
                if (line is [' ' or '\t', ..]) line = line[1..];
            }
        }
        return line.Trim(" \t").IsEmpty;
    }

    // 목록과 인용이 바뀌면 원래의 들여쓰기 폭을 재사용할 수 없다. 두 코드 블록이
    // 이웃하게 된 경우에도 빈 줄만으로는 구분되지 않으므로 뒤쪽에 펜스를 쓴다.
    internal static Block ForWriting(Document doc, int index)
    {
        var b = doc.Blocks[index];
        if (!b.IndentedCode || b.Source == null) return b;
        if (b.Margins.IsEmpty || b.OriginalPrefix != (b.Path.IsEmpty ? null : Prefixes(b).First) ||
            index > 0 && b.Path.Shared() == b.Path.Length &&
            doc.Blocks[index - 1] is { IndentedCode: true, Source: not null } prev && prev.Path.Length == b.Path.Length)
            return b with { Source = null };
        return b;
    }

    // 코드 마지막의 빈 줄도 본문이다. 블록 사이의 개행을 붙이기 전에 펜스를 닫는다.
    public static Document CloseFences(Document doc)
    {
        if (doc.IsSource || !doc.Blocks.Any(b => b.Source != null && b.UnclosedFence != null)) return doc;
        var blocks = doc.Blocks.ToBuilder();
        var ends = new List<int>();
        var widths = new List<int>();
        // 원문이 남아 있으면 펜스만 끼워 넣어 혼합 개행과 다른 블록의 표기를 보존한다.
        string? raw = doc.Verbatim;
        if (raw != null) Read(raw, default, fenceEnds: ends);
        var output = new StringBuilder();
        int cursor = 0, index = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (raw != null && b.InList && !b.Margins.IsEmpty) MeasureItems(b, b.Margins[0], widths);
            if (b.Source == null || b.UnclosedFence is not { } fence) continue;
            blocks[i] = b with { Source = b.Source + doc.NewLine + fence, UnclosedFence = null };
            if (raw == null) continue;
            int end = ends[index++];
            var rest = Prefixes(b, b.Path.Length, widths).Following;
            output.Append(raw, cursor, end - cursor).Append(doc.NewLine).Append(rest).Append(fence);
            cursor = end;
        }
        return new Document(blocks.ToImmutable(), doc.NewLine, doc.Preamble)
        {
            Verbatim = raw == null ? null : output.Append(raw, cursor, raw.Length - cursor).ToString()
        };
    }

    public static string Write(Document doc) => WriteSource(CloseFences(doc));

    public static string WriteSource(Document doc)
    {
        if (doc.IsSource) return string.Concat(doc.Blocks.Select(b => b.Text + b.Eol));
        if (doc.Verbatim != null) return doc.Verbatim;
        var output = new StringBuilder(doc.Preamble);
        if (doc.Frontmatter != null && doc.Preamble[^1] is not ('\n' or '\r') &&
            (doc.Blocks.Count > 1 || doc.Blocks[0].Kind != Kind.Body || doc.Text.Length != 0))
            output.Append(doc.NewLine);
        var widths = new List<int>();
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            var block = ForWriting(doc, i);
            string value;
            if (block.Cell != null)
            {
                var row = new StringBuilder();
                WriteTableRow(row, doc, ref i);
                value = row.ToString();
            }
            else if (block.IsList && block.Leaf == Kind.Body && block.Length == 0 && i + 1 < doc.Blocks.Count &&
                doc.Blocks[i + 1].Path.Shared() == block.Path.Length && doc.Blocks[i + 1].Path.Length == block.Path.Length &&
                (block.Kind != Kind.Task || doc.Blocks[i + 1].Leaf == Kind.Body))
                value = SpaceEntity;
            else if (block.Leaf == Kind.Body && !block.IsList && (block.Kind != Kind.Quote ||
                !block.Path[^1].IsStart || i + 1 < doc.Blocks.Count && doc.Blocks[i + 1].Path.Shared() >= block.Path.Length) &&
                string.IsNullOrEmpty(block.Source) && block.Text.AsSpan().Trim(' ').IsEmpty &&
                block.Content.Styles.All(s => s.Link == null && !s.Has(Mark.Code | Mark.Strike)))
                value = i + 1 < doc.Blocks.Count || !block.Path.IsEmpty ? SpaceEntity : "";
            else value = Serialize(block, doc.NewLine);
            // 빈 체크박스 바로 아래의 ---는 GFM에서 제목 밑줄이 된다.
            if (block.Leaf == Kind.Rule && i > 0 && doc.Blocks[i - 1] is { Kind: Kind.Task, Length: 0 } task &&
                block.Path.Length == task.Path.Length && NeedsSingleBreak(task, block) &&
                !value.AsSpan().Trim().ContainsAnyExcept('-'))
                value = "***";
            bool last = i == doc.Blocks.Count - 1;
            if (!last && block.Source != null && block.UnclosedFence is { } fence)
                value += doc.NewLine + fence;
            WriteMargins(output, block, value, widths);
            var left = doc.Blocks[i];
            if (last) { output.Append(left.Eol); continue; }
            var right = doc.Blocks[i + 1];
            string gap = left.Eol.Length == 0 ? doc.NewLine : left.Eol;
            bool single = gap is "\n" or "\r\n" or "\r";
            if (NeedsSingleBreak(left, right))
            {
                // 혼합 개행 파일에서 이미 한 줄인 간격은 원래의 개행을 유지한다.
                if (!single) gap = doc.NewLine;
            }
            else if (single && NeedsParagraphGap(left, right)) gap += gap;

            // 구분용 빈 줄은 양쪽에 공통인 인용 안에 놓는다. 별개의 인용 사이에서는 완전히 비운다.
            int shared = right.Path.Shared();
            var separator = Prefixes(right, shared, widths).Following.TrimEnd();
            if (gap.Contains('>') || separator.Length > 0)
            {
                var breaks = Lines.Matches(gap);
                for (int n = 0; n < breaks.Count - 1; n++)
                {
                    var line = breaks[n];
                    if (n > 0)
                    {
                        var raw = line.Groups[1].ValueSpan;
                        int level = ClosingQuoteLevel(left, shared, raw);
                        if (level > 0)
                            output.Append(MatchesSeparator(raw, left.Path.AsSpan(0, level), widths)
                                ? raw : Prefixes(left, level, widths).Following.TrimEnd());
                        else
                            output.Append(MatchesSeparator(raw, right.Path.AsSpan(0, shared), widths) ? raw : separator);
                    }
                    output.Append(line.Groups[2].Value);
                }
            }
            else output.Append(gap);
        }
        var markdown = output.ToString();
        // 첫 구분선 아래에 '제목: 내용' 같은 문단을 추가해도 다시 열 때 속성 표로 바뀌지 않게 한다.
        if (doc.Preamble.Length == 0 && doc.Blocks[0].Kind == Kind.Rule)
        {
            int after = Frontmatter.Fence(markdown).After;
            if (after != 0 && Frontmatter.From(markdown[..after]) is { Columns: > 0 } or { Error: not null })
                return "***" + markdown[3..];
        }
        return markdown;
    }

    private static bool NeedsListGap(Block left, Block right) =>
        right.IsList && (left.Kind == Kind.Body || left.Length > 0 && right.Depth > left.Depth) &&
        (right.Marker is { Ordered: true, Number: not 1 } || right.Length == 0 && right.Kind != Kind.Task);

    // 빈 글머리와 첫 하위 블록 사이에 빈 줄을 넣으면 하위 블록이 항목 밖으로 나간다.
    internal static bool NeedsSingleBreak(Block left, Block right) =>
        left.IsList && left.Length == 0 && right.Path.Shared() >= left.Path.Length &&
        (right.Path.Length > left.Path.Length || left.Kind == Kind.Task && right.Leaf != Kind.Body);

    internal static bool NeedsParagraphGap(Block left, Block right)
    {
        // 앞 인용의 빈 줄이 이미 문단을 끝냈으면 바깥 목록을 넓힐 필요가 없다.
        if (right.Path.Shared() == right.Path.Length && OuterGapStart(left, right.Path.Length) > 0) return false;
        if (left.Leaf == Kind.Body && right is { IndentedCode: true, Source: not null } &&
            right.Path.Shared() == right.Path.Length) return true;
        if (left.Cell != null && right.Cell is { Header: false }) return false;
        if (left.Cell != null && right.Cell is { First: true }) return true;
        if (left.Cell != null || right.Cell != null)
        {
            if (left.Source == null || right.Source == null) return true;
            // 원문이 있는 표를 붙여넣어도 같은 목록·인용 안의 다음 문단이 표 행으로 읽히면 빈 줄이 필요하다.
            return right.Leaf == Kind.Body && left.Path.Length == right.Path.Length + 1 &&
                right.Path.Shared() == right.Path.Length &&
                TableBodyFields(right.Lines.IsEmpty ? right.Source : right.Lines[0].Raw) != null;
        }
        // 독립된 img 태그로 시작한 HTML 블록이 같은 컨테이너의 다음 제목이나 목록을 삼키지 않게 한다.
        if (left.IsImageParagraph && right.Path.Shared() == left.Path.Length &&
            (left.Source == null || right.Source == null) &&
            (left.Source != null ? IsImageLine(left.Source) :
                left.Content.Styles[0] is { Image.Width: not null, Link: null, Marks: Mark.Plain })) return true;
        if (NeedsListGap(left, right))
            return !right.OriginalTightStart || left.Source == null || right.Source == null ||
                right.OriginalPrefix != Prefixes(right).First;
        if (right.Leaf != Kind.Body || right.Path.Shared() < right.Path.Length)
        {
            int shared = right.Path.Shared();
            return shared < right.Path.Length && shared < left.Path.Length &&
                right.Path[shared].Kind == ContainerKind.Quote && left.Path[shared].Kind == ContainerKind.Quote;
        }
        if (left.Leaf != Kind.Body) return false;
        if (left.Source == null || right.Source == null) return true;
        return Continues(left.Lines.IsEmpty ? left.Source : left.Lines[^1].Raw,
            right.Lines.IsEmpty ? right.Source : right.Lines[0].Raw);
    }

    private static string Serialize(Block b, string nl)
    {
        if (b.Leaf == Kind.Rule)
        {
            string rule = b.Source ?? "---";
            if (!b.IsList) return rule;
            // 구분선 앞 공백은 글머리 폭을 늘리고, 같은 기호가 이어지면 줄 전체가 구분선이 된다.
            rule = rule.TrimStart(' ', '\t');
            return (b.Marker?.Symbol, rule) switch
            {
                ('-', ['-', ..]) => "***",
                ('*', ['*', ..]) => "---",
                _ => rule
            };
        }
        if (b.Source is { } source) return source;
        if (b.Leaf == Kind.Code)
        {
            // 정보 문자열에 백틱이 있으면 물결표 펜스를 쓴다. 첫 물결표가 펜스에 붙지 않게 구분한다.
            char marker = b.Language.Contains('`') ? '~' : '`';
            string fence = new(marker, Math.Max(3, LongestRun(b.Text, marker) + 1));
            string gap = b.Language.StartsWith(marker) ? " " : "";
            return fence + gap + b.Language + nl + b.Text.Replace("\n", nl) + nl + fence;
        }
        var output = new StringBuilder();
        if (b.Leaf is >= Kind.H1 and <= Kind.H6) output.Append('#', b.Leaf - Kind.H1 + 1).Append(' ');
        int start = 0;
        foreach (var line in b.Lines)
        {
            // 보존한 줄 옆을 편집하면 줄바꿈이 양 끝에 남거나 연달아 나타날 수 있다.
            // 이 경우 경계 양쪽을 한꺼번에 마크다운으로 변환한다.
            int end = line.Start + line.Length;
            if (line.Eol.Length > 0 && (end + 1 >= b.Length || char.IsWhiteSpace(b.Text[end + 1]))) continue;
            if (start < line.Start)
            {
                // 수정하지 않은 줄 앞의 원래 줄 경계를 복원한다.
                int boundary = line.Start - 1;
                if (boundary == start || char.IsWhiteSpace(b.Text[boundary - 1])) continue;
                WriteInline(output, b.Content.Slice(start, boundary - start), nl, b);
                if (b.Text[boundary] == '\n') output.Append("  ");
                output.Append(nl);
            }
            output.Append(line.Raw).Append(line.Eol);
            start = line.Start + line.Length + (line.Eol.Length > 0 ? 1 : 0);
        }
        if (start < b.Length) WriteInline(output, b.Content.Tail(start), nl, b);
        return ProtectImageBreak(b, output.ToString());
    }

    private static void WriteInline(StringBuilder output, Rich value, string nl, Block block)
    {
        var kind = block.Leaf;
        int start = 0;
        while (start < value.Length)
        {
            int end = value.Text.IndexOf('\n', start);
            if (end < 0) end = value.Length;
            string part = Inline(value.Slice(start, end - start));
            // 사용자가 쓴 마지막 # 묶음을 제목의 닫는 기호로 읽지 않도록 한다.
            if (kind is >= Kind.H1 and <= Kind.H6 && end == value.Length &&
                ClosingHashes.Match(part) is { Success: true } hashes)
                part = part.Insert(hashes.Index, "\\");
            // 강제 줄바꿈 뒤의 본문이나 목록·인용 안의 글자가 새 블록으로 해석되지 않게 한다.
            bool taskLine = output.Length == 0 && block.Kind == Kind.Task;
            if (!taskLine && kind is not (>= Kind.H1 and <= Kind.H6) && (Prefix.IsMatch(part) || Rule.IsMatch(part)))
            {
                int at = Regex.Match(part, @"^ *(?:\d+)?").Length;
                part = part.Insert(at, "\\");
            }
            // 앞줄을 제목이나 표 머리글로 바꾸는 밑줄도 보호한다. 앞줄이 보존한 원문일 수 있다.
            bool continuationLine = start > 0 || output.Length > 0 && output[^1] is '\n' or '\r';
            if ((kind == Kind.Body && part.StartsWith('|')) || (continuationLine && Underline.IsMatch(part)))
                output.Append('\\');
            output.Append(part);
            if (end == value.Length) break;
            int next = end + 1;
            while (next < value.Length && value.Text[next] == '\n') next++;
            // 같은 마크다운 블록 안에서 줄바꿈 앞뒤에 글자가 있을 때만 공백 두 칸을 쓴다.
            if (end > start && !char.IsWhiteSpace(value.Text[end - 1]) && next == end + 1 && next < value.Length &&
                kind is not (>= Kind.H1 and <= Kind.H6) && !char.IsWhiteSpace(value.Text[next]))
                output.Append("  ").Append(nl);
            else
                for (int i = end; i < next; i++) output.Append("<br>");
            start = next;
        }
    }

    private static int LongestRun(string text, char marker)
    {
        int longest = 0, length = 0;
        foreach (char c in text)
        {
            length = c == marker ? length + 1 : 0;
            longest = Math.Max(longest, length);
        }
        return longest;
    }

    // 굵게와 기울임의 가장자리 공백만 기호 바깥에 둔다. 취소선과 코드의 범위는 유지한다.
    private static Rich TrimMarkEdges(Rich rich)
    {
        if (!rich.Text.Contains(' ')) return rich;
        var styles = rich.Styles.ToBuilder();
        for (int i = 0; i < rich.Length; i++)
        {
            if (rich.Text[i] != ' ') continue;
            int start = i;
            while (i + 1 < rich.Length && rich.Text[i + 1] == ' ') i++;
            var shared = start == 0 || i + 1 == rich.Length ? Mark.Plain :
                styles[start - 1].Marks & styles[i + 1].Marks;
            for (int j = start; j <= i; j++)
                if (!styles[j].Has(Mark.Code))
                    styles[j] = styles[j] with { Marks = styles[j].Marks & (shared | Mark.Strike) };
        }
        return rich with { Styles = styles.ToImmutable() };
    }

    // 서식 경계를 넘어 연속된 공백을 센다. 줄 앞은 엔티티로 시작하고 줄 끝은 엔티티로 끝낸다.
    private static bool[]? SpaceEntities(Rich rich)
    {
        bool[]? positions = null;
        bool Space(int i) => rich.Text[i] == ' ' && !rich.Styles[i].Has(Mark.Code);
        for (int i = 0; i < rich.Length; i++)
        {
            if (!Space(i)) continue;
            int start = i;
            while (i + 1 < rich.Length && Space(i + 1)) i++;
            int first = start + 1;
            if (start == 0) first = 0;
            else if (i == rich.Length - 1) first = start + (i - start) % 2;
            if (first > i) continue;
            positions ??= new bool[rich.Length];
            for (int j = first; j <= i; j += 2) positions[j] = true;
            if (i == rich.Length - 1) positions[i] = true;
        }
        return positions;
    }

    // 서식이 교차하면 같은 서식도 여러 쌍으로 나뉜다. 각 쌍의 실제 이웃을 보고
    // 공백이나 구두점 때문에 마크다운 기호가 문자로 남는 경계만 바꾼다.
    private static void ResolveMarkers(List<string> parts, int open, int close, HashSet<int>? switches)
    {
        string marker = parts[open];
        if (marker == "[") return;
        string left = open == 0 ? "" : parts[open - 1];
        char first = parts[open + 1][0];
        char last = parts[close - 1][^1];
        string right = close == parts.Count - 1 ? "" : parts[close + 1];
        bool leftBoundary = EmphasisBoundary(left, left.Length - 1);
        bool rightBoundary = EmphasisBoundary(right, 0);

        // 기호를 구두점으로 보는 파서에서도 읽히도록 서식 안쪽은 더 넓게 보호한다.
        static bool Invalid(bool boundary, char inside) =>
            char.IsWhiteSpace(inside) || (!boundary && (char.IsPunctuation(inside) || char.IsSymbol(inside)));

        // GFM에서 _나무_~~글~~처럼 서식이 바로 교대하면 강조 기호가 본문에 남을 수 있다.
        // 바깥 서식 안에서 취소선만 켜거나 끈 경우에는 기존 마크다운 기호를 유지한다.
        bool adjacent = marker == "~~" && switches != null && (switches.Contains(open) || switches.Contains(close + 1));
        if (!adjacent && !Invalid(leftBoundary, first) && !Invalid(rightBoundary, last))
        {
            if (marker != "_" || leftBoundary && rightBoundary) return;
            // 단어 안에서는 밑줄 대신 별표를 쓸 수 있지만 굵게 기호와 붙으면 모호해진다.
            if (!left.EndsWith('*') && !right.StartsWith('*') && first != '*' && last != '*')
            {
                parts[open] = parts[close] = "*";
                return;
            }
        }
        string tag = marker switch { "**" => "strong", "_" => "em", _ => "del" };
        parts[open] = $"<{tag}>";
        parts[close] = $"</{tag}>";
    }

    // 주소 뒤의 &copy;를 \&copy;로만 쓰면 GitHub가 역슬래시까지 주소로 읽는다.
    // 저장할 때만 클릭 범위를 분리해 꺾쇠 자동 링크나 일반 링크(www.)로 쓴다.
    private static IEnumerable<(int Start, int End, Ink Style)> InlineRuns(Rich rich)
    {
        foreach (var (start, end, ink) in rich.Runs())
        {
            int cursor = start;
            if (ink.Link == null && !ink.Has(Mark.Code) && rich.Text.AsSpan(start, end - start).Contains('&'))
            {
                foreach (var url in PlainUrl.Find(rich.Text, start, end))
                {
                    if (!url.TrailingReference || PlainUrl.WebAddress(url.Address) == null) continue;
                    if (cursor < url.Start) yield return (cursor, url.Start, ink);
                    bool auto = rich.Text.AsSpan(url.Start, url.End - url.Start).SequenceEqual(url.Address);
                    yield return (url.Start, url.End, ink with { Target = new(url.Address, AutoLink: auto) });
                    cursor = url.End;
                }
            }
            if (cursor < end) yield return (cursor, end, ink);
        }
    }

    // 안쪽 서식이 시작되거나 끝나도 공통으로 이어지는 바깥쪽 서식은 닫지 않는다.
    private static string Inline(Rich rich, bool cell = false)
    {
        var spaces = cell ? null : SpaceEntities(rich);
        var output = new StringBuilder();
        var parts = new List<string>();
        var openings = new Stack<int>();
        HashSet<int>? switches = null;
        var pairs = new List<(int Open, int Close)>();
        var active = new List<(string Open, string Close)>();
        void Update(List<(string Open, string Close)> next)
        {
            int shared = 0;
            while (shared < active.Count && shared < next.Count && active[shared] == next[shared]) shared++;
            for (int i = active.Count - 1; i >= shared; i--)
            {
                pairs.Add((openings.Pop(), parts.Count));
                parts.Add(active[i].Close);
            }
            if (shared < active.Count && shared < next.Count &&
                (active[shared].Open == "~~" || next[shared].Open == "~~"))
                (switches ??= []).Add(parts.Count);
            for (int i = shared; i < next.Count; i++)
            {
                openings.Push(parts.Count);
                parts.Add(next[i].Open);
            }
            active = next;
        }
        foreach (var (a, z, ink) in InlineRuns(TrimMarkEdges(rich)))
        {
            var marks = new List<(string, string)>();
            string s = rich.Text[a..z];
            // 표시 글자와 주소가 달라졌거나 일부에만 서식이 있으면 일반 링크로 둘 다 보존한다.
            string? autoUrl = ink.Target is { AutoLink: true } auto && auto.Url == s && !ink.Has(Mark.Code)
                ? WriteLinkUrl(auto) : null;
            if (autoUrl == null && ink.Target is { } target)
            {
                // 주소 안의 괄호가 링크를 닫지 않도록 목적지를 꺾쇠로 감싼다.
                string url = WriteLinkUrl(target);
                if (target.Angled || url.IndexOfAny(['(', ')', ' ']) >= 0) url = "<" + url + ">";
                marks.Add(("[", "](" + url + target.Title + ")"));
            }
            if (ink.Has(Mark.Bold)) marks.Add(("**", "**"));
            if (ink.Has(Mark.Italic)) marks.Add(("_", "_"));
            if (ink.Has(Mark.Strike)) marks.Add(("~~", "~~"));
            Update(marks);
            output.Clear();
            if (autoUrl != null) output.Append('<').Append(autoUrl).Append('>');
            else if (ink.Image is { Width: not null } resized)
                output.Append(WriteImageTag(resized));
            else if (ink.Image is { } image)
            {
                var alt = Regex.Replace(image.Alt.ReplaceLineEndings(" "), @"[\\\[\]*_`~<&]", @"\$0");
                var path = image.Target;
                if (path.Any(char.IsWhiteSpace) || path.IndexOfAny(['(', ')']) >= 0) path = $"<{path}>";
                output.Append($"![{alt}]({path}{image.Title})");
            }
            else if (ink.Has(Mark.Code))
            {
                string ticks = new('`', LongestRun(s, '`') + 1);
                bool pad = s.StartsWith('`') || s.EndsWith('`') || HasCodePadding(s);
                output.Append(ticks).Append(pad ? " " : "").Append(s).Append(pad ? " " : "").Append(ticks);
            }
            else
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (ink.Link == null && PlainUrl.At(rich.Text, a + i, z) is { } address)
                    {
                        if (address.SplitByStyle || address.TrailingReference)
                        {
                            // 서식으로 끊기거나 열 수 없는 주소는 자동 링크의 시작만 막고 글자를 보존한다.
                            int separator = s.IndexOfAny([':', '.'], i);
                            output.Append(s, i, separator - i).Append('\\').Append(s[separator]);
                            i = separator;
                            continue;
                        }
                        output.Append(rich.Text, a + i, address.LiteralEnd - a - i);
                        i = address.LiteralEnd - a - 1;
                        continue;
                    }
                    if (!cell && c == '\t' && (a + i == 0 || a + i == rich.Length - 1))
                    {
                        output.Append(TabEntity);
                        continue;
                    }
                    if (spaces?[a + i] == true)
                    {
                        output.Append(SpaceEntity);
                        continue;
                    }
                    // 식별자 안의 밑줄 묶음은 서식을 열거나 닫을 수 없으므로 원문 그대로 쓴다.
                    if (c == '_' && !EmphasisBoundary(s, i - 1))
                    {
                        int end = i + 1;
                        while (end < s.Length && s[end] == '_') end++;
                        if (!EmphasisBoundary(s, end))
                        {
                            output.Append(s, i, end - i);
                            i = end - 1;
                            continue;
                        }
                    }
                    if (EscapesLiteral(s, i)) output.Append('\\');
                    if ("\\*`_~[]".Contains(c) ||
                        (c == '!' && i == s.Length - 1 && z < rich.Length && rich.Styles[z].Link != null && ink.Link == null))
                        output.Append('\\');
                    output.Append(c);
                }
            }
            parts.Add(output.ToString());
        }
        Update([]);
        foreach (var (open, close) in pairs) ResolveMarkers(parts, open, close, switches);
        return string.Concat(parts);
    }
}
