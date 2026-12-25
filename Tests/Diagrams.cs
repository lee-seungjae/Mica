using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mica;
using static Checks;

internal static class Diagrams
{
    private const string Source = "flowchart LR\n    A[초안 작성] --> B{검토}\n    B -->|승인| C[발행]\n    B -->|수정 요청| A";
    private const string Fenced = "```mermaid\n" + Source + "\n```";
    private static byte[]? real;

    internal static void Model()
    {
        var doc = Markdown.Read("앞\r\n\r\n~~~Mermaid  \r\nA\r\n\r\nB\r\n~~~\r\n\r\n뒤");
        var e = new Editor(doc);
        Eq(doc.Blocks[1].IsMermaid, true, "Mermaid fence");
        Eq(doc.Blocks[1].Text, "A\n\nB", "empty source line");
        e.Select(2, 6);
        e.ApplyMermaid("A\r\n\r\nB");
        Eq(e.CanUndo, false, "no change");
        e.ApplyMermaid(Source);
        Eq(e.Doc.Blocks[1].Text, Source, "replace source");
        Eq(e.Doc.Blocks[1].Eol, "\r\n\r\n", "retain separators");
        Eq(Markdown.Read(Markdown.Write(e.Doc)).Blocks[1].Text, Source, "save and reopen");
        e.Undo();
        Eq(e.Doc, doc, "one undo");
        Eq((e.Anchor, e.Caret), (2, 6), "undo selection");
        e.Redo();
        Eq(e.Current.IsMermaid, true, "redo diagram");
        Eq(Markdown.DiagramSource(Fenced + "\r\n"), Source, "unwrap exact pasted diagram");
        foreach (var text in new[] { "before\n" + Fenced, Fenced + "\nafter", Fenced + "\n" + Fenced,
            "```mermaid\nopen", "```js\nabc\n```", " A\r\n B " })
            Eq(Markdown.DiagramSource(text), text, "preserve other clipboard text");
        Eq(Markdown.Read("```mermaid-extra\nA\n```").Blocks[0].IsMermaid, false, "unrelated language");
        var insert = new Editor(Markdown.Read("앞뒤"));
        insert.Move(1);
        insert.ApplyMermaid(Source);
        Eq(Markdown.Write(insert.Doc), "앞\n\n" + Fenced + "\n\n뒤", "menu insertion");
        insert.Undo();
        Eq(insert.Doc.Text, "앞뒤", "undo insert");
        insert.Paste(Fenced);
        Eq(insert.Doc.Blocks[1].IsMermaid, true, "fenced paste");
        insert.Delete(true);
        Eq(insert.SelectedText, Source, "backspace selects diagram first");
        insert.Delete(true);
        Eq(Markdown.Write(insert.Doc), "앞\n\n뒤", "remove diagram");
        insert.Undo();
        insert.Enter(after: true);
        Eq(insert.Doc.Blocks[1].Text, Source, "new paragraph preserves diagram");
        var edges = new Editor(Markdown.Read(Fenced + "\n\n가나다\n\n" + Fenced));
        edges.Select(Source.Length, edges.Doc.Start(2));
        edges.Insert("새 글");
        Eq(Markdown.Write(edges.Doc), Fenced + "\n\n새 글\n\n" + Fenced, "protect unselected diagram boundaries");
        var standalone = new Editor(Markdown.Read(Fenced));
        Eq(standalone.Step(true), Source.Length, "atomic right");
        Eq(standalone.Step(true, byWord: true), Source.Length, "단어 단위로 그림 오른쪽으로 이동");
        Eq(standalone.WordAt(4), (0, Source.Length), "단어 선택 시 그림 전체 선택");
        standalone.Move(Source.Length);
        Eq(standalone.Step(false), 0, "atomic left");
        Eq(standalone.Step(false, byWord: true), 0, "단어 단위로 그림 왼쪽으로 이동");
        standalone.Delete(true, byWord: true);
        Eq(standalone.SelectedText, Source, "단어 삭제 시 그림 먼저 선택");
        standalone.Move(Source.Length);
        standalone.Insert("끝");
        Eq(standalone.Current.Kind, Kind.Body, "input after diagram");
        Eq(standalone.Doc.Blocks[0].Text, Source, "no blind changes");
        standalone.Undo();
        standalone.Compose("한", 1, 1);
        standalone.FinishComposition();
        Eq(standalone.Doc.Blocks[1].Text, "한", "IME next to diagram");
        standalone.Undo();
        standalone.ApplyMermaid("abc\n```\n123");
        Eq(Markdown.Read(Markdown.Write(standalone.Doc)).Blocks.Single().Text, "abc\n```\n123", "fence safety");
    }

    // MICA_TEST_WEBVIEW=1일 때만 실제 플랫폼 엔진을 연다.
    internal static async Task Native()
    {
        var dir = Directory.CreateTempSubdirectory("Mica-DiagramTest-");
        var renderer = new DiagramRenderer(dir.FullName, TimeSpan.FromMilliseconds(450));
        try
        {
            Task<DiagramResult> Get(string text, bool dark = false) => renderer.GetAsync(new(text, dark), false, default);
            Eq((await Get("")).Png == null, true, "no empty render");
            Eq(renderer.Starts, 0, "lazy launch");
            var first = await Get(Source);
            real = first.Png ?? throw new Exception(first.Error);
            Eq(DiagramCache.IsPng(real), true, "PNG");
            var error = await Get("flowchart TD\nA --> B[");
            Eq(error.Error?.Contains("line", StringComparison.OrdinalIgnoreCase), true, "syntax details");
            var dark = await Get(Source, true);
            Eq(dark.Png != null && !real.SequenceEqual(dark.Png), true, "separate themes after syntax error");
            Eq(renderer.Starts, 1, "one shared worker");
            await Task.Delay(1800);
            var cached = await Get(Source);
            Eq(real.SequenceEqual(cached.Png!), true, "cache bytes");
            Eq(renderer.Starts, 1, "disk hit after idle");
            var cache = new DiagramCache(dir.FullName);
            File.WriteAllBytes(cache.Key(new(Source, false)), [1, 2, 3]);
            Eq((await Get(Source)).Png != null, true, "repair corrupt cache");
            Eq(renderer.Starts, 2, "restart after idle");
            var shortTimeout = new DiagramRenderer(dir.FullName, timeout: TimeSpan.FromMilliseconds(1));
            var timeout = await shortTimeout.GetAsync(new(Source + "  ", false), false, default);
            Eq(timeout.Error?.Contains("초과"), true, "timeout stops worker");
            shortTimeout.Dispose();
            await shortTimeout.Stopped;
        }
        finally
        {
            renderer.Dispose();
            await renderer.Stopped;
            dir.Delete(true);
        }
    }

