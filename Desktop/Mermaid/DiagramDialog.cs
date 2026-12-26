namespace Oonmo;

internal sealed class DiagramDialog : WindowView
{
    private readonly IDiagramRenderer renderer;
    private readonly string initial;
    private string source, status = "";
    private CancellationTokenSource? pending;
    private Bitmap? bitmap;
    private bool confirm, applying, error, outdated;
    private float zoom;
    private Point offset;
    private (Point Origin, Point Offset)? drag;
    internal bool IsDark { get; private set; }

    internal DiagramDialog(IDiagramRenderer renderer, string source, bool dark)
        : base("Mermaid 편집", 1000, 680, 720, 420)
    {
        this.renderer = renderer;
        this.source = initial = source;
        IsDark = dark;
        Window.ClosingRequested += e =>
        {
            if (applying || initial == this.source) return;
            e.Cancel = true;
            Confirm(true);
        };
    }

    protected override void Opened()
    {
        Field("SourceBox")?.Focus();
        UpdatePreview(false);
    }

    protected override void Closed()
    {
        pending?.Cancel();
        bitmap?.Dispose();
        bitmap = null;
    }

    private void Confirm(bool show)
    {
        confirm = show;
        Refresh();
        FocusAfterLayout(show ? "ContinueButton" : "SourceBox");
    }

    private void Change(string text)
    {
        source = text.ReplaceLineEndings("\n");
        UpdatePreview(true);
    }

    private async void Paste()
    {
        var before = source;
        try
        {
            if (Host.Root.Input.Clipboard is { } clipboard && await clipboard.GetTextAsync() is { } text &&
                IsMounted && source == before && Field("SourceBox")?.SelectedText.Length == source.Length)
                Change(Markdown.DiagramSource(text));
        }
        catch (Exception) { Status("클립보드에서 원문을 읽지 못했습니다.", true); }
    }

    private void Status(string text, bool failed = false)
    {
        status = text;
        error = failed;
        Refresh();
    }

