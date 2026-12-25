using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Mica;

public sealed partial class Workspace
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly DataFormat<Document> Fragment = DataFormat.CreateInProcessFormat<Document>("Mica.Selection");
    private Document saved;
    private DocumentFile? file;
    private string name = "제주 여행.md", status = "";
    private bool bom, busy, discard;
    private bool Dirty => Editor.Doc != saved;
    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;
    internal IDocumentDialogs Dialogs { get; set; } = new DocumentDialogs();

    internal void Closing(object? sender, WindowClosingEventArgs e)
    {
        if (discard || !Dirty && !busy) return;
        e.Cancel = true;
        if (busy) return;
        ime.Finish();
        Run(async () =>
        {
            if (!await ConfirmDiscard()) return;
            discard = true;
            Dispatcher.UIThread.Post(Owner.Close);
        });
    }

    private async void Run(Func<Task> action)
    {
        if (busy) return;
        CancelPointer();
        busy = true;
        try { await action(); }
        catch (Exception ex) { status = "오류  " + ex.Message; }
        finally { busy = false; Refresh(); }
    }

    private Task<bool> ConfirmDiscard() => Dirty ? Dialogs.ConfirmDiscard(Owner) : Task.FromResult(true);

    private void SetFile(DocumentFile? target, Document snapshot)
    {
        if (!ReferenceEquals(file, target)) file?.Dispose();
        file = target;
        name = file?.Name ?? "제목 없음.md";
        saved = snapshot;
    }

    private void Load(DocumentFile? target, string text)
    {
        bom = text.StartsWith('\uFEFF');
        Editor = new Editor(Markdown.Read(bom ? text[1..] : text));
        SetFile(target, Editor.Doc);
        ClearLayoutCache();
        scroll = 0;
        preferredX = null;
        upstream = false;
    }

    private void New() => Run(async () =>
    {
        if (await ConfirmDiscard()) Load(null, "");
    });

    private void Open() => Run(async () =>
    {
        if (!await ConfirmDiscard() || await Dialogs.Open(Owner) is not { } target) return;
        try
        {
            await using var stream = await target.OpenReadAsync();
            using var reader = new StreamReader(stream, Utf8, false);
            Load(target, await reader.ReadToEndAsync());
        }
        finally { if (!ReferenceEquals(target, file)) target.Dispose(); }
    });

    private void Save(bool saveAs = false) => Run(async () =>
    {
        var target = saveAs || file == null ? await Dialogs.SaveAs(Owner, name) : file;
        if (target == null) return;
        try
        {
            var snapshot = Editor.Doc;
            var data = Utf8.GetBytes((bom ? "\uFEFF" : "") + Markdown.Write(snapshot));
            await using (var stream = await target.OpenWriteAsync())
            {
                await stream.WriteAsync(data);
                if (stream.CanSeek && stream.Length > data.Length) stream.SetLength(data.Length);
            }
            SetFile(target, snapshot);
            status = "저장 완료";
        }
        finally { if (!ReferenceEquals(target, file)) target.Dispose(); }
    });

    private void Copy(bool cut)
    {
        if (!Editor.HasSelection || Owner.Clipboard is not { } clipboard) return;
        Run(async () =>
        {
            var item = DataTransferItem.CreateText(Editor.SelectedText);
            item.Set(Fragment, Editor.CopySelection());
            var data = new DataTransfer();
            data.Add(item);
            await clipboard.SetDataAsync(data);
            if (cut) Editor.Insert("");
        });
    }

    private void Paste(bool plain) => Run(async () =>
    {
        if (Owner.Clipboard is not { } clipboard) return;
        if (!plain && await clipboard.TryGetInProcessDataAsync() is { } local &&
            await local.TryGetValueAsync(Fragment) is { } fragment)
            Editor.Paste(fragment);
        else if (await clipboard.TryGetTextAsync() is { Length: > 0 } text)
        {
            if (plain) Editor.Insert(text, false);
            else Editor.Paste(text);
        }
    });
}

internal sealed record DocumentFile(string Name, Func<Task<Stream>> OpenReadAsync,
    Func<Task<Stream>> OpenWriteAsync, IDisposable? Handle = null) : IDisposable
{
    public static DocumentFile? From(IStorageFile? file) =>
        file == null ? null : new(file.Name, file.OpenReadAsync, file.OpenWriteAsync, file);
    public void Dispose() => Handle?.Dispose();
}

internal interface IDocumentDialogs
{
    Task<DocumentFile?> Open(Window owner);
    Task<DocumentFile?> SaveAs(Window owner, string name);
    Task<bool> ConfirmDiscard(Window owner);
}

internal sealed class DocumentDialogs : IDocumentDialogs
{
    private static readonly FilePickerFileType MarkdownFile = new("Markdown") { Patterns = ["*.md", "*.markdown"] };

    public async Task<DocumentFile?> Open(Window owner) =>
        DocumentFile.From((await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "열기", FileTypeFilter = [MarkdownFile], AllowMultiple = false
        })).FirstOrDefault());

    public async Task<DocumentFile?> SaveAs(Window owner, string name) =>
        DocumentFile.From(await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "저장", DefaultExtension = "md", SuggestedFileName = name,
            FileTypeChoices = [MarkdownFile], ShowOverwritePrompt = true
        }));

    public Task<bool> ConfirmDiscard(Window owner)
    {
        var cancel = new Button { Content = "취소", IsCancel = true };
        var discard = new Button { Content = "버리기" };
        var dialog = new Window
        {
            FontFamily = Workspace.Fonts,
            Title = "저장하지 않은 변경 사항", Width = 360, SizeToContent = SizeToContent.Height,
            CanResize = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24), Spacing = 24,
                Children =
                {
                    new TextBlock { Text = "저장하지 않은 변경 사항을 버릴까요?", FontSize = 16 },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 10, Children = { cancel, discard }
                    }
                }
            }
        };
        cancel.Click += (_, _) => dialog.Close(false);
        discard.Click += (_, _) => dialog.Close(true);
        dialog.Opened += (_, _) => cancel.Focus();
        return dialog.ShowDialog<bool>(owner);
    }
}
