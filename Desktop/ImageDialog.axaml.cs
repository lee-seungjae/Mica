using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Mica;

public sealed partial class ImageDialog : Window
{
    private readonly IDocumentDialogs dialogs;
    private readonly string? directory;
    private readonly RemoteImageSource? remote;
    private DocumentImage draft;
    private Bitmap? preview;
    private readonly CancellationTokenSource lifetime = new();

    public ImageDialog() : this(new("", ""), null, null) { }

    internal ImageDialog(DocumentImage image, string? directory, IDocumentDialogs? dialogs, RemoteImageSource? remote = null)
    {
        this.remote = remote;
        this.dialogs = dialogs ?? new DocumentDialogs(this);
        this.directory = directory;
        draft = image;
        InitializeComponent();
        Alt.Text = image.Alt;
        ImageWidth.Text = image.Width?.ToString();
        ImageWidth.TextChanged += (_, _) => WidthError.IsVisible = false;
        Opened += async (_, _) =>
        {
            Alt.Focus();
            Alt.SelectAll();
            await ShowPreview();
        };
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            preview?.Dispose();
            lifetime.Dispose();
        };
    }

    private async Task ShowPreview()
    {
        var image = draft;
        FileName.Text = Uri.UnescapeDataString(image.Target);
        Placeholder.Text = "이미지를 불러오는 중…";
        try
        {
            var bitmap = await ImageStore.Load(image, directory, lifetime.Token, remote);
            if (image != draft || lifetime.IsCancellationRequested) { bitmap.Dispose(); return; }
            preview?.Dispose();
            Placeholder.Text = "";
            Preview.Source = preview = bitmap;
            ImageWidth.PlaceholderText = $"원본 ({bitmap.PixelSize.Width})";
        }
        catch (Exception)
        {
            if (!lifetime.IsCancellationRequested && image == draft)
                Placeholder.Text = ImageStore.FailureMessage(image, remote);
        }
    }

    private async void ReplaceClick(object? sender, RoutedEventArgs e)
    {
        ReplaceImage.IsEnabled = ApplyButton.IsEnabled = false;
        try
        {
            if (await dialogs.PickImages(false) is not [var file]) return;
            draft = await ImageStore.Import(file);
            if (!lifetime.IsCancellationRequested) await ShowPreview();
        }
        catch (Exception ex) { FileName.Text = ex.Message; }
        finally { ReplaceImage.IsEnabled = ApplyButton.IsEnabled = true; }
    }

    private void Shortcut(object? sender, KeyEventArgs e)
    {
        if (this.GetVisualDescendants().OfType<TextPresenter>().Any(p => !string.IsNullOrEmpty(p.PreeditText))) return;
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && (Alt.IsFocused || ImageWidth.IsFocused) && ApplyButton.IsEnabled) Apply();
        else return;
        e.Handled = true;
    }

    private void ResetClick(object? sender, RoutedEventArgs e)
    {
        ImageWidth.Text = "";
        ImageWidth.Focus();
    }

    private void Apply()
    {
        int? width = null;
        if (!string.IsNullOrWhiteSpace(ImageWidth.Text))
        {
            // 외부 문서에 이미 있는 작은 아이콘은 설명만 바꿀 때도 크기를 유지한다.
            if (!int.TryParse(ImageWidth.Text, out int value) ||
                value < DocumentImage.MinimumWidth && value != draft.Width)
            {
                WidthError.Text = $"너비는 {DocumentImage.MinimumWidth}px 이상의 정수로 입력해 주세요.";
                WidthError.IsVisible = true;
                ImageWidth.Focus();
                ImageWidth.SelectAll();
                return;
            }
            width = value;
        }
        Close(draft with { Alt = Alt.Text ?? "", Width = width });
    }
    private void ApplyClick(object? sender, RoutedEventArgs e) => Apply();
    private void CancelClick(object? sender, RoutedEventArgs e) => Close();
}
