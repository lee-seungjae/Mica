using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Mica;

public sealed partial class EditorSurface
{
    private sealed class FigureSlot : IDisposable
    {
        public CancellationTokenSource? Pending;
        public Bitmap? Image;
        public byte[]? Svg;
        public int RenderWidth;
        public string? Error;
        public double Ratio;
        public double NaturalWidth = double.PositiveInfinity;
        public void Dispose()
        {
            Pending?.Cancel();
            Pending = null;
            Image?.Dispose();
            Image = null;
            Svg = null;
        }
    }

    private readonly Dictionary<Block, FigureSlot> figures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<DocumentImage, FigureSlot> images = [];
    private readonly Dictionary<FigureSlot, int> svgWidths = [];

    // 표시 너비가 달라도 한 파일의 픽셀과 정제한 SVG는 공유한다.
    private static DocumentImage ImageKey(DocumentImage image) =>
        image.Width == null ? image : image with { Width = null };
    internal IDiagramRenderer DiagramRenderer { get; set; } = new DiagramRenderer();
    internal event Action? DiagramRequested;
    internal bool DarkDiagrams { get; private set; }

    internal void SetDiagramTheme(bool dark)
    {
        if (DarkDiagrams == dark)
        {
            // 미리보기에서 다시 시도한 뒤 원문 변경 없이 적용해도 본문 오류를 복구한다.
            if (!figures.TryGetValue(Editor.Current, out var current) || current.Error == null) return;
            current.Dispose();
            figures.Remove(Editor.Current);
        }
        else
        {
            DarkDiagrams = dark;
            foreach (var slot in figures.Values) slot.Dispose();
            figures.Clear();
        }
        ClearLayoutCache();
        Refresh(false);
    }

    private void ReleaseImages()
    {
        foreach (var slot in images.Values) slot.Dispose();
        images.Clear();
    }

    internal void ResetRemoteImages()
    {
        foreach (var image in images.Keys.Where(key => ImageStore.RemoteUri(key) != null).ToArray())
        {
            images[image].Dispose();
            images.Remove(image);
        }
        ClearLayoutCache();
        Refresh(false);
    }

    private void PruneFigures()
    {
        if (images.Count > 0)
        {
            var used = Editor.Doc.Blocks.SelectMany(b => b.Content.Images()).Select(pair => ImageKey(pair.Image)).ToHashSet();
            foreach (var key in images.Keys.Where(image => !used.Contains(image)).ToArray())
            {
                var slot = images[key];
                slot.Dispose();
                images.Remove(key);
                InvalidateImage(slot);
            }
        }
        if (figures.Count == 0) return;
        var current = new HashSet<Block>(Editor.Doc.Blocks.Where(b => b.IsMermaid), ReferenceEqualityComparer.Instance);
        foreach (var key in figures.Keys.Where(b => !current.Contains(b)).ToArray())
        {
            figures[key].Dispose();
            figures.Remove(key);
        }
    }

    private FigureSlot? SlotFor(Block b)
    {
        if (!b.IsMermaid) return null;
        if (!figures.TryGetValue(b, out var slot)) figures[b] = slot = new FigureSlot();
        return slot;
    }

    private void InvalidateImage(FigureSlot slot)
    {
        // 복사한 같은 그림이 여러 문단에 있거나 실행 취소로 다시 나타날 수 있다.
        foreach (var (block, entry) in cache.Where(pair => pair.Value.Images.Any(item => item.Run.Slot == slot)).ToArray())
        {
            cache.Remove(block);
            entry.Layout.Dispose();
        }
        arranged = null;
    }

