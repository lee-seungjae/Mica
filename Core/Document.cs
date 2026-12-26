using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Oonmo;

public enum Kind { Body, H1, H2, H3, H4, H5, H6, Bullet, Number, Task, Quote, Code, Rule, Cell }
[Flags] public enum Mark { Plain = 0, Bold = 1, Italic = 2, Strike = 4, Code = 8, Superscript = 16, Subscript = 32 }

// 글자 서식이 같아도 바로 이웃한 두 키는 따로 그린다. 한 키 안의 글자만 같은 인스턴스를 쓴다.
internal sealed record Keycap;

// 링크의 글자들이 주소와 제목을 공유한다. 제목에는 원문의 구분 기호와 앞 공백도 포함한다.
internal sealed record LinkTarget(string Url, string? Title = null, bool Angled = false, bool AutoLink = false,
    string? SourceUrl = null)
{
    internal ReferenceUse? Reference { get; init; }
    // 문자 참조를 풀면 표시 글자와 원문의 길이가 달라질 수 있다.
    internal int SourceLength => (SourceUrl ?? Url).Length;
    // 꺾쇠 안의 글자를 보존하면서 화면에서 사용할 목적지만 따로 구한다.
    internal string? Address => AutoLink ? PlainUrl.AngleDestination(Url) : Url;
    internal string? TitleText => Markdown.DecodeLinkTitle(Title);
}

public readonly record struct Ink(Mark Marks, string? Link = null, DocumentImage? Image = null)
{
    internal Keycap? Key { get; init; }
    public bool IsKeycap => Key != null;
    public bool SharesKey(Ink other) => ReferenceEquals(Key, other.Key);
    internal LinkTarget? Target { get; init; } = Link == null ? null : new(Link);
    public bool HasLinkSyntax => Target != null;
    public string? Link
    {
        get => Target?.Address;
        init => Target = value == null ? null : new(value);
    }

    // 주소가 같아도 연속한 자동 링크나 참조형 링크는 개별적으로 편집한다.
    internal bool SharesTarget(LinkTarget? target) =>
        target is { AutoLink: true } or { Reference: not null } ? ReferenceEquals(Target, target) : Target == target;
    internal Ink Common(Ink other) => new Ink(Marks & other.Marks)
    {
        Target = SharesTarget(other.Target) ? Target : null,
        Key = SharesKey(other) ? Key : null
    };
    public bool Has(Mark flag) => (Marks & flag) != 0;
    public Ink Set(Mark flag, bool on) => this with { Marks = on ? Marks | flag : Marks & ~flag };
}

// 위치는 .NET 문자열과 입력기가 쓰는 UTF-16 단위로 센다. 마크다운 서식 기호는 위치 계산에서 제외한다.
public sealed record Rich(string Text, ImmutableArray<Ink> Styles)
{
    public static Rich Plain(string text, Ink ink = default) =>
        new(text, [.. Enumerable.Repeat(ink with { Image = null }, text.Length)]);
    public int Length => Text.Length;
    public DocumentImage? OnlyImage => Length == 1 ? Styles[0].Image : null;
    public bool HasImages => Text.Contains('\uFFFC') && Styles.Any(s => s.Image != null);
    public IEnumerable<(int Offset, DocumentImage Image)> Images()
    {
        for (int i = Text.IndexOf('\uFFFC'); i >= 0; i = Text.IndexOf('\uFFFC', i + 1))
            if (Styles[i].Image is { } image) yield return (i, image);
    }
    public string PlainText => HasImages
        ? string.Concat(Runs().Select(r => r.Style.Image?.Alt ?? Text[r.Start..r.End])) : Text;
    public Rich Slice(int start, int length) => new(Text.Substring(start, length), Styles.Slice(start, length));
    public Rich Tail(int start) => Slice(start, Length - start);
    public static Rich operator +(Rich a, Rich b) => new(a.Text + b.Text, a.Styles.AddRange(b.Styles));

