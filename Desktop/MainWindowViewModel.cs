using System.ComponentModel;
using System.Text;

namespace Oonmo;

// 화면에 표시할 편집 상태는 본문 입력을 처리하는 동일한 Editor에서 읽는다.
public sealed partial class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    public Editor Editor
    {
        get;
        private set
        {
            Search.Close();
            field.Changed -= OnEditorChanged;
            field = value;
            field.Changed += OnEditorChanged;
            OnEditorChanged();
        }
    } = new(Markdown.Read(""));
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly SelectionClipboard selection;
    private readonly DocumentWindows windows;
    private Document? saved;
    private DocumentFile? file;
    private string name = "제목 없음.md", status = "";
    private string? hint;
    private bool bom;

    internal MainWindowViewModel(IDocumentDialogs dialogs, Func<Uri, Task<bool>> launchUri, RemoteImageSource remote,
        string? recoveryFolder, DocumentWindows windows)
    {
        this.windows = windows;
        selection = windows.Clipboard;
        if (recoveryFolder != null) recovery = new(recoveryFolder, RecoveryWarning);
        RemoteImages = remote;
        Search = new(this);
        Dialogs = dialogs;
        LaunchUri = launchUri;
        saved = Editor.Doc;
        Editor.Changed += OnEditorChanged;
    }

    internal IDocumentDialogs Dialogs { get; set; }
    internal string? ImageDirectory => file?.Directory;
    internal RemoteImageSource RemoteImages { get; }
    internal event Action? RemoteImagesChanged;
    public string RemoteImagesLabel => LoadRemoteImages ? "외부 이미지 켜짐" : "외부 이미지 꺼짐";
    public bool LoadRemoteImages
    {
        get => RemoteImages.Enabled;
        set
        {
            if (value == LoadRemoteImages) return;
            bool savedSetting = RemoteImages.SetEnabled(value);
            status = savedSetting ? "" : "설정을 저장하지 못해 이번 창에만 적용합니다.";
            if (savedSetting) windows.SyncRemoteImages(value);
            NotifyRemoteImages();
        }
    }

    internal void ApplyRemoteImages(bool enabled)
    {
        if (LoadRemoteImages == enabled) return;
        RemoteImages.ApplyEnabled(enabled);
        NotifyRemoteImages();
    }

    private void NotifyRemoteImages()
    {
        Changed(nameof(LoadRemoteImages));
        Changed(nameof(RemoteImagesLabel));
        Changed(nameof(Message));
        RemoteImagesChanged?.Invoke();
    }

    public SearchViewModel Search { get; }
    internal nint ClipboardOwner { get; set; }
    internal Clipboard? Clipboard { get; set; }
    internal Func<Uri, Task<bool>> LaunchUri { get; set; }
    public bool Busy { get; private set; }
    public bool Dirty => !Editor.IsCurrent(saved);
    public bool SourceMode => Editor.SourceMode;

    public void SetSourceMode(bool source)
    {
        if (Busy || SourceMode == source) return;
        Edit(() =>
        {
            Search.Close();
            Editor.SetSourceMode(source);
        });
    }
    public string FileName => name + (Dirty ? "  •" : "");
    internal string? StartupWarning { get; set; }
    public string Message => hint ?? (status != "" ? status : recoveryWarning ?? StartupWarning ??
        (Dirty ? "변경 사항 있음" : HasFileWarning ? "원본 확인 필요" : file == null ? "새 문서" : "저장됨"));
    public string Count
    {
        get
        {
            if (Editor.SelectedImage != null)
                return "이미지 선택";
            var text = Editor.HasSelection ? Editor.Doc.Text[Editor.Start..Editor.End] : Editor.Doc.Text;
            return (text.Length - text.Count(c => c is '\n' or '\uFFFC')).ToString("N0") + (Editor.HasSelection ? "자 선택" : "자");
        }
    }
    public bool CanUndo => Editor.CanUndo;
    public bool CanRedo => Editor.CanRedo;
    public bool CanFormatInline => Editor.CanFormatInline;
    public bool CanFormatBlock => Editor.CanFormatBlock;
    public bool CanIndent => Editor.CanIndent();
    public bool LooseList => Editor.IsLooseList;
    public bool CanToggleListSpacing => Editor.CanToggleListSpacing;
    public string ListSpacingHint => !CanToggleListSpacing && LooseList && Editor.Composition == null
        ? "GitHub에서는 항목 안의 문단이나 표 구조 때문에 이 목록이 넓게 표시됩니다."
        : "목록 간격 넓게";
    public bool CanOutdent => Editor.CanIndent(outdent: true);
    public bool CanEditLink => Editor.CanEditLink;
    public bool Linked => (Editor.HasSelection ? Editor.CurrentLink : Editor.Style.Link) != null;
    public bool Bold => Editor.Style.Has(Mark.Bold);
    public bool Italic => Editor.Style.Has(Mark.Italic);
    public bool Strike => Editor.Style.Has(Mark.Strike);
    public bool InlineCode => Editor.Style.Has(Mark.Code);
    public bool InTable => Editor.Current.Cell != null;
    public bool CanUseTable => InTable || Editor.CanInsertTable;
    public string TableActionLabel => InTable ? "표 편집" : "표 삽입";
    public bool Bullet => Editor.Current.Marker?.Style == Kind.Bullet;
    public bool Number => Editor.Current.Marker?.Style == Kind.Number;
    public bool TaskList => Editor.Current.Marker?.Style == Kind.Task;
    public bool Quote => Editor.Current.Quoted;
    public string ParagraphStyle => Editor.Current.IsMermaid ? "Mermaid" : Title(Editor.Current.Kind);
    public string DiagramAction => Editor.Current.IsMermaid ? "Mermaid 편집" : "Mermaid 삽입";
    public string ImageAction => Editor.SelectedImage != null ? "이미지 편집" : "이미지 삽입";
    internal event Action? ImageRequested;

    public void ImageCommand()
    {
        if (SourceMode) return;
        if (Editor.SelectedImage != null) ImageRequested?.Invoke();
        else Run(async () => await InsertFiles(await Dialogs.PickImages(true)));
    }

    internal void EditImage(Func<DocumentImage, Task<DocumentImage?>> dialog) => Run(async () =>
    {
        if (Editor.SelectedImage is { } image && await dialog(image) is { } result)
            Editor.EditImage(result);
    });

    internal void DropImages(IReadOnlyList<StorageFile> files, int position) =>
        Run(() => InsertFiles(files, position));

    private async Task InsertFiles(IReadOnlyList<StorageFile> files, int? position = null)
    {
        if (files.Count == 0) return;
        var images = new List<DocumentImage>();
        foreach (var image in files) images.Add(await ImageStore.Import(image));
        if (position.HasValue) Editor.Move(position.Value);
        Editor.InsertImages(images);
    }
    internal void EditDiagram(Func<string, Task<string?>> dialog) => Run(async () =>
    {
        var block = Editor.Current;
        if (await dialog(block.IsMermaid ? block.Text : "") is { } source) Editor.ApplyMermaid(source);
    });

    private static string Title(Kind kind) => kind switch
    {
        >= Kind.H1 and <= Kind.H6 => "제목 " + (kind - Kind.H1 + 1),
        Kind.Body => "본문",
        Kind.Task => "체크리스트",
        Kind.Bullet => "글머리 목록",
        Kind.Number => "번호 목록",
        Kind.Cell => "표 셀",
        Kind.Code => "코드 블록",
        Kind.Rule => "구분선",
        _ => "인용문"
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action? BeforeCommand;
    internal event Action? EditorChanged;
    internal event Action? LinkRequested;
    internal event Action<int>? HeadingRequested;

    private void OnEditorChanged()
    {
        status = "";
        recovery?.Track(Editor, Dirty, name, file?.LocalPath ?? recoveredFrom, bom);
        Search.OnEditorChanged();
        // 바인딩된 속성은 모두 현재 편집 상태에서 계산하므로 한 번에 다시 읽도록 알린다.
        // 문서 사본이나 명령별로 갱신할 속성 목록은 따로 두지 않는다.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        EditorChanged?.Invoke();
    }

    private void Changed(string property) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    internal void ShowHint(string? value)
    {
        hint = value;
        Changed(nameof(Message));
    }

    public void Undo() => Edit(Editor.Undo);
    public void Redo() => Edit(Editor.Redo);
    public void Toggle(Mark mark) => Edit(() => Editor.Toggle(mark));
    public void Indent() => Edit(() => Editor.Indent());
    public void ToggleListSpacing() => Edit(Editor.ToggleListSpacing);
    public void Outdent() => Edit(() => Editor.Indent(outdent: true));
    public void SetStyle(Kind kind) => Edit(() => Editor.SetKind(kind));
    public void ToggleBlock(Kind kind) => Edit(() =>
    {
        if (kind == Kind.Quote) Editor.ToggleQuote();
        else Editor.SetKind(Editor.Current.Kind == kind ? Kind.Body : kind);
    });

    public void EditLink() => Edit(() =>
    {
        if (CanEditLink) LinkRequested?.Invoke();
        else
        {
            status = "링크를 만들려면 코드 블록 밖에서 한 줄의 글자를 선택하세요.";
            Changed(nameof(Message));
        }
    });

    internal void SetLink(string? url, string? label = null) => Edit(() => Editor.SetLink(url, label));

    // 파일에서 읽은 주소도 외부 앱에 넘기기 직전에 다시 검사한다.
    internal void OpenLink(string address) => Run(async () =>
    {
        hint = null;
        switch (LinkAddress.Parse(address))
        {
            case { Web: { } uri }:
                if (!await LaunchUri(uri)) status = "브라우저에서 링크를 열 수 없습니다.";
                break;
            case { Mail: { } mail }:
                if (!await LaunchUri(mail)) status = "기본 메일 앱에서 새 메일을 열 수 없습니다.";
                break;
            case { RelativePath: { } relative }:
                if (file?.Directory is not { Length: > 0 } directory)
                {
                    status = "상대 경로를 열려면 먼저 현재 문서를 저장하세요.";
                    break;
                }
                string path = Path.GetFullPath(relative, directory);
                if (windows.Find(path) == null && !await Task.Run(() => File.Exists(path)))
                    status = $"연결된 파일을 찾을 수 없습니다.  {relative}";
                else windows.Route(DocumentFile.Local(path), this);
                break;
            case { Anchor: { } anchor }:
                if (Editor.Doc.FindHeading(anchor) is int index) HeadingRequested?.Invoke(index);
                else status = $"해당 제목을 찾을 수 없습니다.  {address}";
                break;
            default:
                status = "웹 주소, 수신자 한 명만 지정한 mailto:, .md 상대 경로 또는 #앵커만 열 수 있습니다.";
                break;
        }
    });

    internal void Edit(Action edit)
    {
        if (Busy) return;
        BeforeCommand?.Invoke();
        // 실행 취소와 다시 실행도 다른 모드에서 만든 문서를 해석할 수 있다.
        try { edit(); }
        catch (InvalidDataException e)
        {
            status = e.Message;
            Changed(nameof(Message));
        }
    }

    internal void ReportReplacements(int count)
    {
        status = count == 0 ? "바뀐 곳이 없습니다." : $"{count:N0}곳을 바꿨습니다.";
        Changed(nameof(Message));
    }

    private async void Run(Func<Task> action) => await RunAsync(action);

    private async Task RunAsync(Func<Task> action)
    {
        if (Busy) return;
        BeforeCommand?.Invoke();
        status = "";
        Busy = true;
        Changed(nameof(Busy));
        try { await action(); }
        catch (Exception ex) { status = "오류  " + ex.Message; }
        finally
        {
            Busy = false;
            Changed(nameof(Busy));
            Changed(nameof(Message));
        }
    }

    private Task<bool> ConfirmDiscard() => Dirty ? Dialogs.ConfirmDiscard() : Task.FromResult(true);

    internal void RequestClose(Action close) => Run(async () =>
    {
        if (!await ConfirmDiscard()) return;
        recovery?.Clear();
        close();
    });

    internal void CopyCode(int index, Action copied) => Run(async () =>
    {
        // 입력 조합을 확정한 뒤 편집 중인 블록에서 코드만 읽는다.
        if (SourceMode || (uint)index >= Editor.Doc.Blocks.Count ||
            Editor.Doc.Blocks[index] is not { Kind: Kind.Code, IsMermaid: false } block) return;
        if (Clipboard is not { } clipboard) throw new IOException("클립보드에 쓸 수 없습니다.");
        await selection.WriteText(clipboard, block.Text);
        copied();
    });

    internal void Copy(bool cut)
    {
        if (!Editor.HasSelection || Clipboard is not { } clipboard) return;
        Run(async () =>
        {
            if (SourceMode)
            {
                await selection.WriteText(clipboard, Editor.SelectedText);
                if (cut) Editor.Delete(false);
                return;
            }
            var fragment = ImageStore.Bind(Editor.CopySelection(), file);
            Bitmap? bitmap = null;
            if (fragment.Blocks is [{ Content.OnlyImage: { } image }])
            {
                // 파일을 찾을 수 없어도 대체 텍스트와 내부 이미지 참조는 복사한다.
                try { bitmap = await ImageStore.Load(image, ImageDirectory, remote: RemoteImages, cachedOnly: true); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
            }
            using (bitmap) await selection.Write(clipboard, ClipboardOwner, fragment, bitmap);
            if (cut) Editor.Delete(false);
        });
    }

    internal void Paste(bool plain) => Run(async () =>
    {
        if (Clipboard is not { } clipboard) return;
        plain |= SourceMode;
        if (!plain && await selection.Read(clipboard) is { } fragment)
            Editor.Paste(fragment);
        else if (!plain && await clipboard.GetFilesAsync() is { Count: > 0 } files &&
            files.Where(f => ImageStore.Supported(f.Name)).ToArray() is { Length: > 0 } images)
            await InsertFiles(images);
        else if (!plain && await clipboard.GetImageAsync() is { } bitmap)
        {
            using (bitmap) Editor.InsertImages([ImageStore.Screenshot(bitmap)]);
        }
        else if (await clipboard.GetTextAsync() is { Length: > 0 } text)
        {
            if (plain) Editor.Insert(text, false);
            else Editor.Paste(text);
        }
    });

    public void Dispose()
    {
        Editor.Changed -= OnEditorChanged;
        monitor?.Dispose();
        recovery?.Dispose();
        RemoteImages.Dispose();
        file?.Dispose();
    }
}