    private async void LoadFigure(Block block, FigureSlot slot, DocumentImage? image = null)
    {
        using var pending = new CancellationTokenSource();
        slot.Pending = pending;
        try
        {
            // 빈 블록이나 캐시 적중 시에도 그리는 중에 레이아웃을 바꾸지 않는다.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (pending.IsCancellationRequested) return;
            if (image != null)
            {
                var (bitmap, svg) = await ImageStore.LoadForDisplay(image, Model.ImageDirectory, pending.Token, Model.RemoteImages);
                if (pending.IsCancellationRequested) { bitmap.Dispose(); return; }
                slot.Image = bitmap;
                slot.Svg = svg;
                slot.RenderWidth = bitmap.PixelSize.Width;
                slot.NaturalWidth = bitmap.PixelSize.Width;
                slot.Ratio = (double)bitmap.PixelSize.Height / bitmap.PixelSize.Width;
            }
            else
            {
                var result = await DiagramRenderer.GetAsync(new(block.Text, DarkDiagrams), false, pending.Token);
                if (pending.IsCancellationRequested) return;
                if (result.Png is { } bytes)
                {
                    using var stream = new MemoryStream(bytes, false);
                    slot.Image = new Bitmap(stream);
                    slot.Ratio = slot.Image.Size.Height / slot.Image.Size.Width;
                }
                else slot.Error = result.Error;
            }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception)
        {
            if (pending.IsCancellationRequested) return;
            slot.Error = image != null ? ImageStore.FailureMessage(image, Model.RemoteImages) : "이미지를 표시하지 못했습니다.";
            slot.NaturalWidth = double.PositiveInfinity;
            slot.Ratio = 0;
        }
        finally
        {
            if (slot.Pending == pending) slot.Pending = null;
        }
        if (pending.IsCancellationRequested) return;
        bool follow = image != null && rows.Count > Editor.Row && viewport.Contains(rows[Editor.Row].Caret(Editor.Caret).Center);
        if (image != null) InvalidateImage(slot);
        else if (cache.Remove(block, out var old)) old.Layout.Dispose();
        arranged = null;
        Refresh(follow);
    }

    private async void RedrawSvg(FigureSlot slot, int width)
    {
        if (slot.Pending != null || slot.RenderWidth == width || slot.Svg is not { } svg) return;
        using var pending = new CancellationTokenSource();
        slot.Pending = pending;
        try
        {
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var bitmap = await Task.Run(() => ImageStore.Decode(StaticSvg.Render(svg, width)), pending.Token);
            if (pending.IsCancellationRequested) { bitmap.Dispose(); return; }
            slot.Image?.Dispose();
            slot.Image = bitmap;
            slot.RenderWidth = width;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception)
        {
            // 더 큰 비트맵을 만들지 못해도 기존 그림은 유지하고 같은 요청을 반복하지 않는다.
            if (!pending.IsCancellationRequested) slot.RenderWidth = width;
        }
        finally
        {
            if (slot.Pending == pending) slot.Pending = null;
        }
        InvalidateVisual();
    }

    private int? FigureAt(Point point)
    {
        EnsureRows();
        if (figures.Count == 0) return null;
        int index = rows.FindIndex(r => r.Figure != null && r.Box.Contains(point));
        return index >= 0 ? index : null;
    }

    private void DrawFigure(Row row, FigureSlot slot)
    {
        var b = row.Block;
        var rect = row.Box;
        var empty = string.IsNullOrWhiteSpace(b.Text);
        if (!empty && slot.Pending == null && slot.Image == null && slot.Error == null) LoadFigure(b, slot);
        using (dc.PushClip(rect))
        {
            if (slot.Image is { } img) dc.DrawImage(img, rect);
            else
            {
                Round(rect, 6, C("F4F7F6"));
                if (slot.Error is { } error)
                {
                    Label("Mermaid  ·  " + error.Split('\n')[0], rect.X + 12, rect.Y + 18, 13, CodeInk, true);
                    row.Layout.Draw(dc, new Point(rect.X + 12, rect.Y + 38));
                }
                else Label(empty ? "빈 Mermaid 블록  ·  더블클릭하여 편집" : "Mermaid 도표를 그리는 중…",
                    rect.X + 16, rect.Center.Y, 14, Accent);
            }
        }
        bool selected = Editor.HasSelection && Editor.Start <= row.Start && Editor.End >= row.Start + b.Length;
        dc.DrawRectangle(null, new Pen(selected ? Accent : Border, selected ? 2 : 1), rect, 5, 5);
    }
}
