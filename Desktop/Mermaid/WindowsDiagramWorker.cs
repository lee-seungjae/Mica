#if WEBVIEW2
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Mica;

internal sealed class WindowsDiagramWorker : DiagramWorker
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(int extendedStyle, string klass, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after,
        int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint hwnd, uint from, uint to, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref Message message);
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X, Y;
        public uint Private;
    }

    private readonly nint window;
    private readonly CoreWebView2Controller controller;
    private readonly CoreWebView2 web;

    // WebView2의 STA 메시지 처리는 이 프로세스의 주 스레드에서만 한다.
    protected override void Pump()
    {
        while (PeekMessageW(out var msg, 0, 0, 0, 1))
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    private T Complete<T>(Task<T> operation)
    {
        Wait(() => operation.IsCompleted);
        return operation.GetAwaiter().GetResult();
    }

    public WindowsDiagramWorker()
    {
        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(AppContext.BaseDirectory, "runtimes", "win-" + arch, "native"));
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mica", "WebView2");
        var env = Complete(CoreWebView2Environment.CreateAsync(null, profile));
        // 작업 표시줄이나 포커스를 차지하지 않는 화면 밖의 창에 연결한다.
        window = CreateWindowExW(0x08000080, "STATIC", "", 0x90000000, -32000, -32000, Width, 1, 0, 0, 0, 0);
        if (window == 0) throw new InvalidOperationException();
        var options = env.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        controller = Complete(env.CreateCoreWebView2ControllerAsync(window, options));
        controller.ShouldDetectMonitorScaleChanges = false;
        controller.RasterizationScale = 1;
        controller.Bounds = new Rectangle(0, 0, Width, 1);
        controller.IsVisible = true;
        web = controller.CoreWebView2;
        web.Settings.AreDefaultScriptDialogsEnabled = false;
        web.Settings.IsWebMessageEnabled = false;
        web.Settings.AreHostObjectsAllowed = false;
        web.Settings.AreDevToolsEnabled = false;
        var uri = new Uri(Page).AbsoluteUri;
        web.NavigationStarting += (_, e) => e.Cancel = !string.Equals(e.Uri, uri, StringComparison.OrdinalIgnoreCase);
        web.NewWindowRequested += (_, e) => e.Handled = true;
        bool? loaded = null;
        web.NavigationCompleted += (_, e) => loaded = e.IsSuccess;
        web.Navigate(uri);
        Wait(() => loaded != null);
        if (loaded != true) throw new InvalidOperationException();
    }

    protected override string Evaluate(string script) =>
        JsonSerializer.Deserialize<string>(Complete(web.ExecuteScriptAsync(script))) ?? throw new InvalidDataException();

    protected override byte[] Capture(int height)
    {
        SetWindowPos(window, 0, 0, 0, Width, height, 0x16);
        controller.Bounds = new Rectangle(0, 0, Width, height);
        using var stream = new MemoryStream();
        var task = web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        Wait(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
        return stream.ToArray();
    }

    public override void Dispose()
    {
        controller.Close();
        DestroyWindow(window);
    }
}
#endif