    private async void UpdatePreview(bool debounce)
    {
        pending?.Cancel();
        pending = null;
        outdated = bitmap != null;
        if (Composing) { Status("한글 입력 중…"); return; }
        if (string.IsNullOrWhiteSpace(source))
        {
            bitmap?.Dispose();
            bitmap = null;
            outdated = false;
            Status("빈 Mermaid 블록");
            return;
        }
        Status("미리보기 갱신 중…");
        var request = new DiagramRequest(source, IsDark);
        using var work = new CancellationTokenSource();
        pending = work;
        try
        {
            if (debounce) await Task.Delay(500, work.Token);
            var result = await renderer.GetAsync(request, true, work.Token);
            if (work.IsCancellationRequested || request.Source != source || request.Dark != IsDark) return;
            if (result.Png is not { } png)
            {
                Status(result.Error ?? "도표를 확인해 주세요.", true);
                return;
            }
            var prior = bitmap;
            bitmap = AwAUI.Imaging.PngCodec.Decode(png);
            prior?.Dispose();
            outdated = false;
            Status("미리보기 갱신 완료");
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!work.IsCancellationRequested) Status("미리보기를 만들 수 없습니다.", true); }
        finally { if (pending == work) pending = null; }
    }

    private void Apply()
    {
        if (Composing || confirm) return;
        applying = true;
        Window.Close(source);
    }

    private void Shortcut(KeyEvent e)
    {
        if (Composing) return;
        if (e.PhysicalKey == PhysicalKey.Escape)
        {
            Handled(e);
            if (confirm) Confirm(false);
            else Window.Close();
        }
        else if (!confirm && e.HasPrimaryModifier && e.PhysicalKey == PhysicalKey.Enter)
        {
            Handled(e);
            Apply();
        }
        else if (!confirm && e.HasPrimaryModifier && e.PhysicalKey == PhysicalKey.KeyV &&
            e.Target is InputElement field && field.SelectedText.Length == source.Length)
        {
            Handled(e);
            Paste();
        }
    }

    private void Scale(float factor)
    {
        zoom = factor == 0 ? 0 : Math.Clamp((zoom == 0 ? 1 : zoom) * factor, 0.25f, 12);
        if (zoom == 0) offset = default;
        Refresh();
        (Find("Preview") as DrawingSurfaceElement)?.InvalidatePaint();
    }

    private void Paint(DrawingSurfacePaintContext ctx)
    {
        if (bitmap == null) return;
        var box = ctx.ContentBox;
        float scale = Math.Min((box.Width - 22) / bitmap.Width, (box.Height - 22) / bitmap.Height) * (zoom == 0 ? 1 : zoom);
        float w = bitmap.Width * scale, h = bitmap.Height * scale;
        float dx = Math.Max(0, (w - box.Width) / 2), dy = Math.Max(0, (h - box.Height) / 2);
        offset = new(Math.Clamp(offset.X, -dx, dx), Math.Clamp(offset.Y, -dy, dy));
        ctx.DrawingContext.DrawImage(bitmap, new Rect(box.Center.X + offset.X - w / 2, box.Center.Y + offset.Y - h / 2, w, h));
    }

    protected override Node Build()
    {
        var input = Edit("SourceBox", source, "Mermaid 원문", Change, multiline: true);
        input.Class = "grow";
        input.Style = "font:15px Consolas,Menlo,monospace;line-height:1.55;white-space:pre-wrap;";
        input.Disabled = confirm;
        input.OnCompositionUpdate = _ => UpdatePreview(true);
        input.OnCompositionEnd = _ => Host.Dispatcher!.Post(() => { if (IsMounted) UpdatePreview(true); });
        var stage = new DrawingSurface(Paint)
        {
            Id = "Preview", Ref = RefFor("Preview"), ClipToBounds = true, Class = "grow",
            Style = "width:100%;cursor:grab;background:" + (IsDark ? "#0d1117;" : "#ffffff;"),
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left || confirm) return;
                drag = (e.Position, offset);
                e.CurrentTarget!.SetPointerCapture(e.PointerId);
            },
            OnPointerMove = e =>
            {
                if (drag is not { } d) return;
                offset = d.Offset + (e.Position - d.Origin);
                ((DrawingSurfaceElement)e.CurrentTarget!).InvalidatePaint();
            },
            OnPointerUp = e => { drag = null; e.CurrentTarget!.ReleasePointerCapture(e.PointerId); },
            OnPointerCancel = _ => drag = null
        };
        var tools = Box("row", ActionButton("Dark", "어두운 배경", () => { IsDark = !IsDark; UpdatePreview(false); }, !confirm, picked: IsDark),
            Box("grow"), ActionButton("ZoomOut", "−", () => Scale(0.8f), !confirm),
            ActionButton("FitButton", zoom == 0 ? "화면 맞춤" : $"{zoom:P0}", () => Scale(0), !confirm),
            ActionButton("ZoomIn", "+", () => Scale(1.25f), !confirm));
        var right = Box("grow column", tools, stage);
        if (outdated) right.Children.Add(Label("OldPreview", "이전 미리보기", "small"));
        if (bitmap == null) right.Children.Add(Box("small", error ? "원문을 확인하거나 다시 시도하세요." : "원문을 입력하면 그림이 표시됩니다."));
        var panes = Box("grow row", input, right);
        panes.Style = "align-items:stretch;gap:14px;";
        var actions = Box("row", Label("Status", status, error ? "grow error" : "grow small"));
        if (confirm)
        {
            actions = Box("row", Label("DiscardPrompt", "편집한 내용을 버릴까요?", "grow"),
                ActionButton("ContinueButton", "계속 편집", () => Confirm(false)),
                ActionButton("DiscardButton", "버리기", () => { applying = true; Window.Close(); }));
        }
        else
        {
            if (error) actions.Children.Add(ActionButton("Retry", "다시 시도", () => UpdatePreview(false)));
            actions.Children.Add(ActionButton("Cancel", "취소", () => Window.Close()));
            actions.Children.Add(ActionButton("ApplyButton", OperatingSystem.IsMacOS() ? "적용   ⌘↵" : "적용   Ctrl+↵", Apply, css: "primary"));
        }
        return new Div { Class = "root dialog", OnKeyDownCapture = Shortcut, Children = { panes, actions } };
    }
}
