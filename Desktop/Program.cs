using AwAUI.Desktop;
using AwAUI.Threading;

namespace Oonmo;

internal sealed class UiContext(IDispatcher dispatcher) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(() => d(state));
}

internal sealed record StartupOptions(bool Software, bool Trace, string[] Paths)
{
    internal static StartupOptions Parse(string[] args)
    {
        bool software = false, trace = false, options = true;
        var files = new List<string>();
        foreach (string arg in args)
        {
            if (options && arg == "--") { options = false; continue; }
            if (options && arg == "--software") { software = true; continue; }
            if (options && arg == "--trace-pointer") { trace = true; continue; }
            files.Add(Path.GetFullPath(arg));
        }
        return new(software, trace, [.. files]);
    }
}

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is [DiagramWorker.Argument])
        {
            DiagramWorker.Run();
            return;
        }

        using var instance = new SingleInstance(SingleInstance.PipeName);
        StartupOptions options;
        try
        {
            options = StartupOptions.Parse(args);
            if (!instance.TryAcquire())
            {
                try
                {
                    instance.Send(options.Paths).GetAwaiter().GetResult();
                    return;
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException)
                {
                    // 기존 앱이 종료되는 순간 실행했다면 이번 프로세스가 창을 맡는다.
                    if (!instance.TryAcquire()) throw;
                }
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException or OperationCanceledException
            or TimeoutException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            Console.Error.WriteLine($"oonmo를 시작할 수 없습니다. {e.Message}");
            Environment.ExitCode = 1;
            return;
        }

        var app = AwAppBuilder.Create();
        if (options.Software) app.UseSoftwareRenderer();
        Environment.ExitCode = app.RunApplication(new OonmoApplication(instance, options));
    }

    private sealed class OonmoApplication(SingleInstance instance, StartupOptions options) : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = (DesktopApplicationLifetime)Lifetime!;
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
            var windows = new DocumentWindows(RemoteImageSource.ForUser, RecoveryStore.UserFolder, options.Trace,
                WindowSettings.ForUser(desktop.PlatformBackend!.Screens));
            var first = windows.First(options.Paths);
            desktop.MainWindow = first.Window;
            desktop.WindowClosed += closed =>
            {
                // 닫은 첫 창의 문서와 편집 기록을 앱 종료까지 붙잡아 두지 않는다.
                if (desktop.MainWindow == closed &&
                    desktop.Windows.FirstOrDefault(w => w != closed && w.Content is MainWindow) is { } next)
                    desktop.MainWindow = next;
            };
            var dispatcher = desktop.PlatformBackend!.Dispatcher;
            try { instance.Listen(paths => dispatcher.Post(() => windows.Request(paths))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
            {
                first.Model.StartupWarning = "다른 실행에서 파일을 받을 수 없습니다. 이 창에서 열어 주세요.";
                Console.Error.WriteLine(e.Message);
            }
        }
    }
}
