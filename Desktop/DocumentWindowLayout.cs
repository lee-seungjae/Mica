namespace Mica;

internal static class DocumentWindowLayout
{
    private const float Step = 32;

    // 창 위치는 바깥 테두리 기준이고 크기는 본문 영역 기준이다.
    // Windows의 기본 테두리와 제목 표시줄이 들어갈 여유를 남긴다.
    private static Rect Available(Rect work) => OperatingSystem.IsWindows()
        ? new(work.X, work.Y, work.Width - 16, work.Height - 40) : work;

    private static Size Fit(Window window, Size size, Rect area)
    {
        if (window.MinWidth > area.Width) window.MinWidth = area.Width;
        if (window.MinHeight > area.Height) window.MinHeight = area.Height;
        return new(Math.Clamp(size.Width, (float)(window.MinWidth ?? 0), area.Width),
            Math.Clamp(size.Height, (float)(window.MinHeight ?? 0), area.Height));
    }

    internal static void PlaceNext(Window source, Window next)
    {
        if (source.CurrentScreen is not { } screen) return;
        var area = Available(screen.WorkingArea);
        if (area.Width <= 0 || area.Height <= 0) return;

        bool normal = source.WindowState == WindowState.Normal;
        var origin = normal ? source.Position : area.TopLeft;
        var size = Fit(next, normal ? source.ClientSize : next.ClientSize, area);
        float x = Math.Max(area.Left, origin.X + Step);
        float y = Math.Max(area.Top, origin.Y + Step);
        if (x + size.Width > area.Right || y + size.Height > area.Bottom)
        {
            x = area.Left;
            y = area.Top;
            // 왼쪽 가장자리에서 되감으면 이전 창의 제목까지 가릴 수 있다.
            float offset = Math.Min(Step, area.Width / 4);
            if (Math.Abs(origin.X - x) < offset / 2)
            {
                x += offset;
                size = Fit(next, size, new(x, y, area.Width - offset, area.Height));
            }
        }
        next.ApplyPlacement(new(new(x, y), size, WindowState.Normal));
    }
}
