namespace Mica;

public sealed partial class EditorSurface
{
    private float? cellWidth;
    private float CellWidth => cellWidth ??= MeasureSpace();

    private float MeasureSpace()
    {
        var layout = Engine.CreateLayout("\u00a0", new ParagraphStyle
        {
            TextStyle = new() { FontSize = 100, FontFamilies = InlineCode.Font },
            WhiteSpace = WhiteSpace.BreakSpaces
        }, 500);
        return layout.Width > 0 ? layout.Width / 100 : 0.6f;
    }

    // 여백은 줄바꿈에 포함하지만 문서와 입력기에서 쓰는 위치는 원래 UTF-16 기준으로 유지한다.
    private sealed class InlineCode(float em, float cell, bool heading)
    {
        public const float Scale = 0.85f;
        public static readonly string[] Font = ["SF Mono", "Menlo", "Consolas", "Liberation Mono", "DejaVu Sans Mono", .. Fonts];
        public static readonly Color Background = C("F0F1F2");
        private readonly List<int> edges = [], spaces = [];

        public void AddSpace(int offset, ParagraphBuilder builder)
        {
            edges.Add(offset);
            spaces.Add(builder.Length);
            builder.PushStyle(new TextStyle { FontFamilies = Font, FontSize = em * (heading ? 0.2f : 0.4f) / cell,
                LineHeight = LineHeight.Multiple(1.5f) });
            builder.AddText("\u00a0");
            builder.Pop();
        }

        // 짝수 번째 여백은 코드 앞, 홀수 번째는 코드 뒤에 있다. 캐럿은 양쪽 여백 바깥에 둔다.
        public int Display(int offset)
        {
            int i = edges.BinarySearch(offset);
            return offset + (i < 0 ? ~i : i + i % 2);
        }

        public int Source(int offset, bool character = false)
        {
            int i = spaces.BinarySearch(offset);
            if (i < 0) return offset - ~i;
            // 링크와 단어를 찾을 때는 오른쪽 여백도 코드의 마지막 글자에 속한다.
            return edges[i] - (character ? i % 2 : 0);
        }

        public void DrawBackgrounds(DrawingContext context, TextLayout layout, Point origin)
        {
            for (int i = 0; i < spaces.Count; i += 2)
            {
                int first = LineIndex(layout, spaces[i]);
                int last = LineIndex(layout, spaces[i + 1]);
                int line = first;
                foreach (var box in Rects(layout, spaces[i], spaces[i + 1] + 1))
                {
                    // 기준선은 문단 시작점부터의 거리다. 한 줄에 여러 영역이 있어도 같은 기준선을 쓴다.
                    while (line < last && layout.GetLine(line + 1).Top <= box.Y) line++;
                    float top = layout.GetLine(line).Baseline - (heading ? 0.9f : 1.1f) * em;
                    var rect = new Rect(box.X + origin.X, top + origin.Y, box.Width, em * (heading ? 1.1f : 1.5f));
                    float left = line == first ? 6 : 0, right = line == last ? 6 : 0;
                    context.FillRoundRect(new(rect, left, right, right, left), Background);
                }
            }
        }
    }
}
