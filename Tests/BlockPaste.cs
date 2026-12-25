using Mica;
using static Checks;

static class BlockPaste
{
    private static void Check(Editor editor, string expected)
    {
        var saved = Markdown.Write(editor.Doc);
        Eq(saved, expected, "붙여넣은 블록과 주변 문단 저장");
        var reopened = Markdown.Read(saved);
        Eq(reopened.Text, editor.Doc.Text, "재열기 후 본문");
        Eq(reopened.Blocks.Select(b => (b.Kind, b.Language, b.Done)).SequenceEqual(
            editor.Doc.Blocks.Select(b => (b.Kind, b.Language, b.Done))), true, "재열기 후 블록 종류와 속성");
    }

    public static void Run()
    {
        foreach (var (source, kind) in new[]
        {
            ("```cs\nvar x = 1;\n```", Kind.Code), ("## 제목", Kind.H2),
            ("> 인용", Kind.Quote), ("- [x] **완료**", Kind.Task), ("---", Kind.Rule)
        })
        {
            var editor = Type("abcd");
            editor.Move(2);
            var before = editor.Doc;
            int changes = 0;
            editor.Changed += () => changes++;
            editor.Paste(source);
            Eq(changes, 1, "블록 삽입과 문단 분리를 한 번만 알림");
            Eq(editor.Doc.Blocks[1].Kind, kind, "붙여넣은 블록 종류");
            Eq(editor.Caret, editor.Doc.Start(2), "기존 뒷문단 첫 글자 앞에 캐럿 유지");
            Check(editor, $"ab\n\n{source}\n\ncd");
            editor.Undo();
            Eq(editor.Doc, before, "한 번에 붙여넣기 취소");
            Eq(editor.Caret, 2, "취소 후 캐럿 복원");
            editor.Redo();
            editor.Insert("X");
            Check(editor, $"ab\n\n{source}\n\nXcd");
        }

        var selection = new Editor(Markdown.Read("**ab**12\r\n\r\n34[cd](https://example.com)\r\n"));
        selection.Select(selection.Doc.Start(1) + 2, 2);
        selection.Paste("# 제목");
        Check(selection, "**ab**\r\n\r\n# 제목\r\n\r\n[cd](https://example.com)\r\n");
        selection.Undo();
        Eq(selection.SelectedText, "12\n34", "취소 후 여러 문단에 걸친 선택 복원");

        var edge = new Editor(Markdown.Read("__원문__"));
        edge.Paste("# 앞");
        Check(edge, "# 앞\n\n__원문__");
        edge.Move(edge.Doc.Text.Length);
        edge.Paste("# 뒤");
        Check(edge, "# 앞\n\n__원문__\n\n# 뒤");

        var mixed = Type("abcd");
        mixed.Move(2);
        mixed.Paste("**앞**\n\n- 항목");
        Check(mixed, "ab**앞**\n\n- 항목\n\ncd");
        mixed.Undo();
        mixed.Paste("# 제목\n\n**뒤**");
        Check(mixed, "ab\n\n# 제목\n\n**뒤**cd");

        var inline = new Editor(Markdown.Read("# abcd"));
        inline.Move(2);
        inline.Paste("**강조**");
        Check(inline, "# ab**강조**cd");
        var code = new Editor(Markdown.Read("```cs\nabcd\n```"));
        code.Move(2);
        code.Paste("# 제목");
        Check(code, "```cs\nab# 제목cd\n```");
    }
}
