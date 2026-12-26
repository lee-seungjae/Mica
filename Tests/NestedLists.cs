using Oonmo;
using static Checks;

static class NestedLists
{
    private static void Check(Editor editor, string expected, params int[] depths)
    {
        var doc = editor.Doc;
        Eq(doc.Blocks.Select(b => b.Depth).SequenceEqual(depths), true, $"화면의 목록 깊이 {expected}");
        var saved = Markdown.Write(doc);
        Eq(saved, expected, "들여쓰기와 번호를 반영한 저장");
        var read = Markdown.Read(saved);
        Eq(read.Text, doc.Text, "재열기 후 보이는 글자와 줄바꿈");
        static IEnumerable<(Kind, int, int, bool)> Shape(Document d) =>
            d.Blocks.Select(b => (b.Kind, b.Depth, b.Number, b.Done));
        Eq(Shape(read).SequenceEqual(Shape(doc)), true, $"재열기 후 계층과 번호, 체크 상태 {saved}");
        Eq(read.Blocks.SelectMany(b => b.Content.Styles).SequenceEqual(doc.Blocks.SelectMany(b => b.Content.Styles)),
            true, "목록의 글자별 서식 보존");
        Eq(Markdown.Write(read), saved, "재저장 후 원문 유지");
    }

    public static void Run()
    {
        const string mixed = "5. 교통\r\n   - [x] 항공권\r\n     * __날짜__  \r\n       확인\r\n" +
            "   - [ ] 차량\r\n1. 숙소\r\n   1)  호텔\r\n   1)  민박\r\n1. 짐";
        var read = new Editor(Markdown.Read(mixed));
        Check(read, mixed, 0, 1, 2, 1, 0, 1, 1, 0);
        Eq(read.Doc.Blocks.Where(b => b.Kind == Kind.Number).Select(b => b.Number).SequenceEqual([5, 6, 1, 2, 7]),
            true, "부모와 자식 목록의 번호를 독립적으로 계산");
        Eq(read.Doc.Text, "교통\n항공권\n날짜\n확인\n차량\n숙소\n호텔\n민박\n짐", "목록 기호와 들여쓰기는 편집 글자에서 제외");
        read.Move(read.Doc.Start(3) + 2);
        read.Insert(" 예약");
        Check(read, mixed.Replace("차량", "차량 예약"), 0, 1, 2, 1, 0, 1, 1, 0);
        var tab = new Editor(Markdown.Read("- 부모\n\t- 자식\n\t\t- 손자"));
        Check(tab, "- 부모\n\t- 자식\n\t\t- 손자", 0, 1, 2);
        var code = new Editor(Markdown.Read("    - 코드\n\n```\n- 항목\n  - 내부\n```"));
        Eq(code.Doc.Blocks.Any(b => b.IsList), false, "들여쓴 코드와 코드 블록 내부는 목록에서 제외");

        EditedMargins();
        ConvertedMargins();
        Indent();
        Enter();
        DeleteParent();
        Numbers();
        Clipboard();
        ExternalPaste();
    }

