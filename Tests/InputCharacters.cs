using Oonmo;
using static Checks;

static class InputCharacters
{
    public static void Model()
    {
        const string bad = "\uFFFC\0\u0001\v\f\u001B\u007F\u0085\u009F";
        const string normal = "한\t글👩‍💻e\u0301";
        string cleaned = new('\uFFFD', bad.Length);
        string input = "앞" + bad + normal;
        string expected = "앞" + cleaned + normal;
        foreach (var insert in new Action<Editor>[]
        {
            e => e.Insert(input), e => e.Insert(input, false), e => e.Paste(input)
        })
        {
            var editor = Type("");
            insert(editor);
            Eq((editor.Doc.Text, editor.Caret), (expected, expected.Length), "입력·평문·마크다운 붙여넣기에서 문제 문자만 교체");
            Eq(Markdown.ReadFile(Markdown.Write(editor.Doc)).Text, expected, "대체 문자와 탭, 결합 문자 저장 후 재열기");
            Eq(new SearchResults(editor.Doc, "\uFFFD").Matches.Length, bad.Length, "대체 문자는 검색 가능");
            editor.Undo();
            Eq(editor.Doc.Text, "", "문자 교체와 입력을 한 번에 취소");
        }

        var ime = Type("");
        ime.Compose("한\uFFFC", 2, 2);
        Eq((ime.Doc.Text, ime.Caret), ("한\uFFFD", 2), "조합 중에도 이미지 없는 자리 표시자 교체");
        ime.FinishComposition();
        ime.Insert("1");
        Eq(ime.Doc.Text, "한\uFFFD1", "조합 확정 후 입력 위치 유지");

        var replace = new Editor(Markdown.ReadFile("**대상** 대상"));
        replace.ReplaceMatches(new(replace.Doc, "대상"), bad, 0);
        Eq(Markdown.Write(replace.Doc), "**" + cleaned + "** 대상", "한 곳 바꾸기에서 서식을 유지하며 교체");
        replace.Undo();
        replace.ReplaceMatches(new(replace.Doc, "대상"), bad);
        Eq(Markdown.Write(replace.Doc), "**" + cleaned + "** " + cleaned, "모두 바꾸기에서 교체");
        replace.Undo();
        Eq(Markdown.Write(replace.Doc), "**대상** 대상", "교체를 한 번에 취소");

        const string raw = "앞\uFFFC![그림](image.png)\0뒤";
        var file = new Editor(Markdown.ReadFile(raw));
        file.Move(file.Doc.Text.Length);
        file.Insert("!");
        Eq(Markdown.Write(file.Doc), raw + "!", "기존 문자의 옆을 편집해도 원문 유지");
        file.Select(0, file.Doc.Text.Length);
        var pasted = Type("");
        pasted.Paste(file.CopySelection());
        Eq(Markdown.Write(pasted.Doc), "앞\uFFFD![그림](image.png)\uFFFD뒤!", "내부 복사본의 실제 이미지만 보존");
        Eq(pasted.Current.Content.Images().Count(), 1, "복사한 그림 정보 유지");
        pasted.Undo();
        pasted.Paste("~~~\r\n" + bad + "\r\n~~~");
        Eq(Markdown.Write(pasted.Doc), "~~~\r\n" + cleaned + "\r\n~~~", "코드 원문을 파싱하기 전에 교체");

        var source = Type("");
        source.SetSourceMode(true);
        source.Paste("대상" + bad);
        source.ReplaceMatches(new(source.Doc, "대상"), bad);
        Eq(Markdown.Write(source.Doc), bad + bad, "소스 모드 붙여넣기와 바꾸기는 원문 유지");
    }
}
