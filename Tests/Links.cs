using System.IO.Compression;
using Oonmo;
using static Checks;

static class Links
{
    private const string Address = "https://example.org/jeju";
    private const string Other = "https://example.net/여행_(제주)?a=1&b=2";

    private const string Tag = "<a href=\"https://e.org\">링크</a>";
    private const string SavedTag = "\\<a href=\"https://e.org\">링크\\</a>";
    private const string TagAddress = "https://e.org\">링크\\";

    private static void AutoLinkBoundaries()
    {
        static PlainUrl Link(string value) => PlainUrl.Find(value, 0, value.Length).Single();
        var typed = Type(Tag);
        Eq(typed.Doc.Text, Tag, "본문에 표시할 역슬래시는 편집 글자에 추가하지 않음");
        Eq(Markdown.Write(typed.Doc), SavedTag, "글자로 입력한 태그에서 기존 꺾쇠만 이스케이프");
        foreach (var editor in new[] { typed, new Editor(Markdown.ReadFile(SavedTag)) })
        {
            var link = Link(editor.Doc.Text);
            Eq((link.Start, link.End, link.Address, link.TrailingEscape),
                (Tag.IndexOf("https", StringComparison.Ordinal), Tag.LastIndexOf('<'), TagAddress, true),
                "공백이 없으면 GFM처럼 꺾쇠 직전의 역슬래시까지 자동 링크로 표시");
            editor.Move(Tag.IndexOf('>'));
            editor.Insert(" ");
            Eq(Link(editor.Doc.Text).Address, "https://e.org", "공백을 넣으면 닫는 따옴표 앞에서 주소 종료");
            Eq(Markdown.Write(editor.Doc), SavedTag.Replace("\">", "\" >"), "입력한 공백만 추가");
            editor.Undo();
            Eq(Link(editor.Doc.Text).Address, TagAddress, "공백 입력을 취소하면 원래 범위 복원");
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!");
            Eq(Markdown.Write(editor.Doc), SavedTag + "!", "다시 편집해도 이스케이프 중복 방지");
            Eq(Markdown.ReadFile(Markdown.Write(editor.Doc)).Text, Tag + "!", "재열기 후 원래 글자 유지");
        }

        foreach (var (text, expected) in new[]
        {
            ("https://e", "https://e"),
            ("https://localhost/path", "https://localhost/path"),
            ("\"https://e.org\"라고 적었다", "https://e.org\"라고"),
            ("\"https://e.org\" 라고 적었다", "https://e.org"),
            ("https://e.org>바로", "https://e.org>바로"),
            ("https://e.org/path_a>나!", "https://e.org/path_a>나"),
            (@"https://e.org/a\b", @"https://e.org/a\b"),
            ("www.e.org>다음", "http://www.e.org>다음")
        })
        {
            Eq(Link(text).Address, expected, $"일반 문장의 자동 링크 범위 {text}");
            Eq(Markdown.Read(Markdown.Write(Type(text).Doc)).Text, text, "일반 문장 안의 주소와 기호 유지");
        }
    }

    private static void AngleLinks()
    {
        const string url = "https://example.org";
        const string source = "<" + url + "> 와 " + url;
        var pasted = Type("");
        pasted.Paste(source);
        foreach (var e in new[] { new Editor(Markdown.ReadFile(source)), Type(source), pasted })
        {
            Eq(e.Doc.Text, url + " 와 " + url, "꺾쇠를 감추고 두 주소만 표시");
            Eq(e.Current.Content.Styles[0].Link, url, "꺾쇠 안의 주소를 링크로 인식");
            Eq(e.Current.Content.Styles[^1].Link, null, "평문 주소에는 명시적 링크를 추가하지 않음");
            e.Move(url.Length);
            e.Insert("라고");
            Eq(Markdown.Write(e.Doc), "<" + url + ">라고 와 " + url, "주소 뒤의 조사는 꺾쇠 밖에 저장");
            e.SetSourceMode(true);
            Eq(e.Doc.Text, "<" + url + ">라고 와 " + url, "소스 모드에는 꺾쇠 표시");
            e.SetSourceMode(false);
            Eq(e.Doc.Text, url + "라고 와 " + url, "본문으로 돌아오면 꺾쇠 숨김");
        }

        const string path = "https://example.org/한글_(x)?a=1&b=2!";
        var link = Type("<" + path + ">");
        Eq((link.CurrentLink, link.Caret), (path, path.Length), "꺾쇠 안의 문장 부호를 포함하고 커서는 주소 끝에 배치");
        link.Undo();
        Eq(link.Doc.Text, "<" + path + ">", "꺾쇠 단축 변환만 실행 취소");
        Eq(Markdown.Read(Markdown.Write(link.Doc)).Text, link.Doc.Text, "변환 취소 후 문자 그대로 보존");
        link.Redo();
        link.Move(url.Length + 1);
        link.Insert("새");
        string edited = path.Replace("한글", "새한글");
        Eq((link.CurrentLink, Markdown.Write(link.Doc)), (edited, $"<{edited}>"), "주소 편집 시 목적지와 꺾쇠 표기 동기화");
        link.ReplaceMatches(new(link.Doc, "새한글"), "제주");
        Eq(Markdown.Write(link.Doc), $"<{path.Replace("한글", "제주")}>", "찾아 바꾼 주소도 꺾쇠 유지");
        link.SetLink(Other);
        Eq(Markdown.Read(Markdown.Write(link.Doc)).Blocks[0].Content.Styles[0].Link, Other,
            "목적지만 바꾼 경우 일반 링크로 저장");

        foreach (var raw in new[] { $"**<{url}>**", $"<{url}><{url}>", $"\\<{url}>", $"`<{url}>`",
            "<http://example.org/밑줄_>", "<https://example.org/잘못 된 주소>", "<file:///tmp/test>" })
        {
            var open = new Editor(Markdown.ReadFile(raw));
            open.Move(open.Doc.Text.Length);
            open.Insert("!");
            Eq(Markdown.Write(open.Doc), raw + "!", $"같은 줄 편집 후 원문 유지 {raw}");
            Eq(Markdown.ReadFile(Markdown.Write(open.Doc)).Text, open.Doc.Text, $"표시 글자 유지 {raw}");
        }
        Eq(Markdown.Read($"\\<{url}>").Text, $"<{url}>", "이스케이프한 꺾쇠 유지");
        Eq(Markdown.Read($"`<{url}>`").Text, $"<{url}>", "인라인 코드의 꺾쇠 유지");
        Eq(Markdown.Write(Type($"`<{url}>`").Doc), $"`<{url}>`", "코드를 직접 입력할 때도 꺾쇠 유지");
        Eq(Type($"[글자](<{url}>)").Doc.Text, $"[글자](<{url}>)", "목적지 입력 중에는 꺾쇠 자동 변환 제외");
        var adjacent = new Editor(Markdown.ReadFile($"<{url}><{url}>"));
        adjacent.Move(url.Length);
        adjacent.Insert(" ");
        Eq(Markdown.Write(adjacent.Doc), $"<{url}> <{url}>", "같은 주소가 붙어 있어도 별개 링크로 편집");
        var cell = Markdown.ReadFile($"| 주소 |\n| --- |\n| <{url}> |");
        Eq(cell.Blocks[^1].Text, url, "표 안의 꺾쇠 자동 링크");

        var restore = new Editor(Markdown.ReadFile(source));
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, restore.Doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var recovered = new Editor(RecoveryFormat.Read(archive));
        recovered.Move(recovered.Doc.Text.Length);
        recovered.Insert("!");
        Eq(Markdown.Write(recovered.Doc), source + "!", "복구 후에도 자동 링크의 원래 표기 유지");
    }

