using System.IO.Compression;
using Oonmo;
using static Checks;

static class InlineDestinations
{
    public static void Run()
    {
        // GFM 0.29-gfm §6.1, §6.6 (https://github.github.com/gfm/#example-494).
        // HTML의 URL 인코딩 전, 편집기에서 사용하는 주소와 제목을 비교한다.
        Check(318, """[foo](/bar\* "ti\*tle")""", "foo", "/bar*", "ti*tle");
        Check(494, """[link](/uri "title")""", "link", "/uri", "title");
        Check(495, "[link](/uri)", "link", "/uri");
        Check(496, "[link]()", "link", "");
        Check(497, "[link](<>)", "link", "");
        Check(498, "[link](/my uri)", "[link](/my uri)");
        Check(499, "[link](</my uri>)", "link", "/my uri");
        Check(500, "[link](foo\nbar)", "[link](foo bar)");
        Check(501, "[link](<foo\nbar>)", "[link](<foo bar>)");
        Check(502, "[a](<b)c>)", "a", "b)c");
        Check(503, @"[link](<foo\>)", "[link](<foo>)");
        Check(504, "[a](<b)c\n[a](<b)c>\n[a](<b>c)", "[a](<b)c [a](<b)c> [a](<b>c)");
        Check(505, @"[link](\(foo\))", "link", "(foo)");
        Check(506, "[link](foo(and(bar)))", "link", "foo(and(bar))");
        Check(507, @"[link](foo\(and\(bar\))", "link", "foo(and(bar)");
        Check(508, "[link](<foo(and(bar)>)", "link", "foo(and(bar)");
        Check(509, @"[link](foo\)\:)", "link", "foo):");
        foreach (string url in new[] { "#fragment", "http://example.com#fragment", "http://example.com?foo=3#frag" })
            Check(510, $"[link]({url})", "link", url);
        Check(511, @"[link](foo\bar)", "link", @"foo\bar");
        Check(512, "[link](foo%20b&auml;)", "link", "foo%20bä");
        Check(513, """[link]("title")""", "link", "\"title\"");
        foreach (string title in new[] { "\"title\"", "'title'", "(title)" })
            Check(514, $"[link](/url {title})", "link", "/url", "title");
        Check(515, """[link](/url "title \"&quot;")""", "link", "/url", "title \"\"");
        Check(516, "[link](/url\u00a0\"title\")", "link", "/url\u00a0\"title\"");
        const string invalid = """[link](/url "title "and" title")""";
        Check(517, invalid, invalid);
        Check(518, """[link](/url 'title "and" title')""", "link", "/url", "title \"and\" title");
        Check(519, "[link](   /uri\n  \"title\"  )", "link", "/uri", "title");
        Check(520, "[link] (/uri)", "[link] (/uri)");

        Check(43, @"[잘못된주소](<abc\>)", "[잘못된주소](<abc>)");
        Check(43, @"[열기](a\(b\).md)", "열기", "a(b).md");
        Check(43, "[열기](a(b(c)).md)", "열기", "a(b(c)).md");
        Check(43, "[비어 있음]()", "비어 있음", "");
        Check(43, "[안내](guide.md\n \"도움말\")", "안내", "guide.md", "도움말");
        Check(43, @"[열기](<abc\>>)", "열기", "abc>");
        Check(43, @"[열기](<abc\\>)", "열기", "abc\\");
        Check(43, @"[열기](<a\<b\>>)", "열기", "a<b>");
        Check(43, @"[열기](a\\\(b\)&amp;copy;&#92;*.md)", "열기", @"a\(b)&copy;\*.md");
        Check(43, "[빈 주소](<> '제목')", "빈 주소", "", "제목");
        Check(43, "[안내](\r\nguide.md  \r\n (도움\\(말\\)\r\n둘째)\r\n)", "안내", "guide.md", "도움(말)\n둘째");
        Check(43, "[안내](a (중첩(제목)))", "[안내](a (중첩(제목)))");
        string deep = "x" + new string('(', 32) + "y" + new string(')', 32);
        Check(43, $"[열기]({deep})", "열기", deep);
        Check(43, $"[열기](({deep}))", $"[열기](({deep}))");
        Eq(LinkAddress.Parse(""), null, "빈 목적지는 열지 않음");
        Labels();
        Editing();
        Pictures();
    }

