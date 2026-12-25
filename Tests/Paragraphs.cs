using Mica;
using static Checks;

static class Paragraphs
{
    public static void Run()
    {
        static void RoundTrip(Editor e, string expected, string label)
        {
            var saved = Markdown.Write(e.Doc);
            Eq(saved, expected, label);
            var reopened = Markdown.Read(saved);
            Eq(reopened.Blocks.Count, e.Doc.Blocks.Count, label + " block count");
            Eq(reopened.Text, e.Doc.Text, label + " visible text");
            Eq(Markdown.Write(reopened), saved, label + " stable save");
        }

        var paragraph = Type("첫째");
        paragraph.Enter();
        Eq(Markdown.Write(paragraph.Doc), "첫째\n\n", "Enter creates a paragraph boundary");
        paragraph.Insert("둘째");
        RoundTrip(paragraph, "첫째\n\n둘째", "two paragraphs");
        paragraph.Move(2);
        paragraph.Enter();
        RoundTrip(paragraph, "첫째\n\n&nbsp;\n\n둘째", "one empty paragraph");
        paragraph.Enter();
        RoundTrip(paragraph, "첫째\n\n&nbsp;\n\n&nbsp;\n\n둘째", "two empty paragraphs");
        var reopened = new Editor(Markdown.Read(Markdown.Write(paragraph.Doc)));
        reopened.Move(reopened.Doc.Start(2));
        Eq(reopened.Current.Length, 0, "no placeholder in caret offsets");
        reopened.Insert("중간");
        RoundTrip(reopened, "첫째\n\n&nbsp;\n\n중간\n\n둘째", "type into an empty paragraph");
        reopened.Undo();
        reopened.Delete(true);
        RoundTrip(reopened, "첫째\n\n&nbsp;\n\n둘째", "backspace removes one empty paragraph");

        var hard = Type("첫째둘째");
        hard.Move(2);
        hard.Enter(lineBreak: true);
        Eq(hard.Doc.Blocks.Count, 1, "Shift+Enter stays in one paragraph");
        RoundTrip(hard, "첫째  \n둘째", "hard break with two spaces");
        hard.Enter(lineBreak: true);
        RoundTrip(hard, "첫째<br><br>둘째", "consecutive hard breaks");
        hard.Undo();
        RoundTrip(hard, "첫째  \n둘째", "undo second hard break");
        hard.Redo();
        hard.Delete(true);
        RoundTrip(hard, "첫째  \n둘째", "backspace one break");
        hard.Delete(true);
        RoundTrip(hard, "첫째둘째", "backspace joins text");
        hard.Select(1, 3);
        hard.Enter(lineBreak: true);
        RoundTrip(hard, "첫  \n째", "replace a selection");
        hard.Undo();
        Eq(hard.SelectedText, "째둘", "undo restores selection");
        var edge = Type("끝");
        edge.Enter(lineBreak: true);
        RoundTrip(edge, "끝<br>", "trailing hard break");
        edge.Move(0);
        edge.Enter(lineBreak: true);
        RoundTrip(edge, "<br>끝<br>", "leading hard break");

        foreach (string raw in new[] { "A  \nB", "A\\\nB", "A<br>B", "A<BR />B", "A<br/>\nB" })
        {
            var doc = Markdown.Read(raw);
            Eq(doc.Blocks.Count, 1, "one hard-broken paragraph");
            Eq(doc.Text, "A\nB", "read hard break");
            Eq(Markdown.Write(doc), raw, "preserve hard break spelling");
        }
        var soft = Markdown.Read("a\nb\n\n\n\n다음\n");
        Eq(soft.Text, "a b\n다음", "soft wrap and collapsed source gaps");
        Eq(soft.Blocks.Count, 2, "no phantom paragraphs");
        Eq(Markdown.Write(soft), "a\nb\n\n\n\n다음\n", "unchanged source gaps");
        var mixed = new Editor(Markdown.Read("\r\n__앞__\\\r\n중간\r\n__뒤__\n\n\n끝\r\n"));
        mixed.Select(2, 4);
        mixed.Insert("바뀐 줄");
        RoundTrip(mixed, "\r\n__앞__\\\r\n바뀐 줄\r\n__뒤__\n\n\n끝\r\n", "only the edited physical line changes");
        var adjacent = new Editor(Markdown.Read("A  \nB"));
        adjacent.Move(1);
        adjacent.Enter(lineBreak: true);
        RoundTrip(adjacent, "A<br><br>B", "insert next to a source break");
        adjacent.Undo();
        adjacent.Delete(true);
        RoundTrip(adjacent, "<br>B", "remove the first line before an existing break");
        adjacent.Undo();
        adjacent.Move(3);
        adjacent.Delete(true);
        RoundTrip(adjacent, "A<br>", "remove the last line after an existing break");
        var title = new Editor(Markdown.Read("# 제목\n본문"));
        title.Move(2);
        title.Enter();
        title.Insert("추가");
        RoundTrip(title, "# 제목\n\n추가\n\n본문", "split after an imported heading");
        var formatted = Type("가나다라");
        formatted.Select(0, 4);
        formatted.Toggle(Mark.Bold);
        formatted.Move(2);
        formatted.Enter(lineBreak: true);
        RoundTrip(formatted, "**가나**  \n**다라**", "break inside bold text");
        var crlf = new Editor(Markdown.Read("A\r\n\r\nB"));
        crlf.Move(1);
        crlf.Enter(lineBreak: true);
        crlf.Insert("X");
        crlf.Enter();
        crlf.Insert("Y");
        RoundTrip(crlf, "A  \r\nX\r\n\r\nY\r\n\r\nB", "CRLF");
        var list = Type("- 하나");
        list.Enter(lineBreak: true);
        list.Insert("계속");
        list.Enter();
        list.Insert("둘");
        RoundTrip(list, "- 하나  \n  계속\n- 둘", "list continuation and next item");
        var quote = Type("> 인용");
        quote.Enter(lineBreak: true);
        quote.Insert("계속");
        RoundTrip(quote, "> 인용  \n> 계속", "quote continuation");
        var heading = Type("# 제목");
        heading.Enter(lineBreak: true);
        heading.Insert("계속");
        RoundTrip(heading, "# 제목<br>계속", "single-line heading");
        foreach (string prefix in new[]
            { "# ", "## ", "### ", "#### ", "##### ", "###### ", "- ", "5. ", "- [ ] ", "- [x] ", "> " })
        {
            var spaced = Type(prefix + "  **한글**");
            Eq(spaced.Doc.Text, "  한글", $"{prefix} 입력한 선두 공백");
            string expected = prefix + "&nbsp;&nbsp;**한글**";
            RoundTrip(spaced, expected, $"{prefix} 선두 두 칸과 굵은 글자");
            var edited = new Editor(Markdown.Read(expected));
            Eq(edited.Current.Kind, spaced.Current.Kind, $"{prefix} 블록 종류 유지");
            Eq(edited.Current.Content.Styles[2].Marks, Mark.Bold, $"{prefix} 공백 다음 서식 유지");
            edited.Delete(false);
            RoundTrip(edited, prefix + "&nbsp;**한글**", $"{prefix} 재열기 후 한 칸만 삭제");
        }
        RoundTrip(Type("#   "), "# &nbsp;&nbsp;", "공백만 있는 제목");
        RoundTrip(Type("-  &nbsp;"), "- &nbsp;\\&nbsp;", "공백 뒤에 직접 입력한 엔티티 문자열");
        RoundTrip(Type("  본문"), "  본문", "일반 문단의 선두 공백 유지");
        Eq(Markdown.Read("3) &nbsp;A&nbsp;B").Text, " A\u00a0B", "선두와 중간 공백 구별");
        Eq(Markdown.Read("> &nbsp;첫째  \n> &nbsp;둘째").Text, " 첫째\n\u00a0둘째", "인용의 첫머리만 변환");
        Eq(Markdown.Read("&nbsp;본문").Text, "\u00a0본문", "일반 문단의 줄 바꿈 방지 공백 유지");
        Eq(Markdown.Read("- `&nbsp;`").Text, "&nbsp;", "목록 안의 인라인 코드는 원문 유지");
        Eq(Markdown.Read("`a<br>b` and `&nbsp;`").Text, "a<br>b and &nbsp;", "literal code spans");
        Eq(Markdown.Read("A&nbsp;B").Text, "A\u00a0B", "nonbreaking space inside prose");
        var literal = Type("<br>");
        literal.Enter();
        literal.Insert("&nbsp;");
        RoundTrip(literal, "\\<br>\n\n\\&nbsp;", "literal text is escaped");
        var code = Type("```");
        code.Insert("<br>");
        code.Enter(lineBreak: true);
        code.Enter();
        code.Insert("&nbsp;");
        RoundTrip(code, "```\n<br>\n\n&nbsp;\n```", "code is opaque");
    }
}
