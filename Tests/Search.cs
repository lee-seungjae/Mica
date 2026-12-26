using Oonmo;
using static Checks;

static class Search
{
    public static void Model()
    {
        const string source = "# **안녕**하세요\r\n\r\n__손대지 않은__  문단\r\n\r\n" +
            "1. 안녕하세요\r\n   - [x] [안녕하세요](https://hidden.test)\r\n\r\n" +
            "```cs\r\n안녕하세요\r\n```\r\n\r\n```mermaid\r\n안녕하세요\r\n```\r\n";
        var doc = Markdown.Read(source);
        var results = new SearchResults(doc, "안녕하세요");
        Eq(results.Matches.Length, 4, "서식 경계를 가로질러 표시되는 글자와 일반 코드만 검색");
        foreach (string query in new[] { "hidden", "https", "**", "#", "1.", "[x]", "cs", "", "요\n" })
            Eq(new SearchResults(doc, query).Matches.Length, 0, $"보이지 않는 원문과 줄 경계 제외 {query}");
        var editor = new Editor(doc);
        editor.Select(5, 0);
        int changes = 0;
        editor.Changed += () => changes++;
        Eq(editor.ReplaceMatches(results, "반갑습니다"), 4, "모든 결과를 한 번에 바꾸기");
        Eq(changes, 1, "바뀐 블록이 여러 개여도 알림은 한 번");
        string saved = Markdown.Write(editor.Doc);
        Eq(saved, source.Replace("**안녕**하세요", "반갑습니다").Replace("안녕하세요", "반갑습니다")
            .Replace("mermaid\r\n반갑습니다", "mermaid\r\n안녕하세요"), "제목과 하위 목록, 링크 주소, 코드 언어, CRLF 유지");
        Eq(Markdown.Read(saved).Text, editor.Doc.Text, "바꾼 문서 저장 후 재열기");
        Eq(editor.ReplaceMatches(results, "과거"), 0, "문서가 바뀐 뒤에는 오래된 검색 위치를 쓰지 않음");
        editor.Undo();
        Eq((editor.Doc, editor.Anchor, editor.Caret), (doc, 5, 0), "한 번에 원문과 역방향 선택 복원");
        Eq(editor.CanUndo, false, "모두 바꾸기의 실행 취소 단위");
        editor.Redo();
        Eq(Markdown.Write(editor.Doc), saved, "모두 바꾸기 다시 실행");

        var words = Markdown.Read("한글 한글1 앞한글 한글_끝 (한글) Oonmo oonmo OONMO ooNmo2");
        Eq(new SearchResults(words, "한글", wholeWord: true).Matches.Length, 2, "한글, 숫자, 밑줄의 단어 경계");
        Eq(new SearchResults(words, "oonmo").Matches.Length, 4, "기본은 대소문자 구분 없이 부분 검색");
        Eq(new SearchResults(words, "oonmo", true, true).Matches.Length, 1, "대소문자 구분과 단어 단위 조합");
        var emoji = Markdown.Read("👩‍💻 👩 e\u0301 e");
        Eq(new SearchResults(emoji, "👩").Matches.Length, 1, "결합된 이모지의 일부 제외");
        Eq(new SearchResults(emoji, "e").Matches.Length, 1, "결합 글자의 일부 제외");
        Eq(new SearchResults(emoji, "👩‍💻").Matches.Single().End, "👩‍💻".Length, "결합된 이모지의 UTF-16 위치");

        var inline = new Editor(Markdown.Read("**abc** abc [abc](https://a.test) `abc`"));
        var hits = new SearchResults(inline.Doc, "abc");
        Eq(inline.ReplaceMatches(hits, "abc"), 0, "같은 글자로 바꾸면 기존 서식 유지");
        Eq(inline.CanUndo, false, "바뀐 곳이 없으면 실행 취소 기록을 남기지 않음");
        Eq(inline.ReplaceMatches(hits, "abcd"), 4, "바꾼 글자 안에 검색어가 있어도 한 번씩 처리");
        Eq(Markdown.Write(inline.Doc), "**abcd** abcd [abcd](https://a.test) `abcd`", "각 위치의 굵기, 링크와 인라인 코드 유지");
        inline.Undo();
        Eq(inline.ReplaceMatches(hits, "", 1), 1, "빈 문자열로 한 곳 삭제");
        Eq(inline.Doc.Text, "abc  abc abc", "선택한 한 곳만 삭제");
        inline.Undo();
        inline.ReplaceMatches(hits, "**내용**", 1);
        Eq(Markdown.Read(Markdown.Write(inline.Doc)).Text, "abc **내용** abc abc", "바꿀 내용은 마크다운 단축 문법을 적용하지 않음");
        var overlap = new Editor(Markdown.Read("aaaaa"));
        Eq(overlap.ReplaceMatches(new(overlap.Doc, "aa"), "b"), 2, "겹치지 않는 결과만 치환");
        Eq(overlap.Doc.Text, "bba", "같은 블록의 길이가 줄어도 위치는 원본 기준");
        overlap.Compose("ㅎ", 1, 1);
        Eq(overlap.ReplaceMatches(new(overlap.Doc, "b"), ""), 0, "한글 조합 중 바꾸기 차단");

        var lines = new Editor(Markdown.Read("원본 첫 줄\r\n__유지__  \n원본 끝 줄"));
        lines.ReplaceMatches(new(lines.Doc, "원본"), "수정한");
        Eq(Markdown.Write(lines.Doc), "수정한 첫 줄\r\n__유지__  \n수정한 끝 줄", "치환 사이의 원문 줄과 개행 보존");
        Eq(Markdown.Read(Markdown.Write(lines.Doc)).Text, lines.Doc.Text, "치환 사이의 원문 줄 재열기");
        var join = new Editor(Markdown.Read("첫 줄\n두 번째 줄\n끝"));
        join.ReplaceMatches(new(join.Doc, "줄 두"), "문장과 두");
        Eq(Markdown.Write(join.Doc), "첫 문장과 두 번째 줄\n끝", "화면에 공백으로 보이는 줄 경계도 검색");
    }

