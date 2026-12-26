using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Oonmo;

public sealed partial class Editor
{
    // 한 시점의 두 표현을 연결한다. 실제 편집은 활성 문서에만 적용하고, 다른 표현은 필요할 때 만든다.
    // 실행 취소 기록에서 사라진 문서까지 붙잡지 않도록 문서 객체를 약한 키로 쓴다.
    private readonly ConditionalWeakTable<Document, SourceView> views = new();
    private (State Before, State After)? lastSwitch;
    public bool SourceMode => Doc.IsSource;
    public Document BodyDocument => SourceMode ? ViewOf(Doc).Body : Doc;
    public bool IsCurrent(Document? saved) => Doc == saved ||
        saved != null && views.TryGetValue(Doc, out var view) && (saved == view.Body || saved == view.Source);

    public void SetSourceMode(bool source)
    {
        if (source == SourceMode) return;
        using var batch = new ChangeBatch(this);
        FinishComposition();
        EndImeReplacement();
        EndTyping();
        var before = Snapshot;
        // 문법 기호나 빈 줄처럼 반대쪽에 정확한 위치가 없는 경우에도 왕복하면 선택을 복원한다.
        var after = lastSwitch is { } last && before == last.After ? last.Before : InMode(before, source);
        lastSwitch = (before, after);
        Snapshot = after;
    }

    public int MapPosition(Document previous, int offset) =>
        previous.IsSource == SourceMode ? offset : ViewOf(previous).Map(offset, SourceMode);

    private SourceView ViewOf(Document doc)
    {
        if (views.TryGetValue(doc, out var view)) return view;
        view = doc.IsSource ? new(ParseSource(doc), doc) : new(doc, ShowSource(doc));
        views.Add(view.Body, view);
        views.Add(view.Source, view);
        return view;
    }

    private State InMode(State state, bool source)
    {
        if (source == state.Doc.IsSource) return state;
        var view = ViewOf(state.Doc);
        int Map(int pos) => view.Map(pos, source, state.Anchor != state.Caret && pos == Math.Max(state.Anchor, state.Caret));
        return Selection(source ? view.Source : view.Body, Map(state.Anchor), Map(state.Caret));
    }

