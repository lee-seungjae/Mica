using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Mica.ImeProbe;

public sealed class EditorSurface : Control
{
    public const string Sample = "첫 번째 문단\n\n마지막 **문단**";
    internal static readonly FontFamily Fonts = new("Malgun Gothic, Apple SD Gothic Neo, Noto Sans CJK KR, Segoe UI");
    private const double Size = 24, Padding = 20;
    private static readonly IBrush InkBrush = new SolidColorBrush(Color.Parse("#192F3D"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#007C78"));
    private static readonly IBrush Highlight = new SolidColorBrush(Color.Parse("#C7EBE7"));
    private readonly ImeClient ime;
    private bool dragging;

    public Editor Model { get; private set; } = NewSample();
    public event Action? Changed;

    private static Editor NewSample()
    {
        var editor = new Editor(Markdown.Read(Sample));
        editor.Select(0, editor.Doc.Text.Length);
        return editor;
    }

    public EditorSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        ime = new ImeClient(this);
        TextInputMethodClientRequested += (_, e) => e.Client = ime;
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) => { dragging = false; ime.Blur(); InvalidateVisual(); };
        PointerCaptureLost += (_, _) => dragging = false;
    }

    internal void Refresh()
    {
        InvalidateVisual();
        Changed?.Invoke();
        ime.Notify();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text) return;
        Model.Insert(text);
        Refresh();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (Model.Composition != null)
        {
            // Let the IME finish. Formatting or undo on a temporary selection would
            // invalidate the composition range and its original undo snapshot.
            if (ctrl && e.Key is Key.B or Key.Z or Key.Y) e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.F5: Model = NewSample(); break;
            case Key.A when ctrl: Model.Select(0, Model.Doc.Text.Length); break;
            case Key.B when ctrl: Model.Toggle(Mark.Bold); break;
            case Key.Z when ctrl && !shift: Model.Undo(); break;
            case Key.Y or Key.Z when ctrl: Model.Redo(); break;
            case Key.Enter: Model.Enter(lineBreak: shift); break;
            case Key.Back: Model.Delete(true); break;
            case Key.Delete when ime.ExpectingSelectionDelete && Model.HasSelection:
                Model.BeginImeReplacement();
                break;
            case Key.Delete: Model.Delete(false); break;
            case Key.Left or Key.Right:
                bool right = e.Key == Key.Right;
                int pos = !shift && Model.HasSelection ? (right ? Model.End : Model.Start) : Model.Step(right);
                Model.Move(pos, shift);
                break;
            case Key.Home: Model.Move(ctrl ? 0 : Model.Doc.Start(Model.Row), shift); break;
            case Key.End: Model.Move(ctrl ? Model.Doc.Text.Length : Model.Doc.Start(Model.Row) + Model.Current.Length, shift); break;
            default: return;
        }
        Refresh();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        if (Model.Composition != null) return;
        Model.Move(Locate(e), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        dragging = true;
        e.Pointer.Capture(this);
        Refresh();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (!dragging || Model.Composition != null) return;
        Model.Move(Locate(e), true);
        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        dragging = false;
        e.Pointer.Capture(null);
    }

    // The same layout produces glyphs, selection, pointer offsets and the IME caret.
    private TextLayout Layout()
    {
        var runs = new List<ValueSpan<TextRunProperties>>();
        int offset = 0;
        foreach (var block in Model.Doc.Blocks)
        {
            foreach (var (start, end, ink) in block.Content.Runs())
            {
                if (ink.Marks == Mark.Plain) continue;
                var face = new Typeface(Fonts, ink.Has(Mark.Italic) ? FontStyle.Italic : FontStyle.Normal,
                    ink.Has(Mark.Bold) ? FontWeight.Bold : FontWeight.Normal);
                var style = new GenericTextRunProperties(face, Size, foregroundBrush: InkBrush,
                    backgroundBrush: ink.Has(Mark.Code) ? Brushes.Lavender : null);
                runs.Add(new(offset + start, end - start, style));
            }
            offset += block.Length + 1;
        }
        return new TextLayout(Model.Doc.Text, new Typeface(Fonts), Size, InkBrush,
            textWrapping: TextWrapping.Wrap, maxWidth: Math.Max(1, Bounds.Width - Padding * 2),
            textStyleOverrides: runs);
    }

    private Point Origin(TextLayout layout)
    {
        var caret = layout.HitTestTextPosition(Model.Caret);
        return new Point(Padding, Math.Min(Padding, Bounds.Height - Padding - caret.Bottom));
    }

    private int Locate(PointerEventArgs e)
    {
        using var layout = Layout();
        return layout.HitTestPoint(e.GetPosition(this) - Origin(layout)).TextPosition;
    }

    internal Rect CursorRectangle
    {
        get
        {
            using var layout = Layout();
            return CaretRect(layout);
        }
    }

    private Rect CaretRect(TextLayout layout)
    {
        var hit = layout.HitTestTextPosition(Model.Caret);
        var origin = Origin(layout);
        return new Rect(origin.X + hit.X, origin.Y + hit.Y, 1.5, hit.Height);
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Brushes.White, new Pen(IsFocused ? Accent : Brushes.LightGray, 1.5),
            new Rect(Bounds.Size).Deflate(1), 8, 8);
        using var layout = Layout();
        var origin = Origin(layout);
        if (Model.HasSelection)
            foreach (var box in layout.HitTestTextRange(Model.Start, Model.End - Model.Start))
                context.FillRectangle(Highlight, box.Translate(origin));
        layout.Draw(context, origin);
        if (Model.Composition is { } range)
            foreach (var box in layout.HitTestTextRange(range.Start, range.End - range.Start))
                context.DrawLine(new Pen(Accent, 2), origin + box.BottomLeft, origin + box.BottomRight);
        if (IsFocused) context.FillRectangle(InkBrush, CaretRect(layout));
    }
}
