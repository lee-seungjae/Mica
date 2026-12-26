using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;

namespace Oonmo;

// 저장용 마크다운은 편집한 줄을 정규화하며 마지막 빈 문단도 생략할 수 있다.
// 복구에는 편집 중인 블록과 서식 구간, 원문 정보를 그대로 사용한다.
public static class RecoveryFormat
{
    private const Mark KnownMarks = Mark.Bold | Mark.Italic | Mark.Strike | Mark.Code | Mark.Superscript | Mark.Subscript;

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    private static bool ValidFence(Paragraph block, string marker, bool hasOriginal)
    {
        if (block.Kind != Kind.Code || block.IndentedCode || marker.Length < 3 ||
            marker[0] is not ('`' or '~') || marker.AsSpan().ContainsAnyExcept(marker[0])) return false;
        // 코드 자체를 편집하면 원문이 사라진다. 다른 문단만 편집했다면 남은 블록 원문을 확인한다.
        if (block.Source == null) return !hasOriginal;
        return hasOriginal || Markdown.Read(block.Source).Blocks is [{ UnclosedFence: var open }] && open == marker;
    }

    // 문서별 이미지 폴더를 도입하기 전의 복구본에는 문서 이름이 없다.
    private sealed record Picture(string Alt, string Target, string Title, string? Directory, int? Width, int? Data,
        string? DocumentName = null, string? SourceTarget = null, bool Angled = false, string? Reference = null);
    // KeyStart는 키 밖이면 null, 새 키의 첫 구간이면 true, 같은 키의 서식이 달라지면 false다.
    private sealed record Run(int Length, Mark Marks, string? Link, Picture? Image,
        string? LinkTitle = null, bool LinkAngled = false, bool AutoLink = false, string? LinkSourceUrl = null,
        bool? KeyStart = null, ReferenceUse? Reference = null, bool ContinueReference = false);
    private sealed record Cell(int Column, bool Header, ColumnAlignment Alignment, string? Divider, string? Extra);
    private sealed record OldParagraph(Kind Kind, string Text, Run[] Runs, string Eol, string? Source,
        bool Done, int Number, string Language, int Depth, ImmutableArray<SourceLine> Lines, Cell? Cell,
        string? UnclosedFence, char NumberDelimiter, int OriginalNumber, int OriginalParentColumn, bool OriginalTightStart);
    private sealed record OldBody(string NewLine, string Preamble, OldParagraph[] Blocks);
    private sealed record Paragraph(Kind Kind, string Text, Run[] Runs, string Eol, string? Source, string Language,
        ImmutableArray<SourceLine> Lines, string? UnclosedFence, bool OriginalTightStart,
        ImmutableArray<PathStep> Path, ImmutableArray<string> Margins, string? OriginalPrefix,
        string? Divider, string? Extra, bool IndentedCode = false);
    private sealed record Body(string NewLine, string Preamble, Paragraph[] Blocks,
        Picture?[]? SourceImages = null, string? Verbatim = null, DefinitionGap[]? Definitions = null);

    public static void Write(ZipArchive archive, Document document)
    {
        var images = new Dictionary<ImmutableArray<byte>, int>();
        Picture? SaveImage(DocumentImage? image)
        {
            if (image == null) return null;
            int? data = null;
            if (!image.Data.IsEmpty)
            {
                if (!images.TryGetValue(image.Data, out int index))
                {
                    index = images.Count;
                    images.Add(image.Data, index);
                    using var entry = archive.CreateEntry($"images/{index}", CompressionLevel.NoCompression).Open();
                    entry.Write(image.Data.AsSpan());
                }
                data = index;
            }
            return new(image.Alt, image.Target, image.Title, image.Directory, image.Width, data, image.DocumentName,
                image.SourceTarget, image.Angled, image.Reference);
        }

        var blocks = document.Blocks.Select(b => new Paragraph(b.Leaf, b.Text,
            b.Content.Runs().Select(r => new Run(r.End - r.Start, r.Style.Marks, r.Style.Target?.Url,
                SaveImage(r.Style.Image), r.Style.Target?.Title, r.Style.Target?.Angled ?? false,
                r.Style.Target?.AutoLink ?? false, r.Style.Target?.SourceUrl,
                r.Style.IsKeycap ? r.Start == 0 || !r.Style.SharesKey(b.Content.Styles[r.Start - 1]) : null,
                r.Start > 0 && r.Style.SharesTarget(b.Content.Styles[r.Start - 1].Target) ? null : r.Style.Target?.Reference,
                r.Style.Target?.Reference != null && r.Start > 0 && r.Style.SharesTarget(b.Content.Styles[r.Start - 1].Target))).ToArray(),
            b.Eol, b.Source, b.Language,
            b.Lines, b.UnclosedFence, b.OriginalTightStart, b.Path, b.Margins, b.OriginalPrefix,
            b.Divider, b.Extra, b.IndentedCode)).ToArray();
        var assets = document.IsSource ? document.SourceImages.Select(SaveImage).ToArray() : null;
        using var output = archive.CreateEntry("document.json", CompressionLevel.Fastest).Open();
        JsonSerializer.Serialize(output, new Body(document.NewLine, document.Preamble, blocks, assets, document.Verbatim,
            document.Definitions.IsEmpty ? null : [.. document.Definitions]));
    }

