using Oonmo;
using static Checks;

static class NumberedLists
{
    private static void Check(Editor editor, string expected, params int[] numbers)
    {
        static IEnumerable<int> Numbers(Document doc) =>
            doc.Blocks.Where(b => b.Kind == Kind.Number).Select(b => b.Number);
        Eq(Numbers(editor.Doc).SequenceEqual(numbers), true, $"화면에 표시할 번호 {expected}");
        string saved = Markdown.Write(editor.Doc);
        Eq(saved, expected, "저장한 목록의 번호와 원문");
        var reopened = Markdown.Read(saved);
        Eq(reopened.Text, editor.Doc.Text, "재열기 후 목록 본문");
        Eq(Numbers(reopened).SequenceEqual(numbers), true, "재열기 후 목록 번호");
    }

    private static void OrderedTasks()
    {
        foreach (char symbol in ".)")
        {
            var typed = Type($"8{symbol} [x] 완료");
            Eq((typed.Current.Kind, typed.Current.Done, Markdown.Write(typed.Doc)), (Kind.Task, true, $"8{symbol} [x] 완료"),
                "직접 입력한 번호 작업 항목의 시작 번호와 구분자 유지");
            string raw = $"8{symbol} [ ] 일\n9{symbol} [X] 이\n10{symbol} 삼";
            var editor = new Editor(Markdown.ReadFile(raw));
            var doc = editor.Doc;
            Eq(doc.Text, "일\n이\n삼", "번호 작업 항목에서 체크 기호를 본문과 분리");
            Eq(doc.Blocks.Select(b => (b.Kind, b.Number, b.Done)).SequenceEqual(
                [(Kind.Task, 8, false), (Kind.Task, 9, true), (Kind.Number, 10, false)]), true, "작업 항목과 일반 항목의 연속 번호");
            editor.Move(1);
            editor.Insert("정");
            Eq(Markdown.Write(editor.Doc), raw.Replace("일", "일정"), "번호 작업 항목 편집 시 체크 기호와 번호 유지");
            editor.Check(0);
            string saved = Markdown.Write(editor.Doc);
            Eq(saved, raw.Replace("[ ] 일", "[x] 일정"), "체크 상태만 변경");
            var reopened = Markdown.Read(saved);
            Eq(reopened.Blocks.Select(b => b.Marker).SequenceEqual(editor.Doc.Blocks.Select(b => b.Marker)), true,
                "번호와 체크 상태를 저장 후 복원");
            editor.Undo();
            editor.Undo();
            Eq(editor.Doc, doc, "번호 작업 항목 변경 취소");
            editor.Enter();
            editor.Insert("추가");
            Eq(Markdown.Write(editor.Doc), $"8{symbol} [ ] 일\n9{symbol} [ ] 추가\n10{symbol} [x] 이\n11{symbol} 삼",
                "번호 작업 항목 다음에 빈 체크박스를 추가하고 뒤 번호 갱신");
        }
        var nested = new Editor(Markdown.Read("8. 부모\n   1) [ ] 자식\n9.   [x] 다음"));
        nested.Move(2);
        nested.Enter();
        nested.Insert("추가");
        Eq(Markdown.Write(nested.Doc), "8. 부모\n   1) [ ] 자식\n9. 추가\n10.   [x] 다음", "번호 변경 후 체크박스 앞 간격과 자식 항목 유지");
        var plain = Markdown.Read("1. [x](https://example.org)\n2. [ ]본문\n3. \\[x\\] 문자");
        Eq(plain.Blocks.All(b => b.Kind == Kind.Number), true, "링크와 일반 대괄호는 체크박스에서 제외");
    }

