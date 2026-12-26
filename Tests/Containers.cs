using System.IO.Compression;
using System.Text.Json.Nodes;
using Oonmo;
using static Checks;

static class Containers
{
    internal const string Sample = "> - 첫 항목\n>\n>   이어지는 문단\n>\n>   > 안쪽 인용\n>\n" +
        ">   | 장소 | 시각 |\n>   | --- | ---: |\n>   | 제주 | 10시 |\n>\n> - 둘째 항목\n\n본문";

    internal static string Shape(Block b) => string.Join('/', b.Path.Select(step =>
        step.Kind.ToString()[..1] + (step.IsStart ? "*" : "")));

    private static void RoundTrip(Document doc)
    {
        var saved = Markdown.Write(doc);
        var again = Markdown.Read(saved);
        Eq(again.Text, doc.Text, $"중첩 문서의 글자 {saved}");
        Eq(Markdown.Write(again), saved, "중첩 문서 반복 저장");
        Eq(again.Blocks.Select(Shape).SequenceEqual(doc.Blocks.Select(Shape)), true, $"시작 경계 유지 {saved}");
        Eq(again.Blocks.SelectMany(b => b.Markers).SequenceEqual(doc.Blocks.SelectMany(b => b.Markers)), true,
            $"글머리 속성 유지 {saved}");
        Eq(again.Blocks.Select(b => (b.Leaf, b.Language, b.Cell)).SequenceEqual(
            doc.Blocks.Select(b => (b.Leaf, b.Language, b.Cell))), true, $"블록 종류와 표 속성 유지 {saved}");
    }

