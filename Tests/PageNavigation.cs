using Oonmo;
using static Checks;

static class PageNavigation
{
    public static void Window(MainWindow window, Action<string> open, Action<PhysicalKey, KeyModifiers> key,
        KeyModifiers ctrl)
    {
        var view = window.Surface;
        const KeyModifiers shift = KeyModifiers.Shift;
        void Down(KeyModifiers modifiers = KeyModifiers.None) => key(PhysicalKey.PageDown, modifiers);
        void Up(KeyModifiers modifiers = KeyModifiers.None) => key(PhysicalKey.PageUp, modifiers);
        var text = string.Join("\n\n", Enumerable.Repeat("가나다라마바사", 100));
        open(text);
        foreach (bool source in new[] { false, true })
        {
            if (source) key(PhysicalKey.Slash, ctrl);
            var editor = view.Editor;
            Eq(editor.SourceMode, source, "페이지 이동 검사 모드");
            int middle = editor.Doc.Start(source ? 98 : 49) + 4;
            editor.Move(middle);
            view.ScrollOffset += view.GetCaretRect().Center.Y - view.Bounds.Height / 2;
            float start = view.ScrollOffset;
            var caret = view.GetCaretRect();
            Down();
            int next = editor.Caret;
            float distance = view.ScrollOffset - start;
            Eq(next > middle && !editor.HasSelection, true, "PageDown으로 캐럿 이동");
            Eq(distance > view.Bounds.Height - 3 * caret.Height && distance < view.Bounds.Height, true,
                "약 한 줄을 남기고 화면 이동");
            Eq(Math.Abs(view.GetCaretRect().Center.Y - caret.Center.Y) < caret.Height, true, "캐럿의 화면 높이 유지");
            Up();
            Eq(editor.Caret, middle, "PageUp으로 원래 열과 줄 복원");
            Eq(Math.Abs(view.ScrollOffset - start) < 1, true, "페이지 왕복 후 스크롤 위치 복원");
            Down(ctrl | shift);
            Eq((editor.Anchor, editor.Caret), (middle, next), "Ctrl+Shift+PageDown으로 선택 확장");
            Up(shift);
            Eq((editor.Anchor, editor.Caret), (middle, middle), "Shift+PageUp으로 선택 축소");
            Up(shift);
            Eq(editor.Anchor == middle && editor.Caret < middle, true, "역방향으로 한 화면 선택");
            Down(ctrl);
            Eq((editor.Caret, editor.HasSelection), (middle, false), "Ctrl+PageDown으로 선택 해제 후 이동");
            Eq((window.Model.Dirty, editor.CanUndo), (false, false), "페이지 이동은 편집 기록에서 제외");
        }
        key(PhysicalKey.Slash, ctrl);

        open("처음\n\n끝");
        view.Editor.Move(1);
        Down(shift);
        Eq((view.Editor.Anchor, view.Editor.Caret), (1, view.Length), "짧은 문서 끝까지 선택");
        Up();
        Eq((view.Editor.Caret, view.Editor.HasSelection), (0, false), "짧은 문서 맨 앞으로 이동");

        open(new string('가', 6000));
        Down();
        Eq(view.Editor.Row == 0 && view.Editor.Caret > 0 && view.ScrollOffset > 0, true,
            "한 문단 안에서도 자동으로 접힌 줄을 따라 이동");
        Up();
        Eq(view.Editor.Caret, 0, "자동 줄바꿈 문단의 처음으로 복귀");

        open("앞\n\n| 이름 | 설명 |\n| --- | --- |\n" + string.Concat(Enumerable.Repeat("| 가 | 가나다라 |\n", 60)) + "\n뒤");
        var table = view.Editor;
        Down(shift);
        Eq((table.Start, table.End), (0, table.Doc.Start(table.Doc.Blocks.Count - 1) - 1),
            "본문에서 Shift+PageDown으로 표에 들어가면 표 전체까지 선택");
        int cell = table.Doc.Start(4) + 2;
        window.Ime.Client!.Selection = new TextInputRange(cell, cell);
        Down();
        Eq(table.Row > 4 && table.Current.Cell?.Column == 1, true, "긴 표 안에서 한 화면 아래의 같은 열로 이동");

        open(text);
        key(PhysicalKey.KeyH, ctrl);
        view.Focus();
        var bar = window.Get("FindBar").GetBoundingClientRect();
        Down();
        float visibleHeight = view.Bounds.Bottom - bar.Bottom;
        Eq(view.ScrollOffset > visibleHeight - 100 && view.ScrollOffset < visibleHeight, true,
            "찾기와 바꾸기 창이 가린 높이를 제외하고 이동");
        Eq(view.Bounds.Top + view.GetCaretRect().Top >= bar.Bottom, true, "이동한 캐럿이 검색창 아래에 보임");
        key(PhysicalKey.Escape, KeyModifiers.None);

        open(text);
        view.ScrollOffset = view.ScrollMaximum / 2;
        float scrolled = view.ScrollOffset;
        Down();
        Eq(view.ScrollOffset > scrolled && view.GetCaretRect().Top >= 0 && view.GetCaretRect().Bottom <= view.Bounds.Height,
            true, "화면 밖 캐럿으로 되돌아가지 않고 읽던 화면에서 이동");
        view.Editor.Compose("한", 1, 1);
        var before = (view.Editor.Caret, view.ScrollOffset);
        Down();
        Eq((view.Editor.Caret, view.ScrollOffset), before, "조합 중 페이지 이동 차단");
        view.Editor.Insert("한");
    }
}
