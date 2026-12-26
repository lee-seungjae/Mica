namespace Oonmo;

internal sealed partial class MainWindow : WindowView
{
    internal MainWindowViewModel Model { get; }
    internal EditorSurface Surface { get; }
    internal bool CheckRecovery { get; init; } = true;
    internal Task Startup { get; private set; } = Task.CompletedTask;
    private bool discard;
    private string? panel;
    private readonly PointerTrace? tracePointer;
    private readonly CancellationTokenSource lifetime = new();

    internal MainWindow() : this(RemoteImageSource.ForUser()) { }

    internal MainWindow(RemoteImageSource remote, string? recoveryFolder = null, bool trace = false,
        DocumentWindows? windows = null)
        : base("oonmo", 1040, 820, 560, 380, main: true)
    {
        if (trace) tracePointer = new(Window);
        windows ??= new DocumentWindows(RemoteImageSource.ForUser, recoveryFolder, trace);
        Model = new MainWindowViewModel(new DocumentDialogs(this),
            uri => Host.Platform.Launcher?.LaunchUriAsync(uri) ?? Task.FromResult(false), remote, recoveryFolder, windows);
        windows.Register(this);
        Surface = new(Model);
        Window.Title = $"{Model.FileName} — oonmo";
        Model.PropertyChanged += (_, e) =>
        {
            if (tracePointer == null && e.PropertyName is null or nameof(Model.FileName))
            {
                string title = $"{Model.FileName} — oonmo";
                if (Window.Title != title) Window.Title = title;
            }
            Refresh();
        };
        Model.Search.PropertyChanged += (_, _) => Refresh();
        Model.BeforeCommand += Surface.PrepareCommand;
        Model.BeforeCommand += CloseSlash;
        Model.EditorChanged += Surface.OnEditorChanged;
        Model.EditorChanged += FilterSlash;
        Surface.SlashTyped += BeginSlash;
        Model.RemoteImagesChanged += Surface.ResetRemoteImages;
        Model.LinkRequested += ShowLinkEditor;
        Model.HeadingRequested += Surface.RevealHeading;
        Model.EditorChanged += () => { if (panel == "Link") Dismiss(); };
        Surface.DiagramRequested += ShowDiagram;
        Surface.PropertyPressed += PropertyPressed;
        Model.ImageRequested += () => Model.EditImage(image =>
            Dialog<DocumentImage?>(new ImageDialog(image, Model.ImageDirectory, Model.Dialogs, Model.RemoteImages)));
        Model.Search.FocusEditor += Surface.Focus;
        Model.Search.ResultsChanged += Refresh;
        Surface.ScrollChanged += () =>
        {
            if (slash != null)
            {
                var caret = Surface.GetCaretRect();
                if (caret.Bottom <= 0 || caret.Top >= Surface.Bounds.Height) CloseSlash();
            }
            Refresh();
        };
        Window.Activated += _ => Model.CheckDisk();
        Window.Deactivated += _ =>
        {
            CloseSlash();
            HideTooltip();
            if (panel != null) Dismiss();
            Surface.CancelPointer();
            cancelled = true;
            toolDown = false;
        };
        Window.ClosingRequested += e =>
        {
            if (!FinishProperty()) { e.Cancel = true; return; }
            if (discard || !Model.Dirty && !Model.Busy) return;
            e.Cancel = true;
            if (Model.Busy) return;
            Model.RequestClose(() =>
            {
                discard = true;
                Host.Dispatcher!.Post(() => Window.Close());
            });
        };
    }

    protected override void Opened()
    {
        Model.Clipboard = Host.Root.Input.Clipboard;
        Model.ClipboardOwner = Window.TryGetPlatformHandle()?.Handle ?? 0;
        Host.Root.LayoutCompleted += _ =>
        {
            PositionTooltip();
            Surface.OnLayout();
            var find = Find("FindBar");
            Surface.UpdateSearch(find == null ? 0 : find.GetBoundingClientRect().Height + 9);
        };
        Surface.OnLayout();
        Surface.Focus();
        if (CheckRecovery) Startup = Model.OfferRecovery(items => Dialog<RecoveryItem?>(new RecoveryDialog(items)));
        if (tracePointer != null) _ = tracePointer.Run(lifetime.Token);
    }

    protected override void Closed()
    {
        tooltipDelay?.Dispose();
        lifetime.Cancel();
        lifetime.Dispose();
        Model.EditorChanged -= Surface.OnEditorChanged;
        Model.RemoteImagesChanged -= Surface.ResetRemoteImages;
        Surface.ReleaseResources();
        Model.Dispose();
    }

    private async Task<T> Dialog<T>(WindowView view)
    {
        var result = await view.Window.ShowDialogAsync<T>(Window);
        Surface.Focus();
        return result!;
    }

    internal Task<bool> ConfirmDiscard() => Dialog<bool>(new DiscardDialog());

