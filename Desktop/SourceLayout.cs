using System.Text.RegularExpressions;
using AwAUI.Graphics.Text;

namespace Oonmo;

public sealed partial class EditorSurface
{
    private static readonly Color SourceHeading = C("0550AE"), SourceCode = C("116329"),
        SourceMark = C("8250DF"), SourceLink = C("0969DA");
    private static readonly Regex TitleLine = new(@"^ {0,3}#{1,6}(?:[ \t]|$)");
    private static readonly Regex SourceTokens = new(
        @"\\.|(?<code>`+[^`\r\n]+`+)|(?<link>!?\[[^\]\r\n]*\]\([^\r\n)]*\))|(?<mark>\*{1,3}|_{1,3}|~~)",
        RegexOptions.NonBacktracking);

    // 색상만 지정한다. 서식 기호도 실제 글자이므로 선택과 입력 위치를 따로 변환하지 않는다.
    private LayoutEntry SourceLayout(Block block, float width, bool fenced)
    {
        if (cache.TryGetValue(block, out var entry) && entry.Width == width && entry.Fenced == fenced) return entry;
        var text = block.Text;
        Color ink = fenced ? SourceCode : TitleLine.IsMatch(text) ? SourceHeading : BodyInk;
        var builder = Engine.CreateParagraphBuilder(new ParagraphStyle
        {
            TextStyle = new() { FontFamilies = InlineLayout.CodeFonts, FontSize = 15, Color = ink },
            LineHeight = LineHeight.Pixels(24),
            WhiteSpace = WhiteSpace.BreakSpaces,
            OverflowWrap = OverflowWrap.BreakWord
        });
        int at = 0;
        if (!fenced)
        {
            foreach (Match token in SourceTokens.Matches(text))
            {
                if (token.ValueSpan[0] == '\\') continue;
                if (token.Groups["mark"].Success)
                {
                    // 식별자 속 밑줄과 목록 글머리는 강조 기호로 표시하지 않는다.
                    int end = token.Index + token.Length;
                    if (token.ValueSpan[0] == '_' && token.Index > 0 && end < text.Length &&
                        char.IsLetterOrDigit(text[token.Index - 1]) && char.IsLetterOrDigit(text[end])) continue;
                    if (token.ValueSpan[0] == '*' && token.Length == 1 && end < text.Length &&
                        char.IsWhiteSpace(text[end]) && text.AsSpan(0, token.Index).Trim().IsEmpty) continue;
                }
                if (token.Index > at) builder.AddText(text[at..token.Index]);
                builder.PushStyle(new TextStyle
                {
                    FontFamilies = InlineLayout.CodeFonts, FontSize = 15,
                    Color = token.Groups["code"].Success ? SourceCode : token.Groups["link"].Success ? SourceLink : SourceMark
                });
                builder.AddText(token.Value);
                builder.Pop();
                at = token.Index + token.Length;
            }
        }
        if (at < text.Length || text.Length == 0) builder.AddText(text[at..]);
        var layout = builder.Build();
        layout.Layout(width);
        return cache[block] = new(width, layout, null) { Fenced = fenced };
    }

    // 펜스 상태는 앞줄에 따라 달라진다. 여는 줄만 고쳐도 닫는 줄까지 색상을 다시 계산한다.
    private static bool InFence(string text, ref char marker, ref int length)
    {
        var line = text.AsSpan().TrimStart(' ');
        if (text.Length - line.Length > 3 || line.Length < 3 || line[0] is not ('`' or '~')) return length > 0;
        int n = 1;
        while (n < line.Length && line[n] == line[0]) n++;
        if (length > 0)
        {
            if (line[0] == marker && n >= length && line[n..].Trim().IsEmpty) length = 0;
            return true;
        }
        if (n < 3 || line[0] == '`' && line[n..].Contains('`')) return false;
        marker = line[0];
        length = n;
        return true;
    }

    private void LayoutSource(float x, float width, ref float y)
    {
        var blocks = Editor.Doc.Blocks;
        float gutter = 24 + 9 * Math.Max(2, blocks.Count.ToString().Length);
        width = Math.Max(40, width - gutter);
        char marker = default;
        int fence = 0, pos = 0;
        foreach (var block in blocks)
        {
            var entry = SourceLayout(block, width, InFence(block.Text, ref marker, ref fence));
            rows.Add(new(block, entry, pos, x + gutter, y, width, null));
            y += entry.Layout.Height;
            pos += block.Length + 1;
        }
    }

    private void DrawLineNumber(int index, Row row)
    {
        float right = row.X - 24;
        Label((index + 1).ToString(), right, row.Y + row.Layout.GetLine(0).Height / 2, 13,
            index == sourceCaretLine ? Accent : MutedInk, rightLimit: right);
    }

    private int sourceCaretLine;
    private int lastCaret;

    // 캐럿이 화면 밖에 있다면 전환 전 읽던 첫 줄을 고정한다.
    private ResizeAnchor? ModeAnchor()
    {
        if (arranged == null || rows.Count == 0 || arranged.IsSource == Editor.SourceMode) return null;
        int index = arranged.Locate(lastCaret).Index;
        var caret = rows[index].Caret(lastCaret, upstream);
        if (caret.Bottom > searchInset && caret.Top < viewport.Bottom)
            return new(Editor.Row, Editor.Caret, caret.Top, true);
        var row = rows.FirstOrDefault(r => r.OuterBottom > searchInset);
        if (row == null) return null;
        int offset = row.Start;
        if (row.Figure == null) offset += row.StartOf(row.Layout.GetLine(row.LineAtY(searchInset)));
        int target = Editor.MapPosition(arranged, offset);
        return new(Editor.Doc.Locate(target).Index, target, row.Caret(offset).Top, false);
    }
}
