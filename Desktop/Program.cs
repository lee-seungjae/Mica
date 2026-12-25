using AwAUI.Desktop;
using AwAUI.Threading;

namespace Mica;

internal sealed class UiContext(IDispatcher dispatcher) : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(() => d(state));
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

        var app = AwAppBuilder.Create();
        if (args.Contains("--software")) app.UseSoftwareRenderer();
        Environment.ExitCode = app.RunApplication(new MicaApplication(args.Contains("--trace-pointer")));
    }

    private sealed class MicaApplication(bool trace) : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            var window = new MainWindow(RemoteImageSource.ForUser(), RecoveryStore.UserFolder, trace);
            ((DesktopApplicationLifetime)Lifetime!).MainWindow = window.Window;
        }
    }
}