    private static void EditedMargins()
    {
        foreach (var (source, depths) in new (string, int[])[]
        {
            ("  - 가\n  - 나", [0, 0]),
            ("   * 가\n   * 나", [0, 0]),
            ("   1. 가\n   2. 나", [0, 0]),
            ("  - [ ] 가\n  - [x] 나", [0, 0]),
            ("  - [X]   가\n  - [ ] 나", [0, 0]),
            ("   9. 앞\n   1. 가\n      - 자식\n   1. 나", [0, 0, 1, 0]),
            ("  - 앞\n  - 가\n  - 나", [0, 0, 0]),
            (">   - 가\r\n>   - 나", [0, 0]),
            ("- 부모\n    - 가\n    - 나", [0, 1, 1]),
            ("-   가\n  - 나", [0, 0]),
            ("  - 가\n      - 자식\n  - 나", [0, 1, 0])
        })
        {
            var edit = new Editor(Markdown.ReadFile(source));
            edit.Move(edit.Doc.Text.IndexOf('가') + 1);
            edit.Insert("X");
            Check(edit, source.Replace("가", "가X"), depths);
        }

        var bullet = new Editor(Markdown.ReadFile("  - 가\n  - 나"));
        bullet.Select(0, 1);
        bullet.Toggle(Mark.Bold);
        Check(bullet, "  - **가**\n  - 나", 0, 0);
        bullet.Move(1);
        bullet.Enter();
        Check(bullet, "  - **가**\n  - \n  - 나", 0, 0, 0);
        bullet.Indent();
        Check(bullet, "  - **가**\n\n    - \n  - 나", 0, 1, 0);

        var task = new Editor(Markdown.ReadFile("   -  [ ] 가\n   - [x] 나"));
        task.Check(0);
        Check(task, "   -  [x] 가\n   - [x] 나", 0, 0);
        task.Move(1);
        task.Enter();
        task.Insert("새 항목");
        Check(task, "   -  [x] 가\n   -  [ ] 새 항목\n   - [x] 나", 0, 0, 0);

        var repeated = new Editor(Markdown.ReadFile("9. 앞\n1. [ ] 가\n   - 자식\n1. 나"));
        repeated.Check(1);
        Check(repeated, "9. 앞\n1. [x] 가\n   - 자식\n1. 나", 0, 0, 1, 0);

        var numbers = new Editor(Markdown.ReadFile("   8) 가나\n   9) 다\n      - 자식"));
        numbers.Move(1);
        numbers.Enter();
        Check(numbers, "   8) 가\n   9) 나\n   10) 다\n       - 자식", 0, 0, 0, 1);

        var lines = new Editor(Markdown.ReadFile("  - 가나\n  - 다"));
        lines.Move(1);
        lines.Enter(lineBreak: true);
        Check(lines, "  - 가  \n    나\n  - 다", 0, 0);

        var empty = new Editor(Markdown.ReadFile("  -\n  - 나"));
        empty.Insert("가");
        Check(empty, "  - 가\n  - 나", 0, 0);

        var moved = new Editor(Markdown.ReadFile("  1. 가\n  2.   나\n  3. 다"));
        moved.Move(moved.Doc.Start(1));
        moved.Indent();
        Check(moved, "  1. 가\n     1.   나\n  2. 다", 0, 1, 0);
    }

