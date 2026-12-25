using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Mica;

public sealed partial class Workspace
{
    private sealed record Button(string Id, Rect Bounds, Action? Action);
    private readonly List<Button> buttons = [];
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
    private readonly Dictionary<(string Text, double Size, IBrush Brush, bool Bold), TextLayout> labels = [];

    private void ClearLabels()
    {
        foreach (var label in labels.Values) label.Dispose();
        labels.Clear();
    }

    private void Label(string text, double x, double y, double size, IBrush color, bool bold = false, bool center = false)
    {
        var key = (text, size, color, bold);
        if (!labels.TryGetValue(key, out var t))
        {
            // Filenames and counts vary. Bound the cache even during long edits.
            if (labels.Count >= 128) ClearLabels();
            var face = new Typeface(Fonts, weight: bold ? FontWeight.Bold : FontWeight.Normal);
            labels[key] = t = new TextLayout(text, face, size, color);
        }
        t.Draw(dc, new Point(Math.Round(x - (center ? t.Width / 2 : 0)), Math.Round(y - t.Height / 2)));
    }

    private static string Title(Kind kind) => kind switch
    {
        >= Kind.H1 and <= Kind.H6 => "제목 " + (kind - Kind.H1 + 1),
        Kind.Body => "본문",
        Kind.Task => "체크리스트",
        Kind.Bullet => "글머리 목록",
        Kind.Number => "번호 목록",
        Kind.Code => "코드 블록",
        Kind.Rule => "구분선",
        _ => "인용문"
    };
    private void Icon(string id, Point p, IBrush color)
    {
        void Path(params double[] v)
        {
            for (int i = 2; i < v.Length; i += 2)
                Line(p.X + v[i - 2], p.Y + v[i - 1], p.X + v[i], p.Y + v[i + 1], color, 1.65f);
        }
        switch (id)
        {
            case "new": Path(-7, 0, 7, 0); Path(0, -7, 0, 7); break;
            case "open": Path(-8, 6, -8, -6, -2, -6, 0, -4, 7, -4, 7, -1); Path(-8, 6, -5, -1, 9, -1, 6, 6, -8, 6); break;
            case "save": Path(-7, -7, 4, -7, 7, -4, 7, 7, -7, 7, -7, -7); Path(-3, 7, -3, 1, 3, 1, 3, 7); Path(2, -7, 2, -3); break;
            case "kind": Path(-4, -2, 0, 2, 4, -2); break;
            case "undo" or "redo":
                int d = id == "undo" ? 1 : -1;
                Path(-2 * d, -7, -7 * d, -2, -2 * d, 3); Path(-7 * d, -2, 2 * d, -2, 5 * d, -1, 7 * d, 2, 7 * d, 6);
                break;
            case "B": Label("B", p.X, p.Y, 17, color, true, true); break;
            case "I": Path(-1, -6, 6, -6); Path(-6, 6, 1, 6); Path(3, -6, -3, 6); break;
            case "S": Label("S", p.X, p.Y, 16, color, false, true); Path(-7, 0, 7, 0); break;
            case "code": Path(-5, -5, -10, 0, -5, 5); Path(5, -5, 10, 0, 5, 5); Path(-2, 8, 2, -8); break;
            case "task": dc.DrawRectangle(null, new Pen(color, 1.5), new Rect(p.X - 7, p.Y - 7, 14, 14), 3, 3); Path(-4, 0, -1, 3, 4, -3); break;
            case "quote":
                for (int k = -7; k < 5; k += 9)
                {
                    Round(new(p.X + k, p.Y - 5, 6, 7), 1.4f, color);
                    Path(k + 5, 1, k + 4, 4, k + 1, 6);
                }
                break;
            case "number" or "bullet":
                for (int i = 0; i < 3; i++)
                {
                    int y = i * 6 - 6;
                    Path(-3, y, 9, y);
                    if (id == "bullet") Circle(new(p.X - 8, p.Y + y), 1.6f, color);
                    else Label((i + 1).ToString(), p.X - 8, p.Y + y, 7, color, true, true);
                }
                break;
        }
    }
    private string hint = "";
    private void Tool(string id, Rect rect, string help, Action action, bool active = false, bool disabled = false)
    {
        buttons.Add(new(id, rect, disabled ? null : action));
        if (hover == id) hint = help;
        if (active || hover == id && !disabled) Round(rect, 6, active ? C("D9F0E9") : C("ECF0EE"));
        var color = disabled ? C("B6C0BD") : active ? Accent : C("3D4C4D");
        if (id == "kind")
        {
            Label(Title(Editor.Current.Kind), rect.X + 9, rect.Center.Y, 13, color, true);
            Icon(id, new(rect.Right - 12, rect.Center.Y), color);
        }
        else Icon(id, rect.Center, color);
    }
    private void Chrome(Rect box)
    {
        hint = "";
        double left = box.X, right = box.Right, top = box.Top, y = top + 29;
        Fill(new(left, top, box.Width, 58), Paper);
        Round(new(left + 23, y - 15, 30, 30), 9, Accent);
        Line(left + 30, y + 7, left + 30, y - 6, Paper, 2.4f);
        Line(left + 29, y - 6, left + 39, y + 3, Paper, 2.4f);
        Line(left + 37, y + 3, left + 47, y - 6, Paper, 2.4f);
        Line(left + 46, y - 6, left + 46, y + 7, Paper, 2.4f);
        Label("Mica", left + 62, y, 19, InkColor, true);
        Line(left + 124, y - 9, left + 124, y + 9, Border);
        using (dc.PushClip(new Rect(left + 135, top, right - left - 330, 58)))
            Label(name + (Dirty ? "  •" : ""), left + 144, y, 14, Dirty ? Accent : InkColor);
        Tool("new", new(right - 195, y - 16, 34, 32), "새 문서   Ctrl+N", New);
        Tool("open", new(right - 155, y - 16, 34, 32), "파일 열기   Ctrl+O", Open);
        var save = new Rect(right - 105, y - 17, 82, 34);
        buttons.Add(new("save", save, () => Save()));
        Round(save, 8, hover == "save" ? C("0A6357") : Accent);
        Icon("save", new(save.Left + 21, y), Paper);
        Label("저장", save.Left + 39, y, 14, Paper, true);

        double u = Math.Min(41, (box.Width - 164) / 10), x = Math.Round(box.Center.X - (u * 10 + 155) / 2);
        y += 54;
        Fill(new(left, top + 58, box.Width, 50), C("F8FAF9"));
        Line(left, top + 58, right, top + 58, Border);
        Line(left, top + 108, right, top + 108, Border);
        void Item(string id, string desc, Action command, bool active = false, bool muted = false)
        {
            Tool(id, new(x + 2, y - 16, u - 4, 32), desc, command, active, muted);
            x += u;
        }
        void Sep()
        {
            Line(x + 8, y - 10, x + 8, y + 10, C("D8E0DD"));
            x += 17;
        }
        void BlockTool(string id, Kind kind)
        {
            bool active = Editor.Current.Kind == kind;
            Item(id, Title(kind), () => Editor.SetKind(active ? Kind.Body : kind), active);
        }
        Item("undo", "실행 취소   Ctrl+Z", Editor.Undo, false, !Editor.CanUndo);
        Item("redo", "다시 실행   Ctrl+Shift+Z", Editor.Redo, false, !Editor.CanRedo);
        Sep();
        double menuX = x;
        Tool("kind", new(x, y - 16, 104, 32), "문단 스타일", () => menu = true, menu);
        x += 104;
        Sep();
        Item("B", "굵게   Ctrl+B", () => Editor.Toggle(Mark.Bold), Editor.Style.Has(Mark.Bold));
        Item("I", "기울임   Ctrl+I", () => Editor.Toggle(Mark.Italic), Editor.Style.Has(Mark.Italic));
        Item("S", "취소선   Ctrl+Shift+X", () => Editor.Toggle(Mark.Strike), Editor.Style.Has(Mark.Strike));
        Item("code", "인라인 코드   Ctrl+E", () => Editor.Toggle(Mark.Code), Editor.Style.Has(Mark.Code));
        Sep();
        BlockTool("bullet", Kind.Bullet);
        BlockTool("number", Kind.Number);
        BlockTool("task", Kind.Task);
        BlockTool("quote", Kind.Quote);

        double foot = viewport.Bottom;
        Fill(new(left, foot, box.Width, 35), C("FAFBFA"));
        Line(left, foot, right, foot, Border);
        Circle(new(left + 28, foot + 17), 3.5f, Dirty ? C("D19442") : Accent);
        string message = hint != "" ? hint : status != "" ? status : Dirty ? "변경 사항 있음" : file == null ? "새 문서" : "저장됨";
        using (dc.PushClip(new Rect(left, foot, box.Width - 255, 35)))
            Label(message, left + 41, foot + 17, 12, Muted);
        string count = (Editor.HasSelection ? Editor.SelectedText : Editor.Doc.Text).Replace("\n", "").Length.ToString("N0");
        Label(count + (Editor.HasSelection ? "자 선택" : "자"), right - 228, foot + 17, 12, Muted);
        Label("UTF-8", right - 146, foot + 17, 12, Muted);
        Line(right - 97, foot + 12, right - 97, foot + 23, Border);
        Label("Markdown", right - 82, foot + 17, 12, Muted);
        if (!menu) return;
        Kind[] kinds = [Kind.Body, Kind.H1, Kind.H2, Kind.H3, Kind.H4, Kind.H5, Kind.H6, Kind.Code];
        double h = Math.Min(34, (box.Height - 158) / kinds.Length);
        var popup = new Rect(menuX, top + 104, 148, h * kinds.Length + 12);
        var shadow = new BoxShadow { OffsetY = 5, Blur = 16, Color = Color.Parse("#22143C39") };
        dc.DrawRectangle(Paper, new Pen(Border), popup, 10, 10, new BoxShadows(shadow));
        for (int j = 0; j < kinds.Length; j++)
        {
            var k = kinds[j];
            var hit = new Rect(menuX + 6, top + 110 + j * h, 136, h);
            string id = "kind" + j;
            buttons.Add(new(id, hit, () => Editor.SetKind(k)));
            if (hover == id || Editor.Current.Kind == k) Round(hit, 5, Mint);
            Label(Title(k), hit.X + 10, hit.Center.Y, 14, Editor.Current.Kind == k ? Accent : InkColor, k != Kind.Body);
        }
    }
}
