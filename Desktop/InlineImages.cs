using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Mica;

public sealed partial class EditorSurface
{
    // 본문과 같은 줄 나누기, 캐럿, 선택 계산에 참여하는 길이 1의 개체다.
    private sealed class ImageRun(int offset, FigureSlot slot, Size size, TextRunProperties properties) : DrawableTextRun
    {
        public int Offset => offset;
        public FigureSlot Slot => slot;
        public override TextRunProperties Properties => properties;
        public override int Length => 1;
        public override Size Size => size;
        public override double Baseline => size.Height;
        public override void Draw(DrawingContext context, Point origin)
        {
            if (slot.Image is { } bitmap) context.DrawImage(bitmap, new Rect(origin, size));
        }
    }

    // 인라인 코드의 여백까지 반영한 표시 문자열을 사용한다. 이미지 앞뒤의 글자는
    // 기존 서식 구간에서 잘라 주므로 한글과 이모지의 글리프 조합은 Avalonia가 처리한다.
    private sealed class ImageTextSource(string text, TextRunProperties defaults,
        List<ValueSpan<TextRunProperties>> styles, Dictionary<int, ImageRun> runs) : ITextSource
    {
        public TextRun? GetTextRun(int index)
        {
            if (index >= text.Length) return null;
            if (runs.TryGetValue(index, out var image)) return image;
            int lo = 0, hi = styles.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (styles[mid].Start + styles[mid].Length <= index) lo = mid + 1;
                else hi = mid;
            }
            if (lo == styles.Count) return new TextCharacters(text.AsMemory(index), defaults);
            var span = styles[lo];
            return index < span.Start
                ? new TextCharacters(text.AsMemory(index, span.Start - index), defaults)
                : new TextCharacters(text.AsMemory(index, span.Start + span.Length - index), span.Value);
        }
    }

    private sealed record PlacedImage(ImageRun Run, Rect Bounds);

    private LayoutEntry LayoutImages(Block block, double width, TextRunProperties style, string display,
        List<ValueSpan<TextRunProperties>> overrides, InlineCode? code, TextAlignment alignment)
    {
        var runs = new Dictionary<int, ImageRun>();
        foreach (var (at, image) in block.Content.Images())
        {
            var key = ImageKey(image);
            if (!images.TryGetValue(key, out var slot))
            {
                images.Add(key, slot = new());
                if (!Model.LoadRemoteImages && ImageStore.RemoteUri(image) != null)
                    slot.Error = ImageStore.FailureMessage(image, Model.RemoteImages);
            }
            double w = Math.Min(width, DisplayWidth(block, at, image, slot));
            var size = slot.Ratio > 0 ? new Size(w, Math.Ceiling(w * slot.Ratio))
                : block.IsImageParagraph ? new Size(width, slot.Error == null ? 62 : 72)
                : new Size(Math.Min(width, Math.Clamp(34 + image.Alt.Length * 13, 90, 240)), 24);
            runs.Add(code?.Display(at) ?? at, new(at, slot, size, style));
        }
        var source = new ImageTextSource(display, style, overrides, runs);
        var paragraph = new GenericTextParagraphProperties(style, textAlignment: alignment, textWrapping: TextWrapping.Wrap);
        var layout = new TextLayout(source, paragraph, maxWidth: width);
        var placed = new List<PlacedImage>();
        foreach (var (index, run) in runs)
        {
            var line = layout.TextLines[layout.GetLineIndexFromCharacterIndex(index, false)];
            var box = layout.HitTestTextPosition(index);
            placed.Add(new(run, new Rect(new Point(box.X, box.Y + line.Baseline - run.Baseline), run.Size)));
        }
        return new(width, layout, code) { Alignment = alignment, Images = [.. placed] };
    }

    private int? ImageAt(Point point)
    {
        EnsureRows();
        if (images.Count == 0 || !viewport.Contains(point)) return null;
        var row = NearestRow(point);
        return row.Start + row.ImageAt(point);
    }

    private void DrawImages(Row row)
    {
        foreach (var (run, bounds) in row.Entry.Images)
        {
            var rect = bounds.Translate(new Vector(row.X, row.Y));
            if (!rect.Intersects(viewport)) continue;
            var slot = run.Slot;
            var ink = row.Block.Content.Styles[run.Offset];
            var image = ink.Image!;
            if (slot.Svg != null && resize == null)
            {
                // 여러 위치에 같은 배지가 있으면 가장 큰 표시 크기 한 번만 그린다.
                int pixels = (int)Math.Ceiling(rect.Width * (Avalonia.Controls.TopLevel.GetTopLevel(this)?.RenderScaling ?? 1));
                svgWidths[slot] = Math.Max(pixels, svgWidths.GetValueOrDefault(slot));
            }
            if (slot.Image == null)
            {
                if (slot.Pending == null && slot.Error == null) LoadFigure(row.Block, slot, image);
                using (dc.PushClip(rect))
                {
                    Round(rect, 5, C("F0F5F3"));
                    if (row.Block.IsImageParagraph)
                    {
                        Label(slot.Error ?? "이미지를 불러오는 중…", rect.X + 12, rect.Y + 19, 13, CodeInk, true);
                        Label(image.Alt, rect.X + 12, rect.Y + 46, 15, BodyInk);
                    }
                    else Label(image.Alt.Length > 0 ? image.Alt : "이미지", rect.X + 8, rect.Center.Y, 13, CodeInk);
                }
            }
            int at = row.Start + run.Offset;
            bool selected = Editor.Start <= at && at < Editor.End;
            if (selected || slot.Image == null)
                dc.DrawRectangle(null, new Pen(selected ? Accent : Border, selected ? 2 : 1), rect, 4, 4);
            if (ink.Link != null) Line(rect.Left, rect.Bottom + 1, rect.Right, rect.Bottom + 1, Accent);
        }
    }
}
