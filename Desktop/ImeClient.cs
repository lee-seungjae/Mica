using Avalonia;
using Avalonia.Input.TextInput;
using Avalonia.Threading;

namespace Mica;

internal sealed class ImeClient(Workspace surface) : TextInputMethodClient
{
    private Editor Model => surface.Editor;
    private int generation;
    private (string Text, int Anchor, int Caret) lastInput = surface.Editor.CommittedInput;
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
            Model.Select(value.Start, value.End);
            surface.InputChanged();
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

            // Avalonia 12.2.2 Win32 calls SetPreeditText(null) synchronously before
            // sending Delete at composition start or TextInput at commit. Scope
            // each case to this dispatch so an ordinary later key stays separate.
            if (text == "")
                Model.EndImeReplacement(); // Win32 reports an explicit cancellation.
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
            // Some backends deliver preedit directly without an initial Delete.
            if (Model.HasSelection && Model.Composition == null) Model.BeginImeReplacement();
            int cursor = cursorPos ?? text.Length;
            Model.Compose(text, cursor, cursor);
        }
        surface.InputChanged();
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
        surface.InvalidateVisual();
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
