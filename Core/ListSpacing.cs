namespace Oonmo;

public enum ListGap { None, Tight, Loose }

public sealed partial class Editor
{
    // 현재 문서에 대해서만 계산한다. 저장과 실행 취소에는 원래 블록의 줄 끝만 남긴다.
    private ListSpacingMap? spacing;
    private ListSpacingMap Spacing => ReferenceEquals(spacing?.Source, Doc) ? spacing : spacing = new(Doc);

    public bool IsLooseList => Spacing.At[Row]?.Loose == true;
    public bool CanToggleListSpacing => Composition == null && Spacing.At[Row]?.CanToggle == true;

    public ListGap ListGapBefore(int index) => Spacing.Before[index]?.Loose switch
    {
        true => ListGap.Loose,
        false => ListGap.Tight,
        null => ListGap.None
    };

    private string ListItemGap(int index) => Spacing.At[index]?.Loose == true ? ParagraphGap : Doc.NewLine;

    public void ToggleListSpacing()
    {
        if (Composition != null || Spacing.At[Row] is not { CanToggle: true } list) return;
        var blocks = Doc.Blocks.ToBuilder();
        foreach (int i in list.Gaps)
        {
            var left = blocks[i];
            int start = Markdown.OuterGapStart(left, blocks[i + 1].Path.Shared());
            string nl = left.Eol.AsSpan(start) switch
            {
                ['\r', '\n', ..] => "\r\n",
                ['\r', ..] => "\r",
                ['\n', ..] => "\n",
                _ => Doc.NewLine
            };
            blocks[i] = left with { Eol = left.Eol[..start] + (list.Loose ? nl : nl + nl) };
        }
        Apply(Snapshot with { Doc = new(blocks.ToImmutable(), Doc.NewLine, Doc.Preamble) });
    }

    private sealed class ListSpacingMap
    {
        public sealed class Group
        {
            public readonly List<int> Gaps = [];
            public bool Loose;
            public bool Required;
            public bool CanToggle => Gaps.Count > 0 && !Required;
        }

        public Document Source { get; }
        public Group?[] At { get; }
        public Group?[] Before { get; }

        public ListSpacingMap(Document doc)
        {
            Source = doc;
            At = new Group?[doc.Blocks.Count];
            Before = new Group?[doc.Blocks.Count];
            var active = new List<Group?>();
            for (int i = 0; i < doc.Blocks.Count; i++)
            {
                var right = doc.Blocks[i];
                int shared = right.Path.Shared();
                active.RemoveRange(shared, active.Count - shared);
                for (int d = shared; d < right.Path.Length; d++)
                    active.Add(right.Path[d].Kind == ContainerKind.List ? new Group() : null);

                int item = right.ItemLevel;
                if (item < 0) continue;
                At[i] = active[item - 1];

                // 마지막으로 공유한 단계가 목록이면 형제 사이, 항목이면 항목의 직계 블록 사이다.
                // 하위 목록에서 상위 형제로 돌아올 때도 이 경계는 상위 목록에만 속한다.
                if (shared == 0) continue;
                int level = shared - 1;
                if (right.Path[level].Kind == ContainerKind.Item) level--;
                if (active[level] is not { } owner) continue;
                var left = doc.Blocks[i - 1];
                if (Markdown.NeedsSingleBreak(left, right)) continue;
                Before[i] = owner;
                owner.Gaps.Add(i - 1);
                var gap = left.Eol.AsSpan(Markdown.OuterGapStart(left, shared));
                bool blank = gap is not ("" or "\n" or "\r" or "\r\n");
                owner.Required |= Markdown.NeedsParagraphGap(left, right) ||
                    TableRequiresLoose(left, right, shared, blank);
                owner.Loose |= blank || owner.Required;
            }
        }

        private static bool TableRequiresLoose(Block left, Block right, int shared, bool blank)
        {
            if (left.Cell == null) return false;
            // 표 뒤 본문의 빈 줄을 지우면 본문이 표의 행으로 합쳐질 수 있다.
            if (blank && right.Leaf == Kind.Body && shared == right.Path.Length) return true;
            // GFM은 본문 행이 없는 표의 구분선을 빈 줄로 센다. 닫힌 인용 밖으로는 전파되지 않는다.
            return left.Cell.Header && left.Path.LastIndexOfKind(ContainerKind.Quote) < shared;
        }
    }
}
