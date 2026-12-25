using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

public sealed class ImeSurface : Control
{
    private sealed record Line(string Text, TextSelection Selection, string Preedit = "", int Cursor = 0)
    {
        public int Start => Math.Min(Selection.Start, Selection.End);
        public int End => Math.Max(Selection.Start, Selection.End);
        public int Caret => Preedit.Length == 0 ? Selection.End : Start + Cursor;
        public string Display => Preedit.Length == 0 ? Text : Text[..Start] + Preedit + Text[End..];

        public Line Replace(int from, int to, string text)
        {
            int after = from + text.Length;
            return new Line(Text[..from] + text + Text[to..], new TextSelection(after, after));
        }
    }

    private static readonly Point Origin = new(12, 10);
    private static readonly Typeface Korean = new("Malgun Gothic, Apple SD Gothic Neo, Noto Sans CJK KR, Segoe UI");
    private readonly Client client;
    private Line line = new("", default);

    public ImeSurface()
    {
        Focusable = true;
        ClipToBounds = true;
        client = new Client(this);
        TextInputMethodClientRequested += (_, e) => e.Client = client;
        GotFocus += (_, _) => InvalidateVisual();
        LostFocus += (_, _) => InvalidateVisual();
    }

    private void Update(Line next)
    {
        var previous = line;
        if (previous == next) return;
        line = next;
        InvalidateVisual();
        client.Notify(previous.Text != next.Text, previous.Selection != next.Selection);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        // Both IME results and ordinary characters come through this one path.
        if (e.Text is not { Length: > 0 } text) return;
        Update(line.Replace(line.Start, line.End, text));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (line.Preedit.Length != 0) return;
        if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control)
            client.Selection = new TextSelection(0, line.Text.Length);
        else if (e.Key is Key.Back or Key.Delete)
        {
            int from = line.Start, to = line.End;
            if (from == to && e.Key == Key.Back && from > 0)
                from = StringInfo.ParseCombiningCharacters(line.Text[..from])[^1];
            else if (from == to && e.Key == Key.Delete && to < line.Text.Length)
                to += StringInfo.GetNextTextElementLength(line.Text.AsSpan(to));
            Update(line.Replace(from, to, ""));
        }
        else return;
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        if (line.Preedit.Length != 0) return;
        using var layout = CreateLayout();
        int pos = layout.HitTestPoint(e.GetPosition(this) - Origin).TextPosition;
        client.Selection = new TextSelection(pos, pos);
    }

    private TextLayout CreateLayout() => new(line.Display, Korean, 24, Brushes.Black);

    private Rect CaretRect(TextLayout layout)
    {
        var hit = layout.HitTestTextPosition(line.Caret);
        return new Rect(Origin.X + hit.X, Origin.Y + hit.Y, 1, hit.Height);
    }

    public override void Render(DrawingContext context)
    {
        var pen = new Pen(IsFocused ? Brushes.RoyalBlue : Brushes.Gray, 1.5);
        context.DrawRectangle(Brushes.White, pen, new Rect(Bounds.Size).Deflate(1), 5, 5);
        using var layout = CreateLayout();
        if (line.Preedit.Length > 0)
        {
            foreach (var box in layout.HitTestTextRange(line.Start, line.Preedit.Length))
                context.DrawLine(pen, Origin + box.BottomLeft, Origin + box.BottomRight);
        }
        else if (line.Start != line.End)
        {
            foreach (var box in layout.HitTestTextRange(line.Start, line.End - line.Start))
                context.FillRectangle(Brushes.LightBlue, box.Translate(Origin));
        }
        layout.Draw(context, Origin);
        if (IsFocused) context.FillRectangle(Brushes.Black, CaretRect(layout));
    }

    private sealed class Client(ImeSurface view) : TextInputMethodClient
    {
        public override Visual TextViewVisual => view;
        public override bool SupportsPreedit => true;
        public override bool SupportsSurroundingText => true;
        public override string SurroundingText => view.line.Text;
        public override Rect CursorRectangle
        {
            get
            {
                using var layout = view.CreateLayout();
                return view.CaretRect(layout);
            }
        }

        public override TextSelection Selection
        {
            get => view.line.Selection;
            set
            {
                int Clamp(int pos) => Math.Clamp(pos, 0, SurroundingText.Length);
                view.Update(view.line with { Selection = new TextSelection(Clamp(value.Start), Clamp(value.End)) });
            }
        }

        public override void SetPreeditText(string? text) => SetPreeditText(text, null);

        public override void SetPreeditText(string? text, int? cursorPos)
        {
            text ??= "";
            int cursor = Math.Clamp(cursorPos ?? text.Length, 0, text.Length);
            view.Update(view.line with { Preedit = text, Cursor = cursor });
        }

        public void Notify(bool textChanged, bool selectionChanged)
        {
            if (textChanged) RaiseSurroundingTextChanged();
            if (selectionChanged) RaiseSelectionChanged();
            RaiseCursorRectangleChanged();
        }
    }
}
