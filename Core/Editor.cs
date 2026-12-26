using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Oonmo;

public sealed partial class Editor(Document initial, TimeProvider? timeProvider = null)
{
    // 직접 켜거나 끈 속성만 고정한다. 예를 들어 굵은 글자 사이에서 기울임을 켜고
    // 왼쪽 글자를 지우면 기울임은 남고 굵기는 새 경계에서 다시 결정된다.
    private readonly record struct TypingMarks(Mark On, Mark Off)
    {
        public Mark Resolve(Mark inherited) => (inherited | On) & ~Off;
        public TypingMarks Set(Mark mark, bool on) =>
            on ? new(On | mark, Off & ~mark) : new(On & ~mark, Off | mark);
    }

    private record State(Document Doc, int Anchor, int Caret, TypingMarks Pending = default, State? ImeReplacement = null)
    {
        // 표 밖으로 나가 선택을 넓혔다가 돌아오면 처음 누른 셀 위치에서 다시 이어 간다.
        public int? TableOrigin { get; init; }

        // 선택을 지운 직후의 임시 교체 정보는 실행 취소나 다시 실행으로 되살리지 않는다.
        public State WithoutImeReplacement() => ImeReplacement == null ? this : this with { ImeReplacement = null };
    }
    public event Action? Changed;

    // 편집 상태가 바뀌면 이 값을 교체한다. 알림을 받은 쪽은 그 시점에
    // 실행 취소 기록, 선택 영역, IME 조합 범위까지 모두 반영된 최종 상태를 읽는다.
    private State Snapshot
    {
        get;
        set
        {
            var before = field;
            field = value;
            PublishChange(before);
        }
    } = new(initial, 0, 0);

    // 한 명령의 여러 단계를 묶어 한 번만 알리되 실행 취소 단위는 유지한다.
    private int batchDepth;
    private void PublishChange(State before)
    {
        if (batchDepth == 0 && before != Snapshot) Changed?.Invoke();
    }

    private readonly ref struct ChangeBatch
    {
        private readonly Editor editor;
        private readonly State before;

        public ChangeBatch(Editor editor)
        {
            this.editor = editor;
            before = editor.Snapshot;
            editor.batchDepth++;
        }

        public void Dispose()
        {
            editor.batchDepth--;
            editor.PublishChange(before);
        }
    }

    private readonly LinkedList<State> undo = new();
    private readonly Stack<State> redo = new();
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private (State After, long Timestamp)? typing;
    private State? beforeComposition;

    public Document Doc => Snapshot.Doc;
    public int Anchor => Snapshot.Anchor;
    public int SelectionOrigin => Snapshot.TableOrigin ?? Anchor;
    public int Caret => Snapshot.Caret;
    public int Start => Math.Min(Anchor, Caret);
    public int End => Math.Max(Anchor, Caret);
    public bool HasSelection => Anchor != Caret;
    public string SelectedText => Doc.Text.AsSpan(Start, End - Start).Contains('\uFFFC') ||
        Doc.Text.AsSpan(Start, End - Start).Contains('\n') && Doc.Blocks.Any(b => b.Cell != null)
        ? CopySelection().PlainText : Doc.Text[Start..End];
    public int Row => Doc.Locate(Caret).Index;
    public Block Current => Doc.Blocks[Row];
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public (int Start, int End)? Composition { get; private set; }
    public (string Text, int Anchor, int Caret) CommittedInput
    {
        get
        {
            var s = beforeComposition ?? Snapshot;
            return (s.Doc.Text, s.Anchor, s.Caret);
        }
    }
    public Ink Style
    {
        get
        {
            // 조합 중에는 임시 캐럿 위치와 관계없이 조합을 시작한 자리의 서식을 표시한다.
            var state = beforeComposition ?? Snapshot;
            state = state.ImeReplacement ?? state;
            var (i, at) = state.Doc.Locate(Math.Min(state.Anchor, state.Caret));
            var line = state.Doc.Blocks[i];
            var styles = line.Content.Styles;
            if (state.Anchor != state.Caret)
            {
                if (line.Length == 0) return default;
                int end = Math.Min(line.Length, at + Math.Abs(state.Anchor - state.Caret));
                while (at + 1 < end && styles[at].Image != null) at++;
                return styles[Math.Min(at, line.Length - 1)] with { Image = null };
            }

            // 서식마다 양옆이 같을 때만 이어받는다. 블록 가장자리의 바깥쪽은 평문이다.
            // 직접 켠 서식은 커서를 옮길 때까지 우선하지만 링크는 항상 양옆에서 구한다.
            var left = at > 0 ? styles[at - 1] : default;
            var right = at < line.Length ? styles[at] : default;
            var common = left.Common(right);
            return common with { Marks = state.Pending.Resolve(common.Marks) };
        }
    }

    public void Select(int anchor, int caret, bool? includeTargetTable = null) =>
        Snapshot = Selection(Doc, anchor, caret, includeTargetTable);

    private static State Selection(Document doc, int anchor, int caret, bool? includeTargetTable = null)
    {
        anchor = Math.Clamp(anchor, 0, doc.Text.Length);
        caret = Math.Clamp(caret, 0, doc.Text.Length);
        if (doc.IsSource) return new(doc, anchor, caret);
        var (i, a) = doc.Locate(anchor);
        var (j, b) = anchor == caret ? (i, a) : doc.Locate(caret);
        var first = doc.Blocks[i];
        var last = doc.Blocks[j];

        // 본문에서는 그림 안의 원문을 부분 선택하거나 보이지 않는 위치에 입력하지 않는다.
        static int Edge(Block block, int pos, int offset, bool right) =>
            block.IsMermaid && offset > 0 && offset < block.Length
                ? pos - offset + (right ? block.Length : 0) : pos;
        (anchor, caret) = (Edge(first, anchor, a, anchor > caret), Edge(last, caret, b, caret > anchor));
        if (i != j && (first.Cell != null || last.Cell != null))
            return SelectAcrossTables(doc, anchor, caret, i, j, includeTargetTable);
        return new(doc, anchor, caret);
    }

