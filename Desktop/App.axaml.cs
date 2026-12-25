using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace Mica;

public sealed partial class App : Application
{
    internal string? RecoveryFolder { get; init; }
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(RemoteImageSource.ForUser(), RecoveryFolder);
            if (desktop.Args?.Contains("--trace-pointer") == true)
                TracePointer(window, window.Surface);
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    // 진단 옵션을 켰을 때만 횟수를 센다. 입력 데이터를 저장하거나 운영체제 메시지 전달을 막지 않는다.
    private static void TracePointer(Window window, EditorSurface workspace)
    {
        int ticks = 0, hit = 0, frame = 0, client = 0, routed = 0, editor = 0;
        nint Inspect(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x84: hit++; break; // 포인터가 창의 어느 영역에 있는지 판정하는 요청(WM_NCHITTEST)
                case 0xA0 or 0xA1 or 0x241 or 0x242: frame++; break; // 창 테두리와 제목 표시줄에서 포인터 이동 또는 누름
                case 0x200 or 0x201 or 0x245 or 0x246: client++; break; // 창 내부에서 포인터 이동 또는 누름
            }
            return 0;
        }
        void Observe(object? sender, PointerEventArgs e)
        {
            routed++;
            if (e.Source == workspace) editor++;
        }
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(window, Inspect);
        window.AddHandler(InputElement.PointerMovedEvent, Observe, RoutingStrategies.Tunnel, true);
        window.AddHandler(InputElement.PointerPressedEvent, Observe, RoutingStrategies.Tunnel, true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            string native = OperatingSystem.IsWindows() ? $"위치 판정 {hit}   창 테두리 {frame}   창 내부 {client}   " : "";
            window.Title = $"Mica   UI {++ticks}   {native}Avalonia {routed}   편집기 {editor}";
        };
        window.Opened += (_, _) => timer.Start();
        window.Closed += (_, _) => timer.Stop();
    }
}
