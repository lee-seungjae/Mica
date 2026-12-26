using Oonmo;
using static Checks;

internal static class SlashMenuTests
{
    internal static void Window()
    {
        var w = new MainWindow(new RemoteImageSource());
        var model = w.Model;
        var files = new TestDialogs();
        model.Dialogs = files;
        w.Show();
        Editor Open(string text = "")
        {
            files.NextOpen = new MemoryFile("회의록.md", text);
            model.LoadFixture();
            w.Surface.Focus();
            PumpUi();
            return model.Editor;
        }
        void Key(PhysicalKey key)
        {
            w.KeyDown(key);
            w.KeyUp(key);
        }
        bool Visible() => w.Visible("SlashMenu");

        var editor = Open("**회의록**");
        var before = editor.Doc;
        w.TextInput("/");
        Eq((Visible(), w.Surface.IsFocused), (true, true), "메뉴가 열려도 본문에서 계속 입력");
        Eq(w.Get("SlashH2").TextContent.Contains("##"), true, "메뉴에 마크다운 단축키 표시");
        w.Ime.Compose("ㅈ", 1);
        w.Ime.Compose("제", 1);
        Key(PhysicalKey.Enter);
        Eq((Visible(), editor.Current.Kind), (true, Kind.Body), "한글 조합 중 Enter로 블록 선택 방지");
        w.Ime.CommitComposition("제");
        w.Ime.Compose("모", 1);
        Eq(Visible(), true, "조합 중인 ‘제모’에 검색 결과가 없어도 메뉴 유지");
        w.Ime.Compose("목", 1);
        w.Ime.CommitComposition("목");
        Eq((w.Visible("SlashH6"), w.Visible("SlashTable")), (true, false), "한글 검색으로 제목만 표시");
        Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Enter);
        Eq(Markdown.Write(editor.Doc), "## **회의록**", "검색어 뒤 기존 글자와 서식을 보존하며 제목 변환");
        Eq((Visible(), editor.Caret), (false, 0), "변환한 문단 맨 앞에 캐럿 유지");
        model.Undo();
        Eq((editor.Doc, editor.CanUndo, model.Dirty), (before, false, false), "한 번에 슬래시 입력 전으로 복원");
        model.Redo();
        Eq((editor.Current.Kind, Visible()), (Kind.H2, false), "다시 실행해도 메뉴는 열리지 않음");

        foreach (var (query, kind) in new[]
        {
            ("H2", Kind.H2), ("heading6", Kind.H6), ("글머리", Kind.Bullet), ("번호", Kind.Number),
            ("todo", Kind.Task), ("인용", Kind.Quote), ("code", Kind.Code)
        })
        {
            editor = Open("내용");
            w.TextInput("/" + query);
            Key(PhysicalKey.Enter);
            Eq((editor.Current.Kind, editor.Current.Text), (kind, "내용"), query + " 선택 후 기존 내용 유지");
        }
        const string siblings = "  - 가\n  - 나\n  - 다";
        editor = Open(siblings);
        w.TextInput("/체크리스트");
        Key(PhysicalKey.Enter);
        Eq(Markdown.Write(editor.Doc), "  - [ ] 가\n  - 나\n  - 다", "슬래시로 첫 항목을 바꿔도 뒤 형제 유지");
        model.Undo();
        Eq((Markdown.Write(editor.Doc), model.Dirty), (siblings, false), "검색어와 체크리스트 변환을 함께 취소");
        editor.Move(editor.Doc.Start(1));
        w.Click("TaskButton");
        Eq(Markdown.Write(editor.Doc), "  - 가\n  - [ ] 나\n  - 다", "툴바로 중간 항목을 바꿔도 뒤 형제 유지");

        editor = Open("아래");
        w.TextInput("/구분선");
        w.Click("SlashRule");
        Eq((editor.Doc.Blocks[0].Kind, editor.Doc.Blocks[1].Text), (Kind.Rule, "아래"), "마우스로 기존 문단 앞에 구분선 삽입");
        model.Undo();
        Eq(editor.Doc.Text, "아래", "구분선 삽입 취소");

