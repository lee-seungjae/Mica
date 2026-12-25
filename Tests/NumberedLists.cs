using Mica;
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

    public static void Run()
    {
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
        Check(mixed, "5)   one\r\n6) inserted\r\n7)  __two__\r\n8)    three" + other, 5, 6, 7, 8, 1, 2, 11);
        mixed.Move(mixed.Doc.Start(2));
        mixed.Enter();
        Check(mixed, "5)   one\r\n6) inserted\r\n7) \r\n8)  __two__\r\n9)    three" + other, 5, 6, 7, 8, 9, 1, 2, 11);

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
