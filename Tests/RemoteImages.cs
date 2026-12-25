using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mica;
using SkiaSharp;
using static Checks;

static class RemoteImages
{
    private const string Badge = """
        <svg xmlns="http://www.w3.org/2000/svg" width="101" height="20" role="img">
          <title>build</title><filter id="blur"><feGaussianBlur stdDeviation="16"/></filter>
          <clipPath id="r"><rect width="101" height="20" rx="3"/></clipPath>
          <g clip-path="url(#r)"><path fill="#555" d="M0 0h41v20H0z"/><rect x="41" width="60" height="20" fill="#127669"/></g>
          <g fill="#fff" font-size="11" text-anchor="middle"><text x="21" y="14">build</text><text x="71" y="14">passing</text></g>
        </svg>
        """;

    private sealed class Server(Func<Uri, CancellationToken, Task<HttpResponseMessage>> reply) : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Count);
            return reply(request.RequestUri!, token);
        }
    }

    private static HttpResponseMessage Svg(string body = Badge) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "image/svg+xml") };

    private static async Task Fails(Task task, string message)
    {
        try { await task; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or
            OperationCanceledException or System.Xml.XmlException) { Eq(true, true, message); return; }
        throw new Exception(message);
    }

    public static void Model() => Task.Run(Loading).GetAwaiter().GetResult();

    private static async Task Loading()
    {
        var url = new Uri("https://img.example.com/badge?color=green");
        var server = new Server((uri, _) =>
        {
            var response = uri.AbsolutePath switch
            {
                "/redirect" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("/badge", UriKind.Relative) } },
                "/private" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://192.168.1.5") } },
                "/loop" => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = uri } },
                "/broken" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("손상된 이미지") },
                "/large" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) { Headers = { ContentLength = 16_000_000 } } },
                "/missing" => new HttpResponseMessage(HttpStatusCode.NotFound),
                "/script" => Svg("<svg><script>1</script></svg>"),
                "/xml" => Svg("<!DOCTYPE svg><svg/>"),
                "/embed" => Svg("<svg><image href='file:///other'/></svg>"),
                "/external" => Svg("<svg><rect fill='url(https://other.example/style)'/></svg>"),
                _ => Svg()
            };
            if (uri.AbsolutePath == "/once") response.Headers.CacheControl = new() { NoStore = true };
            return Task.FromResult(response);
        });
        using var source = new RemoteImageSource(handler: server);
        Task<RemoteImageData> Read(string path) => source.Read(new Uri(url, path), default);
        await Fails(source.Read(url, default), "기본 설정에서는 접속하지 않음");
        source.SetEnabled(true);
        foreach (string address in new[] { "file:///tmp/a.png", "ftp://example.org/img", "https://user:pass@example.org",
            "http://127.1", "https://10.2.3.4", "http://169.254.169.254", "https://[::1]", "https://[::ffff:192.168.0.1]",
            "https://[fc00::1]", "http://localhost", "http://printer.local", "http://example.org:8080" })
            await Fails(source.Read(new Uri(address), default), "이미지 주소 제한 " + address);
        Eq(server.Count, 0, "접속 전에 차단");
        Eq(RemoteImageHttp.PublicAddress(IPAddress.Parse("8.8.8.8")), true, "공인 IPv4");
        Eq(RemoteImageHttp.PublicAddress(IPAddress.Parse("2606:4700:4700::1111")), true, "공인 IPv6");
        var data = (await source.Read(url, default)).Bytes;
        using var bitmap = SKBitmap.Decode(data);
        Eq(bitmap.Width, 101, "확장자가 없는 SVG 배지의 실제 너비");
        Eq(bitmap.GetPixel(45, 5), new SKColor(0x12, 0x76, 0x69), "배지 배경색");
        await Read("/badge?color=green#title");
        Eq(server.Count, 1, "같은 이미지의 프래그먼트는 전송하지 않음");
        await Read("/badge?color=blue");
        Eq(server.Count, 2, "쿼리별 캐시 구분");
        await Read("/redirect");
        Eq(server.Count, 4, "상대 주소 리디렉션");
        await Fails(Read("/private"), "사설망 리디렉션 차단");
        Eq(server.Count, 5, "리디렉션 대상에 접속하지 않음");
        await Read("/once");
        await Read("/once");
        Eq(server.Count, 7, "저장 금지 응답은 재사용하지 않음");
        await Fails(Read("/loop"), "무한 리디렉션 중단");
        Eq(server.Count, 12, "이동 횟수 제한");
        foreach (string path in new[] { "/large", "/missing", "/broken", "/script", "/xml", "/embed", "/external" })
            await Fails(Read(path), "이미지 로딩 실패 " + path);
        await Fails(ImageStore.Read(new MemoryStream(new byte[12]), default, 8), "스트림 크기 제한");
        source.SetEnabled(false);
        source.SetEnabled(true);
        await Fails(source.Read(url, default, cachedOnly: true), "설정을 끄면 저장된 이미지도 해제");

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new Server(async (_, token) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        });
        using var shared = new RemoteImageSource(handler: slow);
        shared.SetEnabled(true);
        using var cancel = new CancellationTokenSource();
        var first = shared.Read(url, cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = shared.Read(url, default);
        cancel.Cancel();
        await Fails(first, "미리보기 취소");
        release.SetResult();
        Eq((await second).Length, data.Length, "같은 URL의 남은 본문 요청은 성공");
        Eq(slow.Count, 1, "동일한 이미지 요청 합치기");
    }

    private static void Pump(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            if (ready()) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(8));
        throw new TimeoutException("외부 이미지 표시 대기 시간 초과");
    }

    private static void Click(Control control)
    {
        var root = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, root)!.Value;
        root.MouseMove(point);
        root.MouseDown(point, MouseButton.Left);
        root.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    public static void Window(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        const string url = "https://img.example.org/status?name=mica&color=green#badge";
        const string raw = $"[![상태]({url} \"제목\")](https://example.org/) ![같은 그림]({url})\n\n![오류](https://img.example.org/error)";
        var root = Directory.CreateTempSubdirectory("Mica-Remote-");
        string setting = Path.Combine(root.FullName, "settings", "load-remote-images");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new Server(async (uri, token) =>
        {
            if (uri.AbsolutePath == "/error") return new(HttpStatusCode.NotFound);
            if (uri.AbsolutePath == "/slow")
            {
                started.TrySetResult();
                using var registration = token.Register(() => cancelled.TrySetResult());
                await Task.Delay(Timeout.Infinite, token);
            }
            return Svg();
        });
        var window = new MainWindow(new RemoteImageSource(setting, server));
        var model = window.Model;
        var surface = window.Surface;
        var dialogs = new TestDialogs
        {
            NextOpen = new("외부.md", raw, Path.Combine(root.FullName, "외부.md")),
            NextSave = new("복사.md", "", Path.Combine(root.FullName, "other", "복사.md"))
        };
        model.Dialogs = dialogs;
        window.Show();
        void Wait() => Pump(() => !model.Busy);
        void Draw() { Dispatcher.UIThread.RunJobs(); using (window.CaptureRenderedFrame()) { } }
        try
        {
            model.Open();
            Wait();
            Draw();
            var editor = model.Editor;
            int error = editor.Doc.Text.LastIndexOf('\uFFFC');
            Pump(() => surface.GetTextBounds(error, 1).Height > 62);
            Eq(model.LoadRemoteImages, false, "최초 기본 설정");
            Eq(server.Count, 0, "기본 상태에서 본문 요청 없음");
            editor.Select(0, 1);
            model.Copy(false);
            Wait();
            Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "상태", "꺼진 상태에서 대체 텍스트 복사");
            Eq(server.Count, 0, "복사해도 외부 요청 없음");
            Click(window.RemoteButton);
            Pump(() => window.RemoteButton.Flyout!.IsOpen);
            Click(window.RemoteCheck);
            Eq(model.LoadRemoteImages, true, "상태 표시줄에서 자동 로딩 켜기");
            window.RemoteButton.Flyout!.Hide();
            Draw();
            Eq(surface.IsFocused, true, "팝업을 닫으면 본문으로 포커스 복귀");
            Pump(() => surface.GetTextBounds(0, 1).Width == 101 && surface.GetTextBounds(2, 1).Width == 101 &&
                surface.GetTextBounds(error, 1).Height > 62);
            Eq(server.Count, 2, "다른 대체 텍스트와 링크가 있는 배지의 로딩 공유");
            Eq((editor.Start, editor.End), (0, 1), "설정 전환 후 선택 유지");
            Eq((editor.CanUndo, model.Dirty), (false, false), "그림 표시로 편집 기록과 변경 상태를 만들지 않음");
            using (var reopened = new RemoteImageSource(setting)) Eq(reopened.Enabled, true, "자동 로딩 설정 복원");
            model.Copy(false);
            Wait();
            using (var bitmap = window.Clipboard!.TryGetBitmapAsync().GetAwaiter().GetResult())
                Eq(bitmap?.PixelSize.Width, 101, "받아 둔 배지의 비트맵 복사");
            model.ImageCommand();
            Pump(() => lifetime.Windows.OfType<ImageDialog>().Any());
            var dialog = lifetime.Windows.OfType<ImageDialog>().Single();
            Pump(() => dialog.Preview.Source != null);
            dialog.Close();
            Wait();
            Eq(server.Count, 2, "미리보기와 복사에서 캐시 재사용");
            editor.Select(error, error + 1);
            model.Copy(false);
            Wait();
            Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "오류", "실패한 이미지의 대체 텍스트 복사");
            model.SaveDocument(true);
            Wait();
            Eq(Encoding.UTF8.GetString(dialogs.NextSave!.ReadAllBytes()), raw, "저장 시 링크와 제목, 쿼리와 원본 URL 보존");
            Eq(Directory.Exists(Path.Combine(root.FullName, "other", "복사.assets")), false, "다른 이름으로 저장할 때도 파일 복사 없음");
            Eq(server.Count, 2, "저장 및 실패한 이미지 복사로 요청이 늘지 않음");
            string longText = "![위](" + url + ")\n\n" + string.Concat(Enumerable.Repeat("문단\n\n", 60)) +
                "| 배지 |\n| --- |\n| ![아래](https://img.example.org/second) |";
            dialogs.NextOpen = new("긴 문서.md", longText);
            model.Open();
            Wait();
            Draw();
            Pump(() => surface.GetTextBounds(0, 1).Width == 101);
            Eq(server.Count, 2, "기존 배지 재사용과 화면 밖 표의 로딩 연기");
            int last = model.Editor.Doc.Text.LastIndexOf('\uFFFC');
            model.Editor.Move(last);
            Draw();
            Pump(() => surface.GetTextBounds(last, 1).Width == 101);
            Eq(server.Count, 3, "표가 화면에 들어올 때 배지 요청");
            model.Editor.Move(0);
            model.LoadRemoteImages = false;
            Draw();
            Eq(surface.GetTextBounds(0, 1).Width != 101, true, "끄면 본문에서 그림 해제");
            dialogs.NextOpen = new("대기.md", "![대기](https://img.example.org/slow)");
            model.Open();
            Wait();
            model.LoadRemoteImages = true;
            Draw();
            Pump(() => started.Task.IsCompleted);
            Eq(model.Busy, false, "이미지 로딩 중에도 편집 가능");
            model.LoadRemoteImages = false;
            Pump(() => cancelled.Task.IsCompleted);
            Eq(model.Dirty, false, "진행 중인 요청 취소 후 문서 유지");
            using var disabled = new RemoteImageSource(setting);
            Eq(disabled.Enabled, false, "다시 시작해도 꺼짐 유지");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow).Surface.Focus();
            root.Delete(true);
        }
    }
}