    private void ShowDiagram() => Model.EditDiagram(async source =>
    {
        var dialog = new DiagramDialog(Surface.DiagramRenderer, source, Surface.DarkDiagrams);
        var edited = await Dialog<string?>(dialog);
        if (edited != null) Surface.SetDiagramTheme(dialog.IsDark);
        return edited;
    });

    protected override Node Build()
    {
        var body = new Div { Id = "Body", Class = "grow", Style = "position:relative;overflow:hidden;", Children = { Surface.View() } };
        if (property != null) PropertyInput(body, property);
        if (Surface.ScrollMaximum > 0) body.Children.Add(ScrollBar());
        if (Model.Search.IsOpen) body.Children.Add(SearchBar());
        var root = new Div
        {
            Class = "root", OnKeyDownCapture = Shortcut,
            OnPointerMove = Observe,
            OnPointerDownCapture = e =>
            {
                if (slash != null && Find("SlashMenu")?.IsInclusiveAncestorOf(e.Target!) != true) CloseSlash();
                HideTooltip();
                if (property != null && Find("PropertyInput")?.IsInclusiveAncestorOf(e.Target!) != true &&
                    !FinishProperty()) Handled(e);
            },
            OnPointerDown = e =>
            {
                Observe(e);
                if (panel != null && Find(panel)?.IsInclusiveAncestorOf(e.Target!) != true) Dismiss();
            },
            OnPointerUp = _ => toolDown = false,
            Children = { Header() }
        };
        if (!Model.SourceMode) root.Children.Add(Toolbar());
        if (Model.HasFileWarning) root.Children.Add(FileWarning());
        body.Key = "body";
        root.Children.Add(body);
        root.Children.Add(Footer());
        if (panel != null) root.Children.Add(Panel());
        if (slash != null && choices.Length != 0) root.Children.Add(SlashMenu());
        if (tooltip is { } tip)
            root.Children.Add(new Div
            {
                Id = "ToolbarTooltip", Ref = RefFor("ToolbarTooltip"), Class = "toolbar-tooltip",
                Role = Role.Tooltip, Children = { tip.Text }
            });
        return root;
    }

    private void Observe(PointerEvent e) => tracePointer?.Count(e.Target == Surface.Element);

    private void Shortcut(KeyEvent e)
    {
        HideTooltip();
        if (Model.Busy || Composing || Model.Editor.Composition != null || e.IsComposing) return;
        if (SlashKey(e)) { Handled(e); return; }
        if (PropertyKey(e)) return;
        if (toolDown && e.PhysicalKey == PhysicalKey.Escape)
        {
            cancelled = true;
            toolDown = false;
            Handled(e);
        }
        else if (panel != null) PanelKey(e);
        else if (e.HasPrimaryModifier && e.PhysicalKey is PhysicalKey.KeyN or PhysicalKey.KeyO or PhysicalKey.KeyW &&
            !e.Modifiers.HasFlag(KeyModifiers.Shift) && !e.Modifiers.HasFlag(KeyModifiers.AltGraph))
        {
            Handled(e);
            if (e.PhysicalKey == PhysicalKey.KeyN) Model.New();
            else if (e.PhysicalKey == PhysicalKey.KeyO) Model.Open();
            else Window.Close();
        }
        else if (e.HasPrimaryModifier && e.PhysicalKey == PhysicalKey.Slash && !e.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            Handled(e);
            SwitchMode(!Model.SourceMode);
        }
        else SearchKey(e);
    }

    private (float Y, float Offset)? drag;
    private Node ScrollBar()
    {
        float view = Surface.Bounds.Height, max = Surface.ScrollMaximum;
        float height = Math.Max(24, view * view / (view + max));
        float range = Math.Max(1, view - height);
        float top = range * Surface.ScrollOffset / max;
        var thumb = new Div
        {
            Id = "Thumb", Class = "thumb", AriaLabel = "문서 스크롤",
            Style = FormattableString.Invariant($"top:{top}px;height:{height}px;"),
            OnPointerDown = e =>
            {
                drag = (e.Position.Y, Surface.ScrollOffset);
                e.CurrentTarget!.SetPointerCapture(e.PointerId);
                Handled(e);
            },
            OnPointerMove = e =>
            {
                if (drag is { } from) Surface.ScrollOffset = from.Offset + (e.Position.Y - from.Y) * max / range;
            },
            OnPointerUp = e => { drag = null; e.CurrentTarget!.ReleasePointerCapture(e.PointerId); },
            OnPointerCancel = _ => drag = null
        };
        return new Div
        {
            Id = "DocumentScroll", Class = "track", Key = "scroll", Children = { thumb },
            OnPointerDown = e =>
            {
                Surface.ScrollOffset += e.Position.Y < Surface.Bounds.Top + top ? -view : view;
                e.PreventDefault();
            },
            OnWheel = e => { Surface.ScrollOffset += e.DeltaY; e.PreventDefault(); }
        };
    }
}
