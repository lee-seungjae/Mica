namespace Oonmo;

public sealed partial class EditorSurface
{
    private sealed record ImageResize(Block Block, int Offset, Point Origin, float InitialWidth,
        float Ratio, int Limit, int? Preview = null);

    private const string resizeCursor = "nwse-resize";
    private ImageResize? resize;
    internal bool Resizing => resize != null;

    private float DisplayWidth(Block block, int at, DocumentImage image, FigureSlot slot) =>
        resize is { Preview: { } width } drag && ReferenceEquals(drag.Block, block) && drag.Offset == at
            ? width : image.Width ?? slot.NaturalWidth;

    private (Row Row, Rect Bounds, FigureSlot Slot)? SelectedPicture()
    {
        if (Editor.SelectedImage == null) return null;
        EnsureRows();
        var (index, offset) = Editor.Doc.Locate(Editor.Start);
        var row = rows[index];
        foreach (var item in row.Entry.Images)
            if (item.Run.Offset == offset && item.Run.Slot.Image != null)
                return (row, item.Bounds.Offset(row.X, row.Y), item.Run.Slot);
        return null;
    }

    private static Rect Grip(Rect image, int radius) =>
        new(image.Right - radius, image.Bottom - radius, radius * 2, radius * 2);

    private bool OnGrip(Point point) =>
        SelectedPicture() is { } selected && !selected.Row.Clipped(point) && Grip(selected.Bounds, 8).Contains(point);

    private void DrawResizeHandle()
    {
        if (SelectedPicture() is not { } selected) return;
        var rect = selected.Bounds;
        Round(Grip(rect, 6), 3, Paper);
        Round(Grip(rect, 5), 2, Accent);
        if (resize == null) return;
        string label = $"{MathF.Round(rect.Width)} × {MathF.Round(rect.Height)} px";
        bool beside = rect.Right + 120 <= viewport.Right;
        float x = Math.Max(5, beside ? rect.Right + 12 : rect.Right - 111);
        float y = Math.Clamp(rect.Bottom - (beside ? 26 : 37), 5, Math.Max(5, viewport.Height - 30));
        Round(new Rect(x, y, 102, 26), 6, InkColor);
        Label(label, x + 10, y + 13, 12, Paper, true);
    }

    private bool BeginResize(Point point)
    {
        if (SelectedPicture() is not { } selected || selected.Row.Clipped(point) || !Grip(selected.Bounds, 8).Contains(point)) return false;
        var row = selected.Row;
        resize = new(row.Block, Editor.Start - row.Start, point, selected.Bounds.Width,
            selected.Slot.Ratio, (int)MathF.Floor(row.Block.Cell == null ? row.Width : row.CellImageLimit));
        Cursor = resizeCursor;
        ShowLinkHint(null);
        InvalidateVisual();
        return true;
    }

    private void PreviewResize(Point point)
    {
        if (resize is not { } drag) return;
        // 줄이 바뀌어 그림이 이동해도 처음 잡은 지점을 기준으로 너비를 계산한다.
        var delta = point - drag.Origin;
        // 거의 수직으로 끌 때는 높이 변화에서 너비를 구한다.
        float change = Math.Abs(delta.Y) > Math.Abs(delta.X) * Math.Max(3, drag.Ratio)
            ? delta.Y / drag.Ratio : delta.X;
        float raw = MathF.Round(drag.InitialWidth + change);
        int clamped = (int)Math.Clamp(raw, Math.Min(DocumentImage.MinimumWidth, drag.Limit), drag.Limit);
        // 셀의 가용 너비에는 소수점이 있을 수 있다. 화면이 이미 꽉 찬 상태에서
        // 더 늘리려는 동작으로 원본 너비나 더 큰 지정 너비를 덮어쓰지 않는다.
        int? width = raw == MathF.Round(drag.InitialWidth) || clamped == MathF.Floor(drag.InitialWidth)
            ? null : clamped;
        if (width == drag.Preview) return;
        resize = drag with { Preview = width };
        RefreshPreview(drag.Block);
    }

    private void RefreshPreview(Block block)
    {
        cache.Remove(block);
        arranged = null;
        Refresh(false);
    }

    private void EndResize(bool apply)
    {
        if (resize is not { } drag) return;
        resize = null;
        Cursor = textCursor;
        // 미리보기는 편집 기록과 원문을 건드리지 않는다. 놓는 시점에 한 번만 명령을 실행한다.
        if (drag.Preview is { } width)
        {
            RefreshPreview(drag.Block);
            if (apply && Editor.SelectedImage is { } image)
                Editor.EditImage(image with { Width = width });
        }
        else InvalidateVisual();
    }
}
