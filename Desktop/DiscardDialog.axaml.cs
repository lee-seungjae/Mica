using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Mica;

public sealed partial class DiscardDialog : Window
{
    public DiscardDialog()
    {
        InitializeComponent();
        Opened += (_, _) => CancelButton.Focus();
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
    private void Discard(object? sender, RoutedEventArgs e) => Close(true);
}
