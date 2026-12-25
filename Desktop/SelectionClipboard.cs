using AwAUI.Imaging;

namespace Mica;

// 클립보드에는 서식 있는 문서나 로컬 경로를 쓰지 않는다. 마지막 복사본과 식별자가 일치할 때만 서식을 복원한다.
internal sealed class SelectionClipboard
{
    private const string Format = "application/x-mica-selection";
    private string format = Format;
    private byte[]? token;
    private Document? fragment;

    internal async Task Write(Clipboard clipboard, nint owner, Document selection, Bitmap? bitmap)
    {
        var text = selection.PlainText;
        var id = Guid.NewGuid().ToByteArray();
        string type = Format;
        if (owner != 0 && bitmap != null && !OperatingSystem.IsWindows())
        {
            // macOS와 Linux의 사용자 지정 형식은 운영체제의 이미지 형식으로도 직접 읽힌다.
            type = OperatingSystem.IsMacOS() ? "public.png" : "image/png";
            id = PngCodec.Encode(bitmap);
        }
        bool custom = clipboard.SupportedFormats.HasFlag(ClipboardFormats.Custom) &&
            await clipboard.SetDataAsync(type, id, text);
        if (!custom && !await clipboard.SetTextAsync(text))
            throw new IOException("클립보드에 쓸 수 없습니다.");
        format = type;
        token = custom ? id : null;
        fragment = custom ? selection : null;
        if (bitmap == null) return;
        if (owner == 0) await clipboard.SetImageAsync(bitmap);
        else if (OperatingSystem.IsWindows() && custom)
            WindowsClipboard.AppendImage(owner, Format, id, bitmap);
    }

    internal async Task<Document?> Read(Clipboard clipboard)
    {
        if (token == null || fragment == null) return null;
        var id = await clipboard.GetDataAsync(format);
        if (id != null && id.AsSpan().SequenceEqual(token) &&
            (await clipboard.GetTextAsync() ?? "").ReplaceLineEndings("\n") == fragment.PlainText.ReplaceLineEndings("\n"))
            return fragment;
        token = null;
        fragment = null;
        return null;
    }
}
