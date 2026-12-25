using Mica;

static class Checks
{
    public static int Count { get; private set; }
    public static void Eq<T>(T actual, T expected, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}: expected [{expected}], got [{actual}]");
        Count++;
    }
    public static Editor Type(string text)
    {
        var e = new Editor(Markdown.Read(""));
        foreach (char c in text) e.Insert(c.ToString());
        return e;
    }
    public static void Run()
    {
        foreach (string raw in new[] { "", "final", "final\n", "\r\n\n", "한글\r\nabc\r\ndef\r",
            "#   Hello  \r\n\n__기존 강조__\r\n*   first\n*  second", "~~~cs\r\n**no**\n~~~\r\n",
            "a\n```js\nsample\n```", "\\# Test\n***\n", "<!--x-->\n| col |\n|---|", "##\n- [x]  \n" })
        {
            var doc = Markdown.Read(raw);
            Eq(Markdown.Write(doc), raw, "source round trip");
            Eq(raw.EndsWith(doc.Blocks[^1].Eol, StringComparison.Ordinal), true, "original trailing separator");
        }
        var editor = new Editor(Markdown.Read("#   Hello\r\n\r\n__기존 강조__\n\n*   첫 번째\r\n*   두 번째"));
        Eq(editor.Doc.Text, "Hello\n기존 강조\n첫 번째\n두 번째", "visible text");
        editor.Select(6, 8);
        Eq(editor.SelectedText, "기존", "visible selection");
        editor.Insert("수정된");
        Eq(Markdown.Write(editor.Doc), "#   Hello\r\n\r\n**수정된 강조**\n\n*   첫 번째\r\n*   두 번째", "only changed line");
        editor.Undo();
        Eq(editor.Doc.Blocks[1].Source, "__기존 강조__", "undo source");
        editor.Redo();
        Eq(editor.Doc.Blocks[1].Source, null, "redo source");
        foreach (var (input, kind) in new[] { ("# ",Kind.H1), ("### ",Kind.H3), ("- ",Kind.Bullet),
            ("1. ",Kind.Number),("[] ",Kind.Task),("- [ ] ",Kind.Task),("> ",Kind.Quote),("```",Kind.Code) })
        {
            var e = Type(input);
            Eq(e.Current.Kind, kind, "block shortcut " + input);
            Eq(e.Doc.Text, "", "no prefix");
            e.Insert("제목");
            Eq(Markdown.Read(Markdown.Write(e.Doc)).Text, "제목", "reopen");
        }
        foreach (var (input, mark) in new[] { ("**강조**",Mark.Bold), ("__강조__",Mark.Bold),
            ("_강조_",Mark.Italic), ("*강조*",Mark.Italic),("~~강조~~",Mark.Strike),("`강조`",Mark.Code) })
        {
            var e = Type(input);
            Eq(e.Doc.Text, "강조", "inline " + input);
            Eq(e.Current.Content.Styles[0].Marks, mark, "style");
            e.Undo();
            Eq(e.Doc.Text, input, "undo conversion");
            e.Redo();
            e.Insert(" 끝");
            Eq(e.Current.Content.Styles[^1].Marks, Mark.Plain, "after shortcut");
            Eq(Markdown.Read(Markdown.Write(e.Doc)).Text, e.Doc.Text, "inline round trip");
        }
        var list = Type("1. 항목");
        list.Enter();
        Eq(list.Current.Number, 2, "next number");
        list.Enter();
        Eq(list.Current.Kind, Kind.Body, "empty list outdent");
        list.Delete(true);
        Eq(list.Doc.Text, "항목", "join");
        list.Move(0); list.Delete(true);
        Eq(list.Current.Kind, Kind.Body, "backspace unformat");
        var ime = Type("**");
        ime.Compose("ㅎ", 1, 1);
        ime.Compose("한", 1, 1);
        Eq(ime.Doc.Text, "**한", "composition");
        ime.CancelComposition();
        Eq(ime.Doc.Text, "**", "cancel");
        ime.Compose("하", 1, 1); ime.Insert("한");
        ime.Insert("**");
        Eq(ime.Doc.Text, "한", "commit");
        ime.Insert("👨‍👨‍👧‍👧");
        ime.Delete(true);
        Eq(ime.Doc.Text, "한", "grapheme");
        var block = Type("```");
        block.Insert("**literal**");
        block.Enter(); block.Insert("# abc");
        Eq(Markdown.Read(Markdown.Write(block.Doc)).Text, "**literal**\n# abc", "code opaque");
        block.Enter(true);
        Eq(block.Current.Kind, Kind.Body, "leave code");
        var sample = Markdown.Read("**굵은 _글씨_** [링크](https://example.org) `a*b`");
        Eq(sample.Text, "굵은 글씨 링크 a*b", "nested marks");
        Eq(sample.Blocks[0].Content.Styles[3].Marks, Mark.Bold | Mark.Italic, "nested marks");
        var whitespace = new Editor(Markdown.Read("__단어__"));
        whitespace.Move(2);
        whitespace.Insert(" ");
        Eq(Markdown.Write(whitespace.Doc), "**단어** ", "trailing whitespace");
        whitespace.Insert("강조");
        Eq(Markdown.Write(whitespace.Doc), "**단어 강조**", "internal whitespace");
        whitespace.Select(0, 5);
        whitespace.Toggle(Mark.Italic);
        Eq(Markdown.Read(Markdown.Write(whitespace.Doc)).Text, "단어 강조", "multiple marks");
        var literal = Type("# ");
        literal.Undo();
        Eq(Markdown.Read(Markdown.Write(literal.Doc)).Text, "# ", "literal prefix");
        var paste = Type("");
        paste.Paste("# 제목\n\n- [x] **끝**");
        Eq(paste.Doc.Text, "제목\n끝", "paste Markdown");
        Eq(paste.Current.Done, true, "paste checked task");
        Eq(paste.Current.Content.Styles[0].Marks, Mark.Bold, "paste format");
        paste.Undo();
        Eq(paste.Doc.Text, "", "paste single undo");
        paste.Insert("앞뒤");
        paste.Move(1);
        paste.Paste("**중간**");
        Eq(Markdown.Write(paste.Doc), "앞**중간**뒤", "paste in context");
        var partial = new Editor(Markdown.Read("# 앞**가운데**뒤"));
        partial.Select(1, 4);
        var destination = Type("본문");
        destination.Move(0);
        destination.Paste(partial.CopySelection());
        Eq(Markdown.Write(destination.Doc), "**가운데**본문", "a partial heading carries inline styles only");
        var blank = new Editor(Markdown.Read("&nbsp;\n\n#   Head"));
        blank.Delete(false);
        Eq(Markdown.Write(blank.Doc), "#   Head", "delete blank line");
        var multiple = Type("하나");
        multiple.Enter(); multiple.Insert("둘");
        multiple.Select(1, 4); multiple.Insert("abc\ndef", false);
        Eq(multiple.Doc.Text, "하abc\ndef", "multi-line replace");
        multiple.Select(0, 8);
        multiple.Toggle(Mark.Bold);
        Eq(Markdown.Write(multiple.Doc), "**하abc**\n\n**def**", "multi-line format");
        multiple.Undo();
        Eq(Markdown.Write(multiple.Doc), "하abc\n\ndef", "undo multi-line format");
    }
}
