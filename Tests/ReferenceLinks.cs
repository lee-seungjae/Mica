using System.IO.Compression;
using Oonmo;
using static Checks;

static class ReferenceLinks
{
    public static void Run()
    {
        const string defs = "\r\n\r\n[문서]: guide.md \"도움말\"\r\n[문서]: ignored.md\r\n[미사용]: old.md\r\n";
        const string line = "[안내][문서]와 [설명][문서]";
        var e = new Editor(Markdown.ReadFile(line + defs));
        Eq(e.Doc.Text, "안내와 설명", "참조 문법과 정의는 편집 글자에서 제외");
        Eq(e.Current.Content.Styles[0].Link, "guide.md", "첫 유효 정의가 우선");
        e.Move(1);
        e.SetLink("new.md");
        Eq(Markdown.Write(e.Doc), "[안내](new.md \"도움말\")와 [설명][문서]" + defs, "주소를 바꾼 링크만 인라인으로 전환");
        e.Undo();
        e.Move(e.Doc.Text.Length);
        e.Insert("입니다", false);
        Eq(Markdown.Write(e.Doc), line + "입니다" + defs, "같은 문단의 주변 글자를 편집해도 두 참조 모두 보존");
        e.Move(1);
        e.Insert("전", false);
        Eq(Markdown.Write(e.Doc), "[안전내](guide.md \"도움말\")와 [설명][문서]입니다" + defs, "문구를 수정한 링크의 주소와 제목 유지");
        e.Undo();
        e.ReplaceMatches(new SearchResults(e.Doc, "설명"), "본문");
        Eq(Markdown.Write(e.Doc), "[안내][문서]와 [본문](guide.md \"도움말\")입니다" + defs, "찾기 바꾸기도 해당 참조만 전환");
        e.Undo();
        e.Select(0, e.Doc.Text.Length);
        e.Delete(true);
        Eq(Markdown.Write(e.Doc), defs, "참조를 모두 지워도 정의를 버리지 않음");
        e.Undo();
        e.Select(0, 2);
        var clip = e.CopySelection();
        Eq(Markdown.Write(clip), "[안내](guide.md \"도움말\")", "복사본의 링크는 원래 문서에서 독립");
        var other = new Editor(Markdown.ReadFile("옆 [문서]\n\n[문서]: other.md"));
        other.Move(0);
        other.Paste(clip);
        Eq(Markdown.ReadFile(Markdown.Write(other.Doc)).Blocks[0].Content.Styles[0].Link, "guide.md", "붙여넣은 링크가 다른 문서의 정의와 충돌하지 않음");

        const string picture = "![**도표**][그림] 옆 ![그림][]";
        const string target = "\n\n[그림]: <a b.png> '제목'";
        var image = new Editor(Markdown.ReadFile(picture + target));
        Eq(image.Doc.PlainText, "도표 옆 그림", "이미지 대체 텍스트와 축약형");
        image.Move(image.Doc.Text.Length);
        image.Insert("!", false);
        Eq(Markdown.Write(image.Doc), picture + "!" + target, "이미지 설명의 원문 서식 유지");
        image.Select(0, 1);
        image.EditImage(image.SelectedImage! with { Alt = "바뀜" });
        Eq(Markdown.Write(image.Doc), "![바뀜](<a b.png> '제목') 옆 ![그림][]!" + target, "바뀐 그림만 인라인으로 전환");
        image.Undo();
        image.EditImage(image.SelectedImage! with { Width = 72 });
        Eq(Markdown.Write(image.Doc).Contains("width=\"72\" title=\"제목\"> 옆 ![그림][]!" + target), true, "크기 변경 시 해당 그림만 너비 있는 태그로 전환");
        image.Undo();
        var copy = image.CopySelection();
        Eq(Markdown.Write(copy), "![도표](<a b.png> '제목')", "참조형 이미지의 독립 복사");
        var doc = Markdown.ReadFile(picture + target);
        var block = doc.Blocks[0];
        var moved = block.WithImage(0, block.Content.Styles[0].Image! with { Target = "B.assets/p.png" });
        var updated = Markdown.WithImagePaths(doc, doc.Blocks.SetItem(0, moved));
        Eq(Markdown.Write(updated), "![도표](<B.assets/p.png> '제목') 옆 ![그림][]" + target, "다른 이름으로 저장할 때 공유 정의 보호");

        const string mixed = "[앞]: first\n\n[가 **나**][앞] ![그림][뒤]\n\n[뒤]: chart.png\n\n끝";
        var saved = new Editor(Markdown.ReadFile(mixed));
        saved.Move(saved.Doc.Text.Length);
        saved.Insert("!", false);
        Eq(Markdown.Write(saved.Doc), mixed + "!", "정의의 원래 위치 보존");
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, saved.Doc);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var recovered = new Editor(RecoveryFormat.Read(archive));
        recovered.Move(0);
        recovered.Insert("앞 ", false);
        Eq(Markdown.Write(recovered.Doc), mixed.Replace("[가", "앞 [가") + "!", "복구 후에도 여러 서식과 그림의 원문 유지");
        recovered.SetSourceMode(true);
        Eq(recovered.Doc.Text, Markdown.Write(recovered.BodyDocument), "소스 모드에 원문과 정의 표시");

