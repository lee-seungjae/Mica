using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Oonmo;

public enum FrontKind { Text, Number, Boolean, Sequence, Mapping, Literal, Alias }

// 컬렉션의 자식은 원문 순서다. 매핑에서는 키와 값이 번갈아 나온다.
public sealed record FrontValue(FrontKind Kind, string Text, int Start, int End, ImmutableArray<FrontValue> Children)
{
    internal ScalarStyle Style { get; init; }
    internal bool Flow { get; init; }
    public bool IsKey { get; internal init; }
    public bool Checked => Kind == FrontKind.Boolean && Text.Equals("true", StringComparison.OrdinalIgnoreCase);
}

// YAML을 문서 객체로 역직렬화하거나 별칭을 펼치지 않고 편집에 필요한 토큰 위치만 읽는다.
public sealed class Frontmatter
{
    private static readonly ConditionalWeakTable<string, Frontmatter> Cache = new();
    private readonly string raw;
    private readonly int start, close, after;
    private readonly string nl;
    private readonly FrontValue? root;
    public string? Error { get; }
    public ImmutableArray<FrontValue> Items => root?.Children ?? [];
    public int Columns => Items.Length / 2;
    public bool CanArrange => root is { Flow: false } && Items.Where(v => v.IsKey).All(v =>
        v.Start == start || raw[v.Start - 1] is '\n' or '\r');
    public int BodyStart => after;
    public string Content => raw[start..close];

    internal static Frontmatter? From(string prefix) =>
        prefix.StartsWith("---", StringComparison.Ordinal) ? Cache.GetValue(prefix, s => new(s)) : null;

    // 맨 첫 줄과 들여쓰지 않은 닫는 구분자만 인정한다.
    internal static (int Opening, int Close, int After) Fence(string text)
    {
        if (!text.StartsWith("---", StringComparison.Ordinal)) return default;
        int opening = text.AsSpan().IndexOfAny('\r', '\n');
        if (opening < 0 || !text.AsSpan(0, opening).TrimEnd(" \t").SequenceEqual("---")) return default;
        for (int at = Next(text, opening); at < text.Length;)
        {
            int n = text.AsSpan(at).IndexOfAny('\r', '\n');
            int end = n < 0 ? text.Length : at + n;
            var line = text.AsSpan(at, end - at).TrimEnd(" \t");
            if (line.SequenceEqual("---") || line.SequenceEqual("...")) return (opening, at, Next(text, end));
            at = Next(text, end);
        }
        return default;
    }

