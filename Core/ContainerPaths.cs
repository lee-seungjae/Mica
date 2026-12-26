using System.Collections.Immutable;

namespace Oonmo;

public enum ContainerKind { Quote, List, Item, Table }

public sealed record ListInfo(char Marker, int First = 1)
{
    internal const int MaxFirst = 999999999;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ordered => Marker is '.' or ')';
}

// 시작 단계만 속성을 갖는다. Done이 null인 항목은 체크박스가 없다.
public readonly record struct PathStep(ContainerKind Kind, bool IsStart = false,
    ListInfo? List = null, bool? Done = null, ImmutableArray<ColumnAlignment>? Columns = null)
{
    public static PathStep Quote => new(ContainerKind.Quote, true);
    public static PathStep ListStart(ListInfo info) => new(ContainerKind.List, true, List: info);
    public static PathStep Item(bool? done = null) => new(ContainerKind.Item, true, Done: done);
    public static PathStep Table(ImmutableArray<ColumnAlignment> columns) => new(ContainerKind.Table, true, Columns: columns);
    public PathStep Continue() => new(Kind);

    public bool Equals(PathStep other) =>
        Kind == other.Kind && IsStart == other.IsStart && List == other.List && Done == other.Done &&
        (Columns is { } cols ? other.Columns is { } right && cols.AsSpan().SequenceEqual(right.AsSpan())
            : other.Columns == null);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind);
        hash.Add(IsStart);
        hash.Add(List);
        hash.Add(Done);
        if (Columns is { } columns) foreach (var column in columns) hash.Add(column);
        return hash.ToHashCode();
    }

    internal void Validate()
    {
        if (List is { First: > ListInfo.MaxFirst })
            throw new InvalidDataException("마크다운 목록의 시작 번호는 9자리까지만 쓸 수 있습니다.");
        if (!Enum.IsDefined(Kind) || (List != null) != (IsStart && Kind == ContainerKind.List) ||
            List is { Marker: not ('-' or '+' or '*' or '.' or ')') } or { First: < 0 } ||
            Done != null && !(IsStart && Kind == ContainerKind.Item) ||
            (Columns != null) != (IsStart && Kind == ContainerKind.Table) ||
            Columns is { } cols && (cols.IsDefaultOrEmpty || cols.Any(c => !Enum.IsDefined(c))))
            throw new InvalidDataException("컨테이너 시작 속성이 올바르지 않습니다.");
    }
}

public readonly record struct ItemMarker(int Level, char Symbol, int Number, bool? Done)
{
    public bool Ordered => Symbol is '.' or ')';
    public Kind Style => Done.HasValue ? Kind.Task : Ordered ? Kind.Number : Kind.Bullet;
}

internal static class ContainerPaths
{
    public static int LastIndexOfKind(this ImmutableArray<PathStep> path, ContainerKind kind)
    {
        for (int d = path.Length - 1; d >= 0; d--) if (path[d].Kind == kind) return d;
        return -1;
    }

    public static ImmutableList<Block> Resolve(ImmutableList<Block> blocks, string newLine)
    {
        if (blocks.IsEmpty) throw new InvalidDataException("빈 문서에는 본문이 필요합니다.");
        var result = blocks.ToBuilder();
        var reader = new PathReader();
        for (int i = 0; i < result.Count; i++)
        {
            var b = result[i];
            if (!Enum.IsDefined(b.Leaf) || b.Leaf is Kind.Bullet or Kind.Number or Kind.Task or Kind.Quote)
                throw new InvalidDataException("내용 블록 종류가 잘못되었습니다.");
            // 첫 문단이 사라지면 자식이 체크박스를 이어받을 수 있다. 같은 줄에는 본문만
            // 올 수 있으므로 표·인용 등의 앞에 빈 작업 문단을 두고 자식은 그 항목을 잇는다.
            for (int d = 1; !b.Path.IsDefault && d < b.Path.Length; d++)
            {
                if (b.Path[d].Done == null || d == b.Path.Length - 1 && b.Leaf == Kind.Body) continue;
                var item = b.Path[..(d + 1)];
                result[i] = b with { Path = [.. item.Continued(), .. b.Path[(d + 1)..]] };
                b = new Block(Kind.Body, Rich.Plain(""), newLine) { Path = item };
                result.Insert(i, b);
                break;
            }
            reader.Visit(i, b.Path, b.Leaf == Kind.Cell);
            var markers = ImmutableArray<ItemMarker>.Empty;
            for (int d = 1; d < b.Path.Length; d++)
            {
                if (b.Path[d].Kind != ContainerKind.Item) continue;
                var list = reader[d - 1].List!;
                markers = markers.Add(new(d, list.Marker, list.Ordered ? reader.Number(d - 1) : 1, reader[d].Done));
            }
            TableCell? cell = null;
            if (b.Leaf == Kind.Cell)
            {
                int d = b.Path.Length - 1;
                var columns = reader[d].Columns!.Value;
                int offset = i - reader.Start(d);
                cell = new(offset % columns.Length, offset < columns.Length,
                    offset < columns.Length ? columns[offset] : ColumnAlignment.Default);
            }
            if (cell != b.Cell || !markers.SequenceEqual(b.Markers))
                result[i] = b with { Cell = cell, Markers = markers };
        }
        reader.Visit(result.Count, [], false);
        return result.ToImmutable();
    }