    public static void Window(MainWindow window, Action<string> open, Action<PhysicalKey, KeyModifiers> key,
        KeyModifiers ctrl)
    {
        var surface = window.Surface;
        void Press(PhysicalKey k, KeyModifiers modifiers = KeyModifiers.None)
        {
            key(k, modifiers);
            PumpUi();
        }
        void Click(Element control)
        {
            PumpUi();
            var point = Center(control);
            window.MouseMove(point);
            window.MouseDown(point);
            window.MouseUp(point);
            PumpUi();
        }
        open("**첫**날 첫날 첫날에");
        var editor = surface.Editor;
        window.Model.Search.Query = "";
        Press(PhysicalKey.F3);
        Eq(window.Input("QueryBox").IsFocused, true, "검색어가 없으면 F3으로 찾기 열기");
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.KeyF, ctrl);
        Eq(window.Input("QueryBox").IsFocused, true, "첫 Ctrl+F 직후 입력 포커스");
        window.TextInput("첫날");
        Eq(editor.Doc.Text, "첫날 첫날 첫날에", "검색어를 입력해도 본문은 그대로");
        Eq(window.Get("Counter").TextContent, "1 / 3", "첫 검색 결과 위치 표시");
        Eq(editor.SelectedText, "첫날", "굵기 경계의 검색 결과 선택");
        window.TextInput("밤");
        Eq((window.Get("Counter").TextContent, editor.HasSelection), ("결과 없음", false), "검색 결과가 사라지면 이전 강조도 지움");
        Press(PhysicalKey.Backspace);
        Eq(window.Get("Counter").TextContent, "1 / 3", "일치하는 검색어로 돌아오면 첫 결과 복원");
        Press(PhysicalKey.Enter);
        Eq(editor.Start, 3, "Enter로 다음 검색 결과");
        Press(PhysicalKey.Enter, KeyModifiers.Shift);
        Eq(editor.Start, 0, "Shift+Enter로 이전 검색 결과");
        Press(PhysicalKey.Enter, KeyModifiers.Shift);
        Eq(editor.Start, 6, "첫 결과에서 이전은 마지막으로 순환");
        Press(PhysicalKey.Enter);
        Eq(editor.Start, 0, "마지막 결과에서 다음은 첫 결과로 순환");
        Press(PhysicalKey.F3, KeyModifiers.Shift);
        Eq((editor.Start, window.Input("QueryBox").IsFocused), (6, true), "검색창에서 Shift+F3으로 이전 결과");
        Press(PhysicalKey.Escape);
        Press(PhysicalKey.F3);
        Eq((editor.Start, window.Visible("FindBar")), (0, false), "검색창을 닫아도 F3으로 다음 결과");
        Press(PhysicalKey.F3, KeyModifiers.Shift);
        Eq(editor.Start, 6, "본문에서 Shift+F3으로 이전 결과");
        Press(PhysicalKey.F3);
        Press(PhysicalKey.KeyF, ctrl);
        Eq((window.Model.Dirty, editor.CanUndo), (false, false), "검색과 이동은 문서 변경에서 제외");
        Click(window.Get("WordButton"));
        Eq(window.Get("Counter").TextContent, "1 / 2", "단어 단위 버튼으로 즉시 갱신");
        Press(PhysicalKey.KeyH, ctrl);
        Eq((window.Visible("ReplacementBox"), window.Input("QueryBox").IsFocused), (true, true), "검색창에서 Ctrl+H");
        Press(PhysicalKey.Tab);
        Eq(window.Input("ReplacementBox").IsFocused, true, "Tab으로 바꿀 내용 입력");
        window.TextInput("다음");
        Press(PhysicalKey.F3);
        Eq((editor.Start, editor.Doc.Text), (3, "첫날 첫날 첫날에"), "바꾸기 입력란에서 F3은 이동만 수행");
        Press(PhysicalKey.F3, KeyModifiers.Shift);
        Press(PhysicalKey.Enter);
        Eq(editor.Doc.Text, "다음 첫날 첫날에", "바꿀 내용에서 Enter로 한 곳 바꾸기");
        Eq((editor.Start, editor.End), (3, 5), "한 곳 바꾼 뒤 다음 결과 선택");
        Click(window.Get("ReplaceAllButton"));
        Eq(editor.Doc.Text, "다음 다음 첫날에", "모두 바꾸기도 검색 옵션 반영");
        Eq((window.Get("Counter").TextContent, !window.Get("ReplaceAllButton").IsDisabled), ("결과 없음", false), "모두 바꾼 뒤 버튼과 카운터 갱신");
        Press(PhysicalKey.KeyZ, ctrl);
        Eq(editor.Doc.Text, "다음 첫날 첫날에", "모두 바꾼 직후 Ctrl+Z");
        Eq(window.Get("Counter").TextContent, "1 / 1", "실행 취소 뒤 열린 검색 결과 갱신");
        Press(PhysicalKey.Escape);
        Eq((window.Visible("FindBar"), surface.IsFocused), (false, true), "Esc로 창을 닫고 본문으로 복귀");
        editor.Select(2, 0);
        Click(window.Get("SearchButton"));
        Eq(window.Input("QueryBox").SelectedText, "다음", "돋보기로 열 때 본문 선택 내용을 검색어로 사용");
        Click(window.Get("WordButton"));
        Click(window.Get("CloseButton"));
        Eq(surface.IsFocused, true, "닫기 버튼을 누르면 본문으로 복귀");

