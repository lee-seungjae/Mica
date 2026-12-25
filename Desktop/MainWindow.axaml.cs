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

    public MainWindow() : this(RemoteImageSource.ForUser()) { }

    internal MainWindow(RemoteImageSource remote, string? recoveryFolder = null)
    {
        Model = new MainWindowViewModel(new DocumentDialogs(this), uri => Launcher.LaunchUriAsync(uri), remote, recoveryFolder);
        DataContext = Model;
        InitializeComponent();
        RemoteButton.Flyout!.Closed += (_, _) => Surface.Focus();
        TablePanel.Dismiss += () => TablePopup.IsOpen = false;
        Model.BeforeCommand += CancelToolPress;
        Model.BeforeCommand += Surface.PrepareCommand;
        Model.EditorChanged += Surface.OnEditorChanged;
        Model.RemoteImagesChanged += Surface.ResetRemoteImages;
        Model.LinkRequested += ShowLinkEditor;
        Model.EditorChanged += CloseLinkEditor;
        Surface.DiagramRequested += ShowDiagram;
        Model.ImageRequested += () => Model.EditImage(async image =>
        {
            var dialog = new ImageDialog(image, Model.ImageDirectory, Model.Dialogs, Model.RemoteImages);
            var result = await dialog.ShowDialog<DocumentImage?>(this);
            Surface.Focus();
            return result;
        });
        Model.Search.FocusEditor += () => Surface.Focus();
        Model.Search.ResultsChanged += UpdateSearch;
        FindBar.SizeChanged += (_, _) => UpdateSearch();
        AddHandler(KeyDownEvent, SearchKeyDown, RoutingStrategies.Tunnel);

        Opened += (_, _) =>
        {
            Model.Clipboard = Clipboard;
            Surface.Focus();
            Model.OfferRecovery(items => new RecoveryDialog(items).ShowDialog<RecoveryItem?>(this));
            foreach (var button in this.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tool")))
            {
                button.PointerEntered += (_, _) => Model.ShowHint(ToolTip.GetTip(button) as string);
                button.PointerExited += (_, _) => Model.ShowHint(null);
            }
        };
        Activated += (_, _) => Model.CheckDisk();
        Deactivated += (_, _) =>
        {
            CloseLinkEditor();
            Surface.CancelPointer();
            CancelToolPress();
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            Model.EditorChanged -= Surface.OnEditorChanged;
            Model.RemoteImagesChanged -= Surface.ResetRemoteImages;
            Surface.ReleaseResources();
            Model.Dispose();
        };

        // Esc를 누르거나 창이 비활성화되면 누르고 있던 도구 모음 버튼도 취소한다.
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

    private void UpdateSearch() =>
        Surface.UpdateSearch(Model.Search.IsOpen ? FindBar.Bounds.Height + FindBar.Margin.Top : 0);

    private void FindClick(object? sender, RoutedEventArgs e) => ShowSearch(false);

    private void ShowSearch(bool replace)
    {
        Model.Edit(() =>
        {
            Model.Search.Open(replace, !FindBar.IsKeyboardFocusWithin);
            FindBar.FocusQuery();
        });
    }

    private void SearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model.Busy || LinkPopup.IsOpen || !Surface.IsFocused && !FindBar.IsKeyboardFocusWithin) return;
        if (e.Key is not (Key.F or Key.H or Key.Escape or Key.Enter)) return;
        if (Model.Editor.Composition != null || FindBar.IsKeyboardFocusWithin && FindBar.Composing) return;
        var ctrl = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.KeyModifiers == ctrl && e.Key is Key.F or Key.H)
            ShowSearch(e.Key == Key.H);
        else if (e.Key == Key.Escape && Model.Search.IsOpen)
            Model.Search.Close();
        else if (e.Key == Key.Enter && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift &&
                 (FindBar.QueryBox.IsFocused || FindBar.ReplacementBox.IsFocused))
        {
            if (e.KeyModifiers == KeyModifiers.Shift) Model.Search.Previous();
            else if (FindBar.ReplacementBox.IsFocused) Model.Search.ReplaceOne();
            else Model.Search.Next();
        }
        else return;
        e.Handled = true;
    }

    private void ShowTableTools(object? sender, RoutedEventArgs e)
    {
        Model.Edit(() =>
        {
            TablePanel.Prepare(Model);
            TablePopup.IsOpen = true;
            TablePanel.FocusFirst();
        });
    }

    private void TableToolsClosed(object? sender, EventArgs e) => Surface.Focus();

    private void ShowLinkEditor()
    {
        var url = Model.Editor.CurrentLink;
        bool insert = url == null && !Model.Editor.HasSelection;
        LinkTitle.Text = url != null ? "링크 편집" : "링크 삽입";
        LinkLabelField.IsVisible = insert;
        LinkLabel.Text = "";
        LinkAddress.Text = url ?? "";
        LinkError.IsVisible = false;
        RemoveLinkButton.IsVisible = url != null;
        ApplyLinkButton.Content = url != null ? "적용" : "삽입";
        LinkPopup.PlacementRect = Surface.GetCaretRect();
        LinkPopup.IsOpen = true;
        var field = insert ? LinkLabel : LinkAddress;
        field.Focus();
        field.SelectAll();
    }

    private void CloseLinkEditor() => LinkPopup.IsOpen = false;

    private void LinkClosed(object? sender, EventArgs e) => Surface.Focus();

    private void LinkKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseLinkEditor();
        else if (e.Key == Key.Enter && LinkLabel.IsFocused) LinkAddress.Focus();
        else if (e.Key == Key.Enter && LinkAddress.IsFocused) ApplyLink();
        else return;
        e.Handled = true;
    }

    private void ApplyLink()
    {
        string url = LinkAddress.Text?.Trim() ?? "";
        if (MainWindowViewModel.WebAddress(url) == null)
        {
            LinkError.Text = "http:// 또는 https://로 시작하는 웹 주소를 입력하세요.";
            LinkError.IsVisible = true;
            LinkAddress.Focus();
            return;
        }
        // 표시할 글자를 비워 두면 입력한 주소를 그대로 쓴다.
        string label = string.IsNullOrWhiteSpace(LinkLabel.Text) ? url : LinkLabel.Text;
        Model.SetLink(url, label);
        CloseLinkEditor();
    }

    private void ApplyLinkClick(object? sender, RoutedEventArgs e) => ApplyLink();
    private void RemoveLinkClick(object? sender, RoutedEventArgs e) => Model.SetLink(null);
    private void CancelLinkClick(object? sender, RoutedEventArgs e) => CloseLinkEditor();

    private void OpenDiagram(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(ShowDiagram);

    private void ShowDiagram()
    {
        Model.EditDiagram(async source =>
        {
            var dialog = new DiagramDialog(Surface.DiagramRenderer, source, Surface.DarkDiagrams);
            var edited = await dialog.ShowDialog<string?>(this);
            if (edited != null) Surface.SetDiagramTheme(dialog.IsDark);
            Surface.Focus();
            return edited;
        });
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