    private static void ConvertedMargins()
    {
        foreach (string indent in new[] { "  ", "   ", " ", "" })
        {
            string rest = $"\n{indent}- 나\n{indent}- 다";
            var original = Markdown.ReadFile(indent + "- 가" + rest);
            string body = indent + "  ";
            foreach (var (kind, first) in new[]
            {
                (Kind.Task, "- [ ] 가"), (Kind.Number, "1. 가"), (Kind.H1, "- # 가"),
                (Kind.Quote, "- > 가"), (Kind.Code, $"- ```\n{body}가\n{body}```")
            })
            {
                var edit = new Editor(original);
                edit.SetKind(kind);
                Check(edit, indent + first + rest, 0, 0, 0);
                edit.Undo();
                Eq(edit.Doc, original, $"{kind} 변환 취소 후 원문 복원");
                edit.Redo();
                Eq(Markdown.Write(edit.Doc), indent + first + rest, $"{kind} 변환 다시 실행");
            }
        }

        var partial = new Editor(Markdown.ReadFile("  - 가\n  - 나\n  - 다"));
        partial.Select(0, 3);
        partial.SetKind(Kind.Task);
        Check(partial, "  - [ ] 가\n  - [ ] 나\n  - 다", 0, 0, 0);

        foreach (var (source, kind, expected) in new[]
        {
            ("  - [x] 가\n  - 나", Kind.Bullet, "  - 가\n  - 나"),
            ("  1. 가\n  2. 나", Kind.Bullet, "  - 가\n  1. 나"),
            ("-   가\n   - 나", Kind.Task, "-   [ ] 가\n   - 나"),
            (">   - 가\r\n>   - 나", Kind.Task, ">   - [ ] 가\r\n>   - 나"),
            ("  - > 가\n  - 나", Kind.Quote, "  - 가\n  - 나"),
            ("  - > 가\n  - 나", Kind.H2, "  - > ## 가\n  - 나"),
            ("  -\n    가\n  - 나", Kind.Task, "  - [ ] 가\n  - 나"),
            ("  -\n    가\n  - 나", Kind.H1, "  - # 가\n  - 나"),
            ("1. 가\n  2. 나", Kind.Bullet, "-  가\n  1. 나"),
            ("> 1. 가\n>   2. 나", Kind.Bullet, "> -  가\n>   1. 나"),
            ("12) 가\n   13) 나", Kind.Task, "-   [ ] 가\n   12) 나")
        })
        {
            var edit = new Editor(Markdown.ReadFile(source));
            edit.SetKind(kind);
            Check(edit, expected, 0, 0);
        }

        var parent = new Editor(Markdown.ReadFile("  - 가\n    - 자식\n  - 나"));
        parent.SetKind(Kind.Number);
        Check(parent, "  1. 가\n     - 자식\n  - 나", 0, 1, 0);
        parent.Undo();
        parent.SetKind(Kind.Task);
        Check(parent, "  - [ ] 가\n    - 자식\n  - 나", 0, 1, 0);

        var narrow = new Editor(Markdown.ReadFile("1. 가\n   - 자식\n  2. 나"));
        narrow.SetKind(Kind.Bullet);
        Check(narrow, "-  가\n   - 자식\n  2. 나", 0, 1, 0);

        var quoted = new Editor(Markdown.ReadFile("  - > 가\n  - 나"));
        quoted.SetKind(Kind.Task);
        Check(quoted, "  - > - [ ] 가\n  - 나", 1, 0);

        var nested = new Editor(Markdown.ReadFile("- 부모\n    - 가\n    - 나\n- 둘째"));
        nested.Move(nested.Doc.Start(1));
        nested.SetKind(Kind.Task);
        Check(nested, "- 부모\n    - [ ] 가\n    - 나\n- 둘째", 0, 1, 1, 0);
    }

    private static void Indent()
    {
        var edit = new Editor(Markdown.Read("- 여행 준비\n  - 숙소\n  - 항공권\n- 여행 일정"));
        edit.Indent();
        edit.Indent(outdent: true);
        Eq(edit.CanUndo, false, "부모가 될 앞 항목이 없거나 이미 최상위이면 목록 깊이 유지");
        edit.Move(edit.Doc.Start(1));
        edit.Indent();
        Eq(edit.CanUndo, false, "첫 자식을 두 단계 아래로 건너뛰어 들여쓰지 않음");
        edit.Indent(outdent: true);
        Check(edit, "- 여행 준비\n- 숙소\n  - 항공권\n- 여행 일정", 0, 0, 1, 0);
        edit.Undo();
        edit.Delete(true);
        Check(edit, "- 여행 준비\n- 숙소\n  - 항공권\n- 여행 일정", 0, 0, 1, 0);
        edit.Delete(true);
        Eq(edit.Current.Kind, Kind.Body, "최상위에서 Backspace로 본문 전환");
        Eq(edit.Doc.Blocks[2].Depth, 0, "부모가 본문이 된 자식은 최상위로 이동");

        const string source = "- 앞\n- 부모\n  - [x] 자식\n    - 손자\n- 형제\n  - 자식2\n- 끝";
        var multi = new Editor(Markdown.Read(source));
        int anchor = multi.Doc.Start(5), caret = multi.Doc.Start(1);
        multi.Select(anchor, caret);
        int changes = 0;
        multi.Changed += () => changes++;
        multi.Indent();
        Eq(changes, 1, "여러 항목과 자손을 한 번에 이동");
        Eq((multi.Anchor, multi.Caret), (anchor, caret), "역방향 선택 범위 보존");
        Check(multi, "- 앞\n  - 부모\n    - [x] 자식\n      - 손자\n  - 형제\n    - 자식2\n- 끝", 0, 1, 2, 3, 1, 2, 0);
        multi.Undo();
        Eq(Markdown.Write(multi.Doc), source, "한 번에 전체 들여쓰기 취소");
        multi.Redo();
        multi.Indent(outdent: true);
        Check(multi, source, 0, 0, 1, 2, 0, 1, 0);
        multi.Select(caret, multi.Doc.Start(4));
        multi.Indent();
        Eq(multi.Doc.Blocks[4].Depth, 0, "선택 끝에 걸친 다음 항목은 이동하지 않음");
    }

