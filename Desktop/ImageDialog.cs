namespace Oonmo;

internal sealed class ImageDialog(DocumentImage image, string? directory, IDocumentDialogs dialogs,
    RemoteImageSource remote) : WindowView("이미지 편집", 550, 555, 430, 400)
{
    private DocumentImage draft = image;
    private string alt = image.Alt, width = image.Width?.ToString() ?? "";
    private string name = "", placeholder = "", error = "";
    private readonly CancellationTokenSource lifetime = new();
    private bool busy;
    internal Bitmap? Preview { get; private set; }

    protected override void Opened()
    {
        Field("Alt")?.Focus();
        Field("Alt")?.SelectAll();
        _ = ShowPreview();
    }

    protected override void Closed()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        Preview?.Dispose();
    }

    private async Task ShowPreview()
    {
        var current = draft;
        name = Uri.UnescapeDataString(current.Target);
        placeholder = "이미지를 불러오는 중…";
        Preview?.Dispose();
        Preview = null;
        Refresh();
        try
        {
            var bitmap = await ImageStore.Load(current, directory, lifetime.Token, remote);
            if (current != draft || lifetime.IsCancellationRequested) { bitmap.Dispose(); return; }
            Preview = bitmap;
            (Find("Preview") as DrawingSurfaceElement)?.InvalidatePaint();
            placeholder = "";
        }
        catch (Exception)
        {
            if (!lifetime.IsCancellationRequested && current == draft)
                placeholder = ImageStore.FailureMessage(current, remote);
        }
        Refresh();
    }

    private async void Replace()
    {
        busy = true;
        Refresh();
        try
        {
            if (await dialogs.PickImages(false) is not [var file]) return;
            var imported = await ImageStore.Import(file);
            // 문서에 적힌 제목과 표시 속성은 그대로 두고 이미지 파일만 교체한다.
            draft = draft with
            {
                Target = imported.Target, Data = imported.Data,
                Directory = imported.Directory, DocumentName = imported.DocumentName
            };
            if (!lifetime.IsCancellationRequested) await ShowPreview();
        }
        catch (Exception ex) { name = ex.Message; }
        finally { busy = false; Refresh(); }
    }

    private void Apply()
    {
        if (Composing || busy) return;
        int? pixels = null;
        if (!string.IsNullOrWhiteSpace(width))
        {
            if (!int.TryParse(width, out int value) || value < DocumentImage.MinimumWidth && value != draft.Width)
            {
                error = $"너비는 {DocumentImage.MinimumWidth}px 이상의 정수로 입력해 주세요.";
                Refresh();
                Field("ImageWidth")?.Focus();
                Field("ImageWidth")?.SelectAll();
                return;
            }
            pixels = value;
        }
        Window.Close(draft with { Alt = alt, Width = pixels });
    }

    private void Shortcut(KeyEvent e)
    {
        if (Composing) return;
        if (e.PhysicalKey == PhysicalKey.Escape) { Handled(e); Window.Close(); }
        else if (e.PhysicalKey == PhysicalKey.Enter && e.Target?.Id is "Alt" or "ImageWidth") { Handled(e); Apply(); }
    }

    protected override Node Build()
    {
        var panel = new Div { Class = "root dialog", OnKeyDownCapture = Shortcut };
        panel.Children.Add(Box("row", Label("FileName", name, "grow ellipsis"), ActionButton("ReplaceImage", "이미지 교체", Replace, !busy)));
        var stage = new Div { Class = "grow", Style = "position:relative;" };
        stage.Children.Add(new DrawingSurface(ctx =>
        {
            if (Preview is not { IsDisposed: false } bitmap) return;
            var box = ctx.ContentBox;
            float scale = Math.Min(1, Math.Min(box.Width / bitmap.Width, box.Height / bitmap.Height));
            float w = bitmap.Width * scale, h = bitmap.Height * scale;
            ctx.DrawingContext.DrawImage(bitmap, new Rect(box.Center.X - w / 2, box.Center.Y - h / 2, w, h));
        }) { Id = "Preview", Ref = RefFor("Preview"), Style = "display:block;width:100%;height:100%;" });
        if (Preview == null)
            stage.Children.Add(new Div { Id = "Placeholder", Style = "position:absolute;left:0;top:0;", Children = { placeholder } });
        panel.Children.Add(stage);
        panel.Children.Add(Box("small", "대체 텍스트"));
        panel.Children.Add(Edit("Alt", alt, "대체 텍스트", s => alt = s));
        var size = Edit("ImageWidth", width, "원본", s => { width = s; error = ""; Refresh(); });
        size.Style = "width:140px;";
        panel.Children.Add(Box("row", Box("small", "너비 (px)"), size,
            ActionButton("ResetWidth", "원본 크기", () => { width = error = ""; Refresh(); Field("ImageWidth")?.Focus(); }),
            Box("small", Preview == null ? "" : $"원본 {Preview.Width}px")));
        if (error.Length != 0) panel.Children.Add(Label("WidthError", error, "error"));
        panel.Children.Add(Box("row", Box("grow"), ActionButton("Cancel", "취소", () => Window.Close()),
            ActionButton("ApplyButton", "적용", Apply, !busy, "primary")));
        return panel;
    }
}
