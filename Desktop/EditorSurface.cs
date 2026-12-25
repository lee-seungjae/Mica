using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Platform.Storage;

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
    private (int Start, int End)? dragOrigin;
    private bool dragByParagraph;
    private (int Index, int Level)? pressedTask;
    private string? pressedLink;
    private string? hoveredLink;
    private IPointer? pressedPointer;
    private Editor? displayedEditor;

    public EditorSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragOverHandler(this, DragImages);
        DragDrop.AddDropHandler(this, DropImages);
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
            Editor.EndTyping();
            InvalidateVisual();
        };
        SizeChanged += (_, _) =>
        {
            if (resize != null) CancelPointer();
            arranged = null;
            upstream = false;
            Refresh(follow: false);
        };
    }

    internal void ReleaseResources()
    {
        foreach (var slot in figures.Values) slot.Dispose();
        figures.Clear();
        ReleaseImages();
        DiagramRenderer.Dispose();
        ClearLayoutCache();
        textCursor.Dispose();
        handCursor.Dispose();
        resizeCursor.Dispose();
    }

    internal void PrepareCommand()
    {
        CancelPointer();
        ime.Finish();
        Editor.EndTyping();
        ResetNavigation();
    }

    internal void ResetNavigation()
    {
        upstream = false;
        preferredX = null;
    }

    internal void OnEditorChanged()
    {
        if (resize != null) CancelPointer();
        if (!ReferenceEquals(arranged, Editor.Doc)) ShowLinkHint(null);
        if (!ReferenceEquals(displayedEditor, Editor))
        {
            ClearLayoutCache();
            ReleaseImages();
            scroll = 0;
        }
        if (!ReferenceEquals(arranged, Editor.Doc))
        {
            PruneFigures();
            ResetNavigation();
        }
        Refresh();
    }

    internal void UpdateSearch(double inset)
    {
        if (searchInset != inset)
        {
            searchInset = inset;
            arranged = null;
            Refresh();
        }
        else InvalidateVisual();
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
        if (resize != null) { e.Handled = true; return; }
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

    private (int Index, int Level)? TaskAt(Point point)
    {
        EnsureRows();
        if (!viewport.Contains(point)) return null;
        foreach (var (index, marker, x) in markers)
        {
            if (marker.Done != null && new Rect(x - 33, rows[index].MarkerY - 13, 26, 26).Contains(point))
                return (index, marker.Level);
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
            if (row.Bottom <= point.Y || row.Block.Cell != null && !row.CellBox.Contains(point)) continue;
            if (row.Figure != null) return null;
            if (row.ImageAt(point) is int at) return row.Block.Content.Styles[at].Link;
            int index = row.CharacterAt(point, out bool inside);
            if (!inside || (uint)index >= (uint)row.Block.Length) return null;
            var ink = row.Block.Content.Styles[index];
            return ink.Image == null ? ink.Link : null;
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
        dragOrigin = null;
        EndResize(false);
        if (pointer?.Captured == this) pointer.Capture(null);
    }

    private IStorageFile[] DroppedFiles(DragEventArgs e) => Model.Busy ? [] :
        e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().Where(file => ImageStore.Supported(file.Name)).ToArray() ?? [];

    private void DragImages(object? sender, DragEventArgs e)
    {
        e.DragEffects = DroppedFiles(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropImages(object? sender, DragEventArgs e)
    {
        var files = DroppedFiles(e);
        e.DragEffects = files.Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (files.Length == 0) return;
        Focus();
        ime.Finish();
        Model.DropImages(files, Hit(e.GetPosition(this), out _));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model.Busy || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (pressedPointer != null) CancelPointer();
        Focus();
        ime.Finish();
        preferredX = null;
        var point = e.GetPosition(this);
        if (e.KeyModifiers == KeyModifiers.None && BeginResize(point))
        {
            pressedPointer = e.Pointer;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (FigureAt(point) is int index)
        {
            var row = rows[index];
            Editor.Select(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Editor.Anchor : row.Start, row.Start + row.Block.Length);
            e.Handled = true;
            if (e.ClickCount == 2) DiagramRequested?.Invoke();
            return;
        }
        pressedPointer = e.Pointer;
        pressedTask = TaskAt(point);
        pressedLink = CommandModifier(e.KeyModifiers) ? LinkAt(point) : null;
        if (pressedTask == null && pressedLink == null)
        {
            dragging = true;
            if (e.ClickCount < 3 && ImageAt(point) is int at)
            {
                upstream = false;
                bool extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
                int anchor = extend ? Editor.Anchor : at;
                Editor.Select(anchor, anchor > at ? at : at + 1);
                if (e.ClickCount == 2 && !extend)
                {
                    CancelPointer();
                    e.Handled = true;
                    Model.ImageCommand();
                    return;
                }
                if (!extend) dragOrigin = (at, at + 1);
                dragByParagraph = false;
            }
            else if (e.ClickCount >= 2)
            {
                upstream = false;
                dragByParagraph = e.ClickCount >= 3;
                var range = HitRange(point, dragByParagraph);
                dragOrigin = range;
                Editor.Select(range.Start, range.End);
            }
            else
            {
                int pos = Hit(point, out bool trailing);
                MoveVisualCaret(pos, e.KeyModifiers.HasFlag(KeyModifiers.Shift), trailing);
            }
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (resize != null && pressedPointer == e.Pointer)
        {
            PreviewResize(point);
            e.Handled = true;
            return;
        }
        if (dragging && pressedPointer == e.Pointer && Editor.Composition == null)
        {
            if (dragOrigin is { } origin)
            {
                // 방향이 바뀌어도 처음 누른 단어나 문단은 온전히 선택한다.
                var range = HitRange(point, dragByParagraph);
                if (range.Start < origin.Start) Editor.Select(origin.End, range.Start);
                else Editor.Select(origin.Start, range.End);
                return;
            }
            int pos = Hit(point, out bool trailing);
            MoveVisualCaret(pos, true, trailing);
            return;
        }
        if (e.KeyModifiers == KeyModifiers.None && OnGrip(point))
        {
            ShowLinkHint(null);
            Cursor = resizeCursor;
            return;
        }
        var link = LinkAt(point);
        ShowLinkHint(link);
        bool hand = link != null && CommandModifier(e.KeyModifiers) || TaskAt(point) != null ||
            FigureAt(point) != null || ImageAt(point) != null;
        Cursor = hand ? handCursor : textCursor;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != pressedPointer) return;
        if (resize != null)
        {
            PreviewResize(e.GetPosition(this));
            EndResize(!Model.Busy);
        }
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
        else if (task is { } hit && TaskAt(e.GetPosition(this)) == hit)
            Editor.Check(hit.Index, hit.Level);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (resize != null)
        {
            if (e.Key == Key.Escape) CancelPointer();
            e.Handled = true;
            return;
        }
        if (Model.Busy) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = CommandModifier(e.KeyModifiers);
        if (Editor.Composition != null)
        {
            if (ctrl && e.Key is Key.B or Key.I or Key.E or Key.K or Key.X or Key.Z or Key.Y or Key.F or Key.H)
                e.Handled = true;
            if (e.Key == Key.Tab && (Editor.Current.InList || Editor.Current.Cell != null)) e.Handled = true;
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
            case Key.Back: Editor.Delete(true, byWord: ctrl); break;
            case Key.Delete when !ctrl && ime.ExpectingSelectionDelete && Editor.HasSelection:
                Editor.BeginImeReplacement();
                break;
            case Key.Delete: Editor.Delete(false, byWord: ctrl); break;
            case Key.F2 when Editor.SelectedImage != null:
            case Key.Enter when !ctrl && !shift && Editor.SelectedImage != null:
                Command(Model.ImageCommand); return;
            case Key.F2 when Editor.Current.IsMermaid:
            case Key.Enter when !ctrl && !shift && Editor.Current.IsMermaid:
                Command(() => DiagramRequested?.Invoke()); return;
            case Key.Enter: Editor.Enter(after: ctrl, lineBreak: shift); break;
            case Key.Tab when !ctrl && Editor.Current.Cell != null:
                Editor.TabCell(shift);
                break;
            case Key.Tab when !ctrl && Editor.Current.InList:
                if (shift) Command(Model.Outdent);
                else Command(Model.Indent);
                return;
            case Key.Tab when Editor.Current.Kind == Kind.Code && !Editor.Current.IsMermaid: Editor.Insert("    "); break;
            case Key.Escape: CancelPointer(); Editor.Move(Editor.Caret); break;
            case Key.Left or Key.Right:
                bool right = e.Key == Key.Right;
                if (!shift && Editor.HasSelection) Editor.Move(right ? Editor.End : Editor.Start);
                else Editor.Move(Editor.Step(right, byWord: ctrl), shift);
                break;
            case Key.Home or Key.End: MoveToEdge(e.Key == Key.End, ctrl, shift); break;
            case Key.Up or Key.Down: MoveVertical(e.Key == Key.Down, shift); break;
            default: return;
        }
        e.Handled = true;
    }
}
