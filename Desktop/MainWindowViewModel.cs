using System.ComponentModel;
using System.Text;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace Mica;

// 화면에 표시할 편집 상태는 본문 입력을 처리하는 동일한 Editor에서 읽는다.
public sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    public const string Sample = """
        # 제주, 느린 여행의 기록
        익숙한 길을 벗어나, 바람이 부는 쪽으로 걸었던 사흘.

        ## 첫날의 산책
        아침 일찍 **비자림**에 도착했다. 밤새 비가 내린 숲은 조용했고, 붉은 흙길 위로 나무 사이를 비집고 들어온 빛이 길게 늘어졌다.
        > 먼 곳에 가는 것보다 한곳에 오래 머무는 게 더 어려울 때가 있다.
        돌아오는 길에 작은 책방에 들러 엽서 두 장을 골랐다. 한 장은 친구에게, 나머지 하나는 미래의 나에게 보낼 생각이다.

        ## 내일 할 일
        - [x] 오름에서 일출을 볼 수 있는 시간 확인하기
        - [ ] 세화 해변까지 자전거로 달리기
        - [ ] 필름 한 롤 더 사기
        """;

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
    } = new(Markdown.Read(Sample));
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly DataFormat<Document> Fragment = DataFormat.CreateInProcessFormat<Document>("Mica.Selection");
    private Document saved;
    private DocumentFile? file;
    private string name = "제주 여행.md", status = "";
    private string? hint;
    private bool bom;

    internal MainWindowViewModel(IDocumentDialogs dialogs, Func<Uri, Task<bool>> launchUri, RemoteImageSource remote)
    {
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
            status = RemoteImages.SetEnabled(value) ? "" : "설정을 저장하지 못해 이번 창에만 적용합니다.";
            Changed(nameof(LoadRemoteImages));
            Changed(nameof(RemoteImagesLabel));
            Changed(nameof(Message));
            RemoteImagesChanged?.Invoke();
        }
    }
    public SearchViewModel Search { get; }
    internal IClipboard? Clipboard { get; set; }
    internal Func<Uri, Task<bool>> LaunchUri { get; set; }
    public bool Busy { get; private set; }
    public bool Dirty => Editor.Doc != saved;
    public string FileName => name + (Dirty ? "  •" : "");
    public string Message => hint ?? (status != "" ? status : Dirty ? "변경 사항 있음" : file == null ? "새 문서" : "저장됨");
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
    public bool CanIndent => Editor.CanIndent();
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
    public bool Bullet => Editor.Current.Kind == Kind.Bullet;
    public bool Number => Editor.Current.Kind == Kind.Number;
    public bool TaskList => Editor.Current.Kind == Kind.Task;
    public bool Quote => Editor.Current.Kind == Kind.Quote;
    public string ParagraphStyle => Editor.Current.IsMermaid ? "Mermaid" : Title(Editor.Current.Kind);
    public string DiagramAction => Editor.Current.IsMermaid ? "Mermaid 편집" : "Mermaid 삽입";
    public string ImageAction => Editor.SelectedImage != null ? "이미지 편집" : "이미지 삽입";
    internal event Action? ImageRequested;

    public void ImageCommand()
    {
        if (Editor.SelectedImage != null) ImageRequested?.Invoke();
        else Run(async () => await InsertFiles(await Dialogs.PickImages(true)));
    }

    internal void EditImage(Func<DocumentImage, Task<DocumentImage?>> dialog) => Run(async () =>
    {
        if (Editor.SelectedImage is { } image && await dialog(image) is { } result)
            Editor.EditImage(result);
    });

    internal void DropImages(IReadOnlyList<IStorageFile> files, int position) =>
        Run(() => InsertFiles(files, position));

    private async Task InsertFiles(IReadOnlyList<IStorageFile> files, int? position = null)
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

    private void OnEditorChanged()
    {
        status = "";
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
    public void Outdent() => Edit(() => Editor.Indent(outdent: true));
    public void SetStyle(Kind kind) => Edit(() => Editor.SetKind(kind));
    public void ToggleBlock(Kind kind) => Edit(() => Editor.SetKind(Editor.Current.Kind == kind ? Kind.Body : kind));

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

    // 파일에서 읽은 주소도 실행하기 직전에 검사한다. 로컬 파일이나 외부 앱을 여는 스킴은 허용하지 않는다.
    internal static Uri? WebAddress(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" &&
        uri.Host.Length != 0 && !address.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '\\')
            ? uri : null;

    internal void OpenLink(string address) => Run(async () =>
    {
        hint = null;
        if (WebAddress(address) is not { } uri) status = "http 또는 https 웹 주소만 열 수 있습니다.";
        else if (!await LaunchUri(uri)) status = "브라우저에서 링크를 열 수 없습니다.";
    });

    internal void Edit(Action edit)
    {
        if (Busy) return;
        BeforeCommand?.Invoke();
        edit();
    }

    internal void ReportReplacements(int count)
    {
        status = count == 0 ? "바뀐 곳이 없습니다." : $"{count:N0}곳을 바꿨습니다.";
        Changed(nameof(Message));
    }

    private async void Run(Func<Task> action)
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
        if (await ConfirmDiscard()) close();
    });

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
        var document = ImageStore.Bind(Markdown.Read(bom ? text[1..] : text), target?.Directory);
        SetFile(target, document);
        Editor = new Editor(document);
    }

    public void New() => Run(async () =>
    {
        if (await ConfirmDiscard()) Load(null, "");
    });

    public void Open() => Run(async () =>
    {
        if (!await ConfirmDiscard() || await Dialogs.Open() is not { } target) return;
        try
        {
            await using var stream = await target.OpenReadAsync();
            using var reader = new StreamReader(stream, Utf8, false);
            Load(target, await reader.ReadToEndAsync());
        }
        finally { if (!ReferenceEquals(target, file)) target.Dispose(); }
    });

    public void Save() => SaveDocument(false);
    internal void SaveDocument(bool saveAs) => Run(async () =>
    {
        var target = saveAs || file == null ? await Dialogs.SaveAs(name) : file;
        if (target == null) return;
        try
        {
            var original = Editor.Doc;
            var bound = ImageStore.Bind(original, ImageDirectory ?? target.Directory);
            var snapshot = await ImageStore.Prepare(bound, target.Directory);
            var data = Utf8.GetBytes((bom ? "\uFEFF" : "") + Markdown.Write(snapshot));
            await using (var stream = await target.OpenWriteAsync())
            {
                await stream.WriteAsync(data);
                if (stream.CanSeek && stream.Length > data.Length) stream.SetLength(data.Length);
            }
            SetFile(target, snapshot);
            Editor.AcceptImagePaths(original, snapshot);
            status = "저장 완료";
            Changed(nameof(FileName));
            Changed(nameof(Dirty));
        }
        finally { if (!ReferenceEquals(target, file)) target.Dispose(); }
    });

    internal void Copy(bool cut)
    {
        if (!Editor.HasSelection || Clipboard is not { } clipboard) return;
        Run(async () =>
        {
            var fragment = ImageStore.Bind(Editor.CopySelection(), ImageDirectory);
            var item = DataTransferItem.CreateText(fragment.PlainText);
            item.Set(Fragment, fragment);
            if (fragment.Blocks is [{ Content.OnlyImage: { } image }])
            {
                // 파일을 찾을 수 없어도 대체 텍스트와 내부 이미지 참조는 복사한다.
                try { item.SetBitmap(await ImageStore.Load(image, ImageDirectory, remote: RemoteImages, cachedOnly: true)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { }
            }
            var data = new DataTransfer();
            data.Add(item);
            await clipboard.SetDataAsync(data);
            if (cut) Editor.Delete(false);
        });
    }

    internal void Paste(bool plain) => Run(async () =>
    {
        if (Clipboard is not { } clipboard) return;
        if (!plain && await clipboard.TryGetInProcessDataAsync() is { } local &&
            await local.TryGetValueAsync(Fragment) is { } fragment)
            Editor.Paste(fragment);
        else if (!plain && await clipboard.TryGetFilesAsync() is { Length: > 0 } files &&
            files.OfType<IStorageFile>().Where(f => ImageStore.Supported(f.Name)).ToArray() is { Length: > 0 } images)
            await InsertFiles(images);
        else if (!plain && await clipboard.TryGetBitmapAsync() is { } bitmap)
        {
            using (bitmap) Editor.InsertImages([ImageStore.Screenshot(bitmap)]);
        }
        else if (await clipboard.TryGetTextAsync() is { Length: > 0 } text)
        {
            if (plain) Editor.Insert(text, false);
            else Editor.Paste(text);
        }
    });

    public void Dispose()
    {
        Editor.Changed -= OnEditorChanged;
        RemoteImages.Dispose();
        file?.Dispose();
    }
}