    // 같은 클립보드 조각을 연달아 붙여넣어도 원본과 복사본의 키가 하나로 합쳐지지 않게 한다.
    internal Rich CopyKeycaps()
    {
        ImmutableArray<Ink>.Builder? copy = null;
        for (int i = 0; i < Length; i++)
        {
            if (!Styles[i].IsKeycap) continue;
            copy ??= Styles.ToBuilder();
            var key = i > 0 && Styles[i].SharesKey(Styles[i - 1]) ? copy[i - 1].Key : new Keycap();
            copy[i] = Styles[i] with { Key = key };
        }
        return copy == null ? this : this with { Styles = copy.ToImmutable() };
    }

    // 표시 글자를 편집했을 때 이전 자동 링크의 주소로 잘못 연결되지 않게 한다.
    internal Rich UpdateAutoLinks()
    {
        ImmutableArray<Ink>.Builder? updated = null;
        for (int i = 0; i < Length;)
        {
            if (Styles[i].Target is not { AutoLink: true } target) { i++; continue; }
            int start = i++;
            while (i < Length && Styles[i].SharesTarget(target)) i++;
            if (Text.AsSpan(start, i - start).SequenceEqual(target.Url)) continue;
            string label = Text[start..i];
            if (target.Angled && label.StartsWith("www.", StringComparison.Ordinal)) label = "http://" + label;
            if (label == target.Url) continue;
            updated ??= Styles.ToBuilder();
            var replacement = PlainUrl.IsAngleAddress(label)
                ? new LinkTarget(label, Angled: target.Angled, AutoLink: true) : null;
            for (int j = start; j < i; j++) updated[j] = Styles[j] with { Target = replacement };
        }
        return updated == null ? this : this with { Styles = updated.ToImmutable() };
    }

    public IEnumerable<(int Start, int End, Ink Style)> Runs()
    {
        for (int i = 0, end; i < Length; i = end)
        {
            for (end = i + 1; end < Length && Styles[i].Image == null && Styles[i].Marks == Styles[end].Marks &&
                Styles[end].Image == null && Styles[end].SharesKey(Styles[i]) && Styles[end].SharesTarget(Styles[i].Target); end++) { }
            yield return (i, end, Styles[i]);
        }
    }
}

// 한 문단 안에서 원문의 줄 경계는 화면에 공백이나 줄바꿈 한 글자로 표시한다.
// 강조나 인라인 코드로 연결된 줄은 Raw에 내부 개행까지 함께 보관한다.
// 편집과 검색·치환 모두 여는 기호와 닫는 기호 중 한쪽만 원문으로 남기지 않도록 한다.
internal readonly record struct SourceLine(int Start, int Length, string Raw, string Eol);

// 저장 전에는 원본 파일 바이트를 공유한다. 저장 후에는 문서를 옮기거나 실행 취소해도
// 상대 경로의 기준과 같은 폴더 안의 원본 문서를 구분할 수 있도록 폴더와 문서 이름을 기억한다.
public sealed record DocumentImage(string Alt, string Target)
{
    public string Target
    {
        get;
        init
        {
            if (field != value) { SourceTarget = null; Reference = null; }
            field = value;
        }
    } = Target;
    internal string? Reference { get; init; }
    internal string? SourceTarget { get; init; }
    internal bool Angled { get; init; }
    public int? Width { get; init; }
    public const int MinimumWidth = 16;
    public ImmutableArray<byte> Data { get; init; } = [];
    public string? Directory { get; init; }
    public string? DocumentName { get; init; }
    internal string Title { get; init; } = "";

    // 개체 대체 문자는 이미지 앞뒤의 두 캐럿 위치를 구분할 때만 쓴다.
    public Rich AsRich(Ink parent = default) => new("\uFFFC", [parent with { Image = this }]);
}

// Eol에는 다음 블록까지의 줄바꿈과 빈 줄이 모두 들어 있다.
public sealed record Block(Kind Leaf, Rich Content, string Eol, string? Source = null, string Language = "")
{
    public ImmutableArray<PathStep> Path { get; init; } = [];
    internal ImmutableArray<SourceLine> Lines { get; init; } = [];
    internal string? UnclosedFence { get; init; }
    internal bool IndentedCode { get; init; }
    internal bool OriginalTightStart { get; init; }
    internal ImmutableArray<string> Margins { get; init; } = [];
    internal string? OriginalPrefix { get; init; }
    internal string? Divider { get; init; }
    internal string? Extra { get; init; }