    private static void Labels()
    {
        // GFM 0.29-gfm §6.6–6.7 (https://github.github.com/gfm/, CC BY-SA 4.0).
        var link = new Ink(Mark.Plain, "/uri");
        var em = new Ink(Mark.Italic);
        Label(521, "[link [foo [bar]]](/uri)", Rich.Plain("link [foo [bar]]", link));
        Label(522, "[link] bar](/uri)", Rich.Plain("[link] bar](/uri)"));
        Label(523, "[link [bar](/uri)", Rich.Plain("[link ") + Rich.Plain("bar", link));
        Label(524, @"[link \[bar](/uri)", Rich.Plain("link [bar", link));
        Label(526, "[![moon](moon.jpg)](/uri)", new DocumentImage("moon", "moon.jpg").AsRich(link));
        Label(527, "[foo [bar](/uri)](/uri)", Rich.Plain("[foo ") + Rich.Plain("bar", link) + Rich.Plain("](/uri)"));
        Label(528, "[foo *[bar [baz](/uri)](/uri)*](/uri)", Rich.Plain("[foo ") + Rich.Plain("[bar ", em) +
            Rich.Plain("baz", link with { Marks = Mark.Italic }) + Rich.Plain("](/uri)", em) + Rich.Plain("](/uri)"));
        Label(529, "![[[foo](uri1)](uri2)](uri3)", new DocumentImage("[foo](uri2)", "uri3").AsRich());
        Label(583, "![foo ![bar](/url)](/url2)", new DocumentImage("foo bar", "/url2").AsRich());
        Label(584, "![foo [bar](/url)](/url2)", new DocumentImage("foo bar", "/url2").AsRich());
        Label(47, "[가 [나]](note.md)", Rich.Plain("가 [나]", new(Mark.Plain, "note.md")));
        Label(47, "[밖 [안](a.md) 뒤](b.md)", Rich.Plain("[밖 ") + Rich.Plain("안", new(Mark.Plain, "a.md")) +
            Rich.Plain(" 뒤](b.md)"));
        Label(47, "![도표 [상세](a.md)](plot.png)", new DocumentImage("도표 상세", "plot.png").AsRich());
        Label(47, "[`a]b[` [주]](/uri)", Rich.Plain("a]b[", link with { Marks = Mark.Code }) + Rich.Plain(" [주]", link));
        Label(47, @"![*가* `[나]` \[다\](a)](그림)", new DocumentImage("가 [나] [다](a)", "그림").AsRich());
        Label(47, "![가[](a)나](그림)", new DocumentImage("가나", "그림").AsRich());
        Label(47, "![<em>가</em><br>[나](a)](그림)", new DocumentImage("<em>가</em><br>나", "그림").AsRich());
        Label(47, @"![https://example.org/\[가\]](그림)", new DocumentImage("https://example.org/[가]", "그림").AsRich());
        Label(47, "[![사진 [봄]](a.png '사진 [1]')](note.md)",
            new DocumentImage("사진 [봄]", "a.png") { Title = " '사진 [1]'" }.AsRich(new(Mark.Plain, "note.md")));

        const string nested = "![안내 ![지도](map.png)](main.png)";
        var doc = Markdown.ReadFile(nested);
        var block = doc.Blocks.Single();
        var changed = block.WithImage(0, block.Content.OnlyImage! with { Target = "new.png" });
        Eq(Markdown.Write(Markdown.WithImagePaths(doc, [changed])), nested.Replace("main.png", "new.png"),
            "대체 텍스트에 포함된 이미지 경로는 파일 교체 대상에서 제외");
    }

