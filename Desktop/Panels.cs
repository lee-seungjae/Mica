namespace Oonmo;

internal sealed partial class MainWindow
{
    private string label = "", address = "";
    private bool insertLink, linkError;
    private int rows = 1, columns = 1;

    private void OpenPanel(string name, string first)
    {
        panel = name;
        Refresh();
        FocusAfterLayout(first, select: true);
    }

    private void Dismiss()
    {
        panel = null;
        Refresh();
        Surface.Focus();
    }

    private Node Panel()
    {
        var box = new Div { Id = panel!, Ref = RefFor(panel!), Key = panel!, Class = "popup" };
        var anchor = panel switch
        {
            "PropertyMenu" => propertyAnchor,
            "Styles" => Find("ParagraphButton")!.GetBoundingClientRect(),
            "Table" => Find("TableButton")!.GetBoundingClientRect(),
            _ => Surface.GetCaretRect().Offset(Surface.Bounds.X, Surface.Bounds.Y)
        };
        var (w, h) = panel switch
        {
            "PropertyMenu" => (205, 292),
            "Link" => (356, 270), "Table" => (336, 304), _ => (166, 362)
        };
        var size = Root!.ViewportSize;
        float x = Math.Clamp(anchor.X, 8, Math.Max(8, size.Width - w - 8));
        float y = Math.Clamp(anchor.Bottom + 4, 6, Math.Max(6, size.Height - h - 6));
        box.Style = FormattableString.Invariant($"width:{w}px;left:{x}px;top:{y}px;");
        switch (panel)
        {
            case "Link":
                box.Children.Add(Box("title", Model.Editor.CurrentLink == null ? "링크 삽입" : "링크 편집"));
                if (insertLink)
                {
                    box.Children.Add(Box("small", "표시할 텍스트"));
                    box.Children.Add(Edit("LinkLabel", label, "비워 두면 주소가 표시됩니다", s => label = s));
                }
                box.Children.Add(Box("small", "링크 주소"));
                box.Children.Add(Edit("LinkAddress", address, "https://example.com, ./안내.md, #설치", s => address = s));
                if (linkError) box.Children.Add(Label("LinkError", "웹 주소, mailto:, .md 상대 경로 또는 #앵커를 입력하세요.", "error"));
                var actions = Box("row");
                if (Model.Editor.CurrentLink != null)
                    actions.Children.Add(ActionButton("RemoveLinkButton", "링크 해제", () => { Model.SetLink(null); Dismiss(); }));
                actions.Children.Add(Box("grow"));
                actions.Children.Add(ActionButton("CancelLinkButton", "취소", Dismiss));
                actions.Children.Add(ActionButton("ApplyLinkButton", "적용", ApplyLink, css: "primary"));
                box.Children.Add(actions);
                break;
            case "Remote":
                box.Style = "bottom:37px;right:55px;width:295px;";
                box.Children.Add(ActionButton("RemoteCheck", (Model.LoadRemoteImages ? "☑" : "☐") + " 외부 이미지 자동 로딩",
                    () => Model.LoadRemoteImages = !Model.LoadRemoteImages, picked: Model.LoadRemoteImages));
                box.Children.Add(Box("small", "켠 뒤에는 모든 문서에서 외부 이미지를 불러옵니다. 이미지 서버에 내 IP 주소와 요청 시각이 기록될 수 있습니다."));
                break;
            case "Styles":
                box.Class = "popup menu";
                box.Style = FormattableString.Invariant($"width:{w}px;left:{x}px;top:{y}px;gap:3px;max-height:95%;overflow-y:auto;");
                bool canFormatBlock = Model.CanFormatBlock;
                foreach (var kind in new[] { Kind.Body, Kind.H1, Kind.H2, Kind.H3, Kind.H4, Kind.H5, Kind.H6, Kind.Code })
                {
                    string title = kind switch { Kind.Body => "본문", Kind.Code => "코드 블록", _ => $"제목 {kind - Kind.H1 + 1}" };
                    box.Children.Add(ActionButton(kind.ToString(), title, () => { Dismiss(); Model.SetStyle(kind); },
                        enabled: kind == Kind.Body || canFormatBlock, picked: Model.Editor.Current.Kind == kind));
                }
                box.Children.Add(ActionButton("Mermaid", Model.DiagramAction, () => { Dismiss(); ShowDiagram(); }));
                break;
            case "Table": TableTools(box); break;
            case "PropertyMenu": PropertyMenu(box); break;
        }
        return box;
    }