        foreach (string raw in new[] {
            "[링크][Foo  bar]\n\n[foo\tBAR]: /uri",
            "[Foo][]\n\n> [foo]: /uri",
            "[Foo]\n\n- [foo]: /uri",
            "[foo]\n\n[foo]:\n  /uri\n  '여러 줄\n제목'",
            "[foo]\n\n    [foo]: 코드\n\n[foo]: /uri",
            "[foo]\n\n~~~\n[foo]: 코드\n~~~\n\n[foo]: /uri",
            "[foo]\n\n문장\n[foo]: 문단\n\n[foo]: /uri",
            "[ẞ]\n\n[SS]: /uri",
            "[foo]\n\n[foo]: /uri\n[foo]: second"
        })
        {
            var editor = new Editor(Markdown.ReadFile(raw + "\n\n끝"));
            Eq(editor.Doc.Blocks[0].Content.Styles[0].Link, "/uri", "문서 범위의 참조 해석 " + raw);
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!", false);
            Eq(Markdown.Write(editor.Doc), raw + "\n\n끝!", "다른 블록 편집 후 원문 유지 " + raw);
        }
        foreach (string raw in new[] {
            "> [a][id]\n> \n> [id]: /u",
            "- [id]: /u\n  - [a][id]\n- 다음",
            "[id]: /u\n\n[첫 줄\n둘째 줄][id]",
            "[id]: /u\n\n[![그림][id]][id]",
            "[id]: /u\n\n<kbd>[id]</kbd>"
        })
        {
            var editor = new Editor(Markdown.ReadFile(raw + "\n\n마지막"));
            editor.Move(editor.Doc.Text.Length);
            editor.Insert("!", false);
            Eq(Markdown.Write(editor.Doc), raw + "\n\n마지막!", "중첩 블록의 원래 경계 유지 " + raw);
            editor.Move(editor.Doc.Blocks[0].Length);
            editor.Insert("!", false);
            Eq(Markdown.ReadFile(Markdown.Write(editor.Doc)).Text, editor.Doc.Text, "편집 후 중첩 참조 유지 " + raw);
        }

        var pair = new Editor(Markdown.ReadFile("[가] [나]\n\n[가]: a\n[나]: b"));
        pair.Select(1, 2);
        pair.Delete(true);
        Eq(Markdown.Write(pair.Doc), "[가][][나]\n\n[가]: a\n[나]: b", "단축형이 맞닿아도 하나의 참조로 합쳐지지 않음");
        var caret = new Editor(Markdown.ReadFile("[가]: a\n\n[가] ![그림][가] 뒤"));
        caret.Move(0);
        caret.SetSourceMode(true);
        Eq(caret.Caret, caret.Doc.Text.IndexOf("\n\n", StringComparison.Ordinal) + 3, "소스의 정의가 아닌 문구로 이동");
        caret.SetSourceMode(false);
        caret.Move(2);
        caret.SetSourceMode(true);
        Eq(caret.Caret, caret.Doc.Text.IndexOf("![", StringComparison.Ordinal), "참조형 그림의 소스 위치");
        var modes = new Editor(Markdown.ReadFile("[가][r] ![그림][r]\n\n[r]: a"));
        modes.SetSourceMode(true);
        modes.Select(modes.Doc.Text.Length - 1, modes.Doc.Text.Length);
        modes.Insert("b", false);
        modes.SetSourceMode(false);
        Eq(modes.Current.Content.Styles[0].Link, "b", "소스 모드에서 정의를 수정하면 링크에 반영");
        Eq(modes.Current.Content.Images().Single().Image.Target, "b", "소스 모드에서 정의를 수정하면 그림에도 반영");
        Eq(Markdown.ReadFile("본문[^1]\n\n[^1]: 설명").Text, "본문[^1]\n[^1]: 설명", "각주를 참조 링크로 읽지 않음");
        Eq(Markdown.ReadFile("[없음][정의]").Text, "[없음][정의]", "정의가 없으면 일반 글자");
        Eq(Markdown.ReadFile("[foo](url)\n\n[foo]: /uri").Blocks[0].Content.Styles[0].Link, "url", "직접 쓴 링크 우선");
        var only = new Editor(Markdown.ReadFile("[foo]: /uri"));
        Eq(only.Doc.Text, "", "정의만 있는 문서에도 빈 편집 위치 제공");
        only.Insert("내용", false);
        Eq(Markdown.Write(only.Doc), "[foo]: /uri\n내용", "본문을 시작해도 정의를 지우지 않음");
        var table = Markdown.ReadFile("| [가][a] | ![나][a] |\n| --- | --- |\n\n[a]: a.png");
        Eq(table.Blocks[0].Content.Styles[0].Link, "a.png", "표 안에서 링크 해석");
        Eq(table.Blocks[1].Content.OnlyImage?.Target, "a.png", "표 안에서 이미지 해석");
    }
}
