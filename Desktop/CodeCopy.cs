namespace Oonmo;

public sealed partial class EditorSurface
{
    private const float CopyButtonSize = 32;
    private readonly List<int> codePanels = [];
    private int? hoveredCopy, pressedCopy, copiedCode;
    private int copyVersion;

    private static Rect CopyButton(Row row) =>
        new(row.X + row.Width + CodePadding - CopyButtonSize - 8, row.OuterTop + 8, CopyButtonSize, CopyButtonSize);

    private int? CopyButtonAt(Point point)
    {
        EnsureRows();
        if (!viewport.Contains(point)) return null;
        foreach (int i in codePanels)
        {
            var row = rows[i];
            if (row.OuterTop > point.Y) break;
            if (CopyButton(row).Contains(point)) return i;
        }
        return null;
    }

    private void HoverCopy(int? index)
    {
        if (hoveredCopy == index) return;
        hoveredCopy = index;
        if (index == null) Cursor = textCursor;
        InvalidateVisual();
    }

    private void ClearCopyFeedback()
    {
        if (copiedCode == null) return;
        copyVersion++;
        copiedCode = null;
        InvalidateVisual();
    }

    private async void ShowCopied(int index)
    {
        int version = copyVersion;
        copiedCode = index;
        InvalidateVisual();
        await Task.Delay(2000);
        // 연속으로 복사했을 때 이전 타이머가 새 체크 표시를 지우지 않게 한다.
        if (version == copyVersion) ClearCopyFeedback();
    }

    private void DrawCopyButton(int index)
    {
        var row = rows[index];
        var box = CopyButton(row);
        if (!box.Intersects(viewport)) return;
        bool hover = hoveredCopy == index, copied = copiedCode == index;
        var background = hover ? C("EAF0F1") : Paper;
        Round(box, 6, background);
        dc.StrokeRoundRect(new(box, 6), copied ? Accent : hover ? C("9CAAB0") : RuleColor, new(1));
        float x = box.Center.X, y = box.Center.Y;
        if (copied)
        {
            Line(x - 7, y, x - 2, y + 5, Accent, 2);
            Line(x - 2, y + 5, x + 7, y - 5, Accent, 2);
        }
        else
        {
            var ink = hover ? InkColor : MutedInk;
            dc.StrokeRoundRect(new(new Rect(x - 3, y - 7, 10, 10), 2), ink, new(1.5f));
            var front = new Rect(x - 7, y - 3, 10, 10);
            Round(front, 2, background);
            dc.StrokeRoundRect(new(front, 2), ink, new(1.5f));
        }
        if (!hover) return;
        // 첫 줄이 길 때는 코드 끝을 가리지 않도록 버튼 위에 툴팁을 띄운다.
        var tip = box.Top >= 34 && row.X + row.Layout.GetLine(0).Width > box.Left - 90
            ? new Rect(box.Right - 74, box.Top - 32, 74, 26)
            : new Rect(box.Left - 82, Math.Max(2, y - 13), 74, 26);
        Round(tip, 6, InkColor);
        Label(copied ? "복사 완료" : "코드 복사", tip.Left + 11, tip.Center.Y, 13, Paper);
    }
}
