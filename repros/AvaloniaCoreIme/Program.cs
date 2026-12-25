using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace Mica.ImeProbe;

public sealed class App : Application
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new ProbeWindow();
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed class ProbeWindow : Window
{
    public EditorSurface Surface { get; } = new();

    public ProbeWindow()
    {
        Title = "Mica · Avalonia 12.2.2";
        Width = 720;
        Height = 440;
        MinWidth = 560;
        MinHeight = 360;
        Background = new SolidColorBrush(Color.Parse("#F6F7F9"));
        var status = Label("", 14);
        void Refresh()
        {
            var model = Surface.Model;
            string mode = model.Composition != null ? "조합 중" :
                model.HasSelection ? "선택 중" : "입력 대기";
            status.Text = $"{mode}    ·    문단 {model.Doc.Blocks.Count}    ·    " +
                $"선택 {model.Anchor} → {model.Caret}    ·    굵게 {(model.Style.Has(Mark.Bold) ? "켜짐" : "꺼짐")}";
        }
        Surface.Changed += Refresh;
        Refresh();

        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(28, 22) };
        panel.Children.Add(Label("Mica   /   한글 입력 테스트", 20, FontWeight.SemiBold));
        var hint = Label("F5  예문 복원 및 전체 선택       Ctrl+B  굵게       Ctrl+Z  실행 취소       Ctrl+Y  다시 실행", 14);
        hint.Margin = new Thickness(0, 10, 0, 18);
        Grid.SetRow(hint, 1);
        panel.Children.Add(hint);
        Grid.SetRow(Surface, 2);
        panel.Children.Add(Surface);
        status.Margin = new Thickness(0, 14, 0, 0);
        Grid.SetRow(status, 3);
        panel.Children.Add(status);
        Content = panel;
        Opened += (_, _) => Surface.Focus();
    }

    private static TextBlock Label(string text, double size, FontWeight weight = FontWeight.Normal) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = weight, FontFamily = EditorSurface.Fonts,
            Foreground = new SolidColorBrush(Color.Parse("#284555")), VerticalAlignment = VerticalAlignment.Center };
}
