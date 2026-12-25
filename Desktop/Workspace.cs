using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;

namespace Mica;

public sealed partial class Workspace : Control
{
    public const string Sample = """
        # 제주, 느린 여행의 기록
        익숙한 길을 벗어나, 바람이 부는 쪽으로 걸었던 사흘.

        ## 첫날의 산책
        아침 일찍 **비자림**에 도착했다. 밤새 비가 내린 숲은 조용했고, 붉은 흙길 위로 나무 사이를 비집고 들어온 빛이 길게 늘어졌다.
        > 먼 곳에 가는 것보다 한곳에 오래 머무는 게 더 어려울 때가 있다.
        돌아오는 길에 작은 책방에 들러 엽서 두 장을 골랐다. 한 장은 친구에게, 나머지 하나는 미래의 나에게 보낼 생각이다.

        ## 내일 할 일
        - [x] 오름에서 일출을 볼 수 있는 시간 확인하기
        - [ ] 세화 해변까지 자전거로 달리기
        - [ ] 필름 한 롤 더 사기
        """;
    public Editor Editor { get; private set; } = new(Markdown.Read(Sample));
    public int Length => Editor.Doc.Text.Length;
    private readonly ImeClient ime;
    private readonly Cursor textCursor = new(StandardCursorType.Ibeam);
    private readonly Cursor handCursor = new(StandardCursorType.Hand);
    private bool dragging, menu;
    private IPointer? pressedPointer;
    private string? hover, pressedButton;

    public Workspace()
    {
        saved = Editor.Doc;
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
        PointerExited += (_, _) => { hover = null; InvalidateVisual(); };
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) =>
        {
            CancelPointer();
            menu = false;
            ime.Finish();
        };
        SizeChanged += (_, _) =>
        {
            arranged = null;
            upstream = false;
            ime.Notify();
        };
    }

    internal void ReleaseResources()
    {
        ClearLayoutCache();
        ClearLabels();
        textCursor.Dispose();
        handCursor.Dispose();
        file?.Dispose();
    }

    private void Refresh(bool follow = true)
    {
        reveal |= follow;
        InvalidateVisual();
        ime.Notify();
    }

    internal void InputChanged()
    {
        preferredX = null;
        upstream = menu = false;
        status = "";
        Refresh();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (busy || e.Text is not { Length: > 0 } text) return;
        Editor.Insert(text);
        InputChanged();
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        EnsureRows();
        // Avalonia reports positive steps upwards, including fractional trackpad steps.
        scroll = Math.Clamp(scroll - e.Delta.Y * 48, 0, maxScroll);
        arranged = null;
        menu = false;
        e.Handled = true;
        Refresh(false);
    }

    private Button? ButtonAt(Point point) =>
        buttons.LastOrDefault(b => b.Bounds.Contains(point) && (!b.Id.StartsWith("task") || viewport.Contains(point)));

    internal void CancelPointer()
    {
        var pointer = pressedPointer;
        pressedPointer = null;
        pressedButton = null;
        dragging = false;
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (busy || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (pressedPointer != null) CancelPointer();
        Focus();
        ime.Finish();
        preferredX = null;
        upstream = false;
        status = "";
        var point = e.GetPosition(this);
        EnsureRows();
        pressedPointer = e.Pointer;
        pressedButton = ButtonAt(point)?.Id;
        if (pressedButton == null)
        {
            menu = false;
            if (viewport.Contains(point))
            {
                int pos = Hit(point);
                Editor.Move(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                if (e.ClickCount >= 2) SelectWord(pos);
                else dragging = true;
            }
        }
        e.Pointer.Capture(this);
        e.Handled = true;
        Refresh(pressedButton == null);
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
        string? id = ButtonAt(point)?.Id;
        Cursor = id != null ? handCursor : viewport.Contains(point) ? textCursor : null;
        if (hover != id) { hover = id; InvalidateVisual(); }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != pressedPointer) return;
        var button = pressedButton;
        var hit = ButtonAt(e.GetPosition(this));
        // A file picker or modal dialog must never open with the pointer captured.
        CancelPointer();
        e.Handled = true;
        if (busy || hit == null || hit.Id != button) return;
        bool closeMenu = menu && hit.Id == "kind";
        menu = false;
        if (!closeMenu) hit.Action?.Invoke();
        Refresh();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (busy) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.KeyModifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)
                    && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (Editor.Composition != null)
        {
            if (ctrl && e.Key is Key.B or Key.I or Key.E or Key.X or Key.Z or Key.Y) e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl) return;
        status = "";
        menu = false;
        if (e.Key is not (Key.Up or Key.Down)) preferredX = null;
        if (e.Key is not (Key.Up or Key.Down or Key.Home or Key.End)) upstream = false;
        switch (e.Key)
        {
            case Key.A when ctrl: Editor.Select(0, Length); break;
            case Key.Z when ctrl && !shift: Editor.Undo(); break;
            case Key.Z or Key.Y when ctrl: Editor.Redo(); break;
            case Key.B when ctrl: Editor.Toggle(Mark.Bold); break;
            case Key.I when ctrl: Editor.Toggle(Mark.Italic); break;
            case Key.E when ctrl: Editor.Toggle(Mark.Code); break;
            case Key.X when ctrl && shift: Editor.Toggle(Mark.Strike); break;
            case Key.S when ctrl: Save(shift); break;
            case Key.O when ctrl: Open(); break;
            case Key.N when ctrl: New(); break;
            case Key.C or Key.X when ctrl: Copy(e.Key == Key.X); break;
            case Key.V when ctrl: Paste(shift); break;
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
