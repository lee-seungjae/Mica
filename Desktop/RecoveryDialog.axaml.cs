using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Mica;

public sealed partial class RecoveryDialog : Window
{
    private RecoveryItem? deleting;

    public RecoveryDialog() : this([]) { }

    internal RecoveryDialog(IReadOnlyList<RecoveryItem> items)
    {
        InitializeComponent();
        foreach (var item in items) Drafts.Items.Add(item);
        Drafts.SelectedIndex = 0;
        Opened += (_, _) => OpenButton.Focus();
    }

    private void SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        deleting = null;
        Notice.IsVisible = false;
        RemoveButton.Content = "복구본 삭제";
    }

    private void Remove(object? sender, RoutedEventArgs e)
    {
        if (Drafts.SelectedItem is not RecoveryItem item) return;
        Notice.IsVisible = true;
        if (deleting != item)
        {
            deleting = item;
            Notice.Text = "선택한 복구본을 삭제하면 되돌릴 수 없습니다.";
            RemoveButton.Content = "삭제 확인";
            LaterButton.Focus();
            return;
        }
        try
        {
            using var file = new RecoveryFile(item.Path);
            file.Discard();
            Drafts.Items.Remove(item);
            if (Drafts.Items.Count == 0) Close();
            else Drafts.SelectedIndex = 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice.Text = "복구본을 삭제할 수 없습니다. 다른 창에서 사용 중인지 확인해 주세요.";
        }
    }

    private void Open(object? sender, RoutedEventArgs e)
    {
        if (Drafts.SelectedItem is RecoveryItem item) Close(item);
    }

    private void Later(object? sender, RoutedEventArgs e) => Close();
}
