using Mica;
using System.Text;

internal sealed class MemoryFile(string name, string text, string? path = null)
{
    private MemoryStream data = new(Encoding.UTF8.GetBytes(text));
    public byte[] ReadAllBytes() => data.ToArray();
    public DocumentFile Target => new(name, () => Task.FromResult<Stream>(new MemoryStream(ReadAllBytes())),
        () => Task.FromResult<Stream>(data = new MemoryStream()), ImageDirectory: Path.GetDirectoryName(path));
}

internal sealed class TestDialogs : IDocumentDialogs
{
    public MemoryFile? NextOpen { get; set; }
    public MemoryFile? NextSave { get; set; }
    public bool Discard { get; set; } = true;
    public IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> Images { get; set; } = [];
    public Task<IReadOnlyList<Avalonia.Platform.Storage.IStorageFile>> PickImages(bool multiple) => Task.FromResult(Images);
    public Task<DocumentFile?> Open() => Task.FromResult(NextOpen?.Target);
    public Task<DocumentFile?> SaveAs(string name) => Task.FromResult(NextSave?.Target);
    public Task<bool> ConfirmDiscard() => Task.FromResult(Discard);
}
