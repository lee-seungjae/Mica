namespace Oonmo;

// 파일 감시 이벤트는 합쳐서 처리한다. 감시를 지원하지 않는 폴더에서도 창 활성화와 저장 시 다시 검사한다.
internal sealed class DocumentMonitor : IDisposable
{
    private readonly SynchronizationContext ui = SynchronizationContext.Current
        ?? throw new InvalidOperationException("파일 감시에는 UI 스레드가 필요합니다.");
    private readonly FileSystemWatcher? watcher;
    private CancellationTokenSource? pending;
    private readonly string path;
    private readonly Action<string?, bool> report;
    private bool disposed;

    internal DocumentMonitor(string path, Action<string?, bool> report)
    {
        this.path = path;
        this.report = report;
        try
        {
            watcher = new(Path.GetDirectoryName(path)!, Path.GetFileName(path));
            watcher.Changed += OnChange;
            watcher.Created += OnChange;
            watcher.Deleted += OnChange;
            watcher.Renamed += OnChange;
            watcher.Error += OnChange;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            watcher?.Dispose();
            watcher = null;
        }
        Schedule();
    }

    private void OnChange(object sender, EventArgs e) => ui.Post(_ => Schedule(), null);

    internal async void Schedule()
    {
        if (disposed) return;
        pending?.Cancel();
        using var check = new CancellationTokenSource();
        pending = check;
        try
        {
            await Task.Delay(300, check.Token);
            string? version = await Task.Run(() => LocalDocument.VersionAt(path), check.Token);
            if (!check.IsCancellationRequested) report(version, false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!check.IsCancellationRequested) report(null, true);
        }
        finally { if (pending == check) pending = null; }
    }

    public void Dispose()
    {
        disposed = true;
        pending?.Cancel();
        watcher?.Dispose();
    }
}