    private void ShowLinkEditor()
    {
        address = Model.Editor.CurrentLink ?? "";
        insertLink = Model.Editor.CurrentLink == null && !Model.Editor.HasSelection;
        label = "";
        linkError = false;
        OpenPanel("Link", insertLink ? "LinkLabel" : "LinkAddress");
    }

    private void ApplyLink()
    {
        string url = address.Trim();
        if (LinkAddress.Parse(url) == null)
        {
            linkError = true;
            Refresh();
            Field("LinkAddress")?.Focus();
            return;
        }
        Model.SetLink(url, string.IsNullOrWhiteSpace(label) ? url : label);
        Dismiss();
    }

    private void PanelKey(KeyEvent e)
    {
        if (e.PhysicalKey == PhysicalKey.Escape) Dismiss();
        else if (panel == "Link" && e.PhysicalKey == PhysicalKey.Enter && Field("LinkLabel")?.IsFocused == true)
            Field("LinkAddress")?.Focus();
        else if (panel == "Link" && e.PhysicalKey == PhysicalKey.Enter && Field("LinkAddress")?.IsFocused == true)
            ApplyLink();
        else if (panel == "Table" && !Model.InTable && e.Target?.Id is { } id && id.StartsWith("Size") &&
            int.TryParse(id.AsSpan(4), out int i))
        {
            int target = e.PhysicalKey switch
            {
                PhysicalKey.ArrowUp => i - 8, PhysicalKey.ArrowDown => i + 8,
                PhysicalKey.ArrowLeft when i % 8 > 0 => i - 1,
                PhysicalKey.ArrowRight when i % 8 < 7 => i + 1,
                _ => -1
            };
            if ((uint)target >= 48) return;
            Find($"Size{target}")?.Focus();
        }
        else return;
        Handled(e);
    }

    private void ShowTableTools() => Model.Edit(() =>
    {
        rows = columns = 1;
        OpenPanel("Table", Model.InTable ? "AddAbove" : "Size0");
    });

    private void TableTools(Div box)
    {
        void Run(Action<Editor> change)
        {
            Dismiss();
            Model.Edit(() => change(Model.Editor));
        }
        if (Model.Editor.Current.Cell is not { } cell)
        {
            box.Children.Add(Label("SizeLabel", $"표 삽입     {rows}행 × {columns}열"));
            for (int r = 0; r < 6; r++)
            {
                var strip = Box("row");
                for (int c = 0; c < 8; c++)
                {
                    int y = r + 1, x = c + 1;
                    void Highlight() { rows = y; columns = x; Refresh(); }
                    var button = ActionButton($"Size{r * 8 + c}", "", () => Run(ed => ed.InsertTable(y, x)),
                        css: "cell", picked: rows >= y && columns >= x);
                    button.AriaLabel = $"{y}행 {x}열";
                    button.OnPointerEnter = _ => Highlight();
                    button.OnFocus = _ => Highlight();
                    strip.Children.Add(button);
                }
                box.Children.Add(strip);
            }
            return;
        }
        var editor = Model.Editor;
        var table = TableRange.At(editor.Doc, editor.Row);
        box.Children.Add(Label("PositionLabel", $"표 편집    ·    {table.RowOf(editor.Row) + 1}행 {cell.Column + 1}열"));
        Button Change(string id, string label, TableAction action) =>
            ActionButton(id, label, () => Run(e => e.ChangeTable(action)), css: "grow");
        box.Children.Add(Box("row", Change("AddAbove", "위에 행 추가", TableAction.RowAbove),
            Change("AddBelow", "아래에 행 추가", TableAction.RowBelow), Change("DeleteRow", "행 삭제", TableAction.DeleteRow)));
        box.Children.Add(Box("row", Change("AddLeft", "왼쪽 열 추가", TableAction.ColumnLeft),
            Change("AddRight", "오른쪽 열 추가", TableAction.ColumnRight), Change("DeleteColumn", "열 삭제", TableAction.DeleteColumn)));
        var current = editor.CurrentAlignment == ColumnAlignment.Default ? ColumnAlignment.Left : editor.CurrentAlignment;
        Button Align(string title, ColumnAlignment alignment) => ActionButton(alignment + "Column", title,
            () => Run(e => e.AlignColumn(alignment)), css: "grow", picked: current == alignment);
        box.Children.Add(Box("small", "열 정렬"));
        box.Children.Add(Box("row", Align("왼쪽", ColumnAlignment.Left), Align("가운데", ColumnAlignment.Center),
            Align("오른쪽", ColumnAlignment.Right)));
        box.Children.Add(Box("row", Change("DeleteTable", "표 삭제", TableAction.DeleteTable),
            ActionButton("Leave", "표 아래로 이동", () => Run(e => e.Enter(after: true)))));
    }
}
