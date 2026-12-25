using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Mica;

public sealed partial class MainWindow : Window
{
    internal MainWindowViewModel Model { get; }
    private IPointer? toolPointer;
    private bool discard;

    public MainWindow()
    {
        Model = new MainWindowViewModel(new DocumentDialogs(this));
        DataContext = Model;
        InitializeComponent();
        Model.BeforeCommand += CancelToolPress;
        Model.BeforeCommand += Surface.PrepareCommand;
        Model.EditorChanged += Surface.OnEditorChanged;

        Opened += (_, _) =>
        {
            Model.Clipboard = Clipboard;
            Surface.Focus();
            foreach (var button in this.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tool")))
            {
                button.PointerEntered += (_, _) => Model.ShowHint(ToolTip.GetTip(button) as string);
                button.PointerExited += (_, _) => Model.ShowHint(null);
            }
        };
        Deactivated += (_, _) =>
        {
            Surface.CancelPointer();
            CancelToolPress();
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            Model.EditorChanged -= Surface.OnEditorChanged;
            Surface.ReleaseResources();
            Model.Dispose();
        };

        // Esc and window deactivation also cancel a held native toolbar button.
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (ToolButton(e.Source) != null) toolPointer = e.Pointer;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => toolPointer = null, RoutingStrategies.Bubble, true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && toolPointer != null)
            {
                CancelToolPress();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    private void StyleMenuOpening(object? sender, EventArgs e)
    {
        if (sender is not MenuFlyout flyout) return;
        foreach (var item in flyout.Items.OfType<MenuItem>())
            item.Classes.Set("current", Equals(item.CommandParameter, Model.Editor.Current.Kind));
    }

    private static Button? ToolButton(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true);

    private void CancelToolPress()
    {
        if (toolPointer is { } pointer && ToolButton(pointer.Captured) != null) pointer.Capture(null);
        toolPointer = null;
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (discard || !Model.Dirty && !Model.Busy) return;
        e.Cancel = true;
        if (Model.Busy) return;
        Model.RequestClose(() =>
        {
            discard = true;
            Dispatcher.UIThread.Post(Close);
        });
    }
}