        open("OoNmO oonmo\n\n" + string.Concat(Enumerable.Repeat("여행 기록\n\n", 40)) + "oonmo");
        Press(PhysicalKey.KeyF, ctrl);
        window.TextInput("oonmo");
        Click(window.Get("CaseButton"));
        Eq((window.Get("Counter").TextContent, surface.Editor.SelectedText, window.Model.Search.CanReplace),
            ("2개", "OoNmO", false), "대소문자 구분 후 일치하지 않는 선택은 유지하고 바꾸기 해제");
        Click(window.Get("NextButton"));
        Eq(window.Get("Counter").TextContent, "1 / 2", "현재 선택 뒤에서 다음 일치 항목 찾기");
        Click(window.Get("NextButton"));
        Eq(surface.ScrollOffset > 0, true, "화면 밖의 결과로 스크롤");
        int at = surface.Editor.Doc.Start(39);
        var point = ToWindow(surface, surface.GetTextBounds(at).Center);
        window.MouseDown(point);
        window.MouseUp(point);
        PumpUi();
        int caret = surface.Editor.Caret;
        var scroll = surface.ScrollOffset;
        Eq(caret >= at && !surface.Editor.HasSelection, true, "본문 클릭으로 검색 결과 밖에 커서 놓기");
        Click(window.Get("WordButton"));
        Eq((surface.Editor.Caret, surface.Editor.HasSelection, surface.ScrollOffset), (caret, false, scroll),
            "단어 단위 변경 후 본문 클릭 위치와 스크롤 유지");
        surface.Editor.Select(at + 2, at);
        Click(window.Get("WordButton"));
        Eq((surface.Editor.Anchor, surface.Editor.Caret, surface.ScrollOffset), (at + 2, at, scroll),
            "옵션을 되돌려도 역방향 선택과 스크롤 유지");
        Click(window.Get("PreviousButton"));
        var first = ToWindow(surface, surface.GetTextBounds(surface.Editor.Start).TopLeft);
        Eq(first.Y >= window.Get("FindBar").GetBoundingClientRect().Bottom, true, "검색창 아래에 첫 결과 표시");
        Click(window.Get("CaseButton"));
        window.Model.Blank();
        Eq(window.Visible("FindBar"), false, "다른 문서로 전환하면 검색 결과 닫기");
        surface.Editor.Compose("한", 1, 1);
        Press(PhysicalKey.KeyF, ctrl);
        Eq((window.Visible("FindBar"), surface.Editor.Composition != null), (false, true), "한글 조합 중에는 검색창으로 포커스를 옮기지 않음");
        surface.Editor.Insert("한");
        surface.Editor.Insert("1");
        Eq(surface.Editor.Doc.Text, "한1", "조합 후 이어지는 숫자 보존");

        open("# 바다\n\n바다와 **바다**");
        surface.Editor.Select(0, 2);
        Press(PhysicalKey.KeyH, ctrl);
        Eq((window.Input("QueryBox").SelectedText, window.Get("Counter").TextContent), ("바다", "1 / 3"), "선택한 내용으로 바꾸기 열기");
        Press(PhysicalKey.Tab);
        Press(PhysicalKey.KeyA, ctrl);
        window.TextInput("바닷가");
        Click(window.Get("ReplaceAllButton"));
        Eq(Markdown.Write(surface.Editor.Doc), "# 바닷가\n\n바닷가와 **바닷가**", "길이가 바뀌는 여러 영역을 모두 바꾸기");
        Press(PhysicalKey.KeyZ, ctrl);
        Eq((surface.Editor.Doc.Text, window.Model.Dirty), ("바다\n바다와 바다", false), "다중 치환 한 번에 취소 후 저장 상태 복원");
        Press(PhysicalKey.KeyY, ctrl);
        Eq(surface.Editor.Doc.Text, "바닷가\n바닷가와 바닷가", "검색창이 열린 채로 모두 바꾸기 다시 실행");
        Press(PhysicalKey.Escape);
    }
}
