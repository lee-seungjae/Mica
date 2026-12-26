using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Runtime.InteropServices;

namespace Oonmo;

internal interface IDiagramRenderer : IDisposable
{
    Task<DiagramResult> GetAsync(DiagramRequest request, bool preview, CancellationToken token);
}

internal sealed class DiagramRenderer : IDiagramRenderer
{
    private sealed record Job(DiagramRequest Request, CancellationToken Token)
    {
        internal readonly TaskCompletionSource<DiagramResult> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly LinkedList<Job> pending = [];
    private readonly SemaphoreSlim signal = new(0);
    private readonly CancellationTokenSource lifetime = new();
    private readonly DiagramCache cache;
    private readonly TimeSpan idle;
    private readonly TimeSpan timeout;
    private Task? loop;
    private Process? worker;
    internal int Starts { get; private set; }
    internal Task Stopped => loop ?? Task.CompletedTask;

    internal DiagramRenderer(string? directory = null, TimeSpan? idle = null, TimeSpan? timeout = null)
    {
        cache = new DiagramCache(directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Oonmo", "Mermaid"));
        this.idle = idle ?? TimeSpan.FromSeconds(30);
        this.timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public Task<DiagramResult> GetAsync(DiagramRequest request, bool preview, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(request.Source))
            return Task.FromResult(DiagramResult.Failure("빈 Mermaid 블록"));
        if (request.Source.Length > 50000)
            return Task.FromResult(DiagramResult.Failure("원문은 50,000자까지 렌더링할 수 있습니다."));
        var job = new Job(request, token);
        lock (pending)
        {
            if (lifetime.IsCancellationRequested) return Task.FromCanceled<DiagramResult>(lifetime.Token);
            if (preview) pending.AddFirst(job);
            else pending.AddLast(job);
            loop ??= Task.Run(ConsumeAsync);
            signal.Release();
        }
        return job.Completion.Task;
    }

    private async Task ConsumeAsync()
    {
        // 파이프와 프로세스의 소유자는 이 루프 하나다. 캐시를 읽을 때도 UI 스레드를 막지 않는다.
        var token = lifetime.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!await signal.WaitAsync(worker == null ? Timeout.InfiniteTimeSpan : idle, token))
                {
                    StopWorker();
                    continue;
                }
                Job job;
                lock (pending)
                {
                    job = pending.First!.Value;
                    pending.RemoveFirst();
                }
                if (job.Token.IsCancellationRequested)
                {
                    job.Completion.TrySetCanceled();
                    continue;
                }
                try
                {
                    var key = cache.Key(job.Request);
                    if (cache.Read(key) is { } png) job.Completion.TrySetResult(new(png));
                    else
                    {
                        var result = await RenderAsync(job.Request);
                        if (result.Png != null) cache.Save(key, result.Png);
                        job.Completion.TrySetResult(result);
                    }
                }
                catch (Exception)
                {
                    StopWorker(true);
                    job.Completion.TrySetResult(DiagramResult.Failure("도표를 표시할 수 없습니다. 다시 시도해 주세요."));
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            StopWorker();
            lock (pending)
            {
                foreach (var job in pending) job.Completion.TrySetCanceled();
                pending.Clear();
            }
        }
    }

    private static Process Start()
    {
        var path = System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly
            ? Environment.ProcessPath!
            : Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Oonmo.exe" : "Oonmo");
        var config = new ProcessStartInfo(path)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            config.ArgumentList.Add(typeof(Program).Assembly.Location);
        // 숨긴 GTK 창은 뷰 크기가 0이 된다. X11 또는 XWayland가 있으면 워커만 X11을 쓰고
        // GTK가 글꼴 크기를 배율마다 다르게 반올림하지 않도록 프로세스 시작 전에 고정한다.
        if (OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            !string.Equals(Environment.GetEnvironmentVariable("AWAUI_LINUX_BACKEND"), "wayland", StringComparison.OrdinalIgnoreCase))
        {
            config.Environment["AWAUI_LINUX_BACKEND"] = "x11";
            config.Environment["GDK_SCALE"] = "1";
        }
        config.ArgumentList.Add(DiagramWorker.Argument);
        return Process.Start(config)!;
    }