    private static Body Upgrade(OldBody old)
    {
        var shapes = old.Blocks.Select(b =>
        {
            if (b == null || b.Depth < 0 || (b.Kind == Kind.Cell) != (b.Cell != null))
                throw new InvalidDataException();
            return new ContainerPaths.Legacy(b.Kind, b.Depth, b.Number, b.NumberDelimiter, b.Done, b.Source,
                b.Cell is { } c ? new(c.Column, c.Header, c.Alignment) : null);
        }).ToArray();
        var paths = ContainerPaths.FromLegacy(shapes);
        var reader = new PathReader();
        var blocks = new Paragraph[shapes.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            var b = old.Blocks[i];
            var path = paths[i];
            reader.Visit(i, path, b.Kind == Kind.Cell);
            if (b.Cell is { } cell)
            {
                int offset = i - reader.Start(0), columns = reader[0].Columns!.Value.Length;
                if (cell.Column != offset % columns || cell.Header != (offset < columns) ||
                    !Enum.IsDefined(cell.Alignment)) throw new InvalidDataException();
            }
            var source = b.Source;
            ImmutableArray<string> margins = [];
            var kind = b.Kind;
            if (shapes[i].IsList || kind == Kind.Quote)
            {
                if (source != null) (source, margins) = Markdown.SplitLegacySource(source, kind);
                kind = Kind.Body;
            }
            blocks[i] = new(kind, b.Text, b.Runs, b.Eol, source, b.Language, b.Lines, b.UnclosedFence,
                b.OriginalTightStart, path, margins, null, b.Cell?.Divider, b.Cell?.Extra);
        }
        return new(old.NewLine, old.Preamble, blocks);
    }