    // 아래 표시 값은 경로를 확정할 때 계산한다. 복구본이나 편집 명령에 따로 쓰지 않는다.
    public TableCell? Cell { get; internal init; }
    public ImmutableArray<ItemMarker> Markers { get; internal init; } = [];
    public int ItemLevel => Path.LastIndexOfKind(ContainerKind.Item);
    public bool InList => ItemLevel >= 0;
    public bool Quoted => Path.Any(s => s.Kind == ContainerKind.Quote);
    public bool IsList => Path is [.., { Kind: ContainerKind.Item, IsStart: true }];
    internal bool StartsItem => Path.Any(s => s is { Kind: ContainerKind.Item, IsStart: true });
    public int Depth => Math.Max(0, Path.Count(s => s.Kind == ContainerKind.Item) - 1);
    public ItemMarker? Marker => Markers.IsEmpty ? null : Markers[^1];
    public bool Done => Marker?.Done == true;
    public int Number => Marker?.Number ?? 1;
    internal char NumberDelimiter => Marker is { Ordered: true } marker ? marker.Symbol : '.';
    public string NumberMarker => $"{Number}{NumberDelimiter}";
    public bool IsImageParagraph => Leaf == Kind.Body && Content.OnlyImage != null;

    // 편집 명령에서 쓰는 기존 문단 스타일은 내용 종류와 가장 안쪽 단계에서 구한다.
    public Kind Kind => Leaf != Kind.Body ? Leaf :
        Path is [.., { Kind: ContainerKind.Quote }] ? Kind.Quote :
        IsList ? Marker?.Style ?? Kind.Bullet : Kind.Body;
    public string Text => Content.Text;
    public int Length => Content.Length;
    public bool IsMermaid => Kind == Kind.Code && Language.Equals("mermaid", StringComparison.OrdinalIgnoreCase);
    public Block Edit(Rich value)
    {
        value = value.UpdateAutoLinks();
        var next = this with { Content = value, Source = null };
        if (Lines.IsEmpty) return next;
        int delta = value.Length - Length;
        bool Same(int a, int b) => Text[a] == value.Text[b] && Content.Styles[a] == value.Styles[b];
        int prefix = 0, end = Length;
        while (prefix < Math.Min(Length, value.Length) && Same(prefix, prefix)) prefix++;
        while (end > prefix && end + delta > prefix && Same(end - 1, end - 1 + delta)) end--;
        var kept = ImmutableArray.CreateBuilder<SourceLine>();
        foreach (var line in Lines)
        {
            // 두 줄을 합칠 때 양쪽 줄의 원문을 모두 무효화하도록 경계 문자까지 포함한다.
            if (line.Eol.Length > 0 && line.Start + line.Length < prefix) kept.Add(line);
            else if (line.Start > end) kept.Add(line with { Start = line.Start + delta });
        }
        return next with { Lines = kept.ToImmutable() };
    }
    // 클립보드는 원본 문서의 정의를 가져가지 않는다. 같은 이름이 있는 문서에서도 원래 주소를 쓴다.
    internal Block DetachReferences()
    {
        ImmutableArray<Ink>.Builder? styles = null;
        for (int i = 0; i < Length; i++)
        {
            var ink = Content.Styles[i];
            if (ink.Target?.Reference == null && ink.Image?.Reference == null) continue;
            styles ??= Content.Styles.ToBuilder();
            if (ink.Target?.Reference != null) ink = ink with { Target = ink.Target with { Reference = null } };
            if (ink.Image?.Reference != null) ink = ink with { Image = ink.Image with { Reference = null } };
            styles[i] = ink;
        }
        return styles == null ? this : this with
        {
            Content = Content with { Styles = styles.ToImmutable() }, Source = null, Lines = []
        };
    }

