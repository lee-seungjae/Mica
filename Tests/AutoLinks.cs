using System.IO.Compression;
using Oonmo;
using static Checks;

static class AutoLinks
{
    // GFM 0.29-gfm §6.1, §6.3, §6.8, §6.9 및 GitHub Markdown API의 표시 범위
    // https://github.github.com/gfm/ (CC BY-SA 4.0)
    public static void Model()
    {
        // 316, 605–610, 612–614. 표시 글자와 실행할 주소, 저장할 원문을 구별한다.
        foreach (var (label, destination) in new (string, string?)[]
        {
            (@"http://example.com?find=\*", "http://example.com?find=%5C*"),
            (@"https://example.org/a\*", "https://example.org/a%5C*"),
            (@"http://example.com/\[\", "http://example.com/%5C[%5C"),
            ("irc://foo.bar:2233/baz", null), ("irc://user@example.org/path", null),
            ("MAILTO:FOO@BAR.BAZ", "MAILTO:FOO@BAR.BAZ"), ("a+b+c:d", null),
            ("made-up-scheme://foo,bar", null), ("http://../", "http://../"),
            ("localhost:5001/foo", null), ("file:///tmp/test", null),
            ("foo@bar.example.com", "mailto:foo@bar.example.com"),
            ("foo+special@Bar.baz-bar0.com", "mailto:foo+special@Bar.baz-bar0.com"),
            ("team@local", "mailto:team@local"), ("xmpp:team@example.org", "xmpp:team@example.org")
        })
        {
            string raw = "<" + label + ">";
            var paste = Type("");
            paste.Paste(raw);
            foreach (var editor in new[] { new Editor(Markdown.ReadFile(raw)), Type(raw), paste })
            {
                Eq(editor.Doc.Text, label, $"꺾쇠 안의 주소만 표시 {raw}");
                Eq(editor.CurrentLink, destination, $"꺾쇠 주소의 목적지 {raw}");
                editor.Move(label.Length);
                editor.Insert("입니다", false);
                string saved = Markdown.Write(editor.Doc);
                Eq(saved, raw + "입니다", $"편집 뒤에도 꺾쇠와 기호 보존 {raw}");
                var block = Markdown.ReadFile(saved).Blocks.Single();
                Eq(block.Text, label + "입니다", $"재열기 후 글자 {raw}");
                Eq(block.Content.Styles.Take(label.Length).All(s => s.Link == destination), true,
                    $"재열기 후 주소 전체의 표시 범위 {raw}");
                Eq(block.Content.Styles[label.Length].Link, null, "조사는 링크에서 제외");
            }
        }

        // 355, 356. 먼저 열린 구간이 안쪽 기호를 소비한다.
        const string tickUrl = "http://foo.bar.`baz";
        var code = Markdown.ReadFile("`<http://foo.bar.`baz>").Blocks.Single();
        Eq(code.Text, "<http://foo.bar.baz>", "코드부터 시작하면 꺾쇠 유지");
        Eq(code.Content.Styles[0].Has(Mark.Code), true, "백틱이 먼저 열리면 코드");
        Eq(code.Content.Styles[^1].Has(Mark.Code), false, "닫는 백틱 뒤에는 코드 해제");
        string adjacent = $"<{tickUrl}>`";
        foreach (var editor in new[] { new Editor(Markdown.ReadFile(adjacent)), Type(adjacent) })
        {
            Eq(editor.Doc.Text, tickUrl + "`", "주소 안의 백틱은 코드 시작 기호로 쓰지 않음");
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!");
            var block = Markdown.ReadFile(Markdown.Write(editor.Doc)).Blocks.Single();
            Eq(block.Text, tickUrl + "`!", "편집 후 백틱을 포함한 주소 유지");
            Eq(block.Content.Styles[tickUrl.Length - 1].Link, tickUrl, "백틱 뒤까지 주소에 포함");
            Eq(block.Content.Styles[tickUrl.Length].Link, null, "꺾쇠 바깥 백틱은 제외");
        }
        var consecutive = Type($"<{tickUrl}> <team@example.org>");
        Eq(consecutive.CurrentLink, "mailto:team@example.org", "이전 주소 속 백틱은 다음 주소 입력에 영향 없음");
        var literal = Type("`<team@example.org>`");
        Eq((literal.Doc.Text, literal.CurrentLink), ("<team@example.org>", null), "코드를 입력할 때 이메일 변환 제외");

        foreach (string raw in new[] { "<m:abc>", "<foo.bar>", "<a@-host.org>", "<a@b_.c>",
            "<http://a b>", "<ab:a\tb>", $"<{new string('s', 33)}:x>" })
            Eq(Markdown.ReadFile(raw).Text, raw, $"잘못된 주소의 꺾쇠 유지 {raw}");

        var edited = new Editor(Markdown.ReadFile("<team@example.org> <irc://example.org>"));
        edited.Move(4);
        edited.Insert("+dev", false);
        Eq(edited.CurrentLink, "mailto:team+dev@example.org", "편집한 이메일로 목적지 갱신");
        edited.ReplaceMatches(new(edited.Doc, "example.org"), "new.org");
        Eq(Markdown.Write(edited.Doc), "<team+dev@new.org> <irc://new.org>", "주소 치환 후 꺾쇠 유지");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, edited.Doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var recovered = new Editor(RecoveryFormat.Read(archive));
        recovered.Move(0);
        recovered.Insert("앞", false);
        Eq(Markdown.Write(recovered.Doc), "앞<team+dev@new.org> <irc://new.org>", "복구 뒤 표시 전용 주소와 이메일 보존");

        var invalid = new Editor(Markdown.ReadFile("<team@example.org>"));
        invalid.Select(4, 5);
        invalid.Delete(false);
        Eq(invalid.CurrentLink, null, "이메일 기호를 삭제하면 이전 주소로 실행하지 않음");
        invalid.Undo();
        Eq(invalid.CurrentLink, "mailto:team@example.org", "삭제 취소 후 원래 이메일 주소 복원");

        Plain();
        LaunchPolicy();
    }

    private static void Plain()
    {
        // 611, 617, 620, 630–635. 텍스트가 표시된 뒤의 확장 자동 링크 범위.
        foreach (var (text, label, address) in new (string, string, string)[]
        {
            ("<http://foo.bar/baz bim>", "http://foo.bar/baz", "http://foo.bar/baz"),
            ("< http://foo.bar >", "http://foo.bar", "http://foo.bar"),
            ("http://example.com", "http://example.com", "http://example.com"),
            ("https://localhost", "https://localhost", "https://localhost"),
            ("문의 team@example.org입니다", "team@example.org", "mailto:team@example.org"),
            ("foo@bar.baz", "foo@bar.baz", "mailto:foo@bar.baz"),
            ("hello@mail+xyz.example 또는 hello+xyz@mail.example", "hello+xyz@mail.example", "mailto:hello+xyz@mail.example"),
            ("a.b-c_d@a.b.", "a.b-c_d@a.b", "mailto:a.b-c_d@a.b"),
            ("mailto:a.b-c_d@a.b/", "mailto:a.b-c_d@a.b", "mailto:a.b-c_d@a.b"),
            ("xmpp:foo@bar.baz.", "xmpp:foo@bar.baz", "xmpp:foo@bar.baz"),
            ("xmpp:foo@bar.baz/txt", "xmpp:foo@bar.baz/txt", "xmpp:foo@bar.baz/txt"),
            ("xmpp:foo@bar.baz/txt@bin", "txt@bin", "xmpp:foo@bar.baz/txt@bin"),
            ("xmpp:foo@bar.baz/txt@bin.com", "txt@bin.com", "xmpp:foo@bar.baz/txt@bin.com"),
            ("xmpp:foo@bar.baz/txt/bin", "xmpp:foo@bar.baz/txt/bin", "xmpp:foo@bar.baz/txt/bin")
        })
        {
            var editor = new Editor(Markdown.ReadFile(text));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert(" 끝", false);
            var again = Markdown.ReadFile(Markdown.Write(editor.Doc));
            Eq(again.Text, text + " 끝", $"평문 주소와 문장 기호 유지 {text}");
            var url = PlainUrl.Find(again.Text, 0, again.Text.Length).Single();
            Eq((again.Text[url.Start..url.End], url.Address), (label, address), $"평문 주소와 표시 범위 {text}");
        }
        foreach (string raw in new[] { "foo@bar", "a.b-c_d@a.b-", "a.b-c_d@a.b_", "hello@mail+xyz.example",
            "mailto:a.b-c_d@a.b-", "mailto:a.b-c_d@a.b_", "a@.b.c", "a@b..c", "mailto:foo%3Fbar@x.org" })
            Eq(PlainUrl.Find(raw, 0, raw.Length).Any(), false, $"평문 이메일로 인식하지 않는 주소 {raw}");
        const string split = "team@example.org";
        Eq(PlainUrl.Find(split, 1, split.Length).Any(), false, "서식으로 잘린 수신자 이름 일부를 링크로 만들지 않음");
        Eq(PlainUrl.Find(split, 0, split.Length - 1).Any(), false, "서식으로 잘린 도메인 일부를 링크로 만들지 않음");
    }

    private static void LaunchPolicy()
    {
        Eq(LinkAddress.Parse(Markdown.Parse(@"<https://example.org\@other.org>").Styles[0].Link!), null,
            "호스트에 역슬래시가 섞인 주소는 실행하지 않음");
        foreach (string raw in new[] { "mailto:foo@bar.baz", "MAILTO:team+dev@Example.org", "mailto:a.b-c_d@a.b" })
            Eq(LinkAddress.Parse(raw)?.Mail?.OriginalString, raw, $"수신자 한 명에게 메일 쓰기 {raw}");
        foreach (string raw in new[] { "xmpp:user@example.org", "irc://example.org", "mailto:",
            "mailto:a@b.c?subject=hi", "mailto:a@b.c?body=hi", "mailto:a@b.c?bcc=c@d.e",
            "mailto:a@b.c,c@d.e", "mailto:a@b.c;c@d.e", "mailto:a%0d%0abcc@b.c", "mailto:a@b.c\n",
            "mailto:a%3Fb@b.c", "mailto:a@b.c#part", "mailto://a@b.c", "mailto:a..b@c.d" })
            Eq(LinkAddress.Parse(raw), null, $"외부 실행 차단 {raw}");
    }
}
