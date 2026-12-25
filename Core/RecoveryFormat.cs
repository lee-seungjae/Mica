using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;

namespace Mica;

// 저장용 마크다운은 편집한 줄을 정규화하며 마지막 빈 문단도 생략할 수 있다.
// 복구에는 편집 중인 블록과 서식 구간, 원문 정보를 그대로 사용한다.
public static class RecoveryFormat
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    // 문서별 이미지 폴더를 도입하기 전의 복구본에는 문서 이름이 없다.
    private sealed record Picture(string Alt, string Target, string Title, string? Directory, int? Width, int? Data,
        string? DocumentName = null);
    private sealed record Run(int Length, Mark Marks, string? Link, Picture? Image);
    private sealed record Cell(int Column, bool Header, ColumnAlignment Alignment, string? Divider, string? Extra);
    private sealed record Paragraph(Kind Kind, string Text, Run[] Runs, string Eol, string? Source,
        bool Done, int Number, string Language, int Depth, ImmutableArray<SourceLine> Lines, Cell? Cell,
        string? UnclosedFence, char NumberDelimiter, int OriginalNumber, int OriginalParentColumn, bool OriginalTightStart);
    private sealed record Body(string NewLine, string Preamble, Paragraph[] Blocks);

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
            return new(image.Alt, image.Target, image.Title, image.Directory, image.Width, data, image.DocumentName);
        }

        var blocks = document.Blocks.Select(b => new Paragraph(b.Kind, b.Text,
            b.Content.Runs().Select(r => new Run(r.End - r.Start, r.Style.Marks, r.Style.Link,
                SaveImage(r.Style.Image))).ToArray(), b.Eol, b.Source, b.Done, b.Number, b.Language, b.Depth, b.Lines,
            b.Cell is { } c ? new(c.Column, c.Header, c.Alignment, c.Divider, c.Extra) : null,
            b.UnclosedFence, b.NumberDelimiter, b.OriginalNumber, b.OriginalParentColumn, b.OriginalTightStart)).ToArray();
        using var output = archive.CreateEntry("document.json", CompressionLevel.Fastest).Open();
        JsonSerializer.Serialize(output, new Body(document.NewLine, document.Preamble, blocks));
    }

    public static Document Read(ZipArchive archive)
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
                Width = picture.Width, Data = bytes
            };
        }

        using var source = archive.GetEntry("document.json")?.Open() ?? throw new InvalidDataException();
        var body = JsonSerializer.Deserialize<Body>(source, ReadOptions) ?? throw new InvalidDataException();
        if (body.Blocks.Length == 0 || body.NewLine is not ("\n" or "\r" or "\r\n")) throw new InvalidDataException();
        var blocks = ImmutableList.CreateBuilder<Block>();
        foreach (var b in body.Blocks)
        {
            if (b == null || !Enum.IsDefined(b.Kind) || (b.Kind == Kind.Cell) != (b.Cell != null) || b.Depth < 0 ||
                b.Lines.IsDefault || b.Lines.Any(line => line.Start < 0 || line.Length < 0 ||
                    line.Start > b.Text.Length - line.Length))
                throw new InvalidDataException();
            var styles = ImmutableArray.CreateBuilder<Ink>(b.Text.Length);
            foreach (var r in b.Runs)
            {
                if (r == null || r.Length <= 0 || r.Length > b.Text.Length - styles.Count ||
                    r.Image != null && (r.Length != 1 || b.Text[styles.Count] != '\uFFFC'))
                    throw new InvalidDataException();
                var ink = new Ink(r.Marks, r.Link, LoadImage(r.Image));
                for (int i = 0; i < r.Length; i++) styles.Add(ink);
            }
            if (styles.Count != b.Text.Length) throw new InvalidDataException();
            blocks.Add(new Block(b.Kind, new Rich(b.Text, styles.MoveToImmutable()), b.Eol, b.Source,
                b.Done, b.Number, b.Language, b.Depth)
            {
                Lines = b.Lines, UnclosedFence = b.UnclosedFence, NumberDelimiter = b.NumberDelimiter,
                OriginalNumber = b.OriginalNumber, OriginalParentColumn = b.OriginalParentColumn,
                OriginalTightStart = b.OriginalTightStart,
                Cell = b.Cell is { } c ? new(c.Column, c.Header, c.Alignment) { Divider = c.Divider, Extra = c.Extra } : null
            });
        }
        var document = new Document(blocks.ToImmutable(), body.NewLine, body.Preamble);
        // 손상된 표가 편집 화면에서 잘못된 셀을 참조하지 않도록 행과 열을 먼저 검사한다.
        for (int i = 0; i < document.Blocks.Count; i++)
        {
            if (document.Blocks[i].Cell is not { } first) continue;
            if (!first.First) throw new InvalidDataException();
            var table = TableRange.At(document, i);
            if ((table.End - i) % table.Columns != 0) throw new InvalidDataException();
            for (int j = i; j < table.End; j++)
            {
                var cell = document.Blocks[j].Cell!;
                if (cell.Column != (j - i) % table.Columns || cell.Header != (j - i < table.Columns) ||
                    !Enum.IsDefined(cell.Alignment)) throw new InvalidDataException();
            }
            i = table.End - 1;
        }
        return document;
    }
}