    private static void PasteAfterFirstItem()
    {
        const string source = "5. 다섯\n6. 여섯\n7. 일곱";
        var copy = new Editor(Markdown.Read("- 항목"));
        copy.Select(0, copy.Doc.Text.Length);
        var editor = new Editor(Markdown.ReadFile(source));
        var first = editor.Doc.Blocks[0];
        editor.Move(2);
        int changes = 0;
        editor.Changed += () => changes++;
        editor.Paste(copy.CopySelection());
        Eq(ReferenceEquals(first, editor.Doc.Blocks[0]), true, "줄 끝이 같은 기존 항목은 교체하지 않음");
        Eq(changes, 1, "목록 삽입과 번호 갱신을 한 번만 알림");
        Eq(editor.Caret, editor.Doc.Start(1) + 2, "복사한 항목 끝에 캐럿 유지");
        Check(editor, "5. 다섯\n- 항목\n6. 여섯\n7. 일곱", 5, 6, 7);
        editor.Move(0);
        editor.Enter();
        editor.Move(0);
        editor.Insert("추가");
        Check(editor, "5. 추가\n6. 다섯\n- 항목\n6. 여섯\n7. 일곱", 5, 6, 6, 7);

        var image = new Editor(Markdown.ReadFile(source));
        image.Move(2);
        image.InsertImages([new("그림", "img.png")]);
        Check(image, "5. 다섯\n\n   ![그림](img.png)\n\n   &nbsp;\n\n6. 여섯\n7. 일곱", 5, 6, 7);
    }

    private static void LongNumbers()
    {
        foreach (char symbol in ".)")
        {
            string first = $"999999999{symbol} 가";
            var editor = new Editor(Markdown.ReadFile(first));
            editor.Move(1);
            editor.Enter();
            editor.Insert("나");
            Check(editor, $"{first}\n1{symbol} 나", 999999999, 1000000000);

            var paste = new Editor(Markdown.ReadFile(first));
            paste.Move(1);
            paste.Paste($"1{symbol} 나\n2{symbol} 다");
            Check(paste, $"{first}\n1{symbol} 나\n1{symbol} 다", 999999999, 1000000000, 1000000001);

            var nested = new Editor(Markdown.ReadFile($"{first}\n1{symbol} 나\n   - 자식"));
            nested.Move(1);
            nested.Enter();
            nested.Insert("추가");
            string saved = $"{first}\n1{symbol} 추가\n1{symbol} 나\n   - 자식";
            Check(nested, saved, 999999999, 1000000000, 1000000001);
            Eq(Markdown.Read(saved).Blocks[^1].Depth, 1, "저장한 번호 폭으로 하위 목록 들여쓰기 유지");
            var task = new Editor(Markdown.ReadFile($"999999999{symbol} [x] 앞"));
            task.Move(1);
            task.Enter();
            task.Insert("뒤");
            string taskSource = Markdown.Write(task.Doc);
            Eq(taskSource, $"999999999{symbol} [x] 앞\n1{symbol} [ ] 뒤", "10자리 번호의 체크박스 저장");
            Eq(Markdown.Read(taskSource).Blocks[^1].Number, 1000000000, "체크박스 표시 번호 유지");
        }
        var split = new Editor(Markdown.ReadFile("999999998. 가\n999999999. 나다"));
        split.Move(3);
        split.Enter();
        Check(split, "999999998. 가\n999999999. 나\n1. 다", 999999998, 999999999, 1000000000);
        var filled = new Editor(Markdown.ReadFile("999999998. 가\n1. \n\n   본문"));
        filled.Move(1);
        filled.Enter();
        filled.Insert("추가");
        filled.Move(filled.Doc.Start(2));
        filled.Insert("끝");
        Check(filled, "999999998. 가\n999999999. 추가\n1.  끝\n\n   본문", 999999998, 999999999, 1000000000);
        Eq(Markdown.Read(Markdown.Write(filled.Doc)).Blocks[^1].InList, false, "10자리 빈 항목을 채워도 뒤 문단은 목록 밖에 유지");
        Eq(Markdown.Read("1000000000. 가").Blocks.Single().Kind, Kind.Body, "10자리 시작 번호는 본문 유지");
    }