    private static void Enter()
    {
        var edit = new Editor(Markdown.Read("5. 부모\n   - 자식\n     - 손자\n6. 마지막"));
        edit.Move(2);
        edit.Enter();
        Eq(edit.Caret, edit.Doc.Start(3), "자손 다음의 새 형제에 캐럿 배치");
        edit.Compose("ㅎ", 1, 1);
        edit.Insert("한");
        Check(edit, "5. 부모\n   - 자식\n     - 손자\n6. 한\n7. 마지막", 0, 1, 2, 0, 0);
        edit.Undo();
        edit.Undo();
        edit.Move(edit.Doc.Start(1) + 1);
        edit.Enter();
        Check(edit, "5. 부모\n   - 자\n     - 손자\n   - 식\n6. 마지막", 0, 1, 2, 1, 0);
        edit.Move(edit.Doc.Start(3) + 1);
        edit.Enter(lineBreak: true);
        edit.Insert("계속");
        Check(edit, "5. 부모\n   - 자\n     - 손자\n   - 식  \n     계속\n6. 마지막", 0, 1, 2, 1, 0);

        var task = new Editor(Markdown.Read("- 준비\n  - [x] 확인"));
        task.Move(task.Doc.Text.Length);
        task.Enter();
        Eq((task.Current.Depth, task.Current.Done), (1, false), "새 하위 체크 항목은 미완료");
        task.Enter();
        Eq((task.Current.Depth, task.Current.Kind), (0, Kind.Task), "빈 하위 항목은 한 단계만 내어쓰기");
        task.Enter();
        Eq(task.Current.Kind, Kind.Body, "최상위 빈 항목에서 목록 종료");

        var after = new Editor(Markdown.Read("- 부모\n  - 자식\n    - 손자"));
        after.Enter(after: true);
        after.Insert("본문");
        Check(after, "- 부모\n  - 자식\n    - 손자\n\n본문", 0, 1, 2, 0);
    }

