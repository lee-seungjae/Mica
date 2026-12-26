using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Oonmo;

public static partial class Markdown
{
    // 실제 이미지로 해석한 경로만 수집한다. 코드 예제나 링크에 같은 문자열이 있어도 수정하지 않는다.
    private readonly record struct ImageOffsets(List<(int Start, int Length, bool Html)>? Paths, int Origin = 0, Func<int, int>? Map = null)
    {
        public bool Enabled => Paths != null;
        public ImageOffsets At(int offset) => new(Paths, Origin + offset, Map);
        public void Add(int start, int length, bool html = false) =>
            Paths?.Add((Map?.Invoke(Origin + start) ?? Origin + start, length, html));

        // 여러 줄에 걸친 링크를 읽을 때 제거한 인용 기호와 목록 들여쓰기를 원문 위치에 더한다.
        public ImageOffsets ForLines(InputLine[] lines, int first, int last)
        {
            int Translate(int offset)
            {
                int line = first;
                while (line < last && offset > lines[line].Text.Length)
                {
                    offset -= lines[line].Text.Length + lines[line].Eol.Length;
                    line++;
                }
                return lines[line].Start + lines[line].Raw.Length - lines[line].Text.Length + offset;
            }
            return new(Paths, 0, Translate);
        }
    }

    public static Document WithImagePaths(Document original, ImmutableList<Block> blocks)
    {
        var written = original.WithBlocks(blocks);
        if (original.Verbatim is not { } raw) return written;
        var paths = new List<(int Start, int Length, bool Html)>();
        Read(raw, new ImageOffsets(paths));
        var result = new StringBuilder();
        int index = 0, cursor = 0;
        for (int i = 0; i < blocks.Count; i++)
        {
            foreach (var (at, before) in original.Blocks[i].Content.Images())
            {
                if (index >= paths.Count) throw new InvalidDataException("원문의 이미지 경로를 확인할 수 없습니다.");
                var (start, length, html) = paths[index++];
                string target = blocks[i].Content.Styles[at].Image!.Target;
                if (target == before.Target) continue;
                // 참조형 이미지는 공유 정의가 아니라 그 이미지가 쓰인 자리 전체를 바꾼다.
                string path = before.Reference != null
                    ? Inline(blocks[i].Content.Styles[at].Image!.AsRich(), blocks[i].Leaf)
                    : html ? WebUtility.HtmlEncode(target) : WritePath(target, null, before.Angled);
                result.Append(raw, cursor, start - cursor).Append(path);
                cursor = start + length;
            }
        }
        if (index != paths.Count) throw new InvalidDataException("원문의 이미지 수가 달라졌습니다.");
        return written with { Verbatim = result.Append(raw, cursor, raw.Length - cursor).ToString() };
    }

    // 한 줄짜리 img만 읽는다. 따옴표 안의 >와 ]는 태그나 바깥 링크를 닫지 않는다.
    private const string ImageAttribute =
        """[ \t]+(?<key>[a-z_:][\w.:-]*)[ \t]*=[ \t]*""" +
        """(?:"(?<value>[^"\r\n]*)"|'(?<value>[^'\r\n]*)'|(?<value>(?:[^\s"'=<>`/]|/(?!>))+))""";
    private static readonly Regex ImageTag = new(
        @"\G<img(?>(?:" + ImageAttribute + @")+)[ \t]*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static DocumentImage? ReadImageTag(string text, int start, out int length, ImageOffsets images = default)
    {
        length = 0;
        if (!text.AsSpan(start).StartsWith("<img", StringComparison.OrdinalIgnoreCase)) return null;
        var tag = ImageTag.Match(text, start);
        if (!tag.Success) return null;
        var keys = tag.Groups["key"].Captures;
        var values = tag.Groups["value"].Captures;
        int src = -1;
        string? path = null;
        string alt = "", title = "";
        int? width = null;
        for (int i = 0; i < keys.Count; i++)
        {
            string value = WebUtility.HtmlDecode(values[i].Value);
            string key = keys[i].Value.ToLowerInvariant();
            if (value.Contains('\0') || key != "title" && value.AsSpan().ContainsAny('\r', '\n')) return null;
            switch (key)
            {
                case "src": src = i; path = value; break;
                case "alt": alt = value; break;
                case "title":
                    title = QuoteTitle(value);
                    break;
                case "width":
                    string pixels = value.Trim();
                    if (pixels.EndsWith("px", StringComparison.OrdinalIgnoreCase)) pixels = pixels[..^2];
                    if (int.TryParse(pixels, NumberStyles.None, CultureInfo.InvariantCulture, out int w) && w > 0)
                        width = w;
                    break;
            }
        }
        if (path == null) return null;
        images.Add(values[src].Index, values[src].Length, html: true);
        length = tag.Length;
        return new DocumentImage(alt, path) { Width = width, Title = title };
    }

    private static bool IsImageLine(string line)
    {
        int start = line.Length - line.AsSpan().TrimStart(" \t").Length;
        return ReadImageTag(line, start, out int length) != null &&
            line.AsSpan(start + length).TrimEnd(" \t").IsEmpty;
    }

    // 문단 첫 줄이 img 태그 하나면 GFM은 다음 줄도 HTML로 처리한다.
    // 원문을 보존한 줄과 새로 쓴 줄 모두 강제 개행은 역슬래시로, 단일 개행은 공백으로 잇는다.
    private static string ProtectImageBreak(Block block, string value)
    {
        if (block.Leaf != Kind.Body || block.Length < 2 || block.Content.Styles[0].Image == null) return value;
        int end = value.IndexOfAny(['\r', '\n']);
        if (end < 0 || !IsImageLine(value[..end])) return value;
        string tag = value[..end].TrimEnd(' ', '\t');
        return block.Text[1] == '\n' ? tag + "\\" + value[end..] :
            tag + " " + value[end..].TrimStart('\r', '\n', ' ', '\t');
    }

    private static string WriteImageTag(DocumentImage image)
    {
        static string Attribute(string value) => WebUtility.HtmlEncode(value.ReplaceLineEndings(" "));
        string title = DecodeLinkTitle(image.Title) is { } value
            ? $" title=\"{WebUtility.HtmlEncode(value).ReplaceLineEndings("&#10;")}\"" : "";
        return $"<img src=\"{Attribute(image.Target)}\" alt=\"{Attribute(image.Alt)}\" width=\"{image.Width}\"{title}>";
    }
}