    public static void Structure()
    {
        Continuations();
        foreach (var (source, expected) in new[] { ("> - 본문", "Q*/L*/I*"), ("- > 본문", "L*/I*/Q*"),
            ("> > 본문", "Q*/Q*"), ("> # 본문", "Q*") })
        {
            var typed = Type(source);
            Eq(typed.Doc.Text, "본문", "중첩 단축키의 기호 제거");
            Eq(Shape(typed.Current), expected, "입력 순서대로 컨테이너 열기");
            Eq(Markdown.Write(typed.Doc), source, "중첩 단축키 저장");
        }
        var style = new Editor(Markdown.Read("5. 앞\n6. 중간\n7. 뒤"));
        style.Move(style.Doc.Start(1));
        style.SetKind(Kind.Bullet);
        Eq(Markdown.Write(style.Doc), "5. 앞\n- 중간\n7. 뒤", "중간 항목만 글머리 변경");
        RoundTrip(style.Doc);

        var doc = Markdown.Read(Sample);
        Eq(Markdown.Write(doc), Sample, "인용 안 표와 목록 원문");
        Eq(doc.Text, "첫 항목\n이어지는 문단\n안쪽 인용\n장소\n시각\n제주\n10시\n둘째 항목\n본문", "인용·목록·표 기호 제거");
        Eq(string.Join(" ", doc.Blocks.Select(Shape)), "Q*/L*/I* Q/L/I Q/L/I/Q* Q/L/I/T* Q/L/I/T Q/L/I/T Q/L/I/T Q/L/I* ",
            "설계 예시의 아홉 블록");
        Eq(TableRange.At(doc, 5), new TableRange(3, 7, 2), "인용 안 표 범위");
        Eq(doc.SubtreeEnd(0), 7, "첫 항목 안쪽 전체 범위");
        var editor = new Editor(doc);
        editor.Select(doc.Start(5), doc.Start(5) + 2);
        editor.Insert("부산");
        Eq(Markdown.Write(editor.Doc), Sample.Replace("제주", "부산"), "편집한 셀의 행만 변경");
        editor.AlignColumn(ColumnAlignment.Center);
        editor.ChangeTable(TableAction.RowBelow);
        RoundTrip(editor.Doc);
        editor.Undo();
        editor.Undo();
        editor.Undo();
        Eq(editor.Doc, doc, "표 편집과 정렬, 행 추가 취소");
        editor.Move(doc.Start(6));
        editor.Enter(after: true, lineBreak: true);
        editor.Insert("표 아래");
        Eq(Shape(editor.Current), "Q/L/I", "표 다음에도 첫 항목 안에 머무름");
        Eq(Shape(editor.Doc.Blocks[8]), "Q/L/I*", "둘째 항목 시작 유지");
        RoundTrip(editor.Doc);

        editor = new Editor(doc);
        editor.Select(doc.Start(3), doc.Start(7) - 1);
        var table = editor.CopySelection();
        Eq(Shape(table.Blocks[0]), "T*", "표만 복사할 때 외부 경로 제외");
        var pasted = new Editor(Markdown.Read("> 앞\n>\n> 뒤"));
        pasted.Move(1);
        pasted.Paste(table);
        pasted.Move(pasted.Doc.Start(5));
        pasted.Paste(table);
        Eq(pasted.Doc.Blocks.Count(b => b.Cell is { First: true }), 2, "두 표가 독립적으로 시작");
        pasted.Move(pasted.Doc.Start(1));
        pasted.ChangeTable(TableAction.DeleteColumn);
        Eq(TableRange.At(pasted.Doc, 3).Columns, 2, "다른 표의 열 유지");
        RoundTrip(pasted.Doc);

        foreach (var raw in new[] { "> - 본문", "- > 본문", "> > 가\n>\n> > 나", "> 가\n>\n> 나\n\n> 다",
            "> # 제목\n>\n> ```cs\n> - 예제\n> ```", "5. 사과\n\n   후지\n\n6. 배",
            "- [x] 사과\n\n  후지\n\n- [ ] 배", Sample.ReplaceLineEndings("\r\n") })
        {
            var edit = new Editor(Markdown.Read(raw));
            Eq(Markdown.Write(edit.Doc), raw, "손대지 않은 중첩 원문 보존");
            edit.Insert("글");
            RoundTrip(edit.Doc);
        }
        var edge = Markdown.Read("> | 열 |\n> |---|\n> 행\n본문");
        Eq(edge.Blocks[^1].Path.IsEmpty, true, "파이프 없는 마지막 행 다음에 인용 종료");
        Eq(edge.Blocks[^1].Text, "본문", "인용 밖 문단을 표에서 제외");
        var code = Markdown.Read("> ```cs\n> 코드\n밖");
        Eq(code.Blocks[0].Text, "코드", "인용 경계에서 열린 펜스 종료");
        Eq(code.Blocks[^1].Path.IsEmpty, true, "열린 펜스 뒤의 인용 밖 문단");
        foreach (string marker in new[] { "```", "~~~~" })
        {
            foreach (string sample in new[] { "    " + marker, "\t" + marker, marker + "\u00a0", "\u3000" + marker })
            {
                string raw = $"{marker}cs\n앞\n{sample}\n뒤\n   {marker}\t \n\n## 제목";
                var fenced = Markdown.Read(raw);
                Eq(fenced.Blocks[0].Text, $"앞\n{sample}\n뒤", "네 칸 들여쓰기와 특수 공백이 있는 줄은 코드 본문");
                Eq(fenced.Blocks[1].Kind, Kind.H2, "세 칸 들여쓰고 탭으로 끝나는 펜스 뒤의 제목");
                Eq(Markdown.Write(fenced), raw, "코드 본문과 닫는 펜스 원문 보존");
            }
            var quoted = Markdown.Read($"> {marker}cs\n> 앞\n>     {marker}\n> 뒤\n밖");
            Eq(quoted.Blocks[0].Text, $"앞\n    {marker}\n뒤", "인용 안의 들여쓴 펜스 예시");
            Eq(quoted.Blocks[1].Path.IsEmpty, true, "코드 다음 문단은 인용 밖에서 시작");
            var listed = Markdown.Read($"- {marker}cs\n  예시\n  \t{marker}\n\n## 제목");
            Eq(listed.Blocks[0].Text, "예시", "목록의 두 칸 뒤 탭은 두 칸 너비로 계산");
        }
        Eq(Markdown.Read("- 문단\n계속").Text, "문단 계속", "목록 문단의 들여쓰기 생략");

        var padded = new Editor(Markdown.Read("> 5.   항목\n>\n>      | 이름 |\n>      | --- |\n>      | 값 |"));
        padded.Move(padded.Doc.Start(2));
        padded.Insert("새");
        padded.ChangeTable(TableAction.RowBelow);
        padded.Insert("추가");
        Eq(Markdown.Write(padded.Doc).EndsWith(">      | 새값 |\n>      | 추가 |"), true, "원문 들여쓰기 폭을 새 행에도 적용");
        RoundTrip(padded.Doc);

        var checks = Markdown.Read("- [x] 사과\n\n  후지\n\n- [ ] 배");
        var firstRemoved = checks.Change(0, 1, []);
        Eq(firstRemoved.Blocks[0].Done, true, "첫 문단만 지우면 체크 속성이 다음 문단으로 이동");
        Eq(checks.Change(0, 2, []).Blocks[0].Done, false, "항목 전체를 지워도 다음 체크 상태 유지");
        RoundTrip(firstRemoved);
        var list = new Editor(Markdown.Read("5. 사과\n\n   후지\n\n6. 배"));
        Eq(list.Doc.Change(0, 2, []).Blocks[0].Number, 5, "남은 첫 항목의 시작 번호");
        list.Select(list.Doc.Start(2), list.Doc.Text.Length);
        Eq(Markdown.Write(list.CopySelection()), "6. 배", "복사한 독립 목록의 시작 번호");
        list.Move(2);
        list.Enter(after: true, lineBreak: true);
        list.Insert("셋째 문단");
        Eq(Shape(list.Current), "L/I", "같은 항목에 문단 추가");
        RoundTrip(list.Doc);

        var quote = new Editor(Markdown.Read("> 하나\n>\n> 둘\n>\n> 셋\n>\n> 넷"));
        quote.Move(quote.Doc.Start(1));
        quote.ToggleQuote();
        Eq(string.Join(" ", quote.Doc.Blocks.Select(Shape)), "Q*  Q* Q", "인용 분리 시 뒤쪽 첫 문단만 새로 시작");
        RoundTrip(quote.Doc);
        quote.ToggleQuote();
        Eq(string.Join(" ", quote.Doc.Blocks.Select(Shape)), "Q* Q Q Q", "앞뒤 인용과 합치기");
        RoundTrip(quote.Doc);
        var move = new Editor(Markdown.Read("- 앞\n- 부모\n\n  문단\n\n  | 표 |\n  |---|\n  | 값 |\n\n- 끝"));
        move.Select(move.Doc.Start(5), move.Doc.Start(1));
        move.Indent();
        Eq(Shape(move.Doc.Blocks[3]), "L/I/L/I/T*", "표를 포함한 항목 전체 들여쓰기");
        RoundTrip(move.Doc);
        move.Indent(outdent: true);
        RoundTrip(move.Doc);
        move.Undo();
        Eq(move.Caret, move.Doc.Start(1), "역방향 선택 실행 취소");

        var nine = new Editor(Markdown.Read("8. 앞\n9. 항목\n\n   A|B\n   -|-\n   a|b\n\n   끝"));
        nine.Move(1);
        nine.Enter();
        nine.Insert("추가");
        Eq(Markdown.Write(nine.Doc).Contains("    A|B\n    -|-\n    a|b\n\n    끝"), true, "번호 폭과 후속 문단·표 들여쓰기");
        RoundTrip(nine.Doc);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, doc);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var restored = RecoveryFormat.Read(archive, 2);
        Eq(Markdown.Write(restored), Sample, "복구 후 인용 안 표의 원문과 경계");
        RoundTrip(restored);
        using var input = archive.GetEntry("document.json")!.Open();
        var json = JsonNode.Parse(input)!;
        foreach (string fault in new[] { "이어받을 인용 없음", "새 목록의 이전 항목", "표의 열 누락", "표 중간에 본문" })
        {
            var altered = json.DeepClone();
            var blocks = altered["Blocks"]!.AsArray();
            switch (fault)
            {
                case "이어받을 인용 없음": blocks[0]!["Path"]![0]!["IsStart"] = false; break;
                case "새 목록의 이전 항목": blocks[0]!["Path"]![2]!["IsStart"] = false; break;
                case "표의 열 누락": blocks.RemoveAt(6); break;
                case "표 중간에 본문": blocks.Insert(5, blocks[8]!.DeepClone()); break;
            }
            using var invalid = new MemoryStream();
            using (var zip = new ZipArchive(invalid, ZipArchiveMode.Create, true))
            using (var output = zip.CreateEntry("document.json").Open())
                System.Text.Json.JsonSerializer.Serialize(output, altered);
            using var broken = new ZipArchive(invalid, ZipArchiveMode.Read);
            bool rejected = false;
            try { RecoveryFormat.Read(broken, 2); }
            catch (InvalidDataException) { rejected = true; }
            Eq(rejected, true, $"손상된 복구본 거부 {fault}");
        }

