using System.Text.Encodings.Web;
using System.Text.Json;
using Oonmo;

internal static class MarkdownProperties
{
    private const Mark OptionalSpaceMarks = Mark.Bold | Mark.Italic;

    // 공백만 입력한 일반 문단은 빈 문단이 된다. 링크나 눈에 보이는 서식이 있으면 그대로 비교한다.
    private static bool EmptyParagraph(Block block) =>
        block.Kind == Kind.Body && block.Text.AsSpan().Trim(' ').IsEmpty &&
        block.Content.Styles.All(s => s.Link == null && (s.Marks & ~OptionalSpaceMarks) == 0);

    private sealed class Result
    {
        public HashSet<string> Errors { get; } = [];
        public Document? Expected, Reopened;
        public string? Saved, Resaved, Exception;
        public bool LastEmptyOmitted;
    }

    private static Result Check(GeneratedDocument input)
    {
        var result = new Result();
        string stage = "원문";
        try
        {
            if (input.Source is { } source && Markdown.Write(Markdown.Read(source)) != source)
                result.Errors.Add("UneditedFile");
            stage = "문서 구성";
            var doc = result.Expected = input.Build();
            stage = "저장";
            string saved = result.Saved = Markdown.Write(doc);
            if (input.Before != null && (!saved.StartsWith(input.Before, StringComparison.Ordinal) ||
                !saved.EndsWith(input.After!, StringComparison.Ordinal)))
                result.Errors.Add("UntouchedSource");
            stage = "재열기";
            var read = result.Reopened = Markdown.Read(saved);
            stage = "재저장";
            if ((result.Resaved = Markdown.Write(read)) != saved) result.Errors.Add("SecondWrite");

            // 마지막 빈 일반 문단 하나만 사라질 수 있다. 그 앞의 블록은 모두 검사한다.
            stage = "비교";
            result.LastEmptyOmitted = doc.Blocks.Count == read.Blocks.Count + 1 &&
                EmptyParagraph(doc.Blocks[^1]);
            // 문단이 합쳐지거나 갈라지면 같은 인덱스가 다른 블록을 가리킨다.
            // 뒤로 밀린 항목을 서식이나 목록 번호 오류로 중복 보고하지 않는다.
            if (!result.LastEmptyOmitted && doc.Blocks.Count != read.Blocks.Count)
            {
                result.Errors.Add("BlockCount");
                return result;
            }
            foreach (var (before, after) in doc.Blocks.Zip(read.Blocks))
            {
                if (!before.Path.SequenceEqual(after.Path)) result.Errors.Add("ContainerPath");
                if (before.Kind != after.Kind) result.Errors.Add("BlockKind");
                else if (before.Depth != after.Depth || before.NumberMarker != after.NumberMarker || before.Done != after.Done ||
                         before.Language != after.Language) result.Errors.Add("BlockAttribute");
                if (EmptyParagraph(before))
                {
                    if (after.Length != 0) result.Errors.Add("Text");
                    continue;
                }
                if (before.Text != after.Text)
                {
                    result.Errors.Add("Text");
                    // 링크 구문이 본문에 노출되면 글자 위치가 어긋나므로 링크 대상 소실을 따로 확인한다.
                    if (!LinkTargets(before).SequenceEqual(LinkTargets(after))) result.Errors.Add("Link");
                    continue;
                }
                for (int i = 0; i < before.Length; i++)
                {
                    var a = before.Content.Styles[i];
                    var b = after.Content.Styles[i];
                    if (a.Link != b.Link) result.Errors.Add("Link");
                    // 일반 공백의 굵게·기울임이 빠지는 경우만 허용한다. 새 서식이 생겨도 오류다.
                    if (a.Marks == b.Marks) continue;
                    if (before.Text[i] == ' ' && (b.Marks & ~a.Marks) == 0 &&
                        ((a.Marks ^ b.Marks) & ~OptionalSpaceMarks) == 0) continue;
                    result.Errors.Add(char.IsWhiteSpace(before.Text[i]) ? "WhitespaceMarks" : "Marks");
                }
            }
        }
        catch (Exception ex)
        {
            result.Errors.Add($"{stage}/{ex.GetType().Name}");
            result.Exception = ex.ToString();
        }
        return result;
    }

    private static IEnumerable<string> LinkTargets(Block block) =>
        block.Content.Styles.Select(s => s.Link).OfType<string>();

    private static object? Describe(Document? doc) => doc?.Blocks.Select(b => new
    {
        Kind = b.Kind.ToString(), b.Text, b.Depth, b.Path,
        Number = b.Kind == Kind.Number ? b.NumberMarker : null,
        Checked = b.Kind == Kind.Task ? (bool?)b.Done : null,
        Language = b.Kind == Kind.Code ? b.Language : null,
        Runs = b.Content.Runs().Select(r => new
        {
            r.Start, r.End, Marks = r.Style.Marks.ToString(), r.Style.Link
        })
    });

    private static object Example(GeneratedDocument input, Result result) => new
    {
        input.Source,
        Replacement = input.Source == null ? null : input.Blocks.Single().Text,
        Before = Describe(result.Expected), result.Saved,
        After = Describe(result.Reopened), result.Resaved, result.Exception
    };

    public static int Run(string[] args)
    {
        bool nested = args is ["--containers", ..];
        if (nested) args = args[1..];
        int first = 1, count = 10_000;
        if (args.Length > 2 || (args.Length >= 1 && !int.TryParse(args[0], out first)) ||
            (args.Length == 2 && !int.TryParse(args[1], out count)) ||
            first < 0 || count <= 0 || first > int.MaxValue - count)
        {
            Console.Error.WriteLine("사용법: dotnet run --project Tests -- --roundtrip [--containers] [첫 시드] [문서 수]");
            return 2;
        }

        int failed = 0, omitted = 0, edited = 0, editedFailed = 0, whitespaceOnly = 0;
        var seeds = new SortedDictionary<string, List<int>>(StringComparer.Ordinal);
        var examples = new List<object>();
        for (int seed = first; seed < first + count; seed++)
        {
            var input = nested ? GeneratedDocument.CreateNested(seed) : GeneratedDocument.Create(seed);
            if (input.Source != null) edited++;
            var result = Check(input);
            if (result.LastEmptyOmitted) omitted++;
            if (result.Errors.Count == 0) continue;
            failed++;
            if (input.Source != null) editedFailed++;
            if (result.Errors.SetEquals(["WhitespaceMarks"])) whitespaceOnly++;
            foreach (string error in result.Errors)
            {
                if (!seeds.TryGetValue(error, out var cases)) seeds[error] = cases = [];
                cases.Add(seed);
                // 같은 오류를 처음 만났을 때만 축소한다. 시드 하나만 실행하면 해당 사례를 축소한다.
                if (cases.Count != 1) continue;
                var small = input.Shrink(candidate => Check(candidate).Errors.Contains(error));
                examples.Add(new { Error = error, Seed = seed, Original = Example(input, result),
                    Reduced = Example(small, Check(small)) });
            }
        }

        Console.WriteLine(JsonSerializer.Serialize(new
        {
            FirstSeed = first, Count = count, Edited = edited, EditedFailed = editedFailed,
            LastEmptyOmitted = omitted, Failed = failed, WhitespaceOnly = whitespaceOnly,
            Errors = seeds.ToDictionary(p => p.Key, p => p.Value.Count), Examples = examples, Seeds = seeds
        }, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return failed == 0 ? 0 : 1;
    }
}
