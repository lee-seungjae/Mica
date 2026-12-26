using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Oonmo;

public static partial class Markdown
{
    private const string ListMarker =
        @"(?:(?<bullet>[-*+])|(?<number>[0-9]{1,9})[.)])(?<gap>[ \t]+|$)(?:\[(?<task>[ xX])\](?:[ \t]+|$))?";
    private static readonly Regex Prefix = new(
        @"^ {0,3}(?:(?<title>#{1,6})(?:[ \t]+|$)|(?<quote>>)[ \t]?|" + ListMarker + ")");
    private static readonly Regex ListPrefix = new(@"^(?<indent>[ \t]*)" + ListMarker);
    // 항목 안에 인용을 추가하거나 해제해도 인용 기호 앞의 글머리를 찾는다.
    private static readonly Regex LastListMarker = new(ListMarker + @"(?:>[ \t]*)*\z");
    // 백틱 펜스의 정보 문자열에는 백틱이 올 수 없다. 한 줄에서 닫힌 인라인 코드와 구별한다.
    private static readonly Regex Fence = new(@"^ {0,3}(`{3,}(?=[^`]*$)|~{3,})(.*)$");
    private static readonly Regex ClosingHashes = new(@"(?<![^ \t])#+[ \t]*$");
    private static readonly Regex Rule = new(
        @"^ {0,3}(?:(?:-[ \t]*){3,}|(?:\*[ \t]*){3,}|(?:_[ \t]*){3,})$");
    private static readonly Regex EmptyListRule = new(@"(?<symbol>[-*])(?:[ \t]+\k<symbol>){2}[ \t]*\z");
    private static readonly Regex SetextUnderline = new(@"^ {0,3}(?:=+|-+)[ \t]*$");
    private static readonly Regex Underline = new(@"^(?:=+|(?:\|[ \t]*)?:?-[-:| \t]*)$");

