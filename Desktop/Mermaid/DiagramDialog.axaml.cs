using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Mica;

public sealed partial class DiagramDialog : Window
{
    private readonly IDiagramRenderer renderer;
    private readonly string initial;
    private CancellationTokenSource? pending;
    private Bitmap? bitmap;
    private bool allowClose, opened;
    private TextPresenter? presenter;
    private double zoom;
    private (Point Origin, Vector Offset)? drag;
    private bool Composing => !string.IsNullOrEmpty(presenter?.PreeditText);
    private string SourceText => (SourceBox.Text ?? "").ReplaceLineEndings("\n");
    internal bool IsDark => Dark.IsChecked == true;

    public DiagramDialog() : this(new DiagramRenderer(), "", false)
    {
        Closed += (_, _) => renderer.Dispose();
    }

    internal DiagramDialog(IDiagramRenderer renderer, string source, bool dark)
    {
        this.renderer = renderer;
        initial = source;
        InitializeComponent();
        Dark.IsChecked = dark;
        SourceBox.FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, " + EditorSurface.Fonts.Name);
        SourceBox.Text = source;
        SourceBox.PastingFromClipboard += Paste;
        SourceBox.TextChanging += (_, _) => UpdatePreview(true);
        Dark.IsCheckedChanged += (_, _) => UpdatePreview(false);
        ApplyButton.Content = OperatingSystem.IsMacOS() ? "적용   ⌘↵" : "적용   Ctrl+↵";
        AddHandler(KeyDownEvent, Shortcut, RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            opened = true;
            SourceBox.Focus();
            presenter = SourceBox.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault();
            if (presenter != null) presenter.PropertyChanged += OnPreedit;
            UpdatePreview(false);
        };
        Closing += (_, e) =>
        {
            if (!allowClose && initial != SourceText)
            {
                e.Cancel = true;
                ConfirmDiscard(true);
            }
        };
        Closed += (_, _) =>
        {
            opened = false;
            pending?.Cancel();
            if (presenter != null) presenter.PropertyChanged -= OnPreedit;
            Preview.Source = null;
            bitmap?.Dispose();
        };
        Stage.SizeChanged += (_, _) => ResizePreview();
        Preview.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Viewer).Properties.IsLeftButtonPressed) return;
            drag = (e.GetPosition(Viewer), Viewer.Offset);
            e.Pointer.Capture(Preview);
            e.Handled = true;
        };
        Preview.PointerMoved += (_, e) =>
        {
            if (drag is { } d) Viewer.Offset = d.Offset + (d.Origin - e.GetPosition(Viewer));
        };
        Preview.PointerReleased += (_, e) => { drag = null; e.Pointer.Capture(null); };
        Preview.PointerCaptureLost += (_, _) => drag = null;
    }

    private void OnPreedit(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TextPresenter.PreeditTextProperty) UpdatePreview(true);
    }

    private async void Paste(object? sender, RoutedEventArgs e)
    {
        if (e is not PastingFromClipboardEventArgs { Clipboard: { } clipboard } || SourceBox.SelectedText.Length != (SourceBox.Text?.Length ?? 0)) return;
        e.Handled = true;
        var before = SourceBox.Text;
        try
        {
            var text = await clipboard.TryGetTextAsync();
            if (opened && text != null && SourceBox.Text == before && SourceBox.SelectedText.Length == (before?.Length ?? 0))
                SourceBox.SelectedText = Markdown.DiagramSource(text);
        }
        catch (Exception) { SetStatus("클립보드에서 원문을 읽지 못했습니다.", true); }
    }

    private async void UpdatePreview(bool debounce)
    {
        if (!opened) return;
        pending?.Cancel();
        pending = null;
        Stage.Background = IsDark ? Brush.Parse("#0D1117") : Brushes.White;
        OldPreview.IsVisible = bitmap != null;
        Retry.IsVisible = false;
        if (Composing)
        {
            SetStatus("한글 입력 중…");
            return;
        }
        var request = new DiagramRequest(SourceText, IsDark);
        bool empty = string.IsNullOrWhiteSpace(request.Source);
        Placeholder.Text = empty ? "원문을 입력하면 그림이 표시됩니다." : "미리보기를 그리는 중…";
        if (empty)
        {
            Preview.Source = null;
            bitmap?.Dispose();
            bitmap = null;
            OldPreview.IsVisible = false;
            Placeholder.IsVisible = true;
            SetStatus("빈 Mermaid 블록");
            return;
        }
        SetStatus("미리보기 갱신 중…");
        using var work = new CancellationTokenSource();
        pending = work;
        try
        {
            if (debounce) await Task.Delay(500, work.Token);
            var result = await renderer.GetAsync(request, true, work.Token);
            if (work.IsCancellationRequested || request.Source != SourceText || request.Dark != IsDark) return;
            if (result.Png is not { } png)
            {
                SetStatus(result.Error ?? "도표를 확인해 주세요.", true);
                return;
            }
            var prior = bitmap;
            using var stream = new MemoryStream(png, false);
            bitmap = new Bitmap(stream);
            Preview.Source = bitmap;
            prior?.Dispose();
            Placeholder.IsVisible = OldPreview.IsVisible = false;
            ResizePreview();
            SetStatus("미리보기 갱신 완료");
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!work.IsCancellationRequested) SetStatus("미리보기를 만들 수 없습니다.", true); }
        finally { if (pending == work) pending = null; }
    }

    private void SetStatus(string text, bool error = false)
    {
        Status.Text = text;
        Status.Foreground = Brush.Parse(error ? "#9B381C" : "#127669");
        ToolTip.SetTip(Status, error ? text : null);
        Retry.IsVisible = error;
        if (error) Placeholder.Text = "원문을 확인하거나 다시 시도하세요.";
    }

    private double FitScale => bitmap == null ? 1 : Math.Max(0.01, Math.Min(
        (Stage.Bounds.Width - 22) / bitmap.PixelSize.Width, (Stage.Bounds.Height - 22) / bitmap.PixelSize.Height));
    private void ResizePreview()
    {
        if (bitmap == null) return;
        double scale = zoom == 0 ? FitScale : zoom;
        Preview.Width = bitmap.PixelSize.Width * scale;
        Preview.Height = bitmap.PixelSize.Height * scale;
        FitButton.Content = zoom == 0 ? "화면 맞춤" : $"{scale / FitScale:P0}";
    }
    private void Scale(double factor)
    {
        zoom = Math.Clamp((zoom == 0 ? FitScale : zoom) * factor, FitScale * .25, FitScale * 12);
        ResizePreview();
    }

    private void ZoomIn(object? sender, RoutedEventArgs e) => Scale(1.25);
    private void ZoomOut(object? sender, RoutedEventArgs e) => Scale(0.8);
    private void Fit(object? sender, RoutedEventArgs e) { zoom = 0; ResizePreview(); }
    private void RetryClick(object? sender, RoutedEventArgs e) => UpdatePreview(false);
    private void Shortcut(object? sender, KeyEventArgs e)
    {
        if (Composing) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (DiscardPrompt.IsVisible) ConfirmDiscard(false);
            else Close();
        }
        if (e.Key == Key.Enter && !DiscardPrompt.IsVisible &&
            e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
        {
            e.Handled = true;
            Apply(sender, e);
        }
    }

    private void ConfirmDiscard(bool show)
    {
        Panes.IsEnabled = !show;
        Actions.IsVisible = !show;
        DiscardPrompt.IsVisible = show;
        if (show) ContinueButton.Focus();
        else SourceBox.Focus();
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close();
    private void ContinueEditing(object? sender, RoutedEventArgs e) => ConfirmDiscard(false);
    private void Discard(object? sender, RoutedEventArgs e) { allowClose = true; Close(); }
    private void Apply(object? sender, RoutedEventArgs e)
    {
        if (Composing) return;
        allowClose = true;
        Close(SourceText);
    }
}