    private static void PlainAddresses()
    {
        foreach (string raw in new[]
        {
            "https://example.org/path_(x)", "http://example.org/~user/a*b", Other,
            "https://example.org/_hello_/world", "https://example.org/**bold**/~~del~~/`id`",
            "https://example.org/q?a[]=1&foo=_bar", "www.example.org/path_(x)",
            "(https://example.org/dir_(name))", "https://example.org/끝_", "https://example.org/path_name",
            "앞 https://example.org/~one 뒤 www.example.org/_two_/ok 다음"
        })
        {
            var opened = new Editor(Markdown.Read(raw));
            Eq(Markdown.Write(opened.Doc), raw, "편집 전 URL 원문 보존");
            var pasted = Type("");
            pasted.Paste(raw);
            foreach (var e in new[] { opened, Type(raw), pasted })
            {
                e.Move(e.Doc.Text.Length);
                e.Insert("!");
                Eq(e.Doc.Text, raw + "!", "주소 안의 기호를 글자로 유지");
                Eq(e.Current.Content.Styles.All(ink => ink == default), true, "자동 링크는 문서에 서식을 추가하지 않음");
                string saved = Markdown.Write(e.Doc);
                Eq(saved, raw + "!", "평문 URL에 역슬래시를 추가하지 않음");
                Eq(Markdown.Read(saved).Text, e.Doc.Text, "주소를 다시 열어도 글자 유지");
                e.Undo();
                Eq(e.Doc.Text, raw, "주소 뒤 입력만 실행 취소");
            }
        }
        const string url = "https://example.org/_id_/path_(x)";
        foreach (var editor in new[] { Type(url + " _강조_"), new Editor(Markdown.Read(url + " _강조_")) })
        {
            Eq(editor.Doc.Text, url + " 강조", "주소 밖의 기울임 유지");
            Eq(editor.Current.Content.Styles[^1].Has(Mark.Italic), true, "주소 뒤 마크다운 단축키");
        }
        foreach (var (path, token, mark) in new[]
        {
            ("a*b", "*", Mark.Italic), ("**id**", "**", Mark.Bold),
            ("~~x~~", "~~", Mark.Strike), ("`x`", "`", Mark.Code)
        })
        {
            string address = Address + "/" + path;
            var e = Type($"{address} {token}문장{token}");
            Eq(e.Doc.Text, address + " 문장", "주소 안팎에 같은 기호가 있어도 뒤 문장만 변환");
            Eq(e.Current.Content.Styles[^1].Has(mark), true, "주소 뒤의 서식 적용");
        }
        foreach (var link in new[] { Address, "www.example.org/jeju" })
        {
            var styled = Type(link);
            styled.Select(link.Length - 4, link.Length);
            styled.Toggle(Mark.Bold);
            var read = Markdown.Read(Markdown.Write(styled.Doc));
            Eq(read.Text, link, "주소 일부에 직접 지정한 굵게 기호가 글자로 나오지 않음");
            Eq(read.Blocks[0].Content.Styles.SequenceEqual(styled.Current.Content.Styles), true, "주소 일부의 서식 보존");
            var adjacent = Type(link);
            adjacent.SetLink(Other, "다음");
            var again = Markdown.Read(Markdown.Write(adjacent.Doc));
            Eq(again.Text, link + "다음", "주소에 붙은 명시적 링크의 표시 글자 유지");
            Eq(again.Blocks[0].Content.Styles[^1].Link, Other, "옆 링크의 주소 보존");
        }
    }

    private static void PlainUrlEdits()
    {
        // #56. 열 수 없는 주소여도 중간의 기호는 GitHub처럼 글자 그대로 표시한다.
        const string original = "새 문단 https://example.org 자동링크";
        foreach (string replacement in new[] { "**굵게**", "*", "[내용]", "[ ]", "~~취소~~", "`코드`", @"\*", @"\\[" })
        {
            string expected = original.Replace("a", replacement);
            var replace = new Editor(Markdown.ReadFile(original));
            replace.ReplaceMatches(new(replace.Doc, "a"), replacement);
            var typed = new Editor(Markdown.ReadFile(original.Replace("a", "")));
            typed.Move(original.IndexOf('a'));
            foreach (char c in replacement) typed.Insert(c.ToString());
            foreach (var editor in new[] { replace, typed })
            {
                Eq(editor.Doc.Text, expected, $"주소 안의 마크다운 기호를 글자로 입력 {replacement}");
                var url = PlainUrl.Find(editor.Doc.Text, 0, editor.Doc.Text.Length).Single();
                string address = "https://ex" + replacement + "mple.org";
                Eq(url.Address, address.Split(' ')[0], "공백 전까지 원래 주소 유지");
                Eq(LinkAddress.Parse(url.Address), null, "실행할 수 없는 호스트는 전체 주소로 검사해 차단");
                string saved = Markdown.Write(editor.Doc);
                Eq(Markdown.ReadFile(saved).Text, expected, $"주소 기호를 다시 열 때 역슬래시 추가 방지 {replacement}");
                if (!replacement.Contains(' ')) Eq(saved, expected, "주소에 마크다운 이스케이프를 넣지 않음");
            }
        }
        foreach (string text in new[] { "www.ex*ample.org", "www.e.org&copy;끝", "http://e[제주].org",
            "https://localhost/a*b", @"https://example.org/a\\b", "https://ex**굵게**mple.org&copy;끝" })
        {
            var editor = new Editor(Markdown.ReadFile(text));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!");
            Eq(Markdown.Write(editor.Doc), text + "!", "평문 주소 중간 기호와 역슬래시 보존 " + text);
            Eq(Markdown.ReadFile(Markdown.Write(editor.Doc)).Text, editor.Doc.Text, "재열기 후 주소 유지");
        }
        foreach (string text in new[] { "Ahttps://example.org", "앞www.example.org", "https://*abc.org",
            "https://foo_bar.org", "www.example.o_rg", "https://.org" })
            Eq(PlainUrl.Find(text, 0, text.Length).Any(), false, "경계나 호스트가 잘못된 주소 제외 " + text);
        const string subdomain = "https://foo_bar.example.org/path";
        Eq(PlainUrl.Find(subdomain, 0, subdomain.Length).Single().Address, subdomain, "하위 도메인의 밑줄 허용");

        foreach (string raw in new[] { "X**https://example.org/a**", "앞**www.example.org/a**" })
        {
            var editor = new Editor(Markdown.ReadFile(raw));
            editor.Move(editor.Doc.Text.IndexOf("example", StringComparison.Ordinal) + 2);
            foreach (char c in "**굵게**") editor.Insert(c.ToString());
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!", false);
            Eq(Markdown.Write(editor.Doc), raw.Replace("example", "ex**굵게**ample") + "!",
                "주소 안의 별표 단축키와 주소 밖 느낌표의 서식 구분");
            Eq(Markdown.ReadFile(Markdown.Write(editor.Doc)).Text, editor.Doc.Text, "서식 있는 주소 중간 기호 유지");
        }

        foreach (string url in new[] { "https://example.org/a&#169;", "www.ex*mple.org" })
        foreach (string suffix in new[] { "!", "*", "_", "~" })
        foreach (bool styleUrl in new[] { true, false })
        {
            var editor = new Editor(Markdown.ReadFile(url + suffix));
            if (styleUrl) editor.Select(0, url.Length);
            else editor.Select(url.Length, url.Length + 1);
            editor.Toggle(Mark.Bold);
            var reopened = Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single();
            Eq(reopened.Text, editor.Doc.Text, $"주소와 서식이 다른 문장 부호 보존 {url} {suffix} {styleUrl}");
            Eq(reopened.Content.Styles.SequenceEqual(editor.Current.Content.Styles), true, "주소와 문장 부호의 서식 유지");
        }

        foreach (string url in new[] { "https://ex*mple.org", "www.ex[내용]mple.org" })
        {
            var editor = new Editor(Markdown.ReadFile(url + "&copy;"));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!");
            var reopened = Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single();
            Eq(reopened.Text, url + "©!", "특수문자 호스트 뒤의 문자 참조는 주소 밖에서 처리");
            Eq(reopened.Content.Styles[url.Length - 1].Link, url.StartsWith("www.") ? "http://" + url : url,
                "특수문자 호스트의 마지막 글자까지 링크 유지");
            Eq(reopened.Content.Styles[url.Length].Link, null, "주소 다음의 ©는 링크에서 제외");
        }

        // 이전 버전에서 문자 참조 앞의 주소만 링크로 저장했던 형식도 다시 편집한다.
        foreach (string marker in new[] { "**", "_", "~~" })
        foreach (string prefix in new[] { "https://", "www." })
        foreach (string suffix in new[] { "&copy;", "&#169;", "&#xA9;", @"\&copy;" })
        {
            string url = prefix + "example.org/a";
            string address = prefix == "www." ? "http://" + url : url;
            string oldLink = prefix == "www." ? $"[{url}]({address})" : $"<{url}>";
            string raw = marker + (suffix.StartsWith('\\') ? oldLink : url) + suffix + marker;
            var editor = new Editor(Markdown.ReadFile(raw));
            editor.Move(editor.Doc.Text.IndexOf("/a", StringComparison.Ordinal) + 1);
            editor.Insert("x", false);
            string text = editor.Doc.Text;
            for (int i = 0; i < 5; i++)
            {
                string saved = Markdown.Write(editor.Doc);
                Eq(saved.Count(c => c == '\\'), raw.Count(c => c == '\\'), $"역슬래시 누적 방지 {raw} {i}");
                editor = new Editor(Markdown.ReadFile(saved));
                Eq(editor.Doc.Text, new string('X', i) + text, $"서식 있는 주소 앞 편집 후 글자 유지 {raw} {i}");
                Eq(editor.Current.Content.Styles[i].Marks, marker switch
                {
                    "**" => Mark.Bold, "_" => Mark.Italic, _ => Mark.Strike
                }, $"주소 서식 유지 {raw} {i}");
                editor.Move(0);
                editor.Insert("X", false);
            }
        }
        var cell = new Editor(Markdown.ReadFile("| 주소 |\n| --- |\n| **www.example.org/a&#169;** |"));
        for (int i = 1; i <= 3; i++)
        {
            cell.Move(cell.Doc.Start(1));
            cell.Insert("앞", false);
            string saved = Markdown.Write(cell.Doc);
            Eq(saved.Contains('\\'), false, "표 셀의 서식 있는 URL에 역슬래시 추가 방지");
            cell = new Editor(Markdown.ReadFile(saved));
            Eq(cell.Doc.Blocks[1].Text, new string('앞', i) + "www.example.org/a&#169;", "표 셀 안의 숫자 참조 유지");
        }
    }

