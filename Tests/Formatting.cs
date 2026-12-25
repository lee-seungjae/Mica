using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Mica;
using static Checks;

static class Formatting
{
    private const string Url = "https://example.org";

    public static void Model()
    {
        foreach (var (source, marks) in new[]
        {
            ("**가나**", Mark.Bold), ("*가나*", Mark.Italic), ("~~가나~~", Mark.Strike), ("`가나`", Mark.Code)
        })
        {
            foreach (int at in new[] { 0, 1, 2 })
            {
                var editor = new Editor(Markdown.Read(source));
                editor.Move(at);
                var expected = at == 1 ? marks : Mark.Plain;
                Eq(editor.Style.Marks, expected, $"{source} 위치 {at}의 입력 서식");
                editor.Insert("한");
                Eq(editor.Current.Content.Styles[at].Marks, expected, $"{source} 위치 {at}에 입력");
            }

            var direct = Type("");
            direct.Toggle(marks);
            direct.Insert("가");
            direct.Insert(" ");
            direct.Compose("ㅎ", 1, 1);
            Eq(direct.Style.Marks, marks, "조합 중에도 직접 켠 서식 표시");
            direct.Compose("한", 1, 1);
            direct.FinishComposition();
            Eq(direct.Current.Content.Styles.All(s => s.Marks == marks), true, "공백과 조합을 지나도 서식 유지");
            direct.Move(0);
            direct.Move(direct.Current.Length);
            Eq(direct.Style.Marks, Mark.Plain, "다시 끝으로 이동하면 직접 켠 서식 해제");

            var shortcut = Type("");
            shortcut.Toggle(Mark.Strike);
            foreach (char ch in source) shortcut.Insert(ch.ToString());
            shortcut.Insert("끝");
            Eq(shortcut.Current.Text, "가나끝", "마크다운 단축 문법 제거");
            Eq(shortcut.Current.Content.Styles[0].Marks, marks | Mark.Strike, "기존 서식 위에 단축 문법 적용");
            Eq(shortcut.Current.Content.Styles[^1].Marks, Mark.Strike, "닫는 기호 뒤에 기존 서식만 유지");
        }

        var mixed = new Editor(Markdown.Read($"[**가<em>나</em>**]({Url})[다](https://example.net)"));
        mixed.Move(1);
        Eq(mixed.Style, new Ink(Mark.Bold, Url), "양쪽에 공통인 굵게와 링크만 상속");
        mixed.Move(2);
        Eq(mixed.Style, default, "다른 주소의 두 링크 사이는 평문");
        mixed.Toggle(Mark.Italic);
        mixed.Insert("사이");
        Eq(mixed.Current.Content.Styles[2], new Ink(Mark.Italic), "경계에서 서식을 켜도 링크 밖에 입력");

        var link = Type("");
        link.Toggle(Mark.Bold);
        link.SetLink(Url, "안내");
        link.Insert("끝");
        Eq(link.Current.Content.Styles[2], new Ink(Mark.Bold), "링크를 삽입해도 직접 켠 굵기만 유지");

        Breaks();
    }

    private static void Breaks()
    {
        const Mark emphasis = Mark.Bold | Mark.Italic | Mark.Strike;
        var full = new Ink(emphasis | Mark.Code, Url);
        foreach (bool shift in new[] { false, true })
        {
            var doc = new Document([new Block(Kind.Body, Rich.Plain("가나다라", full), "")], "\n");
            var editor = new Editor(doc);
            editor.Move(2);
            editor.Enter(lineBreak: shift);
            var expected = new Ink(shift ? emphasis : Mark.Plain);
            Eq(editor.Style, expected, "줄바꿈 직후의 입력 서식");
            editor.Undo();
            Eq((editor.Doc, editor.Caret, editor.Style), (doc, 2, full), "줄바꿈 취소로 원래 경계 복원");
            editor.Redo();
            editor.Insert("한");
            var read = Markdown.Read(Markdown.Write(editor.Doc));
            Eq(read.Text, "가나\n한다라", "줄바꿈 이후 저장하고 다시 열기");
            Eq(read.Blocks.Count, shift ? 1 : 2, "문단 구분 유지");
            Eq(read.Blocks[0].Content.Styles[1], full, "앞쪽 기존 서식 유지");
            Eq(read.Blocks[^1].Content.Styles[^3], expected, "줄바꿈 직후 표시한 서식으로 새 글자 저장");
            Eq(read.Blocks[^1].Content.Styles[^2], full, "뒤쪽 기존 서식 유지");
        }

        foreach (var (source, kind, next) in new[]
        {
            ("# 제목", Kind.H1, Kind.Body), ("- 항목", Kind.Bullet, Kind.Bullet),
            ("5. 번호", Kind.Number, Kind.Number), ("- [x] 완료", Kind.Task, Kind.Task),
            ("> 인용", Kind.Quote, Kind.Quote), ("```cs\n코드\n```", Kind.Code, Kind.Code)
        })
        {
            foreach (bool shift in new[] { false, true })
            {
                var editor = new Editor(Markdown.Read(source));
                editor.Move(editor.Current.Length);
                editor.Toggle(Mark.Bold);
                editor.Toggle(Mark.Code);
                editor.Enter(lineBreak: shift);
                editor.Insert("한");
                var read = Markdown.Read(Markdown.Write(editor.Doc));
                var last = read.Blocks[^1];
                Eq(read.Blocks.Count, shift || kind == Kind.Code ? 1 : 2, $"{kind}의 문단 수");
                Eq(last.Kind, shift ? kind : next, $"{kind} 다음 줄의 블록 종류");
                Eq(last.Done, shift && kind == Kind.Task, "새 체크 항목만 체크 해제");
                Eq(last.Content.Styles[^1].Marks, shift && kind != Kind.Code ? Mark.Bold : Mark.Plain,
                    $"{kind} 줄바꿈 후 직접 켠 서식 처리");
            }
        }
        foreach (string prefix in new[] { "- ", "1. ", "[] ", "> " })
        {
            var empty = Type(prefix);
            empty.Toggle(Mark.Italic);
            empty.Enter();
            Eq((empty.Current.Kind, empty.Style), (Kind.Body, default(Ink)), "빈 항목과 인용에서 본문으로 복귀");
        }
        var quote = new Editor(Markdown.Read("> 인용"));
        quote.Enter();
        Eq(Markdown.Write(quote.Doc), "> &nbsp;\n>\n> 인용", "인용 시작에서 나눠도 한 인용 안에 두 문단 유지");
    }

