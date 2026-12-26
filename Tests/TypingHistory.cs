using Oonmo;
using static Checks;

static class TypingHistory
{
    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    public static void Model()
    {
        var clock = new Clock();
        Editor Empty() => new(Markdown.Read(""), clock);
        var editor = Empty();
        int changes = 0;
        editor.Changed += () => changes++;
        foreach (string part in new[] { "가", "나", " ", "abc", "👩‍💻" })
        {
            editor.Insert(part);
            clock.Milliseconds += 900;
        }
        var text = editor.Doc.Text;
        Eq(changes, 5, "실행 취소를 묶어도 변경 알림은 입력마다 전달");
        clock.Milliseconds += 100;
        editor.Insert("다");
        editor.Insert("라");
        editor.Undo();
        Eq((editor.Doc.Text, editor.Caret), (text, text.Length), "1초 쉬고 입력한 부분만 한 번에 취소");
        editor.Undo();
        Eq((editor.Doc.Text, editor.CanUndo), ("", false), "중간에 쉬지 않은 입력은 공백과 이모지까지 한 번에 취소");
        editor.Redo();
        editor.Redo();
        Eq(editor.Doc.Text, text + "다라", "두 묶음 다시 실행");
        editor.Insert("끝");
        editor.Undo();
        Eq(editor.Doc.Text, text + "다라", "다시 실행 이후 입력은 별도 묶음");
        editor.Insert("새");
        Eq(editor.CanRedo, false, "취소 후 새 입력은 이전 다시 실행 기록 제거");

        var moved = Empty();
        moved.Insert("가");
        moved.Move(0);
        moved.Move(1);
        moved.Insert("나");
        moved.Undo();
        Eq((moved.Doc.Text, moved.Caret), ("가", 1), "같은 위치로 돌아와도 이동 전과 후의 입력을 분리");

        var blocks = Empty();
        blocks.Insert("앞");
        blocks.Enter();
        var prior = blocks.Doc;
        var slash = blocks.BeginBlockShortcut()!;
        blocks.Insert("/");
        clock.Milliseconds += 1500;
        blocks.Insert("he");
        blocks.Delete(true);
        blocks.Insert("2");
        Eq(slash.Query, "h2", "입력 간격과 검색어 수정에 관계없이 현재 문단에서 검색");
        int notices = 0;
        blocks.Changed += () => notices++;
        slash.Complete(Kind.H2);
        Eq((blocks.Current.Kind, notices), (Kind.H2, 1), "검색어를 거두고 제목으로 바꾼 뒤 한 번만 알림");
        blocks.Undo();
        Eq((blocks.Doc, blocks.Caret), (prior, prior.Text.Length), "입력 단위가 다른 검색어까지 한 번에 취소");
        blocks.Undo();
        Eq(blocks.Doc.Text, "앞", "슬래시보다 앞선 편집 기록 유지");

        var format = Empty();
        format.Insert("앞");
        format.Toggle(Mark.Bold);
        format.Insert("하");
        format.Insert("나");
        format.Delete(true);
        format.Insert("둘");
        format.Undo();
        Eq(Markdown.Write(format.Doc), "앞**하**", "삭제 이후 입력만 취소");
        format.Undo();
        Eq(Markdown.Write(format.Doc), "앞**하나**", "삭제만 취소");
        format.Undo();
        Eq((format.Doc.Text, format.Style.Marks), ("앞", Mark.Bold), "서식 변경 이후 입력과 커서 서식 복원");

        foreach (bool shift in new[] { false, true })
        {
            var lines = Empty();
            lines.Insert("앞");
            lines.Enter(lineBreak: shift);
            lines.Insert("다");
            lines.Insert("음");
            lines.Undo();
            Eq(lines.Doc.Text, "앞\n", "줄바꿈 다음의 입력만 취소");
            lines.Undo();
            Eq(lines.Doc.Text, "앞", "줄바꿈 한 단계 취소");
        }

        var paste = Empty();
        paste.Insert("앞");
        paste.Paste("내용");
        paste.Insert("뒤");
        paste.Undo();
        Eq(paste.Doc.Text, "앞내용", "붙여넣기 뒤 입력만 취소");
        paste.Undo();
        Eq(paste.Doc.Text, "앞", "평문 붙여넣기만 취소");
        paste.Select(1, 0);
        paste.Insert("새");
        paste.Insert("글");
        paste.Undo();
        Eq(paste.Doc.Text, "새", "선택 교체와 뒤따르는 입력 구분");
        paste.Undo();
        Eq((paste.SelectedText, paste.Anchor, paste.Caret), ("앞", 1, 0), "역방향 선택 교체 취소");

        foreach (var source in new[] { "**강조**", "# ", "- " })
        {
            var converted = Empty();
            foreach (char c in source) converted.Insert(c.ToString());
            var doc = converted.Doc;
            converted.Insert("끝");
            converted.Undo();
            Eq(converted.Doc, doc, "단축 문법 적용 후의 입력만 취소");
            converted.Undo();
            Eq(converted.Doc.Text, source, "단축 문법 변환만 취소하면 기호 복원");
            converted.Undo();
            Eq(converted.Doc.Text, "", "변환 전의 연속 입력도 한 번에 취소");
        }

        var ime = Empty();
        foreach (string syllable in new[] { "한", "글" })
        {
            ime.Compose("ㅎ", 1, 1);
            ime.Compose(syllable, 1, 1);
            ime.FinishComposition();
        }
        ime.Undo();
        Eq((ime.Doc.Text, ime.CanUndo), ("", false), "연속 조합 확정은 임시 문자 없이 한 번에 취소");
        ime.Redo();
        Eq((ime.Doc.Text, ime.Composition == null), ("한글", true), "다시 실행하면 확정한 한글만 복원");
    }

    public static void Window(MainWindow window, Action<string> open,
        Action<PhysicalKey, KeyModifiers> key, KeyModifiers ctrl)
    {
        open("");
        var editor = window.Surface.Editor;
        key(PhysicalKey.KeyB, ctrl);
        window.TextInput("가");
        window.TextInput("나");
        key(PhysicalKey.Backspace, KeyModifiers.None);
        Eq(window.Get("BoldButton").HasClass("linked"), true, "Backspace 이후에도 직접 켠 굵게 표시");
        window.TextInput("다");
        Eq(Markdown.Write(editor.Doc), "**가다**", "삭제 후 도구 모음과 같은 서식 입력");
        key(PhysicalKey.KeyS, ctrl);
        window.TextInput("라");
        window.TextInput("마");
        key(PhysicalKey.KeyZ, ctrl);
        Eq((editor.Doc.Text, window.Model.Dirty), ("가다", false), "저장한 지점까지만 실행 취소");
        key(PhysicalKey.KeyZ, ctrl | KeyModifiers.Shift);
        Eq((editor.Doc.Text, window.Model.Dirty), ("가다라마", true), "저장 후 입력한 묶음 다시 실행");

        open("본문\n\n```cs\ncode\n```");
        key(PhysicalKey.End, KeyModifiers.None);
        key(PhysicalKey.Delete, KeyModifiers.None);
        Eq((window.Model.Dirty, !window.Get("UndoButton").IsDisabled), (false, false), "코드 경계에서 Delete는 문서 변경 없음");
        key(PhysicalKey.ArrowRight, KeyModifiers.None);
        key(PhysicalKey.Backspace, KeyModifiers.None);
        Eq((window.Surface.Editor.Current.Kind, window.Model.Dirty), (Kind.Code, false), "코드 맨 앞의 Backspace 보호");
    }
}
