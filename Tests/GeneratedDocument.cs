using System.Collections.Immutable;
using System.Globalization;
using Oonmo;

// 시드 하나가 문서 하나를 결정한다. 원문 편집 사례에서는 앞뒤 원문과 교체할 글을 따로 보관한다.
internal sealed record GeneratedDocument(string NewLine, ImmutableList<Block> Blocks,
    string? Before = null, string? After = null, bool Nested = false)
{
    public string? Source => Before == null ? null : Before + "앞Q뒤" + After;

    public Document Build()
    {
        if (Nested) return new(Blocks, NewLine);
        if (Source is { } source)
        {
            var editor = new Editor(Markdown.Read(source));
            int at = editor.Doc.Text.IndexOf("앞Q뒤", StringComparison.Ordinal) + 1;
            if (at == 0) throw new InvalidOperationException("편집할 문단을 찾지 못했습니다.");
            editor.Select(at, at + 1);
            editor.Insert(Blocks[0].Text, false);
            return editor.Doc;
        }

        // 축소 과정에서 항목을 빼더라도 목록 번호와 문단 간격은 항상 유효해야 한다.
        var blocks = Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            string eol = i == blocks.Count - 1 ? "" :
                block.IsList && blocks[i + 1].IsList ? NewLine : NewLine + NewLine;
            blocks[i] = block with { Eol = eol };
        }
        return new(ContainerPaths.JoinLists(blocks), NewLine);
    }

    private static readonly string[] Tokens =
    [
        "한", "글", "한글", "한", "가나", "🌱", "a", "B", "1", "a_b_c", " ", "  ", "    ", "\n",
        "#", "# ", "- ", "1. ", "---", "[x] ", ">", "_", "**", "~~", "\\", "[", "]", "(", ")",
        "`", "```", "~~~", "<br>", "&nbsp;", "<em>", "!", "|", ".", "\u00a0"
    ];

    private static readonly string[] OriginalBlocks =
    [
        "#   제목  ", "문장 안의 __굵게__와 *기울임*", "*   하나\n*  둘", "5)   목록\n1) 다음",
        "> 글  \n> 계속", "~~~cs\n    var x = 1;\n~~~", "| 열 |\n|---|\n| 값 |", "&nbsp;"
    ];

    public static GeneratedDocument Create(int seed)
    {
        var random = new Random(seed);
        string nl = random.Next(2) == 0 ? "\n" : "\r\n";
        string Pick(string[] values) => values[random.Next(values.Length)];
        string TokensText() => string.Concat(Enumerable.Range(0, random.Next(1, 6)).Select(_ => Pick(Tokens)));
        if (seed % 4 == 0)
        {
            string Original() => Pick(OriginalBlocks).ReplaceLineEndings(nl);
            string before = Original() + nl + nl + (random.Next(2) == 0 ? "__윗줄__  " + nl : "");
            string after = (random.Next(2) == 0 ? nl + "*아랫줄*" : "") + nl + nl + Original() + nl;
            var replacement = Rich.Plain(TokensText().Replace("\n", " "));
            return new(nl, [new Block(Kind.Body, replacement, "")], before, after);
        }

        var blocks = ImmutableList.CreateBuilder<Block>();
        int size = random.Next(1, 6);
        for (int i = 0; i < size; i++)
        {
            var kind = random.Next(4) == 0 ? Kind.Body : (Kind)random.Next((int)Kind.Rule + 1);
            if (kind is Kind.Rule or Kind.Code)
            {
                bool code = kind == Kind.Code;
                blocks.Add(new(kind, Rich.Plain(code ? TokensText() : ""), "",
                    Language: code ? Pick(["", "cs", "python"]) : ""));
                continue;
            }

            var content = Rich.Plain("");
            int length = random.Next(7);
            for (int j = 0; j < length; j++)
            {
                string token = Pick(Tokens);
                var ink = new Ink();
                if (seed % 4 != 1 && !string.IsNullOrWhiteSpace(token))
                {
                    var marks = (Mark)random.Next(16);
                    string? link = seed % 4 == 3 && random.Next(4) == 0 ? "https://example.org" : null;
                    ink = new(marks, link);
                }
                content += Rich.Plain(token, ink);
            }
            blocks.Add(new Block(Kind.Body, content, "").As(kind, kind == Kind.Task && random.Next(2) == 0,
                kind == Kind.Number ? random.Next(1, 11) : 1));
        }
        return new(nl, blocks.ToImmutable());
    }

    // 변환기와 독립적으로 시작 경계를 만든다. 표 정렬, 중첩 순서, 자손이 있는 항목을 섞는다.
    public static GeneratedDocument CreateNested(int seed)
    {
        var random = new Random(seed);
        var blocks = ImmutableList.CreateBuilder<Block>();
        string nl = random.Next(2) == 0 ? "\n" : "\r\n";
        int quotes = random.Next(3);
        ImmutableArray<PathStep> parent = [.. Enumerable.Repeat(PathStep.Quote, quotes)];
        bool ordered = random.Next(2) == 1;
        var list = new ListInfo(ordered ? '.' : '-', ordered ? random.Next(1, 12) : 1);
        void Add(Kind leaf, string text, ImmutableArray<PathStep> path, string? gap = null)
        {
            var ink = random.Next(3) == 0 && leaf != Kind.Code ? new Ink(Mark.Bold) : default;
            blocks.Add(new(leaf, Rich.Plain(text, ink), gap ?? nl + nl) { Path = path });
        }

        int items = random.Next(2, 5);
        for (int i = 0; i < items; i++)
        {
            var path = parent.Add(i == 0 ? PathStep.ListStart(list) : new(ContainerKind.List))
                .Add(PathStep.Item(!ordered && random.Next(2) == 0 ? random.Next(2) == 0 : null));
            Add(Kind.Body, $"항목 {i}", path);
            parent = parent.Continued();
            var same = path.Continued();
            if (random.Next(2) == 0) Add(Kind.Body, "이어서", same);
            if (random.Next(2) == 0) same = same.Add(PathStep.Quote);
            if (random.Next(2) == 0)
            {
                Add(Kind.H2, "안쪽 제목", same);
                same = same.Continued();
            }
            if (random.Next(2) == 0) same = [.. same, PathStep.ListStart(new('-')), PathStep.Item()];
            int width = random.Next(1, 5), height = random.Next(1, 4);
            var table = PathStep.Table([.. Enumerable.Range(0, width).Select(_ => (ColumnAlignment)random.Next(4))]);
            var next = same.Continued().Add(new(ContainerKind.Table));
            for (int n = 0; n < width * height; n++)
                Add(Kind.Cell, $"셀{n}", n == 0 ? same.Add(table) : next,
                    n + 1 == width * height ? nl + nl : (n + 1) % width == 0 ? nl : "");
        }
        Add(Kind.Body, "마침", [], "");
        return new(nl, blocks.ToImmutable(), Nested: true);
    }

    // 같은 실패를 유지하는 동안 블록, 글자, 서식을 하나씩 뺀다.
    // 이모지나 조합형 한글을 쪼개서 원래 없었던 오류를 만들지 않는다.
    public GeneratedDocument Shrink(Func<GeneratedDocument, bool> stillFails)
    {
        var current = this;
        while (current.Smaller().FirstOrDefault(stillFails) is { } smaller) current = smaller;
        return current;
    }

    private static IEnumerable<Ink> SimplerStyles(Ink ink)
    {
        if (ink.Link != null) yield return ink with { Link = null };
        foreach (var mark in new[] { Mark.Bold, Mark.Italic, Mark.Strike, Mark.Code })
            if (ink.Has(mark)) yield return ink.Set(mark, false);
    }

    private IEnumerable<GeneratedDocument> Smaller()
    {
        if (Before?.Length > 0) yield return this with { Before = "" };
        if (After?.Length > 0) yield return this with { After = "" };
        if (Nested)
        {
            var doc = Build();
            for (int i = 0; i < Blocks.Count; i++)
            {
                var block = doc.Blocks[i];
                if (block.IsList && block.Path[^1].IsStart)
                {
                    int end = doc.SubtreeEnd(i);
                    if (end - i < Blocks.Count)
                        yield return this with { Blocks = doc.Change(i, end - i, []).Blocks };
                }
                if (block.Cell is not { First: true }) continue;
                foreach (var command in new[] { TableAction.DeleteRow, TableAction.DeleteColumn })
                {
                    var e = new Editor(doc);
                    e.Move(doc.Start(i));
                    e.ChangeTable(command);
                    if (e.Doc.Blocks.Count < Blocks.Count) yield return this with { Blocks = e.Doc.Blocks };
                }
            }
        }
        else if (Blocks.Count > 1)
            for (int i = 0; i < Blocks.Count; i++) yield return this with { Blocks = Blocks.RemoveAt(i) };

        for (int i = 0; i < Blocks.Count; i++)
        {
            var block = Blocks[i];
            var content = block.Content;
            GeneratedDocument Replace(Block b) => this with { Blocks = Blocks.SetItem(i, b) };
            if (!Nested && block.Kind != Kind.Body && block.Kind != Kind.Code) yield return Replace(new Block(Kind.Body, block.Content, block.Eol));
            for (int from = 0, to; from < content.Length; from = to)
            {
                to = from + StringInfo.GetNextTextElementLength(content.Text, from);
                yield return Replace(block.Edit(content.Slice(0, from) + content.Tail(to)));
            }
            foreach (var (start, end, ink) in content.Runs())
            {
                foreach (var simpler in SimplerStyles(ink))
                {
                    var run = Rich.Plain(content.Text[start..end], simpler);
                    yield return Replace(block.Edit(content.Slice(0, start) + run + content.Tail(end)));
                }
            }
        }
    }
}
