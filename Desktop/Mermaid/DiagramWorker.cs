using System.Text;
using System.Text.Json;
using AwAUI.Desktop;
using AwAUI.Imaging;
using AwAUI.WebView;
using AwAUI.WebView.Desktop;

namespace Oonmo;

internal readonly record struct DiagramRequest(string Source, bool Dark);
internal sealed record DiagramResult(byte[]? Png, string? Error = null)
{
    public static DiagramResult Failure(string message) => new(null, message);
}

// UI 프로세스는 HTML을 열지 않는다. 파이프에는 한 줄짜리 JSON 요청과 길이가 붙은 PNG 또는 오류만 흐른다.
internal static class DiagramWorker
{
    internal const string Argument = "--mermaid-worker";
    internal const int Width = 1420, MaxHeight = 8192, MaxBytes = 32 * 1024 * 1024;
    private static readonly string DirectoryPath = Path.Combine(AppContext.BaseDirectory, "Mermaid", "Web");
    private static readonly Uri Page = new("oonmo://mermaid/index.html");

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

        if (!File.Exists(Path.Combine(DirectoryPath, "index.html")) ||
            !File.Exists(Path.Combine(DirectoryPath, "mermaid.min.js")) ||
            !File.Exists(Path.Combine(DirectoryPath, "render.js")))
        {
            Send(DiagramResult.Failure("Mermaid 파일이 없습니다. oonmo를 다시 설치해 주세요."));
            return;
        }

        // 워커의 주 스레드에서만 창과 WebView를 다룬다. 파이프 대기 중에도 이벤트 루프는 계속 돈다.
        var platform = DesktopPlatform.Create();
        SynchronizationContext.SetSynchronizationContext(new UiContext(platform.Dispatcher));
        using var window = platform.CreateWindow(new WindowOptions
        {
            Title = "oonmo Mermaid", Size = new(4, 4), Decorations = WindowDecorations.None,
            ShowInTaskbar = false, CanActivate = false, ShowActivated = false
        });
        platform.Dispatcher.Post(async () =>
        {
            try { await Serve(window, input, Send); }
            catch (WebViewInitializationException) { Send(DiagramResult.Failure(InstallationHint)); }
            catch (Exception ex)
            {
                // 상위 프로세스에서 연결 종료를 감지하고 한 번만 다시 시도한다.
                Console.Error.WriteLine(ex.GetType().Name);
                Environment.ExitCode = 1;
            }
            finally { platform.Exit(); }
        });
        platform.Run();
    }

    private static async Task Serve(WindowImpl window, StreamReader input, Action<DiagramResult> send)
    {
        var options = new WebViewCreationOptions
        {
            ProfileDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Oonmo", "WebView2"),
            IsIncognito = true, InjectBridgeScript = false,
            CustomSchemes = { new(Page.Scheme, allowCors: false, allowFetch: false) }
        };
        using var events = new WebViewController(options);
        var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        events.NavigationStarting += e => e.Cancel = !e.IsMainFrame || e.Uri != Page;
        events.NavigationCompleted += e => loaded.TrySetResult(e.IsSuccess);
        events.NewWindowRequested += e => e.Handled = true;
        events.PermissionRequested += e => e.Decision = WebPermissionDecision.Deny;
        events.DownloadRequested += e => e.Cancel = true;
        events.ScriptDialogRequested += e => e.Handled = true;

        var backend = DesktopWebView.CreateBackend();
        using var web = await backend.CreateInstanceAsync(window, options, events, default);
        web.RegisterResourceHandler(Page.Scheme, new StaticFolderResourceHandler(DirectoryPath));
        var manager = window.GetFeature<NativeViewHostManager>() ?? throw new PlatformNotSupportedException();
        using var slot = manager.Attach(web.NativeHandle);
        var view = new DiagramView(web, slot, window.RenderScale);
        view.Resize(256);
        web.Navigate(Page);
        if (!await loaded.Task) throw new InvalidDataException();
        await view.AdjustScale();

        while (await Task.Run(input.ReadLine) is { Length: > 0 } line)
        {
            var request = JsonSerializer.Deserialize<DiagramRequest>(line);
            send(await view.Render(request));
        }
    }

    // 표시하지 않는 부모 창에 네이티브 뷰만 배치한다. 편집기의 크기나 모니터 배율과 무관하게 캡처한다.
    private sealed class DiagramView(WebViewInstance web, NativeViewSlot slot, double scale)
    {
        internal void Resize(int height)
        {
            var bounds = new Rect(0, 0, (float)(Width / scale), (float)(height / scale));
            slot.UpdateLayout(new NativeViewLayout(bounds, bounds, default, 0, true, scale));
        }

        private async Task<T> Evaluate<T>(string script)
        {
            var result = await web.EvaluateScriptAsync(script, default);
            if (!result.Succeeded || result.JsonResult == null) throw new InvalidDataException(result.ErrorMessage);
            return JsonSerializer.Deserialize<T>(result.JsonResult) ?? throw new InvalidDataException();
        }

        internal async Task AdjustScale()
        {
            // 호스트의 논리 좌표와 브라우저의 CSS 배율은 서로 다를 수 있다.
            double ratio = await Evaluate<double>("window.devicePixelRatio");
            if (ratio != 1) web.SetZoomFactor(1 / ratio);
        }

        internal async Task<DiagramResult> Render(DiagramRequest request)
        {
            if (request.Source.Length > 50000) return DiagramResult.Failure("원문은 50,000자까지 렌더링할 수 있습니다.");
            // HTML 문자열이나 파일 경로에 원문을 넣지 않는다.
            var args = JsonSerializer.Serialize(request.Source);
            await Evaluate<bool>($"window.startDiagram({args}, {(request.Dark ? "true" : "false")}); true");
            string result;
            while ((result = await Evaluate<string>("window.diagramResult || ''")).Length == 0)
                await Task.Delay(8);
            using var response = JsonDocument.Parse(result);
            if (response.RootElement.TryGetProperty("error", out var error))
                return DiagramResult.Failure(error.GetString() ?? "도표를 확인해 주세요.");
            int height = response.RootElement.GetProperty("height").GetInt32();
            if (height is < 1 or > MaxHeight) return DiagramResult.Failure("도표가 너무 큽니다.");
            var png = await Capture(height);
            return png.Length is > 0 and <= MaxBytes ? new(png) : DiagramResult.Failure("그림 크기 제한을 초과했습니다.");
        }

        private async Task<byte[]> Capture(int height)
        {
            Resize(height);
            // WebKit은 뷰의 크기를 다음 이벤트 루프에서 반영할 수 있다.
            for (int attempt = 0; attempt < 30; attempt++)
            {
                await Task.Delay(16);
                using var frame = await web.CaptureSnapshotAsync(default);
                if (frame == null || frame.Width < Width || frame.Height < height ||
                    frame.Width > Width + 4 || frame.Height > height + 4) continue;
                if (frame.Width == Width && frame.Height == height) return PngCodec.Encode(frame);

                // 배율을 정수 픽셀로 반올림하면서 생긴 오른쪽·아래 여백만 잘라낸다.
                using var cropped = Bitmap.Wrap(frame.Address, new(Width, height), frame.RowBytes, frame.Format);
                return PngCodec.Encode(cropped);
            }
            throw new InvalidDataException("WebView 캡처 크기가 도표와 맞지 않습니다.");
        }
    }
}
