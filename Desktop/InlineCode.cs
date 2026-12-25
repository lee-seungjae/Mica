using System.Text;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace Mica;

public sealed partial class EditorSurface
{
    // 여백은 줄바꿈 계산에 포함하되 문서, 클립보드, 입력기의 UTF-16 위치에는 포함하지 않는다.
    private sealed class InlineCode(double em)
    {
        public const double Scale = 0.85;
        public static readonly FontFamily Font = new("SF Mono, Menlo, Consolas, Liberation Mono, DejaVu Sans Mono, " + Fonts.Name);
        public static readonly IBrush Foreground = C("1F2328"), Background = C("F0F1F2");
        private const char Space = '\u00a0';
        private static readonly double CellWidth = MeasureCell();
        // 기준 화면의 고정폭 글자 한 칸은 0.52em이다. 글꼴이 바뀌어도 같은 폭을 유지한다.
        public static double FontSize(double em) => em * 0.52 / CellWidth;
        private readonly List<int> edges = [], spaces = [];
        private readonly GenericTextRunProperties padding = new(new Typeface(Font), em * 0.4 / CellWidth,
            foregroundBrush: Foreground);

        private static double MeasureCell()
        {
            var glyphs = new Typeface(Font).GlyphTypeface;
            if (glyphs.CharacterToGlyphMap.TryGetGlyph(Space, out var glyph) &&
                glyphs.TryGetHorizontalGlyphAdvance(glyph, out var advance) && advance > 0)
                return (double)advance / glyphs.Metrics.DesignEmHeight;
            return 0.6;
        }

        public void AddSpace(int offset, StringBuilder text, List<ValueSpan<TextRunProperties>> styles)
        {
            edges.Add(offset);
            spaces.Add(text.Length);
            styles.Add(new(text.Length, 1, padding));
            text.Append(Space);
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

        public void DrawBackgrounds(DrawingContext context, TextLayout layout, Vector origin)
        {
            double height = em * (1.1 + 2 * 0.2);
            for (int i = 0; i < spaces.Count; i += 2)
            {
                int first = layout.GetLineIndexFromCharacterIndex(spaces[i], false);
                int last = layout.GetLineIndexFromCharacterIndex(spaces[i + 1], false);
                int line = first;
                foreach (var box in layout.HitTestTextRange(spaces[i], spaces[i + 1] + 1 - spaces[i]))
                {
                    // 한글과 섞이면 줄의 수직 중앙과 코드의 중앙이 달라지므로 기준선에 맞춘다.
                    double top = box.Y + layout.TextLines[line].Baseline - 1.1 * em;
                    var rect = new Rect(box.X, top, box.Width, height).Translate(origin);
                    double left = line == first ? 6 : 0, right = line == last ? 6 : 0;
                    context.DrawRectangle(Background, null, new RoundedRect(rect, left, right, right, left));
                    if (line < last) line++;
                }
            }
        }
    }

    private static (string Text, List<ValueSpan<TextRunProperties>> Styles, InlineCode? Code)
        PrepareText(Block block, double size)
    {
        var styles = new List<ValueSpan<TextRunProperties>>();
        if (block.Kind == Kind.Code) return (block.Text, styles, null);
        InlineCode? code = null;
        StringBuilder? text = null;
        foreach (var (start, end, ink) in block.Content.Runs())
        {
            // 굵기나 링크가 중간에 바뀌어도 연속된 인라인 코드는 하나의 배경을 공유한다.
            bool inline = ink.Has(Mark.Code);
            if (inline && (start == 0 || !block.Content.Styles[start - 1].Has(Mark.Code)))
            {
                code ??= new(size * InlineCode.Scale);
                text ??= new StringBuilder(block.Length + 2).Append(block.Text, 0, start);
                code.AddSpace(start, text, styles);
            }
            if (ink != default) styles.Add(new(text?.Length ?? start, end - start, StyleFor(block, ink)));
            text?.Append(block.Text, start, end - start);
            if (inline && (end == block.Length || !block.Content.Styles[end].Has(Mark.Code)))
                code!.AddSpace(end, text!, styles);
        }
        return (text?.ToString() ?? block.Text, styles, code);
    }
}
