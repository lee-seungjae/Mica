using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Mica;
using static Checks;

static class WordEditing
{
    public static void Model()
    {
        // 양방향 이동과 삭제가 같은 구간을 사용하고 한 번에 복구되는지 확인한다.
        static void Steps(params string[] parts)
        {
            var editor = Type("");
            editor.Insert(string.Concat(parts), false);
            var original = editor.Doc;
            int start = 0;
            foreach (var part in parts)
            {
                int end = start + part.Length;
                foreach (bool forward in new[] { true, false })
                {
                    int from = forward ? start : end;
                    editor.Move(from);
                    Eq(editor.Step(forward, byWord: true), forward ? end : start, $"단어 이동 {part}");
                    editor.Delete(!forward, byWord: true);
                    Eq(editor.Doc.Text, original.Text.Remove(start, part.Length), $"단어 삭제 {part}");
                    Eq(editor.Caret, start, "삭제 후 캐럿");
                    editor.Undo();
                    Eq((editor.Doc, editor.Anchor, editor.Caret), (original, from, from), "삭제 취소 후 문서와 캐럿 복원");
                }
                start = end;
            }
        }

        Steps("한글  ", "snake_case42", ", ", "마지막");
        Steps("e\u0301가\t", "👨‍👩‍👧‍👦 ", "나무 ", "🇰🇷");
        Steps("앞", "\n", "\n", "뒤");
        var hard = new Editor(Markdown.Read("한글  \n둘"));
        hard.Move(2);
        hard.Delete(false, byWord: true);
        Eq(hard.Doc.Text, "한글둘", "문단 안 줄바꿈만 삭제");
        hard.Undo();
        hard.Move(3);
        hard.Delete(true, byWord: true);
        Eq(hard.Doc.Text, "한글둘", "문단 안 줄바꿈만 역방향 삭제");
        var blank = Type("");
        blank.Delete(false, byWord: true);
        blank.Delete(true, byWord: true);
        Eq(blank.CanUndo, false, "빈 문서의 단어 삭제는 실행 취소 기록을 만들지 않음");
    }

    public static void Window(MainWindow window, Action<string> open,
        Action<PhysicalKey, RawInputModifiers> key, RawInputModifiers ctrl)
    {
        var surface = window.Surface;
        open("하나  **두**번째 셋");
        var editor = surface.Editor;
        key(PhysicalKey.ArrowRight, ctrl);
        Eq(editor.Caret, 4, "Ctrl+오른쪽은 다음 단어 시작으로 이동");
        key(PhysicalKey.ArrowRight, ctrl | RawInputModifiers.Shift);
        Eq(editor.SelectedText, "두번째 ", "Ctrl+Shift 선택은 서식 경계를 넘어 뒤 공백까지 포함");
        key(PhysicalKey.ArrowLeft, ctrl | RawInputModifiers.Shift);
        Eq((editor.Anchor, editor.Caret), (4, 4), "반대 방향으로 선택 축소");
        key(PhysicalKey.ArrowLeft, ctrl | RawInputModifiers.Shift);
        Eq((editor.Anchor, editor.Caret), (4, 0), "반대 방향으로 선택 확장");
        key(PhysicalKey.Delete, ctrl);
        Eq(Markdown.Write(editor.Doc), "**두**번째 셋", "선택 범위 우선 삭제");
        key(PhysicalKey.Z, ctrl);
        Eq(editor.SelectedText, "하나  ", "삭제 취소 후 선택 복원");
        editor.Move(4);
        key(PhysicalKey.Delete, ctrl);
        Eq(editor.Doc.Text, "하나  셋", "Ctrl+Delete");
        key(PhysicalKey.Z, ctrl);
        key(PhysicalKey.Backspace, ctrl);
        Eq(Markdown.Write(editor.Doc), "**두**번째 셋", "Ctrl+Backspace");
        key(PhysicalKey.Z, ctrl);
        key(PhysicalKey.ArrowLeft, ctrl);
        Eq(editor.Caret, 0, "Ctrl+왼쪽은 앞 공백과 이전 단어를 건너뜀");

        Point At(int position, double fraction = 0.4)
        {
            var box = surface.GetTextBounds(position, 1);
            return surface.TranslatePoint(new Point(box.X + box.Width * fraction, box.Center.Y), window)!.Value;
        }
        void Click(Point point)
        {
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }

        var lastLetter = At(6, 0.9);
        Click(lastLetter);
        window.MouseDown(lastLetter, MouseButton.Left);
        Eq(editor.SelectedText, "두번째", "마지막 글자 오른쪽을 더블클릭해도 단어 선택");
        window.MouseMove(At(8));
        Eq(editor.SelectedText, "두번째 셋", "더블클릭 후 오른쪽으로 단어 선택");
        window.MouseMove(At(1));
        Eq(editor.SelectedText, "하나  두번째", "반대편으로 드래그해도 처음 단어 포함");
        window.MouseMove(At(4));
        window.MouseUp(At(4), MouseButton.Left);
        Eq(editor.SelectedText, "두번째", "출발 단어로 돌아오면 원래 범위 복원");

        string longLine = new string('가', 100) + " 문단 끝";
        open($"앞\n\n{longLine}  \n다음 줄\n\n- 목록 항목\n- 끝");
        editor = surface.Editor;
        int start = editor.Doc.Start(1);
        var wrapped = At(start + 85);
        Eq(wrapped.Y > At(start).Y, true, "문단이 실제로 두 줄 이상으로 배치됨");
        Click(wrapped);
        Click(wrapped);
        window.MouseDown(wrapped, MouseButton.Left);
        Eq(editor.SelectedText, longLine + "\n다음 줄", "트리플클릭은 자동 줄바꿈과 강제 줄바꿈을 포함한 문단 전체 선택");
        window.MouseMove(At(editor.Doc.Start(2)));
        Eq(editor.SelectedText, longLine + "\n다음 줄\n목록 항목", "트리플클릭 드래그로 다음 항목 전체 선택");
        window.MouseMove(wrapped);
        window.MouseUp(wrapped, MouseButton.Left);
        window.KeyTextInput("교체");
        Eq(editor.Doc.Text, "앞\n교체\n목록 항목\n끝", "선택 교체 후 앞뒤 문단 분리 유지");
        key(PhysicalKey.Z, ctrl);
        var item = At(editor.Doc.Start(2));
        Click(item);
        Click(item);
        Click(item);
        Eq(editor.SelectedText, "목록 항목", "목록에서 트리플클릭은 한 항목만 선택");
    }
}
