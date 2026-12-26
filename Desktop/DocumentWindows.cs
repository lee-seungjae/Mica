namespace Oonmo;

// 창 목록과 파일의 소유권은 UI 스레드에서만 확인한다. 파일을 읽거나 저장하는 동안의 경로도 포함한다.
internal sealed class DocumentWindows(Func<RemoteImageSource> images, string? recoveryFolder, bool trace = false,
    WindowSettings? settings = null)
{
    private readonly List<MainWindow> windows = [];
    private readonly Queue<string[]> waiting = [];
    private bool ready;
    internal SelectionClipboard Clipboard { get; } = new();

    internal MainWindow First(string[] paths)
    {
        var first = Create(true);
        settings?.Restore(first.Window);
        first.Window.Opened += async _ =>
        {
            // 복구한 문서를 명령줄 파일로 교체하지 않는다. 복구를 미뤘다면 첫 빈 창을 그대로 쓴다.
            await first.Startup;
            ready = true;
            if (paths.Length != 0) Request(paths);
            while (waiting.TryDequeue(out var request)) Request(request);
        };
        return first;
    }

    private MainWindow Create(bool first = false) =>
        new(images(), recoveryFolder, trace, this) { CheckRecovery = first };

    internal void Register(MainWindow view)
    {
        windows.Add(view);
        var save = settings?.Track(view.Window);
        view.Window.Closed += _ =>
        {
            windows.Remove(view);
            if (windows.Count == 0) save?.Invoke();
        };
    }

    internal void SyncRemoteImages(bool enabled)
    {
        foreach (var view in windows) view.Model.ApplyRemoteImages(enabled);
    }

    internal MainWindow New(MainWindowViewModel? sender = null)
    {
        // 새 창은 생성자에서 바로 등록되므로 먼저 명령을 보낸 창을 찾는다.
        var source = windows.FirstOrDefault(w => w.Model == sender)
            ?? windows.LastOrDefault(w => w.Window.IsActive)
            ?? windows.LastOrDefault(w => w.Window.WindowState != WindowState.Minimized)
            ?? windows.LastOrDefault();
        var view = Create();
        if (source != null) DocumentWindowLayout.PlaceNext(source.Window, view.Window);
        view.Window.Show();
        return view;
    }

    internal MainWindow? Find(string path) => windows.FirstOrDefault(w => w.Model.OwnsPath(path));

    private static void Activate(MainWindow view)
    {
        var window = view.Window;
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        // 사용자가 확인 중인 대화상자가 있다면 그 창에 먼저 돌아간다.
        while (window.OwnedWindows.LastOrDefault(w => w.IsModal && w.IsVisible) is { } dialog) window = dialog;
        window.BringToFront();
        window.Activate();
    }

    internal void Request(string[] paths)
    {
        if (!ready) { waiting.Enqueue(paths); return; }
        if (paths.Length == 0) { New(); return; }
        foreach (string path in paths) Route(DocumentFile.Local(path));
    }

    // 열기 대화상자를 띄운 창이 비어 있으면 그 창의 진행 중인 명령에서 파일을 직접 읽는다.
    internal bool Route(DocumentFile target, MainWindowViewModel? sender = null)
    {
        if (target.LocalPath is { } path && Find(path) is { } opened)
        {
            target.Dispose();
            Activate(opened);
            return true;
        }
        if (sender?.UntitledAndEmpty == true) return false;
        var empty = sender == null ? windows.LastOrDefault(w =>
            !w.Model.Busy && !w.Window.IsModalBlocked && w.Model.UntitledAndEmpty) : null;
        var view = empty ?? New(sender);
        view.Model.OpenFile(target);
        Activate(view);
        return true;
    }
}