    // 화면의 UTF-16 위치는 개행 한 칸으로 통일하되 각 줄에 실제 줄 끝을 보관한다.
    private static Document ShowSource(Document body)
    {
        var images = new Dictionary<string, DocumentImage>(StringComparer.Ordinal);
        // 새 이미지가 먼저 나와도 기존 파일의 경로를 임시 이름으로 사용하지 않는다.
        foreach (var block in body.Blocks)
            foreach (var (_, image) in block.Content.Images())
                if (image.Data.IsEmpty) images.TryAdd(image.Target, image);
        var blocks = body.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            foreach (var (offset, image) in blocks[i].Content.Images())
            {
                string target = image.Target;
                // 같은 이름으로 가져온 서로 다른 이미지도 원문을 편집한 뒤 구별할 수 있어야 한다.
                if (images.TryGetValue(target, out var previous) &&
                    (previous.Data != image.Data || previous.Directory != image.Directory))
                {
                    var ext = Path.GetExtension(target);
                    int n = 2;
                    do target = $"{image.Target[..^ext.Length]}-{n++}{ext}";
                    while (images.ContainsKey(target));
                    blocks[i] = blocks[i].WithImage(offset, image with { Target = target });
                }
                images[target] = image with { Target = target };
            }
        }
        var prepared = blocks.ToImmutable();
        string raw = Markdown.WriteSource(ReferenceEquals(prepared, body.Blocks) ? body :
            body.WithBlocks(prepared));
        return Document.SourceLines(SplitSource(raw, ""), body.NewLine, [.. images.Values]);
    }

    private static ImmutableList<Block> SplitSource(string raw, string finalEol)
    {
        var lines = ImmutableList.CreateBuilder<Block>();
        int start = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] is not ('\r' or '\n')) continue;
            int end = i;
            if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n') i++;
            lines.Add(new(Kind.Body, Rich.Plain(raw[start..end]), raw[end..(i + 1)]));
            start = i + 1;
        }
        lines.Add(new(Kind.Body, Rich.Plain(raw[start..]), finalEol));
        return lines.ToImmutable();
    }

    private static Document ParseSource(Document source)
    {
        var body = Markdown.ReadFile(Markdown.Write(source));
        if (source.SourceImages.IsEmpty) return body;
        var images = source.SourceImages.ToDictionary(image => image.Target, StringComparer.Ordinal);
        var blocks = body.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
        {
            foreach (var (offset, image) in blocks[i].Content.Images())
                if (images.TryGetValue(image.Target, out var original))
                    blocks[i] = blocks[i].WithImage(offset, image with
                    {
                        Data = original.Data, Directory = original.Directory, DocumentName = original.DocumentName
                    });
        }
        return body.WithImageBindings(blocks.ToImmutable());
    }

    private State ReplaceSource(int from, int to, string text)
    {
        var (i, a) = Doc.Locate(from);
        var (j, b) = Doc.Locate(to);
        var first = Doc.Blocks[i];
        var last = Doc.Blocks[j];
        var lines = SplitSource(first.Text[..a] + text + last.Text[b..], last.Eol);
        var blocks = Doc.Blocks.ToBuilder();
        blocks.RemoveRange(i, j - i + 1);
        blocks.InsertRange(i, lines);
        string eol = Doc.Text.Length == 0 && lines.Count > 1 ? lines[0].Eol : Doc.NewLine;
        var next = Document.SourceLines(blocks.ToImmutable(), eol, Doc.SourceImages);
        int pos = next.Text.Length - (Doc.Text.Length - to);
        return new(next, pos, pos);
    }

    private sealed class SourceView(Document body, Document source)
    {
        public Document Body => body;
        public Document Source => source;
        private int[]? positions;

        public int Map(int offset, bool toSource, bool selectionEnd = false)
        {
            positions ??= Align();
            if (toSource)
            {
                if (selectionEnd && offset > 0 && body.Text[offset - 1] is not ('\n' or '\uFFFC'))
                    return Math.Min(positions[offset], positions[offset - 1] + 1);
                return positions[offset];
            }
            int found = Array.BinarySearch(positions, offset);
            int pos = found < 0 ? Math.Min(~found, body.Text.Length) : found;
            var (index, at) = body.Locate(pos);
            var block = body.Blocks[index];
            if (!block.IsMermaid || at == 0 || at == block.Length) return pos;
            return pos - at + (at > block.Length / 2 ? block.Length : 0);
        }

        // 서식 구간을 원문 순서대로 대응시킨다. 접힌 공백이나 이스케이프 문자는 가까운 글자에 맞춘다.
        private int[] Align()
        {
            var map = new int[body.Text.Length + 1];
            string raw = source.Text;
            int definition = 0;
            int pos = 0, at = Math.Min(raw.Length, body.Preamble.ReplaceLineEndings("\n").Length);
            for (int i = 0; i < body.Blocks.Count; i++)
            {
                // 표시 글자가 참조 이름과 같아도 숨은 정의 줄로 캐럿이 이동하지 않게 한다.
                while (definition < body.Definitions.Length && body.Definitions[definition].Before <= i)
                {
                    string gap = body.Definitions[definition++].Raw.ReplaceLineEndings("\n");
                    int index = raw.IndexOf(gap, at, StringComparison.Ordinal);
                    if (index >= 0) at = index + gap.Length;
                }
                var block = Markdown.ForWriting(body, i);
                // 문단 사이의 빈 줄 다음에 언어 이름이 있는 펜스가 와도 코드 본문부터 찾는다.
                while (at < raw.Length && raw[at] == '\n') at++;
                string margin = block.Margins.IsEmpty ? "" : block.Margins[0];
                // 글머리나 인용 기호만 쓰인 줄에는 본문의 캐럿 위치가 없다.
                if (margin.AsSpan().IndexOfAny('\r', '\n') >= 0)
                {
                    margin = margin.ReplaceLineEndings("\n");
                    int content = margin.LastIndexOf('\n') + 1;
                    if (raw.AsSpan(at).StartsWith(margin, StringComparison.Ordinal)) at += content;
                    margin = margin[content..];
                }
                if (block is { Kind: Kind.Code, IndentedCode: true, Source: not null })
                {
                    // 코드 안의 공백을 바깥 들여쓰기와 구분하려고 각 줄의 끝에서부터 맞춘다.
                    int first = block.Source.AsSpan().IndexOfAny('\r', '\n');
                    string line = first < 0 ? block.Source : block.Source[..first];
                    int match = raw.IndexOf(margin + line, at, StringComparison.Ordinal);
                    if (match >= 0) at = match;
                    foreach (var range in block.Text.AsSpan().Split('\n'))
                    {
                        int end = raw.IndexOf('\n', at);
                        if (end < 0) end = raw.Length;
                        for (int k = block.Text.AsSpan(range).Length; k >= 0; k--)
                            map[pos++] = Math.Max(at, end - k);
                        at = Math.Min(end + 1, raw.Length);
                    }
                    continue;
                }
                if (block.Kind == Kind.Code && raw.IndexOf('\n', at) is >= 0 and var start) at = start + 1;
                foreach (var (from, end, ink) in block.Content.Runs())
                {
                    var part = block.Text.AsSpan(from, end - from);
                    // 다음 문단에 같은 문자열이 있어도 지금 줄의 공백·개행부터 대응시킨다.
                    int bound = Math.Min(raw.Length - at, part.Length + 128);
                    var area = raw.AsSpan(at, bound);
                    if (area.IndexOf('\n') is >= 0 and var split && !part.Contains('\n')) area = area[..split];
                    if (ink.Image is { } image)
                    {
                        if (image.Reference is { } reference)
                        {
                            string syntax = reference.ReplaceLineEndings("\n");
                            int index = raw.IndexOf(syntax, at, StringComparison.Ordinal);
                            if (index >= 0)
                            {
                                map[pos++] = index;
                                at = index + syntax.Length;
                                continue;
                            }
                        }
                        int path = raw.AsSpan(at).IndexOf(image.Target);
                        if (path >= 0)
                        {
                            var prefix = raw.AsSpan(at, path);
                            int html = prefix.LastIndexOf("<img", StringComparison.OrdinalIgnoreCase);
                            int md = prefix.LastIndexOf("![");
                            map[pos++] = at + Math.Max(0, Math.Max(html, md));
                            at += path + image.Target.Length;
                            int close = raw.IndexOf(html > md ? '>' : ')', at);
                            if (close >= 0) at = close + 1;
                            continue;
                        }
                    }
                    int match = area.IndexOf(part);
                    if (match >= 0)
                    {
                        at += match;
                        for (int k = from; k < end; k++) map[pos++] = at++;
                        continue;
                    }
                    foreach (char c in part)
                    {
                        var window = raw.AsSpan(at, Math.Min(128, raw.Length - at));
                        int next = c == ' ' ? window.IndexOfAny(' ', '\n') : window.IndexOf(c);
                        if (next >= 0) at += next;
                        map[pos++] = at;
                        if (next >= 0) at++;
                    }
                }
                map[pos++] = at;
                if (block.Cell == null || block.Eol.Length != 0)
                {
                    if (block.Kind == Kind.Code && block.UnclosedFence == null && at < raw.Length)
                        at = raw.IndexOf('\n', at) is >= 0 and var close ? close + 1 : raw.Length;
                    if (at < raw.Length) at = raw.IndexOf('\n', at) is >= 0 and var line ? line + 1 : raw.Length;
                }
            }
            return map;
        }
    }
}
