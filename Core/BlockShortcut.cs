namespace Oonmo;

public sealed partial class Editor
{
    // 직접 입력한 슬래시 앞에서만 시작한다. 파일 열기나 붙여넣기로 메뉴가 열리지 않는다.
    public BlockShortcut? BeginBlockShortcut()
    {
        if (SourceMode || HasSelection || Composition != null || Caret != Doc.Start(Row) ||
            Current.Leaf is Kind.Cell or Kind.Code or Kind.Rule || Style.Has(Mark.Code)) return null;
        EndTyping();
        return new(this);
    }

    public sealed class BlockShortcut
    {
        private readonly Editor editor;
        private readonly State before;

        internal BlockShortcut(Editor editor)
        {
            this.editor = editor;
            before = editor.Snapshot;
        }

        // 검색어는 별도로 편집하지 않는다. 조합 중에는 캐럿이 조합 문자열 안에 있을 수 있다.
        public string? Query
        {
            get
            {
                int start = before.Caret, end = editor.Composition?.End ?? editor.Caret;
                if (editor.SourceMode || editor.Composition == null && editor.HasSelection || end <= start ||
                    editor.Doc.Text.Length - before.Doc.Text.Length != end - start ||
                    editor.Doc.Blocks.Count != before.Doc.Blocks.Count || editor.Doc.Text[start] != '/') return null;
                return editor.Doc.Text[(start + 1)..end];
            }
        }

        // 취소하면 입력을 그대로 둔다. 선택한 경우에만 검색어의 입력 기록을 거두고
        // 원래 문단에서 명령을 실행해 느린 타이핑과 한글 확정도 한 번에 실행 취소한다.
        public bool Complete(Kind? kind)
        {
            if (editor.Composition != null || Query == null ||
                !before.Doc.Text.AsSpan(0, before.Caret).SequenceEqual(editor.Doc.Text.AsSpan(0, before.Caret)) ||
                !before.Doc.Text.AsSpan(before.Caret).SequenceEqual(editor.Doc.Text.AsSpan(editor.Caret))) return false;
            var first = editor.undo.Last;
            while (first != null && !ReferenceEquals(first.Value, before)) first = first.Previous;
            if (first == null) return false;
            using var batch = new ChangeBatch(editor);
            while (first.List != null) editor.undo.RemoveLast();
            editor.EndTyping();
            editor.Snapshot = before;
            if (kind == Kind.Rule)
                editor.Paste(new Document([new Block(Kind.Rule, Rich.Plain(""), "")], editor.Doc.NewLine));
            else if (kind is { } style)
                editor.SetKind(style);
            return true;
        }
    }
}