    private static void DeleteParent()
    {
        const string source = "- 부모\n   - 자식\n     - 손자\n- 형제";
        var doc = Markdown.ReadFile(source);
        var edit = new Editor(doc);
        edit.Move(2);
        edit.Delete(false);
        Check(edit, "- 부모자식\n  - 손자\n- 형제", 0, 1, 0);
        Eq(edit.Caret, 2, "부모와 자식의 병합 지점에 캐럿 유지");
        edit.Undo();
        Eq((edit.Doc, edit.Caret), (doc, 2), "병합과 손자 승격을 한 번에 취소");
        edit.Redo();
        edit.Move(edit.Doc.Start(2) - 1);
        edit.Enter();
        edit.Insert("추가");
        Check(edit, "- 부모자식\n  - 손자\n  - 추가\n- 형제", 0, 1, 1, 0);

        foreach (string replacement in new[] { "", "교체" })
        {
            edit = new Editor(doc);
            int anchor = doc.Start(2) - 1;
            edit.Select(anchor, 0);
            edit.Insert(replacement);
            Check(edit, $"- {replacement}\n  - 손자\n- 형제", 0, 1, 0);
            edit.Undo();
            Eq((edit.Doc, edit.Anchor, edit.Caret), (doc, anchor, 0), "교체 취소로 원문과 역방향 선택 복원");
        }

        edit = new Editor(doc);
        edit.Select(0, doc.Start(1));
        edit.Delete(false);
        Check(edit, "- 자식\n  - 손자\n- 형제", 0, 1, 0);
        edit.Undo();
        edit.Select(0, doc.Start(2));
        edit.Delete(true);
        Check(edit, "- 손자\n- 형제", 0, 0);

        var branch = new Editor(Markdown.Read("- 앞\n- 부모\n  - [x] 자식\n    - 손자\n  - 둘째\n- 형제"));
        branch.Select(branch.Doc.Start(1), branch.Doc.Start(2));
        branch.Delete(false);
        Check(branch, "- 앞\n- [x] 자식\n  - 손자\n- 둘째\n- 형제", 0, 0, 1, 0, 0);

        var quote = new Editor(Markdown.Read("> - 부모\n>\n>   5. 자식\n>   6. 둘째\n> - 형제"));
        quote.Select(0, quote.Doc.Start(1));
        quote.Delete(false);
        Check(quote, "> 5. 자식\n> 6. 둘째\n> - 형제", 0, 0, 0);

        var explicitEmpty = new Editor(Markdown.Read("- 부모\n  - 자식\n    - - 손자\n- 형제"));
        explicitEmpty.Move(2);
        explicitEmpty.Delete(false);
        Check(explicitEmpty, "- 부모자식\n  - - 손자\n- 형제", 0, 2, 0);
    }

    private static void Numbers()
    {
        var edit = new Editor(Markdown.Read("8. 앞\n9. 부모\n   - __자식__  \n     계속\n10. 뒤"));
        edit.Move(1);
        edit.Enter();
        edit.Insert("추가");
        Check(edit, "8. 앞\n9. 추가\n10. 부모\n    - __자식__  \n      계속\n11. 뒤", 0, 0, 0, 1, 0);
        edit.Select(edit.Doc.Start(1), edit.Doc.Start(2));
        edit.Delete(false);
        Check(edit, "8. 앞\n9. 부모\n   - __자식__  \n     계속\n10. 뒤", 0, 0, 1, 0);
        edit.Select(0, edit.Doc.Start(3));
        edit.Delete(false);
        Check(edit, "8. 뒤", 0);

        var group = new Editor(Markdown.Read("5. 가\n6. 나\n7. 다\n8. 라"));
        group.Select(group.Doc.Start(1), group.Doc.Start(3));
        group.Indent();
        Check(group, "5. 가\n   1. 나\n   2. 다\n6. 라", 0, 1, 1, 0);
        group.Indent(outdent: true);
        Check(group, "5. 가\n6. 나\n7. 다\n8. 라", 0, 0, 0, 0);

        var reset = new Editor(Markdown.Read("1. 가\n   1. 나\n   2. 다\n   3. 라\n2. 마"));
        reset.Move(reset.Doc.Start(1));
        reset.Indent(outdent: true);
        Check(reset, "1. 가\n2. 나\n   1. 다\n   2. 라\n3. 마", 0, 0, 1, 1, 0);

        // 빈 줄이 없으면 GitHub에서 '3. 뒤'를 앞 항목의 본문으로 해석한다.
        var promoted = new Editor(Markdown.Read("- 상위\n  - 중간\n    - 앞\n    3. 뒤"));
        promoted.Move(promoted.Doc.Start(2));
        promoted.Indent(outdent: true);
        Check(promoted, "- 상위\n  - 중간\n  - 앞\n\n    3. 뒤", 0, 1, 1, 2);
        var empty = Type("- 부모");
        empty.Enter();
        empty.Indent();
        Check(empty, "- 부모\n\n  - ", 0, 1);
        empty.Select(0, 2);
        empty.Delete(true);
        Check(empty, "- \n  - ", 0, 1);
        var separated = new Editor(Markdown.Read("- \n\n  - 다음"));
        Check(separated, "- \n\n  - 다음", 0, 0);
        var loose = new Editor(Markdown.Read("- 부모\n\n  - 다음"));
        loose.Select(0, 2);
        loose.Delete(true);
        Check(loose, "- \n  - 다음", 0, 1);
    }