    public static void Run()
    {
        LongNumbers();
        OrderedTasks();
        PasteAfterFirstItem();
        foreach (int start in new[] { 1, 5, 8 })
        {
            var editor = Type($"{start}. one");
            editor.Enter();
            editor.Insert("two");
            editor.Enter();
            editor.Insert("three");
            var original = editor.Doc;
            editor.Move(3);
            int changes = 0;
            editor.Changed += () => changes++;
            editor.Enter();
            Eq(changes, 1, "항목 추가와 뒤 번호 변경은 한 번만 알림");
            Eq(editor.Caret, editor.Doc.Start(1), "새 항목에 캐럿 유지");
            Check(editor, $"{start}. one\n{start + 1}. \n{start + 2}. two\n{start + 3}. three",
                start, start + 1, start + 2, start + 3);
            editor.Undo();
            Eq(editor.Doc, original, "한 번의 실행 취소로 뒤 번호까지 복원");
            editor.Redo();
            editor.Insert("inserted");
            var inserted = editor.Doc;
            Check(editor, $"{start}. one\n{start + 1}. inserted\n{start + 2}. two\n{start + 3}. three",
                start, start + 1, start + 2, start + 3);
            editor.Select(editor.Doc.Start(2), editor.Doc.Start(1));
            editor.Delete(true);
            Check(editor, $"{start}. one\n{start + 1}. two\n{start + 2}. three", start, start + 1, start + 2);
            editor.Undo();
            Eq(editor.Doc, inserted, "중간 항목 삭제 취소");
            editor.Redo();
            editor.Select(0, editor.Doc.Start(1));
            editor.Delete(false);
            Check(editor, $"{start}. two\n{start + 1}. three", start, start + 1);
        }

        var merge = new Editor(Markdown.Read("5. one\n6. two\n7. three"));
        merge.Move(3);
        merge.Delete(false);
        Check(merge, "5. onetwo\n6. three", 5, 6);
        merge.Undo();
        merge.Enter();
        merge.Paste("1. A\n2. B");
        Check(merge, "5. one\n6. A\n7. B\n8. two\n9. three", 5, 6, 7, 8, 9);

        const string other = "\r\n1. other\r\n2. list\r\n\r\n#   제목\r\n\r\n11) tail\r\n";
        var mixed = new Editor(Markdown.Read("5)   one\r\n6)  __two__\r\n7)    three" + other));
        mixed.Move(3);
        mixed.Enter();
        mixed.Insert("inserted");
        // 새 형제는 나눈 항목의 글머리 간격을 이어받고, 뒤쪽 항목은 번호만 바뀐다.
        Check(mixed, "5)   one\r\n6)   inserted\r\n7)  __two__\r\n8)    three" + other, 5, 6, 7, 8, 1, 2, 11);
        mixed.Move(mixed.Doc.Start(2));
        mixed.Enter();
        Check(mixed, "5)   one\r\n6)   inserted\r\n7)  \r\n8)  __two__\r\n9)    three" + other, 5, 6, 7, 8, 9, 1, 2, 11);

        const string repeated = "5. one\n\n1. two\n\n1. three";
        var loose = new Editor(Markdown.Read(repeated));
        Check(loose, repeated, 5, 6, 7);
        loose.Move(3);
        loose.Enter();
        loose.Insert("new");
        Check(loose, "5. one\n\n6. new\n\n7. two\n\n8. three", 5, 6, 7, 8);
        loose.Undo();
        loose.Undo();
        Check(loose, repeated, 5, 6, 7);

        var joined = new Editor(Markdown.Read("5. one\n\ntwo\n\n9. three"));
        joined.Move(joined.Doc.Start(1));
        joined.SetKind(Kind.Number);
        Check(joined, "5. one\n\n6. two\n\n7. three", 5, 6, 7);
        joined.Undo();
        Check(joined, "5. one\n\ntwo\n\n9. three", 5, 9);
    }
}
