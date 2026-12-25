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
        public string? Error;
        public double Ratio;
        public double NaturalWidth = double.PositiveInfinity;
        public void Dispose()
        {
            Pending?.Cancel();
            Pending = null;
            Image?.Dispose();
            Image = null;
        }
    }

    private readonly Dictionary<Block, FigureSlot> figures = new(ReferenceEqualityComparer.Instance);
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
            foreach (var key in figures.Keys.Where(b => b.IsMermaid).ToArray())
            {
                figures[key].Dispose();
                figures.Remove(key);
            }
        }
        ClearLayoutCache();
        Refresh(false);
    }

    private void PruneFigures()
    {
        if (figures.Count == 0) return;
        var current = new HashSet<Block>(Editor.Doc.Blocks.Where(b => b.IsFigure), ReferenceEqualityComparer.Instance);
        foreach (var key in figures.Keys.Where(b => !current.Contains(b)).ToArray())
        {
            figures[key].Dispose();
            figures.Remove(key);
        }
    }

    private FigureSlot? SlotFor(Block b)
    {
        if (!b.IsFigure) return null;
        if (!figures.TryGetValue(b, out var slot)) figures[b] = slot = new FigureSlot();
        return slot;
    }

    private async void LoadFigure(Block block, FigureSlot slot)
    {
        using var pending = new CancellationTokenSource();
        slot.Pending = pending;
        try
        {
            // 빈 블록이나 캐시 적중 시에도 그리는 중에 레이아웃을 바꾸지 않는다.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (pending.IsCancellationRequested) return;
            if (block.Image is { } image)
            {
                var bitmap = await ImageStore.Load(image, Model.ImageDirectory, pending.Token);
                if (pending.IsCancellationRequested) { bitmap.Dispose(); return; }
                slot.Image = bitmap;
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
            slot.Error = block.Image is { } image ? ImageStore.FailureMessage(image) : "이미지를 표시하지 못했습니다.";
            slot.NaturalWidth = double.PositiveInfinity;
        }
        finally
        {
            if (slot.Pending == pending) slot.Pending = null;
        }
        if (pending.IsCancellationRequested) return;
        if (cache.Remove(block, out var old)) old.Layout.Dispose();
        bool follow = block.Image != null && rows.Count > Editor.Row && viewport.Contains(rows[Editor.Row].Caret(Editor.Caret).Center);
        arranged = null;
        Refresh(follow);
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
                    Label(b.Image != null ? error : "Mermaid  ·  " + error.Split('\n')[0], rect.X + 12, rect.Y + 18, 13, CodeInk, true);
                    row.Layout.Draw(dc, new Point(rect.X + 12, rect.Y + 38));
                }
                else Label(b.Image != null ? "이미지를 불러오는 중…" : empty ? "빈 Mermaid 블록  ·  더블클릭하여 편집" : "Mermaid 도표를 그리는 중…",
                    rect.X + 16, rect.Center.Y, 14, Accent);
            }
        }
        bool selected = Editor.HasSelection && Editor.Start <= row.Start && Editor.End >= row.Start + b.Length;
        if (selected || b.Image == null || slot.Image == null)
            dc.DrawRectangle(null, new Pen(selected ? Accent : Border, selected ? 2 : 1), rect, 5, 5);
    }
}
