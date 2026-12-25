using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;

namespace Mica;

public sealed partial class EditorSurface
{
    private static IBrush C(string hex) => new ImmutableSolidColorBrush(Color.Parse("#" + hex));
    private static readonly IBrush InkColor = C("202D31"), Accent = C("127669"),
        Border = C("E1E7E5"), Paper = C("FFFFFD"), MatchColor = C("FFE6A1");
    private DrawingContext dc = null!;
    private void Fill(Rect rect, IBrush color) => dc.FillRectangle(color, rect);
    private void Circle(Point p, double radius, IBrush color) => dc.DrawEllipse(color, null, p, radius, radius);

    private void Round(Rect box, double radius, IBrush color) => dc.DrawRectangle(color, null, box, radius, radius);
    private void Line(double x1, double y1, double x2, double y2, IBrush color, double width = 1) =>
        dc.DrawLine(new Pen(color, width), new Point(x1, y1), new Point(x2, y2));
    private void CheckBox(Rect rect, bool done)
    {
        if (!done) dc.DrawRectangle(null, new Pen(C("91A29F"), 1.5), rect, 4, 4);
        else
        {
            Round(rect, 4, Accent);
            Line(rect.X + 4, rect.Y + 9, rect.X + 8, rect.Y + 13, Paper, 2);
            Line(rect.X + 7, rect.Y + 13, rect.X + 14, rect.Y + 5, Paper, 2);
        }
    }
    private void Label(string text, double x, double y, double size, IBrush color, bool bold = false,
        double rightLimit = double.PositiveInfinity)
    {
        var face = new Typeface(Fonts, weight: bold ? FontWeight.Bold : FontWeight.Normal);
        using var label = new TextLayout(text, face, size, color);
        x = Math.Min(x, rightLimit - label.Width);
        label.Draw(dc, new Point(Math.Round(x), Math.Round(y - label.Height / 2)));
    }

    public override void Render(DrawingContext context)
    {
        dc = context;
        try
        {
            var box = new Rect(Bounds.Size);
            Fill(box, Paper);
            EnsureRows();
            using (dc.PushClip(viewport))
            {
                foreach (var (start, end, panel) in quotes)
                {
                    double top = rows[start].Y - 10;
                    double height = rows[end - 1].Bottom + 10 - top;
                    if (top + height < viewport.Top || top > viewport.Bottom) continue;
                    Round(new(panel.X, top, panel.Width, height), 6, C("EFF7F4"));
                    Round(new(panel.X, top, 3, height), 1.5f, Accent);
                }
                foreach (var (index, marker, x) in markers)
                {
                    var y = rows[index].MarkerY;
                    if (y + 15 < viewport.Top || y - 15 > viewport.Bottom) continue;
                    if (marker.Done is bool done) CheckBox(new(x - 29, y - 9, 18, 18), done);
                    else if (marker.Ordered) Label($"{marker.Number}{marker.Symbol}", x - 27, y, 15, Accent, true, rightLimit: x - 6);
                    else Circle(new(x - 16, y), 3.5f, Accent);
                }
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Bottom + 16 > viewport.Top && rows[i].Y - 16 < viewport.Bottom) DrawRow(rows[i]);
                foreach (var (slot, width) in svgWidths) RedrawSvg(slot, width);
                svgWidths.Clear();
                if (Editor.Current.Cell != null && IsFocused)
                    dc.DrawRectangle(null, new Pen(Accent, 1.5), rows[Editor.Row].CellBox);
                DrawResizeHandle();
                if (Editor.Doc.Text == "" && Editor.Current.Kind == Kind.Body)
                    Label("여기에 글을 써 보세요", rows[0].X + 3, rows[0].Y + 15, 17, C("A1ABA8"));
                if (IsFocused && !Editor.HasSelection)
                {
                    var caret = GetCaretRect();
                    Fill(new(caret.X, caret.Top + 2, 1.8, Math.Max(14, caret.Height - 4)), Accent);
                }
            }
        }
        finally { dc = null!; }
    }

    private void DrawRow(Row r)
    {
        if (r.Figure is { } figure)
        {
            DrawFigure(r, figure);
            return;
        }
        var b = r.Block;
        double x = r.X, y = r.Y;
        switch (b.Kind)
        {
            case Kind.Cell:
                DrawCell(r);
                break;
            case Kind.Code:
                Round(new(x - 19, y - 10, r.Width + 38, r.Layout.Height + 20), 7, C("F5F4F0"));
                break;
            case Kind.Rule: Line(x, y + 14, x + r.Width, y + 14, Border); break;
        }
        r.Entry.Code?.DrawBackgrounds(dc, r.Layout, new Vector(x, y));
        if (Model.Search.Results is { } results)
        {
            var matches = results.Matches;
            for (int i = results.FirstAtOrAfter(r.Start); i < matches.Length && matches[i].Start < r.Start + b.Length; i++)
                foreach (var box in r.Boxes(matches[i].Start, matches[i].End)) Fill(box, MatchColor);
        }
        if (Editor.HasSelection)
        {
            foreach (var box in r.Boxes(Editor.Start, Editor.End)) Fill(box, C("BCE6DA"));
            if (Editor.Start <= r.Start + b.Length && Editor.End > r.Start + b.Length)
            {
                var last = r.Caret(r.Start + b.Length);
                Fill(new(last.X, last.Y, 6, last.Height), C("BCE6DA"));
            }
        }
        r.Layout.Draw(dc, new Point(x, y));
        DrawImages(r);
        if (Editor.Composition is { } c)
            foreach (var box in r.Boxes(c.Start, c.End)) Line(box.Left, box.Bottom - 2, box.Right, box.Bottom - 2, Accent);
    }
}
