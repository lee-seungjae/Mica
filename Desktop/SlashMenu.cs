namespace Oonmo;

internal sealed partial class MainWindow
{
    private sealed record SlashItem(string Id, string Title, string Shortcut, string Aliases, Kind? Style = null)
    {
        public bool Matches(string query) =>
            Title.Replace(" ", "").Contains(query, StringComparison.OrdinalIgnoreCase) ||
            Aliases.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly SlashItem[] BlockCommands =
    [
        .. Enumerable.Range(1, 6).Select(n => new SlashItem($"H{n}", $"제목 {n}", new string('#', n),
            $"h{n} heading{n}", Kind.H1 + n - 1)),
        new("Bullet", "글머리 목록", "-", "bullet list 순서없는목록", Kind.Bullet),
        new("Number", "번호 목록", "1.", "number ordered list", Kind.Number),
        new("Task", "체크리스트", "[ ]", "task todo checklist 할일", Kind.Task),
        new("Quote", "인용문", ">", "quote", Kind.Quote),
        new("Code", "코드 블록", "```", "code", Kind.Code),
        new("Rule", "구분선", "---", "divider rule hr", Kind.Rule),
        new("Table", "표", "", "table 테이블"),
        new("Image", "이미지", "", "image picture 그림 사진"),
        new("Mermaid", "Mermaid 다이어그램", "", "diagram 머메이드")
    ];

    private Editor.BlockShortcut? slash;
    private SlashItem[] choices = [];
    private int highlighted;

    private void BeginSlash()
    {
        if (slash == null && panel == null && property == null && !Model.Busy)
            slash = Model.Editor.BeginBlockShortcut();
    }

    private void CloseSlash()
    {
        if (slash == null) return;
        slash = null;
        choices = [];
        Refresh();
    }

    private void FilterSlash()
    {
        if (slash == null) return;
        var editor = Model.Editor;
        if (slash.Query is not { } text) { CloseSlash(); return; }
        string query = text.Replace(" ", "");
        var matches = BlockCommands.Where(item => item.Matches(query) && (item.Style switch
        {
            Kind.Bullet or Kind.Number or Kind.Task => editor.Current.Kind != item.Style,
            Kind.Code => editor.CanFormatBlock && !editor.Current.Content.HasImages,
            Kind.Quote => editor.CanFormatBlock && !editor.Current.Quoted,
            not null => editor.CanFormatBlock && editor.Current.Kind != item.Style,
            // 메뉴가 열리는 위치에서는 표도 삽입할 수 있다. '표'를 조합하는 중에도 항목을 유지한다.
            null => true
        })).ToArray();
        // '제목'을 입력하는 중간의 '제모'처럼 아직 완성되지 않은 글자로 메뉴를 닫지 않는다.
        if (matches.Length == 0)
        {
            if (editor.Composition == null) CloseSlash();
            return;
        }
        choices = matches;
        HighlightSlash(0);
    }

    private void HighlightSlash(int index)
    {
        highlighted = (index + choices.Length) % choices.Length;
        Refresh();
        Root!.RequestAfterLayout(() =>
        {
            if (choices.Length == 0 || Find("SlashMenu") is not { ScrollController: { } scroll } box ||
                Find("Slash" + choices[highlighted].Id) is not { } item) return;
            var view = box.GetBoundingClientRect();
            var row = item.GetBoundingClientRect();
            float delta = Math.Min(0, row.Top - view.Top - 7) + Math.Max(0, row.Bottom - view.Bottom + 7);
            if (delta != 0) scroll.JumpTo(0, scroll.OffsetY + delta);
        });
    }

    private bool SlashKey(KeyEvent e)
    {
        if (choices.Length == 0) return false;
        if (e.Modifiers == KeyModifiers.None)
        {
            switch (e.PhysicalKey)
            {
                case PhysicalKey.ArrowDown: HighlightSlash(highlighted + 1); return true;
                case PhysicalKey.ArrowUp: HighlightSlash(highlighted - 1); return true;
                case PhysicalKey.Enter or PhysicalKey.NumpadEnter: ChooseSlash(choices[highlighted]); return true;
                case PhysicalKey.Escape: CloseSlash(); return true;
            }
        }
        if (e.HasPrimaryModifier || e.PhysicalKey is PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight or
            PhysicalKey.Home or PhysicalKey.End or PhysicalKey.PageDown or PhysicalKey.PageUp or PhysicalKey.Tab or
            PhysicalKey.Delete or PhysicalKey.Enter or PhysicalKey.NumpadEnter) CloseSlash();
        return false;
    }

    private void ChooseSlash(SlashItem item)
    {
        if (slash is not { } input || Model.Busy) return;
        CloseSlash();
        Model.Edit(() =>
        {
            if (!input.Complete(item.Style)) return;
            switch (item.Id)
            {
                case "Table": ShowTableTools(); break;
                case "Image": Model.ImageCommand(); break;
                case "Mermaid": ShowDiagram(); break;
            }
        });
    }

    private Node SlashMenu()
    {
        // 검색어 길이에 따라 메뉴가 따라 움직이지 않도록 처음 입력한 슬래시를 기준으로 배치한다.
        var caret = Surface.GetTextBounds(Model.Editor.Doc.Start(Model.Editor.Row)).Offset(Surface.Bounds.X, Surface.Bounds.Y);
        var size = Root!.ViewportSize;
        const float width = 264, gap = 6, rowHeight = 32;
        float above = caret.Top - gap - 4, below = size.Height - caret.Bottom - gap - 4;
        float visible = MathF.Floor((Math.Max(above, below) - 14) / rowHeight);
        float height = Math.Min(choices.Length, visible) * rowHeight + 14;
        float x = Math.Clamp(caret.Left, 8, size.Width - width - 8);
        float y = below >= height ? caret.Bottom + gap : caret.Top - height - gap;
        var menu = new Div
        {
            Id = "SlashMenu", Key = "SlashMenu", Ref = RefFor("SlashMenu"), Class = "popup slash-menu",
            AriaLabel = "블록 삽입",
            Style = FormattableString.Invariant($"left:{x}px;top:{y}px;width:{width}px;height:{height}px;")
        };
        for (int i = 0; i < choices.Length; i++)
        {
            var item = choices[i];
            string id = "Slash" + item.Id;
            var button = new Button
            {
                Id = id, Key = id, Ref = RefFor(id), TabIndex = -1, AriaLabel = item.Title,
                Class = i == highlighted ? "slash-item linked" : "slash-item",
                OnPointerDown = e => e.PreventDefault(),
                OnClick = _ => ChooseSlash(item)
            };
            var icon = Box("slash-icon");
            if (Icons.TryGetValue(item.Id + "Button", out var glyph))
                icon.Children.Add(new AwAUI.UI.Svg(glyph) { Width = 19, Height = 19 });
            else icon.Children.Add(item.Id);
            button.Children.Add(icon);
            button.Children.Add(Box("grow", item.Title));
            if (item.Shortcut.Length != 0) button.Children.Add(Box("small", item.Shortcut));
            menu.Children.Add(button);
        }
        return menu;
    }
}