    public Block WithImage(int at, DocumentImage image)
    {
        var ink = Content.Styles[at];
        if (ink.Image == null) throw new ArgumentException("이미지 위치가 아닙니다.", nameof(at));
        // 경로 기준만 연결하는 경우에는 원래 참조를 유지한다.
        bool same = ink.Image.Target == image.Target && ink.Image.Alt == image.Alt &&
            ink.Image.Title == image.Title && ink.Image.Width == image.Width && ink.Image.Data == image.Data;
        if (!same) image = image with { Reference = null };
        var content = Content with { Styles = Content.Styles.SetItem(at, ink with { Image = image }) };
        return same ? this with { Content = content } : Edit(content);
    }
    internal Block As(Kind kind, bool done = false, int number = 1, char delimiter = '.')
    {
        var path = Path;
        if (Leaf == Kind.Cell) path = path[..^1];
        if (kind is Kind.Bullet or Kind.Number or Kind.Task)
        {
            if (IsList) path = path[..^2];
            path = [.. path, PathStep.ListStart(new(kind == Kind.Number ? delimiter : '-', number)),
                PathStep.Item(kind == Kind.Task ? done : null)];
            kind = Kind.Body;
        }
        else if (kind == Kind.Quote)
        {
            path = [.. path, PathStep.Quote];
            kind = Kind.Body;
        }
        // 본문은 다시 쓰되 항목의 첫 줄 여백은 남긴다. 글머리 뒤에 인용이 올 수도 있다.
        bool keepMargin = StartsItem && !Margins.IsEmpty;
        return new(kind, kind == Kind.Code ? Rich.Plain(Text) : Content, Eol)
        {
            Path = path,
            OriginalPrefix = keepMargin ? OriginalPrefix : null,
            Margins = keepMargin ? Margins[..1] : []
        };
    }
}

public sealed record Document
{
    public ImmutableList<Block> Blocks { get; }
    public string NewLine { get; }
    public string Preamble { get; }
    public Frontmatter? Frontmatter => Oonmo.Frontmatter.From(Preamble);
    // 소스 문서는 한 블록이 물리적인 한 줄이다. 이미지 바이트는 텍스트와 별도로 공유한다.
    internal ImmutableArray<DocumentImage> SourceImages { get; init; }
    public bool IsSource => !SourceImages.IsDefault;
    // 정의는 편집할 글자에 포함하지 않는다. 블록이 삭제돼도 정의 자체는 문서에 남는다.
    internal ImmutableArray<DefinitionGap> Definitions { get; init; } = [];
    internal string? Verbatim { get; init; }

    // 블록 수가 바뀌는 편집은 Change에서 정의의 위치도 옮긴다.
    internal Document WithBlocks(ImmutableList<Block> blocks) =>
        new(blocks, NewLine, Preamble) { Definitions = Definitions };

    public Document WithImageBindings(ImmutableList<Block> blocks) =>
        new(blocks, NewLine, Preamble, true) { Verbatim = Verbatim, Definitions = Definitions };
    public string Text { get; }

    public Document(ImmutableList<Block> blocks, string newLine, string preamble = "")
        : this(blocks, newLine, preamble, false) { }

    private Document(ImmutableList<Block> blocks, string newLine, string preamble, bool contentOnly)
    {
        NewLine = newLine;
        Preamble = preamble;
        Blocks = contentOnly ? blocks : ContainerPaths.Resolve(blocks, newLine);
        Text = string.Join('\n', Blocks.Select(b => b.Text));
    }

    internal static Document SourceLines(ImmutableList<Block> blocks, string newLine, ImmutableArray<DocumentImage> images) =>
        new(blocks, newLine, "", true) { SourceImages = images };

    // 복사한 조각의 양 끝이 문장 중간이었는지 기억한다. 한쪽에 이미지만 남아도
    // 원래부터 독립된 문단이었을 때에만 붙여넣을 문장을 나눈다.
    internal bool StartsInline { get; init; }
    internal bool EndsInline { get; init; }
    public string PlainText => string.Concat(Blocks.Select((block, i) =>
        (i == 0 ? "" : block.Cell is { Column: > 0 } ? "\t" : "\n") + block.Content.PlainText));
    public int Start(int index) => Blocks.Take(index).Sum(b => b.Length + 1);

