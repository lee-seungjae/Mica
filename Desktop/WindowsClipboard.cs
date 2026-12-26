using System.Runtime.InteropServices;

namespace Oonmo;

// AwAUI 0.3.23의 Windows SetImageAsync는 클립보드를 비운 뒤 그림만 쓴다.
// 평문과 내부 식별자를 유지하며 CF_DIB를 추가한다. 다른 앱이 그 사이 복사한 내용은 건드리지 않는다.
internal static class WindowsClipboard
{
    private const uint Dib = 8;
    private const uint Movable = 2;

    internal static void AppendImage(nint owner, string format, byte[] token, Bitmap bitmap)
    {
        var bytes = EncodeDib(bitmap);
        if (!OpenClipboard(owner)) return;
        try
        {
            if (!Matches(RegisterClipboardFormatW(format), token)) return;
            var memory = GlobalAlloc(Movable, (nuint)bytes.Length);
            if (memory == 0) return;
            try
            {
                var data = GlobalLock(memory);
                if (data == 0) return;
                try { Marshal.Copy(bytes, 0, data, bytes.Length); }
                finally { GlobalUnlock(memory); }
                if (SetClipboardData(Dib, memory) != 0) memory = 0;
            }
            finally { if (memory != 0) GlobalFree(memory); }
        }
        finally { CloseClipboard(); }
    }

    private static bool Matches(uint format, byte[] token)
    {
        // Win32Clipboard는 사용자 지정 데이터 앞에 4바이트 길이를 둔다.
        var handle = GetClipboardData(format);
        if (handle == 0 || GlobalSize(handle) < (nuint)token.Length + 4) return false;
        var data = GlobalLock(handle);
        if (data == 0) return false;
        try
        {
            if (Marshal.ReadInt32(data) != token.Length) return false;
            for (int i = 0; i < token.Length; i++)
                if (Marshal.ReadByte(data, 4 + i) != token[i]) return false;
            return true;
        }
        finally { GlobalUnlock(handle); }
    }

    internal static byte[] EncodeDib(Bitmap image)
    {
        int stride = checked(image.Width * 4);
        var bytes = new byte[checked(40 + stride * image.Height)];
        BitConverter.TryWriteBytes(bytes, 40);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), image.Width);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), image.Height);
        bytes[12] = 1;
        bytes[14] = 32;
        BitConverter.TryWriteBytes(bytes.AsSpan(20), bytes.Length - 40);
        // BITMAPINFOHEADER 다음에 맨 아래 행부터 BGRA 순서로 저장한다.
        var rgba = image.ToRgbaUnpremultiplied();
        for (int y = 0; y < image.Height; y++)
        {
            int row = 40 + (image.Height - 1 - y) * stride;
            for (int x = 0; x < stride; x += 4)
            {
                int i = y * stride + x;
                bytes[row + x] = rgba[i + 2];
                bytes[row + x + 1] = rgba[i + 1];
                bytes[row + x + 2] = rgba[i];
                bytes[row + x + 3] = rgba[i + 3];
            }
        }
        return bytes;
    }

    [DllImport("user32")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32")] private static extern bool CloseClipboard();
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32")] private static extern nint SetClipboardData(uint format, nint handle);
    [DllImport("kernel32")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32")] private static extern bool GlobalUnlock(nint memory);
}