    private static void PlainUrlReferences()
    {
        const string url = "https://e.org/path?a=1";
        foreach (string raw in new[]
        {
            url + "&copy; 끝", url + "&amp;!", url + "&bogus; 끝", url + "&copy;&amp; 끝", url + "&bogus;&copy; 끝",
            url + "&copy;* 끝", "(" + url + ")&copy; 끝", url + "&copy;=2&amp; 끝",
            "http://e.org/a_b&copy; 끝", "www.e.org/path_(x)&copy; 끝", "**www.e.org/a_b&copy;** 끝",
            url + @"\&copy; 끝", url + @"\\&amp; 끝", url + "&copy; 와 www.e.org/p&amp; 끝",
            "www.e.org/a&semi; 끝", "www.e.org/a&nbsp; 끝"
        })
        {
            var original = Markdown.ReadFile(raw);
            Eq(Markdown.Write(original), raw, "편집하지 않은 평문 주소의 원문 보존");
            var editor = new Editor(original);
            string? first = null;
            for (int i = 0; i < 3; i++)
            {
                editor.Move(editor.Doc.Text.Length);
                editor.Insert("!");
                string saved = Markdown.Write(editor.Doc);
                first ??= saved;
                Eq(saved, first + new string('!', i), $"반복 저장할 때 URL 경계의 이스케이프 유지 {raw}");
                editor = new Editor(Markdown.ReadFile(saved));
                Eq(editor.Doc.Text, original.Text + new string('!', i + 1), $"재열기 후 URL과 문자 참조 유지 {raw}");
                Eq(editor.Doc.Blocks[0].Content.Styles.Take(original.Text.Length)
                    .SequenceEqual(original.Blocks[0].Content.Styles), true, $"재열기 후에도 자동 링크의 범위와 주소 유지 {raw}");
            }
        }
        var manual = new Editor(Markdown.ReadFile("[www.e.org](http://www.e.org)입니다"));
        manual.Move(4);
        manual.Insert("새");
        Eq(manual.CurrentLink, "http://www.e.org", "일반 링크의 표시 글자를 편집해도 원래 주소 유지");

        foreach (string reference in new[] { "&copy;", "&nbsp;", "&amp;" })
        {
            var typed = Type(url + reference);
            string saved = Markdown.Write(typed.Doc);
            Eq(saved, $"<{url}>\\{reference}", "클릭 주소 밖에서 문자 참조를 보호");
            Eq(Markdown.ReadFile(saved).Text, typed.Doc.Text, "직접 입력한 문자 참조 그대로 복원");
        }
        foreach (string link in new[] { "[www.e.org](http://example.net)", "[www.e.org](http://www.e.org \"제목\")" })
        {
            string source = link + @"\&copy; 끝";
            var explicitLink = new Editor(Markdown.ReadFile(source));
            explicitLink.Move(explicitLink.Doc.Text.Length);
            explicitLink.Insert("!");
            Eq(Markdown.Write(explicitLink.Doc), source + "!", "별도 목적지나 제목이 있는 링크는 그대로 유지");
        }

        foreach (string suffix in new[] { "&b=2", "&copy;=2", "&#169;", "&#xA9;", "%26copy%3B" })
        {
            var edit = new Editor(Markdown.ReadFile(url + suffix + " 끝"));
            edit.Move(edit.Doc.Text.Length);
            edit.Insert("!");
            Eq(Markdown.Write(edit.Doc), url + suffix + " 끝!", "주소 안의 쿼리와 숫자 참조는 평문으로 유지");
        }
    }

    private const string Titled = """[제주](<https://example.org> "제목")""";

