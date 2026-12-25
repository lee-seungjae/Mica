using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;

public sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window
            {
                Title = "Avalonia 12.2.2 TextBox - Korean IME",
                Width = 520,
                Height = 120,
                Content = new TextBox
                {
                    Margin = new Thickness(16),
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 24
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