    // GitHub처럼 서식 기호와 링크 주소를 제외한 제목의 표시 글자로 앵커를 만든다.
    private static string HeadingId(string text)
    {
        var id = new StringBuilder();
        foreach (var rune in text.Trim().EnumerateRunes())
        {
            if (rune.Value == ' ') id.Append('-');
            else if (rune.Value is '-' or '_' || Rune.IsLetter(rune) || Rune.IsNumber(rune) ||
                Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or
                    UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
                id.Append(Rune.ToLowerInvariant(rune));
        }
        return id.ToString();
    }

    public int? FindHeading(string anchor)
    {
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Blocks.Count; i++)
        {
            var block = Blocks[i];
            if (block.Kind is < Kind.H1 or > Kind.H6) continue;
            string name = HeadingId(block.Text);
            string id = name;
            // 실제 제목이 '예시-1'인 경우도 있으므로 앞에서 배정한 앵커를 모두 건너뛴다.
            int suffix = used.GetValueOrDefault(name);
            while (!used.TryAdd(id, 0)) id = $"{name}-{++suffix}";
            used[name] = suffix;
            if (id.Equals(anchor, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return null;
    }

    public (int Index, int Offset) Locate(int position)
    {
        position = Math.Clamp(position, 0, Text.Length);
        for (int i = 0; i < Blocks.Count; i++)
        {
            if (position <= Blocks[i].Length) return (i, position);
            position -= Blocks[i].Length + 1;
        }
        throw new InvalidOperationException();
    }

    public int ContainerStart(int index, int level)
    {
        while (!Blocks[index].Path[level].IsStart) index--;
        return index;
    }

    public int ContainerEnd(int index, int level)
    {
        while (++index < Blocks.Count && Blocks[index].Path.Shared() > level) { }
        return index;
    }

    public int SubtreeEnd(int index) => Blocks[index].ItemLevel is >= 0 and var d
        ? ContainerEnd(index, d) : index + 1;

    // 조각의 맨 앞에서 잘린 시작 속성을 이전 문서에서 가져온다.
    internal ImmutableArray<PathStep> OpenAt(int index)
    {
        var path = Blocks[index].Path;
        if (path.Shared() == 0) return path;
        var result = path.ToBuilder();
        int shared = path.Shared();
        for (int d = 0; d < shared; d++)
            result[d] = Blocks[ContainerStart(index, d)].Path[d];
        return result.MoveToImmutable();
    }

    // 교체한 구간 안에서 원래 블록을 다시 붙일 때 끊어진 바깥 단계도 함께 복구한다.
    internal Block Reconnect(int index, Block block, Block previous)
    {
        var path = block.Path;
        int shared = path.Shared(), keep = 0;
        while (keep < shared && keep < previous.Path.Length && path[keep].Kind == previous.Path[keep].Kind) keep++;
        if (keep == shared) return block;
        var original = OpenAt(index);
        return block with { Path = [.. path[..keep], .. original[keep..shared], .. path[shared..]] };
    }

    private int SurvivingPrefix(int start, int index)
    {
        int keep = Blocks[index].Path.Shared();
        for (int i = start; i < index && keep > 0; i++) keep = Math.Min(keep, Blocks[i].Path.Shared());
        return keep;
    }

    internal Block AfterRemoval(int start, int index)
    {
        var b = Blocks[index];
        int keep = SurvivingPrefix(start, index);
        return keep == b.Path.Shared() ? b : b with { Path = [.. b.Path[..keep], .. OpenAt(index)[keep..]] };
    }

    // 삭제된 항목의 후속 문단은 그 글머리를 이어받지만, 자식 목록은 한 단계 올라온다.
    // 여러 조상이 함께 사라지면 원래 경로의 인덱스를 쓸 수 있도록 안쪽부터 처리한다.
    private void PromoteChildren(ImmutableList<Block>.Builder blocks, int old, int right, int keep)
    {
        var path = Blocks[old].Path;
        int limit = Math.Min(path.Shared(), path.LastIndexOfKind(ContainerKind.List));
        for (int level = limit - 1; level >= keep; level--)
        {
            if (path[level].Kind != ContainerKind.Item) continue;
            int end = ContainerEnd(old, level);
            int newEnd = right + (end - old);
            for (int i = right; i < newEnd; i++)
                blocks[i] = blocks[i] with { Path = blocks[i].Path.RemoveRange(level - 1, 2) };

            // 승격한 목록과 원래 형제의 기호가 다를 수 있다. 같은 기호는 JoinLists에서 합친다.
            if (end < Blocks.Count && Blocks[end].Path.Shared() == level)
            {
                var next = Blocks[end];
                var marker = next.Markers.First(m => m.Level == level);
                blocks[newEnd] = next with
                {
                    Path = next.Path.SetItem(level - 1, PathStep.ListStart(new(marker.Symbol, marker.Number)))
                };
            }
        }
    }

    public Document Change(int start, int count, params IEnumerable<Block> replacement)
    {
        var blocks = Blocks.ToBuilder();
        blocks.RemoveRange(start, count);
        blocks.InsertRange(start, replacement);
        int added = blocks.Count - (Blocks.Count - count);
        if (count == 1 && added == 1 && Blocks[start].Path == blocks[start].Path &&
            Blocks[start].Leaf == blocks[start].Leaf && Blocks[start].Cell == blocks[start].Cell)
        {
            if (blocks[start].Markers != Blocks[start].Markers)
                blocks[start] = blocks[start] with { Markers = Blocks[start].Markers };
            return new(blocks.ToImmutable(), NewLine, Preamble, true) { Definitions = Definitions };
        }

        // 삭제 또는 분리로 시작 블록이 사라진 단계만 오른쪽 첫 블록에서 다시 연다.
        int right = start + added;
        if (right < blocks.Count)
        {
            int old = start + count;
            var path = blocks[right].Path;
            int shared = path.Shared();
            int surviving = SurvivingPrefix(start, old);
            int keep = surviving;
            for (int i = start; i < right && keep > 0; i++) keep = Math.Min(keep, blocks[i].Path.Shared());
            // 원래의 첫 블록이 그 자리에 남거나 그 단계에서 삽입한 경우에는 구간을 계속 잇는다.
            if (added > 0)
            {
                var left = blocks[right - 1].Path;
                while (keep < shared && keep < left.Length && left[keep].Kind == path[keep].Kind &&
                    (keep != 0 || count != 0 || !left[keep].IsStart))
                {
                    // 한 항목의 글머리만 바꿔도 오른쪽 형제는 원래 목록의 기호를 유지한다.
                    if (keep + 1 == shared && path[keep].Kind == ContainerKind.List)
                    {
                        int origin = right - 1;
                        while (origin >= 0 && blocks[origin].Path.Length > keep && !blocks[origin].Path[keep].IsStart)
                            origin--;
                        if (origin < 0 || blocks[origin].Path.Length <= keep ||
                            blocks[origin].Path[keep].List?.Marker != Blocks[old].Markers.First(m => m.Level == keep + 1).Symbol)
                            break;
                    }
                    keep++;
                }
            }
            if (keep < shared)
            {
                var open = OpenAt(old);
                if (added > 0 && keep + 1 == shared && open[keep].List is { Ordered: true } list)
                {
                    // 첫 항목이 교체 범위 밖이거나 같은 경로로 남으면 뒤쪽 목록은 분리 전 표시 번호로 시작한다.
                    int first = ContainerStart(old, keep);
                    if (first < start || first == start && blocks[start].Path.SequenceEqual(Blocks[start].Path))
                    {
                        int number = Blocks[old].Markers.First(m => m.Level == shared).Number;
                        open = open.SetItem(keep, PathStep.ListStart(list with { First = number }));
                    }
                }
                blocks[right] = blocks[right] with { Path = [.. path[..keep], .. open[keep..]] };
                PromoteChildren(blocks, old, right, Math.Max(keep, surviving));
            }
        }
        if (blocks.Count == 0) blocks.Add(new(Kind.Body, Rich.Plain(""), ""));
        var definitions = Definitions;
        if (!definitions.IsEmpty && count != added)
        {
            int Move(int at) => at == 0 ? 0 : at == Blocks.Count ? blocks.Count :
                at <= start ? at : at >= start + count ? at + added - count : start + added;
            definitions = [.. definitions.Select(d => d with { Before = Move(d.Before) })];
        }
        return new(ContainerPaths.JoinLists(blocks), NewLine, Preamble) { Definitions = definitions };
    }
}
