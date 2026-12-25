using Avalonia.Controls;
using Mica;
using System.Text;

internal sealed class MemoryFile(string name, string text)
{
    private MemoryStream data = new(Encoding.UTF8.GetBytes(text));
    public byte[] ReadAllBytes() => data.ToArray();
    public DocumentFile Target => new(name, () => Task.FromResult<Stream>(new MemoryStream(ReadAllBytes())),
        () => Task.FromResult<Stream>(data = new MemoryStream()));
}

internal sealed class TestDialogs : IDocumentDialogs
{
    public MemoryFile? NextOpen { get; set; }
    public MemoryFile? NextSave { get; set; }
    public bool Discard { get; set; } = true;
    public Task<DocumentFile?> Open(Window owner) => Task.FromResult(NextOpen?.Target);
    public Task<DocumentFile?> SaveAs(Window owner, string name) => Task.FromResult(NextSave?.Target);
    public Task<bool> ConfirmDiscard(Window owner) => Task.FromResult(Discard);
}
