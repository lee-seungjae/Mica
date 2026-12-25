using Avalonia;

namespace Mica;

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

        var builder = AppBuilder.Configure(() => new App { RecoveryFolder = RecoveryStore.UserFolder }).UsePlatformDetect();
        if (args.Contains("--software"))
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
                .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
                .With(new AvaloniaNativePlatformOptions { RenderingMode = [AvaloniaNativeRenderingMode.Software] });
        builder.StartWithClassicDesktopLifetime(args);
    }
}
