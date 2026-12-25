using System.Xml;
using System.Xml.Linq;
using SkiaSharp;
using Svg.Skia;

namespace Mica;

// 외부 배지는 도형과 텍스트만 새 SVG에 옮겨 한 번 그린다.
// 원문의 스타일시트, 스크립트, 파일 참조 등은 렌더러로 전달하지 않는다.
internal static class StaticSvg
{
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private static readonly HashSet<string> Elements = [
        "svg", "g", "defs", "clipPath", "linearGradient", "radialGradient", "stop",
        "rect", "circle", "ellipse", "line", "path", "polygon", "polyline", "text", "tspan"
    ];
    private static readonly HashSet<string> Attributes = [
        "id", "width", "height", "viewBox", "preserveAspectRatio", "transform", "opacity",
        "x", "y", "x1", "x2", "y1", "y2", "rx", "ry", "cx", "cy", "r", "dx", "dy", "d", "points",
        "fill", "fill-rule", "fill-opacity", "stroke", "stroke-width", "stroke-opacity", "stroke-linecap",
        "stroke-linejoin", "clip-path", "stop-color", "stop-opacity", "offset", "gradientUnits", "gradientTransform",
        "font-family", "font-size", "font-weight", "text-anchor", "textLength", "lengthAdjust"
    ];

    private static XElement Clean(XElement node, int depth, ref int count, bool inClip = false)
    {
        string name = node.Name.LocalName;
        if (depth > 24 || ++count > 2000 || !Elements.Contains(name) || depth > 0 && name == "svg" ||
            node.Name.Namespace != Svg && node.Name.Namespace != XNamespace.None) throw new InvalidDataException();
        inClip |= name == "clipPath";
        var result = new XElement(Svg + name);
        foreach (var attr in node.Attributes())
        {
            string key = attr.Name.LocalName;
            if (attr.Name.Namespace != XNamespace.None || !Attributes.Contains(key)) continue;
            string value = attr.Value.Trim();
            if (value.Contains("url", StringComparison.OrdinalIgnoreCase) &&
                (inClip || key is not ("fill" or "stroke" or "clip-path") ||
                 !System.Text.RegularExpressions.Regex.IsMatch(value, @"^url\(#[A-Za-z0-9_-]+\)$")))
                throw new InvalidDataException();
            result.SetAttributeValue(key, value);
        }
        foreach (var child in node.Nodes())
        {
            if (child is XElement element)
            {
                if (element.Name.LocalName is "title" or "desc" or "metadata" or "style" or "filter") continue;
                result.Add(Clean(element, depth + 1, ref count, inClip));
            }
            else if (child is XText text && name is "text" or "tspan") result.Add(text.Value);
        }
        return result;
    }

    internal static byte[] Sanitize(byte[] bytes)
    {
        if (bytes.Length > 512 * 1024) throw new InvalidDataException();
        using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 512 * 1024
        });
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "svg") throw new InvalidDataException();
        int count = 0;
        using var safe = new MemoryStream();
        Clean(root, 0, ref count).Save(safe, SaveOptions.DisableFormatting);
        return safe.ToArray();
    }

    internal static byte[] Render(byte[] sanitized, int? pixelWidth = null)
    {
        using var safe = new MemoryStream(sanitized, false);
        using var svg = new SKSvg();
        var picture = svg.Load(safe) ?? throw new InvalidDataException();
        var bounds = picture.CullRect;
        if (!(bounds.Width > 0 && bounds.Height > 0 && bounds.Width <= 4096 && bounds.Height <= 4096 &&
            bounds.Width * bounds.Height <= 4_000_000)) throw new InvalidDataException();
        // 화면 배율이 높아져도 초기 로딩과 같은 픽셀 한도를 지킨다.
        double ratio = (double)bounds.Height / bounds.Width;
        int width = (int)Math.Ceiling(bounds.Width);
        if (pixelWidth.HasValue)
        {
            double limit = Math.Min(4096, Math.Min(4096 / ratio, Math.Sqrt(4_000_000 / ratio)));
            width = Math.Clamp(pixelWidth.Value, 1, Math.Max(1, (int)limit));
        }
        int height = pixelWidth.HasValue
            ? (int)Math.Clamp(Math.Round(width * ratio), 1, Math.Min(4096, 4_000_000 / width))
            : (int)Math.Ceiling(bounds.Height);
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(width / bounds.Width, height / bounds.Height);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