    // 같은 부모 아래에서 기호가 같은 목록은 마크다운에서도 하나로 이어진다.
    public static ImmutableList<Block> JoinLists(ImmutableList<Block>.Builder blocks)
    {
        var active = new List<PathStep>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            int k = b.Path.Shared();
            if (k < active.Count && k < b.Path.Length && b.Path[k].List is { } list &&
                active[k].List?.Marker == list.Marker)
            {
                blocks[i] = b = b with { Path = b.Path.SetItem(k, new(ContainerKind.List)) };
                k++;
            }
            if (active.Count < k) throw new InvalidDataException("상위 컨테이너가 없습니다.");
            active.RemoveRange(k, active.Count - k);
            for (int d = k; d < b.Path.Length; d++) active.Add(b.Path[d]);
        }
        return blocks.ToImmutable();
    }

    public static int Shared(this ImmutableArray<PathStep> path)
    {
        int i = 0;
        while (i < path.Length && !path[i].IsStart) i++;
        return i;
    }

    public static ImmutableArray<PathStep> Continued(this ImmutableArray<PathStep> path) =>
        [.. path.Select(step => step.Continue())];

    internal sealed record Legacy(Kind Kind, int Depth, int Number, char NumberDelimiter, bool Done,
        string? Source, TableCell? Cell)
    {
        public bool IsList => Kind is Kind.Number or Kind.Bullet or Kind.Task;
    }

    // v1 편집 상태를 변환할 때만 깊이와 머리글의 열 정보를 사용한다.
    public static ImmutableArray<ImmutableArray<PathStep>> FromLegacy(IReadOnlyList<Legacy> blocks)
    {
        var result = ImmutableArray.CreateBuilder<ImmutableArray<PathStep>>(blocks.Count);
        var lists = new List<ListInfo>();
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i];
            if (b.IsList)
            {
                if (b.Depth < 0 || b.Depth > lists.Count) throw new InvalidDataException("잘못된 목록 깊이입니다.");
                char marker = b.Kind == Kind.Number ? b.NumberDelimiter :
                    b.Source?.TrimStart() is [('*' or '+' or '-'), ..] raw ? raw[0] : '-';
                bool same = b.Depth < lists.Count && lists[b.Depth].Marker == marker;
                lists.RemoveRange(b.Depth, lists.Count - b.Depth);
                var info = new ListInfo(marker, b.Number);
                lists.Add(info);
                var outer = b.Depth == 0 ? [] : result[i - 1][..(2 * b.Depth)].Continued();
                result.Add([.. outer, same ? new(ContainerKind.List) : PathStep.ListStart(info),
                    PathStep.Item(b.Kind == Kind.Task ? b.Done : null)]);
                continue;
            }
            lists.Clear();
            if (b.Cell is { First: true })
            {
                var columns = ImmutableArray.CreateBuilder<ColumnAlignment>();
                while (i + columns.Count < blocks.Count && blocks[i + columns.Count].Cell is { Header: true } c &&
                    c.Column == columns.Count) columns.Add(c.Alignment);
                result.Add([PathStep.Table(columns.ToImmutable())]);
            }
            else if (b.Cell != null) result.Add([new(ContainerKind.Table)]);
            else result.Add(b.Kind == Kind.Quote ? [PathStep.Quote] : []);
        }
        return result.MoveToImmutable();
    }
}

// 문서 순회 중인 구간만 유지한다. 같은 깊이에서 다시 시작하면 이전 구간을 먼저 닫는다.
internal sealed class PathReader
{
    private sealed class Open(PathStep step, int start)
    {
        public readonly PathStep Step = step;
        public readonly int Start = start;
        public int Number = (step.List?.First ?? 1) - 1;
    }
    private readonly List<Open> stack = [];
    public PathStep this[int depth] => stack[depth].Step;
    public int Start(int depth) => stack[depth].Start;
    public int Number(int depth) => stack[depth].Number;

    public void Visit(int index, ImmutableArray<PathStep> path, bool cell)
    {
        if (path.IsDefault) throw new InvalidDataException("경로가 없습니다.");
        int k = path.Shared();
        if (k > stack.Count) throw new InvalidDataException("이어받을 경로가 없습니다.");
        while (stack.Count > k)
        {
            var closed = stack[^1];
            if (closed.Step.Columns is { } columns && (index - closed.Start) % columns.Length != 0)
                throw new InvalidDataException("표의 마지막 행이 불완전합니다.");
            stack.RemoveAt(stack.Count - 1);
        }
        for (int d = 0; d < path.Length; d++)
        {
            var step = path[d];
            step.Validate();
            if (d < k && step.Kind != this[d].Kind || d >= k && !step.IsStart ||
                (step.Kind == ContainerKind.Item) != (d > 0 && path[d - 1].Kind == ContainerKind.List) ||
                step.Kind == ContainerKind.Table && d != path.Length - 1)
                throw new InvalidDataException("컨테이너의 부모나 시작 경계가 올바르지 않습니다.");
            if (d < k) continue;
            if (step.Kind == ContainerKind.Item) stack[^1].Number++;
            stack.Add(new(step, index));
        }
        if (path is [.., { Kind: ContainerKind.List }] ||
            cell != (path is [.., { Kind: ContainerKind.Table }]))
            throw new InvalidDataException("블록 종류와 경로가 일치하지 않습니다.");
    }
}