    private const string BreakStart = @"\G<br[ \t]*/?";
    private static readonly Regex BreakTag = new(BreakStart + ">", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex BreakAfterUrl = new(BreakStart + @"\\?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex MarkTag = new(@"\G<(?<closing>/)?(?<name>strong|em|del|kbd|sup|sub)>");
    // 글자로 입력한 태그와 문자 참조는 GitHub가 HTML로 소비하지 않도록 시작 문자만 보호한다.
    // 비교식과 URL의 쿼리 문자열은 그대로 둔다. 편집기가 만드는 태그·엔티티는 이 경로를 지나지 않는다.
    private const string CharacterReference = @"&(?:[A-Za-z][A-Za-z0-9]{1,31}|#[0-9]{1,7}|#[xX][A-Fa-f0-9]{1,6});";
    private static readonly Regex LiteralHtml = new(
        @"\G(?:<(?:/?[A-Za-z][A-Za-z0-9-]*(?=[ \t/>])|[!?])|" + CharacterReference + ")");
    private static readonly Regex References = new(CharacterReference);
    private static readonly Regex EscapeOrReference = new(@"\\[!-/:-@\x5B-\x60{-~]|" + CharacterReference);
    private static readonly Regex Lines = new(@"([^\r\n]*)(\r\n|\n|\r|$)");
    private static readonly Regex LineEnding = new(@"\r\n|\n|\r");
    internal static string FirstNewLine(string text, string fallback = "\n") =>
        LineEnding.Match(text) is { Success: true } match ? match.Value : fallback;
    private const string SpaceEntity = "&nbsp;";
    private static bool IsParagraphPlaceholder(string? text) => text.AsSpan().Trim(" \t").SequenceEqual(SpaceEntity);

    internal static bool EscapesLiteral(string text, int i) =>
        text[i] is '<' or '&' && (LiteralHtml.IsMatch(text, i) || AutoLinkAt(text, i) != null);

    // 주소에 바로 붙은 <br>와 <br\> 앞의 역슬래시는 모두 주소의 일부다.
    internal static bool EscapesAfterUrl(string text, int i) => EscapesLiteral(text, i) && !BreakAfterUrl.IsMatch(text, i);

    // 정규식에서 자릿수와 진법을 검사한다. GFM에서는 0과 유효하지 않은 코드 포인트를 대체한다.
    private static string DecodeReference(Match match)
    {
        var value = match.ValueSpan;
        if (value[1] != '#') return HtmlEntities.Lookup(match.Value) ?? match.Value;
        bool hex = value[2] is 'x' or 'X';
        int code = int.Parse(value[(hex ? 3 : 2)..^1], hex ? NumberStyles.HexNumber : NumberStyles.None,
            CultureInfo.InvariantCulture);
        return code != 0 && Rune.TryCreate(code, out var rune) ? rune.ToString() : "\uFFFD";
    }

    // 링크와 펜스 정보 문자열에서 문자 참조로 얻은 역슬래시나 &는 다시 해석하지 않는다.
    private static string DecodeEscapesAndReferences(string raw) => raw.AsSpan().IndexOfAny('\\', '&') < 0 ? raw :
        EscapeOrReference.Replace(raw, m => m.ValueSpan[0] == '\\' ? m.Value[1..] : DecodeReference(m));

    private static string ProtectReferences(string text) => !text.Contains('&') ? text :
        References.Replace(text, m => DecodeReference(m) == m.Value ? m.Value : "&amp;" + m.Value[1..]);

    private static string ReadFenceInfo(Match open) => DecodeEscapesAndReferences(open.Groups[2].Value.Trim());

    private static string WriteFenceInfo(string language)
    {
        string info = ProtectReferences(language.Replace("\\", "\\\\"));
        // 문자 참조에서 온 개행이 펜스를 끊거나 양끝 공백이 다시 읽을 때 사라지지 않게 한다.
        return Regex.Replace(info, @"^\s|[\r\n]|\s\z", m => $"&#{(int)m.ValueSpan[0]};");
    }

    // 꺾쇠 안에서는 문장 부호도 주소에 포함되므로 평문 URL의 끝을 추정하지 않는다.
    internal static LinkTarget? AutoLinkAt(string text, int start)
    {
        if (text[start] != '<') return null;
        var rest = text.AsSpan(start + 1);
        int end = rest.IndexOfAny('<', '>');
        if (end < 0 || rest[end] != '>' || !PlainUrl.IsAngleAddress(rest[..end])) return null;
        return ReadLinkTarget(rest[..end].ToString(), autoLink: true);
    }

    private static int Columns(ReadOnlySpan<char> spaces, int column = 0)
    {
        foreach (char c in spaces) column += c == '\t' ? 4 - column % 4 : 1;
        return column;
    }

    // 닫는 펜스도 세 칸까지만 들여쓸 수 있다. 탭 폭은 목록·인용 기호를 포함한 원래 열에서 센다.
    private static bool ClosesFence(ReadOnlySpan<char> line, string marker, ReadOnlySpan<char> margin = default,
        int remainingSpaces = 0)
    {
        var content = line.TrimStart(" \t");
        if (content.Length < marker.Length || content[0] != marker[0]) return false;
        var indent = line[..(line.Length - content.Length)];
        int column = Columns(margin);
        if (remainingSpaces + Columns(indent, column) - column > 3) return false;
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
        if (!open.Success || !ReadFenceInfo(open).Equals("mermaid", StringComparison.OrdinalIgnoreCase))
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
        public int TaskMarkerLength { get; set; }
        public string Raw { get; } = match.Groups[1].Value;
        public string Text { get; private set; } = match.Groups[1].Value;
        public string Eol { get; } = match.Groups[2].Value;
        public string Margin => Raw[..(Raw.Length - Text.Length)];
        public bool Blank => Text.AsSpan().Trim(" \t").IsEmpty;
        public bool Closes(string marker) =>
            ClosesFence(Text, marker, Raw.AsSpan(0, Raw.Length - Text.Length), RemainingSpaces);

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
        public string CodeText(int listIndent, int codeIndent)
        {
            int width = (listIndent > 0 && Blank ? listIndent : 0) + codeIndent - RemainingSpaces;
            // 바깥 기호와 나눠 쓴 탭에서 펜스 들여쓰기보다 더 남은 칸은 코드에 속한다.
            if (width <= 0) return width == 0 ? Text : new string(' ', -width) + Text;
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
        // 정의는 참조보다 뒤에 올 수 있다. 코드, 표, 문단 중간을 건너뛰도록 같은 블록 판정을 쓴다.
        ReferenceTable? references = null;
        if (source.Contains("]:", StringComparison.Ordinal))
        {
            references = new();
            ReadBlocks(source, default, document, null, references, collect: true);
            if (references.Targets.Count == 0) references = null;
        }
        return ReadBlocks(source, images, document, fenceEnds, references, collect: false);
    }

    private static Document ReadBlocks(string source, ImageOffsets images, bool document, List<int>? fenceEnds,
        ReferenceTable? references, bool collect)
    {
        var definitions = ImmutableArray.CreateBuilder<DefinitionGap>();
        string newline = FirstNewLine(source);
        var lines = Lines.Matches(source).Where(m => m.Length > 0).Select(m => new InputLine(m)).ToArray();
        var blocks = ImmutableList.CreateBuilder<Block>();
        string Raw(int i) => lines[i].Text;
        string Eol(int i) => lines[i].Eol;
        string Original(int start, int last) => start == last ? Raw(start) :
            string.Concat(Enumerable.Range(start, last - start).Select(n => Raw(n) + Eol(n))) + Raw(last);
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

        // 정의 뒤에 바깥 인용이나 목록이 끝날 때 남은 빈 줄도 정의 뒤에 보관한다.
        void KeepGap(int before, int firstLine)
        {
            if (consumed >= firstLine) return;
            int stop = firstLine == lines.Length ? source.Length : lines[firstLine].Start;
            string blank = source[lines[consumed].Start..stop];
            if (definitions.Count > 0 && definitions[^1].Before == before)
                definitions[^1] = definitions[^1] with { Raw = definitions[^1].Raw + blank };
            else if (before > 0)
                blocks[before - 1] = blocks[before - 1] with { Eol = blocks[before - 1].Eol + blank };
        }

        void Finish(int before, int start, int last, ImmutableArray<PathStep> outer, bool markerLine = false)
        {
            int head = markerLine ? start - 1 : start;
            int firstLine = lines[head].OpeningLine ?? head;
            KeepGap(before, firstLine);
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

        Block ReadParagraph(int firstLine, int lastLine, Kind kind, int column, bool paragraph)
        {
            string sourceText = Original(firstLine, lastLine);
            bool multiline = firstLine != lastLine;
            bool setext = multiline && kind is Kind.H1 or Kind.H2;
            int end = setext ? sourceText.Length - Raw(lastLine).Length - Eol(lastLine - 1).Length : sourceText.Length;
            string text = sourceText[column..end];
            if (!multiline && kind != Kind.Body && ClosingHashes.Match(text) is { Success: true } hashes)
                text = text[..hashes.Index].TrimEnd(' ', '\t');

            // 블록 종류를 정한 뒤 문자 참조를 풀기 전에 문단 양끝의 여백만 제외한다.
            // 중간 줄의 공백은 강제 개행이나 링크 제목, 인라인 코드에 속할 수 있다.
            string? original = sourceText;
            if (document || setext)
            {
                string label = text.TrimStart(' ', '\t');
                column += text.Length - label.Length;
                text = label.TrimEnd(' ', '\t');
            }
            // 붙여넣은 양끝 공백은 직접 입력한 것처럼 저장할 때 보호한다.
            else if (text is [' ' or '\t', ..] or [.., ' ' or '\t']) original = null;

            var offsets = multiline && images.Enabled ? images.ForLines(lines, firstLine, lastLine) : LineOffsets(firstLine);
            var sourceMap = multiline ? new ParagraphSource(sourceText, column) : null;
            var content = kind == Kind.Body && paragraph && IsParagraphPlaceholder(text)
                ? Rich.Plain("") : Parse(text, default, 0, offsets.At(column), sourceMap, references);
            // 밑줄 제목은 편집하면 한 줄짜리 # 문법으로 다시 쓴다.
            return new(kind, content, "", original)
            {
                Lines = sourceMap != null && !setext && original != null ? sourceMap.Finish(content.Length) : []
            };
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
                    // 밑줄 제목에서는 [x]도 제목의 일부이므로 문단 종류를 정한 뒤에만 떼어 낸다.
                    if (isTask) lines[i].TaskMarkerLength = list.Length - gap.Index - gap.Length;
                    lines[i].StripMarker(codeStart ? gap.Index + 1 : list.Length - lines[i].TaskMarkerLength, singleSpace: codeStart);
                    bool empty = lines[i].Blank || Raw(i).Length == lines[i].TaskMarkerLength;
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
                if (references != null && !indented && !taskLine &&
                    (collect ? CollectDefinition(lines, i, end, references) : references.LastLine.ContainsKey(i)))
                {
                    int firstLine = lines[markerLine ? i - 1 : i].OpeningLine ?? (markerLine ? i - 1 : i);
                    KeepGap(before, firstLine);
                    i = references.LastLine[i] + 1;
                    while (i < end && lines[i].Blank) i++;
                    int stop = i == lines.Length ? source.Length : lines[i].Start;
                    definitions.Add(new(before, source[lines[firstLine].Start..stop],
                        before == initial && path.Any(s => s.Kind == ContainerKind.Item && s.IsStart) ? path.Length : 0));
                    consumed = i;
                    continue;
                }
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
                        .Select(n => lines[n].CodeText(listIndent, 4)));
                    block = new(Kind.Code, Rich.Plain(body), "") { IndentedCode = true };
                }
                else if (fence.Success)
                {
                    string marker = fence.Groups[1].Value;
                    int indent = lines[i].RemainingSpaces + fence.Groups[1].Index;
                    int stop = i + 1;
                    while (stop < end && !lines[stop].Closes(marker)) stop++;
                    var body = string.Join('\n', Enumerable.Range(i + 1, stop - i - 1)
                        .Select(n => lines[n].CodeText(listIndent, indent)));
                    block = new(Kind.Code, Rich.Plain(body), "", Language: ReadFenceInfo(fence))
                        { UnclosedFence = stop == end ? marker : null };
                    i = Math.Min(stop, end - 1);
                    if (stop == end) fenceEnds?.Add(lines[i].Start + lines[i].Raw.Length);
                }
                else if (!taskLine && i + 1 < end && ReadTable(Raw, Eol, end, ref i, blocks, images.Enabled ? LineOffsets : null, collect ? null : references))
                {
                    Finish(before, start, i, path);
                    i++;
                    continue;
                }
                else if (Rule.IsMatch(head)) block = new(Kind.Rule, Rich.Plain(""), "");
                else
                {
                    Kind kind = m.Groups["title"].Success ? Kind.H1 + m.Groups["title"].Length - 1 : Kind.Body;
                    while (kind == Kind.Body && i + 1 < lines.Length && !lines[i + 1].Blank)
                    {
                        int next = i + 1;
                        // 같은 항목·인용 안의 밑줄만 앞 문단을 제목으로 바꾼다. 구분선보다 먼저 판정한다.
                        if (next < end && !lines[next].Indented && SetextUnderline.IsMatch(Raw(next)))
                        {
                            kind = Raw(next).Contains('=') ? Kind.H1 : Kind.H2;
                            i = next;
                            break;
                        }
                        if (taskLine && i == start && Raw(i).Length == lines[i].TaskMarkerLength) break;
                        if (Interrupts(Raw(next), inParagraph: next < end)) break;
                        if (next == end)
                        {
                            // 기호를 생략한 연속 줄은 본문만 이어받고 바깥 목록의 형제는 남겨 둔다.
                            if (extend == null || Interrupts(Raw(i), inParagraph: true)) break;
                            end = extend(end);
                        }
                        if (next + 1 < end && TableHeader(Raw(next), Raw(next + 1)) != null) break;
                        i = next;
                    }
                    if (taskLine)
                    {
                        if (kind == Kind.Body) lines[start].StripMarker(lines[start].TaskMarkerLength, singleSpace: false);
                        else path = path.SetItem(path.Length - 1, PathStep.Item());
                    }
                    bool paragraph = path.IsEmpty || path[^1].Kind == ContainerKind.Item &&
                        (!path[^1].IsStart || end - begin > 1) ||
                        path[^1].Kind == ContainerKind.Quote && end - begin > 1;
                    block = collect ? new(kind, Rich.Plain(""), "") : ReadParagraph(start, i, kind, m.Length, paragraph);
                }
                if (block.Leaf is Kind.Code or Kind.Rule) block = block with { Source = Original(start, i) };
                blocks.Add(block with { Eol = Eol(i) });
                Finish(before, start, i, path, markerLine);
                i++;
            }
            if (blocks.Count == initial && definitions.Count > 0 && definitions[^1].Before == initial && consumed > begin)
            {
                // 정의만 들어 있던 인용 또는 항목의 바깥 구조와 편집 위치는 남긴다.
                definitions[^1] = definitions[^1] with { Placeholder = true };
                blocks.Add(new Block(Kind.Body, Rich.Plain(""), "", "") { Path = outer });
            }
            else if (blocks.Count == initial)
            {
                blocks.Add(new(Kind.Body, Rich.Plain(""), Eol(begin), ""));
                Finish(initial, begin, begin, outer);
            }
            return end;
        }

        if (first < lines.Length) ReadRange(first, lines.Length, []);
        if (blocks.Count == 0) blocks.Add(new(Kind.Body, Rich.Plain(""), "", ""));
        else KeepGap(blocks.Count, lines.Length);
        return WithOriginalPrefixes(new(blocks.ToImmutable(), newline, preamble)) with { Definitions = definitions.ToImmutable() };
    }

    // 문단을 끊고 새 목록을 시작하려면 첫 항목에 내용이 있고 번호가 1이어야 한다.
    // 이미 열려 있는 목록의 다음 형제나 빈 줄 뒤에서 시작하는 목록에는 이 제한이 없다.
    private static bool Interrupts(string text, bool inParagraph = false)
    {
        if (Rule.IsMatch(text) || Fence.IsMatch(text) || TableBoundary.IsMatch(text) && !IsImageLine(text))
            return true;
        var prefix = Prefix.Match(text);
        if (!inParagraph || !prefix.Groups["gap"].Success) return prefix.Success;
        var number = prefix.Groups["number"];
        return (prefix.Length < text.Length || prefix.Groups["task"].Success) &&
            (!number.Success || int.Parse(number.ValueSpan) == 1);
    }

    // GFM은 첫 번호부터 순서대로 센다. 10자리부터는 1로 쓰고 들여쓰기도 그 폭으로 계산한다.
    private static string OrderedMarker(ItemMarker marker) =>
        $"{(marker.Number > ListInfo.MaxFirst ? 1 : marker.Number)}{marker.Symbol}";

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
            string text = marker.Ordered ? OrderedMarker(marker) + " " : $"{marker.Symbol} ";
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
        return doc.WithBlocks(blocks.ToImmutable());
    }

