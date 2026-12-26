namespace Oonmo;

public sealed partial class EditorSurface
{
    internal MainWindowViewModel Model { get; }
    public Editor Editor => Model.Editor;
    public int Length => Editor.Doc.Text.Length;
    private readonly ImeClient ime;
    private const string textCursor = "text", handCursor = "pointer";
    private bool dragging;
    private (int Start, int End)? dragOrigin;
    private bool dragByParagraph;
    private (int Index, int Level)? pressedTask;
    private string? pressedLink;
    private string? hoveredLink;
    private long? pressedPointer;
    private Editor? displayedEditor;

    private readonly Ref<Element> target = new();
    internal DrawingSurfaceElement? Element => target.Current as DrawingSurfaceElement;
    internal Rect Bounds => Element?.GetBoundingClientRect() ?? default;
    internal bool IsFocused => Element?.IsFocused == true;
    internal void Focus() => Element?.Focus();
    private string cursor = textCursor;
    internal string Cursor
    {
        get => cursor;
        private set
        {
            if (cursor == value) return;
            cursor = value;
            Element?.SetStyleOverride("cursor", value);
        }
    }
    private void InvalidateVisual() => Element?.InvalidatePaint();
    private Point Local(Point window) => window - Bounds.TopLeft;
    internal event Action? ScrollChanged;
    internal event Action? SlashTyped;

    internal void CommitText(string text)
    {
        if (text.StartsWith('/')) SlashTyped?.Invoke();
        Editor.Insert(text);
    }

    internal EditorSurface(MainWindowViewModel model)
    {
        Model = model;
        ime = new(this);
    }

    internal DrawingSurface View() => new(Render)
    {
        Ref = target, Id = "Editor", TabIndex = 0, AriaLabel = Editor.SourceMode ? "마크다운 소스 편집" : "문서 편집",
        Style = "display:block;width:100%;height:100%;cursor:text;",
        ClipToBounds = true, TextInputClient = ime,
        OnPointerDown = OnPointerPressed, OnPointerUp = OnPointerReleased, OnPointerMove = OnPointerMoved,
        OnPointerCancel = _ => CancelPointer(),
        OnPointerLeave = _ => { ShowLinkHint(null); HoverCopy(null); },
        OnKeyDown = OnKeyDown, OnDragOver = DragImages, OnDrop = DropImages,
        OnFocus = _ => InvalidateVisual(),
        OnBlur = _ =>
        {
            CancelPointer();
            ime.Finish();
            Editor.EndTyping();
            InvalidateVisual();
        },
        OnWheel = e =>
        {
            EnsureRows();
            if (!WheelTable(e)) ScrollOffset += e.DeltaY;
            e.PreventDefault();
        }
    };

    internal void OnLayout()
    {
        if (Element == null || Bounds.Size == arrangedSize) return;
        if (resize != null) CancelPointer();
        Refresh(follow: false);
    }

    internal void ReleaseResources()
    {
        ClearCopyFeedback();
        foreach (var slot in figures.Values) slot.Dispose();
        figures.Clear();
        ReleaseImages();
        DiagramRenderer.Dispose();
        ClearLayoutCache();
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
        if (resize != null || pressedCopy != null) CancelPointer();
        if (!ReferenceEquals(arranged, Editor.Doc)) ShowLinkHint(null);
        if (!ReferenceEquals(displayedEditor, Editor))
        {
            clickCount = 0;
            pans.Clear();
            ClearLayoutCache();
            ReleaseImages();
            scroll = 0;
        }
        if (!ReferenceEquals(arranged, Editor.Doc))
        {
            ClearCopyFeedback();
            PruneFigures();
            ResetNavigation();
        }
        // 속성만 바뀌었을 때 본문의 이전 캐럿으로 화면이 다시 내려가지 않게 한다.
        bool metadata = !Editor.SourceMode && arranged?.IsSource != true &&
            (arranged?.Frontmatter != null || Editor.Doc.Frontmatter != null) && arranged?.Preamble != Editor.Doc.Preamble;
        if (metadata) reveal = false;
        Refresh(follow: !metadata);
    }

    internal void UpdateSearch(float inset)
    {
        if (searchInset != inset)
        {
            searchInset = inset;
            arranged = null;
            Refresh();
        }
    }

