using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Mica;

internal sealed record DocumentFile(string Name, Func<Task<Stream>> OpenReadAsync,
    Func<Task<Stream>> OpenWriteAsync, IDisposable? Handle = null) : IDisposable
{
    public static DocumentFile? From(IStorageFile? file) =>
        file == null ? null : new(file.Name, file.OpenReadAsync, file.OpenWriteAsync, file);
    public void Dispose() => Handle?.Dispose();
}

internal interface IDocumentDialogs
{
    Task<DocumentFile?> Open();
    Task<DocumentFile?> SaveAs(string name);
    Task<bool> ConfirmDiscard();
}

internal sealed class DocumentDialogs(Window owner) : IDocumentDialogs
{
    private static readonly FilePickerFileType MarkdownFile = new("Markdown") { Patterns = ["*.md", "*.markdown"] };

    public async Task<DocumentFile?> Open() =>
        DocumentFile.From((await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "열기", FileTypeFilter = [MarkdownFile], AllowMultiple = false
        })).FirstOrDefault());

    public async Task<DocumentFile?> SaveAs(string name) =>
        DocumentFile.From(await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "저장", DefaultExtension = "md", SuggestedFileName = name,
            FileTypeChoices = [MarkdownFile], ShowOverwritePrompt = true
        }));

    public Task<bool> ConfirmDiscard() => new DiscardDialog().ShowDialog<bool>(owner);
}
