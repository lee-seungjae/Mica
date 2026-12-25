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
    private string? pressedLink;
    private string? hoveredLink;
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
        PointerExited += (_, _) => ShowLinkHint(null);
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) =>
        {
            CancelPointer();
            ime.Finish();
            InvalidateVisual();
        };
        SizeChanged += (_, _) =>
        {
            arranged = null;
            upstream = false;
            Refresh(follow: false);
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
        ResetNavigation();
    }

    internal void ResetNavigation()
    {
        upstream = false;
        preferredX = null;
    }

    internal void OnEditorChanged()
    {
        if (!ReferenceEquals(arranged, Editor.Doc)) ShowLinkHint(null);
        if (!ReferenceEquals(displayedEditor, Editor))
        {
            ClearLayoutCache();
            scroll = 0;
        }
        if (!ReferenceEquals(arranged, Editor.Doc)) ResetNavigation();
        Refresh();
    }

    private void Refresh(bool follow = true)
    {
        displayedEditor = Editor;
        reveal |= follow;
        // 입력 처리나 레이아웃 계산 중에 스크롤 범위를 갱신한다.
        // Render에서 바인딩된 ScrollBar를 갱신하면 Avalonia가 화면을 그리는 도중에 시각적 트리가 바뀐다.
        EnsureRows();
        SetAndRaise(ScrollMaximumProperty, ref publishedMaximum, maxScroll);
        SetAndRaise(ScrollOffsetProperty, ref publishedOffset, scroll);
        InvalidateVisual();
        ime.Notify();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (Model.Busy || e.Text is not { Length: > 0 } text) return;
        Editor.Insert(text);
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        EnsureRows();
        // Avalonia에서는 위로 스크롤할 때 양수가 들어온다. 트랙패드는 소수 단위로도 입력된다.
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

    private static bool CommandModifier(KeyModifiers modifiers) =>
        modifiers.HasFlag(OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control)
        && !modifiers.HasFlag(KeyModifiers.Alt);

    private string? LinkAt(Point point)
    {
        EnsureRows();
        if (!viewport.Contains(point)) return null;
        // 캐럿은 글자 사이에 놓이지만 링크는 글자의 오른쪽 절반을 눌러도 같은 주소를 가리킨다.
        foreach (var row in rows)
        {
            if (row.Y > point.Y) break;
            if (row.Bottom <= point.Y) continue;
            var hit = row.Layout.HitTestPoint(new Point(point.X - row.X, point.Y - row.Y));
            int index = hit.CharacterHit.FirstCharacterIndex;
            return hit.IsInside && (uint)index < (uint)row.Block.Length ? row.Block.Content.Styles[index].Link : null;
        }
        return null;
    }

    private void ShowLinkHint(string? url)
    {
        if (hoveredLink == url) return;
        hoveredLink = url;
        string modifier = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl";
        Model.ShowHint(url == null ? null : MainWindowViewModel.WebAddress(url) == null
            ? $"열 수 없는 주소   {url}" : $"{modifier}+클릭으로 열기   {url}");
    }

    internal void CancelPointer()
    {
        var pointer = pressedPointer;
        pressedPointer = null;
        pressedTask = null;
        pressedLink = null;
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
        var point = e.GetPosition(this);
        pressedPointer = e.Pointer;
        pressedTask = TaskAt(point);
        pressedLink = CommandModifier(e.KeyModifiers) ? LinkAt(point) : null;
        if (pressedTask == null && pressedLink == null)
        {
            int pos = Hit(point, out bool trailing);
            if (e.ClickCount >= 2) SelectWord(pos);
            else
            {
                MoveVisualCaret(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift), trailing);
                dragging = true;
            }
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (dragging && pressedPointer == e.Pointer && Editor.Composition == null)
        {
            int pos = Hit(point, out bool trailing);
            MoveVisualCaret(pos, true, trailing);
            return;
        }
        var link = LinkAt(point);
        ShowLinkHint(link);
        Cursor = link != null && CommandModifier(e.KeyModifiers) || TaskAt(point) != null ? handCursor : textCursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != pressedPointer) return;
        var task = pressedTask;
        var link = pressedLink;
        CancelPointer();
        e.Handled = true;
        if (Model.Busy) return;
        if (link != null && LinkAt(e.GetPosition(this)) == link)
        {
            ShowLinkHint(null);
            Model.OpenLink(link);
        }
        else if (task is int index && TaskAt(e.GetPosition(this)) == index)
            Editor.Check(index);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Model.Busy) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = CommandModifier(e.KeyModifiers);
        if (Editor.Composition != null)
        {
            if (ctrl && e.Key is Key.B or Key.I or Key.E or Key.K or Key.X or Key.Z or Key.Y) e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl) return;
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
            case Key.K when ctrl && !shift: Command(Model.EditLink); return;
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
    }

    // 결합 문자와 여러 문자가 결합된 이모지도 한 글자로 처리한다.
    private static int WordClass(string text, int i) =>
        char.IsWhiteSpace(text, i) ? 0 : char.IsLetterOrDigit(text, i) || text[i] == '_' ? 1 : 2;

    private void SelectWord(int position)
    {
        upstream = false;
        var (row, offset) = Editor.Doc.Locate(position);
        var block = Editor.Doc.Blocks[row];
        if (block.Length == 0) { Editor.Move(position); return; }
        var start = position - offset;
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
