using AwAUI.Graphics.Text;

namespace Oonmo;

public sealed partial class EditorSurface
{
    private static Color C(string hex) => Color.Parse("#" + hex);
    private static readonly Color InkColor = C("202D31"), Accent = C("127669"),
        Border = C("E1E7E5"), Paper = C("FFFFFF"), MatchColor = C("FFE6A1"), SelectionColor = C("BCE6DA");
    private DrawingContext dc = null!;
    private void Fill(Rect rect, Color color) => dc.FillRect(rect, color);
    private void Circle(Point p, float radius, Color color) => dc.FillCircle(p, radius, color);

    private void Round(Rect box, float radius, Color color) => dc.FillRoundRect(new(box, radius), color);
    private void Line(float x1, float y1, float x2, float y2, Color color, float width = 1) =>
        dc.DrawLine(new(x1, y1), new(x2, y2), color, new(width));
    private void CheckBox(Rect rect, bool done)
    {
        if (!done) dc.StrokeRoundRect(new(rect, 4), C("91A29F"), new(1.5f));
        else
        {
            Round(rect, 4, Accent);
            Line(rect.X + 4, rect.Y + 9, rect.X + 8, rect.Y + 13, Paper, 2);
            Line(rect.X + 7, rect.Y + 13, rect.X + 14, rect.Y + 5, Paper, 2);
        }
    }
    private void Label(string text, float x, float y, float size, Color color, bool bold = false,
        float rightLimit = float.PositiveInfinity)
    {
        var label = Engine.CreateLayout(text, new ParagraphStyle
        {
            TextStyle = new() { FontFamilies = Fonts, FontSize = size, Color = color,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal },
            WhiteSpace = WhiteSpace.Pre
        }, 16384);
        x = Math.Min(x, rightLimit - label.Width);
        label.Paint(dc, new Point(MathF.Round(x), MathF.Round(y - label.Height / 2)));
    }

    private readonly struct SavedClip(DrawingContext context) : IDisposable
    {
        public void Dispose() => context.Restore();
    }

    private SavedClip Clip(Rect bounds)
    {
        dc.Save();
        dc.ClipRect(bounds);
        return new(dc);
    }

    private float scale;
    private void Render(DrawingSurfacePaintContext context)
    {
        scale = context.Scale;
        dc = context.DrawingContext;
        dc.Save();
        dc.Translate(context.ContentBox.X, context.ContentBox.Y);
        try
        {
            var box = new Rect(default, Bounds.Size);
            Fill(box, Paper);
            EnsureRows();
            using (Clip(viewport))
            {
                DrawFront();
                foreach (var (start, end, panel) in quotes)
                {
                    float top = rows[start].OuterTop;
                    float height = rows[end - 1].OuterBottom - top;
                    if (top + height < viewport.Top || top > viewport.Bottom) continue;
                    Fill(new(panel.X, top, 4, height), RuleColor);
                }
                foreach (var (index, marker, x) in markers)
                {
                    var y = rows[index].MarkerY;
                    if (y + 15 < viewport.Top || y - 15 > viewport.Bottom) continue;
                    if (marker.Done is bool done) CheckBox(new(x - 29, y - 9, 18, 18), done);
                    else if (marker.Ordered) Label($"{marker.Number}{marker.Symbol}", x - 18, y, 16, BodyInk, rightLimit: x - 6);
                    else Circle(new(x - 15, y), 3, BodyInk);
                }
                if (Editor.SourceMode)
                {
                    sourceCaretLine = Editor.Row;
                    Fill(new(rows[0].X - 13, 0, 1, viewport.Height), HeadingRule);
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    if (row.OuterBottom <= viewport.Top || row.OuterTop >= viewport.Bottom) continue;
                    if (Editor.SourceMode) DrawLineNumber(i, row);
                    if (row.TableClip is not { } bounds) DrawRow(row);
                    else using (Clip(bounds)) DrawRow(row);
                }
                foreach (int i in codePanels) DrawCopyButton(i);
                foreach (var (slot, width) in svgWidths) RedrawSvg(slot, width);
                svgWidths.Clear();
                DrawTableBars();
                using var selectionClip = Clip(rows[Editor.Row].TableClip ?? viewport);
                if (Editor.Current.Cell != null && IsFocused && !TableSelected(rows[Editor.Row]))
                    dc.StrokeRect(rows[Editor.Row].CellBox, Accent, new(1.5f));
                DrawResizeHandle();
                if (!Editor.SourceMode && Editor.Doc.Text == "" && Editor.Current.Kind == Kind.Body)
                    Label("여기에 글을 써 보세요", rows[0].X + 3, rows[0].Y + 12, 16, C("A1ABA8"));
                if (IsFocused && !Editor.HasSelection)
                {
                    var caret = GetCaretRect();
                    Fill(new(caret.X, caret.Top + 2, 1.8f, Math.Max(14, caret.Height - 4)), Accent);
                }
            }
        }
        finally { dc.Restore(); dc = null!; }
    }

    private void DrawRow(Row r)
    {
        if (r.Figure is { } figure)
        {
            DrawFigure(r, figure);
            return;
        }
        var b = r.Block;
        bool selectedTable = TableSelected(r);
        float x = r.X, y = r.Y;
        switch (b.Kind)
        {
            case Kind.Cell:
                DrawCell(r, selectedTable);
                break;
            case Kind.Code:
                Round(new(x - CodePadding, r.OuterTop, r.Width + 2 * CodePadding, r.OuterBottom - r.OuterTop), 6, MutedFill);
                break;
            case Kind.H1:
            case Kind.H2:
                Fill(new(x, MathF.Round(r.OuterBottom - 1), r.Width, 1), HeadingRule);
                break;
            case Kind.Rule:
                Fill(new(x, MathF.Round(r.Box.Center.Y), r.Width, 1), RuleColor);
                break;
        }
        r.Entry.Inline?.DrawBackgrounds(dc, r.Layout, new Point(x, y));
        if (Model.Search.Results is { } results)
        {
            var matches = results.Matches;
            for (int i = results.FirstAtOrAfter(r.Start); i < matches.Length && matches[i].Start < r.Start + b.Length; i++)
                foreach (var box in r.Boxes(matches[i].Start, matches[i].End)) Fill(box, MatchColor);
        }
        if (Editor.HasSelection && !selectedTable)
        {
            foreach (var box in r.Boxes(Editor.Start, Editor.End)) Fill(box, SelectionColor);
            if (Editor.Start <= r.Start + b.Length && Editor.End > r.Start + b.Length)
            {
                var last = r.Caret(r.Start + b.Length);
                Fill(new(last.X, last.Y, 6, last.Height), SelectionColor);
            }
        }
        r.Layout.Paint(dc, new Point(x, y));
        DrawImages(r);
        if (Editor.Composition is { } c)
            foreach (var box in r.Boxes(c.Start, c.End)) Line(box.Left, box.Bottom - 2, box.Right, box.Bottom - 2, Accent);
    }
}