    private static int Next(string text, int end) => end == text.Length ? end :
        end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);

    private Frontmatter(string prefix)
    {
        raw = prefix;
        (int opening, close, after) = Fence(prefix);
        start = Next(raw, opening);
        nl = raw[opening..start];
        if (after == 0) { Error = "닫는 구분자가 없습니다."; return; }
        var content = Content;
        // 구분선 사이에 있는 일반 마크다운 링크의 https:// 등은 속성 구분자가 아니다.
        if (!content.Contains(':') || !content.AsSpan().TrimStart().StartsWith("{") && !Regex.IsMatch(content, @":\s"))
            return;

        try
        {
            var parser = new Parser(new StringReader(content));
            parser.Consume<StreamStart>();
            parser.Consume<DocumentStart>();
            var value = Read(parser, 0, []);
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            if (value.Kind == FrontKind.Mapping) root = value;
        }
        catch (YamlException ex) { Error = $"YAML {ex.Start.Line + 1}행의 문법을 확인해 주세요."; }
        catch (InvalidDataException ex) { Error = ex.Message; }
        // YamlDotNet은 잘못된 들여쓰기, 유니코드 이스케이프, 태그 URI에서 일반 예외도 던진다.
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Error = "YAML 문법을 확인해 주세요.";
        }
    }

    private static readonly Regex Number = new(@"^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z",
        RegexOptions.NonBacktracking);

    private FrontValue Read(IParser parser, int depth, HashSet<AnchorName> anchors)
    {
        if (depth > 32) throw new InvalidDataException("중첩이 깊은 YAML은 소스에서 편집하세요.");
        var node = parser.Consume<ParsingEvent>();
        int from = start + (int)node.Start.Index;
        int to = start + (int)node.End.Index;
        // 참조 대상을 펼치지 않고 정의 순서만 확인한다. 열 이동이나 삭제로 끊긴 참조도 여기서 거른다.
        if (node is NodeEvent { Anchor.IsEmpty: false } definition) anchors.Add(definition.Anchor);
        if (node is AnchorAlias alias && !anchors.Contains(alias.Value))
            throw new InvalidDataException("별칭보다 앞에 해당 앵커가 있어야 합니다.");
        if (node is Scalar scalar)
        {
            var kind = scalar.Style switch
            {
                ScalarStyle.Literal or ScalarStyle.Folded => FrontKind.Literal,
                ScalarStyle.Plain when bool.TryParse(scalar.Value, out _) => FrontKind.Boolean,
                ScalarStyle.Plain when Number.IsMatch(scalar.Value) => FrontKind.Number,
                _ => FrontKind.Text
            };
            if (!scalar.Tag.IsEmpty || !scalar.Anchor.IsEmpty) kind = FrontKind.Alias;
            return new(kind, scalar.Value, from, to, []) { Style = scalar.Style };
        }
        if (node is AnchorAlias) return new(FrontKind.Alias, raw[from..to], from, to, []);
        bool map = node is MappingStart;
        if (!map && node is not SequenceStart) throw new InvalidDataException("YAML 키와 값을 확인해 주세요.");
        bool flow = node is MappingStart { Style: MappingStyle.Flow } or SequenceStart { Style: SequenceStyle.Flow };
        var children = ImmutableArray.CreateBuilder<FrontValue>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (parser.Current is not (MappingEnd or SequenceEnd))
        {
            if (map)
            {
                var key = Read(parser, depth + 1, anchors);
                if (key.Kind is not (FrontKind.Text or FrontKind.Boolean or FrontKind.Number) || string.IsNullOrWhiteSpace(key.Text))
                    throw new InvalidDataException("속성 이름은 비어 있지 않은 문자열이어야 합니다.");
                if (!keys.Add(key.Text)) throw new InvalidDataException("중복된 속성 이름을 확인해 주세요.");
                children.Add(key with { IsKey = true, Kind = FrontKind.Text });
            }
            children.Add(Read(parser, depth + 1, anchors));
        }
        var end = parser.Consume<ParsingEvent>();
        to = start + (int)end.Start.Index;
        if (flow && to < close && raw[to] is ']' or '}') to++;
        else if (children.Count > 0)
        {
            // 블록 컬렉션의 종료 이벤트는 다음 키에서 온다. 사이의 주석과 빈 줄은 교체하지 않는다.
            to = children[^1].End;
            while (to > from && char.IsWhiteSpace(raw[to - 1])) to--;
        }
        return new(map ? FrontKind.Mapping : FrontKind.Sequence, raw[from..to], from, to,
            children.ToImmutable()) { Flow = flow };
    }

    // 이모지 등 보조 평면 문자는 서로게이트 두 개로 이스케이프하지 않고 원문으로 쓴다.
    private static string Quote(string value) => "\"" + Regex.Replace(value,
        @"[""\\\x00-\x1f\x7f-\x9f\u2028\u2029\ufeff]", m => m.Value[0] switch
        {
            '"' => "\\\"", '\\' => "\\\\", '\n' => "\\n", '\r' => "\\r", '\t' => "\\t",
            var c => $"\\u{(int)c:X4}"
        }) + "\"";

    private static string Format(FrontValue node, string text)
    {
        if (node.Kind == FrontKind.Number)
        {
            if (!Number.IsMatch(text)) throw new InvalidDataException("숫자를 입력해 주세요.");
            return text;
        }
        if (node.Kind == FrontKind.Boolean && !bool.TryParse(text, out _))
            throw new InvalidDataException("true 또는 false를 입력해 주세요.");
        if (node.Style == ScalarStyle.SingleQuoted && !text.AsSpan().ContainsAny('\n', '\r'))
            return "'" + text.Replace("'", "''") + "'";
        if (node.Style == ScalarStyle.DoubleQuoted || text.Length == 0 || text.Trim() != text ||
            "-?:,[]{}#&*!|>'\"%@\u0060".Contains(text[0]) || text.Any(char.IsControl) ||
            text.IndexOfAny([',', '[', ']', '{', '}', '#', ':']) >= 0 || text == "...") return Quote(text);
        return text;
    }

    private static bool Contains(ImmutableArray<FrontValue> items, FrontValue target)
    {
        foreach (var value in items)
            if (ReferenceEquals(value, target) || Contains(value.Children, target)) return true;
        return false;
    }

    internal string Replace(FrontValue node, string text)
    {
        if (node.Text == text) return raw;
        if (!Contains(Items, node)) throw new InvalidDataException("편집 중인 속성이 바뀌었습니다.");
        if (node.IsKey && string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("속성 이름을 입력해 주세요.");
        if (node.Kind == FrontKind.Alias) throw new InvalidDataException("태그와 별칭은 소스에서 편집하세요.");
        string replacement;
        if (node.Kind == FrontKind.Literal)
        {
            int end = raw.AsSpan(node.Start, node.End - node.Start).IndexOfAny('\r', '\n');
            string head = raw.Substring(node.Start, end);
            int comment = head.IndexOf('#');
            string suffix = comment < 0 ? "" : " " + head[comment..];
            string indent = Regex.Match(raw[Next(raw, node.Start + end)..node.End], @"(?m)^ +(?=\S)").Value;
            if (indent == "") indent = "  ";
            string value = text.ReplaceLineEndings("\n");
            string marker = value.EndsWith("\n\n", StringComparison.Ordinal) ? "|+" : value.EndsWith('\n') ? "|" : "|-";
            replacement = marker + suffix + nl + string.Concat(value.Split('\n').SkipLast(value.EndsWith('\n') ? 1 : 0)
                .Select(line => indent + line + nl));
        }
        else if (node.Kind is FrontKind.Sequence or FrontKind.Mapping)
            replacement = text.ReplaceLineEndings(nl);
        else
            replacement = (node.Start == node.End ? " " : "") + Format(node, text);
        string changed = raw[..node.Start] + replacement + raw[node.End..];
        if (node.Kind is FrontKind.Sequence or FrontKind.Mapping && From(changed) is { Error: null } next)
        {
            // 한 컬렉션의 편집으로 다른 속성을 추가하거나 형제 노드까지 흡수하지 못하게 한다.
            if (!SameStructure(Items, next.Items, node))
                throw new InvalidDataException("이 셀의 배열 또는 객체 구조를 확인해 주세요.");
        }
        return changed;
    }

    private static bool SameStructure(ImmutableArray<FrontValue> before, ImmutableArray<FrontValue> after, FrontValue target)
    {
        if (before.Length != after.Length) return false;
        for (int i = 0; i < before.Length; i++)
        {
            var a = before[i];
            var b = after[i];
            if (a.Kind != b.Kind) return false;
            if (ReferenceEquals(a, target)) continue;
            if (a.Children.IsEmpty && a.Text != b.Text || !SameStructure(a.Children, b.Children, target)) return false;
        }
        return true;
    }

    internal string Add()
    {
        if (!CanArrange) throw new InvalidDataException("이 YAML 형식은 소스에서 속성을 추가하세요.");
        string key = "property";
        for (int i = 2; Items.Any(n => n.IsKey && n.Text == key); i++) key = "property" + i;
        return raw[..close] + key + ": \"\"" + nl + raw[close..];
    }

    internal string Arrange(int column, int step)
    {
        if (!CanArrange || (uint)column >= Columns || (uint)(column + step) >= Columns || Math.Abs(step) > 1)
            throw new InvalidDataException("이 열은 이동하거나 삭제할 수 없습니다.");
        if (step == 0 && Columns == 1) return Remove();
        // 키 바로 앞의 주석은 해당 열을 따르고, 문서 첫머리와 마지막 주석은 제자리에 둔다.
        int At(int i)
        {
            int pos = i == Columns ? close : Items[2 * i].Start;
            if (i == 0) return pos;
            while (pos > start)
            {
                int end = pos - 1;
                if (raw[end] == '\n' && end > start && raw[end - 1] == '\r') end--;
                int line = raw.AsSpan(0, end).LastIndexOfAny('\n', '\r') + 1;
                if (raw[line] != '#') break;
                pos = line;
            }
            return pos;
        }
        int first = step < 0 ? column - 1 : column;
        int a = At(first), b = At(first + 1);
        if (step == 0) return raw[..a] + raw[b..];
        int c = At(first + 2);
        return raw[..a] + raw[b..c] + raw[a..b] + raw[c..];
    }

    internal string Remove() => raw[after..];
}