    private async Task<DiagramResult> RenderAsync(DiagramRequest request)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (lifetime.IsCancellationRequested) throw new OperationCanceledException();
            try
            {
                if (worker?.HasExited == true) StopWorker();
                if (worker == null)
                {
                    worker = Start();
                    Starts++;
                }
                return await ExchangeAsync(worker, request).WaitAsync(timeout, lifetime.Token);
            }
            catch (TimeoutException)
            {
                StopWorker(true);
                return DiagramResult.Failure("렌더링 시간이 초과되었습니다. 도표를 줄이거나 다시 시도하세요.");
            }
            catch (Exception) when (!lifetime.IsCancellationRequested)
            {
                StopWorker(true);
            }
        }
        return DiagramResult.Failure("렌더러 연결 실패. " + DiagramWorker.InstallationHint);
    }

    private static async Task<DiagramResult> ExchangeAsync(Process process, DiagramRequest request)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n");
        await process.StandardInput.BaseStream.WriteAsync(bytes);
        await process.StandardInput.BaseStream.FlushAsync();
        var pipe = process.StandardOutput.BaseStream;
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is 0 or < -8192 or > DiagramWorker.MaxBytes) throw new InvalidDataException();
        var data = new byte[Math.Abs(size)];
        await pipe.ReadExactlyAsync(data);
        if (size < 0) return DiagramResult.Failure(Encoding.UTF8.GetString(data));
        if (!DiagramCache.IsPng(data)) throw new InvalidDataException();
        return new(data);
    }

    private void StopWorker(bool abort = false)
    {
        if (worker is not { } process) return;
        worker = null;
        using (process)
        {
            try
            {
                if (!abort)
                {
                    process.StandardInput.Close();
                    if (process.WaitForExit(1200)) return;
                }
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                process.WaitForExit(1000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
        }
    }

    public void Dispose()
    {
        lock (pending) lifetime.Cancel();
    }
}

internal sealed class DiagramCache(string directory)
{
    // 이미지 규격이나 렌더링 설정을 바꿀 때 버전도 올린다.
    public string Key(DiagramRequest request)
    {
        var raw = $"mermaid-12.4.1-v2|{RuntimeInformation.RuntimeIdentifier}|{DiagramWorker.Width}|{request.Dark}|{request.Source}";
        return Path.Combine(directory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))) + ".cache");
    }

    internal static bool IsPng(ReadOnlySpan<byte> data) =>
        data.Length >= 33 && data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) &&
        BinaryPrimitives.ReadInt32BigEndian(data[16..]) is > 0 and <= DiagramWorker.Width * 2 &&
        BinaryPrimitives.ReadInt32BigEndian(data[20..]) is > 0 and <= DiagramWorker.MaxHeight * 2;

    public byte[]? Read(string key)
    {
        try
        {
            var info = new FileInfo(key);
            if (!info.Exists) return null;
            if (info.Length is > 32 and <= DiagramWorker.MaxBytes + 32)
            {
                var bytes = File.ReadAllBytes(key);
                if (bytes.Length > 32 && IsPng(bytes.AsSpan(32)) &&
                    SHA256.HashData(bytes.AsSpan(32)).AsSpan().SequenceEqual(bytes.AsSpan(0, 32)))
                    return bytes[32..];
            }
            info.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    public void Save(string key, byte[] data)
    {
        var temp = key + "." + Guid.NewGuid().ToString("N");
        try
        {
            var dir = Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(SHA256.HashData(data));
                stream.Write(data);
            }
            File.Move(temp, key, true);
            long total = 0;
            foreach (var file in dir.EnumerateFiles("*.cache").OrderByDescending(f => f.LastWriteTimeUtc))
                if ((total += file.Length) > 128L * 1024 * 1024) file.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 캐시를 쓸 수 없는 환경에서도 현재 결과는 그대로 보여 준다.
            try { File.Delete(temp); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
