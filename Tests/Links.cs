using Mica;
using static Checks;

static class Links
{
    private const string Address = "https://example.org/jeju";
    private const string Other = "https://example.net/여행_(제주)?a=1&b=2";

    public static void Model()
    {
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

        open(header + "| " + new string('m', 60) + $" | [연결]({Address}) |");
        first = surface.Editor.Doc.Start(3);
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
        hidden = At(surface.Editor.Doc.Start(2) + 1, 0.5);
        Eq(hidden.X is > 0 and < 32, true, "왼쪽 여백에 가려진 링크 위치");
        Click(hidden, ctrl);
        Eq((launched.Count, surface.Editor.Row), (7, 3), "왼쪽 여백을 눌러도 링크를 열거나 숨겨진 열로 이동하지 않음");
        window.Resize(originalWidth);
        window.Model.LaunchUri = launch;
    }
}
