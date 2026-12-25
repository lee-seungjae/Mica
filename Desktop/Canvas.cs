using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Mica;

public sealed partial class Workspace
{
    private static IBrush C(string hex) => new ImmutableSolidColorBrush(Color.Parse("#" + hex));
    private static readonly IBrush InkColor = C("202D31"), Muted = C("657379"), Accent = C("127669"),
        Border = C("E1E7E5"), Mint = C("E7F5F1"), Paper = C("FFFFFD");
    private DrawingContext dc = null!;
    private void Fill(Rect rect, IBrush color) => dc.FillRectangle(color, rect);
    private void Circle(Point p, double radius, IBrush color) => dc.DrawEllipse(color, null, p, radius, radius);

    public override void Render(DrawingContext context)
    {
        dc = context;
        try
        {
            var box = new Rect(Bounds.Size);
            buttons.Clear();
            Fill(box, Paper);
            EnsureRows();
            using (dc.PushClip(viewport))
            {
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Bottom + 16 > viewport.Top && rows[i].Y - 16 < viewport.Bottom) DrawRow(rows[i], i);
                if (Editor.Doc.Text == "" && Editor.Current.Kind == Kind.Body)
                    Label("여기에 글을 써 보세요", rows[0].X + 3, rows[0].Y + 15, 17, C("A1ABA8"));
                if (IsFocused && !Editor.HasSelection)
                {
                    var caret = GetCaretRect();
                    Fill(new(caret.X, caret.Top + 2, 1.8, Math.Max(14, caret.Height - 4)), Accent);
                }
                if (maxScroll > 0)
                {
                    double h = viewport.Height * viewport.Height / (viewport.Height + maxScroll);
                    Round(new(viewport.Right - 8, viewport.Top + scroll / maxScroll * (viewport.Height - h), 5, h), 2, Border);
                }
            }
            Chrome(box);
        }
        finally { dc = null!; }
    }

    private void DrawRow(Row r, int i)
    {
        var b = r.Block;
        double x = r.X, y = r.Y;
        switch (b.Kind)
        {
            case Kind.Quote:
                Round(new(x - 19, y - 10, r.Width + 38, r.Layout.Height + 20), 6, C("EFF7F4"));
                Round(new(x - 19, y - 10, 3, r.Layout.Height + 20), 1.5f, Accent);
                break;
            case Kind.Code:
                Round(new(x - 19, y - 10, r.Width + 38, r.Layout.Height + 20), 7, C("F5F4F0"));
                break;
            case Kind.Rule: Line(x, y + 14, x + r.Width, y + 14, Border); break;
            case Kind.Bullet: Circle(new(x - 16, y + 15), 3.5f, Accent); break;
            case Kind.Number: Label(b.Number + ".", x - 27, y + 15, 15, Accent, true); break;
            case Kind.Task:
                CheckBox(new(x - 29, y + 6, 18, 18), b.Done);
                buttons.Add(new("task" + i, new(x - 33, y + 2, 26, 26), () => Editor.Check(i)));
                break;
        }
        foreach (var (a, end, ink) in b.Content.Runs())
            if (ink.Has(Mark.Code))
                foreach (var box in r.Boxes(r.Start + a, r.Start + end)) Round(box, 4, C("F7F2EB"));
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
        if (Editor.Composition is { } c)
            foreach (var box in r.Boxes(c.Start, c.End)) Line(box.Left, box.Bottom - 2, box.Right, box.Bottom - 2, Accent);
    }
}
