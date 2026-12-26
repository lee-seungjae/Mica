using System.Runtime.InteropServices;

namespace Oonmo;

// 진단 옵션이 켜진 창에서만 메시지 개수를 센다. 포인터 좌표나 입력 내용은 기록하지 않는다.
internal sealed class PointerTrace
{
    private readonly Window window;
    private readonly SubclassProc observe;
    private int hit, frame, client, routed, editor;
    private bool native;

    internal PointerTrace(Window window)
    {
        this.window = window;
        observe = Observe;
    }

    internal void Count(bool inEditor)
    {
        routed++;
        if (inEditor) editor++;
    }

    internal async Task Run(CancellationToken token)
    {
        var handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        if (OperatingSystem.IsWindows() && handle != 0)
            native = SetWindowSubclass(handle, observe, 1, 0);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        int ticks = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                string counts = native ? $"위치 판정 {hit}   창 테두리 {frame}   창 내부 {client}   " : "";
                window.Title = $"oonmo   UI {++ticks}   {counts}AwAUI {routed}   편집기 {editor}";
            }
        }
        catch (OperationCanceledException) { }
        finally { if (native) RemoveWindowSubclass(handle, observe, 1); }
    }

    private nint Observe(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data)
    {
        switch (msg)
        {
            case 0x84: hit++; break;
            case 0xA0 or 0xA1 or 0x241 or 0x242: frame++; break;
            case 0x200 or 0x201 or 0x245 or 0x246: client++; break;
            case 0x82:
                RemoveWindowSubclass(hwnd, observe, id);
                native = false;
                break;
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    private delegate nint SubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc callback, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc callback, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wParam, nint lParam);
}
