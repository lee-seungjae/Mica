using System.IO.Compression;
using System.Text.Json;

namespace Oonmo;

internal sealed record RecoveryHeader(int Version, string Name, string? OriginalPath, bool Bom, int Anchor, int Caret);
internal sealed record RecoveryPoint(RecoveryHeader Header, Document Document);
internal sealed record RecoveryItem(string Path, string Name, string Details, DateTime Modified);

// 창마다 다른 파일을 사용한다. 프로세스가 사라지면 운영체제가 잠금을 해제하므로
// 다른 창에서 아직 편집 중인 문서만 다음 실행의 복구 목록에서 빠진다.
internal sealed class RecoveryFile : IDisposable
{
    private readonly Lock gate = new();
    private FileStream? lease;
    internal string Path { get; }

    internal RecoveryFile(string path)
    {
        Path = path;
        lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
            1, FileOptions.DeleteOnClose);
    }

    private static RecoveryHeader Header(ZipArchive zip)
    {
        var entry = zip.GetEntry("header.json") ?? throw new InvalidDataException();
        using var stream = entry.Open();
        var header = JsonSerializer.Deserialize<RecoveryHeader>(stream);
        if (header is not { Version: 1 or 2 or 3, Name.Length: > 0 }) throw new InvalidDataException();
        return header;
    }

    internal RecoveryItem Describe()
    {
        using var zip = ZipFile.OpenRead(Path);
        var header = Header(zip);
        var time = File.GetLastWriteTime(Path);
        return new(Path, header.Name, $"{time:yyyy-MM-dd HH:mm:ss}   {header.OriginalPath ?? "새 문서"}", time);
    }

    internal RecoveryPoint Read()
    {
        using var zip = ZipFile.OpenRead(Path);
        var header = Header(zip);
        var document = RecoveryFormat.Read(zip, header.Version);
        if ((uint)header.Anchor > document.Text.Length || (uint)header.Caret > document.Text.Length)
            throw new InvalidDataException("복구본의 선택 위치가 문서 밖입니다.");
        return new(header, document);
    }

    internal void Write(RecoveryPoint point)
    {
        AtomicFile.Write(Path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
            using (var header = zip.CreateEntry("header.json").Open()) JsonSerializer.Serialize(header, point.Header with { Version = 3 });
            RecoveryFormat.Write(zip, point.Document);
        }, tmp =>
        {
            // 백그라운드 기록이 끝나기 전에 저장하거나 버린 문서를 되살리지 않는다.
            lock (gate)
            {
                if (lease != null) File.Move(tmp, Path, overwrite: true);
            }
        });
    }

    internal void Discard()
    {
        lock (gate)
        {
            try { File.Delete(Path); }
            finally { Dispose(); }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            lease?.Dispose();
            lease = null;
        }
    }
}

internal sealed class RecoveryStore : IDisposable
{
    private CancellationTokenSource? delay;
    private readonly string folder;
    private readonly Action<string?> warning;
    private RecoveryFile? active;
    private RecoveryPoint? pending;
    private Document? observed;
    private bool writing;
    private bool writeFailed;

    internal static string UserFolder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "Oonmo", "Recovery");

    internal RecoveryStore(string folder, Action<string?> warning)
    {
        this.folder = folder;
        this.warning = warning;
    }

    internal async Task<List<RecoveryItem>> Find()
    {
        bool unreadable = false;
        var items = await Task.Run(() =>
        {
            var result = new List<RecoveryItem>();
            if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder)) return result;
            foreach (var path in Directory.EnumerateFiles(folder, "*.draft"))
            {
                RecoveryFile candidate;
                try { candidate = new(path); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { unreadable = true; continue; }
                using (candidate)
                {
                    try { result.Add(candidate.Describe()); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
                    {
                        unreadable = true;
                    }
                }
            }
            return result.OrderByDescending(item => item.Modified).ToList();
        });
        if (unreadable) warning("읽을 수 없는 복구 파일이 있습니다. 원본은 보관했습니다.");
        return items;
    }

    internal async Task<RecoveryPoint> Open(RecoveryItem item)
    {
        var candidate = new RecoveryFile(item.Path);
        try
        {
            var point = await Task.Run(candidate.Read);
            active = candidate;
            observed = point.Document;
            return point;
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    internal void Track(Editor editor, bool dirty, string name, string? path, bool bom)
    {
        if (editor.Composition != null || ReferenceEquals(observed, editor.Doc)) return;
        if (!dirty) { Clear(); return; }
        observed = editor.Doc;
        pending = new(new(3, name, path, bom, editor.Anchor, editor.Caret), editor.Doc);
        // 계속 입력하는 동안에도 첫 변경에서 2초가 지나면 기록한다.
        Schedule();
    }

    private async void Schedule()
    {
        if (delay != null || writing) return;
        using var wait = new CancellationTokenSource();
        delay = wait;
        try { await Task.Delay(TimeSpan.FromSeconds(2), wait.Token); }
        catch (OperationCanceledException) { return; }
        finally { if (delay == wait) delay = null; }
        await Flush();
    }

    private void StopWaiting()
    {
        delay?.Cancel();
        delay = null;
    }

    internal async Task Flush()
    {
        if (writing) return;
        StopWaiting();
        if (pending == null) return;
        var point = pending;
        pending = null;
        writing = true;
        var file = active;
        try
        {
            if (file == null)
            {
                if (!Path.IsPathFullyQualified(folder)) throw new IOException();
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
                else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                file = active = new RecoveryFile(Path.Combine(folder, $"{Guid.NewGuid():N}.draft"));
            }
            await Task.Run(() => file.Write(point));
            if (file == active) ClearWriteWarning();
        }
        catch (Exception)
        {
            if (active == file && observed != null)
            {
                writeFailed = true;
                warning("복구본을 기록하지 못했습니다. 문서를 직접 저장해 주세요.");
                pending ??= point;
            }
        }
        finally
        {
            writing = false;
            if (pending != null) Schedule();
        }
    }

    private void ClearWriteWarning()
    {
        if (!writeFailed) return;
        writeFailed = false;
        warning(null);
    }

    internal void Clear()
    {
        StopWaiting();
        ClearWriteWarning();
        pending = null;
        observed = null;
        var previous = active;
        active = null;
        try { previous?.Discard(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warning("이전 복구 파일을 지우지 못했습니다.");
        }
    }

    public void Dispose()
    {
        StopWaiting();
        observed = null;
        pending = null;
        active?.Dispose();
        active = null;
    }
}
