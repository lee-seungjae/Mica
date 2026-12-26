using Oonmo;
using static Checks;

static class Notifications
{
    public static void Model()
    {
        var editor = new Editor(Markdown.Read(""));
        var changes = new List<(string Text, Kind Kind, int Anchor, int Caret, bool Undo, bool Redo, bool Composing)>();
        editor.Changed += () => changes.Add((editor.Doc.Text, editor.Current.Kind, editor.Anchor,
            editor.Caret, editor.CanUndo, editor.CanRedo, editor.Composition != null));

        editor.Undo();
        editor.Move(0);
        editor.Delete(true);
        editor.CancelComposition();
        editor.SetKind(Kind.Body);
        Eq(changes.Count, 0, "no edits to publish");
        Eq(editor.CanUndo, false, "reapplying the current paragraph kind is not an edit");

        editor.Insert("# ");
        Eq(changes.Single(), ("", Kind.H1, 0, 0, true, false, false), "only the converted heading is visible");
        changes.Clear();
        editor.Insert("한글");
        editor.Delete(true);
        Eq(changes.Count, 2, "backspace does not publish its temporary selection");
        Eq(changes[^1], ("한", Kind.H1, 1, 1, true, false, false), "final deletion");

        editor.Select(1, 0);
        changes.Clear();
        editor.Compose("ㅎ", 1, 1);
        editor.Compose("하", 1, 1);
        editor.FinishComposition();
        Eq(changes.Count, 3, "one change per preedit and commit");
        Eq(changes[0], ("ㅎ", Kind.H1, 1, 1, true, false, true), "selection replaced with preedit");
        Eq(changes[1], ("하", Kind.H1, 1, 1, true, false, true), "no cancelled text between updates");
        Eq(changes[2], ("하", Kind.H1, 1, 1, true, false, false), "commit clears preedit before notifying");
        editor.Undo();
        Eq(changes[^1], ("한", Kind.H1, 1, 0, true, true, false), "undo restores original selection");
        editor.Compose("ㄱ", 1, 1);
        editor.CancelComposition();
        Eq(changes[^1], ("", Kind.H1, 0, 0, true, false, false), "cancel leaves the selection deleted");
    }

    // 입력 처리기와 뷰 모델 명령을 거치지 않고 편집기를 직접 변경한다.
    // 모델의 변경만으로 바인딩과 본문 레이아웃이 모두 갱신되어야 한다.
    public static void Window(MainWindow window, ITextInputClient ime)
    {
        var model = window.Model;
        var previous = model.Editor;
        model.Blank();
        var editor = model.Editor;
        int changes = 0;
        void CountChange() => changes++;
        model.EditorChanged += CountChange;
        previous.Insert("old");
        Eq(changes, 0, "previous editor detached");

        editor.Toggle(Mark.Bold);
        Eq(window.Get("BoldButton").HasClass("linked"), true, "pending format binding");
        Eq(window.Get("DocumentName").TextContent, "제목 없음.md", "pending format does not edit the document");
        editor.Insert("한글");
        Eq(window.Get("DocumentName").TextContent, "제목 없음.md  •", "model edit marks the document dirty");
        Eq(window.Get("CharacterCount").TextContent, "2자", "model edit refreshes count");
        Eq(!window.Get("UndoButton").IsDisabled, true, "history binding");
        editor.Undo();
        Eq(!window.Get("UndoButton").IsDisabled, false, "last undo sees an empty undo stack");
        Eq(!window.Get("RedoButton").IsDisabled, true, "redo is already available");
        Eq(window.Get("DocumentName").TextContent, "제목 없음.md", "undo to saved document clears dirty flag");
        editor.Redo();
        Eq(!window.Get("RedoButton").IsDisabled, false, "last redo sees an empty redo stack");
        editor.Select(0, 1);
        Eq(window.Get("CharacterCount").TextContent, "1자 선택", "selection binding");
        editor.SetKind(Kind.H2);
        Eq(window.Get("ParagraphLabel").TextContent, "제목 2", "paragraph style binding");
        editor.Move(2);
        editor.Insert(string.Concat(Enumerable.Repeat("\n한글", 40)));
        Eq(window.Surface.ScrollMaximum > 0, true, "edit recomputes layout before next paint");
        Eq(window.Surface.ScrollOffset > 0, true, "caret revealed after direct edit");
        editor.Undo();
        Eq(window.Surface.ScrollMaximum, 0d, "undo shrinks the scroll extent");
        Eq(changes, 9, "one surface update per edit");
        model.EditorChanged -= CountChange;

        int before = window.Ime.StateChangedCount;
        editor.Compose("ㅎ", 1, 1);
        editor.Compose("한", 1, 1);
        Eq(window.Get("CharacterCount").TextContent, "3자", "preedit updates visible count");
        Eq(editor.CommittedInput.Text, "한글", "preedit does not change committed IME text");
        Eq(ime.GetText(new(0, ime.Length)), "한글한", "입력기에는 조합 중인 글자도 포함");
        Eq(window.Ime.StateChangedCount > before, true, "조합 중 캐럿 위치 알림");
        int composing = window.Ime.StateChangedCount;
        editor.FinishComposition();
        PumpUi();
        Eq((editor.CommittedInput.Text, window.Ime.StateChangedCount - composing), ("한글한", 1), "model commit notifies IME once");
    }
}
