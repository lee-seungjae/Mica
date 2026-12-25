using System.IO.Compression;
using Mica;
using static Checks;

static class Containers
{
    public static void Legacy()
    {
        using var fixture = typeof(Containers).Assembly.GetManifestResourceStream("recovery-v1.json")!;
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        using (var output = zip.CreateEntry("document.json").Open()) fixture.CopyTo(output);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var doc = RecoveryFormat.Read(archive);
        Eq(doc.Text, "부모\n자식\n형제\n인용\nA\nB\n1\n2", "기존 복구본의 글자와 위치");
        Eq(Markdown.Write(doc), "5. 부모\n   - [x] 자식\n1. 형제\n\n> 인용\n\nA|B\n:-|-:\n1|2", "기존 복구본 원문");
        var paths = ContainerPaths.FromLegacy(doc.Blocks);
        var reader = new PathReader();
        for (int i = 0; i < paths.Length; i++)
        {
            var b = doc.Blocks[i];
            var path = paths[i];
            reader.Visit(i, path, b.Cell != null);
            if (b.IsList)
            {
                Eq(path.Length, 2 * (b.Depth + 1), "기존 항목의 깊이");
                Eq(reader.Number(path.Length - 2), b.Number, "기존 표시 번호");
                Eq(reader[path.Length - 1].Done, b.Kind == Kind.Task ? b.Done : (bool?)null, "기존 체크 상태");
                int end = i + 1;
                while (end < paths.Length && paths[end].Shared() >= path.Length) end++;
                Eq(end, doc.SubtreeEnd(i), "기존 자손 범위");
            }
            else if (b.Cell is { } cell)
            {
                Eq(reader.Start(0), TableRange.At(doc, i).Start, "표의 시작");
                Eq((i - reader.Start(0)) % reader[0].Columns!.Value.Length, cell.Column, "셀의 열 위치");
            }
        }
        reader.Visit(paths.Length, [], false);
        Eq(readerErrors(), 3, "시작 경계가 잘못된 경로 거부");
        static int readerErrors()
        {
            int errors = 0;
            foreach (PathStep[] p in new PathStep[][] { [new(ContainerKind.Quote)],
                [PathStep.ListStart(new('-')), new(ContainerKind.Item)], [PathStep.Item()] })
            {
                try { new PathReader().Visit(0, [.. p], false); }
                catch (InvalidDataException) { errors++; }
            }
            return errors;
        }
    }
}
