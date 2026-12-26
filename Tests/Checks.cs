using Oonmo;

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
        whitespace.Toggle(Mark.Bold);
        whitespace.Insert(" ");
        Eq(Markdown.Write(whitespace.Doc), "**단어**&nbsp;", "굵게 뒤의 줄 끝 공백");
        whitespace.Insert("강조");
        Eq(Markdown.Write(whitespace.Doc), "**단어 강조**", "internal whitespace");
        whitespace.Select(0, 5);
        whitespace.Toggle(Mark.Italic);
        Eq(Markdown.Read(Markdown.Write(whitespace.Doc)).Text, "단어 강조", "multiple marks");
        Underscores();
        Asterisks();
        InlineRoundTrips();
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

    private static void Underscores()
    {
        static void CheckText(Rich rich, string text, string label)
        {
            Eq(rich.Text, text, label);
            Eq(rich.Styles.All(s => s.Marks == Mark.Plain), true, $"{label} 평문 유지");
        }

        foreach (var name in new[] { "snake_case_name", "a__b__c", "a___b___c", "단어_강조_단어",
            "이름__번호__끝", "1_a_2", "v2_한글_3", "a_b_c_d", "e\u0301_값_끝" })
        {
            var typed = Type(name);
            CheckText(typed.Current.Content, name, $"직접 입력 {name}");
            CheckText(Markdown.Read(name).Blocks[0].Content, name, $"파일 열기 {name}");
            var saved = Markdown.Write(typed.Doc);
            Eq(saved, name, "식별자 안의 밑줄을 저장할 때 역슬래시를 추가하지 않음");
            CheckText(Markdown.Read(saved).Blocks[0].Content, name, $"재열기 {name}");
        }

        foreach (var source in new[] { "_italic_뒤", "__bold__9", "앞_italic_", "1__bold__" })
            CheckText(Markdown.Parse(source), source, $"한쪽 경계만 유효한 경우 {source}");

        foreach (var source in new[] { "👋_한글_!", "👋__한글__!", "∑_한글_!", "₩_한글_!", "♥_한글_!" })
        {
            var opened = Markdown.ReadFile(source);
            CheckText(opened.Blocks[0].Content, source, $"기호 뒤의 밑줄 파일 열기 {source}");
            Eq(Markdown.Write(opened), source, "수정하지 않은 원문 보존");

            var typed = Type(source);
            CheckText(typed.Current.Content, source, $"기호 뒤의 밑줄 직접 입력 {source}");
            CheckText(Markdown.ReadFile(Markdown.Write(typed.Doc)).Blocks[0].Content, source, "직접 입력 후 재열기");

            var pasted = Type("");
            pasted.Paste(source);
            CheckText(pasted.Current.Content, source, $"기호 뒤의 밑줄 붙여넣기 {source}");

            var editor = Type("");
            editor.SetSourceMode(true);
            editor.Insert(source);
            editor.SetSourceMode(false);
            CheckText(editor.Current.Content, source, $"기호 뒤의 밑줄 소스에서 본문으로 전환 {source}");
        }

        var beforeEmoji = Type("_한글👋");
        beforeEmoji.Move(3);
        beforeEmoji.Insert("_");
        CheckText(beforeEmoji.Current.Content, "_한글_👋", "이모지 앞에 닫는 밑줄 입력");
        CheckText(Markdown.Parse("_한글_👋"), "_한글_👋", "이모지 앞의 닫는 밑줄 읽기");

        var middle = Type("_italic뒤");
        middle.Move(7);
        middle.Insert("_");
        CheckText(middle.Current.Content, "_italic_뒤", "캐럿 오른쪽 글자 확인");

        foreach (var (source, visible, start, length, mark) in new[]
        {
            ("_italic_", "italic", 0, 6, Mark.Italic),
            ("(_italic_)", "(italic)", 1, 6, Mark.Italic),
            ("__bold__", "bold", 0, 4, Mark.Bold),
            ("_한글_!", "한글!", 0, 2, Mark.Italic),
            ("(_한글_)", "(한글)", 1, 2, Mark.Italic),
            ("「_한글_」", "「한글」", 1, 2, Mark.Italic),
            ("$_한글_!", "$한글!", 1, 2, Mark.Italic),
            ("👋 _한글_!", "👋 한글!", 3, 2, Mark.Italic),
            ("👋*한글*!", "👋한글!", 2, 2, Mark.Italic),
            ("snake_case_name _ok_", "snake_case_name ok", 16, 2, Mark.Italic),
            ("a_b __ok__", "a_b ok", 4, 2, Mark.Bold),
            ("a*b*c", "abc", 1, 1, Mark.Italic),
            ("a**b**c", "abc", 1, 1, Mark.Bold)
        })
        {
            var typed = Type(source);
            foreach (var doc in new[] { typed.Doc, Markdown.Read(source), Markdown.Read(Markdown.Write(typed.Doc)) })
            {
                Eq(doc.Text, visible, $"서식 기호 해석 {source}");
                Eq(doc.Blocks[0].Content.Styles.Select(s => s.Marks).SequenceEqual(Enumerable.Range(0, visible.Length)
                    .Select(i => i >= start && i < start + length ? mark : Mark.Plain)), true, $"서식 범위 {source}");
            }
        }

        var nested = Markdown.Read("_snake_case_name_ __a__b__c__");
        Eq(nested.Text, "snake_case_name a__b__c", "식별자 내부 밑줄은 바깥 서식을 닫지 않음");
        Eq(nested.Blocks[0].Content.Styles[5].Marks, Mark.Italic, "식별자 전체 기울임");
        Eq(nested.Blocks[0].Content.Styles[^2].Marks, Mark.Bold, "식별자 전체 굵게");
    }

    private static void Asterisks()
    {
        foreach (var source in new[] { "**+**로", "**!**로", "앞**+**", "*+*로", "앞*!*", "**+**a", "**。**로" })
        {
            string raw = $"- {source} 속성을 추가합니다.";
            var editor = new Editor(Markdown.ReadFile(raw));
            Eq(Markdown.Write(editor.Doc), raw, "별표를 포함한 원문 보존");
            void Check(Rich rich, string suffix)
            {
                Eq(rich.Text, raw[2..] + suffix, $"강조 경계에 맞지 않는 별표 표시 {source}");
                Eq(rich.Styles.All(s => s.Marks == Mark.Plain), true, $"별표와 기호 모두 평문 {source}");
            }
            Check(editor.Current.Content, "");
            editor.Move(editor.Current.Length);
            editor.Insert("x");
            string saved = Markdown.Write(editor.Doc);
            Check(Markdown.ReadFile(saved).Blocks.Single().Content, "x");
            Eq(Markdown.Write(Markdown.ReadFile(saved)), saved, "평문 별표를 반복 저장해도 변화 없음");
        }

        foreach (var (source, visible, start, length, mark) in new[]
        {
            ("**+** 로", "+ 로", 0, 1, Mark.Bold),
            ("**버튼**으로", "버튼으로", 0, 2, Mark.Bold),
            ("<strong>+</strong>로", "+로", 0, 1, Mark.Bold),
            ("**+**!", "+!", 0, 1, Mark.Bold),
            ("(*!*)", "(!)", 1, 1, Mark.Italic),
            ("**👋**로", "👋로", 0, 2, Mark.Bold),
            ("**+**로 **다음**", "**+**로 다음", 7, 2, Mark.Bold),
            ("*+*로 *다음*", "*+*로 다음", 5, 2, Mark.Italic),
            ("***버튼***으로", "버튼으로", 0, 2, Mark.Bold | Mark.Italic)
        })
        {
            var editor = new Editor(Markdown.ReadFile(source));
            void Check(Rich rich, string suffix)
            {
                Eq(rich.Text, visible + suffix, $"별표와 글자 표시 {source}");
                Eq(rich.Styles.Select(s => s.Marks).SequenceEqual(Enumerable.Range(0, rich.Length)
                    .Select(i => i >= start && i < start + length ? mark : Mark.Plain)), true, $"별표 강조 범위 {source}");
            }
            Check(editor.Current.Content, "");
            editor.Move(editor.Current.Length);
            editor.Insert("x");
            Check(Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single().Content, "x");
        }

        Eq(Type("+ 로").Current.Kind, Kind.Bullet, "평문 더하기 뒤의 공백은 목록 단축키 유지");
        Eq(Markdown.Write(Type("**+** 로").Doc), "**+** 로", "단축 문법으로 굵게 만든 더하기 뒤에 공백 입력");
        var direct = Type("+로");
        direct.Select(0, 1);
        direct.Toggle(Mark.Bold);
        direct.Move(1);
        direct.Insert(" ");
        Eq(Markdown.Write(direct.Doc), "**+** 로", "조사 앞에 공백이 있으면 별표로 굵게 저장");
        direct.Move(2);
        direct.Delete(true);
        Eq(Markdown.Write(direct.Doc), "<strong>+</strong>로", "공백을 지우면 태그로 굵게 유지");
        var reopened = new Editor(Markdown.ReadFile(Markdown.Write(direct.Doc)));
        Eq(reopened.Current.Content.Styles[0].Marks, Mark.Bold, "다시 열어도 직접 지정한 굵게 유지");
        reopened.Move(1);
        reopened.Insert(" ");
        Eq(Markdown.Write(reopened.Doc), "**+** 로", "공백을 다시 넣으면 별표로 굵게 저장");

        var middle = Type("**+로");
        middle.Move(3);
        middle.Insert("**");
        Eq(middle.Doc.Text, "**+**로", "닫는 별표 오른쪽에 이미 있는 글자 확인");
        Eq(Type("앞**+**").Doc.Text, "앞**+**", "여는 별표 앞 글자 확인");
        var pasted = Type("");
        pasted.Paste("**+**로");
        Eq(pasted.Doc.Text, "**+**로", "붙여넣은 별표 평문 유지");
    }

    private static void InlineRoundTrips()
    {
        static void Verify(Editor editor)
        {
            var saved = Markdown.Write(editor.Doc);
            var reopened = Markdown.Read(saved);
            Eq(reopened.Text, editor.Doc.Text, $"원문 복원 {saved}");
            Eq(reopened.Blocks.Single().Content.Styles.SequenceEqual(editor.Current.Content.Styles),
                true, $"공백을 포함한 글자별 서식 복원 {saved}");
            Eq(Markdown.Write(reopened), saved, "재저장 시 원문 유지");
        }

        foreach (var (input, start, end, mark) in new[]
        {
            ("**bold** plain", 0, 4, Mark.Italic),
            ("_italic_", 1, 3, Mark.Bold),
            ("`code`", 1, 3, Mark.Bold),
            ("**bold** plain", 2, 10, Mark.Italic),
            ("**bold** plain", 2, 10, Mark.Strike),
            ("가 나", 0, 2, Mark.Strike),
            ("가 나", 1, 3, Mark.Strike),
            ("가 나", 0, 2, Mark.Code),
            ("가  나", 2, 3, Mark.Strike),
            ("앞 **굵게**  뒤쪽", 8, 3, Mark.Italic),
            ("_기울임_ 글씨", 1, 5, Mark.Bold),
            ("~~취소~~ 선", 1, 4, Mark.Italic),
            ("**abcd**ef", 2, 5, Mark.Italic)
        })
        {
            var editor = Type(input);
            editor.Select(start, end);
            editor.Toggle(mark);
            Verify(editor);
        }

        foreach (var (mark, expected) in new[] { (Mark.Bold, "**Hello** World"), (Mark.Italic, "_Hello_ World") })
        {
            var editor = Type("Hello World");
            editor.Select(0, 6);
            editor.Toggle(mark);
            Eq(Markdown.Write(editor.Doc), expected, "경계 공백의 굵게와 기울임에는 태그가 필요 없음");
            var read = Markdown.Read(expected).Blocks.Single();
            Eq(read.Content.Styles[4].Marks, mark, "공백 앞 글자에 적용한 서식 유지");
            Eq(read.Content.Styles[5].Marks, Mark.Plain, "공백의 굵게와 기울임 생략");
        }

        var crossing = Type("가   나");
        crossing.Select(2, 4);
        crossing.Toggle(Mark.Strike);
        crossing.SetLink("https://example.org");
        Verify(crossing);
        var onlySpaces = Type("  ");
        onlySpaces.Select(0, 2);
        onlySpaces.Toggle(Mark.Strike);
        Verify(onlySpaces);

        foreach (var (input, saved) in new[]
        {
            ("<b>한글</b>", @"\<b>한글\</b>"),
            ("<span title='x'>값</span>", @"\<span title='x'>값\</span>"),
            ("<!-- 글 -->", @"\<!-- 글 -->"),
            ("&amp; &lt; &#65; &#x41;", @"\&amp; \&lt; \&#65; \&#x41;"),
            ("1 < 2 & a=1&b=2", "1 < 2 & a=1&b=2"),
            ("`<b>&amp;`", "`<b>&amp;`")
        })
        {
            var editor = Type(input);
            Eq(Markdown.Write(editor.Doc), saved, "평문 HTML과 인라인 코드 구분");
            Verify(editor);
            Eq(Markdown.Write(Markdown.Read(input)), input, "수정하지 않은 HTML 원문 유지");
        }
        var hard = Type("한");
        hard.Enter(lineBreak: true);
        hard.Insert("<b>", false);
        Eq(Markdown.Write(hard.Doc), "한  \n\\<b>", "강제 개행 뒤 태그가 별도 블록으로 갈리지 않음");
        Verify(hard);

        foreach (var (text, start, length, mark, expected) in new[]
        {
            ("👋한글!", 2, 2, Mark.Italic, "👋*한글*!"),
            ("∑뒤", 1, 1, Mark.Italic, "∑*뒤*"),
            ("앞₩", 0, 1, Mark.Italic, "*앞*₩"),
            ("→점♥", 1, 1, Mark.Italic, "→*점*♥"),
            ("★!", 1, 1, Mark.Bold, "★<strong>!</strong>"),
            ("+값。", 1, 1, Mark.Italic, "+_값_。")
        })
        {
            var editor = Type(text);
            editor.Select(start, start + length);
            editor.Toggle(mark);
            Eq(Markdown.Write(editor.Doc), expected, "기호에 맞닿은 서식이 GFM에서도 적용됨");
            Verify(editor);
        }

        foreach (var (left, right, expected) in new[]
        {
            (Mark.Italic, Mark.Strike, "_나무_<del>글</del>"),
            (Mark.Strike, Mark.Italic, "<del>나무</del>_글_"),
            (Mark.Bold, Mark.Strike, "**나무**<del>글</del>"),
            (Mark.Strike, Mark.Bold, "<del>나무</del>**글**"),
            (Mark.Bold, Mark.Bold | Mark.Strike, "**나무~~글~~**")
        })
        {
            var editor = Type("나무글");
            editor.Select(0, 2);
            editor.Toggle(left);
            editor.Select(2, 3);
            editor.Toggle(right);
            Eq(Markdown.Write(editor.Doc), expected, "GFM에서 인접한 취소선과 강조 기호를 글자로 남기지 않음");
            Verify(editor);
        }

        var slash = Type(@"**\**");
        Eq(slash.Doc.Text, @"\", "역슬래시 하나를 굵게 입력");
        Eq(slash.Current.Content.Styles.Single().Marks, Mark.Bold, "역슬래시의 굵게 서식");
        Eq(Markdown.Write(slash.Doc), @"**\\**", "닫는 별표 앞의 역슬래시 이스케이프");
        Verify(slash);
        foreach (var mark in new[] { Mark.Bold, Mark.Italic, Mark.Strike })
        foreach (string text in new[] { @"\\", @"글\", @"\*", "**", "~~", "<em>문자</em>", "</strong>", "<del>" })
        {
            var editor = Type("");
            editor.Insert(text, false);
            editor.Select(0, text.Length);
            editor.Toggle(mark);
            Verify(editor);
        }
        var escaped = Markdown.Parse(@"**a\**b**");
        Eq(escaped.Text, "*a*b", "역슬래시 다음 별표 하나만 이스케이프하고 나머지는 GFM 규칙으로 짝지음");
        Eq(escaped.Styles.Select(s => s.Marks).SequenceEqual([Mark.Plain, Mark.Italic, Mark.Italic, Mark.Italic]),
            true, "이스케이프한 별표 뒤에서 다시 열린 기울임");
        Eq(Markdown.Parse(@"**a\*\*b**").Text, "a**b", "별표 두 개를 모두 이스케이프하면 굵게 안에 그대로 표시");
        Eq(Markdown.Parse("**a `**` b**").Text, "a ** b", "코드 속 별표는 바깥 서식을 닫지 않음");
        Eq(Markdown.Parse("<em>한`</em>`글</em>").Text, "한</em>글", "코드 속 태그는 문자로 유지");
        Eq(Markdown.Parse("<em>미완성").Text, "<em>미완성", "짝이 없는 태그 보존");
        Eq(Markdown.Parse(@"<del> \<del>남김\</del></del>").Text, " <del>남김</del>", "이스케이프한 태그 보존");
        var link = new Editor(Markdown.Read("[**bold** plain](https://example.org)"));
        link.Select(2, 7);
        link.Toggle(Mark.Italic);
        Verify(link);
        var lines = new Editor(Markdown.Read("__첫 줄__  \r\n**bold** plain\r\n마지막 _줄_\n"));
        int offset = lines.Doc.Text.IndexOf("bold", StringComparison.Ordinal);
        lines.Select(offset + 2, offset + 7);
        lines.Toggle(Mark.Strike);
        Eq(Markdown.Write(lines.Doc), "__첫 줄__  \r\n**bo~~ld~~**<del> pl</del>ain\r\n마지막 _줄_\n",
            "교차 서식이 있는 줄만 다시 쓰고 이웃 줄의 기호와 개행은 보존");
    }
}