    private void Refresh(bool follow = true)
    {
        displayedEditor = Editor;
        reveal |= follow;
        if (Element == null) return;
        EnsureRows();
        HoverCopy(null);
        ScrollChanged?.Invoke();
        InvalidateVisual();
        Element.NotifyTextInputStateChanged();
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
            // 한 행에서 글자 시작 높이는 셀마다 달라도 행 위쪽 경계는 같다.
            if (row.OuterTop > point.Y) break;
            if (row.Bottom <= point.Y || row.Block.Cell != null && !row.CellBox.Contains(point)) continue;
            if (row.Figure != null || row.Clipped(point)) return null;
            if (row.ImageAt(point) is int at) return row.Block.Content.Styles[at].Link;
            int index = row.CharacterAt(point, out bool inside);
            if (!inside || (uint)index >= (uint)row.Block.Length) return null;
            var ink = row.Block.Content.Styles[index];
            if (ink.Image != null) return null;
            if (ink.Link != null) return ink.Link;
            foreach (var url in row.Entry.AutoLinks)
                if (index >= url.Start && index < url.End) return url.Address;
            return null;
        }
        return null;
    }

    private void ShowLinkHint(string? url)
    {
        if (hoveredLink == url) return;
        hoveredLink = url;
        string modifier = OperatingSystem.IsMacOS() ? "⌘" : "Ctrl";
        Model.ShowHint(url == null ? null : LinkAddress.Parse(url) switch
        {
            null => $"열 수 없는 주소   {url}",
            { Anchor: not null } => $"{modifier}+클릭으로 이동   {url}",
            { Mail: not null } => $"{modifier}+클릭으로 메일 쓰기   {url}",
            _ => $"{modifier}+클릭으로 열기   {url}"
        });
    }

    internal void RevealHeading(int index) =>
        ScrollOffset += GetBlockBounds(index).Top - searchInset - 16;

    internal void CancelPointer()
    {
        var pointer = pressedPointer;
        pressedPointer = null;
        if (slider != null) { slider = null; InvalidateVisual(); }
        pressedTask = null;
        pressedLink = null;
        pressedCopy = null;
        dragging = false;
        dragOrigin = null;
        EndResize(false);
        if (pointer is long id && Element?.HasPointerCapture(id) == true) Element.ReleasePointerCapture(id);
    }

    private StorageFile[] DroppedFiles(DragEvent e) => Model.Busy || Editor.SourceMode ? [] :
        e.Data.Files?.Where(file => ImageStore.Supported(file.Name)).ToArray() ?? [];

    private void DragImages(DragEvent e)
    {
        if (DroppedFiles(e).Length == 0) return;
        e.Effect = DragDropEffects.Copy;
        e.PreventDefault();
    }

    private void DropImages(DragEvent e)
    {
        var files = DroppedFiles(e);
        DragImages(e);
        if (files.Length == 0) return;
        Focus();
        ime.Finish();
        Model.DropImages(files, Hit(Local(e.Position), out _));
    }

    private TimeSpan lastDown;
    private Point lastPoint;
    private int clickCount;

    // AwAUI는 버튼을 놓을 때 ClickCount를 계산한다. 단어·문단 드래그에는 누르는 시점의 횟수가 필요하다.
    private void CountPress(PointerEvent e)
    {
        var settings = Element!.Root!.Host!.PlatformSettings;
        var distance = settings?.DoubleClickDistance ?? 4;
        var delta = e.Timestamp - lastDown;
        bool repeat = lastDown != default && delta >= TimeSpan.Zero &&
            delta <= (settings?.DoubleClickTime ?? TimeSpan.FromMilliseconds(500)) &&
            Math.Abs(e.Position.X - lastPoint.X) <= distance && Math.Abs(e.Position.Y - lastPoint.Y) <= distance;
        clickCount = repeat ? Math.Min(3, clickCount + 1) : 1;
        lastPoint = e.Position;
        lastDown = e.Timestamp;
    }

    private void OnPointerPressed(PointerEvent e)
    {
        if (Model.Busy) return;
        if (pressedPointer != null) CancelPointer();
        EnsureRows();
        if (e.Button is PointerButtons.Left or PointerButtons.Right && FrontPressed(e)) return;
        if (e.Button != PointerButtons.Left) return;
        if (BeginSlide(Local(e.Position), e.PointerId)) { e.PreventDefault(); return; }
        if (CopyButtonAt(Local(e.Position)) is int code)
        {
            pressedCopy = code;
            pressedPointer = e.PointerId;
            Element!.SetPointerCapture(e.PointerId);
            e.PreventDefault();
            return;
        }
        CountPress(e);
        Focus();
        ime.Finish();
        preferredX = null;
        var point = Local(e.Position);
        if (e.Modifiers == KeyModifiers.None && BeginResize(point))
        {
            pressedPointer = e.PointerId;
            Element!.SetPointerCapture(e.PointerId);
            e.PreventDefault();
            return;
        }
        if (FigureAt(point) is int index)
        {
            var row = rows[index];
            Editor.Select(e.Modifiers.HasFlag(KeyModifiers.Shift) ? Editor.SelectionOrigin : row.Start, row.Start + row.Block.Length);
            e.PreventDefault();
            if (clickCount == 2) DiagramRequested?.Invoke();
            return;
        }
        pressedPointer = e.PointerId;
        pressedTask = TaskAt(point);
        pressedLink = CommandModifier(e.Modifiers) ? LinkAt(point) : null;
        if (pressedTask == null && pressedLink == null)
        {
            dragging = true;
            if (clickCount < 3 && ImageAt(point) is int at)
            {
                upstream = false;
                bool extend = e.Modifiers.HasFlag(KeyModifiers.Shift);
                int anchor = extend ? Editor.SelectionOrigin : at;
                SelectByPointer(anchor, anchor > at ? at : at + 1, point);
                if (clickCount == 2 && !extend)
                {
                    CancelPointer();
                    e.PreventDefault();
                    Model.ImageCommand();
                    return;
                }
                if (!extend) dragOrigin = (at, at + 1);
                dragByParagraph = false;
            }
            else if (clickCount >= 2)
            {
                upstream = false;
                dragByParagraph = clickCount >= 3;
                var range = HitRange(point, dragByParagraph);
                dragOrigin = range;
                Editor.Select(range.Start, range.End);
            }
            else
            {
                int pos = Hit(point, out bool trailing);
                MoveVisualCaret(pos, e.Modifiers.HasFlag(KeyModifiers.Shift), trailing, point);
            }
        }
        Element!.SetPointerCapture(e.PointerId);
        e.PreventDefault();
    }

    private void OnPointerMoved(PointerEvent e)
    {
        var point = Local(e.Position);
        if (slider is { } slide && pressedPointer == e.PointerId)
        {
            Slide(slide.Pan, slide.Offset + (point.X - slide.Start) * slide.Pan.Maximum / slide.Pan.Travel);
            e.PreventDefault();
            return;
        }
        if (resize != null && pressedPointer == e.PointerId)
        {
            PreviewResize(point);
            e.PreventDefault();
            return;
        }
        if (dragging && pressedPointer == e.PointerId && Editor.Composition == null)
        {
            if (dragOrigin is { } origin)
            {
                // 방향이 바뀌어도 처음 누른 단어나 문단은 온전히 선택한다.
                var range = HitRange(point, dragByParagraph);
                if (range.Start < origin.Start) SelectByPointer(origin.End, range.Start, point);
                else SelectByPointer(origin.Start, range.End, point);
                return;
            }
            int pos = Hit(point, out bool trailing);
            MoveVisualCaret(pos, true, trailing, point);
            return;
        }
        HoverCopy(CopyButtonAt(point));
        if (hoveredCopy != null)
        {
            ShowLinkHint(null);
            Cursor = handCursor;
            return;
        }
        if (e.Modifiers == KeyModifiers.None && OnGrip(point))
        {
            ShowLinkHint(null);
            Cursor = resizeCursor;
            return;
        }
        if (FrontContains(point) || pans.Values.Any(p => p.Track(scroll).Contains(point)))
        {
            ShowLinkHint(null);
            Cursor = handCursor;
            return;
        }
        var link = LinkAt(point);
        ShowLinkHint(link);
        bool hand = link != null && CommandModifier(e.Modifiers) || TaskAt(point) != null ||
            FigureAt(point) != null || ImageAt(point) != null;
        Cursor = hand ? handCursor : textCursor;
    }

    private void OnPointerReleased(PointerEvent e)
    {
        if (e.PointerId != pressedPointer) return;
        if (resize != null)
        {
            PreviewResize(Local(e.Position));
            EndResize(!Model.Busy);
        }
        var task = pressedTask;
        var link = pressedLink;
        var code = pressedCopy;
        CancelPointer();
        e.PreventDefault();
        if (Model.Busy) return;
        if (code is int index && CopyButtonAt(Local(e.Position)) == index)
        {
            ClearCopyFeedback();
            Model.CopyCode(index, () => ShowCopied(index));
        }
        else if (link != null && LinkAt(Local(e.Position)) == link)
        {
            ShowLinkHint(null);
            Model.OpenLink(link);
        }
        else if (task is { } hit && TaskAt(Local(e.Position)) == hit)
            Editor.Check(hit.Index, hit.Level);
    }

    private void OnKeyDown(KeyEvent e)
    {
        if (resize != null)
        {
            if (e.PhysicalKey == PhysicalKey.Escape) CancelPointer();
            e.PreventDefault();
            return;
        }
        if (Model.Busy || e.Modifiers.HasFlag(KeyModifiers.AltGraph)) return;
        bool shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = CommandModifier(e.Modifiers);
        if (Editor.Composition != null || e.IsComposing)
        {
            if (e.PhysicalKey == PhysicalKey.Escape)
            {
                ime.SetComposition("", default);
                Element?.ResetTextInputComposition();
            }
            e.PreventDefault();
            return;
        }
        if (e.PhysicalKey is PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight or PhysicalKey.ControlLeft or PhysicalKey.ControlRight) return;
        bool vertical = e.PhysicalKey is PhysicalKey.ArrowUp or PhysicalKey.ArrowDown or PhysicalKey.PageUp or PhysicalKey.PageDown;
        if (!vertical) preferredX = null;
        if (!vertical && e.PhysicalKey is not (PhysicalKey.Home or PhysicalKey.End)) upstream = false;
        void Command(Action command)
        {
            e.PreventDefault();
            command();
        }
        if (Editor.SourceMode && ctrl && (e.PhysicalKey is PhysicalKey.KeyB or PhysicalKey.KeyI or
            PhysicalKey.KeyE or PhysicalKey.KeyK || shift && e.PhysicalKey == PhysicalKey.KeyX))
        {
            e.PreventDefault();
            return;
        }
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyA when ctrl: Editor.Select(0, Length); break;
            case PhysicalKey.KeyZ when ctrl && !shift: Command(Model.Undo); return;
            case PhysicalKey.KeyZ or PhysicalKey.KeyY when ctrl: Command(Model.Redo); return;
            case PhysicalKey.KeyB when ctrl: Command(() => Model.Toggle(Mark.Bold)); return;
            case PhysicalKey.KeyI when ctrl: Command(() => Model.Toggle(Mark.Italic)); return;
            case PhysicalKey.KeyE when ctrl: Command(() => Model.Toggle(Mark.Code)); return;
            case PhysicalKey.KeyK when ctrl && !shift: Command(Model.EditLink); return;
            case PhysicalKey.KeyX when ctrl && shift: Command(() => Model.Toggle(Mark.Strike)); return;
            case PhysicalKey.KeyS when ctrl: Command(() => Model.SaveDocument(shift)); return;
            case PhysicalKey.Insert when ctrl && !shift:
            case PhysicalKey.KeyC or PhysicalKey.KeyX when ctrl: Command(() => Model.Copy(e.PhysicalKey == PhysicalKey.KeyX)); return;
            case PhysicalKey.Insert when e.Modifiers == KeyModifiers.Shift: Command(() => Model.Paste(false)); return;
            case PhysicalKey.KeyV when ctrl: Command(() => Model.Paste(shift)); return;
            case PhysicalKey.Backspace: Editor.Delete(true, byWord: ctrl); break;
            case PhysicalKey.Delete: Editor.Delete(false, byWord: ctrl); break;
            case PhysicalKey.F2 when Editor.SelectedImage != null:
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when !ctrl && !shift && Editor.SelectedImage != null:
                Command(Model.ImageCommand); return;
            case PhysicalKey.F2 when Editor.Current.IsMermaid:
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter when !ctrl && !shift && Editor.Current.IsMermaid:
                Command(() => DiagramRequested?.Invoke()); return;
            case PhysicalKey.Enter or PhysicalKey.NumpadEnter: Editor.Enter(after: ctrl, lineBreak: shift); break;
            case PhysicalKey.Tab when !ctrl && Editor.SourceMode:
                Editor.Insert("    ", false);
                break;
            case PhysicalKey.Tab when !ctrl && Editor.Current.Cell != null:
                Editor.TabCell(shift);
                break;
            case PhysicalKey.Tab when !ctrl && Editor.Current.InList:
                if (shift) Command(Model.Outdent);
                else Command(Model.Indent);
                return;
            case PhysicalKey.Tab when Editor.Current.Kind == Kind.Code && !Editor.Current.IsMermaid: Editor.Insert("    "); break;
            case PhysicalKey.Escape: CancelPointer(); Editor.Move(Editor.Caret); break;
            case PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight:
                bool right = e.PhysicalKey == PhysicalKey.ArrowRight;
                if (!shift && Editor.HasSelection) Editor.Move(right ? Editor.End : Editor.Start);
                else Editor.Move(Editor.Step(right, byWord: ctrl), shift);
                break;
            case PhysicalKey.Home or PhysicalKey.End: MoveToEdge(e.PhysicalKey == PhysicalKey.End, ctrl, shift); break;
            case PhysicalKey.ArrowUp or PhysicalKey.ArrowDown: MoveVertical(e.PhysicalKey == PhysicalKey.ArrowDown, shift); break;
            case PhysicalKey.PageUp or PhysicalKey.PageDown when !e.Modifiers.HasFlag(KeyModifiers.Alt):
                MovePage(e.PhysicalKey == PhysicalKey.PageDown, shift);
                break;
            default: return;
        }
        e.PreventDefault();
    }
}
