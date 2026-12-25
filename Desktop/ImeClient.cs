using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Threading;

namespace Mica;

internal sealed class ImeClient(EditorSurface surface) : TextInputMethodClient
{
    private Editor Model => surface.Editor;
    private int generation;
    private (string Text, int Anchor, int Caret) lastInput = ("", 0, 0);
    public bool ExpectingSelectionDelete { get; private set; }
    public override Visual TextViewVisual => surface;
    public override Rect CursorRectangle => surface.GetCaretRect();
    public override bool SupportsPreedit => true;
    public override bool SupportsSurroundingText => true;
    public override string SurroundingText => Model.CommittedInput.Text;
    public override TextSelection Selection
    {
        get
        {
            var (_, anchor, caret) = Model.CommittedInput;
            return new TextSelection(anchor, caret);
        }
        set
        {
            if (Model.Composition != null || value == Selection) return;
            surface.ResetNavigation();
            Model.Select(value.Start, value.End);
        }
    }

    public override void SetPreeditText(string? text) => SetPreeditText(text, null);

    public override void SetPreeditText(string? text, int? cursorPos)
    {
        var current = ++generation;
        ExpectingSelectionDelete = false;
        if (string.IsNullOrEmpty(text))
        {
            Model.CancelComposition();

            // Avalonia 12.2.2의 Win32 구현은 조합 시작 시 Delete를 보내기 직전에,
            // 확정 시 TextInput을 보내기 직전에 SetPreeditText(null)을 동기 호출한다.
            // 이후의 일반 키 입력과 섞이지 않도록 현재 메시지를 처리하는 동안만 이 상태를 유지한다.
            if (text == "")
                Model.EndImeReplacement(); // Win32에서 빈 문자열은 명시적인 조합 취소를 뜻한다.
            else
            {
                ExpectingSelectionDelete = Model.HasSelection;
                Dispatcher.UIThread.Post(() =>
                {
                    if (current != generation) return;
                    if (!ExpectingSelectionDelete) Model.EndImeReplacement();
                    ExpectingSelectionDelete = false;
                }, DispatcherPriority.Send);
            }
        }
        else
        {
            int cursor = cursorPos ?? text.Length;
            Model.Compose(text, cursor, cursor);
        }
    }

    public void Finish()
    {
        generation++;
        ExpectingSelectionDelete = false;
        if (Model.Composition != null)
        {
            Model.FinishComposition();
            RequestReset();
        }
        Model.EndImeReplacement();
    }

    public void Notify()
    {
        var previous = lastInput;
        lastInput = Model.CommittedInput;
        if (previous.Text != lastInput.Text) RaiseSurroundingTextChanged();
        if (previous.Anchor != lastInput.Anchor || previous.Caret != lastInput.Caret) RaiseSelectionChanged();
        RaiseCursorRectangleChanged();
    }
}