    // 새로 입력한 글자만 검사한다. 기존 원문과 이미지의 자리 표시자는 그대로 둔다.
    // 한 글자를 한 글자로 바꿔 조합 범위와 복사한 서식의 UTF-16 위치를 유지한다.
    private static string CleanInput(string text, Rich? fragment = null)
    {
        char[]? changed = null;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '\r' or '\n' or '\t') continue;
            if (char.IsControl(c) || c == '\uFFFC' && fragment?.Styles[i].Image == null)
                (changed ??= text.ToCharArray())[i] = '\uFFFD';
        }
        return changed == null ? text : new string(changed);
    }

    public void ApplyMermaid(string source)
    {
        if (SourceMode) return;
        source = CleanInput(source).ReplaceLineEndings("\n");
        var block = Current;
        if (block.IsMermaid)
        {
            if (block.Text == source) return;
            int at = Doc.Start(Row);
            Apply(new(Doc.Change(Row, 1, block.Edit(Rich.Plain(source))), at, at + source.Length));
            return;
        }
        var diagram = new Block(Kind.Code, Rich.Plain(source), "", Language: "mermaid");
        if (Doc.Blocks[Doc.Locate(Start).Index].Kind == Kind.Code)
        {
            int at = Doc.Start(Row) + block.Length + 1;
            Apply(new(Doc.Change(Row, 1, block with { Eol = ParagraphGap }, diagram with { Eol = block.Eol }),
                at, at + source.Length));
        }
        else Paste(new Document([diagram], Doc.NewLine));
    }
    public void Move(int target, bool extend = false)
    {
        if (!extend) Select(target, target);
        else if (target != Caret)
        {
            // Shift+방향키로 표에 들어가면 한 번에 표를 더하거나 뺀다.
            bool expanding = target > Math.Max(Caret, SelectionOrigin) || target < Math.Min(Caret, SelectionOrigin);
            Select(SelectionOrigin, target, expanding);
        }
    }

    public DocumentImage? SelectedImage
    {
        get
        {
            if (End - Start != 1) return null;
            var (index, offset) = Doc.Locate(Start);
            var block = Doc.Blocks[index];
            return offset < block.Length ? block.Content.Styles[offset].Image : null;
        }
    }

    public void InsertImages(IReadOnlyList<DocumentImage> images)
    {
        if (SourceMode || images.Count == 0 || Composition != null) return;
        Paste(new Document([.. images.Select(image => new Block(Kind.Body, image.AsRich(), ParagraphGap))], Doc.NewLine));
    }

    public void EditImage(DocumentImage image)
    {
        if (SelectedImage is not { } old || image == old || Composition != null) return;
        var (index, offset) = Doc.Locate(Start);
        var edited = Doc.Blocks[index].WithImage(offset, image);
        Apply(Snapshot with { Doc = Doc.Change(index, 1, edited) });
    }

    // 디스크에 기록한 이미지 경로와 닫는 펜스를 반영하되 저장 자체는 편집 기록을 만들지 않는다.
    public void AcceptSavedDocument(Document original, Document written)
    {
        if (!IsCurrent(original) || ReferenceEquals(original, written) || written.Text != original.Text) return;
        var state = InMode(Snapshot, false) with { Doc = written };
        Snapshot = InMode(state, SourceMode);
    }

    // 검색할 때와 같은 문서에만 적용한다. 여러 블록을 고쳐도 실행 취소와 알림은 한 번이다.
    public int ReplaceMatches(SearchResults results, string replacement, int? index = null)
    {
        if (Composition != null || !ReferenceEquals(Doc, results.Source) || replacement.AsSpan().ContainsAny('\r', '\n'))
            return 0;
        var (document, count, caret) = results.Replace(SourceMode ? replacement : CleanInput(replacement), index);
        if (count != 0) Apply(new(document, caret, caret));
        return count;
    }

    public void EndTyping() => typing = null;

    private void Apply(State next, bool typed = false)
    {
        if (next == Snapshot) return;
        lastSwitch = null;
        // 직전 입력이 남긴 상태에서 그대로 이어 쓸 때만 첫 글자 직전의 기록을 공유한다.
        // 커서를 옮겼다가 돌아오면 새 상태이고, 조합 미리보기를 걷어 내면 원래 상태다.
        long now = typed ? clock.GetTimestamp() : 0;
        bool continued = typed && typing is { } last && ReferenceEquals(last.After, Snapshot) &&
            clock.GetElapsedTime(last.Timestamp, now) < TimeSpan.FromSeconds(1);
        if (!continued)
        {
            undo.AddLast(Snapshot.WithoutImeReplacement());
            if (undo.Count > 256) undo.RemoveFirst();
        }
        typing = typed ? (next, now) : null;
        redo.Clear();
        Snapshot = next;
    }
    public void Undo()
    {
        EndTyping();
        if (undo.Last is not { } old) return;
        var previous = InMode(old.Value, SourceMode);
        redo.Push(Snapshot.WithoutImeReplacement());
        undo.RemoveLast();
        Snapshot = previous;
    }
    public void Redo()
    {
        EndTyping();
        if (!redo.TryPeek(out var next)) return;
        var restored = InMode(next, SourceMode);
        redo.Pop();
        undo.AddLast(Snapshot);
        Snapshot = restored;
    }

    private string ParagraphGap => Doc.NewLine + Doc.NewLine;

    private State DeleteAcrossCode(int i, int a, int j, int b, int from)
    {
        var first = Doc.Blocks[i];
        var last = Doc.Blocks[j];
        int count = j - i + 1;
        // 코드 옆의 빈 본문은 지울 수 있지만 경계만 지워서 코드와 본문을 합치지는 않는다.
        if (a == first.Length && b == 0 && j == i + 1)
        {
            if (first is { Kind: Kind.Body, Length: 0 }) return new(Doc.Change(i, 1, []), from, from);
            if (last is { Kind: Kind.Body, Length: 0 })
                return new(Doc.Change(i, 2, first with { Eol = last.Eol }), from, from);
            return Snapshot;
        }

        // 선택 밖에 남은 조각은 각자의 블록 종류와 언어를 유지한다.
        var left = a == first.Length ? first : a == 0 ? null : first.Edit(first.Content.Slice(0, a));
        var right = b == 0 ? last : b == last.Length ? null : last.Edit(last.Content.Tail(b));
        if (right != null) right = right with { Path = Doc.AfterRemoval(left == null ? i : i + 1, j).Path };
        if (left == null)
            return new(Doc.Change(i, count, right ?? new Block(Kind.Body, Rich.Plain(""), last.Eol)), from, from);
        if (right == null) return new(Doc.Change(i, count, left with { Eol = last.Eol }), from, from);
        return new(Doc.Change(i, count, left, right), from, from);
    }

    // 도표는 한 덩어리로 선택된다. 양 끝에 걸쳤을 뿐 선택에 포함되지 않은 도표는 제외한다.
    private (int First, int From, int Last, int To) TrimDiagramEdges(int first, int from, int last, int to)
    {
        if (first < last && from == Doc.Blocks[first].Length && Doc.Blocks[first].IsMermaid)
        {
            first++;
            from = 0;
        }
        if (first < last && to == 0 && Doc.Blocks[last].IsMermaid)
            to = Doc.Blocks[--last].Length;
        return (first, from, last, to);
    }

    // 도표의 코드는 나누지 않는다. 앞에 삽입하면 첫 블록이 목록·인용의 시작을 넘겨받고
    // 도표는 같은 항목을 이어 간다. 뒤에 삽입할 때는 도표가 시작 경계를 그대로 갖는다.
    private State InsertBesideDiagram(int index, bool before, IReadOnlyList<Block> parts, bool followImage = false)
    {
        var diagram = Doc.Blocks[index];
        var continuation = diagram.Path.Continued();
        var blocks = new List<Block>();
        if (!before) blocks.Add(diagram with { Eol = ParagraphGap });
        foreach (var part in parts)
        {
            var path = blocks.Count == 0 ? diagram.Path : continuation;
            blocks.Add(part with { Path = [.. path, .. part.Path] });
        }
        int row = index + blocks.Count - 1;
        int offset = blocks[^1].Length;
        if (before)
        {
            blocks[^1] = blocks[^1] with { Eol = ParagraphGap };
            blocks.Add(diagram with { Path = continuation });
        }
        else if (followImage)
        {
            // 그림 뒤에 같은 항목의 본문이 있을 때만 그 문단을 재사용한다.
            row++;
            offset = 0;
            if (index + 1 == Doc.Blocks.Count || Doc.Blocks[index + 1] is not { Leaf: Kind.Body } next ||
                !next.Path.SequenceEqual(continuation))
            {
                blocks[^1] = blocks[^1] with { Eol = ParagraphGap };
                blocks.Add(new(Kind.Body, Rich.Plain(""), "") { Path = continuation });
            }
        }
        blocks[^1] = blocks[^1] with { Eol = diagram.Eol };
        var doc = Doc.Change(index, 1, blocks);
        int at = doc.Start(row) + offset;
        return new(doc, at, at);
    }

    private State Replace(string text, bool lineBreak = false) => Replace(Start, End, text, lineBreak);

    private State Replace(int from, int to, string text, bool lineBreak = false, string? newLine = null)
    {
        if (SourceMode) return ReplaceSource(from, to, text);
        var doc = PasteTarget(newLine);
        var (i, a) = doc.Locate(from);
        var (j, b) = doc.Locate(to);
        var first = doc.Blocks[i];
        var last = doc.Blocks[j];
        // 도표 가장자리에서 선택한 경우 실제로 교체할 첫 블록이나 마지막 블록이 표일 수 있다.
        // 이때 일반 문단처럼 양 끝을 합치면 셀 일부만 남고 도표 원문도 바뀔 수 있다.
        var range = TrimDiagramEdges(i, a, j, b);
        if (doc.Blocks[range.First].Cell != null || doc.Blocks[range.Last].Cell != null)
            return ReplaceCells(range.First, range.From, range.Last, range.To,
                Rich.Plain(text, lineBreak ? default : Style));
        // 길이가 0인 구분선도 같은 항목의 다른 블록과 함께 잘라내면 선택에 포함된다.
        // 양 끝의 빈 조각으로 남기면 제자리에 붙여넣을 때 구분선이 중복된다.
        if (HasSelection && text.Length == 0 && i < j && a == 0 && b == last.Length &&
            (first.Kind == Kind.Rule || last.Kind == Kind.Rule && !doc.Blocks[j - 1].IsList) &&
            first.Path is [.., { Kind: ContainerKind.Item, IsStart: false }] && j < doc.SubtreeEnd(i))
        {
            var blank = new Block(Kind.Body, Rich.Plain(""), last.Eol) { Path = first.Path };
            return new(doc.Change(i, j - i + 1, blank), from, from);
        }
        if (i < j && !first.IsMermaid && !last.IsMermaid && (first.Kind == Kind.Code || last.Kind == Kind.Code))
        {
            // 일반 입력도 IME의 선택 교체와 같이 삭제 후 남은 블록에 입력한다.
            // 중간 문서는 화면이나 실행 취소 기록에 따로 노출하지 않는다.
            var deleted = DeleteAcrossCode(i, a, j, b, from);
            if (text.Length == 0) return deleted;
            doc = deleted.Doc;
            (i, a) = doc.Locate(from);
            (j, b) = (i, a);
            first = last = doc.Blocks[i];
        }
        else if (text.Length == 0 && i < j)
        {
            if (a == 0 && b == 0)
                return new(doc.Change(i, j - i, []), from, from);
            if (a == first.Length && b == last.Length)
                return new(doc.Change(i, j - i + 1, first with { Eol = last.Eol }), from, from);
        }
        int insertion = from;
        if (i < j && (range.First != i || range.Last != j))
        {
            if (range.First == j && last.IsMermaid && b == 0)
            {
                if (text.Length == 0) return Snapshot;
                var between = new Block(Kind.Body, Rich.Plain(text), ParagraphGap);
                int end = to + text.Length;
                return new(doc.Change(j, 0, between), end, end);
            }
            if (range.First != i) insertion++;
            (i, a, j, b) = range;
            first = doc.Blocks[i];
            last = doc.Blocks[j];
        }
        if (first.IsMermaid && from == to)
            return InsertBesideDiagram(i, a < first.Length, [new(Kind.Body, Rich.Plain(text), "")]);
        if (first.IsMermaid) first = first.As(Kind.Body);
        var prefix = first.Content.Slice(0, a);
        var suffix = last.Content.Tail(b);
        var blocks = new List<Block>();
        if (first.Kind == Kind.Rule)
        {
            // 선택 없이 입력하면 구분선과 새 문단을 한 번의 편집으로 기록한다.
            if (from == to && text.Length > 0)
            {
                blocks.Add(first with { Eol = ParagraphGap });
                first = first with { Path = first.Path.Continued() };
                insertion++;
            }
            first = first.As(Kind.Body);
        }
        var ink = text.Length == 0 || lineBreak || first.Kind == Kind.Code ? default : Style;
        string[] lines = lineBreak || first.Kind == Kind.Code ? [text] : text.Split('\n');
        for (int k = 0; k < lines.Length; k++)
        {
            var content = Rich.Plain(lines[k], ink);
            if (k == 0) content = prefix + content;
            bool final = k == lines.Length - 1;
            if (final) content += suffix;
            var row = k == 0 ? first : first.IsList ? Sibling(first) :
                new Block(Kind.Body, Rich.Plain(""), "") { Path = first.Path.Continued() };
            blocks.Add(row.Edit(content) with { Eol = final ? last.Eol : row.IsList ? ListItemGap(i) : doc.NewLine + doc.NewLine });
        }
        int pos = insertion + text.Length;
        return new(doc.Change(i, j - i + 1, blocks), pos, pos, i == j ? Snapshot.Pending : default);
    }

    // 일부 IME는 조합 문자를 보내기 전에 선택 영역부터 삭제한다. 조합을 취소해도
    // 삭제한 내용은 되살리지 않고, 실행 취소 시에는 삭제와 첫 조합 확정을 함께 되돌린다.
    public void BeginImeReplacement()
    {
        if (!HasSelection || Composition != null) return;
        var deleted = Replace("");
        // 보호된 블록 경계만 선택했다면 조합을 취소해도 되돌릴 삭제가 없다.
        if (ReferenceEquals(deleted, Snapshot)) return;
        Apply(deleted with { ImeReplacement = Snapshot.WithoutImeReplacement() });
    }

    public void EndImeReplacement() => Snapshot = Snapshot.WithoutImeReplacement();

    // 표나 목록을 먼저 삭제하면 그 자리가 다른 셀이나 문단으로 바뀔 수 있다.
    // 미리보기와 확정은 일반 입력처럼 원래 선택 범위에 적용하고, 취소할 때만 삭제 직후로 돌아간다.
    private void ReplaceComposition(string text)
    {
        if (Snapshot.ImeReplacement is { } selected) Snapshot = selected;
        Snapshot = Replace(text);
    }

    public void Compose(string text, int a, int b)
    {
        using var batch = new ChangeBatch(this);
        CancelComposition();
        if (text.Length == 0) return;
        // 입력기에 따라 선택 영역 삭제 요청 없이 바로 조합 문자가 들어오기도 한다.
        if (HasSelection) BeginImeReplacement();
        beforeComposition = Snapshot;
        ReplaceComposition(SourceMode ? text : CleanInput(text));
        int from = Caret - text.Length;
        Composition = (from, from + text.Length);
        Select(from + Math.Clamp(a, 0, text.Length), from + Math.Clamp(b, 0, text.Length));
    }
    public void CancelComposition()
    {
        if (beforeComposition is not { } original) return;
        beforeComposition = null;
        Composition = null;
        Snapshot = original;
    }
    public void FinishComposition()
    {
        if (Composition is { } c) Insert(Doc.Text[c.Start..c.End]);
    }
    public void Insert(string text, bool shortcuts = true)
    {
        using var batch = new ChangeBatch(this);
        CancelComposition();
        if (text == "" && !HasSelection) return;
        string? newLine = !shortcuts && EmptyBody ? Markdown.FirstNewLine(text, Doc.NewLine) : null;
        if (!SourceMode) text = CleanInput(text).ReplaceLineEndings("\n");
        bool typed = shortcuts && text.Length > 0 && !text.AsSpan().ContainsAny('\r', '\n');
        if (Snapshot.ImeReplacement != null) ReplaceComposition(text);
        else Apply(Replace(Start, End, text, newLine: newLine), typed && !HasSelection);
        if (typed && !SourceMode) InputRule();
    }

    // 클립보드에는 선택한 내용과 서식만 담는다.
    // 원본 파일에서만 의미가 있는 소스 범위는 복사하지 않는다.
    public Document CopySelection()
    {
        var (first, from) = Doc.Locate(Start);
        var (last, to) = Doc.Locate(End);
        (first, from, last, to) = TrimDiagramEdges(first, from, last, to);
        if (first < last && to == 0 && Doc.Blocks[last - 1].IsList)
            to = Doc.Blocks[--last].Length;
        var blocks = ImmutableList.CreateBuilder<Block>();
        int cut = Doc.Blocks[first].Path.Length;
        for (int i = first + 1; i <= last; i++) cut = Math.Min(cut, Doc.Blocks[i].Path.Shared());
        var head = Doc.Blocks[first];
        if (head.Cell != null && TableRange.At(Doc, first).End > last) cut = head.Path.Length - 1;
        // 항목의 시작을 복사할 때만 글머리를 가져온다. 후속 문단과 자식 블록은 부모를 제외한다.
        else if (head.ItemLevel >= 0 && cut >= head.ItemLevel && head.Path[head.ItemLevel].IsStart &&
            head.Path.Shared() > 0) cut = head.ItemLevel - 1;
        else cut = Math.Min(cut, head.Path.Shared());
        if (cut > 0 && head.Path[cut - 1].Kind == ContainerKind.List) cut--;
        var open = Doc.OpenAt(first);
        ImmutableArray<PathStep> Fragment(int i)
        {
            var path = (i == first ? open : Doc.Blocks[i].Path)[cut..];
            if (i == first && path is [{ List: { Ordered: true } info }, ..] && head.ItemLevel >= 0)
                path = path.SetItem(0, PathStep.ListStart(info with { First = head.Markers.First(m => m.Level == cut + 1).Number }));
            return path;
        }
        string CopiedGap(int i)
        {
            if (i == last) return "";
            bool wide = Spacing.Before[i + 1]?.Loose ?? !Doc.Blocks[i].IsList;
            return wide ? ParagraphGap : Doc.NewLine;
        }
        TableRange? table = null;
        bool fullTable = false;
        for (int i = first; i <= last; i++)
        {
            var block = Doc.Blocks[i].DetachReferences();
            int a = i == first ? from : 0, b = i == last ? to : block.Length;
            if (block.Cell is { } cell)
            {
                if (table == null || i >= table.Value.End)
                {
                    var region = TableRange.At(Doc, i);
                    table = region;
                    fullTable = (first < region.Start || first == region.Start && from == 0) &&
                        (last >= region.End || last == region.End - 1 && to == Doc.Blocks[region.End - 1].Length);
                }
                if (fullTable)
                {
                    bool rowEnd = cell.Column == table.Value.Columns - 1;
                    blocks.Add(block with { Source = null, Margins = [], Path = Fragment(i), Divider = null, Extra = null,
                        Eol = !rowEnd || i == last ? "" : i + 1 == table.Value.End ? CopiedGap(i) : Doc.NewLine });
                    continue;
                }
                // 표 일부만 복사할 때에는 선택한 셀의 서식을 유지한 채 열 사이를 탭으로 잇는다.
                if (i > first && cell.Column > 0)
                {
                    var line = blocks[^1];
                    blocks[^1] = line.Edit(line.Content + Rich.Plain("\t") + block.Content.Slice(a, b - a))
                        with { Eol = i == last ? "" : ParagraphGap };
                    continue;
                }
                block = block.As(Kind.Body);
            }
            // 제목이나 할 일 항목의 일부만 복사하면 붙여넣을 문단의 서식을 유지한다.
            if (first == last && (a != 0 || b != block.Length)) block = block.As(Kind.Body);
            blocks.Add(block with
            {
                Content = block.Content.Slice(a, b - a), Source = null, Lines = [], Margins = [],
                Path = first == last && (a != 0 || b != block.Length) ? [] :
                    Doc.Blocks[i].Cell != null ? Fragment(i)[..^1] : Fragment(i),
                Eol = CopiedGap(i)
            });
        }
        return new Document(blocks.ToImmutable(), Doc.NewLine)
        {
            StartsInline = from > 0 || first == last && to < Doc.Blocks[last].Length,
            EndsInline = to < Doc.Blocks[last].Length || first == last && from > 0
        };
    }

    private bool EmptyBody => !SourceMode && Doc.Preamble.Length == 0 && Doc.Definitions.IsEmpty &&
        Doc.Blocks is [{ Kind: Kind.Body, Length: 0, Eol: "", Path.IsEmpty: true }];

    // 첫 붙여넣기의 개행 선택도 같은 실행 취소 단위에 포함한다.
    private Document PasteTarget(string? newLine) => newLine != null && newLine != Doc.NewLine && EmptyBody
        ? new Document(Doc.Blocks, newLine) : Doc;

    public void Paste(string text)
    {
        if (SourceMode) { Insert(text, false); return; }
        // 탭과 공백만 있으면 파서가 빈 줄로 건너뛰므로 그대로 입력한다.
        if (!text.AsSpan().ContainsAnyExcept(' ', '\t') ||
            Doc.Blocks[Doc.Locate(Start).Index] is { Kind: Kind.Code, IsMermaid: false })
        {
            Insert(text, false);
            return;
        }
        // 파싱 전에 새로 들어온 원문만 통일해야 표 구분선과 코드 내부에도 같은 개행이 남는다.
        string newLine = EmptyBody ? Markdown.FirstNewLine(text, Doc.NewLine) : Doc.NewLine;
        text = CleanInput(text).ReplaceLineEndings(newLine);
        if (EmptyBody && text.StartsWith("---", StringComparison.Ordinal) &&
            Markdown.ReadFile(text) is { Frontmatter: not null } document)
        {
            Apply(new(document, document.Text.Length, document.Text.Length));
            return;
        }
        var paste = Markdown.ReadFragment(text);
        if (EmptyBody && !paste.Definitions.IsEmpty)
        {
            var parsed = Markdown.ReadFile(text);
            Apply(new(parsed, parsed.Text.Length, parsed.Text.Length));
            return;
        }
        // 양쪽에 공백을 둔 단독 기호(예: " + ")는 빈 목록이나 인용으로 바꾸지 않는다.
        bool paddedMarker = paste.Blocks is [{ Kind: Kind.Bullet or Kind.Quote, Length: 0 }] &&
            text is [' ' or '\t', .., ' ' or '\t'] && text.AsSpan().Trim(" \t").Length == 1;
        if (paddedMarker || paste.Blocks is [{ Kind: Kind.Body }] && paste.Text == text)
            Insert(text, false);
        else Paste(paste, focusTable: false, newLine);
    }

    public void Paste(Document paste) => Paste(paste, focusTable: false);

    private void Paste(Document paste, bool focusTable, string? newLine = null)
    {
        if (SourceMode) { Insert(paste.PlainText, false); return; }
        var blocks = paste.Blocks.ToBuilder();
        for (int k = 0; k < blocks.Count; k++)
        {
            var block = blocks[k] = blocks[k].DetachReferences();
            var content = block.Content.CopyKeycaps();
            string text = CleanInput(block.Text, content);
            if (text != block.Text) blocks[k] = block.Edit(content with { Text = text });
            else if (content != block.Content) blocks[k] = block with { Content = content };
        }
        var (i, a) = Doc.Locate(Start);
        var (j, b) = Doc.Locate(End);
        var first = Doc.Blocks[i];
        var last = Doc.Blocks[j];
        // 선택 범위에 양 끝의 표가 통째로 들어가면 일반 블록처럼 교체한다.
        if (i < j && (first.Cell == null || a == 0 && first.Cell.First) &&
            (last.Cell == null || b == last.Length && TableRange.At(Doc, j).End == j + 1))
        {
            if (first.Cell != null) first = first.As(Kind.Body);
            if (last.Cell != null) last = last.As(Kind.Body);
        }
        if (first.Cell != null || last.Cell != null)
        {
            // 셀 안에 붙여넣은 여러 문단은 셀 내부 줄바꿈으로, 이미지 파일은 나란히 둔다.
            var content = Rich.Plain("");
            bool pictures = paste.Blocks.All(block => block.IsImageParagraph);
            for (int k = 0; k < paste.Blocks.Count; k++)
            {
                var part = blocks[k];
                if (k > 0 && !pictures) content += Rich.Plain(part.Cell is { Column: > 0 } ? "\t" : "\n");
                content += part.Content;
            }
            (i, a, j, b) = TrimDiagramEdges(i, a, j, b);
            Apply(ReplaceCells(i, a, j, b, content));
            return;
        }
        var target = first.Path;
        bool separateFirst = paste.Blocks[0].IsImageParagraph && !paste.StartsInline;
        bool separateLast = paste.Blocks[^1].IsImageParagraph && !paste.EndsInline;
        newLine ??= EmptyBody ? paste.NewLine : Doc.NewLine;
        // 내부 복사본은 마크다운 파싱을 거치지 않고 블록 사이의 간격을 직접 가져온다.
        if (paste.NewLine != newLine)
            for (int k = 0; k < blocks.Count; k++)
                blocks[k] = blocks[k] with { Eol = blocks[k].Eol.ReplaceLineEndings(newLine) };
        if (!HasSelection && first.IsMermaid)
        {
            Apply(InsertBesideDiagram(i, a < first.Length, blocks, separateLast));
            return;
        }
        bool images = separateFirst && separateLast && paste.Blocks.All(block => block.IsImageParagraph);
        bool afterRule = !HasSelection && first.Kind == Kind.Rule;
        bool insertAfter = afterRule || images && first is { Kind: Kind.Code, IsMermaid: false } ||
            (images || focusTable) && !HasSelection && first.IsList && a == first.Length && Doc.SubtreeEnd(i) > i + 1;
        if (insertAfter)
        {
            // 구분선 바로 뒤에 붙여넣고, 목록 끝에 삽입할 때는 마지막 자식까지 보존한다.
            target = target.Continued();
            i = j = first.IsList && !afterRule ? Doc.SubtreeEnd(i) - 1 : i;
            first = last = Doc.Blocks[i];
            a = b = first.Length;
        }
        else if (first is { Kind: Kind.Code, IsMermaid: false }) { Insert(paste.PlainText, false); return; }
        if (first.IsMermaid && a == 0 && End > Start) first = first.As(Kind.Body);

        Block Before(Block left, Block right) =>
            left with { Eol = left.IsList && right.IsList ? Doc.NewLine : ParagraphGap };

        // 인용문을 잘라낸 자리에 다시 붙일 때 빈 인용과 붙여넣은 인용을 중복해서 열지 않는다.
        if (!insertAfter && i == j && first is { Kind: Kind.Quote, Length: 0 })
        {
            foreach (var step in blocks[0].Path)
            {
                if (step.Kind != ContainerKind.Quote || target is not [.., { Kind: ContainerKind.Quote, IsStart: true }]) break;
                target = target[..^1];
            }
        }
        // 이미 서식이 있는 블록을 항목 맨 앞에 삽입할 때는 체크박스를 첫 줄에 남긴다.
        bool keepTask = a == 0 && first.Kind == Kind.Task && !blocks[0].IsList && blocks[0].Kind != Kind.Body;
        if (!insertAfter && first.IsList && blocks[0].IsList)
        {
            // 붙여넣을 첫 목록은 현재 항목의 깊이에서 시작하고 내부의 상대 깊이는 유지한다.
            var parent = first.Path[..^2];
            for (int k = 0; k < blocks.Count; k++)
                blocks[k] = blocks[k] with
                {
                    Path = [.. (k == 0 && a == 0 ? parent : parent.Continued()), .. blocks[k].Path]
                };
            if (!HasSelection && a == first.Length && a > 0)
            {
                // 기존 항목과 자손은 남겨 두고 그 뒤에 새 형제만 삽입한다.
                // 구분 간격이 달라질 때만 마지막 블록의 줄 끝을 따로 바꾼다.
                int end = Doc.SubtreeEnd(i);
                var tail = Doc.Blocks[end - 1];
                blocks[^1] = blocks[^1] with { Eol = tail.Eol };
                var before = Before(tail, blocks[0]);
                var doc = tail.Eol == before.Eol ? Doc : Doc.Change(end - 1, 1, before);
                var inserted = doc.Change(end, 0, blocks);
                int at = inserted.Start(end) + paste.Text.Length;
                Apply(new(inserted, at, at));
                return;
            }
        }
        // 항목 끝에서 삽입하면 first는 마지막 자식이다. 도표 뒤에서도 원래 항목의 경로를 잇는다.
        else if (!target.IsEmpty && (insertAfter || !first.IsMermaid))
        {
            if (keepTask) target = target.Continued();
            for (int k = 0; k < blocks.Count; k++)
                blocks[k] = blocks[k] with
                {
                    Path = [.. (k == 0 && a == 0 ? target : target.Continued()), .. blocks[k].Path]
                };
        }
        // 일반 문단 조각만 주변 글자와 잇는다. 양 끝의 종류는 합치기 전의 조각에서 판단한다.
        int pasteStart = i;
        if (!insertAfter && paste.Blocks[0].Kind == Kind.Body && paste.Blocks[0].Path.IsEmpty &&
            !separateFirst && !first.IsMermaid)
        {
            if (a > 0 || first.Kind is not (Kind.Rule or Kind.Body))
                blocks[0] = first.Edit(first.Content.Slice(0, a) + blocks[0].Content) with { Eol = blocks[0].Eol };
        }
        else if (a > 0 || insertAfter || keepTask)
        {
            var left = a == first.Length ? first : first.Edit(first.Content.Slice(0, a));
            blocks.Insert(0, Before(left, blocks[0]));
            pasteStart++;
        }
        if (b < last.Length)
        {
            var tail = blocks[^1];
            if (paste.Blocks[^1].Kind == Kind.Body && paste.Blocks[^1].Path.IsEmpty && !separateLast && !last.IsMermaid)
                blocks[^1] = tail.Edit(tail.Content + last.Content.Tail(b));
            else
            {
                var right = b == 0 ? last : last.Edit(last.Content.Tail(b));
                blocks[^1] = Before(tail, right);
                if (i == j && !target.IsEmpty && !(first.IsList && paste.Blocks[0].IsList))
                    right = right with { Path = target.Continued() };
                if (i < j) right = right with { Path = Doc.AfterRemoval(i + 1, j).Path };
                // 남은 형제 항목은 원래 기호와 표시 번호로 다시 연다. 같은 기호라면
                // JoinLists가 붙여넣은 목록과 합쳐서 번호를 이어 준다.
                int shared = right.Path.Shared();
                if (shared > 0 && right.Path[shared - 1].Kind == ContainerKind.List)
                {
                    var marker = last.Markers.First(m => m.Level == shared);
                    var list = PathStep.ListStart(new(marker.Symbol, marker.Number));
                    right = right with { Path = right.Path.SetItem(shared - 1, list) };
                }
                blocks.Add(Doc.Reconnect(j, right, blocks[^1]));
            }
        }
        // 그림 뒤에 이어 쓸 문단이 없으면 빈 본문을 같은 편집 명령으로 만든다.
        bool follow = separateLast && b == last.Length;
        if (follow && (j + 1 == Doc.Blocks.Count || Doc.Blocks[j + 1].Kind != Kind.Body))
        {
            blocks[^1] = blocks[^1] with { Eol = newLine + newLine };
            // 다음 항목과 이어진 목록이나 인용을 그림 뒤의 빈 문단이 끊지 않게 한다.
            bool continuePath = (insertAfter || images && first.InList) &&
                j + 1 < Doc.Blocks.Count && Doc.Blocks[j + 1].Path.Shared() > 0;
            blocks.Add(new(Kind.Body, Rich.Plain(""), "") { Path = continuePath ? target.Continued() : [] });
            follow = false;
        }
        blocks[^1] = blocks[^1] with { Eol = last.Eol };
        var next = PasteTarget(newLine).Change(i, j - i + 1, blocks);
        if (focusTable)
        {
            int head = next.Start(pasteStart);
            Apply(new(next, head, head));
            return;
        }
        // 새 블록 경계까지 지나서, 선택 영역 뒤에 남아 있던 글자 바로 앞에 놓는다.
        int pos = follow ? next.Start(i + blocks.Count)
            : next.Start(i + blocks.Count - 1) + blocks[^1].Length - (last.Length - b);
        Apply(new(next, pos, pos));
    }

    private static readonly Regex InlineEnd = new(
        @"(?<token>\*\*|~~|`|(?<!\*)\*(?!\*))(?<body>\S(?:.*?\S)?)\k<token>$");

    private static (int Start, string Token)? InlineShortcut(Rich value, int at)
    {
        string text = value.Text;
        // 주소 안의 별표 등이 뒤 문장의 여는 기호로 잡히지 않게 단축키 검사에서만 가린다.
        // 주소 바깥에 직접 친 닫는 기호와 글자 위치는 그대로 둔다.
        char[]? masked = null;
        void Mask(int start, int end)
        {
            for (int i = start; i < end; i++)
                if (text[i] is '*' or '_' or '~' or '`') (masked ??= text.ToCharArray())[i] = 'x';
        }
        foreach (var (start, end, ink) in value.Runs())
        {
            if (start >= at) break;
            if (ink.Target is { AutoLink: true }) Mask(start, Math.Min(end, at));
            if (ink.HasLinkSyntax || ink.Image != null || ink.Has(Mark.Code)) continue;
            foreach (var url in PlainUrl.Find(text, start, end))
            {
                if (url.Start >= at) break;
                if (at <= url.End && text[at - 1] != '`') return null;
                Mask(url.Start, at > url.LiteralEnd ? url.LiteralEnd : Math.Min(url.End, at - 1));
            }
        }
        if (masked != null) text = new string(masked);

        if (text[at - 1] != '_')
        {
            var match = InlineEnd.Match(text, 0, at);
            if (!match.Success) return null;
            var token = match.Groups["token"].Value;
            if (token[0] == '*' && (!Markdown.AsteriskFlanks(text, match.Index - 1, match.Index + token.Length) ||
                !Markdown.AsteriskFlanks(text, at, at - token.Length - 1))) return null;
            return match.Groups["body"].Value.Contains(token) ? null : (match.Index, token);
        }

        // 캐럿 오른쪽에 이미 있는 글자도 닫는 밑줄의 단어 경계 판정에 포함한다.
        if (!Markdown.EmphasisBoundary(text, at) || (at < text.Length && text[at] == '_')) return null;
        int close = at - 1;
        while (close > 0 && text[close - 1] == '_') close--;
        if (at - close > 2 || close == 0 || char.IsWhiteSpace(text[close - 1])) return null;

        // 식별자 안의 밑줄은 건너뛰고 같은 줄에서 가장 가까운 여는 기호를 찾는다.
        for (int i = close - 1; i >= 0 && text[i] != '\n'; i--)
        {
            if (text[i] != '_') continue;
            int end = i + 1;
            while (i > 0 && text[i - 1] == '_') i--;
            if (end - i == at - close && !char.IsWhiteSpace(text[end]) && Markdown.EmphasisBoundary(text, i - 1))
                return (i, text[close..at]);
        }
        return null;
    }

    private void InputRule()
    {
        var (i, at) = Doc.Locate(Caret);
        var row = Doc.Blocks[i];
        if (row.Kind == Kind.Code || at == 0) return;
        var value = row.Content;
        // 코드로 서식이 지정된 문자는 블록과 인라인 단축키에 쓰지 않는다.
        if (value.Styles[at - 1].Has(Mark.Code)) return;
        string left = row.Text[..at];
        Kind? kind = left switch
        {
            "# " => Kind.H1,
            "## " => Kind.H2,
            "### " => Kind.H3,
            "#### " => Kind.H4,
            "##### " => Kind.H5,
            "###### " => Kind.H6,
            "> " => Kind.Quote,
            // **+** 뒤에 공백을 넣어도 서식을 지정한 기호는 글머리표로 바꾸지 않는다.
            "- " or "* " or "+ " when value.Styles[0].Marks == Mark.Plain => Kind.Bullet,
            "[] " or "[ ] " or "[x] " or "[X] " => Kind.Task,
            "```" when !value.HasImages => Kind.Code,
            "---" when row.Length == at => Kind.Rule,
            _ when Regex.IsMatch(left, @"^\d{1,9}[.)] $") => Kind.Number,
            _ => null
        };
        // 체크박스 뒤에서는 블록 단축키만 끄고 인라인 서식은 그대로 처리한다.
        if (kind.HasValue && row.Leaf == Kind.Body && row.Kind != Kind.Task &&
            !value.Styles.Take(at).Any(s => s.Has(Mark.Code)))
        {
            var body = row.Edit(value.Tail(at));
            bool done = left is "[x] " or "[X] ";
            var block = kind switch
            {
                Kind.Number => body.As(Kind.Number, number: int.Parse(left[..^2]), delimiter: left[^2]),
                Kind.Task when row.IsList => body with { Path = row.Path.SetItem(row.ItemLevel, PathStep.Item(done)) },
                _ => body.As(kind.Value, done)
            };
            if (row.IsList && kind is Kind.Number or Kind.Bullet)
                block = block with { Path = [.. row.Path, .. block.Path[^2..]] };
            int pos = Caret - at;
            if (kind == Kind.Rule)
            {
                var rule = block with { Eol = Doc.NewLine };
                Apply(new(Doc.Change(i, 1, rule, new Block(Kind.Body, Rich.Plain(""), row.Eol) { Path = row.Path.Continued() }), pos + 1, pos + 1));
            }
            else Apply(new(Doc.Change(i, 1, block), pos, pos));
            return;
        }
        if (left[^1] == '>')
        {
            int start = left.LastIndexOf('<');
            if (start < 0 || start > 0 && left[start - 1] == '\\' ||
                Markdown.AutoLinkAt(left, start) is not { } auto || start + auto.SourceLength + 2 != at) return;
            // 인라인 코드와 마크다운 링크 목적지를 입력하는 도중에는 꺾쇠를 지우지 않는다.
            var before = left.AsSpan(0, start);
            if (before.TrimEnd().EndsWith("](")) return;
            int ticks = 0;
            for (int j = 0; j < start; j++)
                if (before[j] == '`' && value.Styles[j].Target == null && !value.Styles[j].Has(Mark.Code)) ticks++;
            if (ticks % 2 != 0) return;
            var style = value.Styles[start];
            if (style.Target != null || style.Has(Mark.Code) || style.Image != null ||
                value.Styles.AsSpan(start, at - start).ContainsAnyExcept(style)) return;
            var link = Rich.Plain(auto.Url, style with { Target = auto });
            var content = value.Slice(0, start) + link + value.Tail(at);
            int nextCaret = Caret - (at - start) + link.Length;
            Apply(new(Doc.Change(i, 1, row.Edit(content)), nextCaret, nextCaret, Snapshot.Pending));
            return;
        }
        if (left[^1] is not ('*' or '_' or '~' or '`')) return;
        if (InlineShortcut(value, at) is not { } shortcut) return;
        var (open, token) = shortcut;
        if (value.Styles[open].Has(Mark.Code) || open > 0 && left[open - 1] == '\\') return;
        var flag = token switch { "**" or "__" => Mark.Bold, "~~" => Mark.Strike, "`" => Mark.Code, _ => Mark.Italic };
        var middle = value.Slice(open + token.Length, at - open - token.Length * 2);
        if (flag == Mark.Code && middle.HasImages) return;
        middle = middle with { Styles = [.. middle.Styles.Select(s => s.Set(flag, true))] };
        var result = value.Slice(0, open) + middle + value.Tail(at);
        int next = Caret - token.Length * 2;
        // 닫는 기호를 입력하던 서식으로 돌아간다. 변환한 글자의 서식은 이어받지 않는다.
        var previous = value.Styles[at - 1].Marks;
        var shared = at < value.Length ? middle.Styles[^1].Marks & value.Styles[at].Marks : Mark.Plain;
        var pending = Snapshot.Pending.Set(previous & ~shared, true).Set(shared & ~previous, false);
        Apply(new(Doc.Change(i, 1, row.Edit(result)), next, next, pending));
    }

    public bool CanFormatInline => !SourceMode && (HasSelection ? FormattableRanges().Any() : Current.Kind != Kind.Code);

    // 체크박스가 시작하는 문단에는 블록 서식을 저장할 수 없다. 같은 항목의 후속 문단은 허용한다.
    public bool CanFormatBlock
    {
        get
        {
            if (SourceMode) return false;
            if (!HasSelection) return Current.Kind != Kind.Task;
            int first = Doc.Locate(Start).Index, last = Doc.Locate(End - 1).Index;
            for (int i = first; i <= last; i++)
                if (Doc.Blocks[i].Kind == Kind.Task) return false;
            return true;
        }
    }

    public bool CanEditLink => !SourceMode && Current.Kind is not (Kind.Code or Kind.Rule) &&
        !Doc.Text.AsSpan(Start, End - Start).Contains('\n');

    public string? CurrentLink => CanEditLink ? LinkRange().Target?.Address : null;

    // 한 링크 안에서도 글자별 서식은 다를 수 있다. 주소와 제목이 같은 구간을 한 번에 편집한다.
    private (int From, int To, LinkTarget? Target) LinkRange()
    {
        int from = Doc.Locate(Start).Offset, to = from + End - Start;
        var styles = Current.Content.Styles;
        var target = from < styles.Length ? styles[from].Target : null;
        if (!HasSelection && target == null && from > 0) target = styles[from - 1].Target;
        if (target?.Address == null) return (from, to, null);
        for (int i = from; i < to; i++)
            if (!styles[i].SharesTarget(target)) return (from, to, null);
        while (from > 0 && styles[from - 1].SharesTarget(target)) from--;
        while (to < styles.Length && styles[to].SharesTarget(target)) to++;
        return (from, to, target);
    }

    public void SetLink(string? url, string? label = null)
    {
        if (!CanEditLink || Composition != null) return;
        var (from, to, previous) = LinkRange();
        if (previous?.Address == url || url != null && (string.IsNullOrWhiteSpace(url) || url.IndexOfAny(['\r', '\n']) >= 0)) return;
        var target = url == null ? null : new LinkTarget(url, previous?.Title, previous?.Angled ?? false);
        var block = Current;
        var content = block.Content;
        if (from == to)
        {
            if (string.IsNullOrWhiteSpace(label) || label.IndexOfAny(['\r', '\n']) >= 0) return;
            var inserted = Rich.Plain(CleanInput(label), Style with { Target = target });
            var updated = content.Slice(0, from) + inserted + content.Tail(to);
            int pos = Caret + label.Length;
            Apply(new(Doc.Change(Row, 1, block.Edit(updated)), pos, pos, Snapshot.Pending));
            return;
        }

        var styles = content.Styles.ToBuilder();
        for (int i = from; i < to; i++) styles[i] = styles[i] with { Target = target };
        var edited = block.Edit(content with { Styles = styles.ToImmutable() });
        Apply(Snapshot with { Doc = Doc.Change(Row, 1, edited) });
    }

    private IEnumerable<(int Index, int From, int To)> FormattableRanges()
    {
        int start = 0;
        for (int i = 0; i < Doc.Blocks.Count && start < End; i++)
        {
            var block = Doc.Blocks[i];
            int from = Math.Max(0, Start - start), to = Math.Min(block.Length, End - start);
            if (from < to && block.Kind != Kind.Code)
            {
                while (from < to && block.Content.Styles[from].Image != null) from++;
                if (from < to) yield return (i, from, to);
            }
            start += block.Length + 1;
        }
    }

    public void Toggle(Mark mark)
    {
        if (!CanFormatInline) return;
        bool on = !Style.Has(mark);
        if (!HasSelection)
        {
            Snapshot = Snapshot with { Pending = Snapshot.Pending.Set(mark, on) };
            return;
        }
        var blocks = Doc.Blocks.ToBuilder();
        foreach (var (i, from, to) in FormattableRanges())
        {
            var block = blocks[i];
            var ink = block.Content.Styles.ToBuilder();
            for (int j = from; j < to; j++)
                if (ink[j].Image == null) ink[j] = ink[j].Set(mark, on);
            blocks[i] = block.Edit(new(block.Text, ink.ToImmutable()));
        }
        Apply(Snapshot with { Doc = Doc.WithBlocks(blocks.ToImmutable()) });
    }

    // 인용선은 표의 모든 셀에서 함께 시작하고 끝나야 한다.
    public void ToggleQuote()
    {
        if (!CanFormatBlock) return;
        int first = Doc.Locate(Start).Index, last = Doc.Locate(Math.Max(Start, End - 1)).Index;
        if (Doc.Blocks[first].Cell != null) first = TableRange.At(Doc, first).Start;
        if (Doc.Blocks[last].Cell != null) last = TableRange.At(Doc, last).End - 1;
        int level = Doc.Blocks[first].Path.LastIndexOfKind(ContainerKind.Quote);
        bool remove = level >= 0 && Enumerable.Range(first, last - first + 1).All(i =>
            Doc.Blocks[i].Path.Length > level && Doc.Blocks[i].Path[level].Kind == ContainerKind.Quote);
        if (!remove)
        {
            level = Doc.Blocks[first].Path.Length - (Doc.Blocks[first].Cell == null ? 0 : 1);
            for (int i = first + 1; i <= last; i++) level = Math.Min(level, Doc.Blocks[i].Path.Shared());
            if (level > 0 && Doc.Blocks[first].Path[level - 1].Kind == ContainerKind.List) level--;
        }
        bool joinLeft = !remove && first > 0 && Doc.Blocks[first].Path.Shared() >= level &&
            Doc.Blocks[first - 1].Path.Length > level && Doc.Blocks[first - 1].Path[level].Kind == ContainerKind.Quote;
        var replacement = new List<Block>();
        for (int i = first; i <= last; i++)
        {
            var b = Doc.Blocks[i];
            var path = b.Path;
            if (remove)
            {
                // 인용 일부와 함께 밖으로 나온 자손은 새 부모 아래에서 시작한다.
                if (i == first && path.Length > level + 1)
                    path = [.. path[..level], .. Doc.OpenAt(i)[level..]];
                path = path.RemoveAt(level);
            }
            else
            {
                if (i == first && path.Length > level)
                    path = [.. path[..level], .. Doc.OpenAt(i)[level..]];
                path = path.Insert(level, i == first && !joinLeft ? PathStep.Quote : new(ContainerKind.Quote));
            }
            replacement.Add(b with { Path = path });
        }
        if (!remove && last + 1 < Doc.Blocks.Count)
        {
            var after = Doc.Blocks[last + 1];
            if (after.Path.Shared() == level && after.Path.Length > level && after.Path[level].Kind == ContainerKind.Quote)
                replacement.Add(after with { Path = after.Path.SetItem(level, new(ContainerKind.Quote)) });
        }
        Apply(new(Doc.Change(first, replacement.Count, replacement), Anchor, Caret));
    }

    private IEnumerable<Block> UnwrapLists(int first, int last)
    {
        // 한 항목은 가장 안쪽 목록만 해제한다. 여러 문단은 선택 밖에서 시작해
        // 끝까지 이어지는 부모를 남기되 목록과 항목은 항상 한 쌍으로 처리한다.
        var head = Doc.Blocks[first];
        int depth = first == last ? head.ItemLevel - 1 : head.Path.Shared();
        for (int i = first + 1; i <= last; i++) depth = Math.Min(depth, Doc.Blocks[i].Path.Shared());
        if (depth > 0 && head.Path[depth - 1].Kind == ContainerKind.List) depth--;

        int removedEnd = depth;
        for (int i = first; i < Doc.Blocks.Count; i++)
        {
            var block = Doc.Blocks[i];
            var path = block.Path;
            if (i <= last && block.InList && block.Cell == null)
            {
                removedEnd = path.Length;
                // 체크박스 없이도 본문으로 읽히도록 첫 줄의 블록 기호를 다시 이스케이프한다.
                if (block.Kind == Kind.Task) block = block.As(Kind.Body);
                yield return block with { Path = path[..depth] };
                continue;
            }

            // 표와 선택 밖 자손은 해제한 항목까지만 벗어난다. 남은 인용이나
            // 형제 목록의 시작이 잘렸다면 원래 경로에서 시작 속성을 되살린다.
            int shared = Math.Min(removedEnd, path.Shared());
            removedEnd = shared;
            while (removedEnd > depth && path[removedEnd - 1].Kind != ContainerKind.Item) removedEnd--;
            if (i > last && removedEnd <= depth) yield break;
            if (shared > removedEnd)
                path = [.. path[..depth], .. Doc.OpenAt(i)[removedEnd..shared], .. path[shared..]];
            else if (removedEnd > depth)
                path = path.RemoveRange(depth, removedEnd - depth);
            yield return block with { Path = path };
        }
    }

    public void SetKind(Kind kind)
    {
        if (SourceMode) return;
        if (kind == Kind.Quote) { ToggleQuote(); return; }
        if (kind is >= Kind.H1 and <= Kind.H6 or Kind.Code or Kind.Rule && !CanFormatBlock) return;
        int first = Doc.Locate(Start).Index, last = Doc.Locate(Math.Max(Start, End - 1)).Index;
        var selected = Doc.Blocks.GetRange(first, last - first + 1);
        if (kind == Kind.Cell) return;
        if (kind == Kind.Body && selected.All(b => b.Kind == Kind.Quote)) { ToggleQuote(); return; }
        bool Keep(Block block) => block.Cell != null || block.Kind == kind || kind is Kind.Code or Kind.Rule && block.Content.HasImages;
        if (selected.All(Keep)) return;
        var blocks = new List<Block>();
        var source = kind == Kind.Body && selected.Any(b => b.IsList && b.Leaf == Kind.Body)
            ? UnwrapLists(first, last) : selected;
        int through = first;
        foreach (var part in source)
        {
            int i = through++;
            var block = blocks.Count == 0 ? part : Doc.Reconnect(i, part, blocks[^1]);
            if (i > last || Keep(block)) blocks.Add(block);
            else if (block.Kind == Kind.Code && block.Text.Contains('\n'))
            {
                var lines = block.Text.Split('\n');
                blocks.AddRange(lines.Select((s, k) =>
                    (new Block(Kind.Body, Rich.Plain(s), k == lines.Length - 1 ? block.Eol : ParagraphGap)
                        { Path = k == 0 ? block.Path : block.Path.Continued() }).As(kind)));
            }
            else blocks.Add(block.As(kind));
        }
        // 여러 문단을 한꺼번에 목록으로 만들 때 문단 구분용 빈 줄은 물려받지 않는다.
        if (kind is Kind.Number or Kind.Task or Kind.Bullet && selected.All(b => !b.InList))
        {
            for (int i = 0; i + 1 < blocks.Count; i++)
                if (blocks[i].IsList && blocks[i + 1].IsList && blocks[i + 1].Path.Shared() == blocks[i].ItemLevel - 1)
                    blocks[i] = blocks[i] with { Eol = Doc.NewLine };
        }

        // 바꾼 항목의 자손을 지난 다음 형제도 원래 글머리로 다시 시작한다.
        var tail = Doc.Blocks[last];
        if (tail.IsList && kind is Kind.Number or Kind.Task or Kind.Bullet)
        {
            int end = Doc.SubtreeEnd(last);
            if (end > through && end < Doc.Blocks.Count && Doc.Blocks[end].Path.Shared() == tail.ItemLevel)
            {
                blocks.AddRange(Doc.Blocks.GetRange(through, end - through));
                var next = Doc.Blocks[end];
                var old = Doc.OpenAt(end)[tail.ItemLevel - 1].List!;
                blocks.Add(next with { Path = next.Path.SetItem(tail.ItemLevel - 1,
                    PathStep.ListStart(old with { First = next.Number })) });
                through = end + 1;
            }
        }
        Apply(new(Doc.Change(first, through - first, blocks), Anchor, Caret));
    }

    public void Check(int index, int? itemLevel = null)
    {
        var b = Doc.Blocks[index];
        if (b.ItemLevel < 0) return;
        int level = itemLevel ?? b.ItemLevel;
        int start = Doc.ContainerStart(index, level);
        b = Doc.Blocks[start];
        if (b.Path[level].Done is bool done)
            Apply(Snapshot with { Doc = Doc.Change(start, 1, b with
                { Path = b.Path.SetItem(level, PathStep.Item(!done)), Source = null }) });
    }

    private (int First, int End, int Level)? ListRange(bool outdent)
    {
        if (Composition != null) return null;
        int first = Doc.Locate(Start).Index, last = Doc.Locate(Math.Max(Start, End - 1)).Index;
        int level = Doc.Blocks[first].ItemLevel;
        for (int i = first; i <= last; i++) level = Math.Min(level, Doc.Blocks[i].ItemLevel);
        if (level < 1) return null;
        first = Doc.ContainerStart(first, level);
        var path = Doc.Blocks[first].Path;
        if (outdent && (level < 3 || path[level - 2].Kind != ContainerKind.Item)) return null;
        if (!outdent && (first == 0 || Doc.Blocks[first - 1].Path.Length <= level ||
            Doc.Blocks[first - 1].Path[level].Kind != ContainerKind.Item || path.Shared() < level - 1)) return null;
        for (int i = first; i <= last; i++)
            if (Doc.Blocks[i].Path[level].Kind != ContainerKind.Item ||
                i != first && Doc.Blocks[i].Path.Shared() < level - 1) return null;
        return (first, Doc.ContainerEnd(last, level), level);
    }

    public bool CanIndent(bool outdent = false) => ListRange(outdent) != null;

    public void Indent(bool outdent = false)
    {
        if (ListRange(outdent) is not { } range) return;
        var (first, end, level) = range;
        var blocks = new List<Block>();
        var list = Doc.OpenAt(first)[level - 1].List!;
        var parent = outdent ? Doc.Blocks[first].Path[..(level - 3)]
            : Doc.Blocks[first - 1].Path[..(level + 1)].Continued();
        var continued = parent.Continued();
        for (int i = first; i < end; i++)
        {
            var b = Doc.Blocks[i];
            var path = b.Path[(level - 1)..];
            if (i == first) path = path.SetItem(0, PathStep.ListStart(list with { First = 1 }));
            blocks.Add(b with { Path = [.. (i == first ? parent : continued), .. path] });
        }
        // 내어쓴 항목의 뒤에 남은 형제는 새 부모 밑에서 다시 1번부터 시작한다.
        if (outdent && end < Doc.Blocks.Count && Doc.Blocks[end].Path.Shared() == level)
        {
            var next = Doc.Blocks[end];
            blocks.Add(next with { Path = next.Path.SetItem(level - 1, PathStep.ListStart(list with { First = 1 })) });
        }
        Apply(Snapshot with { Doc = Doc.Change(first, blocks.Count, blocks) });
    }

    private static Block Sibling(Block b) => b with
    {
        Path = b.Path.Continued().SetItem(b.Path.Length - 1, PathStep.Item(b.Marker?.Done != null ? false : null))
    };

    private void SplitListItem()
    {
        var (index, at) = Doc.Locate(Caret);
        var item = Doc.Blocks[index];
        string gap = ListItemGap(index);
        if (at == 0)
        {
            var blank = item.Edit(Rich.Plain("")) with { Eol = gap,
                Path = item.Path.SetItem(item.ItemLevel, PathStep.Item(item.Marker?.Done != null ? false : null)) };
            var nextItem = item with { Path = [.. item.Path[..^1].Continued(), item.Path[^1]] };
            Apply(new(Doc.Change(index, 1, blank, nextItem), Caret + 1, Caret + 1));
            return;
        }
        // 새 형제는 기존 자손 뒤에 둔다. 항목 중간에서 나누면 오른쪽 글자만 함께 옮긴다.
        int end = Doc.SubtreeEnd(index);
        var branch = Doc.Blocks.GetRange(index, end - index).ToBuilder();
        if (at < item.Length) branch[0] = item.Edit(item.Content.Slice(0, at));
        var sibling = Sibling(item.Edit(item.Content.Tail(at))) with { Eol = branch[^1].Eol };
        branch[^1] = branch[^1] with { Eol = gap };
        branch.Add(sibling);
        var next = Doc.Change(index, end - index, branch);
        int pos = next.Start(end);
        Apply(new(next, pos, pos));
    }

    public void Enter(bool after = false, bool lineBreak = false)
    {
        if (SourceMode) { Insert(Doc.NewLine, false); return; }
        var row = Current;
        if (row.Cell != null && (after || !lineBreak))
        {
            EnterCell(after);
            return;
        }
        if (lineBreak && !after && row.Kind != Kind.Rule && !row.IsMermaid)
        {
            // 줄바꿈 자체에는 서식을 저장하지 않고 다음 입력에만 본문 서식을 이어 준다.
            var marks = Style.Marks & (Mark.Bold | Mark.Italic | Mark.Strike);
            Apply(Replace("\n", lineBreak: true) with { Pending = new(marks, Mark.Plain) });
            return;
        }
        if (after && lineBreak && row.InList && row.Leaf == Kind.Body)
        {
            int end = Doc.SubtreeEnd(Row);
            var tailBlock = Doc.Blocks[end - 1];
            int at = Doc.Start(end);
            var body = new Block(Kind.Body, Rich.Plain(""), tailBlock.Eol) { Path = row.Path[..(row.ItemLevel + 1)].Continued() };
            Apply(new(Doc.Change(end - 1, 1, tailBlock with { Eol = ParagraphGap }, body), at, at));
            return;
        }
        if (!HasSelection && row.Length == 0 && (row.IsList && Doc.SubtreeEnd(Row) == Row + 1 || row.Kind == Kind.Quote))
        {
            if (row.IsList && row.Depth > 0 && CanIndent(true)) Indent(outdent: true);
            else SetKind(Kind.Body);
            return;
        }
        if (row.IsMermaid)
        {
            Apply(InsertBesideDiagram(Row, false, [new(Kind.Body, Rich.Plain(""), "")]));
            return;
        }
        if (after || row.Kind == Kind.Rule)
        {
            int tail = row.IsList ? Doc.SubtreeEnd(Row) - 1 : Row;
            var last = Doc.Blocks[tail];
            int pos = Doc.Start(tail) + last.Length + 1;
            Apply(new(Doc.Change(tail, 1, last with { Eol = ParagraphGap },
                new Block(Kind.Body, Rich.Plain(""), last.Eol)), pos, pos));
            return;
        }
        if (!HasSelection && row.IsList && row.Leaf == Kind.Body) { SplitListItem(); return; }
        var next = Replace("\n");
        // 블록의 시작이나 끝에서 나누면 내용이 그대로인 쪽의 원문을 보존한다.
        if (!HasSelection && row.Kind != Kind.Code)
        {
            var (i, at) = Doc.Locate(Caret);
            if (at == row.Length)
                next = next with { Doc = next.Doc.Change(i, 1, row with { Eol = ParagraphGap }) };
            else if (at == 0)
                next = next with { Doc = next.Doc.Change(i, 2,
                    new Block(Kind.Body, Rich.Plain(""), ParagraphGap) { Path = row.Path },
                    row with { Path = row.Path.Continued() }) };
        }
        Apply(next with { Pending = default });
    }

    public (int Start, int End) WordAt(int position)
    {
        var (index, offset) = Doc.Locate(position);
        var block = Doc.Blocks[index];
        int origin = position - offset;
        if (block.IsMermaid) return (origin, origin + block.Length);
        var (start, end) = new WordBoundaries(block.Text).At(offset);
        return (origin + start, origin + end);
    }

    public int Step(bool forward, bool byWord = false)
    {
        var (index, offset) = Doc.Locate(Caret);
        var block = Doc.Blocks[index];
        if (forward ? offset < block.Length : offset > 0)
        {
            if (block.IsMermaid) return Caret - offset + (forward ? block.Length : 0);
            if (byWord) return Caret - offset + new WordBoundaries(block.Text).Move(offset, forward);
        }
        // 문단 경계에서는 일반 방향키처럼 경계 하나만 넘는다.
        if (forward) return Caret == Doc.Text.Length ? Caret : Caret + StringInfo.GetNextTextElementLength(Doc.Text, Caret);
        if (Caret == 0) return 0;
        int start = Doc.Text.LastIndexOf('\n', Caret - 1) + 1;
        if (start == Caret) return Caret - 1;
        return start + StringInfo.ParseCombiningCharacters(Doc.Text[start..Caret])[^1];
    }
    public void Delete(bool backward, bool byWord = false)
    {
        var (row, offset) = Doc.Locate(Caret);
        var current = Doc.Blocks[row];
        int start = Caret - offset;
        if (current.IsMermaid && !HasSelection ||
            (current.IsMermaid || current.IsImageParagraph) && Start == start && End == start + current.Length)
        {
            if (!HasSelection && current.Length > 0)
            {
                Select(start, start + current.Length);
                return;
            }
            if (Doc.Blocks.Count == 1) Apply(new(Doc.Change(0, 1, new Block(Kind.Body, Rich.Plain(""), current.Eol)), 0, 0));
            else
            {
                var doc = Doc.Change(row, 1, []);
                int pos = Math.Min(Start, doc.Text.Length);
                Apply(new(doc, pos, pos));
            }
            return;
        }
        if (HasSelection) { Insert(""); return; }
        if (current.Cell != null && (backward ? offset == 0 : offset == current.Length)) return;
        if (backward && offset == 0 && row > 0 && Doc.Blocks[row - 1].IsMermaid ||
            !backward && offset == current.Length && row + 1 < Doc.Blocks.Count && Doc.Blocks[row + 1].IsMermaid)
        {
            int index = row + (backward ? -1 : 1), at = Doc.Start(index);
            Select(at, at + Doc.Blocks[index].Length);
            return;
        }
        if (!byWord && backward && offset == 0 &&
            current.Kind != Kind.Body && (current.Kind != Kind.Code || current.Length == 0))
        {
            if (current.IsList && current.Depth > 0 && CanIndent(true)) Indent(outdent: true);
            else SetKind(Kind.Body);
            return;
        }
        int target = Step(!backward, byWord);
        if (target == Caret) return;
        Apply(Replace(Math.Min(Caret, target), Math.Max(Caret, target), ""));
    }
}
