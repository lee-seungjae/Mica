namespace Oonmo;

internal sealed partial class MainWindow
{
    // 한 번에 한 셀만 입력 컨트롤로 바꾼다. 확정 전 입력은 Esc로 취소할 수 있다.
    private FrontValue? property;
    private string draft = "", propertyError = "";
    private int propertyColumn;
    private Rect propertyAnchor;
    private Frontmatter? Metadata => Model.Editor.Doc.Frontmatter;

    private void ShowProperties()
    {
        Surface.ScrollOffset = 0;
        if (Metadata is not { } meta)
        {
            Model.Edit(Model.Editor.InsertFrontmatter);
            if (Metadata is { Columns: > 0 } created) BeginProperty(created.Items[1], 0);
        }
        else if (meta.Error != null) EditYaml();
        else BeginProperty(meta.Items[0], 0);
    }

    private void EditYaml()
    {
        SwitchMode(true);
        if (Model.SourceMode) Model.Editor.Move(Model.Editor.Doc.Blocks.Count > 1 ? Model.Editor.Doc.Start(1) : 0);
    }

    private void PropertyPressed(FrontValue? node, int column, bool menu)
    {
        if (node == null)
        {
            if (column < 0) EditYaml();
            else AddProperty();
        }
        else if (menu)
        {
            propertyColumn = column;
            propertyAnchor = Surface.PropertyBounds(node).Offset(Surface.Bounds.Left, Surface.Bounds.Top);
            OpenPanel("PropertyMenu", "EditProperty");
        }
        else if (node.Kind == FrontKind.Boolean)
        {
            Model.Edit(() => Model.Editor.EditProperty(node, node.Checked ? "false" : "true"));
        }
        else BeginProperty(node, column);
    }

    private void AddProperty()
    {
        int column = Metadata!.Columns;
        Model.Edit(Model.Editor.AddProperty);
        if (Metadata is { } meta && meta.Columns > column) BeginProperty(meta.Items[column * 2], column);
    }

    private void BeginProperty(FrontValue node, int column)
    {
        if (node.Kind == FrontKind.Alias) { EditYaml(); return; }
        property = node;
        propertyColumn = column;
        propertyError = "";
        draft = node.Text;
        Surface.RevealProperty(node);
        Refresh();
        FocusAfterLayout("PropertyInput", true);
    }

    private bool FinishProperty(bool cancel = false, bool focus = true)
    {
        if (property is not { } node) return true;
        property = null;
        if (!cancel)
        {
            try { Model.Editor.EditProperty(node, draft); }
            catch (InvalidDataException error)
            {
                property = node;
                propertyError = error.Message;
                Refresh();
                FocusAfterLayout("PropertyInput");
                return false;
            }
        }
        propertyError = "";
        if (focus) Surface.Focus();
        Refresh();
        return true;
    }

    private bool PropertyKey(KeyEvent e)
    {
        if (property is not { } node) return false;
        bool shift = e.Modifiers.HasFlag(KeyModifiers.Shift);
        if (e.PhysicalKey == PhysicalKey.Escape) FinishProperty(cancel: true);
        else if (e.PhysicalKey == PhysicalKey.Tab)
        {
            int count = Metadata!.Columns;
            int target = propertyColumn + (node.IsKey ? 0 : count) + (shift ? -1 : 1);
            if (FinishProperty() && target >= 0 && target < 2 * count)
            {
                int column = target % count;
                BeginProperty(Metadata!.Items[2 * column + (target >= count ? 1 : 0)], column);
            }
        }
        else if (e.PhysicalKey is PhysicalKey.Enter or PhysicalKey.NumpadEnter && !shift) FinishProperty();
        else if (e.HasPrimaryModifier && e.PhysicalKey is PhysicalKey.KeyS or PhysicalKey.Slash or PhysicalKey.KeyW
            or PhysicalKey.KeyN or PhysicalKey.KeyO or PhysicalKey.KeyF or PhysicalKey.KeyH)
        {
            if (FinishProperty())
            {
                if (e.PhysicalKey == PhysicalKey.KeyS) Model.SaveDocument(shift);
                else return false;
            }
        }
        else return false;
        Handled(e);
        return true;
    }

    private void PropertyInput(Div body, FrontValue node)
    {
        var box = Surface.PropertyBounds(node);
        float width = Math.Max(100, box.Width);
        width = Math.Min(width, Math.Max(100, Surface.Bounds.Width - 64));
        float x = Math.Clamp(box.Left, 32, Math.Max(32, Surface.Bounds.Width - width - 32));
        float height = Math.Clamp(box.Height, 37, Math.Max(80, Surface.Bounds.Height - 48));
        bool multi = node.Kind is FrontKind.Literal or FrontKind.Sequence or FrontKind.Mapping ||
            node.Text.Contains('\n') || height > 45;
        var input = Edit("PropertyInput", draft, node.IsKey ? "속성 이름" : "값", text =>
        {
            draft = text;
            if (propertyError.Length > 0) { propertyError = ""; Refresh(); }
        }, multi);
        input.Key = "property-input";
        input.Style = FormattableString.Invariant($"position:absolute;left:{x}px;top:{box.Top}px;width:{width}px;height:{height}px;z-index:1;font-size:16px;border-radius:2px;border:2px solid #127669;padding:5px 10px;");
        body.Children.Add(input);
        if (propertyError.Length == 0) return;
        var error = Label("PropertyError", propertyError, "error");
        error.Style = FormattableString.Invariant($"position:absolute;left:32px;top:{box.Top + height + 2}px;max-width:90%;background:#fff1cf;padding:8px;z-index:2;");
        body.Children.Add(error);
    }

    private void PropertyMenu(Div box)
    {
        if (Metadata is not { } meta) return;
        box.Class = "popup menu";
        int i = propertyColumn;
        void Change(Action action) { Dismiss(); Model.Edit(action); }
        box.Children.Add(ActionButton("EditProperty", "값 편집", () => { Dismiss(); BeginProperty(meta.Items[2 * i + 1], i); }));
        box.Children.Add(ActionButton("AddProperty", "속성 추가", () => { Dismiss(); AddProperty(); }, meta.CanArrange));
        box.Children.Add(ActionButton("MoveLeft", "왼쪽으로 이동", () => Change(() => Model.Editor.MoveProperty(i, -1)), meta.CanArrange && i > 0));
        box.Children.Add(ActionButton("MoveRight", "오른쪽으로 이동", () => Change(() => Model.Editor.MoveProperty(i, 1)), meta.CanArrange && i < meta.Columns - 1));
        box.Children.Add(ActionButton("DeleteProperty", "속성 삭제", () => Change(() => Model.Editor.DeleteProperty(i)), meta.CanArrange));
        box.Children.Add(ActionButton("RemoveFront", "Frontmatter 삭제", () => Change(Model.Editor.RemoveFrontmatter)));
        box.Children.Add(ActionButton("EditYaml", "소스에서 편집", () => { Dismiss(); EditYaml(); }));
    }
}
