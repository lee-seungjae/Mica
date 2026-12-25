using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Mica;

public sealed partial class EditorSurface
{
    private sealed class DiagramSlot : IDisposable
    {
        public CancellationTokenSource? Pending;
        public Bitmap? Image;
        public string? Error;
        public double Ratio;
        public void Dispose()
        {
            Pending?.Cancel();
            Pending = null;
            Image?.Dispose();
            Image = null;
        }
    }

    private readonly Dictionary<Block, DiagramSlot> diagrams = new(ReferenceEqualityComparer.Instance);
    internal IDiagramRenderer DiagramRenderer { get; set; } = new DiagramRenderer();
    internal event Action? DiagramRequested;
    internal bool DarkDiagrams { get; private set; }

    internal void SetDiagramTheme(bool dark)
    {
        if (DarkDiagrams == dark)
        {
            // 미리보기에서 다시 시도한 뒤 원문 변경 없이 적용해도 본문 오류를 복구한다.
            if (!diagrams.TryGetValue(Editor.Current, out var current) || current.Error == null) return;
            current.Dispose();
            diagrams.Remove(Editor.Current);
        }
        else
        {
            DarkDiagrams = dark;
            foreach (var slot in diagrams.Values) slot.Dispose();
            diagrams.Clear();
        }
        ClearLayoutCache();
        Refresh(false);
    }

    private void PruneDiagrams()
    {
        if (diagrams.Count == 0) return;
        var current = new HashSet<Block>(Editor.Doc.Blocks.Where(b => b.IsMermaid), ReferenceEqualityComparer.Instance);
        foreach (var key in diagrams.Keys.Where(b => !current.Contains(b)).ToArray())
        {
            diagrams[key].Dispose();
            diagrams.Remove(key);
        }
    }

    private DiagramSlot? SlotFor(Block b)
    {
        if (!b.IsMermaid) return null;
        if (!diagrams.TryGetValue(b, out var slot)) diagrams[b] = slot = new DiagramSlot();
        return slot;
    }

    private async void LoadDiagram(Block block, DiagramSlot slot)
    {
        using var pending = new CancellationTokenSource();
        slot.Pending = pending;
        try
        {
            // 빈 블록이나 캐시 적중 시에도 그리는 중에 레이아웃을 바꾸지 않는다.
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            if (pending.IsCancellationRequested) return;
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
        catch (OperationCanceledException) { return; }
        catch (Exception) { slot.Error = "이미지를 표시하지 못했습니다."; }
        finally
        {
            if (slot.Pending == pending) slot.Pending = null;
        }
        if (pending.IsCancellationRequested) return;
        if (cache.Remove(block, out var old)) old.Layout.Dispose();
        arranged = null;
        Refresh(false);
    }

    private int? DiagramAt(Point point)
    {
        EnsureRows();
        if (diagrams.Count == 0) return null;
        int index = rows.FindIndex(r => r.Diagram != null && r.Box.Contains(point));
        return index >= 0 ? index : null;
    }

    private void DrawDiagram(Row row, DiagramSlot slot)
    {
        var b = row.Block;
        var rect = row.Box;
        var empty = string.IsNullOrWhiteSpace(b.Text);
        if (!empty && slot.Pending == null && slot.Image == null && slot.Error == null) LoadDiagram(b, slot);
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
