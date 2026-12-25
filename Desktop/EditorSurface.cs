using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;

namespace Mica;

public sealed partial class EditorSurface : Control
{
    internal MainWindowViewModel Model => (MainWindowViewModel)DataContext!;
    public Editor Editor => Model.Editor;
    public int Length => Editor.Doc.Text.Length;
    private readonly ImeClient ime;
    private readonly Cursor textCursor = new(StandardCursorType.Ibeam);
    private readonly Cursor handCursor = new(StandardCursorType.Hand);
    private bool dragging;
    private int? pressedTask;
    private IPointer? pressedPointer;
    private Editor? displayedEditor;

    public EditorSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        TextInputOptions.SetMultiline(this, true);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        ime = new ImeClient(this);
        TextInputMethodClientRequested += (_, e) => e.Client = ime;
        PointerCaptureLost += (_, e) =>
        {
            if (pressedPointer == e.Pointer) CancelPointer();
        };
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) =>
        {
            CancelPointer();
            ime.Finish();
            Refresh(follow: false);
        };
        SizeChanged += (_, _) =>
        {
            arranged = null;
            upstream = false;
            Refresh(follow: false, notify: false);
        };
    }

    internal void ReleaseResources()
    {
        ClearLayoutCache();
        textCursor.Dispose();
        handCursor.Dispose();
    }

    internal void PrepareCommand()
    {
        CancelPointer();
        ime.Finish();
        upstream = false;
        preferredX = null;
    }

    internal void CommandCompleted()
    {
        if (!ReferenceEquals(displayedEditor, Editor))
        {
            ClearLayoutCache();
            scroll = 0;
        }
        Refresh(notify: false);
    }

    private void Refresh(bool follow = true, bool notify = true)
    {
        displayedEditor = Editor;
        if (notify) Model.Notify();
        reveal |= follow;
        // Publish the extent during input/layout. Updating a bound ScrollBar from
        // Render would change the visual tree while Avalonia is painting it.
        EnsureRows();
        SetAndRaise(ScrollMaximumProperty, ref publishedMaximum, maxScroll);
        SetAndRaise(ScrollOffsetProperty, ref publishedOffset, scroll);
        InvalidateVisual();
        ime.Notify();
    }

    internal void InputChanged()
    {
        preferredX = null;
        upstream = false;
        Model.ClearStatus();
        Refresh();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (Model.Busy || e.Text is not { Length: > 0 } text) return;
        Editor.Insert(text);
        InputChanged();
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        EnsureRows();
        // Avalonia reports positive steps upwards, including fractional trackpad steps.
        ScrollOffset -= e.Delta.Y * 48;
        e.Handled = true;
    }

    private int? TaskAt(Point point)
    {
        EnsureRows();
        if (!viewport.Contains(point)) return null;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Y > point.Y) break;
            if (row.Block.Kind == Kind.Task && new Rect(row.X - 33, row.Y + 2, 26, 26).Contains(point))
                return i;
        }
        return null;
    }

    internal void CancelPointer()
    {
        var pointer = pressedPointer;
        pressedPointer = null;
        pressedTask = null;
        dragging = false;
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model.Busy || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (pressedPointer != null) CancelPointer();
        Focus();
        ime.Finish();
        preferredX = null;
        upstream = false;
        Model.ClearStatus();
        var point = e.GetPosition(this);
        pressedPointer = e.Pointer;
        pressedTask = TaskAt(point);
        if (pressedTask == null)
        {
            int pos = Hit(point);
            Editor.Move(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            if (e.ClickCount >= 2) SelectWord(pos);
            else dragging = true;
        }
        e.Pointer.Capture(this);
        e.Handled = true;
        Refresh(pressedTask == null);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (dragging && pressedPointer == e.Pointer && Editor.Composition == null)
        {
            Editor.Move(Hit(point), true);
            Refresh();
            return;
        }
        Cursor = TaskAt(point) != null ? handCursor : textCursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != pressedPointer) return;
        var task = pressedTask;
        CancelPointer();
        e.Handled = true;
        if (!Model.Busy && task is int index && TaskAt(e.GetPosition(this)) == index)
        {
            Editor.Check(index);
            Refresh();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Model.Busy) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)
                    && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (Editor.Composition != null)
        {
            if (ctrl && e.Key is Key.B or Key.I or Key.E or Key.X or Key.Z or Key.Y) e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl) return;
        Model.ClearStatus();
        if (e.Key is not (Key.Up or Key.Down)) preferredX = null;
        if (e.Key is not (Key.Up or Key.Down or Key.Home or Key.End)) upstream = false;
        void Command(Action command)
        {
            e.Handled = true;
            command();
        }
        switch (e.Key)
        {
            case Key.A when ctrl: Editor.Select(0, Length); break;
            case Key.Z when ctrl && !shift: Command(Model.Undo); return;
            case Key.Z or Key.Y when ctrl: Command(Model.Redo); return;
            case Key.B when ctrl: Command(() => Model.Toggle(Mark.Bold)); return;
            case Key.I when ctrl: Command(() => Model.Toggle(Mark.Italic)); return;
            case Key.E when ctrl: Command(() => Model.Toggle(Mark.Code)); return;
            case Key.X when ctrl && shift: Command(() => Model.Toggle(Mark.Strike)); return;
            case Key.S when ctrl: Command(() => Model.SaveDocument(shift)); return;
            case Key.O when ctrl: Command(Model.Open); return;
            case Key.N when ctrl: Command(Model.New); return;
            case Key.C or Key.X when ctrl: Command(() => Model.Copy(e.Key == Key.X)); return;
            case Key.V when ctrl: Command(() => Model.Paste(shift)); return;
            case Key.Back: Editor.Delete(true); break;
            case Key.Delete when ime.ExpectingSelectionDelete && Editor.HasSelection:
                Editor.BeginImeReplacement();
                break;
            case Key.Delete: Editor.Delete(false); break;
            case Key.Enter: Editor.Enter(after: ctrl, lineBreak: shift); break;
            case Key.Tab when Editor.Current.Kind == Kind.Code: Editor.Insert("    "); break;
            case Key.Escape: CancelPointer(); Editor.Move(Editor.Caret); break;
            case Key.Left or Key.Right:
                bool right = e.Key == Key.Right;
                if (!shift && Editor.HasSelection) Editor.Move(right ? Editor.End : Editor.Start);
                else Editor.Move(ctrl ? WordEdge(right) : Editor.Step(right), shift);
                break;
            case Key.Home or Key.End: MoveToEdge(e.Key == Key.End, ctrl, shift); break;
            case Key.Up or Key.Down: MoveVertical(e.Key == Key.Down, shift); break;
            default: return;
        }
        e.Handled = true;
        Refresh();
    }

    // Walk grapheme boundaries, including combining marks and joined emoji.
    private static int WordClass(string text, int i) =>
        char.IsWhiteSpace(text, i) ? 0 : char.IsLetterOrDigit(text, i) || text[i] == '_' ? 1 : 2;

    private void SelectWord(int position)
    {
        var block = Editor.Current;
        if (block.Length == 0) return;
        var start = Editor.Doc.Start(Editor.Row);
        var offsets = StringInfo.ParseCombiningCharacters(block.Text);
        int index = Array.BinarySearch(offsets, position - start);
        if (index < 0) index = Math.Max(0, ~index - 1);
        int kind = WordClass(block.Text, offsets[index]);
        int from = index, to = index + 1;
        while (from > 0 && WordClass(block.Text, offsets[from - 1]) == kind) from--;
        while (to < offsets.Length && WordClass(block.Text, offsets[to]) == kind) to++;
        Editor.Select(start + offsets[from], start + (to < offsets.Length ? offsets[to] : block.Length));
    }

    private int WordEdge(bool right)
    {
        int start = Editor.Doc.Start(Editor.Row);
        var text = Editor.Current.Text;
        int pos = Editor.Caret - start;
        if (right ? pos == text.Length : pos == 0) return Editor.Step(right);
        var offsets = StringInfo.ParseCombiningCharacters(text);
        int i = Array.BinarySearch(offsets, pos);
        if (i < 0) i = ~i;
        if (!right) i--;
        int step = right ? 1 : -1;
        bool Within() => i >= 0 && i < offsets.Length;
        while (Within() && WordClass(text, offsets[i]) == 0) i += step;
        if (Within())
        {
            int kind = WordClass(text, offsets[i]);
            while (Within() && WordClass(text, offsets[i]) == kind) i += step;
        }
        if (!right) i++;
        return start + (i == offsets.Length ? text.Length : offsets[i]);
    }
}
