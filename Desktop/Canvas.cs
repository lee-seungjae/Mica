using AwAUI;
using AwAUI.Graphics;
using AwAUI.Graphics.Text;
using AwAUI.Platform;
using AwAUI.Text;
using AwAUI.UI;

namespace Mica;

public sealed partial class Workspace
{
    private static Color C(string s) => Color.Parse("#" + s);
    private static readonly Color InkColor = C("202D31"), Muted = C("657379"), Accent = C("127669"),
        Border = C("E1E7E5"), Mint = C("E7F5F1"), Paper = C("FFFFFD");
    private static readonly string[] Fonts = ["Pretendard", "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "system-ui"];
    private sealed record Row(Block Block, TextLayout Layout, int Start, float X, float Y, float Width)
    {
        public float Bottom => Y + Layout.Height;
        public Rect Caret(int offset, TextAffinity affinity = TextAffinity.Downstream) =>
            Layout.GetCaretRect(new(Math.Clamp(offset - Start, 0, Block.Length), affinity)).Offset(X, Y);
        public List<Rect> Boxes(int a, int b)
        {
            List<Rect> rects = [];
            int from = Math.Max(0, a - Start), to = Math.Min(b - Start, Block.Length);
            if (from < to) Layout.GetSelectionRects(new(from, to), rects);
            return rects.Select(r => r.Offset(X, Y)).ToList();
        }
    }
    private readonly List<Row> rows = [];
    private readonly Dictionary<Block, (float Width, TextLayout Layout)> cache = new(ReferenceEqualityComparer.Instance);
    private Rect viewport;
    private DrawingContext dc = null!;
    private TextEngine engine = null!;
    private static TextStyle StyleFor(Block b, Ink ink)
    {
        bool code = b.Kind == Kind.Code || ink.Has(Mark.Code);
        bool title = b.Kind is >= Kind.H1 and <= Kind.H6;
        float size = b.Kind switch
        {
            Kind.H1 => 34,
            Kind.H2 => 23,
            Kind.H3 => 20,
            Kind.H4 => 18,
            Kind.H5 => 16,
            Kind.H6 => 15,
            _ => code ? 15 : 17
        };
        return new TextStyle
        {
            FontFamilies = code ? ["Cascadia Mono", "DejaVu Sans Mono", "monospace", .. Fonts] : Fonts,
            FontSize = size,
            Locale = "ko",
            FontWeight = title || ink.Has(Mark.Bold) ? FontWeight.Bold : FontWeight.Normal,
            Color = ink.Link != null || b.Kind == Kind.Quote ? Accent :
                b.Done ? C("86918E") : code ? C("975336") : title ? InkColor : C("354244"),
            FontStyle = ink.Has(Mark.Italic) ? FontStyle.Italic : FontStyle.Normal,
            Decoration = b.Done || ink.Has(Mark.Strike) ? TextDecorationLine.LineThrough :
                ink.Link != null ? TextDecorationLine.Underline : TextDecorationLine.None,
        };
    }
    private TextLayout Layout(Block b, float width)
    {
        if (cache.TryGetValue(b, out var entry) && entry.Width == width) return entry.Layout;
        var style = new ParagraphStyle
        {
            TextStyle = StyleFor(b, default),
            WhiteSpace = WhiteSpace.PreWrap,
            OverflowWrap = OverflowWrap.Anywhere,
            LineHeight = LineHeight.Multiple(b.Kind is >= Kind.H1 and <= Kind.H6 ? 1.4f : 1.72f)
        };
        var builder = engine.CreateParagraphBuilder(style);
        if (b.Length == 0) builder.AddText("\u200B");
        foreach (var (a, end, ink) in b.Content.Runs())
        {
            builder.PushStyle(StyleFor(b, ink));
            builder.AddText(b.Text[a..end]);
            builder.Pop();
        }
        var layout = builder.Build();
        layout.Layout(width);
        cache[b] = (width, layout);
        return layout;
    }

    public Rect GetCaretRect() => rows.Count > Editor.Row
        ? rows[Editor.Row].Caret(Editor.Caret, vertical?.Affinity ?? TextAffinity.Downstream)
        : new(0, 0, 2, 22);
    public Rect GetTextBounds(TextInputRange range)
    {
        if (range.IsEmpty && range.Start == Editor.Caret) return GetCaretRect();
        int index = Editor.Doc.Locate(range.Start).Index;
        if (index >= rows.Count) return GetCaretRect();
        var r = rows[index];
        return r.Boxes(range.Start, range.End).FirstOrDefault(r.Caret(range.Start));
    }
    private int Hit(Point point)
    {
        var r = rows.MinBy(r => Math.Max(0, Math.Max(r.Y - point.Y, point.Y - r.Bottom)))!;
        var pos = r.Layout.HitTest(new(point.X - r.X, point.Y - r.Y));
        return r.Start + Math.Min(pos.Offset, r.Block.Length);
    }

    private void Arrange()
    {
        if (cache.Count > Editor.Doc.Blocks.Count * 2 + 30) cache.Clear();
        float width = Math.Min(710, viewport.Width - 88);
        float x = MathF.Round(viewport.Center.X - width / 2);
        float y = viewport.Top + 39;
        rows.Clear();
        int pos = 0;
        foreach (var b in Editor.Doc.Blocks)
        {
            float indent = b.IsList ? 31 : b.Kind is Kind.Quote or Kind.Code ? 19 : 0;
            float w = width - indent - (b.Kind is Kind.Quote or Kind.Code ? 19 : 0);
            var layout = Layout(b, Math.Max(40, w));
            bool panel = b.Kind is Kind.Quote or Kind.Code;
            if (panel) y += 14;
            if (b.Kind is >= Kind.H1 and <= Kind.H6 && pos > 0) y += 6;
            rows.Add(new(b, layout, pos, x + indent, y, w));
            y += b.Length == 0 && b.Kind == Kind.Body && b.Source != null ? 22 : MathF.Ceiling(layout.Height) +
                (panel ? 21 : b.Kind == Kind.Body ? 9 : b.IsList ? 7 : 10);
            pos += b.Length + 1;
        }
        maxScroll = Math.Max(0, y + 80 - viewport.Bottom);
        if (reveal)
        {
            var caret = GetCaretRect();
            if (caret.Bottom - scroll > viewport.Bottom - 15) scroll = caret.Bottom - viewport.Bottom + 15;
            if (caret.Top - scroll < viewport.Top + 15) scroll = caret.Top - viewport.Top - 15;
            reveal = false;
        }
        scroll = Math.Clamp(scroll, 0, maxScroll);
        for (int i = 0; i < rows.Count; i++) rows[i] = rows[i] with { Y = rows[i].Y - scroll };
    }

    private void Draw(DrawingSurfacePaintContext ctx)
    {
        dc = ctx.DrawingContext;
        engine = ctx.TextEngine;
        var box = ctx.ContentBox;
        viewport = new(box.X, box.Top + 108, box.Width, Math.Max(1, box.Height - 143));
        buttons.Clear();
        dc.FillRect(box, Paper);
        Arrange();
        dc.Save();
        dc.ClipRect(viewport);
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Bottom + 16 > viewport.Top && rows[i].Y - 16 < viewport.Bottom) DrawRow(rows[i], i);
        if (Editor.Doc.Text == "" && Editor.Current.Kind == Kind.Body)
            Label("여기에 글을 써 보세요", rows[0].X + 3, rows[0].Y + 15, 17, C("A1ABA8"));
        if (surface.Current?.IsFocused == true && !Editor.HasSelection)
        {
            var caret = GetCaretRect();
            dc.FillRect(new(caret.X, caret.Top + 2, 1.8f, Math.Max(14, caret.Height - 4)), Accent);
        }
        if (maxScroll > 0)
        {
            float h = viewport.Height * viewport.Height / (viewport.Height + maxScroll);
            Round(new(viewport.Right - 8, viewport.Top + scroll / maxScroll * (viewport.Height - h), 5, h), 2, Border);
        }
        dc.Restore();
        Chrome(box);
        dc = null!;
    }

    private void DrawRow(Row r, int i)
    {
        var b = r.Block;
        float x = r.X, y = r.Y;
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
            case Kind.Bullet: dc.FillCircle(new(x - 16, y + 15), 3.5f, Accent); break;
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
            foreach (var box in r.Boxes(Editor.Start, Editor.End)) dc.FillRect(box, C("BCE6DA"));
            if (Editor.Start <= r.Start + b.Length && Editor.End > r.Start + b.Length)
            {
                var last = r.Caret(r.Start + b.Length);
                dc.FillRect(new(last.X, last.Y, 6, last.Height), C("BCE6DA"));
            }
        }
        r.Layout.Paint(dc, new Point(x, y));
        if (Editor.Composition is { } c)
            foreach (var box in r.Boxes(c.Start, c.End)) Line(box.Left, box.Bottom - 2, box.Right, box.Bottom - 2, Accent);
    }
}
