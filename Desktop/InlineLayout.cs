namespace Oonmo;

public sealed partial class EditorSurface
{
    private float? cellWidth;
    private float CellWidth => cellWidth ??= MeasureSpace();

    private float MeasureSpace()
    {
        var layout = Engine.CreateLayout("\u00a0", new ParagraphStyle
        {
            TextStyle = new() { FontSize = 100, FontFamilies = InlineLayout.CodeFonts },
            WhiteSpace = WhiteSpace.BreakSpaces
        }, 500);
        return layout.Width > 0 ? layout.Width / 100 : 0.6f;
    }

    // 코드와 키 이름의 여백, 자동 링크 끝의 역슬래시와 줄바꿈 제어 문자는 화면에만 추가한다.
    // 문서와 입력기의 위치는 원래 UTF-16 기준이다.
    private sealed class InlineLayout(float em, float cell, bool heading)
    {
        public const float CodeScale = 0.85f;
        public static readonly string[] CodeFonts = ["SF Mono", "Menlo", "Consolas", "Liberation Mono", "DejaVu Sans Mono", .. Fonts];
        public static readonly Color Background = C("F0F1F2");
        private readonly List<int> edges = [], inserted = [];
        private readonly List<(int Position, bool Keycap)> spaces = [];
        private readonly List<bool> trailing = [];

        private void Record(int offset, ParagraphBuilder builder, bool after)
        {
            edges.Add(offset);
            inserted.Add(builder.Length);
            trailing.Add(after);
        }

        public void AddSuffix(int offset, ParagraphBuilder builder, char value)
        {
            Record(offset, builder, after: true);
            builder.AddText([value]);
        }

        public void AddSpace(int offset, ParagraphBuilder builder, bool keycap)
        {
            Record(offset, builder, after: spaces.Count % 2 == 1);
            spaces.Add((builder.Length, keycap));
            float padding = keycap ? 6 : em * (heading ? 0.2f : 0.4f);
            builder.PushStyle(new TextStyle { FontFamilies = CodeFonts, FontSize = padding / cell,
                LineHeight = LineHeight.Multiple(1.5f) });
            builder.AddText("\u00a0");
            builder.Pop();
        }

        // 뒤에 붙인 글자까지 지난 위치에 캐럿을 둔다.
        public int Display(int offset)
        {
            int i = edges.BinarySearch(offset);
            return offset + (i < 0 ? ~i : i + (trailing[i] ? 1 : 0));
        }

        public int Source(int offset, bool character = false)
        {
            int i = inserted.BinarySearch(offset);
            if (i < 0) return offset - ~i;
            // 링크와 단어를 찾을 때는 뒤에 붙인 글자도 앞 글자의 일부로 처리한다.
            return edges[i] - (character && trailing[i] ? 1 : 0);
        }

        public void DrawBackgrounds(DrawingContext context, TextLayout layout, Point origin)
        {
            for (int i = 0; i < spaces.Count; i += 2)
            {
                var (start, keycap) = spaces[i];
                int end = spaces[i + 1].Position;
                int first = LineIndex(layout, start);
                int last = LineIndex(layout, end);
                int line = first;
                foreach (var box in Rects(layout, start, end + 1))
                {
                    // 기준선은 문단 시작점부터의 거리다. 한 줄에 여러 영역이 있어도 같은 기준선을 쓴다.
                    while (line < last && layout.GetLine(line + 1).Top <= box.Y) line++;
                    float baseline = layout.GetLine(line).Baseline + origin.Y;
                    float left = line == first ? 6 : 0, right = line == last ? 6 : 0;
                    if (keycap)
                    {
                        // 아래 테두리는 한 칸 더 두껍게 그려 인라인 코드와 구별한다.
                        var key = new Rect(box.X + origin.X, baseline - 13, box.Width, 19);
                        context.FillRoundRect(new(key, left, right, right, left), RuleColor);
                        if (box.Width <= 2) continue;
                        var face = new Rect(key.X + 1, key.Y + 1, key.Width - 2, key.Height - 3);
                        left = Math.Max(0, left - 1);
                        right = Math.Max(0, right - 1);
                        context.FillRoundRect(new(face, left, right, right, left), MutedFill);
                    }
                    else
                    {
                        float top = baseline - (heading ? 0.9f : 1.1f) * em;
                        var rect = new Rect(box.X + origin.X, top, box.Width, em * (heading ? 1.1f : 1.5f));
                        context.FillRoundRect(new(rect, left, right, right, left), Background);
                    }
                }
            }
        }
    }
}
