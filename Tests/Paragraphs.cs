using Oonmo;
using static Checks;

static class Paragraphs
{
    public static void Run()
    {
        IndentedCode();
        FencedCode();

        static void RoundTrip(Editor e, string expected, string label)
        {
            var saved = Markdown.Write(e.Doc);
            Eq(saved, expected, label);
            var reopened = Markdown.Read(saved);
            Eq(reopened.Blocks.Count, e.Doc.Blocks.Count, label + " block count");
            Eq(reopened.Text, e.Doc.Text, label + " visible text");
            Eq(Markdown.Write(reopened), saved, label + " stable save");
        }

        foreach (string raw in new[] { "- --", "- - -", "* * *", "_\t_ _", "  ---  " })
        {
            var rule = Markdown.Read(raw);
            Eq(rule.Blocks.Single().Kind, Kind.Rule, "띄어 쓴 구분선은 목록보다 우선");
            Eq(Markdown.Write(rule), raw, "구분선 원문 보존");
        }
        foreach (var (keys, expected) in new[]
        {
            ("- - - ", "- - + "), ("* * * ", "- - + "), ("+ + + ", "- - + "),
            ("- - - - ", "- - - + "), ("> - - - ", "> - - + "), ("- - ", "- - "), ("- - - 가", "- - - 가")
        })
        {
            var nested = Type(keys);
            RoundTrip(nested, expected, "중첩한 빈 목록을 구분선과 구별");
            var item = Markdown.ReadFile(expected).Blocks.Single();
            Eq((item.Kind, item.Depth), (Kind.Bullet, nested.Current.Depth), "중첩 글머리 깊이 유지");
        }
        var emptied = new Editor(Markdown.ReadFile("- - - 가\n    - 나"));
        emptied.Move(1);
        emptied.Delete(true);
        RoundTrip(emptied, "- - + \n    + 나", "빈 항목과 같은 목록의 형제도 같은 기호 사용");
        Eq(Markdown.Read(Markdown.Write(emptied.Doc)).Blocks[1].Path[^2].IsStart, false, "목록 경계 유지");
        var separate = new Editor(Markdown.ReadFile("- - - 가\n    + 나"));
        separate.Move(1);
        separate.Delete(true);
        RoundTrip(separate, "- - * \n    + 나", "다음 목록과 기호가 겹치면 다른 글머리 사용");
        Eq(Markdown.Read(Markdown.Write(separate.Doc)).Blocks[1].Path[^2].IsStart, true, "별도 목록의 시작 유지");
        foreach (var (source, expected) in new[]
        {
            ("부제\n\n---", "부제\n\n---\n\n한"),
            ("- - -\r\n", "- - -\r\n\r\n한\r\n"),
            ("앞\n\n***\n\n뒤", "앞\n\n***\n\n한\n\n뒤")
        })
        foreach (string action in new[] { "입력", "한글 조합", "붙여넣기" })
        {
            var doc = Markdown.ReadFile(source);
            var edit = new Editor(doc);
            int rule = doc.Blocks.FindIndex(b => b.Kind == Kind.Rule);
            int at = doc.Start(rule);
            edit.Move(at);
            switch (action)
            {
                case "입력": edit.Insert("한"); break;
                case "한글 조합":
                    edit.Compose("ㅎ", 1, 1);
                    Eq((edit.Composition, edit.Current.Text), ((at + 1, at + 2), "ㅎ"), "구분선 아래에서 조합 시작");
                    edit.CancelComposition();
                    Eq((edit.Doc, edit.Caret, edit.CanUndo), (doc, at, false), "조합 취소로 새 문단 제거");
                    edit.Compose("ㅎ", 1, 1);
                    edit.Compose("한", 1, 1);
                    edit.FinishComposition();
                    break;
                case "붙여넣기": edit.Paste("한"); break;
            }
            Eq((edit.Row, edit.Current.Kind, edit.Caret), (rule + 1, Kind.Body, at + 2), "구분선 아래 입력 끝에 캐럿");
            RoundTrip(edit, expected, $"구분선에서 {action}");
            edit.Undo();
            Eq((edit.Doc, edit.Caret, edit.CanUndo), (doc, at, false), "구분선 아래 입력 한 번에 취소");
            edit.Redo();
            Eq(Markdown.Write(edit.Doc), expected, "다시 실행해도 구분선 유지");
        }

        var selected = new Editor(Markdown.Read("---\n\n뒤"));
        selected.Select(0, selected.Doc.Text.Length);
        selected.Insert("교체");
        RoundTrip(selected, "교체", "선택에 포함한 구분선은 교체");

        var hyphens = Type("- --");
        RoundTrip(hyphens, @"- \--", "글머리 뒤 하이픈 두 개를 구분선과 구별");
        hyphens.Enter(lineBreak: true);
        hyphens.Insert("한글");
        RoundTrip(hyphens, "- \\--  \n  한글", "첫 줄 하이픈 뒤의 강제 개행 유지");
        RoundTrip(Type("1. --"), "1. --", "번호 뒤 하이픈은 그대로 유지");
        RoundTrip(Type("--"), "--", "본문 하이픈 두 개는 그대로 유지");
        Eq(Markdown.Read("- - 항목").Blocks.Single().Depth, 1, "중첩 목록은 구분선이 아님");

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

        var slash = Type(@"가\");
        slash.Enter(lineBreak: true);
        RoundTrip(slash, @"가\\<br>", "일반 문장의 역슬래시 뒤 줄바꿈");
        foreach (string url in new[] { @"https://example.org/path\", @"www.example.org/a\\", @"https://example.org/a*b\" })
        {
            var br = Type(url);
            br.Enter(lineBreak: true);
            RoundTrip(br, url + "<br>", "주소 끝의 역슬래시와 줄바꿈 유지");
            br.Enter(lineBreak: true);
            br.Insert("뒤");
            RoundTrip(br, url + "<br><br>뒤", "주소 뒤 연속 줄바꿈 유지");
            var cell = new Editor(Markdown.ReadFile($"| 주소 |\n| --- |\n| {url} |"));
            cell.Move(cell.Doc.Text.Length);
            cell.Enter(lineBreak: true);
            cell.Insert("뒤");
            RoundTrip(cell, $"| 주소 |\n| --- |\n| {url}<br>뒤 |", "표 셀의 주소 뒤 줄바꿈 유지");
            foreach (string tag in new[] { "<br>", "<BR />", "<br/>" })
            {
                Eq(Markdown.Read(url + tag + "글").Text, url + "\n글", "주소 뒤의 줄바꿈 태그 인식");
                foreach (string prefix in new[] { url, url.TrimEnd('\\') })
                {
                    var literalTag = Type(prefix + tag);
                    Eq(Markdown.Write(literalTag.Doc), prefix + tag[..^1] + @"\>", "주소 뒤 글자 태그는 닫는 꺾쇠를 보호");
                    Eq(Markdown.Read(Markdown.Write(literalTag.Doc)).Text, prefix + tag, "주소 뒤에 글자로 쓴 태그 유지");
                    Eq(PlainUrl.Find(literalTag.Doc.Text, 0, literalTag.Doc.Text.Length).Single().TrailingEscape,
                        false, "글자로 쓴 줄바꿈 태그 앞의 주소에 역슬래시를 추가하지 않음");
                }
            }
        }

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
        foreach (string prefix in new[] { "> ", "- " })
        {
            var item = Type(prefix + "앞");
            item.Enter(lineBreak: true);
            item.Insert("|---|", false);
            string indent = prefix == "> " ? "> " : "  ";
            RoundTrip(item, prefix + "앞  \n" + indent + "\\|---|", "인용과 목록 안의 줄바꿈이 표로 바뀌지 않음");
        }
        var heading = Type("# 제목");
        heading.Enter(lineBreak: true);
        heading.Insert("계속");
        RoundTrip(heading, "# 제목<br>계속", "single-line heading");
        foreach (var (first, second, expected) in new[]
        {
            ("-", "다음", "\\-  \n다음"),
            ("|", "다음", "\\|  \n다음"),
            ("앞", "| 뒤", "앞  \n\\| 뒤"),
            ("앞", "-|", "앞  \n\\-|"),
            ("앞", ":---:", "앞  \n\\:---:"),
            ("앞", "--", "앞  \n\\--"),
            ("앞", "===", "앞  \n\\==="),
            ("    첫째", "다음", "&nbsp; &nbsp; 첫째  \n다음"),
            ("앞", "    다음", "앞<br>&nbsp; &nbsp; 다음"),
            ("앞  ", " 다음", "앞 &nbsp;<br>&nbsp;다음"),
            ("앞", "# 제목", "앞  \n\\# 제목")
        })
        {
            var line = Type(first);
            line.Enter(lineBreak: true);
            line.Insert(second, false);
            RoundTrip(line, expected, "강제 줄바꿈 앞뒤의 글자가 블록 기호로 바뀌지 않음");
            Eq(Markdown.Read(expected).Blocks.Single().Kind, Kind.Body, "강제 줄바꿈 뒤에도 본문 유지");
        }
        RoundTrip(Type("# 제목 #"), @"# 제목 \#", "제목 끝에 직접 입력한 번호 기호");
        RoundTrip(Type("###### #"), @"###### \#", "번호 기호 하나뿐인 제목");
        RoundTrip(Type("## 글 ###"), @"## 글 \###", "여러 번호 기호로 끝나는 제목");
        RoundTrip(Type("### C#"), "### C#", "단어 끝의 번호 기호에는 이스케이프 불필요");
        Eq(Markdown.Read("# 제목 ##  ").Text, "제목", "기존 제목의 닫는 기호 해석");
        Eq(Markdown.Read("# ###").Text, "", "닫는 기호만 있는 기존 제목");

        var replacedCode = new Editor(Markdown.Read("`원문`\n\n다음"));
        replacedCode.Select(0, 2);
        replacedCode.Insert("``");
        RoundTrip(replacedCode, "``` `` ```\n\n다음", "인라인 코드를 연속 백틱으로 교체");
        replacedCode.Select(0, 2);
        replacedCode.Insert("```");
        Eq(replacedCode.Current.Kind, Kind.Body, "인라인 코드 입력을 펜스 단축키로 해석하지 않음");
        RoundTrip(replacedCode, "```` ``` ````\n\n다음", "백틱 세 개를 입력해도 다음 문단 보존");

        var ticks = Type("``");
        ticks.Enter();
        ticks.Insert("다음 문단");
        ticks.Select(0, 2);
        ticks.Toggle(Mark.Code);
        RoundTrip(ticks, "``` `` ```\n\n다음 문단", "문단 첫머리의 긴 인라인 코드 구분자");
        var opened = Markdown.Read(Markdown.Write(ticks.Doc));
        Eq(opened.Blocks[0].Kind, Kind.Body, "한 줄 안에서 닫힌 백틱은 본문");
        Eq(opened.Blocks[0].Content.Styles.All(s => s.Has(Mark.Code)), true, "인라인 코드 서식 유지");
        Eq(Markdown.Read("~~~a`b\n예시\n~~~").Blocks[0].Language, "a`b", "물결표 펜스의 정보 문자열에는 백틱 허용");
        foreach (var (info, opening) in new[]
        {
            ("cs title=`한글`", "~~~~~cs title=`한글`"),
            ("`cs`", "~~~~~`cs`"),
            ("~a`b", "~~~~~ ~a`b")
        })
        {
            string original = $"~~~ {info}\r\n예시\r\n~~~\r\n\r\n## 다음";
            var fenced = new Editor(Markdown.Read(original));
            fenced.Move(2);
            fenced.Insert("\n~~~~\n```", false);
            string expected = $"{opening}\r\n예시\r\n~~~~\r\n```\r\n~~~~~\r\n\r\n## 다음";
            RoundTrip(fenced, expected, "정보 문자열과 본문의 기호에 맞춰 펜스 선택");
            var blocks = Markdown.Read(expected).Blocks;
            Eq(blocks[0].Leaf, Kind.Code, "편집한 물결표 펜스가 코드 블록으로 유지됨");
            Eq(blocks[0].Language, info, "정보 문자열의 백틱과 선두 물결표 보존");
            Eq(blocks[1].Kind, Kind.H2, "코드 블록 다음 제목 보존");
            fenced.Undo();
            Eq(Markdown.Write(fenced.Doc), original, "실행 취소 후 원래 펜스 복원");
        }
        foreach (string prefix in new[]
            { "# ", "## ", "### ", "#### ", "##### ", "###### ", "- ", "5. ", "- [ ] ", "- [x] ", "> " })
        {
            var spaced = Type(prefix + "  **한글**");
            Eq(spaced.Doc.Text, "  한글", $"{prefix} 입력한 선두 공백");
            string expected = prefix + "&nbsp; **한글**";
            RoundTrip(spaced, expected, $"{prefix} 선두 두 칸과 굵은 글자");
            var legacy = Markdown.Read(prefix + "&nbsp;&nbsp;**한글**");
            Eq(legacy.Text, spaced.Doc.Text, $"{prefix} 기존 선두 엔티티도 한 칸씩 복원");
            Eq(Markdown.Write(legacy), prefix + "&nbsp;&nbsp;**한글**", $"{prefix} 손대지 않은 기존 표기 보존");
            var edited = new Editor(Markdown.Read(expected));
            Eq(edited.Current.Kind, spaced.Current.Kind, $"{prefix} 블록 종류 유지");
            Eq(edited.Current.Content.Styles[2].Marks, Mark.Bold, $"{prefix} 공백 다음 서식 유지");
            edited.Delete(false);
            RoundTrip(edited, prefix + "&nbsp;**한글**", $"{prefix} 재열기 후 한 칸만 삭제");
        }
        RoundTrip(Type("#   "), "# &nbsp;&nbsp;", "공백만 있는 제목");
        RoundTrip(Type("-  &nbsp;"), "- &nbsp;\\&nbsp;", "공백 뒤에 직접 입력한 엔티티 문자열");
        RoundTrip(Type("  본문"), "&nbsp; 본문", "일반 문단의 선두 공백 유지");
        RoundTrip(Type("가 나  다   라    마"), "가 나 &nbsp;다 &nbsp; 라 &nbsp; &nbsp;마", "한 칸부터 네 칸까지 교차 저장");
        RoundTrip(Type("   글   "), "&nbsp; &nbsp;글&nbsp; &nbsp;", "줄 앞뒤 세 칸");
        RoundTrip(Type("가\\  나"), @"가\\ &nbsp;나", "역슬래시 뒤 연속 공백");
        RoundTrip(Type("가  &nbsp;  나"), @"가 &nbsp;\&nbsp; &nbsp;나", "연속 공백 사이에 문자 그대로 입력한 엔티티");
        RoundTrip(Type("10\u00a0kg  유지"), "10\u00a0kg &nbsp;유지", "실제 줄 바꿈 방지 공백과 연속 공백 구분");
        RoundTrip(Type("`가  나`"), "`가  나`", "인라인 코드 안의 공백은 변환하지 않음");
        foreach (string space in new[] { "\u00a0", "\u3000", "\t" })
        {
            Eq(Markdown.Read($"` {space} `").Text, space, "인라인 코드 양끝의 일반 공백만 제거");
            var inlineCode = new Editor(Markdown.Read("`내용`"));
            inlineCode.ReplaceMatches(new(inlineCode.Doc, "내용"), $" {space}  ");
            RoundTrip(inlineCode, $"`  {space}   `", "서로 다른 공백이 섞인 인라인 코드의 길이 유지");
        }
        Eq(Markdown.Read("`   `").Text, "   ", "일반 공백으로만 된 인라인 코드는 전부 유지");

        var blank = Type("앞");
        blank.Enter();
        blank.Insert("   ");
        Eq(Markdown.Write(blank.Doc), "앞\n\n", "마지막 공백 문단은 생략");
        blank.Enter();
        blank.Insert("뒤");
        string middle = Markdown.Write(blank.Doc);
        Eq(middle, "앞\n\n&nbsp;\n\n뒤", "스페이스만 입력한 중간 문단의 자리 유지");
        Eq(blank.Doc.Blocks[1].Text, "   ", "저장은 편집 중인 문서에 영향을 주지 않음");
        Eq(Markdown.Read(middle).Blocks[1].Length, 0, "다시 연 중간 문단은 빈 문단");
        Eq(Markdown.Write(Markdown.Read(middle)), middle, "빈 문단 재저장");
        var lines = new Editor(Markdown.Read("__앞__  \r\n가나\r\n_뒤_"));
        lines.Move(lines.Doc.Text.IndexOf('나'));
        lines.Insert("  ");
        RoundTrip(lines, "__앞__  \r\n가 &nbsp;나\r\n_뒤_", "다른 줄의 서식과 줄 끝 문자는 보존");
        Eq(Markdown.Read("3) &nbsp;A&nbsp;B").Text, " A\u00a0B", "선두와 중간 공백 구별");
        Eq(Markdown.Read("> &nbsp;첫째  \n> &nbsp;둘째").Text, " 첫째\n 둘째", "인용의 각 줄 첫머리 공백 복원");
        Eq(Markdown.Read("&nbsp;본문").Text, " 본문", "일반 문단의 첫 공백 복원");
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

    private static void FencedCode()
    {
        // GFM 0.29의 예제 번호 (https://github.github.com/gfm/).
        foreach (var (example, source, text, language) in new[]
        {
            (101, " ```\n aaa\naaa\n```", "aaa\naaa", ""),
            (102, "  ```\naaa\n  aaa\naaa\n  ```", "aaa\naaa\naaa", ""),
            (103, "   ```\n   aaa\n    aaa\n  aaa\n   ```", "aaa\n aaa\naaa", ""),
            (320, "``` foo\\+bar\nfoo\n```", "foo", "foo+bar"),
            (330, "``` f&ouml;&ouml;\nfoo\n```", "foo", "föö")
        })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            var block = editor.Doc.Blocks.Single();
            Eq((block.Kind, block.Text, block.Language), (Kind.Code, text, language), $"GFM {example} 펜스 읽기");
            editor.Move(block.Length);
            editor.Insert("!", false);
            var reopened = Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single();
            Eq((reopened.Text, reopened.Language), (text + "!", language), $"GFM {example} 코드 편집 후 재열기");
        }

        const string raw = "  ~~~~ a\\+b&#43;c\r\n  if ok:\r\n      print(1)\r\n    \r\n x\r\n\t끝\r\n ~~~~\r\n\r\n뒤";
        var edit = new Editor(Markdown.ReadFile(raw));
        Eq(edit.Current.Text, "if ok:\n    print(1)\n  \nx\n  끝", "여는 펜스의 두 칸만 빼고 빈 줄과 탭의 나머지 폭 유지");
        Eq(edit.Current.Language, "a+b+c", "언어 이름의 이스케이프와 숫자 문자 참조");
        edit.Move(edit.Doc.Text.Length);
        edit.Insert("!");
        Eq(Markdown.Write(edit.Doc), raw + "!", "다른 문단을 편집하면 원래 펜스, 정보 문자열과 개행 유지");

        foreach (var (info, language) in new[]
        {
            (@"a\&copy;", "a&copy;"), ("f&amp;ouml;", "f&ouml;"), ("a&#92;+b", @"a\+b"),
            ("a&#96;b", "a`b"), ("&#32;a&#10;b&#9;", " a\nb\t")
        })
        {
            const string body = @"\+ &ouml; **본문**";
            var code = new Editor(Markdown.ReadFile($"```{info}\n{body}\n```"));
            Eq((code.Current.Language, code.Current.Text), (language, body), $"정보 문자열만 한 번 해석 {info}");
            code.Insert("값", false);
            var read = Markdown.ReadFile(Markdown.Write(code.Doc)).Blocks.Single();
            Eq((read.Language, read.Text), (language, "값" + body), $"정보 문자열과 코드 본문 재열기 {info}");
        }
    }

    private static void IndentedCode()
    {
        const string source = "본문\r\n\r\n    **코드**\r\n      다음\r\n\r\n      \r\n\t```\r\n  \r\n끝";
        var doc = Markdown.ReadFile(source);
        Eq(doc.Blocks.Count, 3, "들여쓴 코드 사이의 빈 줄만 코드에 포함");
        var code = doc.Blocks[1];
        Eq((code.Kind, code.Text), (Kind.Code, "**코드**\n  다음\n\n  \n```"), "네 칸만 제거하고 서식 기호와 나머지 공백 보존");
        Eq(code.Content.Styles.All(s => s == default), true, "들여쓴 코드 안에서는 마크다운 해석 안 함");
        var editor = new Editor(doc);
        editor.Insert("앞");
        Eq(Markdown.Write(editor.Doc), "앞" + source, "옆 문단을 고쳐도 코드의 탭과 개행 보존");
        editor.Move(editor.Doc.Start(1));
        editor.Insert("값");
        string saved = Markdown.Write(editor.Doc);
        Eq(saved, "앞본문\r\n\r\n````\r\n값**코드**\r\n  다음\r\n\r\n  \r\n```\r\n````\r\n  \r\n끝",
            "코드를 편집하면 내용보다 긴 펜스로 저장");
        Eq(Markdown.Read(saved).Blocks[1].Text, "값" + code.Text, "편집한 들여쓰기 코드 재열기");
        editor.Undo();
        Eq(Markdown.Write(editor.Doc), "앞" + source, "코드 편집 취소 시 원래 들여쓰기 복원");

        foreach (var (raw, text) in new[]
        {
            ("본문\n    code\n끝", "본문 code 끝"), ("본문  \n\tcode", "본문\ncode"),
            ("본문\n    | 구분 |", "본문 | 구분 |"), ("   code", "code")
        })
        {
            var body = Markdown.Read(raw).Blocks.Single();
            Eq((body.Kind, body.Text), (Kind.Body, text), "들여쓰기는 이미 시작된 문단을 끊지 않음");
        }
        foreach (var (raw, text) in new[]
        {
            ("  \t# 제목", "# 제목"), ("    - 항목\n    ---", "- 항목\n---"),
            (">     코드\n>     다음", "코드\n다음"), ("-     [ ] 예시", "[ ] 예시"),
            ("> - \t코드\n>   \t다음", "코드\n다음"), (">\t  > 인용", "> 인용"),
            ("- 항목\n\n      코드", "코드"), ("- 항목\n\n\t  코드\n\t\t다음", "코드\n  다음"),
            ("1. 항목\n\n       코드", "코드"), ("- 부모\n  - 자식\n\n        코드", "코드")
        })
        {
            var read = Markdown.Read(raw);
            Eq((read.Blocks[^1].Kind, read.Blocks[^1].Text), (Kind.Code, text), $"바깥 구조 다음 네 칸은 코드 {raw}");
            Eq(Markdown.Write(read), raw, "들여쓴 코드의 원문 유지");
        }
        Eq(Markdown.Read("- 항목\n\n    본문").Blocks[^1].Leaf, Kind.Body, "목록 자체의 들여쓰기는 제외");
        Eq(Markdown.Read(">     코드\n밖").Blocks[^1].Quoted, false, "코드 뒤 기호 없는 줄은 인용 밖 본문");
        const string separate = ">     안\n    밖";
        Eq(Markdown.Write(Markdown.Read(separate)), separate, "인용 안과 밖의 독립된 코드 원문 보존");
        var title = new Editor(Markdown.Read("# 제목\n    코드"));
        title.SetKind(Kind.Body);
        Eq(Markdown.Write(title.Doc), "제목\n\n    코드", "제목이 본문으로 바뀌어도 다음 코드 블록 보호");
        var typed = Type("    code");
        Eq(typed.Current.Kind, Kind.Body, "직접 입력한 공백 네 칸은 본문");
        string plain = Markdown.Write(typed.Doc);
        Eq(plain, "&nbsp; &nbsp; code", "직접 입력한 선두 공백 네 칸 보호");
        var reopened = Markdown.Read(plain).Blocks.Single();
        Eq((reopened.Kind, reopened.Text), (Kind.Body, "    code"), "본문과 네 칸 공백 복원");
    }
}