    private sealed class TestRenderer : IDiagramRenderer
    {
        public List<DiagramRequest> Calls { get; } = [];
        public TaskCompletionSource<DiagramResult> Slow { get; } = new();
        public Task<DiagramResult> GetAsync(DiagramRequest request, bool preview, CancellationToken token)
        {
            Calls.Add(request);
            if (request.Source == "slow") return Slow.Task;
            return Task.FromResult(request.Source.Contains("invalid") ? DiagramResult.Failure("Parse error on line 2") :
                real != null ? new DiagramResult(real) : DiagramResult.Failure("테스트 오류"));
        }
        public void Dispose() { }
    }

    internal static void Dialog(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var window = new MainWindow();
        var renderer = new TestRenderer();
        var surface = window.Surface;
        surface.DiagramRenderer.Dispose();
        surface.DiagramRenderer = renderer;
        var files = new TestDialogs { NextOpen = new MemoryFile("도표.md", "# 한글 문서\n\n" + Fenced + "\n\n아래 문단") };
        window.Model.Dialogs = files;
        window.Show();
        window.Model.Open();
        void Pump()
        {
            Dispatcher.UIThread.RunJobs();
            using var f = window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }
        Pump();
        var editor = window.Model.Editor;
        int start = editor.Doc.Start(1);
        var center = surface.GetTextBounds(start, Source.Length).Center;
        var point = surface.TranslatePoint(center, window)!.Value;
        void Click()
        {
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
        }
        void Save(Window frame, string name)
        {
            if (Environment.GetEnvironmentVariable("MICA_DIAGRAM_IMAGES") is not { } folder) return;
            using var shot = frame.CaptureRenderedFrame();
            shot!.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        Save(window, "body");
        Click();
        Eq(editor.SelectedText, Source, "click selects diagram");
        Click();
        Pump();
        var modal = lifetime.Windows.OfType<DiagramDialog>().Single();
        Eq(modal.SourceBox.Text?.ReplaceLineEndings("\n"), Source, "source only");
        Eq(modal.SourceBox.IsFocused, true, "focus source");
        Save(modal, "dialog");
        var changed = Source.Replace("발행", "게시");
        var ctrl = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        modal.SourceBox.SelectAll();
        modal.Clipboard!.SetTextAsync(Fenced.Replace("발행", "게시")).GetAwaiter().GetResult();
        modal.KeyPressQwerty(PhysicalKey.V, ctrl);
        modal.KeyReleaseQwerty(PhysicalKey.V, ctrl);
        Pump();
        Eq(modal.SourceBox.Text?.ReplaceLineEndings("\n"), changed, "paste with a single fence");
        Eq(window.Model.Dirty, false, "draft isolated");
        modal.KeyPressQwerty(PhysicalKey.Enter, ctrl);
        Pump();
        Eq(window.Model.Busy, false, "applied");
        Eq(editor.Current.Text, changed, "apply before debounce");
        editor.Undo();
        Eq(editor.Current.Text, Source, "undo modal");
        Eq(window.Model.Dirty, false, "dirty cleared");
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        Pump();
        modal = lifetime.Windows.OfType<DiagramDialog>().Single();
        int count = renderer.Calls.Count;
        modal.SourceBox.Text = "draft";
        modal.SourceBox.Text = "invalid";
        Eq(renderer.Calls.Count, count, "debounce input");
        Thread.Sleep(600);
        Pump();
        Eq(renderer.Calls.Count, count + 1, "only render latest draft");
        Eq(renderer.Calls[^1].Source, "invalid", "current draft");
        Eq(modal.Retry.IsVisible, true, "error inside modal");
        modal.SourceBox.Text = "slow";
        modal.Dark.IsChecked = true;
        Pump();
        Eq(renderer.Calls[^1], new DiagramRequest("slow", true), "dark preview");
        modal.SourceBox.Text = "invalid";
        modal.Dark.IsChecked = false;
        renderer.Slow.SetResult(DiagramResult.Failure("obsolete"));
        Pump();
        Eq(modal.Status.Text, "Parse error on line 2", "ignore late result");
        if (real != null) Eq(modal.OldPreview.IsVisible, true, "mark old preview");
        modal.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Pump();
        Eq(modal.DiscardPrompt.IsVisible, true, "confirm changed draft");
        modal.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Eq(modal.DiscardPrompt.IsVisible, false, "resume draft");
        modal.SourceBox.Text = Source;
        modal.Close();
        Pump();
        Eq(editor.Current.Text, Source, "cancel leaves original");
        Eq(editor.CanRedo, true, "cancel preserves redo");
        window.Close();
        Dispatcher.UIThread.RunJobs();
        lifetime.MainWindow!.Activate();
        ((MainWindow)lifetime.MainWindow).Surface.Focus();
    }
}
