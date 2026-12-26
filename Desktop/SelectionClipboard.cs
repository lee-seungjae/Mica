using AwAUI.Imaging;

namespace Oonmo;

// 클립보드에는 서식 있는 문서나 로컬 경로를 쓰지 않는다. 마지막 복사본과 식별자가 일치할 때만 서식을 복원한다.
internal sealed class SelectionClipboard
{
    private const string Format = "application/x-oonmo-selection";
    private string format = Format;
    private byte[]? token;
    private Document? fragment;

    // 평문도 한 번에 클립보드를 교체해 이전 그림이나 서식이 같은 텍스트에 다시 붙지 않게 한다.
    internal Task WriteText(Clipboard clipboard, string text) => Write(clipboard, 0, text, null, null);

    internal Task Write(Clipboard clipboard, nint owner, Document selection, Bitmap? bitmap) =>
        Write(clipboard, owner, selection.PlainText, selection, bitmap);

    private async Task Write(Clipboard clipboard, nint owner, string text, Document? selection, Bitmap? bitmap)
    {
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
        token = custom && selection != null ? id : null;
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