        editor = Open();
        w.TextInput("/");
        w.Ime.Compose("표", 1);
        Eq((w.Visible("SlashTable"), w.Visible("SlashMermaid")), (true, false), "조합 중인 표 검색");
        w.Click("SlashTable");
        w.Click("Size9");
        Eq(TableRange.At(editor.Doc, 0), new TableRange(0, 4, 2), "기존 표 크기 선택으로 2행 2열 삽입");
        model.Undo();
        Eq((editor.Doc.Text, editor.CanUndo), ("", false), "크기 선택을 포함한 표 삽입을 한 번에 취소");

        editor = Open("문단");
        w.TextInput("/heading");
        Key(PhysicalKey.ArrowDown);
        Key(PhysicalKey.Enter);
        w.Ime.Compose("한", 1);
        w.Ime.CommitComposition("한");
        w.TextInput("1");
        Eq((editor.Current.Kind, editor.Doc.Text), (Kind.H2, "한1문단"), "선택 직후 본문에 한글과 숫자 입력");

        editor = Open();
        w.TextInput("/h");
        Key(PhysicalKey.Escape);
        w.TextInput("ome");
        Eq((Visible(), editor.Doc.Text), (false, "/home"), "Esc 후 경로 입력");
        editor = Open();
        w.TextInput("/");
        w.TextInput("u");
        w.TextInput("sr");
        w.TextInput("/");
        w.TextInput("local");
        Eq((Visible(), editor.Doc.Text), (false, "/usr/local"), "검색 결과가 사라지면 평문 입력 유지");
        editor = Open();
        w.TextInput("/");
        Key(PhysicalKey.Backspace);
        Eq((Visible(), editor.Doc.Text), (false, ""), "슬래시 삭제 시 닫기");
        editor.Paste("/h2");
        Eq(Visible(), false, "붙여넣기로 열리지 않음");
        foreach (var (text, at) in new[]
        {
            ("본문", 1), ("앞  \n뒤", 2), ("```\ncode\n```", 0), ("| a |\n|---|", 0)
        })
        {
            editor = Open(text);
            editor.Move(at);
            w.TextInput("/");
            Eq((Visible(), editor.Doc.Text[at]), (false, '/'), "문단 중간·강제 개행·코드·표에서는 일반 문자");
        }
        editor = Open();
        model.SetSourceMode(true);
        PumpUi();
        w.TextInput("/");
        Eq((Visible(), editor.Doc.Text), (false, "/"), "소스 모드에서 일반 문자");

        w.Native.SetClientSize(new(560, 380));
        editor = Open();
        w.TextInput("/");
        Key(PhysicalKey.ArrowUp);
        var box = w.Get("SlashMenu").GetBoundingClientRect();
        var last = w.Get("SlashMermaid");
        Eq(last.HasClass("linked") && box.Contains(Center(last)) && box.Bottom <= 380, true,
            "좁은 창에서 마지막 항목으로 이동하면 선택 항목이 보임");
        w.Click("BoldButton");
        Eq((Visible(), editor.Doc.Text), (false, "/"), "메뉴 바깥 클릭은 글자를 남기고 닫음");

        editor = Open(string.Join("\n\n", Enumerable.Repeat("문단", 50)));
        editor.Move(editor.Doc.Start(48));
        w.TextInput("/");
        Eq(w.Get("SlashMenu").GetBoundingClientRect().Bottom < w.Surface.GetCaretRect().Top + w.Surface.Bounds.Top,
            true, "문서 아래쪽에서는 캐럿 위로 메뉴 열기");
        w.Wheel(new Point(495, 238), -700);
        Eq(Visible(), false, "입력 위치가 화면을 벗어나면 방향키를 편집기로 돌려줌");
        Key(PhysicalKey.ArrowDown);
        Eq(editor.Row, 49, "닫힌 메뉴가 다음 문단 이동을 막지 않음");
        model.Blank();
        w.Close();
    }
}
