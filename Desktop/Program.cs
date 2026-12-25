using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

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
            window.Closing += workspace.Closing;
            window.Closed += (_, _) => workspace.ReleaseResources();
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
