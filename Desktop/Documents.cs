namespace Oonmo;

internal sealed record DocumentFile(string Name, Func<Task<Stream>> OpenReadAsync,
    Func<Task<Stream>> OpenWriteAsync, IDisposable? Handle = null, string? LocalPath = null,
    string? ImageDirectory = null) : IDisposable
{
    internal static DocumentFile Local(string path) =>
        new(Path.GetFileName(path), () => Task.FromResult<Stream>(File.OpenRead(path)),
            () => Task.FromResult<Stream>(File.OpenWrite(path)), LocalPath: path);

    public static DocumentFile? From(StorageFile? file) =>
        file == null ? null : new(file.Name, file.OpenReadAsync, file.OpenWriteAsync, LocalPath: string.IsNullOrEmpty(file.Path) ? null : file.Path);
    public string? Directory => ImageDirectory ?? Path.GetDirectoryName(LocalPath);
    public void Dispose() => Handle?.Dispose();
}

internal interface IDocumentDialogs
{
    Task<DocumentFile?> Open();
    Task<DocumentFile?> SaveAs(string name);
    Task<IReadOnlyList<StorageFile>> PickImages(bool multiple);
    Task<bool> ConfirmDiscard();
}

internal sealed class DocumentDialogs(MainWindow owner) : IDocumentDialogs
{
    public Task<IReadOnlyList<StorageFile>> PickImages(bool multiple) =>
        owner.Host.Platform.Files!.OpenFilesAsync(new FilePickerOptions
        {
            Title = multiple ? "이미지 삽입" : "이미지 교체", AllowMultiple = multiple,
            Owner = owner.Host.Window, FileTypes = { ImageTypes() }
        });

    private static FilePickerFileType ImageTypes()
    {
        var type = new FilePickerFileType("이미지");
        foreach (var pattern in ImageStore.Patterns) type.Patterns.Add(pattern);
        return type;
    }

    private static readonly FilePickerFileType MarkdownFile = new("Markdown") { Patterns = { "*.md", "*.markdown" } };

    public async Task<DocumentFile?> Open() =>
        DocumentFile.From((await owner.Host.Platform.Files!.OpenFilesAsync(new FilePickerOptions
        {
            Title = "열기", Owner = owner.Host.Window, FileTypes = { MarkdownFile }, AllowMultiple = false
        })).FirstOrDefault());

    public async Task<DocumentFile?> SaveAs(string name) =>
        DocumentFile.From(await owner.Host.Platform.Files!.SaveFileAsync(new FilePickerOptions
        {
            Title = "저장", DefaultExtension = "md", SuggestedFileName = name,
            Owner = owner.Host.Window, FileTypes = { MarkdownFile }
        }));

    public Task<bool> ConfirmDiscard() => owner.ConfirmDiscard();
}