    public static void Window(MainWindow window, Action<string> open,
        Action<PhysicalKey, RawInputModifiers> key, RawInputModifiers ctrl)
    {
        open($"앞[**가나**]({Url})뒤");
        var editor = window.Surface.Editor;
        foreach (var (direction, inside) in new[]
        {
            (PhysicalKey.ArrowRight, false), (PhysicalKey.ArrowRight, true), (PhysicalKey.ArrowRight, false),
            (PhysicalKey.ArrowLeft, true), (PhysicalKey.ArrowLeft, false)
        })
        {
            key(direction, RawInputModifiers.None);
            Eq(window.BoldButton.IsChecked, inside, "이동 방향에 무관하게 굵게 표시");
            Eq(window.LinkButton.Classes.Contains("linked"), inside, "링크 내부에서만 버튼 강조");
        }
        key(PhysicalKey.K, ctrl);
        Eq(window.LinkAddress.Text, Url, "경계에서도 기존 링크 주소 편집 가능");
        key(PhysicalKey.Escape, RawInputModifiers.None);
        var box = window.Surface.GetTextBounds(2, 1);
        var point = window.Surface.TranslatePoint(new Point(box.X + box.Width * 0.9, box.Center.Y), window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Eq(editor.Caret, 3, "마지막 글자 오른쪽을 클릭해 링크 끝으로 이동");
        Eq(editor.Style, default, "마우스로 이동해도 링크 끝에서 평문으로 입력");
        key(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        key(PhysicalKey.E, ctrl);
        key(PhysicalKey.Enter, RawInputModifiers.Shift);
        Eq(window.BoldButton.IsChecked, true, "Shift+Enter 뒤 굵게 표시");
        Eq(window.CodeButton.IsChecked, false, "Shift+Enter 뒤 인라인 코드 종료");
        Eq(window.LinkButton.Classes.Contains("linked"), false, "Shift+Enter 뒤 링크 종료");
        window.KeyTextInput("한");
        Eq(editor.Current.Content.Styles[3], new Ink(Mark.Bold), "표시와 같은 서식으로 입력");
        key(PhysicalKey.Enter, RawInputModifiers.None);
        Eq(window.BoldButton.IsChecked, false, "Enter 뒤 굵게 해제");
        window.KeyTextInput("글");
        Eq(editor.Current.Content.Styles[0], default, "Enter 뒤 남은 굵은 링크 앞에서 평문 입력");

        open("앞`aaa`, `bbb`을 사용합니다.");
        var surface = window.Surface;
        editor = surface.Editor;
        double Width(int i) => surface.GetTextBounds(i, 1).Width;
        double left = Width(1) - Width(2), right = Width(3) - Width(2);
        Eq(left is > 5 and < 6.5 && Math.Abs(left - right) < 0.1, true, "인라인 코드 양끝에 같은 너비의 여백");
        Eq(Math.Abs(Width(6) - Width(1)) < 0.1, true, "두 번째 코드에도 같은 여백");
        Eq(editor.Doc.Text, "앞aaa, bbb을 사용합니다.", "화면 여백은 원문에 미포함");
        foreach (var (at, delta) in new[] { (1, 2), (4, -2), (6, 2), (9, -2), (10, 1) })
        {
            var caret = surface.GetTextBounds(at);
            var hit = surface.TranslatePoint(new Point(caret.X + delta, caret.Center.Y), window)!.Value;
            window.MouseDown(hit, MouseButton.Left);
            window.MouseUp(hit, MouseButton.Left);
            Eq(editor.Caret, at, $"인라인 코드 주변 클릭 위치 {at}");
        }
        editor.Select(1, 9);
        Eq(editor.SelectedText, "aaa, bbb", "코드와 쉼표 선택에 화면 여백을 넣지 않음");

        open("`" + new string('x', 180) + "`끝");
        key(PhysicalKey.End, RawInputModifiers.None);
        int wrap = surface.Editor.Caret;
        Eq(wrap > 0 && wrap < 180, true, "긴 인라인 코드 자동 줄바꿈");
        Eq(surface.GetTextBounds(wrap, 1).Top > surface.GetCaretRect().Top, true, "첫 줄 끝과 다음 줄 시작 위치 공유");
        key(PhysicalKey.ArrowRight, RawInputModifiers.None);
        key(PhysicalKey.Home, RawInputModifiers.None);
        Eq(surface.Editor.Caret, wrap, "줄 시작으로 이동할 때 코드 여백을 제외");
    }
}
