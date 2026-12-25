using Avalonia.Input.TextInput;
using Mica;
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

    // Bypass input handlers and view model commands. The model alone must
    // invalidate both the bindings and the editor's layout.
    public static void Window(MainWindow window, TextInputMethodClient ime)
    {
        var model = window.Model;
        var previous = model.Editor;
        model.New();
        var editor = model.Editor;
        int changes = 0;
        void CountChange() => changes++;
        model.EditorChanged += CountChange;
        previous.Insert("old");
        Eq(changes, 0, "previous editor detached");

        editor.Toggle(Mark.Bold);
        Eq(window.BoldButton.IsChecked, true, "pending format binding");
        Eq(window.DocumentName.Text, "제목 없음.md", "pending format does not edit the document");
        editor.Insert("한글");
        Eq(window.DocumentName.Text, "제목 없음.md  •", "model edit marks the document dirty");
        Eq(window.CharacterCount.Text, "2자", "model edit refreshes count");
        Eq(window.UndoButton.IsEnabled, true, "history binding");
        editor.Undo();
        Eq(window.UndoButton.IsEnabled, false, "last undo sees an empty undo stack");
        Eq(window.RedoButton.IsEnabled, true, "redo is already available");
        Eq(window.DocumentName.Text, "제목 없음.md", "undo to saved document clears dirty flag");
        editor.Redo();
        Eq(window.RedoButton.IsEnabled, false, "last redo sees an empty redo stack");
        editor.Select(0, 1);
        Eq(window.CharacterCount.Text, "1자 선택", "selection binding");
        editor.SetKind(Kind.H2);
        Eq(window.ParagraphLabel.Text, "제목 2", "paragraph style binding");
        editor.Move(2);
        editor.Insert(string.Concat(Enumerable.Repeat("\n한글", 40)));
        Eq(window.DocumentScroll.Maximum > 0, true, "edit recomputes layout before next paint");
        Eq(window.DocumentScroll.Value > 0, true, "caret revealed after direct edit");
        editor.Undo();
        Eq(window.DocumentScroll.Maximum, 0d, "undo shrinks the scroll extent");
        Eq(changes, 9, "one surface update per edit");
        model.EditorChanged -= CountChange;

        var committed = new List<string>();
        void OnTextChanged(object? sender, EventArgs args) => committed.Add(ime.SurroundingText);
        ime.SurroundingTextChanged += OnTextChanged;
        editor.Compose("ㅎ", 1, 1);
        editor.Compose("한", 1, 1);
        Eq(window.CharacterCount.Text, "3자", "preedit updates visible count");
        Eq(committed.Count, 0, "preedit does not change committed IME text");
        editor.FinishComposition();
        Eq(committed.Single(), "한글한", "model commit notifies IME once");
        ime.SurroundingTextChanged -= OnTextChanged;
    }
}
