namespace Oonmo;

public sealed partial class MainWindowViewModel
{
    private DocumentMonitor? monitor;
    private readonly RecoveryStore? recovery;
    private string? recoveryWarning;
    private string? recoveredFrom;
    private string? diskVersion;
    private string? pendingPath;

    internal bool UntitledAndEmpty => file == null && !Dirty && !Editor.CanUndo && !Editor.CanRedo &&
        Editor.Composition == null && Editor.Doc.Text.Length == 0;

    internal bool OwnsPath(string path) =>
        LocalDocument.SamePath(path, file?.LocalPath) || LocalDocument.SamePath(path, pendingPath);

    public string FileWarning { get; private set; } = "";
    public bool FileMissing { get; private set; }
    public bool HasFileWarning => FileWarning.Length > 0;

    internal void CheckDisk() => monitor?.Schedule();

    private void RecoveryWarning(string? message)
    {
        recoveryWarning = message;
        Changed(nameof(Message));
    }

    internal Task OfferRecovery(Func<IReadOnlyList<RecoveryItem>, Task<RecoveryItem?>> choose)
    {
        if (recovery == null) return Task.CompletedTask;
        return RunAsync(async () =>
        {
            var items = await recovery.Find();
            if (items.Count == 0 || await choose(items) is not { } item) return;
            var point = await recovery.Open(item);
            var header = point.Header;
            bom = header.Bom;
            recoveredFrom = header.OriginalPath;
            name = header.Name.EndsWith(" (복구본).md", StringComparison.Ordinal)
                ? header.Name : $"{Path.GetFileNameWithoutExtension(header.Name)} (복구본).md";
            // 첫 저장은 반드시 다른 이름으로 저장 대화상자를 거친다.
            saved = null;
            var editor = new Editor(point.Document);
            editor.Select(header.Anchor, header.Caret);
            Editor = editor;
        });
    }

    private void ReportDisk(string? current, bool unavailable = false)
    {
        bool warned = HasFileWarning;
        FileMissing = !unavailable && current == null && diskVersion != null;
        FileWarning = unavailable ? "원본 파일을 확인할 수 없습니다." :
            FileMissing ? "원본 파일이 이동되거나 삭제됐습니다." :
            current != diskVersion ? "다른 곳에서 파일을 변경했습니다." : "";
        if (warned != HasFileWarning) status = "";
        Changed(nameof(FileMissing));
        Changed(nameof(FileWarning));
        Changed(nameof(HasFileWarning));
        Changed(nameof(Message));
    }

    private void SetFile(DocumentFile? target, Document? snapshot, string? version)
    {
        recovery?.Clear();
        recoveredFrom = null;
        monitor?.Dispose();
        if (!ReferenceEquals(file, target)) file?.Dispose();
        file = target;
        name = file?.Name ?? "제목 없음.md";
        saved = snapshot;
        diskVersion = version;
        ReportDisk(version);
        monitor = target?.LocalPath is { } path ? new DocumentMonitor(path, ReportDisk) : null;
    }

    public void New() => Edit(() => windows.New(this));

    public void Open() => Run(async () =>
    {
        if (await Dialogs.Open() is not { } target || windows.Route(target, this)) return;
        await Load(target);
    });

    internal void OpenFile(DocumentFile target) => Run(() => Load(target));

    internal void SetDocument(DocumentFile? target, Document document, bool hasBom = false, string? version = null)
    {
        bom = hasBom;
        SetFile(target, document, version);
        Editor = new Editor(document);
    }

    public void Reload() => Run(async () =>
    {
        if (file != null && await ConfirmDiscard()) await Load(file);
    });

    private async Task Load(DocumentFile target)
    {
        try
        {
            pendingPath = target.LocalPath;
            string text;
            string? version = null;
            if (target.LocalPath is { } path)
            {
                var bytes = await File.ReadAllBytesAsync(path);
                version = LocalDocument.Version(bytes);
                text = Utf8.GetString(bytes);
            }
            else
            {
                await using var stream = await target.OpenReadAsync();
                using var reader = new StreamReader(stream, Utf8, false);
                text = await reader.ReadToEndAsync();
            }
            bool hasBom = text.StartsWith('\uFEFF');
            var document = ImageStore.Bind(Markdown.ReadFile(hasBom ? text[1..] : text), target);
            // 읽기와 파싱이 끝나기 전까지 현재 문서와 복구본을 유지한다.
            SetDocument(target, document, hasBom, version);
        }
        finally
        {
            pendingPath = null;
            if (!ReferenceEquals(target, file)) target.Dispose();
        }
    }

    public void Save() => SaveDocument(false);
    public void SaveCopy() => SaveDocument(true);
    public void Recreate()
    {
        if (FileMissing) SaveDocument(false, recreate: true);
    }

    internal void SaveDocument(bool saveAs, bool recreate = false) => Run(async () =>
    {
        string suggestion = saveAs && HasFileWarning ? $"{Path.GetFileNameWithoutExtension(name)} - 사본.md" : name;
        var target = saveAs || file == null ? await Dialogs.SaveAs(suggestion) : file;
        if (target == null) return;
        bool same = target.LocalPath is { } path && LocalDocument.SamePath(path, file?.LocalPath);
        try
        {
            string? version = null;
            if (target.LocalPath is { } local)
            {
                if (windows.Find(local) is { } owner && owner.Model != this)
                    throw new IOException("다른 창에서 열어 둔 파일입니다. 다른 이름으로 저장해 주세요.");
                pendingPath = local;
                // 같은 파일을 '다른 이름으로 저장'에서 다시 골라도 변경 검사를 건너뛰지 않는다.
                version = await Task.Run(() => LocalDocument.VersionAt(local));
                if (same && version != (recreate ? null : diskVersion))
                    throw new FileConflictException(version);
            }

            bool sourceMode = Editor.SourceMode;
            var original = Editor.BodyDocument;
            var bound = ImageStore.Bind(original, file?.Directory != null ? file : target);
            var snapshot = await ImageStore.Prepare(bound, target);
            if (!sourceMode) snapshot = Markdown.CloseFences(snapshot);
            var data = Utf8.GetBytes((bom ? "\uFEFF" : "") + Markdown.WriteSource(snapshot));
            if (target.LocalPath is { } destination)
                version = await LocalDocument.Save(destination, data, version);
            else
            {
                // 경로를 제공하지 않는 저장소는 공급자가 제공한 스트림으로만 쓸 수 있다.
                await using var stream = await target.OpenWriteAsync();
                await stream.WriteAsync(data);
                if (stream.CanSeek && stream.Length > data.Length) stream.SetLength(data.Length);
                await stream.FlushAsync();
            }
            SetFile(target, snapshot, version);
            Editor.AcceptSavedDocument(original, snapshot);
            recovery?.Track(Editor, Dirty, name, file?.LocalPath, bom);
            status = "저장 완료";
            Changed(nameof(FileName));
            Changed(nameof(Dirty));
        }
        catch (FileConflictException ex)
        {
            if (same) ReportDisk(ex.Version);
            status = "파일이 변경되어 저장을 중단했습니다.";
        }
        finally
        {
            pendingPath = null;
            if (!ReferenceEquals(target, file)) target.Dispose();
        }
    });
}
