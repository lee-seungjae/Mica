using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Mica;

internal readonly record struct DiagramRequest(string Source, bool Dark);
internal sealed record DiagramResult(byte[]? Png, string? Error = null)
{
    public static DiagramResult Failure(string message) => new(null, message);
}

// UI 프로세스는 HTML을 열지 않는다. 파이프에는 한 줄짜리 JSON 요청과 길이가 붙은 PNG 또는 오류만 흐른다.
internal abstract class DiagramWorker : IDisposable
{
    internal const string Argument = "--mermaid-worker";
    internal const int Width = 1420, MaxHeight = 8192, MaxBytes = 32 * 1024 * 1024;
    protected static readonly string Page = Path.Combine(AppContext.BaseDirectory, "Mermaid", "Web", "index.html");
    protected abstract void Pump();
    protected abstract string Evaluate(string script);
    protected abstract byte[] Capture(int height);
    public abstract void Dispose();

    protected void Wait(Func<bool> ready, int delay = 1)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            Pump();
            if (ready()) return;
            if (sw.Elapsed.TotalSeconds > 10) throw new TimeoutException();
            Thread.Sleep(delay);
        }
    }

    private DiagramResult Render(DiagramRequest request)
    {
        if (request.Source.Length > 50000) return DiagramResult.Failure("원문은 50,000자까지 렌더링할 수 있습니다.");
        // HTML 문자열이나 파일 경로에 원문을 넣지 않는다.
        var args = JsonSerializer.Serialize(request.Source);
        Evaluate($"window.startDiagram({args}, {(request.Dark ? "true" : "false")}); 'ok'");
        string result = "";
        Wait(() => (result = Evaluate("window.diagramResult || ''")).Length != 0, 8);
        using var response = JsonDocument.Parse(result);
        if (response.RootElement.TryGetProperty("error", out var error))
            return DiagramResult.Failure(error.GetString() ?? "도표를 확인해 주세요.");
        int height = response.RootElement.GetProperty("height").GetInt32();
        if (height is < 1 or > MaxHeight) return DiagramResult.Failure("도표가 너무 큽니다.");
        var png = Capture(height);
        return png.Length is > 0 and <= MaxBytes ? new(png) : DiagramResult.Failure("그림 크기 제한을 초과했습니다.");
    }

    private static DiagramWorker Open()
    {
        if (OperatingSystem.IsLinux()) return new GtkDiagramWorker();
        if (OperatingSystem.IsMacOS()) return new MacDiagramWorker();
#if WEBVIEW2
        if (OperatingSystem.IsWindows()) return new WindowsDiagramWorker();
#endif
        throw new PlatformNotSupportedException();
    }

    internal static string InstallationHint => OperatingSystem.IsLinux()
        ? "WebKitGTK 4.1을 확인해 주세요. Debian·Ubuntu에서는 libwebkit2gtk-4.1-0을 설치하세요."
        : OperatingSystem.IsWindows() ? "Microsoft Edge WebView2 런타임을 설치하거나 업데이트하세요."
        : "macOS의 WebKit을 확인하고 운영체제를 업데이트하세요.";

    internal static void Run()
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new BinaryWriter(Console.OpenStandardOutput());
        void Send(DiagramResult result)
        {
            byte[] payload = result.Png ?? Encoding.UTF8.GetBytes(result.Error!);
            output.Write(result.Png == null ? -payload.Length : payload.Length);
            output.Write(payload);
            output.Flush();
        }

        DiagramWorker? worker = null;
        try
        {
            while (true)
            {
                var pending = Task.Run(input.ReadLine);
                while (!pending.Wait(16)) worker?.Pump();
                if (pending.Result is not { Length: > 0 } line) return;
                var request = JsonSerializer.Deserialize<DiagramRequest>(line);
                if (!File.Exists(Page) || !File.Exists(Path.Combine(Path.GetDirectoryName(Page)!, "mermaid.min.js")))
                {
                    Send(DiagramResult.Failure("Mermaid 파일이 없습니다. Mica를 다시 설치하세요."));
                    return;
                }
                if (worker == null)
                {
                    try { worker = Open(); }
                    catch (Exception ex)
                    {
                        Console.Error.WriteLine(ex.GetType().Name);
                        Send(DiagramResult.Failure(InstallationHint));
                        return;
                    }
                }
                Send(worker.Render(request));
            }
        }
        catch (Exception ex)
        {
            // 상위 프로세스에서 연결 종료를 감지하고 한 번만 다시 시도한다.
            Console.Error.WriteLine(ex.GetType().Name);
            Environment.ExitCode = 1;
        }
        finally { worker?.Dispose(); }
    }
}