    private static void Label(int example, string source, Rich expected)
    {
        string test = $"예제 {example} {source}";
        var other = new Editor(Markdown.ReadFile(source + "\r\n\r\n뒤"));
        other.Move(other.Doc.Text.Length);
        other.Insert("끝");
        Eq(Markdown.Write(other.Doc), source + "\r\n\r\n뒤끝", test + " 다른 문단만 편집하면 원문 보존");

        var editor = new Editor(Markdown.ReadFile(source));
        for (int i = 0; i <= 1; i++)
        {
            var content = editor.Doc.Blocks.Single().Content;
            Eq(content.Text, expected.Text, $"{test} 편집 {i}회 표시 글자");
            Eq(content.Styles.SequenceEqual(expected.Styles), true, $"{test} 편집 {i}회 링크 범위와 이미지");
            editor.Select(0, content.Length);
            Eq(editor.CopySelection().PlainText, expected.PlainText, $"{test} 편집 {i}회 평문 복사");
            if (i == 1) break;
            editor.Move(content.Length);
            editor.Insert("끝");
            expected += Rich.Plain("끝");
            editor = new Editor(Markdown.ReadFile(Markdown.Write(editor.Doc)));
        }
    }

    private static void Editing()
    {
        foreach (string source in new[] { "[가](a '첫째\n\n둘째')", "[가](a\n\n '제목')", "[가](a\n# 제목\n)",
            @"\[가](a" + "\n '제목')", "`[가](a`\n '제목')", "![가](<abc\\>)" })
        {
            var blocks = Markdown.Read(source).Blocks;
            Eq(blocks.SelectMany(b => b.Content.Styles).All(s => s.Link == null && s.Image == null), true,
                "빈 줄과 블록 경계, 이스케이프, 코드 안의 문법은 링크나 이미지로 합치지 않음 " + source);
        }

        Eq(Markdown.Parse("[가](a '제목\r\n \t\r\n이어짐')").Styles.All(s => s.Link == null), true,
            "인라인만 읽을 때도 제목에 빈 줄 금지");
        const string input = "[안내](a\\(b\\).md\r\n \"줄1\r\n줄2\")";
        var editor = new Editor(Markdown.ReadFile(input));
        editor.Move(1);
        editor.Insert("글");
        Eq(Markdown.Write(editor.Doc), input.Replace("안내", "안글내"), "표시 글자 편집 후 이스케이프와 제목 유지");
        editor.SetLink(@"다른\(주소\)&copy;.md");
        var changed = Markdown.ReadFile(Markdown.Write(editor.Doc));
        var target = changed.Blocks[0].Content.Styles[0].Target!;
        Eq((target.Url, target.TitleText), (@"다른\(주소\)&copy;.md", "줄1\n줄2"), "직접 입력한 주소 보호와 제목 보존");
        var table = Markdown.Read("| 열 |\n| --- |\n| 셀 |");
        var cell = table.Blocks[1].Edit(changed.Blocks[0].Content);
        var cells = Markdown.Read(Markdown.Write(table.Change(1, 1, cell))).Blocks;
        Eq((cells.Count, cells[1].Content.Styles[0].Target?.TitleText), (2, "줄1\n줄2"), "표 행을 나누지 않고 제목 보존");
        editor.SetKind(Kind.H2);
        var heading = Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single();
        Eq((heading.Kind, heading.Text, heading.Content.Styles[0].Target?.TitleText),
            (Kind.H2, "안글내", "줄1\n줄2"), "한 줄 제목으로 바꿔도 링크 제목 내부의 개행 유지");
    }

