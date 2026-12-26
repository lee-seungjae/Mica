namespace Oonmo;

public sealed partial class EditorSurface
{
    private sealed record ImageRun(int Offset, FigureSlot Slot);
    private sealed record PlacedImage(ImageRun Run, Rect Bounds);

    // 자리표시자 하나가 본문의 이미지 한 글자에 대응한다.
    private ImageRun AddImage(ParagraphBuilder builder, Block block, int at, DocumentImage image, float width)
    {
        var key = ImageKey(image);
        if (!images.TryGetValue(key, out var slot))
        {
            images.Add(key, slot = new());
            if (!Model.LoadRemoteImages && ImageStore.RemoteUri(image) != null)
                slot.Error = ImageStore.FailureMessage(image, Model.RemoteImages);
        }
        float w = Math.Min(width, DisplayWidth(block, at, image, slot));
        var size = slot.Ratio > 0 ? new Size(w, MathF.Ceiling(w * slot.Ratio))
            : block.IsImageParagraph ? new Size(width, slot.Error == null ? 62 : 72)
            : new Size(Math.Min(width, Math.Clamp(34 + image.Alt.Length * 13, 90, 240)), 24);
        builder.AddPlaceholder(new PlaceholderStyle(size.Width, size.Height, PlaceholderAlignment.Baseline, size.Height));
        return new(at, slot);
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
            var rect = bounds.Offset(row.X, row.Y);
            if (!rect.Intersects(viewport)) continue;
            var slot = run.Slot;
            var ink = row.Block.Content.Styles[run.Offset];
            var image = ink.Image!;
            if (slot.Svg != null && resize == null)
            {
                // 여러 위치에 같은 배지가 있으면 가장 큰 표시 크기 한 번만 그린다.
                int pixels = (int)MathF.Ceiling(rect.Width * scale);
                svgWidths[slot] = Math.Max(pixels, svgWidths.GetValueOrDefault(slot));
            }
            if (slot.Image == null)
            {
                if (slot.Pending == null && slot.Error == null) LoadFigure(row.Block, slot, image);
                using (Clip(rect))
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
            else dc.DrawImage(slot.Image, rect);
            int at = row.Start + run.Offset;
            bool selected = Editor.Start <= at && at < Editor.End;
            if (selected || slot.Image == null)
                dc.StrokeRoundRect(new(rect, 4), selected ? Accent : Border, new(selected ? 2 : 1));
            if (ink.Link != null) Line(rect.Left, rect.Bottom + 1, rect.Right, rect.Bottom + 1, Accent);
        }
    }
}
