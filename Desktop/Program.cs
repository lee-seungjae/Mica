using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace Mica;

public sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args)
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        if (args.Contains("--software"))
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
                .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
                .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
        builder.StartWithClassicDesktopLifetime(args);
    }

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var workspace = new Workspace();
            var window = new Window
            {
                Title = "Mica", Width = 1040, Height = 820, MinWidth = 560, MinHeight = 380,
                Content = workspace
            };
            window.Opened += (_, _) => workspace.Focus();
            if (desktop.Args?.Contains("--trace-pointer") == true)
                TracePointer(window, workspace);
            window.Deactivated += (_, _) => workspace.CancelPointer();
            window.Closing += workspace.Closing;
            window.Closed += (_, _) => workspace.ReleaseResources();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    // Opt-in counters only. Never retain input data or consume native messages.
    private static void TracePointer(Window window, Workspace workspace)
    {
        int ticks = 0, hit = 0, frame = 0, client = 0, routed = 0, editor = 0;
        nint Inspect(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x84: hit++; break; // WM_NCHITTEST
                case 0xA0 or 0xA1 or 0x241 or 0x242: frame++; break; // non-client move/down
                case 0x200 or 0x201 or 0x245 or 0x246: client++; break; // client move/down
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