    private static void LinkReferences()
    {
        const string prefix = "https://example.org/?a=1";
        foreach (var (literal, encoded, decoded) in new[]
        {
            ("&copy;=2", "&amp;copy;=2", "©=2"),
            ("&amp;b=2", "&amp;amp;b=2", "&b=2"),
            ("&amp;copy;=2", "&amp;amp;copy;=2", "&copy;=2"),
            ("&notin;=2", "&amp;notin;=2", "∉=2"),
            ("&Tab;", "&amp;Tab;", "\t"),
            ("&NewLine;", "&amp;NewLine;", "\n"),
            ("&lang;", "&amp;lang;", "\u27E8"),
            ("&ngE;", "&amp;ngE;", "\u2267\u0338"),
            ("&Afr;", "&amp;Afr;", "\U0001D504"),
            ("&CounterClockwiseContourIntegral;", "&amp;CounterClockwiseContourIntegral;", "∳"),
            ("&tab;", "&tab;", "&tab;"),
            ("&Tab", "&Tab", "&Tab"),
            ("&#0;", "&amp;#0;", "\uFFFD"),
            ("&#X0;", "&amp;#X0;", "\uFFFD"),
            ("&#xD800;", "&amp;#xD800;", "\uFFFD"),
            ("&#1114112;", "&amp;#1114112;", "\uFFFD"),
            ("&#9;", "&amp;#9;", "\t"),
            ("&#x80;", "&amp;#x80;", "\u0080"),
            ("&#169;=2", "&amp;#169;=2", "©=2"),
            ("&#x1F44B;=2", "&amp;#x1F44B;=2", "👋=2"),
            ("&b=2", "&b=2", "&b=2"),
            ("&bogus;=2", "&bogus;=2", "&bogus;=2"),
            ("%26copy%3B=2", "%26copy%3B=2", "%26copy%3B=2"),
            ("&b=2&copy;=3&amp;d=4", "&b=2&amp;copy;=3&amp;amp;d=4", "&b=2©=3&d=4")
        })
        {
            var editor = Type("연결");
            editor.Select(0, 2);
            editor.SetLink(prefix + literal);
            string saved = Markdown.Write(editor.Doc);
            Eq(saved, $"[연결]({prefix}{encoded})", $"직접 지정한 주소의 문자 참조만 보호 {literal}");
            var again = new Editor(Markdown.ReadFile(saved));
            Eq(again.CurrentLink, prefix + literal, "저장 후 Ctrl+K로 지정한 목적지 유지");
            again.Move(1);
            again.Insert("글");
            Eq(Markdown.Write(again.Doc), $"[연글결]({prefix}{encoded})", "표시 글자만 바꾸면 이중 변환 방지");
            Eq(new Editor(Markdown.ReadFile(Markdown.Write(again.Doc))).CurrentLink, prefix + literal, "반복 저장 후 주소 유지");

            string raw = $"[연결]({prefix}{literal})";
            var existing = new Editor(Markdown.ReadFile(raw));
            Eq(existing.CurrentLink, prefix + decoded, $"기존 마크다운의 주소는 한 번만 해석 {literal}");
            if (decoded.Any(char.IsControl))
                Eq(LinkAddress.Parse(existing.CurrentLink!) == null, true, "제어 문자로 풀린 주소 열기 차단");
            Eq(Markdown.Write(existing.Doc), raw, "수정하지 않은 원문 보존");
            existing.Move(1);
            existing.Insert("글");
            Eq(Markdown.Write(existing.Doc), $"[연글결]({prefix}{literal})", "기존 목적지의 원문 표기 보존");
        }

        const string url = "https://example.org/한글(주소)?a=1&copy;=2";
        var titled = new Editor(Markdown.ReadFile($"[이전](<{prefix}&amp;b=2> \"제목\")"));
        titled.SetLink(url);
        Eq(Markdown.Write(titled.Doc), "[이전](<https://example.org/한글(주소)?a=1&amp;copy;=2> \"제목\")",
            "목적지를 바꾸면 새 주소를 보호하고 꺾쇠와 제목 유지");
        titled.SetSourceMode(true);
        titled.ReplaceMatches(new(titled.Doc, "&amp;copy;"), "&notin;");
        titled.SetSourceMode(false);
        Eq(titled.Current.Content.Styles[0].Link, url.Replace("&copy;", "∉"), "소스에서 바꾼 목적지를 본문에서 해석");

        const string auto = "<https://example.org/?a=1&amp;b=2>";
        foreach (var editor in new[] { Type(auto), new Editor(Markdown.ReadFile(auto)) })
        {
            Eq((editor.Doc.Text, editor.CurrentLink), (prefix + "&b=2", prefix + "&b=2"), "꺾쇠 주소와 표시 글자 동기화");
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!");
            Eq(Markdown.Write(editor.Doc), auto + "!", "꺾쇠 주소 뒤의 글자 위치와 원문 보존");
        }
        var typed = Type(auto);
        Eq(typed.Caret, (prefix + "&b=2").Length, "문자 참조가 짧아진 만큼 단축 입력 커서 보정");
        typed.Move(prefix.Length + 1);
        typed.Insert("new");
        Eq(Markdown.Write(typed.Doc), $"<{prefix}&newb=2>", "꺾쇠 안의 주소를 바꾸면 이전 표기를 재사용하지 않음");
        Eq(Markdown.ReadFile(prefix + "&copy;=2").Text, prefix + "&copy;=2", "평문 URL은 그대로 유지");

        const string rawLink = "[연결](https://example.org/?a=1&copy;=2)";
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true))
            RecoveryFormat.Write(zip, Markdown.ReadFile(rawLink));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var restored = new Editor(RecoveryFormat.Read(archive));
        restored.Move(1);
        restored.Insert("글");
        Eq(restored.CurrentLink, prefix + "©=2", "복구 후에도 목적지 유지");
        Eq(Markdown.Write(restored.Doc), rawLink.Replace("연결", "연글결"), "복구 후 표시 글자를 고쳐도 주소 원문 유지");
    }

    private static void LinkTitles()
    {
        foreach (string target in new[]
        {
            "<https://example.org> \"제목\"", "https://example.org \"한 줄 제목\"",
            "https://example.org '제목'", "https://example.org (제목)",
            "https://example.org \"그가 말한 \\\"제목\\\" (1)\"", "https://example.org ''"
        })
        {
            string raw = $"[제주]({target})";
            var e = new Editor(Markdown.ReadFile(raw));
            Eq(e.CurrentLink, "https://example.org", "링크 제목은 주소에서 제외");
            Eq(Markdown.Write(e.Doc), raw, "편집 전 링크 원문 유지");
            e.Move(2);
            e.Insert("!");
            string saved = Markdown.Write(e.Doc);
            Eq(saved, raw + "!", "같은 줄을 편집해도 주소와 제목 보존");
            e = new Editor(Markdown.ReadFile(saved));
            e.ReplaceMatches(new SearchResults(e.Doc, "제주"), "한라산");
            Eq(Markdown.Write(e.Doc), $"[한라산]({target})!", "다시 열고 표시 글자를 바꿔도 제목 유지");
            e.Undo();
            e.Move(1);
            e.Insert("글");
            Eq(Markdown.Write(e.Doc), $"[제글주]({target})!", "링크 안의 글자도 제목을 이어받음");
        }

        var picture = new Editor(Markdown.Read($"[![사진](a.png '그림')]({Address} '링크')"));
        picture.Move(1);
        picture.Insert("!");
        Eq(Markdown.Write(picture.Doc), $"[![사진](a.png '그림')]({Address} '링크')!", "그림과 링크의 제목을 따로 유지");

        var bold = new Editor(Markdown.Read($"**[제주]({Address} '제**목')**"));
        Eq(bold.Doc.Text, "제주", "제목의 별표가 링크 바깥의 굵기 서식을 닫지 않음");
        bold.Move(1);
        bold.Insert("글");
        Eq(Markdown.Write(bold.Doc), $"[**제글주**]({Address} '제**목')", "제목 안의 기호와 본문 서식 유지");

        string pair = $"[**가**나]({Address} '첫째')[다라]({Address} '둘째')";
        var links = new Editor(Markdown.Read(pair));
        links.Move(2);
        Eq(links.Style.Link, null, "제목이 다른 두 링크 사이에는 일반 글자 입력");
        links.Move(1);
        links.SetLink("https://example.net");
        Eq(Markdown.Write(links.Doc), $"[**가**나](https://example.net '첫째')[다라]({Address} '둘째')",
            "서식이 달라도 같은 링크의 주소만 변경");
        links.SetLink(null);
        Eq(Markdown.Write(links.Doc), $"**가**나[다라]({Address} '둘째')", "해제한 링크의 제목만 제거");
        links.Undo();
        links.Undo();
        links.ReplaceMatches(new SearchResults(links.Doc, "가나"), "여행");
        string replaced = $"[여행]({Address} '첫째')[다라]({Address} '둘째')";
        Eq(Markdown.Write(links.Doc), replaced, "서식이 섞인 링크의 공통 제목 유지");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, links.Doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        Eq(Markdown.Write(RecoveryFormat.Read(archive)), replaced, "복구본에서도 제목이 다른 링크를 구분");
    }

    private static void DocumentLinks()
    {
        static LinkAddress? Read(string raw) =>
            LinkAddress.Parse(Markdown.Read($"[연결]({raw})").Blocks[0].Content.Styles[0].Link!);
        Eq(Read("../자료/안내%20문서.MD")?.RelativePath, "../자료/안내 문서.MD", "경로의 공백 디코딩");
        Eq(Read("./A&amp;B%2520.md")?.RelativePath, "./A&B%20.md", "경로의 문자 참조와 퍼센트 인코딩을 한 번씩 해석");
        Eq(Read("&#35;%EC%98%88%EC%8B%9C-1")?.Anchor, "예시-1", "문자 참조로 시작하는 한글 앵커 디코딩");
        Eq(Read("&#47;tmp/a.md"), null, "문자 참조를 풀면 절대 경로가 되는 주소 차단");
        foreach (string address in new[] { "/tmp/a.md", "C:/a.md", @"\\host\share\a.md", "//host/a.md",
            "file:///tmp/a.md", "other:a.md", "%2Ftmp/a.md", "%5C%5Chost/a.md", "C%3A/a.md", "a%00.md",
            "a.txt", "a.md.exe", "a.md#설치", "a?b.md", "#" })
            Eq(LinkAddress.Parse(address), null, "지원하지 않는 주소 차단 " + address);

        var doc = Markdown.Read("# **설치** [방법](url)\n\n## Hello,  `API_v2`! 🎉\n\n" +
            "~~~\n## 예시\n~~~\n\n### 예시\n\n#### 예시-1\n\n##### 예시\n\n###### 예시-1");
        Eq(doc.FindHeading("설치-방법"), 0, "제목 서식과 링크 주소 제외");
        Eq(doc.FindHeading("hello--api_v2-"), 1, "대소문자, 공백, 문장 부호와 밑줄 처리");
        Eq(doc.FindHeading("예시"), 3, "코드 블록의 제목 모양은 제외");
        Eq(doc.FindHeading("예시-1"), 4, "번호가 붙은 원래 제목");
        Eq(doc.FindHeading("예시-2"), 5, "이미 배정된 번호를 건너뜀");
        Eq(doc.FindHeading("예시-1-1"), 6, "번호가 붙은 제목도 중복 처리");
        Eq(doc.FindHeading("없는-제목"), null, "없는 제목은 일치하지 않음");
    }

    public static void Model()
    {
        PlainAddresses();
        PlainUrlEdits();
        PlainUrlReferences();
        AutoLinkBoundaries();
        AngleLinks();
        AutoLinks.Model();
        LinkTitles();
        LinkReferences();
        DocumentLinks();
        var editor = new Editor(Markdown.Read("앞**제주**도뒤"));
        editor.Select(4, 1);
        int changes = 0;
        editor.Changed += () => changes++;
        editor.SetLink(Address);
        Eq(changes, 1, "선택 영역 링크 적용은 한 번만 알림");
        Eq(Markdown.Write(editor.Doc), $"앞[**제주**도]({Address})뒤", "굵기와 표시 텍스트 유지");
        editor.Undo();
        Eq((editor.Anchor, editor.Caret), (4, 1), "링크 적용 취소 후 선택 방향 유지");
        editor.Redo();
        editor.Move(2);
        editor.SetLink(Other);
        var saved = Markdown.Write(editor.Doc);
        var read = Markdown.Read(saved);
        Eq(read.Text, "앞제주도뒤", "괄호가 있는 주소의 표시 텍스트");
        Eq(read.Blocks[0].Content.Styles.SequenceEqual(editor.Current.Content.Styles), true, "링크와 글자별 서식 재열기");
        Eq(editor.Current.Content.Styles[3].Link, Other, "서식이 달라도 같은 링크는 함께 수정");
        editor.SetLink(null);
        Eq(Markdown.Write(editor.Doc), "앞**제주**도뒤", "링크 해제 시 다른 서식 유지");
        editor.Undo();
        Eq(Markdown.Write(editor.Doc), saved, "링크 해제 취소");

        var insert = Type("앞!뒤");
        insert.Move(2);
        insert.SetLink(Address, "안내 [지도]");
        var inserted = insert.Doc;
        Eq(Markdown.Read(Markdown.Write(inserted)).Text, "앞!안내 [지도]뒤", "느낌표 옆 링크와 괄호가 있는 표시 텍스트");
        insert.Insert(" ");
        Eq(insert.Current.Content.Styles[insert.Caret - 1].Link, null, "링크 뒤 입력은 주소를 물려받지 않음");
        insert.Undo();
        insert.Undo();
        Eq(insert.Doc.Text, "앞!뒤", "표시 텍스트와 링크를 한 번에 취소");
        insert.Redo();
        Eq(insert.Doc, inserted, "삽입한 링크 복원");

        var code = new Editor(Markdown.Read("`a[0]`"));
        code.Select(0, code.Doc.Text.Length);
        code.SetLink(Address);
        var codeLink = Markdown.Read(Markdown.Write(code.Doc));
        Eq(codeLink.Text, "a[0]", "인라인 코드 안의 대괄호는 링크를 닫지 않음");
        Eq(codeLink.Blocks[0].Content.Styles[^1], new Ink(Mark.Code, Address), "인라인 코드와 링크 동시 복원");
        var pasted = Type("!");
        pasted.Paste($"[링크\\]]({Address})");
        string markdown = Markdown.Write(pasted.Doc);
        Eq(markdown, $"\\![링크\\]]({Address})", "느낌표 뒤에 붙여넣은 링크와 닫는 대괄호 보호");
        var restored = Markdown.Read(markdown).Blocks.Single();
        Eq(restored.Text, "!링크]", "링크가 이미지로 바뀌거나 주소가 노출되지 않음");
        Eq(restored.Content.Styles.Select(s => s.Link).SequenceEqual([null, Address, Address, Address]),
            true, "닫는 대괄호까지 원래 링크 유지");
        var split = new Editor(Markdown.Read($"[가나]({Address})"));
        split.Move(1);
        split.Insert("x");
        Eq(Markdown.Write(split.Doc), $"[가x나]({Address})", "링크 안에 입력할 때 주소 유지");
        split.Move(0);
        split.Insert("앞");
        Eq(Markdown.Write(split.Doc), $"앞[가x나]({Address})", "링크 앞 입력은 주소를 물려받지 않음");

        foreach (var raw in new[] { "두\n\n문단", "여러<br>줄", "```\n코드\n```", "---" })
        {
            var skip = new Editor(Markdown.Read(raw));
            skip.Select(0, skip.Doc.Text.Length);
            skip.SetLink(Address, "제목");
            Eq(skip.CanUndo, false, "링크를 만들 수 없는 범위는 변경하지 않음");
        }
    }

    public static void Window(MainWindow window, Action<string> open,
        Action<PhysicalKey, KeyModifiers> key, KeyModifiers ctrl)
    {
        var surface = window.Surface;
        void Press(PhysicalKey k, KeyModifiers mods = KeyModifiers.None)
        {
            key(k, mods);
            PumpUi();
        }
        void Click(Point point, KeyModifiers mods = KeyModifiers.None)
        {
            window.MouseMove(point, mods);
            window.MouseDown(point, mods);
            window.MouseUp(point, mods);
            PumpUi();
        }

        Point At(int index, double fraction)
        {
            var r = surface.GetTextBounds(index, 1);
            return ToWindow(surface, new Point(r.X + r.Width * (float)fraction, r.Center.Y));
        }

        open("가나다라");
        surface.Editor.Select(1, 3);
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkAddress").IsFocused, true, "선택한 글자에는 주소만 입력");
        window.TextInput("file:///tmp/test");
        Press(PhysicalKey.Enter);
        Eq(window.Visible("LinkError") && window.Visible("Link"), true, "잘못된 주소 안내");
        Press(PhysicalKey.Escape);
        Eq(surface.Editor.SelectedText, "나다", "취소하면 원래 선택 유지");
        Eq(surface.Editor.CanUndo, false, "취소는 편집 기록을 남기지 않음");
        Click(Center(window.Get("LinkButton")));
        window.TextInput(Address);
        Press(PhysicalKey.Enter);
        Eq(surface.IsFocused, true, "적용 후 본문으로 포커스 복귀");
        Eq(Markdown.Write(surface.Editor.Doc), $"가[나다]({Address})라", "도구 모음에서 선택 영역에 링크 적용");

        var launched = new List<Uri>();
        var launch = window.Model.LaunchUri;
        window.Model.LaunchUri = uri => { launched.Add(uri); return Task.FromResult(true); };
        surface.Editor.Move(0);
        Click(At(1, 0.1), ctrl);
        Click(At(2, 0.9), ctrl);
        Eq(launched.Count, 2, "링크의 첫 글자와 마지막 글자에서 주소 열기");
        Eq(launched[0].AbsoluteUri, Address, "브라우저에 전달한 주소");
        Eq(surface.Editor.Caret, 0, "주소를 열 때 캐럿 유지");
        Click(At(3, 0.1), ctrl);
        Click(At(1, 0.9));
        Eq(launched.Count, 2, "일반 클릭과 링크 밖 클릭은 열지 않음");
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkAddress").Value, Address, "기존 주소 표시");
        window.TextInput(Other);
        Press(PhysicalKey.Enter);
        Eq(surface.Editor.CurrentLink, Other, "기존 링크 수정");
        Press(PhysicalKey.KeyK, ctrl);
        using (window.Capture()) { }
        Click(Center(window.Get("RemoveLinkButton")));
        Eq(Markdown.Write(surface.Editor.Doc), "가나다라", "해제 버튼으로 주소만 제거");
        Press(PhysicalKey.KeyZ, ctrl);
        Eq(surface.Editor.CurrentLink, Other, "링크 해제 실행 취소");

        open("앞뒤");
        surface.Editor.Move(1);
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkLabel").IsFocused, true, "선택이 없으면 표시 텍스트부터 입력");
        window.TextInput("제주");
        Press(PhysicalKey.Enter);
        window.TextInput(Address);
        Press(PhysicalKey.Enter);
        Eq(Markdown.Write(surface.Editor.Doc), $"앞[제주]({Address})뒤", "글자와 링크 동시 삽입");
        Eq(surface.Editor.Caret, 3, "삽입한 링크 직후로 이동");
        surface.Editor.Select(1, 3);
        Press(PhysicalKey.KeyC, ctrl);
        Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "제주", "외부 복사는 표시 글자만 전달");
        open("");
        Press(PhysicalKey.KeyK, ctrl);
        Press(PhysicalKey.Enter);
        Press(PhysicalKey.KeyV, ctrl);
        Eq(window.Input("LinkAddress").Value, "제주", "주소 입력창에서 붙여넣기");
        window.Input("LinkAddress").SelectAll();
        window.TextInput(Address);
        Press(PhysicalKey.Enter);
        Eq(surface.Editor.Doc.Text, Address, "표시 텍스트 생략 시 웹 주소 사용");
        Eq(surface.Editor.CurrentLink, Address, "주소로 만든 링크");
        Press(PhysicalKey.KeyK, ctrl);
        Click(new Point(45, 235));
        Eq(window.Visible("Link"), false, "입력창 밖을 클릭하면 닫힘");
        Eq(surface.IsFocused, true, "입력창을 닫으면 편집 재개");
        open("[파일](file:///tmp/test)");
        Click(At(0, 0.2), ctrl);
        Eq(launched.Count, 2, "불러온 파일의 로컬 주소 실행 차단");
        open($"`앞` [`abc`]({Address})뒤");
        Click(At(2, 0.1), ctrl);
        Click(At(4, 0.9), ctrl);
        Eq(launched.Count, 4, "링크인 인라인 코드의 좌우 여백을 클릭해도 주소 열기");
        Click(At(5, 0.1), ctrl);
        Eq(launched.Count, 4, "인라인 코드 바로 뒤의 글자는 링크에서 제외");
        float originalWidth = window.Native.ClientSize.Width;
        window.Resize(560);
        const string header = "| A | B |\n| --- | --- |\n";
        open(header + $"| 1 | [연결]({Address})<br>가운데<br>[다음]({Other}) |");
        int first = surface.Editor.Doc.Start(3);
        Click(At(first, 0.5), ctrl);
        Click(At(surface.Length - 1, 0.5), ctrl);
        Eq(launched.Count, 6, "왼쪽 셀보다 높은 오른쪽 셀의 첫 줄과 끝 줄 링크 열기");
        Eq((launched[4], launched[5]), (new Uri(Address), new Uri(Other)), "각 줄의 링크 주소 확인");

        // 긴 문자열의 실제 폭과 무관하게 열 경계를 표의 오른쪽 또는 왼쪽 끝에 맞춘다.
        void AlignSecondColumn(float left)
        {
            var box = surface.GetBlockBounds(3);
            window.Wheel(ToWindow(surface, new Point(280, box.Center.Y)), 0, box.Left - left);
        }
        open(header + "| " + new string('m', 60) + $" | [연결]({Address}) |");
        first = surface.Editor.Doc.Start(3);
        AlignSecondColumn(527.5f);
        var hidden = At(first, 0.5);
        Eq(hidden.X is > 528 and < 560, true, "오른쪽 여백 뒤에 가려진 링크 위치");
        window.MouseMove(hidden, ctrl);
        Eq(surface.Cursor, "text", "가려진 링크 위치에서 손가락 포인터가 뜨지 않음");
        Click(hidden, ctrl);
        Eq(launched.Count, 6, "표 바깥 여백에서 보이지 않는 주소를 열지 않음");
        Eq(surface.Editor.Row, 2, "오른쪽 여백을 누르면 보이는 셀로 이동");
        surface.Editor.Move(first);
        Click(At(first, 0.5), ctrl);
        Eq(launched.Count, 7, "가로 이동으로 드러난 링크는 열림");
        open(header + $"| [연결]({Address}) | " + new string('m', 60) + " |");
        surface.Editor.Move(surface.Editor.Doc.Start(3));
        AlignSecondColumn(32.5f);
        hidden = At(surface.Editor.Doc.Start(2) + 1, 0.5);
        Eq(hidden.X is > 0 and < 32, true, "왼쪽 여백에 가려진 링크 위치");
        Click(hidden, ctrl);
        Eq((launched.Count, surface.Editor.Row), (7, 3), "왼쪽 여백을 눌러도 링크를 열거나 숨겨진 열로 이동하지 않음");
        window.Resize(originalWidth);
        launched.Clear();
        const string plain = "https://example.org/path_(x)";
        open("앞 (" + plain + ")! www.example.org/~user");
        int end = 3 + plain.Length;
        window.MouseMove(At(end - 1, 0.9), ctrl);
        Eq(surface.Cursor, "pointer", "주소 안의 닫는 괄호도 클릭 가능");
        Eq(window.Model.Message.EndsWith(plain, StringComparison.Ordinal), true, "상태 표시줄에 주소만 표시");
        Click(At(end, 0.1), ctrl);
        Click(At(end + 1, 0.5), ctrl);
        Eq(launched.Count, 0, "문장 괄호와 느낌표는 자동 링크에서 제외");
        Click(At(3, 0.1), ctrl);
        Click(At(end - 1, 0.9), ctrl);
        Click(At(surface.Length - 1, 0.5), ctrl);
        Eq(launched.SequenceEqual([new Uri(plain), new Uri(plain), new Uri("http://www.example.org/~user")]),
            true, "마우스 위치에 맞는 자동 링크 주소 열기");
        Click(At(end - 3, 0.1));
        Eq(surface.Editor.Caret, end - 3, "일반 클릭은 URL 안의 글자를 편집");
        window.TextInput("글");
        Click(At(3, 0.5), ctrl);
        Eq(launched[^1], new Uri(plain.Replace("(x)", "글(x)")), "주소 중간을 편집하면 클릭 대상도 갱신");
        Eq(Markdown.Write(surface.Editor.Doc), surface.Editor.Doc.Text, "클릭과 편집 뒤에도 평문으로 저장");
        surface.Editor.Undo();
        Click(At(3, 0.5), ctrl);
        Eq(launched[^1], new Uri(plain), "실행 취소로 원래 주소 복원");

        foreach (string label in new[] { "https://e.org/path?a=1", "www.e.org/path_(x)" })
        {
            launched.Clear();
            string text = label + "&copy; 끝";
            open(text);
            Eq(surface.Editor.Doc.Text, label + "© 끝", "주소 뒤의 문자 참조만 해석");
            Click(At(label.Length - 1, 0.5), ctrl);
            Click(At(label.Length, 0.5), ctrl);
            Eq(launched.Single(), new Uri(label.StartsWith("www.") ? "http://" + label : label),
                "처음 열 때부터 ©는 주소에서 제외");
            launched.Clear();
            surface.Editor.Move(surface.Length);
            window.TextInput("!");
            open(Markdown.Write(surface.Editor.Doc));
            Eq(surface.Editor.Doc.Text, label + "© 끝!", "주소 뒤의 문자 참조를 본문 글자로 복원");
            Click(At(label.Length - 1, 0.5), ctrl);
            Click(At(label.Length, 0.5), ctrl);
            Eq(launched.Single(), new Uri(label.StartsWith("www.") ? "http://" + label : label),
                "재열기 후 주소의 마지막 글자만 링크에 포함하고 문자 참조는 제외");
            surface.Editor.Move(label.IndexOf("path", StringComparison.Ordinal));
            window.TextInput("new-");
            Click(At(1, 0.5), ctrl);
            Eq(launched[^1].AbsolutePath, launched[0].AbsolutePath.Replace("path", "new-path"),
                "재열기 후 평문 주소를 편집하면 클릭 대상도 변경");
        }

        launched.Clear();
        open($"`{plain}` [{plain}]({Address})");
        Click(At(1, 0.5), ctrl);
        Eq(launched.Count, 0, "인라인 코드 안에서는 자동 링크를 만들지 않음");
        Click(At(plain.Length + 1, 0.5), ctrl);
        Eq(launched.Single(), new Uri(Address), "직접 만든 링크의 목적지 우선");
        open("~~~\n" + plain + "\n~~~");
        Click(At(1, 0.5), ctrl);
        open("file:///tmp/local");
        Click(At(1, 0.5), ctrl);
        Eq(launched.Count, 1, "코드 블록과 파일 경로는 자동으로 열지 않음");
        open(header + "| 1 | " + plain + " |");
        Click(At(surface.Editor.Doc.Start(3) + 4, 0.5), ctrl);
        Eq(launched[^1], new Uri(plain), "표 안의 평문 URL도 열기");
        launched.Clear();
        const string example = "https://example.org";
        const string both = "<" + example + "> 와 " + example;
        open(both);
        Eq(surface.Editor.Doc.Text, example + " 와 " + example, "두 주소 모두 꺾쇠 없이 표시");
        Click(At(example.Length - 1, 0.9), ctrl);
        Click(At(surface.Length - 1, 0.9), ctrl);
        Eq(launched.SequenceEqual([new Uri(example), new Uri(example)]), true, "꺾쇠 자동 링크와 평문 주소 모두 열기");
        Eq(Markdown.Write(surface.Editor.Doc), both, "링크를 열어도 꺾쇠와 평문 구분 유지");
        open("<" + example + ">라고 적었다");
        Click(At(surface.Editor.Doc.Text.IndexOf('라'), 0.1), ctrl);
        Eq(launched.Count, 2, "꺾쇠로 한정한 주소 바로 뒤의 조사는 링크에서 제외");
        surface.Editor.Move("https://".Length);
        window.TextInput("new.");
        Click(At(0, 0.5), ctrl);
        Eq(launched[^1], new Uri("https://new.example.org"), "자동 링크를 편집하면 새 주소 열기");

        const string recipient = "team+dev@example.org";
        const string mail = "mailto:" + recipient;
        foreach (string raw in new[] { recipient, $"<{recipient}>", mail, $"<{mail}>", $"[문의]({mail})" })
        {
            launched.Clear();
            open(raw);
            string visible = raw.StartsWith('[') ? "문의" : raw.Trim('<', '>');
            Click(At(0, 0.5));
            Eq(launched.Count, 0, "일반 클릭은 메일 앱을 열지 않음");
            Click(At(visible.Length - 1, 0.8), ctrl);
            Eq(launched.Single().OriginalString, mail, "메일 앱에 단일 수신자 전달");
            surface.Editor.Select(0, surface.Length);
            Press(PhysicalKey.KeyC, ctrl);
            Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), visible, "메일 복사는 화면에 보이는 글자만 전달");
        }
        open("<team@example.org>으로");
        launched.Clear();
        surface.Editor.Move(4);
        window.TextInput("+dev");
        Click(At(recipient.Length, 0.2), ctrl);
        Click(At(0, 0.5), ctrl);
        Eq(launched.Single().OriginalString, mail, "편집한 주소만 열고 뒤의 조사는 제외");
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkAddress").Value, mail, "링크 편집창에는 메일 목적지 표시");
        Press(PhysicalKey.Escape);

        launched.Clear();
        foreach (string raw in new[] { "xmpp:team@example.org", "<xmpp:team@example.org>",
            "mailto:team@example.org?subject=hello", "<mailto:team@example.org?body=text>",
            "[메일](mailto:team@example.org?bcc=other@example.org)", "<mailto:team@example.org,other@example.org>" })
        {
            open(raw);
            window.MouseMove(At(0, 0.5), ctrl);
            Eq(surface.Cursor, "pointer", $"실행하지 않는 주소도 링크로 표시 {raw}");
            Click(At(0, 0.5), ctrl);
            Eq(launched.Count, 0, $"외부 앱 실행 차단 {raw}");
        }
        foreach (string raw in new[] { "<irc://team@example.org>", "<file:///tmp/notes.md>",
            "`team@example.org`", "~~~\nteam@example.org\n~~~" })
        {
            open(raw);
            window.MouseMove(At(7, 0.5), ctrl);
            Eq(surface.Cursor, "text", $"코드와 표시 전용 URI 안에서는 이메일 자동 링크 생략 {raw}");
            Click(At(7, 0.5), ctrl);
            Eq(launched.Count, 0, $"코드와 표시 전용 URI는 열지 않음 {raw}");
        }
        open(@"<https://example.org/a\*>");
        Click(At(surface.Length - 1, 0.8), ctrl);
        Eq(launched.Single().OriginalString, "https://example.org/a%5C*", "마지막 별표까지 클릭하고 역슬래시는 인코딩");

        launched.Clear();
        open("새 문단 https://example.org 자동링크");
        surface.Editor.ReplaceMatches(new(surface.Editor.Doc, "a"), "**굵게**");
        const string unusual = "https://ex**굵게**mple.org";
        for (int i = 0; i < 2; i++)
        {
            int index = surface.Editor.Doc.Text.IndexOf("굵게", StringComparison.Ordinal);
            window.MouseMove(At(index, 0.5), ctrl);
            Eq((surface.Cursor, window.Model.Message.EndsWith(unusual, StringComparison.Ordinal)), ("pointer", true),
                "저장 전후에 특수문자까지 전체 주소로 표시");
            Click(At(index, 0.5), ctrl);
            Eq(launched.Count, 0, "호스트의 기호 앞까지만 잘라 브라우저를 열지 않음");
            if (i == 0) open(Markdown.Write(surface.Editor.Doc));
        }
        open("**https://example.org/a&#169;**");
        surface.Editor.Move(0);
        window.TextInput("X");
        open(Markdown.Write(surface.Editor.Doc));
        Click(At(surface.Length - 2, 0.5), ctrl);
        Click(At(surface.Length - 1, 0.5), ctrl);
        Eq(launched.Single().OriginalString, "https://example.org/a&#169", "서식 앞을 편집해도 마지막 세미콜론만 주소에서 제외");

        launched.Clear();
        open("");
        foreach (char c in Tag) window.TextInput(c.ToString());
        int close = Tag.LastIndexOf('<');
        window.MouseMove(At(close - 1, 0.95), ctrl);
        Eq((surface.Cursor, window.Model.Message.EndsWith(TagAddress, StringComparison.Ordinal)),
            ("pointer", true), "화면의 역슬래시에도 같은 링크 범위와 주소 안내 적용");
        var wide = surface.GetTextBounds(close - 1, 1).Width;
        window.MouseMove(At(close, 0.1), ctrl);
        Eq(surface.Cursor, "text", "닫는 태그의 꺾쇠는 링크 범위 밖");
        Click(At(close - 1, 0.95), ctrl);
        Eq(launched.Count, 0, "열 수 없는 주소를 앞부분만 잘라 실행하지 않음");
        surface.Editor.Move(Tag.IndexOf('>'));
        window.TextInput(" ");
        Eq(surface.GetTextBounds(close, 1).Width < wide, true, "공백으로 주소가 끝나면 표시용 역슬래시도 사라짐");
        window.MouseMove(At(close, 0.5), ctrl);
        Eq(surface.Cursor, "text", "공백을 추가하면 한글은 링크에서 제외");
        Click(At(Tag.IndexOf('>') - 2, 0.9), ctrl);
        Eq(launched.Single(), new Uri("https://e.org"), "공백으로 분리한 주소 열기");
        launched.Clear();
        const string literal = "https://example.org/?a=1&copy;=2";
        open("연결");
        surface.Editor.Select(0, 2);
        Press(PhysicalKey.KeyK, ctrl);
        window.TextInput(literal);
        Press(PhysicalKey.Enter);
        string savedLink = Markdown.Write(surface.Editor.Doc);
        Eq(savedLink, "[연결](https://example.org/?a=1&amp;copy;=2)", "Ctrl+K에서 입력한 문자 참조 보호");
        open(savedLink);
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkAddress").Value, literal, "재열기 후 Ctrl+K에 입력한 원래 주소 표시");
        Press(PhysicalKey.Escape);
        Click(At(0, 0.5), ctrl);
        open($"[연결]({literal})");
        Click(At(0, 0.5), ctrl);
        Eq(launched.Select(uri => uri.OriginalString).SequenceEqual([literal, literal.Replace("&copy;", "©")]),
            true, "직접 입력한 주소와 기존 마크다운을 해석한 주소를 구분해 브라우저에 전달");
        launched.Clear();
        open(Titled);
        Click(At(0, 0.5), ctrl);
        Eq(launched.Single(), new Uri("https://example.org"), "제목이 있는 링크에서 주소만 브라우저에 전달");
        Press(PhysicalKey.KeyK, ctrl);
        Eq(window.Input("LinkAddress").Value, "https://example.org", "링크 편집란에 주소만 표시");
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.End);
        window.TextInput("!");
        Eq(Markdown.Write(surface.Editor.Doc), Titled + "!", "링크 뒤 입력 시 꺾쇠 중복 방지");
        open("[파일](<file:///tmp/local> '제목')");
        Click(At(0, 0.5), ctrl);
        Eq(launched.Count, 1, "제목이 있어도 file 스킴은 열지 않음");

        launched.Clear();
        open($"[가 [나]]({Address})");
        Click(At(0, 0.5), ctrl);
        Click(At(4, 0.5), ctrl);
        Eq(launched.SequenceEqual([new Uri(Address), new Uri(Address)]), true, "문구의 닫는 대괄호까지 링크");
        launched.Clear();
        open($"[밖 [안]({Address}) 뒤]({Other})");
        Click(At(1, 0.5), ctrl);
        Click(At(3, 0.5), ctrl);
        Click(At(5, 0.5), ctrl);
        Eq(launched.Single(), new Uri(Address), "중첩한 링크의 안쪽 글자만 클릭 가능");

        launched.Clear();
        foreach (string address in new[] { "./안내.md", "#설치-방법" })
        {
            open("안내");
            surface.Editor.Select(0, 2);
            Press(PhysicalKey.KeyK, ctrl);
            window.TextInput(address);
            Press(PhysicalKey.Enter);
            Eq(Markdown.Write(surface.Editor.Doc), $"[안내]({address})", "문서 링크도 주소 편집과 저장 지원");
        }

        string gap = string.Concat(Enumerable.Repeat("\n\n본문", 32));
        open("[설치 방법](#설치-방법) · [두 번째 예시](#예시-1) · [없음](#없는-제목)" +
            gap + "\n\n## 설치 방법\n\n## 예시\n\n## 예" + gap);
        var editor = surface.Editor;
        int heading = editor.Doc.Blocks.FindIndex(b => b.Kind == Kind.H2);
        int second = editor.Doc.Text.IndexOf("두 번째", StringComparison.Ordinal);
        int missing = editor.Doc.Text.IndexOf("없음", StringComparison.Ordinal);
        window.MouseMove(At(0, 0.5));
        Eq(window.Model.Message.Contains("+클릭으로 이동"), true, "앵커 이동 안내");
        Click(At(1, 0.9));
        Eq((editor.Caret, surface.ScrollOffset), (2, 0f), "일반 클릭은 링크 안에 캐럿만 이동");
        Click(At(0, 0.5), ctrl);
        Eq((surface.GetBlockBounds(heading).Top is >= 0 and < 32, window.Model.Dirty, editor.Caret),
            (true, false, 2), "목표 제목까지 스크롤하고 저장 상태와 캐럿 유지");

        editor.Move(editor.Doc.Start(heading + 2) + 1);
        window.TextInput("시");
        var draft = editor.Doc;
        surface.ScrollOffset = 0;
        Click(At(second, 0.5), ctrl);
        Eq(surface.GetBlockBounds(heading + 2).Top is >= 0 and < 32, true, "편집 중 생긴 두 번째 제목으로 이동");
        surface.ScrollOffset = 8;
        Click(At(missing, 0.5), ctrl);
        Eq((surface.ScrollOffset, window.Model.Message.Contains("제목을 찾을 수 없")), (8f, true), "없는 제목은 위치 유지와 안내");
        Eq((editor.Doc, window.Model.Dirty, launched.Count), (draft, true, 0), "이동 전후 원고와 수정 상태 유지, 브라우저 호출 없음");
        Press(PhysicalKey.KeyZ, ctrl);
        Eq((editor.Doc.Blocks[heading + 2].Text, window.Model.Dirty), ("예", false), "앵커 이동은 실행 취소 기록에 남지 않음");
        window.Model.LaunchUri = launch;
    }
}