        // 앞 문단을 블록 단위로 제거하면 표가 바깥 경로의 시작을 이어받는다.
        var remaining = doc.Change(0, 3, []);
        Eq(Shape(remaining.Blocks[0]), "Q*/L*/I*/T*", "남은 첫 셀에 경계 이동");
        RoundTrip(remaining);
        var cross = new Editor(doc);
        cross.Select(0, doc.Start(4) + 1);
        Eq(cross.End, doc.Start(3) - 1, "인용 안 표의 직전 문단까지만 선택");
        cross.Delete(false);
        Eq(cross.Doc.Blocks[1].Text, "장소", "본문을 지워도 표의 첫 셀 유지");
        Eq(cross.Doc.Blocks[2].Text, "시각", "선택을 멈춘 셀의 내용도 유지");
        RoundTrip(cross.Doc);
        cross.Undo();
        cross.Select(doc.Start(5), doc.Start(7) + 2);
        RoundTrip(cross.CopySelection());
        cross.Select(doc.Start(3), doc.Start(7));
        cross.Compose("ㅎ", 1, 1);
        cross.Insert("한");
        RoundTrip(cross.Doc);
        cross.Undo();
        Eq(cross.Doc, doc, "표에서 다음 항목까지 한글 선택 교체 취소");
        var mixed = new Editor(Markdown.Read("- 첫째\n- # 제목\n- 셋째"));
        mixed.Select(0, mixed.Doc.Text.Length);
        mixed.SetKind(Kind.Body);
        RoundTrip(mixed.Doc);
        ConvertListsToBody();
        QuoteSeparators();
        ListRules();
        ListCodeBlankLines();
        TaskText();
        TaskFormatting();
        TaskBlocks();
        TaskChildren();
        DiagramEdges();

