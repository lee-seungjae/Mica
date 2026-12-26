using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;
using System.Text.Json;

namespace Oonmo;

// 창을 만드는 프로세스만 잠금을 소유한다. 다른 실행은 자기 작업 폴더에서 해석한 절대 경로만 전달한다.
internal sealed class SingleInstance(string name) : IDisposable
{
    private const int MaxBytes = 1024 * 1024;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private readonly Mutex mutex = new(false, name, new NamedWaitHandleOptions
    {
        CurrentUserOnly = true, CurrentSessionOnly = OperatingSystem.IsWindows()
    });
    private readonly CancellationTokenSource stop = new();
    private bool owner;
    private Task? listener;

    internal static string PipeName
    {
        get
        {
            string key = Environment.UserName + "\n" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows()) key += "\n" + System.Diagnostics.Process.GetCurrentProcess().SessionId;
            // macOS는 임시 폴더를 포함한 소켓 경로 길이가 제한되므로 해시 앞 12자리만 쓴다.
            return "Oonmo-" + LocalDocument.Version(Encoding.UTF8.GetBytes(key))[..12];
        }
    }

    internal bool TryAcquire()
    {
        try { owner = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { owner = true; }
        return owner;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);

    internal async Task Send(string[] paths)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(paths);
        if (data.Length > MaxBytes) throw new InvalidDataException("파일 목록이 너무 깁니다.");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, Options);
        await client.ConnectAsync(token);
        // 사용자가 시작한 두 번째 프로세스의 전경 전환 권한을 기존 앱에만 넘긴다.
        if (OperatingSystem.IsWindows() && GetNamedPipeServerProcessId(client.SafePipeHandle, out uint id))
            AllowSetForegroundWindow(id);
        var size = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
        await client.WriteAsync(size, token);
        await client.WriteAsync(data, token);
        var reply = new byte[1];
        await client.ReadExactlyAsync(reply, token);
        if (reply[0] != 1) throw new IOException("기존 창에서 요청을 받지 못했습니다.");
    }

    internal void Listen(Action<string[]> receive)
    {
        var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);
        listener = Task.Run(async () =>
        {
            using (pipe)
            while (!stop.IsCancellationRequested)
            {
                bool connected = false;
                try
                {
                    await pipe.WaitForConnectionAsync(stop.Token);
                    connected = true;
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    var token = timeout.Token;
                    var size = new byte[4];
                    await pipe.ReadExactlyAsync(size, token);
                    int length = BinaryPrimitives.ReadInt32LittleEndian(size);
                    if (length is <= 0 or > MaxBytes) continue;
                    var data = new byte[length];
                    await pipe.ReadExactlyAsync(data, token);
                    var paths = JsonSerializer.Deserialize<string[]>(data);
                    if (paths == null || paths.Any(p => string.IsNullOrEmpty(p) || p.Contains('\0') ||
                        !Path.IsPathFullyQualified(p) || Path.GetFullPath(p) != p)) continue;
                    receive(paths);
                    await pipe.WriteAsync(new byte[] { 1 }, token);
                    // Windows에서는 서버가 먼저 연결을 끊으면 아직 읽히지 않은 응답이 버려진다.
                    _ = await pipe.ReadAsync(size.AsMemory(0, 1), token);
                }
                catch (Exception e) when (e is IOException or JsonException or OperationCanceledException
                    or ArgumentException or UnauthorizedAccessException or NotSupportedException)
                {
                    // 중간에 닫힌 연결이나 잘못된 요청은 다음 실행에 영향을 주지 않는다.
                }
                finally
                {
                    if (connected) pipe.Disconnect();
                }
            }
        });
    }

    public void Dispose()
    {
        stop.Cancel();
        try { listener?.GetAwaiter().GetResult(); }
        finally
        {
            if (owner) mutex.ReleaseMutex();
            mutex.Dispose();
            stop.Dispose();
        }
    }
}
