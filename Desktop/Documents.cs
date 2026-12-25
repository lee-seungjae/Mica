using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Mica;

internal sealed record DocumentFile(string Name, Func<Task<Stream>> OpenReadAsync,
    Func<Task<Stream>> OpenWriteAsync, IDisposable? Handle = null, string? LocalPath = null,
    string? ImageDirectory = null) : IDisposable
{
    public static DocumentFile? From(IStorageFile? file) =>
        file == null ? null : new(file.Name, file.OpenReadAsync, file.OpenWriteAsync, file, file.TryGetLocalPath());
    public string? Directory => ImageDirectory ?? Path.GetDirectoryName(LocalPath);
    public void Dispose() => Handle?.Dispose();
}

internal interface IDocumentDialogs
{
    Task<DocumentFile?> Open();
    Task<DocumentFile?> SaveAs(string name);
    Task<IReadOnlyList<IStorageFile>> PickImages(bool multiple);
    Task<bool> ConfirmDiscard();
}

internal sealed class DocumentDialogs(Window owner) : IDocumentDialogs
{
    public Task<IReadOnlyList<IStorageFile>> PickImages(bool multiple) =>
        owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = multiple ? "이미지 삽입" : "이미지 교체", AllowMultiple = multiple,
            FileTypeFilter = [new FilePickerFileType("이미지") { Patterns = ImageStore.Patterns }]
        });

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
