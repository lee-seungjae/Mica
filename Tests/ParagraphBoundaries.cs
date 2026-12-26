using Oonmo;
using static Checks;
using static Oonmo.Kind;

internal static class ParagraphBoundaries
{
    // GFM 0.29-gfm §4.1–4.3, §4.8, §4.10, §5.1–5.3, §6.4, §6.12
    // https://github.github.com/gfm/ (CC BY-SA 4.0)
    public static void Run()
    {
        ParagraphWhitespace();
        Check(29, "Foo\n---\nbar", (H2, "Foo"), (Body, "bar"));
        Check(50, "Foo *bar*\n=========\n\nFoo *bar*\n---------", (H1, "Foo bar"), (H2, "Foo bar"));
        Check(51, "Foo *bar\nbaz*\n====", (H1, "Foo bar baz"));
        Check(52, "  Foo *bar\nbaz*\t\n====", (H1, "Foo bar baz"));
        Check(53, "Foo\n-------------------------\n\nFoo\n=", (H2, "Foo"), (H1, "Foo"));
        Check(54, "   Foo\n---\n\n  Foo\n-----\n\n  Foo\n  ===", (H2, "Foo"), (H2, "Foo"), (H1, "Foo"));
        Check(56, "Foo\n   ----  ", (H2, "Foo"));
        Check(59, "Foo  \n-----", (H2, "Foo"));
        Check(60, "Foo\\\n----", (H2, "Foo\\"));
        Check(61, "`Foo\n----\n`\n\n<a title=\"a lot\n---\nof dashes\"/>",
            (H2, "`Foo"), (Body, "`"), (H2, "<a title=\"a lot"), (Body, "of dashes\"/>"));
        Check(65, "Foo\nBar\n---", (H2, "Foo Bar"));
        Check(66, "---\nFoo\n---\nBar\n---\nBaz", (Rule, ""), (H2, "Foo"), (H2, "Bar"), (Body, "Baz"));
        Check(72, "\\> foo\n------", (H2, "> foo"));
        Check(73, "Foo\n\nbar\n---\nbaz", (Body, "Foo"), (H2, "bar"), (Body, "baz"));
        Check(85, "# Heading\n    foo\nHeading\n------\n    foo\n----",
            (H1, "Heading"), (Code, "foo"), (H2, "Heading"), (Code, "foo"), (Rule, ""));
        Check(111, "foo\n---\n~~~\nbar\n~~~\n# baz", (H2, "foo"), (Code, "bar"), (H1, "baz"));
        Check(203, "| abc | def |\n| --- |\n| bar |", (Body, "| abc | def | | --- | | bar |"));
        Check(263, "foo\n*\n\nfoo\n1.", (Body, "foo *"), (Body, "foo 1."));
        Check(278, "- # Foo\n- Bar\n  ---\n  baz", (H1, "Foo"), (H2, "Bar"), (Body, "baz"));
        Check(284, "The number of windows in my house is\n14.  The number of doors is 6.",
            (Body, "The number of windows in my house is 14.  The number of doors is 6."));
        Check(376, "*foo bar\n*", (Body, "*foo bar *"));

        Check(57, "Foo\n    ---", (Body, "Foo ---"));
        Check(58, "Foo\n= =\n\nFoo\n--- -", (Body, "Foo = ="), (Body, "Foo"), (Rule, ""));
        Check(62, "> Foo\n---", (Quote, "Foo"), (Rule, ""));
        Check(63, "> foo\nbar\n===", (Quote, "foo bar ==="));
        Check(64, "- Foo\n---", (Bullet, "Foo"), (Rule, ""));
        Check(48, "안내\n-", (H2, "안내"));
        Check(48, "- 부모\n  - ", (H2, "부모"));
        Check(48, "- [x] 안내\n  ---\n- [ ] 끝", (H2, "[x] 안내"), (Kind.Task, "끝"));
        Check(48, "- [ ]\n  ===", (H1, "[ ]"));
        Check(48, "> - 부모\n>   5. 자식\n>   6. 둘째\n> - 형제", (Bullet, "부모 5. 자식 6. 둘째"), (Bullet, "형제"));
        Check(48, "> 문장\n> 2. 항목\n계속", (Quote, "문장 2. 항목 계속"));
        Check(48, "안내\n\n---", (Body, "안내"), (Rule, ""));
        Check(48, "제목 #\n===\t", (H1, "제목 #"));
        Check(48, "문장\n2. 항목\n\n문장\n*", (Body, "문장 2. 항목"), (Body, "문장 *"));
        Check(48, "문장\n1) 시작\n2) 다음", (Body, "문장"), (Number, "시작"), (Number, "다음"));
        Check(48, "문장\n01. 시작\n2.", (Body, "문장"), (Number, "시작"), (Number, ""));
        Check(48, "문장\n\n2. 항목", (Body, "문장"), (Number, "항목"));
        Check(48, "문장\n*\n+\n1.  \n1)\n0. 항목", (Body, "문장 * + 1.\n1) 0. 항목"));
        Check(48, "- 항목\n  2. 이어짐\n- 다음", (Bullet, "항목 2. 이어짐"), (Bullet, "다음"));
        Check(48, "- 항목\n2. 별개 목록", (Bullet, "항목"), (Number, "별개 목록"));
        Check(48, "> 문장\n> 2. 이어짐", (Quote, "문장 2. 이어짐"));
        Check(48, "> 문장\n2. 목록", (Quote, "문장"), (Number, "목록"));
        Check(48, "| 가 | 나 |\n| --- |\n| 다 |", (Body, "| 가 | 나 | | --- | | 다 |"));
        Check(48, "앞\n| 가 | 나 |\n| --- | --- |\n| 다 |", (Body, "앞"), (Cell, "가"), (Cell, "나"), (Cell, "다"), (Cell, ""));
        Check(48, "앞  \n| 가 |\n| 틀림 |\n끝", (Body, "앞\n| 가 | | 틀림 | 끝"));

        EditHeadings();
        EditParagraphs();
    }

