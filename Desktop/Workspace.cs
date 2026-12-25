using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using AwAUI.Text;
using System.Text;

namespace Mica;

public sealed partial class Workspace : Component, ITextInputClient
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
    private Document saved;
    private StorageFile? file;
    private string name = "제주 여행.md", status = "";
    private bool bom, busy, dragging, reveal = true, menu;
    private readonly Ref<Element> surface = new();
    private int revision;
    private float scroll, maxScroll;
    private (float X, TextAffinity Affinity)? vertical;
    private string? hover;
    private bool Dirty => Editor.Doc != saved;
    public Workspace() => saved = Editor.Doc;

    protected override Node Build() => new DrawingSurface(Draw)
    {
        Style = "width:100%;height:100%;display:block;outline:none;",
        TabIndex = 0,
        Ref = surface,
        TextInputClient = this,
        PaintVersion = revision,
        OnPointerDown = Down,
        OnPointerMove = MovePointer,
        OnPointerUp = e => { dragging = false; e.CurrentTarget?.ReleasePointerCapture(e.PointerId); },
        OnPointerCancel = _ => dragging = false,
        OnPointerLeave = _ => { hover = null; Refresh(false); },
        OnKeyDown = HandleKey,
        OnWheel = e =>
        {
            // AwAUI dispatches viewport deltas in logical pixels, including line-mode wheels.
            scroll = Math.Clamp(scroll + e.DeltaY, 0, maxScroll);
            menu = false;
            e.PreventDefault();
            Refresh(false);
        },
        OnFocus = _ => Refresh(false),
        OnBlur = _ => { Editor.FinishComposition(); dragging = false; Refresh(false); }
    };

    protected override void OnMount()
    {
        if (HostWindow is { } window) window.ClosingRequested += Closing;
        surface.Current?.Focus();
    }
    protected override void OnUnmount()
    {
        if (HostWindow is { } window) window.ClosingRequested -= Closing;
    }
    private bool discard;
    private void Closing(WindowClosingEventArgs e)
    {
        if (discard || !Dirty && !busy) return;
        e.Cancel = true;
        if (!busy) Run(async () =>
        {
            if (await ConfirmDiscard())
            {
                discard = true;
                HostWindow?.Close();
            }
        });
    }

    private void Refresh(bool follow = true)
    {
        reveal |= follow;
        revision++;
        if (surface.Current is DrawingSurfaceElement canvas) canvas.InvalidatePaint();
        else if (IsMounted) Invalidate();
        if (follow) Platform.Owner?.TextInput?.NotifyStateChanged();
    }

    private void Down(PointerEvent e)
    {
        if (busy || e.Button != PointerButtons.Left) return;
        surface.Current?.Focus();
        Editor.FinishComposition();
        vertical = null;
        status = "";
        var hit = buttons.LastOrDefault(b => b.Bounds.Contains(e.Position));
        bool open = menu;
        menu = false;
        if (hit != null)
        {
            hit.Action();
            if (hit.Id == "kind" && open) menu = false;
        }
        else if (viewport.Contains(e.Position) && rows.Count > 0)
        {
            int pos = Hit(e.Position);
            Editor.Move(pos, e.Modifiers.HasFlag(KeyModifiers.Shift));
            if (e.ClickCount >= 2)
            {
                var row = rows[Editor.Row];
                var word = row.Layout.GetWordAt(pos - row.Start);
                Editor.Select(row.Start + word.Start, row.Start + word.End);
            }
            else
            {
                dragging = true;
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
            }
        }
        Refresh();
    }

    private void MovePointer(PointerEvent e)
    {
        if (dragging && e.Buttons.HasFlag(PointerButtons.Left))
        {
            Editor.Move(Hit(e.Position), true);
            Refresh();
            return;
        }
        string? id = buttons.LastOrDefault(b => b.Bounds.Contains(e.Position))?.Id;
        if (hover != id) { hover = id; Refresh(false); }
    }

    private void HandleKey(KeyEvent e)
    {
        if (busy || e.IsComposing || Editor.Composition != null) return;
        bool shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = e.HasPrimaryModifier;
        status = "";
        if (menu) menu = false;
        if (e.PhysicalKey is not (PhysicalKey.ArrowUp or PhysicalKey.ArrowDown or PhysicalKey.ShiftLeft or PhysicalKey.ShiftRight))
            vertical = null;
        switch (e.PhysicalKey)
        {
            case PhysicalKey.KeyA when ctrl: Editor.Select(0, Length); break;
            case PhysicalKey.KeyZ when ctrl && !shift: Editor.Undo(); break;
            case PhysicalKey.KeyZ or PhysicalKey.KeyY when ctrl: Editor.Redo(); break;
            case PhysicalKey.KeyB when ctrl: Editor.Toggle(Mark.Bold); break;
            case PhysicalKey.KeyI when ctrl: Editor.Toggle(Mark.Italic); break;
            case PhysicalKey.KeyE when ctrl: Editor.Toggle(Mark.Code); break;
            case PhysicalKey.KeyX when ctrl && shift: Editor.Toggle(Mark.Strike); break;
            case PhysicalKey.KeyS when ctrl: Save(shift); break;
            case PhysicalKey.KeyO when ctrl: Open(); break;
            case PhysicalKey.KeyN when ctrl: New(); break;
            case PhysicalKey.KeyC or PhysicalKey.KeyX when ctrl:
                if (Editor.HasSelection) Run(async () =>
                {
                    if (await Platform.Clipboard.SetTextAsync(Editor.SelectedText) && e.PhysicalKey == PhysicalKey.KeyX)
                        Editor.Insert("");
                });
                break;
            case PhysicalKey.KeyV when ctrl:
                Run(async () =>
                {
                    if (await Platform.Clipboard.GetTextAsync() is not { Length: > 0 } text) return;
                    if (shift) Editor.Insert(text, false);
                    else Editor.Paste(text);
                });
                break;
            case PhysicalKey.Backspace: Editor.Delete(true); break;
            case PhysicalKey.Delete: Editor.Delete(false); break;
            case PhysicalKey.NumpadEnter or PhysicalKey.Enter: Editor.Enter(after: ctrl, lineBreak: shift); break;
            case PhysicalKey.Tab when Editor.Current.Kind == Kind.Code: Editor.Insert("    "); break;
            case PhysicalKey.Escape: Editor.Move(Editor.Caret); break;
            case PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight:
                bool right = e.PhysicalKey == PhysicalKey.ArrowRight;
                if (!shift && Editor.HasSelection) Editor.Move(right ? Editor.End : Editor.Start);
                else if (ctrl && Editor.Row < rows.Count)
                {
                    var line = rows[Editor.Row];
                    int pos = line.Layout.Move(new(Editor.Caret - line.Start), right ? CaretMove.WordEnd : CaretMove.WordStart).Offset;
                    Editor.Move(line.Start + pos == Editor.Caret ? Editor.Step(right) : line.Start + pos, shift);
                }
                else Editor.Move(Editor.Step(right), shift);
                break;
            case PhysicalKey.Home or PhysicalKey.End:
                bool end = e.PhysicalKey == PhysicalKey.End;
                if (ctrl) Editor.Move(end ? Length : 0, shift);
                else if (Editor.Row < rows.Count)
                {
                    var line = rows[Editor.Row];
                    Editor.Move(line.Start + line.Layout.Move(new(Editor.Caret - line.Start), end ? CaretMove.LineEnd : CaretMove.LineStart).Offset, shift);
                }
                break;
            case PhysicalKey.ArrowUp or PhysicalKey.ArrowDown:
                MoveVertical(e.PhysicalKey == PhysicalKey.ArrowDown, shift);
                break;
            default: return;
        }
        e.PreventDefault();
        Refresh();
    }

    private void MoveVertical(bool down, bool extend)
    {
        int index = Editor.Row;
        if (index >= rows.Count) return;
        var row = rows[index];
        var caret = GetCaretRect();
        float x = vertical?.X ?? caret.X;

        // Pick the adjacent visual line directly. A global pointer hit test can
        // resolve back to the same block when a compact blank line overlaps it.
        int line = 0;
        while (line + 1 < row.Layout.LineCount && row.Layout.GetLine(line + 1).Top <= caret.Center.Y - row.Y)
            line++;
        int step = down ? 1 : -1;
        line += step;
        if (line < 0 || line >= row.Layout.LineCount)
        {
            index += step;
            if (index < 0 || index >= rows.Count) return;
            row = rows[index];
            line = down ? 0 : row.Layout.LineCount - 1;
        }
        var pos = row.Layout.HitTestLine(line, x - row.X);
        vertical = (x, pos.Affinity);
        Editor.Move(row.Start + Math.Min(pos.Offset, row.Block.Length), extend);
    }

    private async void Run(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        try { await action(); }
        catch (Exception ex) { status = "오류  " + ex.Message; }
        finally { busy = false; if (IsMounted) Refresh(); }
    }
    private Task<bool> ConfirmDiscard() => !Dirty ? Task.FromResult(true) :
        Platform.Dialogs.ConfirmAsync("저장하지 않은 변경 사항", "변경 사항을 버릴까요?", "버리기", "취소", true);

    private FilePickerOptions OptionsFor(string title) => new()
    {
        Title = title,
        DefaultExtension = "md",
        SuggestedFileName = name,
        Owner = Platform.Owner,
        FileTypes = { new FilePickerFileType("Markdown") { Patterns = { "*.md", "*.markdown" } } }
    };
    private void Load(StorageFile? target, string text, bool hasBom)
    {
        Editor = new(Markdown.Read(text));
        file = target;
        name = file?.Name ?? "제목 없음.md";
        bom = hasBom;
        saved = Editor.Doc;
        scroll = 0;
    }
    private void New() => Run(async () => { if (await ConfirmDiscard()) Load(null, "", false); });
    private void Open() => Run(async () =>
    {
        if (!await ConfirmDiscard()) return;
        if (await Platform.Files.OpenFileAsync(OptionsFor("열기")) is not { } target) return;
        await using var stream = await target.OpenReadAsync();
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
        string text = await reader.ReadToEndAsync();
        bool hasBom = text.StartsWith('\uFEFF');
        Load(target, hasBom ? text[1..] : text, hasBom);
    });
    private void Save(bool saveAs = false) => Run(async () =>
    {
        var target = saveAs ? null : file;
        target ??= await Platform.Files.SaveFileAsync(OptionsFor("저장"));
        if (target == null) return;
        var snapshot = Editor.Doc;
        var data = new UTF8Encoding(false, true).GetBytes((bom ? "\uFEFF" : "") + Markdown.Write(snapshot));
        await using (var stream = await target.OpenWriteAsync())
        {
            if (stream.CanSeek) stream.SetLength(0);
            await stream.WriteAsync(data);
        }
        file = target;
        name = target.Name;
        saved = snapshot;
        status = "저장 완료";
    });

    public TextInputOptions Options => new(multiline: true, autoCorrect: false);
    public int Length => Editor.Doc.Text.Length;
    public TextInputRange Selection
    {
        get => new(Editor.Start, Editor.End);
        set { vertical = null; Editor.Select(value.Start, value.End); Refresh(); }
    }
    public TextInputRange? Composition => Editor.Composition is { } c ? new(c.Start, c.End) : null;
    public string GetText(TextInputRange range)
    {
        var r = range.Clamp(Length);
        return Editor.Doc.Text[r.Start..r.End];
    }
    public void SetComposition(string text, TextInputRange selection)
    {
        if (busy) return;
        vertical = null;
        Editor.Compose(text, selection.Start, selection.End);
        Refresh();
    }
    public void Commit(string text)
    {
        if (busy) return;
        status = "";
        vertical = null;
        menu = false;
        Editor.Insert(text);
        Refresh();
    }
    public void ReplaceRange(TextInputRange range, string text)
    {
        if (busy) return;
        vertical = null;
        Editor.FinishComposition();
        Editor.Select(range.Start, range.End);
        Editor.Insert(text);
        Refresh();
    }
}
