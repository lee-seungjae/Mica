using Oonmo;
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
        Eq(Markdown.DiagramSource("  ```merm&#97;id\n  graph TD\n    A-->B\n  ```"),
            "graph TD\n  A-->B", "도표를 붙여넣을 때도 펜스 들여쓰기와 언어 이름 해석");
        string indented = "```mermaid\n예시\n    ```";
        Eq(Markdown.DiagramSource(indented), indented, "들여쓴 예시를 닫는 펜스로 보고 도표 원문을 자르지 않음");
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
        const string table = "| 가 | 나 |\n| --- | --- |\n| 다 | 라 |";
        var between = Markdown.Read(Fenced + "\n\n" + table + "\n\n" + Fenced);
        int left = Source.Length, right = between.Start(5);
        foreach (var (start, end, expected) in new[]
        {
            (left, between.Text.Length, Fenced + "\n\n한"),
            (right, 0, "한\n\n" + Fenced),
            (left, right, Fenced + "\n\n한\n\n" + Fenced),
            (between.Start(1), between.Start(1) + 1, Fenced + "\n\n" + table.Replace("가", "한") + "\n\n" + Fenced)
        })
        {
            var replace = new Editor(between);
            replace.Select(start, end);
            replace.Insert("한");
            Eq(Markdown.Write(replace.Doc), expected, "표와 도표 경계의 선택만 교체");
            replace.Undo();
            Eq((replace.Doc, replace.Anchor, replace.Caret), (between, start, end), "표와 도표 사이 선택 복원");
            replace.Paste(Markdown.Read("**한**"));
            Eq(Markdown.Write(replace.Doc), expected.Replace("한", "**한**"), "서식 붙여넣기도 선택 밖 도표 원문 유지");
        }
        var boundary = new Editor(between);
        boundary.Select(left, between.Start(1) + 1);
        Eq((boundary.Anchor, boundary.Caret), (left, left), "도표 끝에서 첫 셀로 걸친 선택은 표 앞에서 멈춤");
        boundary.Insert("한");
        Eq(Markdown.Write(boundary.Doc), Fenced + "\n\n한\n\n" + table + "\n\n" + Fenced, "도표와 표 사이에 본문 삽입");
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

    private static bool HasInk(Bitmap image, int left, int right, int top = 0)
    {
        int count = 0;
        for (int y = top; y < image.Height; y += 2)
            for (int x = left; x < right; x += 2)
                if (image.GetPixel(x, y) is { A: > 0.9f, R: < 0.7f } && ++count >= 30) return true;
        return false;
    }

    // OONMO_TEST_WEBVIEW=1일 때만 실제 플랫폼 엔진을 연다.
    internal static async Task Native()
    {
        var dir = Directory.CreateTempSubdirectory("Oonmo-DiagramTest-");
        var renderer = new DiagramRenderer(dir.FullName, TimeSpan.FromMilliseconds(450));
        try
        {
            Task<DiagramResult> Get(string text, bool dark = false) => renderer.GetAsync(new(text, dark), false, default);
            Eq((await Get("")).Png == null, true, "no empty render");
            Eq(renderer.Starts, 0, "lazy launch");
            var first = await Get(Source);
            real = first.Png ?? throw new Exception(first.Error);
            Eq(DiagramCache.IsPng(real), true, "PNG");
            using var light = PngCodec.Decode(real);
            Eq(light.Width, DiagramWorker.Width, "화면 배율과 무관한 도표 픽셀 너비");
            Eq(HasInk(light, 0, light.Width / 3), true, "화면 밖 캡처에 도표 왼쪽 노드 포함");
            Eq(HasInk(light, light.Width * 2 / 3, light.Width), true, "화면 밖 캡처에 도표 오른쪽 노드 포함");
            var error = await Get("flowchart TD\nA --> B[");
            Eq(error.Error?.Contains("line", StringComparison.OrdinalIgnoreCase), true, "syntax details");
            var dark = await Get(Source, true);
            Eq(dark.Png != null && !real.SequenceEqual(dark.Png), true, "separate themes after syntax error");
            using var night = PngCodec.Decode(dark.Png!);
            Eq(night.GetPixel(0, 0).R < 0.2f, true, "어두운 테마로 다시 그린 화면 캡처");
            var tall = await Get("flowchart TD\nA-->B-->C-->D-->E-->F-->G-->H-->I-->J");
            using var diagram = PngCodec.Decode(tall.Png ?? throw new Exception(tall.Error));
            Eq(diagram.Width, DiagramWorker.Width, "긴 도표의 캡처 너비");
            Eq(diagram.Height > light.Height && HasInk(diagram, 0, diagram.Width, diagram.Height * 3 / 4),
                true, "뷰 크기를 늘린 뒤 긴 도표의 아래쪽까지 캡처");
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

    internal static void Dialog(DesktopApplicationLifetime lifetime)
    {
        var window = new MainWindow();
        var renderer = new TestRenderer();
        var surface = window.Surface;
        surface.DiagramRenderer.Dispose();
        surface.DiagramRenderer = renderer;
        var files = new TestDialogs { NextOpen = new MemoryFile("도표.md", "# 한글 문서\n\n" + Fenced + "\n\n아래 문단") };
        window.Model.Dialogs = files;
        window.Show();
        window.Model.LoadFixture();
        void Pump()
        {
            PumpUi();
            using var f = window.Capture();
            PumpUi();
        }
        Pump();
        var editor = window.Model.Editor;
        int start = editor.Doc.Start(1);
        var center = surface.GetTextBounds(start, Source.Length).Center;
        var point = ToWindow(surface, center);
        void Click()
        {
            window.MouseMove(point);
            window.MouseDown(point);
            window.MouseUp(point);
        }
        void Save(WindowView frame, string name)
        {
            if (Environment.GetEnvironmentVariable("OONMO_DIAGRAM_IMAGES") is not { } folder) return;
            using var shot = frame.Capture();
            PngCodec.Save(shot, Path.Combine(folder, name + ".png"));
        }
        Save(window, "body");
        var diagram = surface.GetBlockBounds(1);
        var corner = ToWindow(surface, new Point(diagram.Right - 24, diagram.Top + 24));
        window.MouseMove(corner);
        window.MouseDown(corner);
        window.MouseUp(corner);
        Eq(editor.SelectedText, Source, "Mermaid 오른쪽 위는 코드 복사 버튼 없이 도표 선택");
        editor.Move(0);
        Click();
        Eq(editor.SelectedText, Source, "click selects diagram");
        Click();
        Pump();
        var modal = lifetime.Windows.Select(w => w.Content).OfType<DiagramDialog>().Single();
        Eq(modal.Input("SourceBox").Value?.ReplaceLineEndings("\n"), Source, "source only");
        Eq(modal.Input("SourceBox").IsFocused, true, "focus source");
        Save(modal, "dialog");
        var changed = Source.Replace("발행", "게시");
        var ctrl = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        modal.Input("SourceBox").SelectAll();
        modal.Clipboard!.SetTextAsync(Fenced.Replace("발행", "게시")).GetAwaiter().GetResult();
        modal.KeyDown(PhysicalKey.KeyV, ctrl);
        modal.KeyUp(PhysicalKey.KeyV, ctrl);
        Pump();
        Eq(modal.Input("SourceBox").Value?.ReplaceLineEndings("\n"), changed, "paste with a single fence");
        Eq(window.Model.Dirty, false, "draft isolated");
        modal.KeyDown(PhysicalKey.Enter, ctrl);
        WaitForUi(() => !window.Model.Busy);
        Eq(window.Model.Busy, false, "applied");
        Eq(editor.Current.Text, changed, "apply before debounce");
        editor.Undo();
        Eq(editor.Current.Text, Source, "undo modal");
        Eq(window.Model.Dirty, false, "dirty cleared");
        window.KeyDown(PhysicalKey.F2, KeyModifiers.None);
        Pump();
        modal = lifetime.Windows.Select(w => w.Content).OfType<DiagramDialog>().Single();
        int count = renderer.Calls.Count;
        modal.Fill("SourceBox", "draft");
        modal.Fill("SourceBox", "invalid");
        Eq(renderer.Calls.Count, count, "debounce input");
        Thread.Sleep(600);
        Pump();
        Eq(renderer.Calls.Count, count + 1, "only render latest draft");
        Eq(renderer.Calls[^1].Source, "invalid", "current draft");
        Eq(modal.Visible("Retry"), true, "error inside modal");
        modal.Fill("SourceBox", "slow");
        modal.Click("Dark");
        Pump();
        Eq(renderer.Calls[^1], new DiagramRequest("slow", true), "dark preview");
        modal.Fill("SourceBox", "invalid");
        modal.Click("Dark");
        renderer.Slow.SetResult(DiagramResult.Failure("obsolete"));
        Pump();
        Eq(modal.Get("Status").TextContent, "Parse error on line 2", "ignore late result");
        if (real != null) Eq(modal.Visible("OldPreview"), true, "mark old preview");
        modal.KeyDown(PhysicalKey.Escape, KeyModifiers.None);
        Pump();
        Eq(modal.Visible("DiscardPrompt"), true, "confirm changed draft");
        modal.KeyDown(PhysicalKey.Escape, KeyModifiers.None);
        Eq(modal.Visible("DiscardPrompt"), false, "resume draft");
        modal.Fill("SourceBox", Source);
        modal.Close();
        WaitForUi(() => !window.Model.Busy);
        Eq(editor.Current.Text, Source, "cancel leaves original");
        Eq(editor.CanRedo, true, "cancel preserves redo");
        window.Model.Blank();
        window.TextInput("/mermaid");
        window.Click("SlashMermaid");
        modal = lifetime.Windows.Select(w => w.Content).OfType<DiagramDialog>().Single();
        modal.Fill("SourceBox", Source);
        modal.KeyDown(PhysicalKey.Enter, ctrl);
        WaitForUi(() => !window.Model.Busy);
        Eq(Markdown.Write(window.Model.Editor.Doc), Fenced, "슬래시 메뉴에서 도표 원문 입력 후 삽입");
        window.Model.Undo();
        Eq((window.Model.Dirty, window.Model.Editor.CanUndo), (false, false), "도표 입력을 포함한 슬래시 명령 취소");

        files.NextOpen = new MemoryFile("작업.md", Containers.DiagramTask);
        window.Model.LoadFixture();
        editor = window.Model.Editor;
        editor.Move(editor.Doc.Start(2) - 1);
        window.Clipboard!.SetTextAsync("![그림](image.png)").GetAwaiter().GetResult();
        window.KeyDown(PhysicalKey.KeyV, ctrl);
        window.KeyUp(PhysicalKey.KeyV, ctrl);
        WaitForUi(() => !window.Model.Busy);
        Eq(Markdown.Write(editor.Doc), Containers.DiagramTask.Replace("  - 자식2",
            "\n  ![그림](image.png)\n\n  &nbsp;\n  - 자식2"), "도표 뒤에 붙여넣은 그림과 설명 문단을 한 항목 안에 저장");
        window.Model.Undo();
        Eq((Markdown.Write(editor.Doc), window.Model.Dirty), (Containers.DiagramTask, false), "그림 붙여넣기 취소");
        window.Close();
        PumpUi();
        lifetime.MainWindow!.Activate();
        ((MainWindow)lifetime.MainWindow.Content!).Surface.Focus();
    }
}