    private static void ParagraphWhitespace()
    {
        Check(26, " *-*", (Body, "-"));
        Check(37, "#                  foo                     ", (H1, "foo"));
        Check(192, "  aaa\n bbb", (Body, "aaa bbb"));
        Check(194, "   aaa\nbbb", (Body, "aaa bbb"));
        Check(196, "aaa     \nbbb     ", (Body, "aaa\nbbb"));
        Check(230, ">     code\n\n>    not code", (Code, "code"), (Quote, "not code"));
        Check(233, "- one\n\n two", (Bullet, "one"), (Body, "two"));
        Check(253, "   foo\n\nbar", (Body, "foo"), (Body, "bar"));
        Check(254, "-    foo\n\n  bar", (Bullet, "foo"), (Body, "bar"));
        Check(258, "-\n\n  foo", (Bullet, ""), (Body, "foo"));
        Check(670, "foo  ", (Body, "foo"));
        Check(672, "### foo  ", (H3, "foo"));

        Check(52, "  첫 줄\r\n\r\n# 제목  ", (Body, "첫 줄"), (H1, "제목"));
        Check(52, "> - 항목  \r\n>\r\n>     안쪽\t ", (Bullet, "항목"), (Body, "안쪽"));
        Check(52, "  &#32;가   나&nbsp;  ", (Body, " 가   나 "));
        Check(52, "  \u00a0본문\u3000 \t", (Body, "\u00a0본문\u3000"));
        Check(52, "    코드  ", (Code, "코드  "));

        var edit = new Editor(Markdown.ReadFile("  **첫째**  \r\n   둘째\n  셋째  "));
        Eq(edit.Doc.Text, "첫째\n둘째 셋째", "문단 중간의 강제 개행과 일반 줄바꿈");
        edit.Move(4);
        edit.Insert("!", false);
        Eq(Markdown.Write(edit.Doc), "  **첫째**  \r\n둘!째\r\n  셋째  ", "고치지 않은 줄의 앞뒤 여백과 개행 유지");
        Reopen(edit);

        foreach (var prefix in new[] { "", "# ", "> ", "- " })
        foreach (var width in new[] { 1, 2, 3, 4 })
        {
            var typed = Type(prefix);
            string spaces = new(' ', width);
            typed.Insert(spaces + "글" + spaces, false);
            Eq(typed.Current.Text, spaces + "글" + spaces, "직접 입력한 공백 유지");
            Reopen(typed);
        }

        foreach (string clip in new[] { " 단어 ", " + ", " - ", " > " })
        {
            var inline = Type("ab");
            inline.Move(1);
            inline.Paste(clip);
            Eq(inline.Doc.Text, "a" + clip + "b", "글자 사이에 붙여넣은 양쪽 공백 유지");
            Reopen(inline);
        }
        var pasted = Type("");
        pasted.Paste("  **앞**  \n\n 뒤 ");
        Eq(pasted.Doc.Text, "  앞  \n 뒤 ", "서식과 여러 문단을 붙여넣을 때도 공백 유지");
        Reopen(pasted);
    }

