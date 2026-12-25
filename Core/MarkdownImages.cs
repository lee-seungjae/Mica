using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Mica;

public static partial class Markdown
{
    // 한 줄짜리 img만 읽는다. 따옴표 안의 >와 ]는 태그나 바깥 링크를 닫지 않는다.
    private const string ImageAttribute =
        """[ \t]+(?<key>[a-z_:][\w.:-]*)[ \t]*=[ \t]*""" +
        """(?:"(?<value>[^"\r\n]*)"|'(?<value>[^'\r\n]*)'|(?<value>(?:[^\s"'=<>`/]|/(?!>))+))""";
    private static readonly Regex ImageTag = new(
        @"\G<img(?>(?:" + ImageAttribute + @")+)[ \t]*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static DocumentImage? ReadImageTag(string text, int start, out int length)
    {
        length = 0;
        if (!text.AsSpan(start).StartsWith("<img", StringComparison.OrdinalIgnoreCase)) return null;
        var tag = ImageTag.Match(text, start);
        if (!tag.Success) return null;
        var keys = tag.Groups["key"].Captures;
        var values = tag.Groups["value"].Captures;
        string? path = null;
        string alt = "", title = "";
        int? width = null;
        for (int i = 0; i < keys.Count; i++)
        {
            string value = WebUtility.HtmlDecode(values[i].Value);
            if (value.Any(c => c is '\r' or '\n' or '\0')) return null;
            switch (keys[i].Value.ToLowerInvariant())
            {
                case "src": path = value; break;
                case "alt": alt = value; break;
                case "title":
                    title = " \"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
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
        string title = image.Title.Trim();
        if (title.Length >= 2)
        {
            string value = Regex.Replace(title[1..^1], """\\([\\"'])""", "$1");
            title = $" title=\"{Attribute(value)}\"";
        }
        return $"<img src=\"{Attribute(image.Target)}\" alt=\"{Attribute(image.Alt)}\" width=\"{image.Width}\"{title}>";
    }
}
