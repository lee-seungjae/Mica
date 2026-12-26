namespace Oonmo;

// 조합 중인 문자열과 선택 범위 모두 화면에 표시된 UTF-16 위치를 기준으로 한다.
internal sealed class ImeClient(EditorSurface surface) : ITextInputClient
{
    private Editor Model => surface.Editor;
    private bool Blocked => surface.Model.Busy || surface.Resizing;
    public Rect GetCaretRect() => surface.GetCaretRect().Offset(surface.Bounds.X, surface.Bounds.Y);
    public Rect GetTextBounds(TextInputRange range)
    {
        range = range.Clamp(Length);
        if (range.IsEmpty && range.Start == Model.Caret) return GetCaretRect();
        return surface.GetTextBounds(range.Start, range.Length).Offset(surface.Bounds.X, surface.Bounds.Y);
    }

    public TextInputOptions Options => new(TextInputContentType.Text, multiline: true, autoCorrect: false);
    public int Length => Model.Doc.Text.Length;
    public TextInputRange? Composition => Model.Composition is { } c ? new(c.Start, c.End) : null;
    public TextInputRange Selection
    {
        get => new(Model.Anchor, Model.Caret);
        set
        {
            var range = value.Clamp(Length);
            if (Blocked || range == Selection) return;
            if (Composition is { } c && (range.Start < c.Start || range.End > c.End)) Finish();
            surface.ResetNavigation();
            Model.Select(range.Start, range.End);
        }
    }

    public string GetText(TextInputRange range)
    {
        range = range.Clamp(Length);
        return Model.Doc.Text[range.Start..range.End];
    }

    public void SetComposition(string text, TextInputRange selection)
    {
        if (Blocked) return;
        if (text.Length == 0)
        {
            Model.CancelComposition();
            Model.EndImeReplacement();
            return;
        }
        Model.Compose(text, selection.Start, selection.End);
    }

    public void Commit(string text)
    {
        if (Blocked) return;
        if (text.Length == 0) SetComposition("", default);
        else surface.CommitText(text);
    }

    public void ReplaceRange(TextInputRange range, string text)
    {
        if (Blocked) return;
        Finish();
        range = range.Clamp(Length);
        if (text.Length == 0 && Model.HasSelection && range == Selection)
        {
            Model.BeginImeReplacement();
            return;
        }
        Model.Select(range.Start, range.End);
        Model.Insert(text, shortcuts: false);
    }

    internal void Finish()
    {
        if (Model.Composition != null)
        {
            // 플랫폼의 조합 종료 콜백이 재진입하더라도 같은 문자를 두 번 확정하지 않는다.
            Model.FinishComposition();
            surface.Element?.ResetTextInputComposition();
        }
        Model.EndImeReplacement();
    }
}