    private static void Pictures()
    {
        const string input = "> - 앞  \r\n>   **[여행](a\\(b\\).md\r\n>    '제**목')** ![안내](\r\n" +
            ">   <a\\>b.png>\r\n>    '설명')\r\n>   뒤";
        var doc = Markdown.ReadFile(input);
        var block = doc.Blocks.Single();
        Eq(block.Text, "앞\n여행 \uFFFC 뒤", "링크와 이미지 내부의 개행만 숨김");
        Eq(block.Content.Styles[2], block.Content.Styles[3], "링크 안의 공통 서식");
        Eq(block.Content.Styles[2].Has(Mark.Bold), true, "제목의 별표를 건너뛰고 바깥 서식 유지");
        var (at, image) = block.Content.Images().Single();
        Eq((image.Target, Markdown.DecodeLinkTitle(image.Title)), ("a>b.png", "설명"), "여러 줄 이미지 주소와 제목");
        var updated = block.WithImage(at, image with { Target = "new.png" });
        Eq(Markdown.Write(Markdown.WithImagePaths(doc, [updated])), input.Replace(@"a\>b.png", "new.png"),
            "목록과 인용 기호를 제외하고 실제 이미지 경로만 교체");

        var original = Markdown.ReadFile("![그림](old.png)");
        var first = original.Blocks.Single();
        const string path = @"새 폴더/a\(&copy;.png";
        var changed = first.WithImage(0, first.Content.OnlyImage! with { Target = path });
        string renamed = Markdown.Write(Markdown.WithImagePaths(original, [changed]));
        Eq(Markdown.Read(renamed).Blocks.Single().Content.OnlyImage?.Target, path, "교체할 경로의 공백과 기호 보호");

        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var editor = new Editor(RecoveryFormat.Read(archive));
        for (int i = 0; i < 2; i++)
        {
            editor.Move(3);
            editor.Insert("글");
            string saved = Markdown.Write(editor.Doc);
            Eq(saved.Contains(@"<a\>b.png>"), true, "복구와 반복 저장 후 이미지 원문 보존");
            editor = new Editor(Markdown.ReadFile(saved));
            var content = editor.Doc.Blocks.Single().Content;
            Eq(content.Images().Single().Image, image, "앞뒤 줄 편집 후 그림 경로와 제목 보존");
            Eq(content.Styles[3].Target?.TitleText, "제**목", "여러 줄 링크의 제목 보존");
        }
        var picture = new Editor(Markdown.ReadFile("![사진](a(b(c)).png (A\\(B\\)&amp;C\n둘째))"));
        picture.Select(0, 1);
        picture.EditImage(picture.SelectedImage! with { Width = 100 });
        Eq(Markdown.Write(picture.Doc), """<img src="a(b(c)).png" alt="사진" width="100" title="A(B)&amp;C&#10;둘째">""",
            "이미지 크기를 바꾸면 경로와 제목을 해석한 값으로 HTML 출력");
        var resized = Markdown.Read(Markdown.Write(picture.Doc)).Blocks.Single().Content.OnlyImage!;
        Eq(Markdown.DecodeLinkTitle(resized.Title), "A(B)&C\n둘째", "그림 크기 조절 후 제목의 줄바꿈 유지");
    }

    private static void Check(int example, string source, string label, string? url = null, string? title = null)
    {
        var editor = new Editor(Markdown.ReadFile(source));
        string suffix = "";
        for (int i = 0; i <= 2; i++)
        {
            string test = $"예제 {example} {source} 편집 {i}회";
            Eq(editor.Doc.Text, label + suffix, test + " 표시 글자");
            var styles = editor.Doc.Blocks.Single().Content.Styles;
            Eq(styles.Take(label.Length).All(s => s.Link == url), true, test + " 링크 여부와 주소");
            Eq(styles.Take(label.Length).All(s => s.Target?.TitleText == title), true, test + " 제목");
            Eq(styles.Skip(label.Length).All(s => s.Link == null), true, test + " 뒤에 추가한 글자");
            if (i == 2) break;
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("끝");
            suffix += "끝";
            editor = new Editor(Markdown.ReadFile(Markdown.Write(editor.Doc)));
        }
    }
}