    private static void EditHeadings()
    {
        foreach (var (raw, saved) in new[]
        {
            ("안내\n===", "# 안내끝"),
            ("첫째\r\n둘째\r\n---", "## 첫째 둘째끝"),
            ("첫째  \n둘째\n---", "## 첫째<br>둘째끝"),
            ("- 첫째\n  둘째\n  ---", "- ## 첫째 둘째끝"),
            ("> 1.  안내\r\n>     설명\r\n>     ===", "> 1.  # 안내 설명끝")
        })
        {
            var editor = new Editor(Markdown.ReadFile(raw));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("끝", false);
            Eq(Markdown.Write(editor.Doc), saved, "편집한 밑줄 제목은 한 줄로 저장");
            Reopen(editor);
            editor.Undo();
            Eq(Markdown.Write(editor.Doc), raw, "실행 취소로 제목 원문 복원");
        }
        var styled = new Editor(Markdown.ReadFile("  Foo *bar\nbaz*\t\n===="));
        Eq(styled.Current.Content.Styles.Skip(4).All(s => s.Has(Mark.Italic)), true, "제목의 줄을 넘는 강조");
        styled.Move(6);
        styled.Insert("글", false);
        Reopen(styled);
        var pasted = Type("");
        pasted.Paste("안내\n---\n설명");
        Eq(pasted.Doc.Blocks.Select(b => b.Kind).SequenceEqual([H2, Body]), true, "붙여넣은 제목과 본문 분리");
        Reopen(pasted);
    }

    private static void EditParagraphs()
    {
        foreach (string source in new[] { "문장\n2. 항목", "문장\n*", "| 가 | 나 |\n| --- |\n| 다 |" })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("끝", false);
            Reopen(editor);
        }
        foreach (string source in new[] { "- 앞\n\n  제목\n  ---", "- 앞\n\n  ---", "- 앞\n\n  5. 항목" })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            Eq(editor.CanToggleListSpacing, false, "목록 간격을 좁히면 문단이 합쳐지는 경우 빈 줄 유지");
            editor.ToggleListSpacing();
            Eq(Markdown.Write(editor.Doc), source, "하위 블록 앞의 빈 줄 보존");
            Reopen(editor);
        }
        foreach (string divider in new[] { "| --- |", "  | :--: |", "---:" })
        {
            var editor = new Editor(Markdown.ReadFile($"가 | 나\n{divider}\n다"));
            editor.Select(1, 5);
            editor.Insert("글", false);
            Eq(editor.Doc.Text, $"가글 {divider.TrimStart()} 다", "열 수가 바뀌어도 본문 유지");
            Reopen(editor);
        }
        var ordered = Markdown.Read("문장\n\n5) 시작\n6) 다음");
        Eq(ordered.Blocks[1].Number, 5, "빈 줄 뒤의 시작 번호 유지");
        Eq(ordered.Blocks[2].Number, 6, "같은 목록의 번호 이어짐");
    }

    private static void Reopen(Editor editor)
    {
        string saved = Markdown.Write(editor.Doc);
        var read = Markdown.ReadFile(saved);
        Eq(read.Text, editor.Doc.Text, "편집 후 표시 글자 " + saved);
        Eq(read.Blocks.Select(b => (b.Kind, Containers.Shape(b))).SequenceEqual(
            editor.Doc.Blocks.Select(b => (b.Kind, Containers.Shape(b)))), true, "편집 후 블록과 경로 " + saved);
        Eq(read.Blocks.SelectMany(b => b.Content.Styles).SequenceEqual(
            editor.Doc.Blocks.SelectMany(b => b.Content.Styles)), true, "편집 후 서식 " + saved);
    }

    private static void Check(int example, string source, params (Kind Kind, string Text)[] expected)
    {
        var editor = new Editor(Markdown.ReadFile(source + "\n\n별도 문단"));
        string label = $"예제 {example} {source}";
        for (int i = 0; i <= 2; i++)
        {
            var blocks = editor.Doc.Blocks;
            Eq(blocks.Count, expected.Length + 1, label + " 블록 수");
            for (int j = 0; j < expected.Length; j++)
                Eq((blocks[j].Kind, blocks[j].Text), expected[j], label + $" 블록 {j}");
            if (i == 2) break;
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("끝", false);
            string saved = Markdown.Write(editor.Doc);
            Eq(saved, source + "\n\n별도 문단" + new string('끝', i + 1), label + " 다른 문단 편집 후 원문");
            editor = new Editor(Markdown.ReadFile(saved));
        }
    }
}