    public static Document Read(ZipArchive archive, int? version = null)
    {
        var images = new Dictionary<int, ImmutableArray<byte>>();
        DocumentImage? LoadImage(Picture? picture)
        {
            if (picture == null) return null;
            if (picture.Width is <= 0 || picture.Data is < 0 ||
                picture.Directory is { } folder && !Path.IsPathFullyQualified(folder)) throw new InvalidDataException();
            ImmutableArray<byte> bytes = [];
            if (picture.Data is { } index && !images.TryGetValue(index, out bytes))
            {
                var entry = archive.GetEntry($"images/{index}") ?? throw new InvalidDataException();
                if (entry.Length is < 1 or > 67108864) throw new InvalidDataException();
                using var input = entry.Open();
                var buffer = new byte[entry.Length];
                input.ReadExactly(buffer);
                bytes = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(buffer);
                images.Add(index, bytes);
            }
            return new(picture.Alt, picture.Target)
            {
                Title = picture.Title, Directory = picture.Directory, DocumentName = picture.DocumentName,
                Width = picture.Width, Data = bytes, SourceTarget = picture.SourceTarget, Angled = picture.Angled,
                Reference = picture.Reference
            };
        }

        using var source = archive.GetEntry("document.json")?.Open() ?? throw new InvalidDataException();
        using var json = JsonDocument.Parse(source);
        var root = json.RootElement;
        bool legacy = version == 1 || version == null && root.TryGetProperty("Blocks", out var saved) &&
            saved.ValueKind == JsonValueKind.Array && saved.GetArrayLength() > 0 && saved[0].TryGetProperty("Depth", out _);
        var body = legacy ? Upgrade(root.Deserialize<OldBody>(ReadOptions) ?? throw new InvalidDataException())
            : root.Deserialize<Body>(ReadOptions) ?? throw new InvalidDataException();
        if (body.Blocks.Length == 0 || body.NewLine is not ("\n" or "\r" or "\r\n")) throw new InvalidDataException();
        var blocks = ImmutableList.CreateBuilder<Block>();
        foreach (var b in body.Blocks)
        {
            // 문단 간격은 빈 인용 줄과 들여쓰기도 보존한다. 개별 원문 줄의 끝에는 개행 하나만 온다.
            if (b == null || !Enum.IsDefined(b.Kind) || b.Margins.IsDefault || b.Margins.Any(m => m == null) ||
                b.Eol is [not ('\r' or '\n'), ..] || b.Eol.AsSpan().ContainsAnyExcept("\r\n \t>") ||
                b.Lines.IsDefault || b.Lines.Any(line => line.Start < 0 || line.Length < 0 ||
                    line.Start > b.Text.Length - line.Length || line.Eol is not ("" or "\r" or "\n" or "\r\n")))
                throw new InvalidDataException();
            if (b.UnclosedFence is { } fence && !ValidFence(b, fence, body.Verbatim != null))
                throw new InvalidDataException();
            var styles = ImmutableArray.CreateBuilder<Ink>(b.Text.Length);
            foreach (var r in b.Runs)
            {
                if (r == null || r.Length <= 0 || r.Length > b.Text.Length - styles.Count || (r.Marks & ~KnownMarks) != 0 ||
                    r.Image != null && (r.Length != 1 || b.Text[styles.Count] != '\uFFFC'))
                    throw new InvalidDataException();
                var ink = new Ink(r.Marks, Image: LoadImage(r.Image))
                {
                    Key = r.KeyStart switch
                    {
                        true => new Keycap(),
                        false when styles.Count > 0 => styles[^1].Key,
                        _ => null
                    },
                    Target = r.ContinueReference
                        ? styles.Count > 0 && styles[^1].Target is { Reference: not null } previous
                            ? previous : throw new InvalidDataException()
                        : r.Link == null ? null : new(r.Link, r.LinkTitle, r.LinkAngled, r.AutoLink, r.LinkSourceUrl)
                            { Reference = r.Reference }
                };
                for (int i = 0; i < r.Length; i++) styles.Add(ink);
            }
            if (styles.Count != b.Text.Length) throw new InvalidDataException();
            blocks.Add(new Block(b.Kind, new Rich(b.Text, styles.MoveToImmutable()), b.Eol, b.Source,
                b.Language)
            {
                Path = b.Path, Lines = b.Lines, UnclosedFence = b.UnclosedFence, IndentedCode = b.IndentedCode,
                OriginalTightStart = b.OriginalTightStart, OriginalPrefix = b.OriginalPrefix,
                Margins = b.Margins, Divider = b.Divider, Extra = b.Extra
            });
        }
        var document = new Document(blocks.ToImmutable(), body.NewLine, body.Preamble);
        // 목록과 인용이 끝날 때마다 열린 펜스가 남을 수 있다. 저장 시 닫을 위치는 원문에서 구한다.
        if (body.Verbatim is { } raw && document.Blocks.Any(b => b.UnclosedFence != null) &&
            !document.Blocks.Select(b => b.UnclosedFence).SequenceEqual(Markdown.Read(raw).Blocks.Select(b => b.UnclosedFence)))
            throw new InvalidDataException();
        if (body.Definitions != null)
        {
            int last = 0;
            foreach (var gap in body.Definitions)
            {
                if (gap == null || gap.Before < last || gap.Before > blocks.Count) throw new InvalidDataException();
                last = gap.Before;
            }
            document = document with { Definitions = [.. body.Definitions] };
        }
        if (body.SourceImages is { } pictures)
        {
            if (body.Verbatim != null || body.Preamble != "" || document.Blocks.Any(b =>
                b.Kind != Kind.Body || b.Path.Length != 0 || b.Text.AsSpan().ContainsAny('\r', '\n') ||
                b.Content.Styles.Any(s => s != default)) || document.Blocks[^1].Eol != "" ||
                document.Blocks.SkipLast(1).Any(b => b.Eol is not ("\n" or "\r" or "\r\n")))
                throw new InvalidDataException();
            var assets = pictures.Select(p => LoadImage(p) ?? throw new InvalidDataException()).ToImmutableArray();
            if (assets.DistinctBy(image => image.Target).Count() != assets.Length) throw new InvalidDataException();
            return document with { SourceImages = assets };
        }
        return legacy ? Markdown.WithOriginalPrefixes(document) : document with { Verbatim = body.Verbatim };
    }
}