    private static void Clipboard()
    {
        var indented = new Editor(Markdown.ReadFile("  - 가\n  - 나"));
        indented.Select(0, indented.Doc.Text.Length);
        var target = new Editor(Markdown.ReadFile("- 앞\n- "));
        target.Move(target.Doc.Text.Length);
        target.Paste(indented.CopySelection());
        Check(target, "- 앞\n- 가\n- 나", 0, 0, 0);

        var edit = new Editor(Markdown.Read("- 여행\n  - [x] **숙소**\n    - [위치](https://example.org)\n  - 교통"));
        edit.Select(edit.Doc.Start(1), edit.Doc.Start(3));
        var copy = edit.CopySelection();
        Eq(Markdown.Write(copy), "- [x] **숙소**\n  - [위치](https://example.org)", "복사한 하위 목록을 독립된 목록으로 변환");
        // 글머리만 있는 들여쓴 하이픈은 밑줄 제목이므로 편집 명령으로 빈 자식을 만든다.
        var paste = Type("- 새 목록");
        paste.Enter();
        paste.Indent();
        paste.Move(paste.Doc.Text.Length);
        paste.Paste(copy);
        Check(paste, "- 새 목록\n  - [x] **숙소**\n    - [위치](https://example.org)", 0, 1, 2);
        paste.Move(paste.Doc.Start(1) + 2);
        paste.Paste("- 다른 숙소\n  - 주소");
        Check(paste, "- 새 목록\n  - [x] **숙소**\n    - [위치](https://example.org)\n  - 다른 숙소\n    - 주소",
            0, 1, 2, 1, 2);
        paste.Undo();
        paste.SetKind(Kind.Number);
        Check(paste, "- 새 목록\n  1. **숙소**\n     - [위치](https://example.org)", 0, 1, 2);
    }

    private static void ExternalPaste()
    {
        foreach (var indent in new[] { "  ", "   " })
        {
            var append = new Editor(Markdown.ReadFile("- 첫\n- 둘"));
            append.Move(append.Doc.Text.Length);
            append.Enter();
            var before = append.Doc;
            append.Paste(indent + "- 자식");
            Check(append, "- 첫\n- 둘\n- 자식", 0, 0, 0);
            append.Undo();
            Eq(append.Doc, before, "붙여넣기 한 번에 취소");
            append.Redo();
            Check(append, "- 첫\n- 둘\n- 자식", 0, 0, 0);

            var replace = new Editor(Markdown.ReadFile("- 부모\n   - 자식"));
            replace.Select(0, 2);
            replace.Paste(indent + "- 새자식");
            Check(replace, "- 새자식\n   - 자식", 0, 1);
        }

        var branch = new Editor(Markdown.Read("- 첫\n- "));
        branch.Move(branch.Doc.Text.Length);
        branch.Paste("  - [x] __부모__\n    - 자식\n  - 이웃");
        Check(branch, "- 첫\n- [x] __부모__\n  - 자식\n- 이웃", 0, 0, 1, 0);

        var quote = new Editor(Markdown.Read("> 인용"));
        quote.Move(quote.Doc.Text.Length);
        quote.Paste("> - 자식");
        Check(quote, "> 인용\n>\n> > - 자식", 0, 0);
        Eq(quote.Doc.Blocks[1].Path.Count(s => s.Kind == ContainerKind.Quote), 2, "붙여넣은 인용의 중첩 유지");
    }
}