    // 같은 번호를 반복한 원문도 목록이 나뉘면 새 첫 항목에는 실제 번호를 써야 한다.
    private static bool StartNumberChanged(Block b, ItemMarker current, Match marker) =>
        b.Path[current.Level - 1].IsStart && marker.Groups["number"] is { Success: true } number &&
        int.Parse(number.Value) != current.Number;

    // 빈 인용 줄은 건너뛴다. 글머리만 따로 쓴 줄의 후행 공백은 본문 시작 열에 포함되지 않는다.
    private static string ItemPrefixLine(string prefix)
    {
        if (!prefix.AsSpan().ContainsAny('\r', '\n')) return prefix;
        foreach (Match line in Lines.Matches(prefix))
        {
            if (line.Groups[1].ValueSpan.Trim(" \t>").IsEmpty) continue;
            string margin = line.Groups[1].Value;
            return line.Groups[2].Length == 0 ? margin : margin.TrimEnd(' ', '\t');
        }
        return prefix;
    }

    // 보존한 글머리의 공백 폭은 새로 추가한 문단과 표 행에도 적용한다.
    private static bool MeasureItems(Block b, string prefix, List<int> widths)
    {
        prefix = ItemPrefixLine(prefix);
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

    // 항목 바깥의 다음 블록이 본문 시작 열에 닿으면 자식으로 읽힌다.
    // 글머리와 인용 기호는 여백에, 일반 문단과 코드의 들여쓰기는 원문에 남아 있다.
    private static int RequiredItemGap(Block next, int level, ReadOnlySpan<char> outer, int markerWidth)
    {
        int shared = next.Path.Shared();
        if (shared < level - 1 || shared > level || next.Margins.IsEmpty) return 0;
        var margin = FirstLine(next.Margins[0]).AsSpan();
        // 공통 인용 기호 앞의 여백은 줄마다 다를 수 있다. 새 인용 기호는 다음 블록의 시작이다.
        int start = 0;
        foreach (char c in outer)
        {
            if (c != '>') continue;
            int quote = margin[start..].IndexOf('>');
            if (quote < 0) return 0;
            start += quote + 1;
        }
        static int IndentLength(ReadOnlySpan<char> text) => text.Length - text.TrimStart(" \t").Length;
        int stop = start + IndentLength(margin[start..]);
        int column = Columns(margin[..stop]);
        if (stop == margin.Length && next.Source is { } source)
            column = Columns(source.AsSpan(0, IndentLength(source)), column);
        int quoteEnd = outer.LastIndexOf('>') + 1;
        int indent = column - Columns(margin[..start]);
        int markerEnd = Columns(outer) - Columns(outer[..quoteEnd]) + markerWidth;
        return indent + 1 - markerEnd;
    }

    // 빈 글머리는 빈 줄에서 끝나지만 글자를 넣으면 뒤의 들여쓴 블록까지 포함할 수 있다.
    // 실제 자식은 건드리지 않고 다음 블록이 항목 밖에 남는 데 필요한 만큼만 띄운다.
    private static (Block Item, Block Next) SeparateFilledItem(Block item, Block next)
    {
        if (!item.IsList || item.Source != null || item.Length == 0 || item.Margins.IsEmpty)
            return (item, next);
        string first = item.Margins[0];
        var marker = LastListMarker.Match(first);
        if (!marker.Success) return (item, next);
        var gap = marker.Groups["gap"];
        var outer = first.AsSpan(0, marker.Index);
        // 번호나 종류까지 바꾼 항목은 저장할 기호의 폭을 쓴다. 반복 번호 원문은 실제 폭을 유지한다.
        int markerWidth = item.OriginalPrefix == Prefixes(item).First ? gap.Index - marker.Index :
            item.Marker is { Ordered: true } ordered ? OrderedMarker(ordered).Length : 1;
        int needed = RequiredItemGap(next, item.ItemLevel, outer, markerWidth);
        // 글머리 뒤에 다섯 칸 이상을 쓰면 항목 자체가 코드가 된다.
        if (needed > 4 && next.IndentedCode)
        {
            next = next with { Source = null };
            needed = 1;
        }
        int start = Columns(outer) + markerWidth;
        int width = Columns(gap.ValueSpan, start) - start;
        if (needed <= 4 && (width < needed || width > 4))
        {
            string margin = first[..gap.Index] + new string(' ', Math.Max(1, needed)) + first[(gap.Index + gap.Length)..];
            item = item with { Margins = item.Margins.SetItem(0, margin) };
        }
        return (item, next);
    }

    // 바깥 경로가 같으면 항목 종류나 번호가 바뀌어도 글머리 앞뒤의 공백을 이어받는다.
    private static string EditedItemPrefix(Block b, string canonical, string first, Document doc, int index)
    {
        if (b.OriginalPrefix == null || b.Margins.IsEmpty) return first;
        var before = LastListMarker.Match(b.OriginalPrefix);
        var current = LastListMarker.Match(canonical);
        string raw = ItemPrefixLine(b.Margins[0]);
        var original = LastListMarker.Match(raw);
        if (!before.Success || !current.Success || !original.Success) return first;

        // 기존 항목 안에서 새 목록을 시작하면 바깥 글머리의 여백은 그대로 둔다.
        if (current.Index >= b.OriginalPrefix.Length && canonical.StartsWith(b.OriginalPrefix, StringComparison.Ordinal))
            return raw + (raw.EndsWith(' ') || raw.EndsWith('\t') ? "" : " ") + canonical[b.OriginalPrefix.Length..];

        bool sameParent = b.OriginalPrefix.AsSpan(0, before.Index).SequenceEqual(canonical.AsSpan(0, current.Index));
        // 체크만 바꿨다면 원문에 반복해서 쓴 번호와 체크박스 뒤의 공백도 그대로 둔다.
        if (sameParent && original.Groups["task"] is { Success: true } task && current.Groups["task"].Success &&
            before.Groups["bullet"].Value == current.Groups["bullet"].Value &&
            before.Groups["number"].Value == current.Groups["number"].Value && !StartNumberChanged(b, b.Markers[^1], original))
            return raw[..task.Index] + current.Groups["task"].Value + raw[(task.Index + 1)..];

        // 항목을 이동했으면 부모의 실제 본문 폭에 맞춰 계산한 들여쓰기를 쓴다.
        string outer = sameParent ? raw[..original.Index] : first[..^current.Length];
        var gap = current.Groups["gap"];
        string marker = canonical[current.Index..gap.Index];
        var oldGap = original.Groups["gap"];
        string padding = oldGap.Length == 0 ? " " : oldGap.Value;
        if (sameParent && oldGap.Index - original.Index > marker.Length)
        {
            int end = doc.SubtreeEnd(index);
            if (end < doc.Blocks.Count)
            {
                int needed = RequiredItemGap(doc.Blocks[end], b.ItemLevel, outer, marker.Length);
                int start = Columns(outer) + marker.Length;
                if (needed <= 4 && needed > Columns(padding, start) - start) padding = new string(' ', needed);
            }
        }
        return outer + marker + padding + canonical[(gap.Index + gap.Length)..];
    }

    // 같은 줄의 빈 글머리 세 개는 구분선이 된다. 가장 안쪽 목록의 기호를 형제 전체에 걸쳐 바꾼다.
    private static string ProtectEmptyList(string first, Block b, Document doc, int index,
        Dictionary<int, (int End, char Symbol)> replacements)
    {
        if (replacements.TryGetValue(b.Path.Shared(), out var list) && index < list.End)
        {
            int at = first.AsSpan().IndexOfAnyExcept(" \t\r\n>");
            if (at >= 0 && first[at] is '-' or '*') first = first[..at] + list.Symbol + first[(at + 1)..];
        }
        if (b.Kind != Kind.Bullet || b.Length != 0 || !EmptyListRule.IsMatch(first)) return first;

        int level = b.ItemLevel;
        int end = doc.ContainerEnd(index, level - 1);
        int last = first.AsSpan().TrimEnd(" \t").Length - 1;
        char symbol = '+';
        // 다음 목록도 +로 시작하면 두 목록이 합쳐지므로 남은 기호를 쓴다.
        if (end < doc.Blocks.Count && doc.Blocks[end].Path.Shared() == level - 1 &&
            doc.Blocks[end].Markers.Any(m => m.Level == level && m.Symbol == '+'))
            symbol = first[last] == '-' ? '*' : '-';
        replacements[level] = (end, symbol);
        return first[..last] + symbol + first[(last + 1)..];
    }

    private static void WriteMargins(StringBuilder output, Block b, string value, List<int> widths, Document doc, int index,
        Dictionary<int, (int End, char Symbol)> replacements)
    {
        bool nestedCodeSource = b.Leaf == Kind.Code && b.Source != null && b.OriginalPrefix != null;
        if (b.Path.IsEmpty && !nestedCodeSource) { output.Append(value); return; }
        var (first, rest) = Prefixes(b, widths: widths);
        string canonical = Prefixes(b).First;
        bool samePrefix = !b.Margins.IsEmpty && b.OriginalPrefix == canonical;
        bool startsItem = b.StartsItem;
        if (startsItem)
        {
            // 글머리 폭이 줄면 다음 형제가 자식으로 바뀐다. 본문 편집과 첫 줄 여백의 유효성을 따로 판단한다.
            if (samePrefix) samePrefix = MeasureItems(b, b.Margins[0], widths);
            if (!samePrefix)
            {
                first = EditedItemPrefix(b, canonical, first, doc, index);
                MeasureItems(b, first, widths);
            }
            rest = Prefixes(b, widths: widths, levels: b.Path.Length).Following;
        }
        bool keep = b.Source != null && samePrefix;
        if (keep || startsItem && samePrefix)
        {
            first = b.Margins[0];
            // 별도 줄에 제목 기호를 쓰면 글머리만 있는 빈 항목이 하나 더 생긴다.
            if (!keep && b.Leaf is >= Kind.H1 and <= Kind.H6) first = ItemPrefixLine(first);
        }
        // 글머리로 끝나던 빈 줄에 자리 표시자를 쓸 때도 글머리 뒤에는 공백이 필요하다.
        if (b.IsList && value.Length > 0 && first is [.., not (' ' or '\t')]) first += " ";
        if (startsItem && (value.Length == 0 || replacements.Count != 0))
            first = ProtectEmptyList(first, b, doc, index, replacements);
        // 이동·붙여넣기로 여백이 바뀌면 탭의 폭이 달라지고 본문의 기호가 닫는 펜스가 될 수도 있다.
        // 원래 펜스의 기호와 정보 문자열은 유지하고 본문에는 새 여백만 붙인다.
        if (!keep && nestedCodeSource && Fence.Match(FirstLine(value)) is { Success: true } open)
            value = FencedCode(b.Text, FirstNewLine(value), open.Groups[1].Value, open.Groups[2].Value,
                close: index + 1 < doc.Blocks.Count || b.UnclosedFence == null);
        int i = 0;
        foreach (Match line in Lines.Matches(value))
        {
            if (line.Length == 0 && i > 0) break;
            output.Append(i == 0 ? first : keep && i < b.Margins.Length ? b.Margins[i] : rest);
            // 글머리까지 합쳐 세 개가 되는 하이픈은 GFM에서 목록보다 구분선으로 먼저 해석한다.
            if (!keep && i == 0 && b.Kind == Kind.Bullet && b.Marker?.Symbol == '-' &&
                line.Groups[1].ValueSpan.TrimEnd().SequenceEqual("--"))
                output.Append('\\');
            output.Append(line.Value);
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
        if (b.IsList && index + 1 < doc.Blocks.Count)
            b = SeparateFilledItem(b, doc.Blocks[index + 1]).Item;
        if (!b.IndentedCode || b.Source == null) return b;
        if (b.Margins.IsEmpty || b.OriginalPrefix != (b.Path.IsEmpty ? null : Prefixes(b).First) ||
            index > 0 && b.Path.Shared() == b.Path.Length &&
            doc.Blocks[index - 1] is { IndentedCode: true, Source: not null } prev && prev.Path.Length == b.Path.Length)
            return b with { Source = null };
        return index > 0 ? SeparateFilledItem(doc.Blocks[index - 1], b).Next : b;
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
            Definitions = doc.Definitions,
            Verbatim = raw == null ? null : output.Append(raw, cursor, raw.Length - cursor).ToString()
        };
    }

    public static string Write(Document doc) => WriteSource(CloseFences(doc));

    public static string WriteSource(Document doc)
    {
        if (doc.IsSource) return string.Concat(doc.Blocks.Select(b => b.Text + b.Eol));
        if (doc.Verbatim != null) return doc.Verbatim;
        var output = new StringBuilder(doc.Preamble);
        var replacements = new Dictionary<int, (int End, char Symbol)>();
        if (doc.Frontmatter != null && doc.Preamble[^1] is not ('\n' or '\r') &&
            (doc.Blocks.Count > 1 || doc.Blocks[0].Kind != Kind.Body || doc.Text.Length != 0))
            output.Append(doc.NewLine);
        var widths = new List<int>();
        int definition = 0;
        for (int i = 0; i <= doc.Blocks.Count; i++)
        {
            int itemDepth = 0, firstDefinition = definition;
            bool placeholder = false;
            while (definition < doc.Definitions.Length && doc.Definitions[definition].Before <= i)
            {
                var definitionGap = doc.Definitions[definition++];
                if (output.Length > 0 && output[^1] is not ('\n' or '\r')) output.Append(doc.NewLine);
                output.Append(definitionGap.Raw);
                itemDepth = Math.Max(itemDepth, definitionGap.ItemDepth);
                placeholder |= definitionGap.Placeholder;
            }
            if (i == doc.Blocks.Count) break;
            var block = ForWriting(doc, i);
            if (placeholder && block is { Leaf: Kind.Body, Length: 0, Source: "" })
            {
                if (block.StartsItem) MeasureItems(block, Prefixes(block).First, widths);
                output.Append(block.Eol);
                continue;
            }
            if (definition != firstDefinition && output.Length > 0 && output[^1] is not ('\n' or '\r'))
                output.Append(doc.NewLine);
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
                block.Content.Styles.All(s => s.Link == null && !s.IsKeycap &&
                    !s.Has(Mark.Code | Mark.Strike | Mark.Superscript | Mark.Subscript)))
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
            if (itemDepth > 0 && itemDepth <= block.Path.Length && block.StartsItem)
            {
                // 글머리가 정의 줄에 이미 들어 있으므로 뒤 문단에는 이어지는 들여쓰기만 쓴다.
                MeasureItems(block, Prefixes(block).First, widths);
                block = block with { Path = [.. block.Path[..itemDepth].Continued(), .. block.Path[itemDepth..]] };
            }
            WriteMargins(output, block, value, widths, doc, i, replacements);
            var left = doc.Blocks[i];
            if (definition < doc.Definitions.Length && doc.Definitions[definition].Before == i + 1)
            {
                string before = left.Eol;
                if (before == "") before = doc.NewLine;
                if (before is "\n" or "\r\n" or "\r" && left.Leaf == Kind.Body &&
                    doc.Definitions[definition].Raw.TrimStart(' ', '\t').StartsWith('['))
                    before += before;
                output.Append(before);
                continue;
            }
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
        if (doc.Preamble.Length == 0 && doc.Blocks[0].Kind == Kind.Rule && markdown.StartsWith("---", StringComparison.Ordinal))
        {
            int after = Frontmatter.Fence(markdown).After;
            if (after != 0 && Frontmatter.From(markdown[..after]) is { Columns: > 0 } or { Error: not null })
                return "***" + markdown[3..];
        }
        return markdown;
    }

    // &nbsp;는 화면에서는 빈 문단이지만 마크다운에서는 글머리 뒤에 내용이 있는 문단이다.
    private static bool HasItemContent(Block block) => block.Length > 0 || IsParagraphPlaceholder(block.Source);

    private static bool NeedsListGap(Block left, Block right) =>
        right.IsList && (left.Kind == Kind.Body || right.Depth > left.Depth && HasItemContent(left) ||
            left.Kind == Kind.Quote && right.Path.Shared() == left.Path.Length) &&
        (right.Marker is { Ordered: true, Number: not 1 } || !HasItemContent(right) && right.Kind != Kind.Task);

    // 빈 글머리와 첫 하위 블록 사이에 빈 줄을 넣으면 하위 블록이 항목 밖으로 나간다.
    internal static bool NeedsSingleBreak(Block left, Block right) =>
        left.IsList && !HasItemContent(left) && right.Path.Shared() >= left.Path.Length &&
        (right.Path.Length > left.Path.Length || left.Kind == Kind.Task && right.Leaf != Kind.Body);

    private static string FirstLine(string text)
    {
        int end = text.AsSpan().IndexOfAny('\r', '\n');
        return end < 0 ? text : text[..end];
    }

    // 여러 줄에 걸친 서식이 있어도 블록의 시작은 첫 줄에서 판정한다.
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
                TableBodyFields(FirstLine(right.Source)) != null;
        }
        // 독립된 img 태그로 시작한 HTML 블록이 같은 컨테이너의 다음 제목이나 목록을 삼키지 않게 한다.
        if (left.IsImageParagraph && right.Path.Shared() == left.Path.Length &&
            (left.Source == null || right.Source == null) &&
            (left.Source != null ? IsImageLine(left.Source) :
                left.Content.Styles[0] is { Image.Width: not null, Link: null, Marks: Mark.Plain })) return true;
        // 같은 항목 안에서 빈 줄을 지우면 앞 문단까지 제목이 되거나 구분선이 밑줄로 바뀐다.
        if (left.Leaf == Kind.Body && left.Path.Length == right.Path.Length && right.Path.Shared() == left.Path.Length)
        {
            if (right.Leaf == Kind.Rule && SetextUnderline.IsMatch(right.Source ?? "---")) return true;
            if (right.Leaf is Kind.H1 or Kind.H2 && right.Source.AsSpan().ContainsAny('\r', '\n')) return true;
        }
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
        return !Interrupts(FirstLine(right.Source), inParagraph: left.Path.Length == right.Path.Length);
    }

    private static string FencedCode(string text, string nl, string fence, string info, bool close = true)
    {
        int run = LongestRun(text, fence[0]);
        if (run >= fence.Length) fence = new string(fence[0], run + 1);
        return fence + info + nl + text.Replace("\n", nl) + (close ? nl + fence : "");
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
            string fence = b.Language.Contains('`') ? "~~~" : "```";
            string gap = b.Language.StartsWith(fence[0]) ? " " : "";
            return FencedCode(b.Text, nl, fence, gap + WriteFenceInfo(b.Language));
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
            string raw = line.Raw;
            if (start < line.Start)
            {
                // 수정하지 않은 줄 앞의 원래 줄 경계를 복원한다.
                int boundary = line.Start - 1;
                if (boundary == start || char.IsWhiteSpace(b.Text[boundary - 1])) continue;
                int before = output.Length;
                WriteInline(output, b.Content.Slice(start, boundary - start), nl, b);
                // 앞줄의 열 수가 바뀌면서 원래의 일반 문단이 표로 읽히는 경우만 보호한다.
                if (Underline.IsMatch(raw.TrimStart(' ', '\t')))
                {
                    string written = output.ToString(before, output.Length - before);
                    int last = written.AsSpan().LastIndexOfAny('\r', '\n') + 1;
                    if (TableHeader(written[last..], raw) != null)
                        raw = raw.Insert(raw.Length - raw.AsSpan().TrimStart(" \t").Length, "\\");
                }
                if (b.Text[boundary] == '\n') output.Append("  ");
                output.Append(nl);
            }
            output.Append(raw).Append(line.Eol);
            start = line.Start + line.Length + (line.Eol.Length > 0 ? 1 : 0);
        }
        if (start < b.Length) WriteInline(output, b.Content.Tail(start), nl, b);
        return ProtectImageBreak(b, output.ToString());
    }

    private static void WriteInline(StringBuilder output, Rich value, string nl, Block block)
    {
        var kind = block.Leaf;
        bool CanBreak(int at) => at > 0 && at + 1 < value.Length &&
            kind is not (>= Kind.H1 and <= Kind.H6) &&
            !char.IsWhiteSpace(value.Text[at - 1]) && !char.IsWhiteSpace(value.Text[at + 1]);

        void WriteLine(string part, bool continuation, bool last)
        {
            // 사용자가 쓴 마지막 # 묶음을 제목의 닫는 기호로 읽지 않도록 한다.
            if (kind is >= Kind.H1 and <= Kind.H6 && last &&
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
            bool continuationLine = continuation || output.Length > 0 && output[^1] is '\n' or '\r';
            if ((kind == Kind.Body && part.StartsWith('|')) || (continuationLine && Underline.IsMatch(part)))
                output.Append('\\');
            output.Append(part);
        }

        int start = 0;
        while (start < value.Length)
        {
            int end = value.Text.IndexOf('\n', start);
            // 강조가 강제 개행을 감싸면 기호도 두 줄을 함께 감싸도록 쓴다.
            while (CanBreak(end) && value.Styles[end].Marks != Mark.Plain &&
                value.Styles[end].Link == null && !value.Styles[end].IsKeycap &&
                !value.Styles[end].Has(Mark.Code | Mark.Superscript | Mark.Subscript))
                end = value.Text.IndexOf('\n', end + 1);
            if (end < 0) end = value.Length;
            string part = Inline(value.Slice(start, end - start), kind);
            int cursor = 0;
            // 링크·이미지의 제목에 포함된 원문 개행에는 강제 개행용 공백을 붙이지 않는다.
            var scanner = value.Text.AsSpan(start, end - start).Contains('\n') ? new InlineScanner(part) : null;
            while (scanner != null)
            {
                int at = scanner.FindDelimiter(cursor, "\n");
                if (at < 0) break;
                WriteLine(part[cursor..at], start > 0 || cursor > 0, false);
                output.Append("  ").Append(nl);
                cursor = at + 1;
            }
            WriteLine(part[cursor..], start > 0 || cursor > 0, end == value.Length);
            if (end == value.Length) break;
            int next = end + 1;
            while (next < value.Length && value.Text[next] == '\n') next++;
            // 같은 마크다운 블록 안에서 줄바꿈 앞뒤에 글자가 있을 때만 공백 두 칸을 쓴다.
            if (CanBreak(end))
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
                    styles[j] = styles[j] with { Marks = styles[j].Marks & (shared | ~(Mark.Bold | Mark.Italic)) };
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
        if (marker == "[" || marker.StartsWith('<')) return;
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
            if (ink.Target == null && !ink.Has(Mark.Code) && rich.Text.AsSpan(start, end - start).Contains('&'))
            {
                foreach (var url in PlainUrl.Find(rich.Text, start, end))
                {
                    if (!url.TrailingReference || !url.CanWrap) continue;
                    if (cursor < url.Start) yield return (cursor, url.Start, ink);
                    bool auto = rich.Text.AsSpan(url.Start, url.End - url.Start).SequenceEqual(url.Address);
                    yield return (url.Start, url.End, ink with { Target = new(url.Address, AutoLink: auto) });
                    cursor = url.End;
                }
            }
            if (cursor < end) yield return (cursor, end, ink);
        }
    }

    // 주소 뒤의 문장 부호에 서식 기호나 역슬래시가 붙으면 다시 읽을 때 주소가 그 기호까지 삼킨다.
    private static bool CanWritePlainUrl(PlainUrl url, Rich rich, int limit)
    {
        if (url.SplitByStyle || url.TrailingReference) return false;
        if (url.LiteralEnd != limit) return true;
        for (int i = limit; i < rich.Length && !char.IsWhiteSpace(rich.Text[i]); i++)
            if (rich.Styles[i] != default || rich.Text[i] is '*' or '_' or '~') return false;
        return true;
    }

    // 안쪽 서식이 시작되거나 끝나도 공통으로 이어지는 바깥쪽 서식은 닫지 않는다.
    private static string Inline(Rich rich, Kind kind)
    {
        bool cell = kind == Kind.Cell;
        bool singleLine = cell || kind is >= Kind.H1 and <= Kind.H6;
        var spaces = cell ? null : SpaceEntities(rich);
        var output = new StringBuilder();
        var parts = new List<string>();
        var openings = new Stack<int>();
        HashSet<int>? switches = null;
        var pairs = new List<(int Open, int Close)>();
        var active = new List<(string Open, string Close)>();
        void Update(List<(string Open, string Close)> next, bool newKey = false)
        {
            int shared = 0;
            while (shared < active.Count && shared < next.Count && active[shared] == next[shared] &&
                !(newKey && next[shared].Open == "<kbd>")) shared++;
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
        bool multiline = rich.Text.Contains('\n');
        bool keyInsideLink = false;
        int linkEnd = 0, referenceEnd = 0;
        List<int>? shortcuts = null;
        void RecordShortcut(string raw, int open)
        {
            if (LabelEnd(raw, open) == raw.Length - 1) (shortcuts ??= []).Add(parts.Count);
        }
        Mark outside = Mark.Plain;
        rich = TrimMarkEdges(rich);
        foreach (var (a, z, ink) in InlineRuns(rich))
        {
            var marks = new List<(string, string)>();
            void AddMarks(Mark flags)
            {
                if (flags.HasFlag(Mark.Superscript)) marks.Add(("<sup>", "</sup>"));
                if (flags.HasFlag(Mark.Subscript)) marks.Add(("<sub>", "</sub>"));
                if (flags.HasFlag(Mark.Bold)) marks.Add(("**", "**"));
                if (flags.HasFlag(Mark.Italic)) marks.Add(("_", "_"));
                if (flags.HasFlag(Mark.Strike)) marks.Add(("~~", "~~"));
            }
            if (a < referenceEnd) continue;
            if (ink.Target is { Reference: { } use } origin && (a == 0 || !rich.Styles[a - 1].SharesTarget(origin)))
            {
                int end = z;
                while (end < rich.Length && rich.Styles[end].SharesTarget(origin)) end++;
                if ((!singleLine || !use.Raw.AsSpan().ContainsAny('\r', '\n')) && use.Matches(rich.Slice(a, end - a)))
                {
                    if (use.OuterKey) marks.Add(("<kbd>", "</kbd>"));
                    AddMarks(use.Outer);
                    Update(marks, use.OuterKey && (a == 0 || !ink.SharesKey(rich.Styles[a - 1])));
                    RecordShortcut(use.Raw, 0);
                    parts.Add(use.Raw);
                    referenceEnd = end;
                    continue;
                }
            }
            string s = rich.Text[a..z];
            // 표시 글자와 주소가 달라졌거나 일부에만 서식이 있으면 일반 링크로 둘 다 보존한다.
            string? autoUrl = ink.Target is { AutoLink: true } auto && auto.Url == s && !ink.Has(Mark.Code)
                ? auto.SourceUrl ?? ProtectReferences(auto.Url) : null;
            // 키 전체가 같은 링크에 속할 때만 링크 안에 둔다. 일부만 링크여도 키를 쪼개지 않는다.
            bool newKey = ink.IsKeycap && (a == 0 || !ink.SharesKey(rich.Styles[a - 1]));
            if (newKey)
            {
                keyInsideLink = ink.Target != null;
                for (int i = z; keyInsideLink && i < rich.Length && ink.SharesKey(rich.Styles[i]); i++)
                    keyInsideLink = rich.Styles[i].SharesTarget(ink.Target);
            }
            var inside = ink.Marks;
            if (autoUrl == null && ink.Target is { Address: { } destinationUrl } target)
            {
                // 강제 개행에 걸친 강조를 링크 직후에 다시 열면 개행 앞에 기호만 남는다.
                // 표시 글자 전체와 이웃이 공유하는 강조는 링크 바깥에서 이어 쓴다.
                if (multiline && a >= linkEnd)
                {
                    linkEnd = z;
                    outside = ink.Marks;
                    while (linkEnd < rich.Length && rich.Styles[linkEnd].SharesTarget(target))
                        outside &= rich.Styles[linkEnd++].Marks;
                    var adjacent = a > 0 ? rich.Styles[a - 1].Marks : Mark.Plain;
                    if (linkEnd < rich.Length) adjacent |= rich.Styles[linkEnd].Marks;
                    outside &= adjacent;
                }
                AddMarks(outside);
                string destination = WriteDestination(destinationUrl, target.AutoLink ? null : target.SourceUrl,
                    target.Angled, target.Title, singleLine);
                marks.Add(("[", "](" + destination + ")"));
                inside &= ~outside;
            }
            if (ink.IsKeycap) marks.Insert(keyInsideLink ? marks.Count : 0, ("<kbd>", "</kbd>"));
            AddMarks(inside);
            Update(marks, newKey);
            output.Clear();
            if (autoUrl != null) output.Append('<').Append(autoUrl).Append('>');
            else if (ink.Image is { Reference: { } rawImage, Width: null })
            {
                RecordShortcut(rawImage, 1);
                output.Append(rawImage);
            }
            else if (ink.Image is { Width: not null } resized)
                output.Append(WriteImageTag(resized));
            else if (ink.Image is { } image)
            {
                var alt = Regex.Replace(image.Alt.ReplaceLineEndings(" "), @"[\\\[\]*_`~<&]", @"\$0");
                string path = WriteDestination(image.Target, image.SourceTarget, image.Angled,
                    image.Title == "" ? null : image.Title, singleLine);
                output.Append($"![{alt}]({path})");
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
                    if (ink.Link == null && PlainUrl.At(rich.Text, a + i, z, runStart: a) is { } address)
                    {
                        if (!CanWritePlainUrl(address, rich, z))
                        {
                            // 서식으로 끊기거나 꺾쇠로 감쌀 수 없는 주소는 자동 링크의 시작만 막고 글자를 보존한다.
                            int separator = s.IndexOfAny([':', '.'], i);
                            output.Append(s, i, separator - i).Append('\\').Append(s[separator]);
                            i = separator;
                            continue;
                        }
                        output.Append(rich.Text, a + i, address.LiteralEnd - a - i);
                        i = address.LiteralEnd - a - 1;
                        // 글자로 쓴 <br>는 닫는 꺾쇠만 보호한다. 여는 쪽에 쓰면 주소에 역슬래시가 붙는다.
                        if (i + 1 < s.Length && s[i + 1] == '<' && BreakTag.Match(s, i + 1) is { Success: true } tag)
                        {
                            output.Append(s, i + 1, tag.Length - 1).Append(@"\>");
                            i += tag.Length;
                        }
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
        // [가]와 [나] 사이 공백을 지우면 [가][나]는 하나의 다른 링크가 된다.
        // 이 경계에서만 앞쪽 단축형을 [가][]로 써서 두 대상과 문구를 지킨다.
        if (shortcuts != null)
            foreach (int index in shortcuts)
                if (index + 1 < parts.Count && parts[index + 1] is ['[' or '(', ..])
                    parts[index] += "[]";
        return string.Concat(parts);
    }
}
