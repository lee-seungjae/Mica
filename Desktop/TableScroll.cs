namespace Oonmo;

public sealed partial class EditorSurface
{
    private const float BarHeight = 14;
    private sealed class TablePan
    {
        public float Left, Top, Width, Bottom, Offset, Maximum;
        public Rect Track(float scroll) => new(Left, Bottom - scroll, Width, BarHeight);
        public float Length => Math.Clamp(Width * Width / (Width + Maximum), Math.Min(32, Width / 2), Width);
        public float Travel => Width - Length;
        public Rect Thumb(float scroll) => new(Left + Travel * Offset / Maximum, Bottom + 4 - scroll, Length, 7);

        public void Reveal(float left, float right)
        {
            if (left < Offset) Offset = left;
            else if (right > Offset + Width) Offset = Math.Min(left, right - Width);
            Offset = Math.Clamp(Offset, 0, Maximum);
        }
    }

    // 키는 첫 블록의 위치다. 문단이 앞에 추가되어도 같은 표라면 기존 이동량을 사용한다.
    private readonly Dictionary<int, TablePan> pans = [];
    private readonly Dictionary<int, TablePan> oldPans = [];
    private readonly Dictionary<Block, TablePan> previousPans = new(ReferenceEqualityComparer.Instance);
    private (TablePan Pan, float Start, float Offset)? slider;

    private void BeginTables()
    {
        previousPans.Clear();
        oldPans.Clear();
        foreach (var (index, pan) in pans)
        {
            oldPans[index] = pan;
            if (index >= 0 && index < rows.Count) previousPans[rows[index].Block] = pan;
        }
        pans.Clear();
    }

    private TablePan? Pan(int key, float left, float top, float width, float total)
    {
        if (total <= width + 0.1f) { pans.Remove(key); return null; }
        TablePan? pan = key >= 0 ? previousPans.GetValueOrDefault(Editor.Doc.Blocks[key]) : null;
        pan ??= oldPans.GetValueOrDefault(key);
        if (pan == null || pans.ContainsValue(pan)) pan = new();
        pan.Left = left;
        pan.Top = top;
        pan.Width = width;
        pan.Maximum = total - width;
        pan.Offset = Math.Clamp(pan.Offset, 0, pan.Maximum);
        pans[key] = pan;
        return pan;
    }

    private static void FinishPan(TablePan? pan, ref float y)
    {
        if (pan == null) return;
        pan.Bottom = y;
        y += BarHeight;
    }

    private void DrawTableBars()
    {
        foreach (var pan in pans.Values)
        {
            var track = pan.Track(scroll);
            if (track.Bottom < 0 || track.Top >= viewport.Height) continue;
            Round(new(track.Left, track.Top + 4, track.Width, 7), 3.5f, MutedFill);
            Round(pan.Thumb(scroll), 3.5f, slider?.Pan == pan ? Accent : C("B3C5C0"));
        }
    }

    internal Rect? TableThumb(int index) => pans.GetValueOrDefault(index)?.Thumb(scroll);

    private void Slide(TablePan pan, float value)
    {
        value = Math.Clamp(value, 0, pan.Maximum);
        if (pan.Offset == value) return;
        pan.Offset = value;
        arranged = null;
        Refresh(follow: false);
    }

    private bool WheelTable(WheelEvent e)
    {
        var point = Local(e.Position);
        float dx = e.DeltaX;
        if (e.Modifiers.HasFlag(KeyModifiers.Shift) && dx == 0) dx = e.DeltaY;
        if (dx == 0) return false;
        foreach (var pan in pans.Values)
        {
            if (point.X < pan.Left || point.X > pan.Left + pan.Width ||
                point.Y + scroll < pan.Top || point.Y + scroll > pan.Bottom + BarHeight) continue;
            Slide(pan, pan.Offset + dx);
            return true;
        }
        return false;
    }

    private bool BeginSlide(Point point, long pointer)
    {
        foreach (var pan in pans.Values)
        {
            if (!pan.Track(scroll).Contains(point)) continue;
            var thumb = pan.Thumb(scroll);
            if (point.X < thumb.Left || point.X > thumb.Right)
                Slide(pan, pan.Offset + (point.X < thumb.Left ? -1 : 1) * pan.Width * 0.9f);
            slider = (pan, point.X, pan.Offset);
            pressedPointer = pointer;
            Element!.SetPointerCapture(pointer);
            Cursor = "pointer";
            InvalidateVisual();
            return true;
        }
        return false;
    }
}
