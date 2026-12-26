using Oonmo;
using static Checks;

static class ImageCodecs
{
    private sealed class LargeStream : MemoryStream
    {
        public override long Length => 64 * 1024 * 1024 + 1;
    }

    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { Eq(true, true, message); return; }
        throw new Exception(message);
    }

    public static void Run()
    {
        // 4×2 빨간 그림을 서로 다른 형식으로 인코딩한 고정 입력이다.
        void Red(string name, string encoded)
        {
            var data = Convert.FromBase64String(encoded);
            ImageStore.Validate(data);
            using var bitmap = ImageStore.Decode(data);
            Eq(bitmap.Size, new PixelSize(4, 2), name + " 크기");
            var color = bitmap.GetPixel(3, 1);
            Eq(color.R > 0.9 && color.G < 0.1 && color.B < 0.1 && color.A == 1, true, name + " 채널");
        }

        Red("PNG", "iVBORw0KGgoAAAANSUhEUgAAAAQAAAACCAIAAADwyuo0AAAACXBIWXMAAAABAAAAAQBPJcTWAAAAEElEQVR4nG" +
            "P4y8AARwzIHABuygfpbgaHdgAAAABJRU5ErkJggg==");
        Red("JPEG", "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYwLjMxLjEwMgD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBg" +
            "YGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABMAAEBAAAAAAAAAAAAAAAAAAAA" +
            "BgEBAQAAAAAAAAAAAAAAAAAABgcQAQAAAAAAAAAAAAAAAAAAAAARAQAAAAAAAAAAAAAAAAAAAAD/wAARCAACAA" +
            "QDASIAAhEAAxEA/9oADAMBAAIRAxEAPwCLAFF/f//Z");
        Red("GIF", "R0lGODlhBAACAIAAAP8AAAAAACwAAAAABAACAAACBwRBEARBEAUAOw==");
        Red("BMP", "Qk1OAAAAAAAAADYAAAAoAAAABAAAAAIAAAABABgAAAAAABgAAAAAAAAAAAAAAAAAAAAAAAAAAAD9AAD9AAD9AA" +
            "D9AAD9AAD9AAD9AAD9");
        Red("WebP 손실", "UklGRjwAAABXRUJQVlA4IDAAAADQAQCdASoEAAIAAgA0JaACdLoB+AADsAD+8Oj3/yC5YXXI1/8gP+QH/ID/+P" +
            "IAAAA=");
        Red("WebP 무손실", "UklGRhwAAABXRUJQVlA4TA8AAAAvA0AAAAcQ9Y/+ByKi/wEA");

        using var gray = ImageStore.Decode(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAgAAAACb+Tj3AAAADUlEQVR4AQECAP3/AHAAcgBxgyP0cQAAAABJRU" +
            "5ErkJggg=="));
        Eq(gray.GetPixel(0, 0), Color.FromRgb(85, 85, 85), "2비트 회색조 PNG");
        using var adam = ImageStore.Decode(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAAEFsT2yAAAAHklEQVR4AQETAOz/AP8AAP8AAAD//wAA/wD///" +
            "8A/0nJCPjK85lJAAAAAElFTkSuQmCC"));
        Eq(adam.GetPixel(1, 0), Color.FromRgb(0, 0, 255), "Adam7 PNG 오른쪽 위");
        Eq(adam.GetPixel(0, 1), Color.FromRgb(0, 255, 0), "Adam7 PNG 왼쪽 아래");

        void Transparent(string name, string encoded)
        {
            using var bitmap = ImageStore.Decode(Convert.FromBase64String(encoded));
            Eq(bitmap.GetPixel(0, 0), Color.FromRgb(255, 0, 0), name + " 불투명");
            Eq(bitmap.GetPixel(1, 0).A, 0f, name + " 투명");
        }
        Transparent("1비트 팔레트 PNG", "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAQMAAADO7O3JAAAABlBMVEX/AAAAAP9sof2OAAAAAnRSTlP/AOW3ME" +
            "oAAAANSURBVHgBAQIA/f8AQABCAEEgsJnLAAAAAElFTkSuQmCC");
        Transparent("RGB 투명색 PNG", "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAABnRSTlMAAAAAAP9DpOgcAAAAEklEQVR4AQEHAP" +
            "j/AP8AAAAA/wcAAf9VNrrHAAAAAElFTkSuQmCC");

        Transparent("16비트 RGB 투명색 PNG", "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABEAIAAAAr0DSeAAAABnRSTlMAAAAA///QgBVuAAAAGElEQVR4AQENAP" +
            "L/AP//AAAAAAAAAAD//xnzA/0CdogKAAAAAElFTkSuQmCC");
        using var four = ImageStore.Decode(Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABBAAAAAAUuc1XAAAAAnRSTlMAD+Ys0KkAAAANSURBVHgBAQIA/f8Arw" +
            "CxALD3DMbGAAAAAElFTkSuQmCC"));
        Eq(four.GetPixel(0, 0), Color.FromRgb(170, 170, 170), "4비트 PNG 회색조 확대");
        Eq(four.GetPixel(1, 0).A, 0f, "4비트 PNG 투명색은 확대 전 값으로 비교");

        var oversized = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAJxAAABOJAQAAAAD0cJlAAAAADUlEQVR4AQECAP3/AAAAAgABfgUN0gAAAABJRU" +
            "5ErkJggg==");
        Reject(() => ImageStore.Validate(oversized), "원격 캐시 전에 픽셀 제한");
        Reject(() => ImageStore.Decode(oversized).Dispose(), "저비트 PNG도 5천만 픽셀 제한");
        Reject(() => ImageStore.Decode([0, 0, 1, 0, 1, 0]).Dispose(), "ICO 형식 차단");
        Reject(() => ImageStore.Decode(oversized[..20]).Dispose(), "잘린 PNG 헤더");

        using var huge = new LargeStream();
        Reject(() => ImageStore.Read(huge, default).GetAwaiter().GetResult(), "로컬 파일 64MiB 제한");

        var normal = PngCodec.Encode(adam);
        byte[] WithChunk(string chunk) => [.. normal[..33], .. Convert.FromBase64String(chunk), .. normal[33..]];
        Eq(PngImage.ComparableSize(WithChunk("AAAAAXNSR0IArs4c6Q==")), adam.Size, "sRGB 청크는 픽셀 비교 허용");
        Eq(PngImage.ComparableSize(WithChunk("AAAACGFjVEwAAAACAAAAAPONk3A=")), null, "APNG는 첫 프레임만 비교하지 않음");
        Eq(PngImage.ComparableSize(WithChunk("AAAABGdBTUEAAYagMeiWXw==")), null, "감마가 다른 PNG 구분");

        byte[] Svg(int width, int height) => StaticSvg.Sanitize(System.Text.Encoding.UTF8.GetBytes(
            $"<svg width='{width}' height='{height}'><rect width='1' height='1'/></svg>"));
        Reject(() => StaticSvg.Render(Svg(4097, 1)), "SVG 한 변의 길이 제한");
        Reject(() => StaticSvg.Render(Svg(2001, 2000)), "SVG 전체 픽셀 제한");
        using var wide = StaticSvg.Resize(Svg(100, 1), 10000);
        Eq(wide.Width, 4096, "SVG 확대 너비 제한");
    }
}