        for (int seed = 1; seed <= 32; seed++) RoundTrip(GeneratedDocument.CreateNested(seed).Build());
    }

    private static void ListCodeBlankLines()
    {
        foreach (var (head, margin, blank, expected) in new[]
        {
            ("- 항목\n\n  ", "  ", "", ""),
            ("- 항목\n\n    ", "    ", "      ", "  "),
            ("- ", "  ", " ", ""),
            ("- ", "  ", "      ", "    "),
            ("- ", "  ", "\t", "  "),
            ("- ", "  ", " \t\t", "  \t"),
            ("- [x] 항목\n\n  ", "  ", "  \t", "\t"),
            ("10. 항목\r\n\r\n    ", "    ", "    ", ""),
            ("- 부모\n  - ", "    ", "\t\t", "\t"),
            ("1. 부모\n   - ", "     ", "\t\t", "   "),
            ("> - ", ">   ", "> \t", ""),
            ("- > ", "  > ", "  >   ", "  "),
            ("", "", "  \t", "  \t")
        })
        {
            string nl = head.Contains('\r') ? "\r\n" : "\n";
            string source = string.Join(nl, head + "```cs", margin + "code", blank, margin + "after", margin + "```");
            var doc = Markdown.Read(source);
            Eq(Markdown.Write(doc), source, "편집 전에는 탭과 빈 줄의 원문 보존");
            var pasted = new Editor(Markdown.Read(""));
            pasted.Paste(source);
            RoundTrip(pasted.Doc);
            for (int n = 0; n < 3; n++)
            {
                string first = "code" + new string('x', n);
                Eq(doc.Blocks[^1].Text, $"{first}\n{expected}\nafter", "빈 줄에서 목록과 펜스 들여쓰기만 제외");
                var edit = new Editor(doc);
                edit.Move(doc.Start(doc.Blocks.Count - 1) + first.Length);
                edit.Insert("x");
                RoundTrip(edit.Doc);
                doc = Markdown.Read(Markdown.Write(edit.Doc));
            }
        }

        var moved = new Editor(Markdown.Read("- 앞\n- 항목\n\n  ~~~\n  code\n\t\n  after\n  ~~~"));
        moved.Move(moved.Doc.Start(1));
        moved.Indent();
        Eq(Markdown.Write(moved.Doc), "- 앞\n  - 항목\n\n    ~~~\n    code\n      \n    after\n    ~~~",
            "항목 이동 시 탭에서 남은 코드 공백 두 칸과 기존 펜스 유지");
        RoundTrip(moved.Doc);

        foreach (var (source, body) in new[]
        {
            ("- 항목\n\n   ~~~py\n\tfirst\n     next\n  ~~~", " first\n  next"),
            ("- 항목\n\n\t~~~py\n\tfirst\n      next\n  ~~~", "first\n  next"),
            ("- 항목\n\n\t~~~py\n\tfirst\n      ~~~\n      next\n  ~~~", "first\n  ~~~\n  next"),
            ("- 항목\n\n   ~~~py\n\tfirst\n\t  ~~~\n     next\n  ~~~", " first\n   ~~~\n  next"),
            (">   ~~~py\n>   first\n>     next\n> ~~~", "first\n  next")
        })
        {
            var doc = Markdown.ReadFile(source);
            Eq(doc.Blocks[^1].Text, body, "바깥 여백을 뺀 열에서 펜스 들여쓰기 계산");
            var pasted = new Editor(Markdown.Read(""));
            pasted.Paste(source);
            RoundTrip(pasted.Doc);
        }

        var diagram = new Editor(Markdown.Read("- 항목\n\n  ```mermaid\n  graph TD\n\n  A-->B\n  ```"));
        diagram.Move(diagram.Doc.Start(1));
        diagram.ApplyMermaid("graph TD\n\n  \nA-->C");
        RoundTrip(diagram.Doc);
    }

    private static void ListRules()
    {
        foreach (var (source, index, clip, expected) in new[]
        {
            ("- 항목\n\n- 다음", 0, "---\n", "- ***\n  항목\n\n- 다음"),
            ("- ", 0, "- - -", "- ***"),
            ("* 항목\r\n\r\n* 다음", 0, "  * * *\r\n", "* ---\r\n  항목\r\n\r\n* 다음"),
            ("- 부모\n\n  - 항목", 1, "----", "- 부모\n\n  - ***\n    항목"),
            ("> * 항목", 0, "***", "> * ---\n>   항목"),
            ("- 항목", 0, "  * * *  ", "- * * *  \n  항목"),
            ("* 항목", 0, "- - -", "* - - -\n  항목"),
            ("1. 항목", 0, "  ---", "1. ---\n   항목"),
            ("+ 항목", 0, "  ___", "+ ___\n  항목"),
            ("- 앞\n\n  항목", 1, "  ---", "- 앞\n\n    ---\n\n  항목")
        })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            editor.Move(editor.Doc.Start(index));
            editor.Paste(clip);
            Eq(Markdown.Write(editor.Doc), expected, "목록 안에 붙여넣은 구분선과 후속 문단 보존");
            RoundTrip(editor.Doc);
        }

        const string original = "-   * * *  \n    항목\n\n끝";
        var edit = new Editor(Markdown.ReadFile(original));
        edit.Move(edit.Doc.Text.Length);
        edit.Insert("!");
        Eq(Markdown.Write(edit.Doc), original + "!", "기존 글머리의 공백 폭과 구분선 원문 보존");
    }

    private static void Continuations()
    {
        // 원문 전체를 재사용할 수 없도록 매번 마지막 문단만 편집한다.
        static void Check(int example, string prefix, string text, params string[] paths)
        {
            foreach (string nl in new[] { "\n", "\r\n" })
            {
                string raw = (prefix + "\n\n뒤 문단").ReplaceLineEndings(nl);
                string visible = text + "\n뒤 문단";
                foreach (string suffix in new[] { "끝", "!" })
                {
                    var e = new Editor(Markdown.ReadFile(raw));
                    Eq(e.Doc.Text, visible, $"GFM {example} 표시 내용");
                    Eq(e.Doc.Blocks.SkipLast(1).Select(Shape).SequenceEqual(paths), true, $"GFM {example} 컨테이너 경로");
                    e.Move(e.Doc.Text.Length);
                    e.Insert(suffix);
                    raw += suffix;
                    visible += suffix;
                    Eq(Markdown.Write(e.Doc), raw, $"GFM {example} 뒤 문단만 수정하면 앞부분 원문 유지");
                    RoundTrip(e.Doc);
                }
            }
        }

        Check(219, ">\n> foo\n>  ", "foo", "Q*");
        Check(228, "> > > foo\nbar", "foo bar", "Q*/Q*/Q*");
        Check(229, ">>> foo\n> bar\n>>baz", "foo bar baz", "Q*/Q*/Q*");
        Check(270, "> 1. > Blockquote\ncontinued here.", "Blockquote continued here.", "Q*/L*/I*/Q*");
        Check(271, "> 1. > Blockquote\n> continued here.", "Blockquote continued here.", "Q*/L*/I*/Q*");
        Check(300, "* a\n  > b\n  >\n* c", "a\nb\nc", "L*/I*", "L/I/Q*", "L/I*");
        const string listing = "-\n  foo\n-\n  ```\n  bar\n  ```\n-\n      baz";
        Check(256, listing, "foo\nbar\nbaz", "L*/I*", "L/I*", "L/I*");
        Check(257, "-   \n  foo", "foo", "L*/I*");
        var items = new Editor(Markdown.ReadFile(listing));
        Eq(items.Doc.Blocks.Select(b => b.Kind).SequenceEqual([Kind.Bullet, Kind.Code, Kind.Code]), true,
            "글머리 다음 줄의 본문과 두 종류의 코드가 각 항목의 첫 블록");
        Eq(items.IsLooseList, false, "글머리만 있는 줄은 목록 간격에서 제외");
        foreach (int index in new[] { 0, 1, 2 })
        {
            items.Select(items.Doc.Start(index), items.Doc.Start(index) + 3);
            items.SetSourceMode(true);
            Eq(items.SelectedText, new[] { "foo", "bar", "baz" }[index], "소스 전환 시 글머리 다음 줄의 내용만 선택");
            items.SetSourceMode(false);
        }
        var empty = Markdown.Read("-\n- 다음");
        Eq((empty.Blocks.Count, empty.Blocks[0].Length), (2, 0), "다음 항목 앞의 빈 항목 유지");
        Eq(Markdown.Read("-\n\n  바깥").Blocks[1].Path.IsEmpty, true, "글머리 뒤에 빈 줄이 있으면 항목 종료");
        Eq(Markdown.Read("- [ ]\n  내용").Blocks[0].Kind, Kind.Task, "빈 체크박스를 별도 문단으로 유지");
        foreach (var head in new[] { "> > # 제목", "> >     코드", "> 1. > ```\n>    > 코드",
            "> > ~~~\n> > 코드\n> > ~~~", "> > | 이름 |\n> > | --- |\n> > 값", "> > 본문\n> >", "> > 본문\n" })
            Eq(Markdown.Read(head + "\n밖").Blocks[^1].Path.IsEmpty, true, $"본문이 끝난 뒤에는 기호 생략 불가 {head}");
        var nested = new Editor(Markdown.ReadFile("> 1. > 첫 줄\n이어지는 줄\n>    > 마지막\n> 2. 둘째"));
        Eq(nested.Doc.Text, "첫 줄 이어지는 줄 마지막\n둘째", "생략한 줄 다음에는 명시한 기호와 형제 항목을 다시 읽음");
        nested.Move(1);
        nested.Insert("!");
        RoundTrip(nested.Doc);
        Eq(Markdown.Read("> > 한글 | 글자\n다음").Text, "한글 | 글자 다음", "본문 안 파이프는 표 경계가 아님");
    }

    private static void QuoteSeparators()
    {
        const string quote = "> 나\n>\n> 다";
        foreach (var (source, fragment, expected) in new[]
        {
            ("- ", quote, "- > 나\n  >\n  > 다"),
            ("- 부모\n\n  - ", quote, "- 부모\n\n  - > 나\n    >\n    > 다"),
            ("10. ", "> 나\r\n>\r\n>\r\n> 다", "10. > 나\n    >\n    >\n    > 다"),
            ("- [ ] 할 일", "> > 나\n> >\n> > 다", "- [ ] 할 일\n\n  > > 나\n  > >\n  > > 다")
        })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            editor.Move(editor.Doc.Text.Length);
            editor.Paste(fragment);
            Eq(Markdown.Write(editor.Doc), expected, "붙여넣은 빈 인용 줄을 목록의 본문 열에 맞춤");
            RoundTrip(editor.Doc);
        }

        foreach (var (source, expected) in new[]
        {
            ("- 앞\n- > 나\n  >\n  > 다", "- 앞\n  - > 나\n    >\n    > 다"),
            ("> - 앞\n> - > 나\n>   >\n>   > 다", "> - 앞\n>   - > 나\n>     >\n>     > 다")
        })
        {
            var move = new Editor(Markdown.ReadFile(source));
            move.Move(move.Doc.Start(1));
            move.Indent();
            Eq(Markdown.Write(move.Doc), expected, "들여쓸 때 빈 인용 줄도 자식 항목으로 이동");
            RoundTrip(move.Doc);
        }

        const string original = "- > 나\r\n   > \t\r\n\t>\r\n  > 다\r\n\r\n끝";
        var edit = new Editor(Markdown.ReadFile(original));
        edit.Move(edit.Doc.Text.Length);
        edit.Insert("!");
        Eq(Markdown.Write(edit.Doc), original + "!", "기존 빈 인용 줄의 유효한 들여쓰기와 줄 끝 공백 보존");
        RoundTrip(edit.Doc);
    }

    private static void TaskText()
    {
        const string prefix = "- [ ] 가\n- [ ] ";
        var original = Markdown.ReadFile(prefix + "나");
        foreach (var token in new[] { "1. ", "2) ", "- ", "* ", "+ ", "# ", "###### ", "> ", "- [ ] ", "[x] ", "```" })
        {
            var editor = new Editor(original);
            editor.Move(original.Start(1));
            foreach (char c in token) editor.Insert(c.ToString());
            Eq((editor.Current.Kind, editor.Current.Text, editor.Current.Marker, editor.Caret),
                (Kind.Task, token + "나", original.Blocks[1].Marker, original.Start(1) + token.Length),
                $"체크박스 뒤에 입력한 {token}기호와 커서 위치 유지");
            RoundTrip(editor.Doc);

            string raw = prefix + token + "나";
            var read = Markdown.Read(raw);
            Eq((read.Blocks.Count, read.Blocks[1].Kind, read.Blocks[1].Text), (2, Kind.Task, token + "나"),
                $"파일에서 체크박스 뒤의 {token}기호를 본문으로 인식");
            Eq(Markdown.Write(read), raw, "체크박스 뒤의 원문 보존");
        }

        var task = new Editor(original);
        task.Move(original.Start(1));
        task.Insert("1. ");
        Eq(Markdown.Write(task.Doc), prefix + "1. 나", "번호 기호를 체크박스와 같은 줄에 저장");
        task.Undo();
        Eq(task.Doc, original, "체크 항목의 텍스트 입력 취소");
        task.Redo();
        task.Check(1);
        Eq(Markdown.Write(task.Doc), "- [ ] 가\n- [x] 1. 나", "체크 상태를 바꿔도 번호는 본문에 유지");

        var typed = Type("3) [x] # **강조**");
        Eq((typed.Current.Kind, typed.Current.Text, typed.Current.Done), (Kind.Task, "# 강조", true),
            "번호 작업 항목도 제목 단축키 제외");
        Eq(typed.Current.Content.Styles[^1].Has(Mark.Bold), true, "작업 항목의 인라인 단축키 유지");
        Eq(Markdown.Write(typed.Doc), "3) [x] # **강조**", "인라인 서식과 번호 작업 기호 유지");
        var nested = Markdown.Read("> - [x] # **제목**\r\n>   1. 자식\r\n>   - [ ] > 인용");
        Eq(nested.Blocks.Select(b => (b.Kind, b.Text, b.Depth)).SequenceEqual(
            [(Kind.Task, "# 제목", 0), (Kind.Number, "자식", 1), (Kind.Task, "> 인용", 1)]), true,
            "인용 안에서 체크박스가 있는 줄과 들여쓴 자식 구분");
        Eq(nested.Blocks[0].Content.Styles[^1].Has(Mark.Bold), true, "파일에서 인라인 서식 인식");
        RoundTrip(nested);
        var rule = Type("- [ ] ---");
        Eq((rule.Current.Kind, rule.Current.Text), (Kind.Task, "---"), "체크박스 옆 하이픈은 구분선으로 바꾸지 않음");
        RoundTrip(rule.Doc);
        var hardBreak = Type("- [ ] 1. 가");
        hardBreak.Enter(lineBreak: true);
        hardBreak.Insert("2. 나");
        Eq(Markdown.Write(hardBreak.Doc), "- [ ] 1. 가  \n  2\\. 나", "강제 개행 뒤의 번호만 보호");
        RoundTrip(hardBreak.Doc);
        foreach (var (source, kind) in new[] { ("1. 자식", Kind.Number), ("# 자식", Kind.H1),
            ("> 자식", Kind.Quote), ("```\n  자식\n  ```", Kind.Code) })
        {
            var child = new Editor(Markdown.ReadFile("- [x]\n  " + source));
            Eq((child.Doc.Blocks[1].Kind, child.Doc.Blocks[1].InList), (kind, true), "작업 항목 다음 줄의 하위 블록 유지");
            child.Move(child.Doc.Text.Length);
            child.Insert("!");
            Eq(Markdown.Write(child.Doc), "- [x]\n  " + source.Replace("자식", "자식!"), "하위 블록 편집 후 체크박스 원문 보존");
            RoundTrip(child.Doc);
        }
    }

    private static void TaskFormatting()
    {
        var original = Markdown.Read("본문\n\n1. [x] 완료");
        var editor = new Editor(original);
        int start = original.Start(1);
        editor.Move(start);
        foreach (var kind in new[] { Kind.H1, Kind.H6, Kind.Quote, Kind.Code })
        {
            editor.SetKind(kind);
            Eq(editor.Doc, original, $"체크 항목 첫 문단에 {kind} 적용 방지");
        }
        editor.ToggleQuote();
        Eq((editor.Doc, editor.CanUndo), (original, false), "직접 인용 명령도 변경 이력 없이 무시");
        editor.Select(original.Text.Length, 0);
        editor.SetKind(Kind.H2);
        Eq((editor.Doc, editor.CanFormatBlock), (original, false), "체크 항목을 포함한 역방향 선택 전체 보호");
        editor.Select(0, start);
        editor.SetKind(Kind.H2);
        Eq(editor.Doc.Blocks[0].Kind, Kind.H2, "선택 끝이 체크 항목 시작점이면 앞 문단에만 적용");

        var plain = new Editor(Markdown.ReadFile("- [x] 1. 나"));
        plain.SetKind(Kind.Body);
        Eq(Markdown.Write(plain.Doc), "1\\. 나", "체크 목록을 해제해도 번호를 본문으로 유지");
        RoundTrip(plain.Doc);

        foreach (var kind in new[] { Kind.Body, Kind.H1, Kind.Quote, Kind.Code })
        {
            var child = new Editor(Markdown.Read("- [ ]"));
            child.Enter(after: true, lineBreak: true);
            child.Insert("내용");
            child.SetKind(kind);
            Eq((child.Current.Kind, child.Current.InList), (kind, true), $"체크 항목 후속 문단에서 {kind} 허용");
            RoundTrip(child.Doc);
        }
    }

    private static void TaskBlocks()
    {
        foreach (var insert in new Action<Editor>[]
        {
            e => e.Paste("# 제목"),
            e => e.Paste("> 인용"),
            e => e.ApplyMermaid("graph LR\nA --> B"),
            e => e.InsertTable(2, 2)
        })
        {
            var original = Markdown.ReadFile("- [x] 내용");
            var editor = new Editor(original);
            insert(editor);
            Eq((editor.Doc.Blocks[0].Kind, editor.Doc.Blocks[0].Done, editor.Doc.Blocks[0].Text),
                (Kind.Task, true, ""), "맨 앞에 블록을 삽입할 때 체크박스 유지");
            Eq(editor.Doc.Blocks[1].InList, true, "삽입한 블록은 같은 항목 안에 배치");
            RoundTrip(editor.Doc);
            editor.Undo();
            Eq(editor.Doc, original, "한 번에 체크 항목의 블록 삽입 취소");
        }
    }

    private static void TaskChildren()
    {
        var picture = new DocumentImage("그림", "image.png");
        foreach (string child in new[] { "| a | b |\n|---|---|\n| 1 | 2 |", "> 인용", "~~~cs\n코드\n~~~",
            "~~~mermaid\ngraph LR\nA --> B\n~~~", "---", "# 제목" })
        {
            string source = "- [ ] 항목\n\n  " + child.Replace("\n", "\n  ");
            var original = Markdown.ReadFile(source);
            var edit = new Editor(original);
            edit.Select(0, 2);
            edit.InsertImages([picture]);
            Eq((edit.Doc.Blocks[0].Kind, edit.Doc.Blocks[0].Content.OnlyImage), (Kind.Task, picture),
                "선택한 작업 항목의 글자만 그림으로 교체");
            Eq((edit.Row, Shape(edit.Current), edit.Current.Text), (1, "L/I", ""), "그림 뒤 입력 문단도 같은 항목");
            Eq(Markdown.Write(edit.Doc), source.Replace("항목", "![그림](image.png)\n\n  &nbsp;"),
                "그림 뒤의 자식 앞에 체크박스를 추가하지 않음");
            RoundTrip(edit.Doc);
            edit.Undo();
            Eq((edit.Doc, edit.SelectedText), (original, "항목"), "그림 삽입 취소 후 선택과 자식 유지");
            edit.Redo();
            edit.Insert("설명");
            Eq(Markdown.Write(edit.Doc), source.Replace("항목", "![그림](image.png)\n\n  설명"), "설명과 자식 모두 같은 항목");
            RoundTrip(edit.Doc);

            var remaining = original.Change(0, 1, []);
            Eq((remaining.Blocks[0].Kind, remaining.Blocks[0].Text), (Kind.Task, ""), "첫 문단 제거 시 체크박스를 분리");
            Eq(Shape(remaining.Blocks[1]), Shape(original.Blocks[1]), "구조가 있는 자식은 체크박스 다음 줄에 유지");
            if (child == "---")
                Eq(Markdown.Write(remaining), "- [ ] \n  ***", "빈 체크박스를 제목으로 바꾸지 않는 구분선");
            RoundTrip(remaining);
            if (child != "---") CutAndPaste(original);
        }

        // 길이가 0인 구분선은 앞뒤 문단과 함께 선택한다.
        CutAndPaste(Markdown.ReadFile("- [x] 항목\n\n  ---\n\n  설명"));
        CutAndPaste(Markdown.ReadFile("- [x] 항목\n\n  설명\n\n  ---"));

        static void CutAndPaste(Document original)
        {
            var cut = new Editor(original);
            cut.Select(original.Start(1), original.Text.Length);
            var fragment = cut.CopySelection();
            Eq(fragment.Blocks.All(b => !b.InList), true, "자식 블록만 복사하면 부모 체크박스 제외");
            RoundTrip(fragment);
            cut.Delete(false);
            cut.Paste(fragment);
            Eq(cut.Doc.Text, original.Text, "자식을 잘라 제자리에 붙여넣은 뒤 내용 유지");
            Eq(cut.Doc.Blocks.Select(Shape).SequenceEqual(original.Blocks.Select(Shape)), true, "원래 자식 깊이로 복원");
            RoundTrip(cut.Doc);
            cut.Undo();
            cut.Undo();
            Eq(cut.Doc, original, "자식 붙여넣기와 잘라내기 취소");
        }

        const string nested = "> 7) [x] 항목\r\n>\r\n>    > 인용\r\n> 8) 다음";
        var numbered = new Editor(Markdown.ReadFile(nested));
        numbered.Select(2, 0);
        numbered.InsertImages([picture]);
        Eq(numbered.Doc.Blocks[0].Done, true, "인용 안에서 역방향 선택한 번호 항목의 완료 상태 유지");
        Eq(numbered.Doc.Blocks[3].Number, 8, "그림 뒤 자식과 다음 번호 항목 구분");
        RoundTrip(numbered.Doc);
        numbered.Undo();
        numbered.Select(numbered.Doc.Start(1), numbered.Doc.Start(2) - 1);
        var quote = numbered.CopySelection();
        Eq(Markdown.Write(quote), "> 인용", "자식 인용만 복사할 때 바깥 인용과 작업 번호 제외");
        numbered.Delete(false);
        numbered.Paste(quote);
        Eq(Markdown.Write(numbered.Doc), nested, "제자리에 붙여넣어도 인용 깊이와 번호, 개행 유지");
        RoundTrip(numbered.Doc);
    }

    internal const string DiagramTask = "- [ ] 부모\n\n  ```mermaid\n  graph TD\n  ```\n  - 자식2\n- [ ] 둘째";

    private static void DiagramEdges()
    {
        var picture = new DocumentImage("그림", "image.png");
        foreach (string source in new[]
        {
            DiagramTask, DiagramTask.Replace("[ ] ", ""), DiagramTask.Replace("  - 자식2\n", ""),
            "> 3. [x] 부모\r\n>\r\n>    ~~~mermaid\r\n>    graph TD\r\n>    ~~~\r\n>    - 자식\r\n> 4. 둘째",
            "> ```mermaid\n> graph TD\n> ```\n> - 자식",
            "- ```mermaid\n  graph TD\n  ```\n  - 자식\n- 둘째"
        })
        {
            var original = Markdown.ReadFile(source);
            int row = original.Blocks.FindIndex(b => b.IsMermaid);
            var diagram = original.Blocks[row];
            var path = diagram.Path.Continued();
            foreach (bool before in new[] { false, true })
            foreach (var (name, insert, image) in new (string, Action<Editor>, bool)[]
            {
                ("이미지 삽입", e => e.InsertImages([picture]), true),
                ("이미지 붙여넣기", e => e.Paste("![그림](image.png)"), true),
                ("평문 붙여넣기", e => e.Paste("본문"), false),
                ("서식 붙여넣기", e => e.Paste("**본문**"), false),
                ("직접 입력", e => e.Insert("본문"), false),
                ("한글 조합", e => { e.Compose("본문", 2, 2); e.FinishComposition(); }, false)
            })
            {
                var editor = new Editor(original);
                int at = original.Start(row) + (before ? 0 : diagram.Length);
                editor.Move(at);
                insert(editor);
                string test = $"도표 {(before ? "앞" : "뒤")} {name} {source}";
                var blocks = editor.Doc.Blocks;
                int added = image && !before ? 2 : 1;
                Eq(blocks.Count, original.Blocks.Count + added, test + " 불필요한 항목 없음");
                Eq(blocks[row].Path.SequenceEqual(diagram.Path), true, test + " 첫 블록의 시작 경계");
                Eq(blocks.Skip(row + 1).Take(added).All(b => b.Path.SequenceEqual(path)), true, test + " 같은 경로 유지");
                Eq(blocks.Skip(row + added + 1).SequenceEqual(original.Blocks.Skip(row + 1)), true, test + " 자식과 형제 유지");
                var content = blocks[before ? row : row + 1].Content;
                if (image) Eq(content.OnlyImage, picture, test + " 이미지");
                else Eq(content.Text, "본문", test + " 본문");
                Eq(blocks.Single(b => b.IsMermaid).Source, diagram.Source, test + " 도표 원문");
                Eq(editor.Row, before ? row : row + added, test + " 입력 위치");
                RoundTrip(editor.Doc);
                var edited = editor.Doc;
                editor.Undo();
                Eq((editor.Doc, editor.Caret), (original, at), test + " 한 번에 취소");
                editor.Redo();
                Eq(editor.Doc, edited, test + " 다시 실행");
            }

            var enter = new Editor(original);
            enter.Move(original.Start(row) + diagram.Length);
            enter.Enter(after: true);
            Eq((enter.Row, enter.Current.Text, enter.Current.Path.SequenceEqual(path)), (row + 1, "", true),
                "Ctrl+Enter로 도표 바로 뒤에 같은 항목의 본문 삽입");
            RoundTrip(enter.Doc);
            enter.Undo();
            Eq(enter.Doc, original, "도표 뒤 문단 삽입 취소");
        }

        var fragment = new Editor(Markdown.ReadFile(DiagramTask));
        fragment.Move(fragment.Doc.Start(2) - 1);
        fragment.Paste("**본문**\n\n> 인용");
        RoundTrip(fragment.Doc);
        var reopened = Markdown.ReadFile(Markdown.Write(fragment.Doc));
        Eq((Shape(reopened.Blocks[2]), reopened.Blocks[2].Content.Styles[0].Marks),
            ("L/I", Mark.Bold), "도표 뒤 여러 문단의 본문 서식 유지");
        Eq((Shape(reopened.Blocks[3]), reopened.Blocks[3].Text),
            ("L/I/Q*", "인용"), "붙여넣은 인용을 부모 항목 안에 유지");

        string prefix = DiagramTask[..DiagramTask.IndexOf("\n  - 자식2", StringComparison.Ordinal)];
        foreach (string tail in new[] { "\n\n  후속", "\n\n바깥", "" })
        {
            var editor = new Editor(Markdown.ReadFile(prefix + tail));
            editor.Move(editor.Doc.Start(2) - 1);
            editor.InsertImages([picture, picture]);
            Eq((editor.Row, Shape(editor.Current), editor.Current.Text),
                (4, "L/I", tail == "\n\n  후속" ? "후속" : ""), "같은 항목의 후속 문단만 그림 설명에 재사용");
            Eq(editor.Caret, editor.Doc.Start(4), "두 번째 그림 뒤 문단의 첫 글자 앞에 입력");
            RoundTrip(editor.Doc);
            editor.Insert("설명");
            Eq(Shape(editor.Current), "L/I", "그림 설명을 입력해도 부모 작업 항목 안에 유지");
            RoundTrip(editor.Doc);
        }
    }

    private static void ConvertListsToBody()
    {
        foreach (var (source, expected) in new[]
        {
            ("- 하나\n- > - 둘", "하나\n\n둘"),
            ("- 하나\n\n- 1. 자식\n\n- 셋", "하나\n\n자식\n\n셋"),
            ("- 부모\n  - **자식**\n  - > 1. 손자\n- 끝", "부모\n\n**자식**\n\n손자\n\n끝")
        })
        {
            var doc = Markdown.Read(source);
            var editor = new Editor(doc);
            editor.Select(0, doc.Text.Length);
            editor.SetKind(Kind.Body);
            Eq(editor.Doc.Blocks.All(b => b.Kind == Kind.Body && b.Path.IsEmpty), true, "선택한 목록과 인용을 모두 본문으로 변환");
            Eq(editor.SelectedText, doc.Text, "본문 변환 후 선택 유지");
            Eq(Markdown.Write(editor.Doc), expected, "본문 문단 경계와 인라인 서식 보존");
            RoundTrip(editor.Doc);
            editor.Undo();
            Eq(editor.Doc, doc, "중첩 목록 본문 변환을 한 번에 취소");
            editor.Redo();
            Eq(Markdown.Write(editor.Doc), expected, "중첩 목록 본문 변환 다시 실행");
        }

        var partial = new Editor(Markdown.Read("- 앞\n- 하나\n- > - 둘\n- [x] 뒤"));
        int anchor = partial.Doc.Start(3), caret = partial.Doc.Start(1);
        partial.Select(anchor, caret);
        partial.SetKind(Kind.Body);
        Eq((partial.Anchor, partial.Caret), (anchor, caret), "역방향 선택 범위 유지");
        Eq(partial.Doc.Blocks.Select(Shape).SequenceEqual(["L*/I*", "", "", "L*/I*"]), true, "선택 밖의 앞뒤 목록만 유지");
        Eq(partial.Doc.Blocks[^1].Done, true, "뒤 항목의 체크 상태 유지");
        RoundTrip(partial.Doc);

        var quote = new Editor(Markdown.Read("- 앞\n- > - 둘\n  > - 셋\n- 뒤"));
        quote.Select(0, quote.Doc.Start(2));
        quote.SetKind(Kind.Body);
        Eq(Markdown.Write(quote.Doc), "앞\n\n둘\n> - 셋\n- 뒤", "선택 밖 형제에서 인용과 목록 다시 시작");
        RoundTrip(quote.Doc);

        var table = new Editor(Markdown.Read("- 앞\n- > - 둘\n\n  | 이름 |\n  | --- |\n  | 값 |\n\n- 뒤"));
        foreach (int end in new[] { table.Doc.Start(3), table.Doc.Start(4) - 1 })
        {
            table.Select(0, end);
            table.SetKind(Kind.Body);
            Eq(table.Doc.Blocks.Select(Shape).SequenceEqual(["", "", "T*", "T", "L*/I*"]), true,
                "표를 제외하거나 통째로 선택해도 해제한 목록 밖으로 자식 표 이동");
            RoundTrip(table.Doc);
            table.Undo();
        }

        var nested = new Editor(Markdown.Read("- 부모\n  - 하나\n  - > - 둘\n- 끝"));
        nested.Select(nested.Doc.Start(1), nested.Doc.Start(3));
        nested.SetKind(Kind.Body);
        Eq(nested.Doc.Blocks.Select(Shape).SequenceEqual(["L*/I*", "L/I", "L/I", "L/I*"]), true,
            "자식들만 본문으로 바꾸면 부모 항목 안에 유지");
        RoundTrip(nested.Doc);
    }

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
        var paths = doc.Blocks.Select(b => b.Path).ToArray();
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
        Eq(ReaderErrors(), 3, "시작 경계가 잘못된 경로 거부");
        static int ReaderErrors()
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
