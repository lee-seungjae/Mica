namespace Oonmo;

internal abstract class WindowView : Component
{
    private static readonly Bitmap AppIcon = LoadIcon();
    protected static readonly ImageSource Logo = ImageSource.FromBitmap(AppIcon);

    private static Bitmap LoadIcon()
    {
        using var stream = typeof(WindowView).Assembly.GetManifestResourceStream("Oonmo.ico")!;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return AwAUI.Imaging.IcoCodec.Decode(data);
    }

    internal Window Window { get; }
    internal UIHost Host => Window.Host!;
    private readonly Dictionary<string, Ref<Element>> references = [];
    protected Ref<Element> RefFor(string name)
    {
        if (!references.TryGetValue(name, out var reference)) references[name] = reference = new();
        return reference;
    }
    protected Element? Find(string id) => references.GetValueOrDefault(id)?.Current;
    protected InputElement? Field(string id) => Find(id) as InputElement;
    protected bool Composing => Root?.Input.TextInputTarget?.CompositionText is { Length: > 0 };

    protected WindowView(string title, int width, int height, int minWidth, int minHeight, bool main = false)
    {
        Window = new(new WindowOptions
        {
            Title = title, Icon = AppIcon, Size = new(width, height), MinWidth = minWidth, MinHeight = minHeight,
            ShowInTaskbar = main, StartupLocation = main ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        }) { Content = this };
        Window.Styles.Add(Styles);
        Window.Opened += _ => Opened();
        Window.Closed += _ => Closed();
    }

    protected override void OnMount()
    {
        // 파일·그림 작업의 await 이후에도 같은 창을 만든 UI 스레드에서 후속 처리를 한다.
        if (SynchronizationContext.Current is not UiContext)
            SynchronizationContext.SetSynchronizationContext(new UiContext(Root!.Host!.Dispatcher!));
    }
    protected virtual void Opened() { }
    protected virtual void Closed() { }
    protected void Refresh()
    {
        if (IsMounted) Invalidate();
    }
    protected void FocusAfterLayout(string id, bool select = false)
    {
        Root!.RequestAfterLayout(() =>
        {
            var element = Find(id);
            element?.Focus();
            if (select && element is InputElement input) input.SelectAll();
        });
    }
    protected static void Handled(Event e)
    {
        e.PreventDefault();
        e.StopPropagation();
    }
    protected static Div Box(string css, params Node[] children) =>
        new() { Class = css, Children = new NodeList(children) };
    protected static Div Label(string id, string value, string css = "") =>
        new() { Id = id, Class = css, Children = { value } };
    protected Button ActionButton(string id, string label, Action action, bool enabled = true,
        string css = "", bool picked = false) => new(label)
    {
        Id = id, Ref = RefFor(id), Class = css + (picked ? " linked" : ""),
        Disabled = !enabled, OnClick = _ => { if (enabled) action(); }
    };
    protected Input Edit(string id, string value, string placeholder, Action<string> change, bool multiline = false)
    {
        Input input = multiline ? new TextArea() : new Input();
        input.Id = id;
        input.Ref = RefFor(id);
        input.AriaLabel = placeholder;
        input.Placeholder = placeholder;
        input.Value = value;
        input.OnInput = e => change(e.Value);
        return input;
    }

    private static readonly AwAUI.Css.StyleSheet Styles = AwAUI.Css.StyleSheet.Parse("""
        .root { width:100%;height:100%;display:flex;flex-direction:column;font:14px "Malgun Gothic","Apple SD Gothic Neo","Noto Sans CJK KR",sans-serif;color:#243738;background:#fffffd; }
        .row { display:flex;align-items:center;flex-direction:row;gap:8px; }
        .column { display:flex;flex-direction:column;gap:10px; }
        .dialog { padding:22px;gap:14px;background:#fafcfb; }
        .grow { flex:1 1 0;min-width:0;min-height:0; }
        .ellipsis { white-space:nowrap;overflow:hidden;text-overflow:ellipsis; }
        .small { font-size:12px;color:#536665; }
        .title { font-size:17px;font-weight:bold; }
        .error { color:#ac3d34;font-size:13px; }
        button { display:flex;align-items:center;justify-content:center;cursor:pointer;white-space:nowrap;
            background:#eff4f2;color:#344949;border:0;border-radius:6px;height:32px;padding:0 10px;font:inherit; }
        button:hover { background:#dfece7; }
        button:focus-visible { outline:2px solid #459488; }
        button.primary { background:#127669;color:white;font-weight:bold; }
        button.primary:hover { background:#0f6559; }
        button.linked { color:#0c7161;background:#d5eee5; }
        button:disabled { opacity:0.38;cursor:default; }
        input,textarea { color:#202d31;background:white;font:inherit;border:1px solid #c9d8d4;border-radius:5px;padding:5px 8px;min-width:0; }
        input { height:32px; }
        input:focus,textarea:focus { border-color:#127669; }
        .head { height:58px;padding:0 23px;gap:9px;border-bottom:1px solid #e1e7e5; }
        .modes { background:#f1f5f4;border:1px solid #dce6e3;border-radius:8px;padding:2px;gap:2px; }
        button.mode { background:transparent;color:#536665;font-size:13px;height:28px;padding:0 11px; }
        button.mode:hover { background:#e4efea; }
        button.mode.linked { background:white;color:#0c7161;font-weight:bold;border:1px solid #c9ded9; }
        .brand { font-weight:bold;font-size:21px;margin-right:20px; }
        .toolbar { height:50px;justify-content:center;gap:0;background:#f9fbfa;border-bottom:1px solid #e1e7e5; }
        .tool { background:transparent;padding:0;flex:0 1 38px;min-width:24px;height:33px; }
        .tool:hover { background:#e4efea; }
        .toolbar-tooltip { position:absolute;left:0;top:0;z-index:5;pointer-events:none;white-space:pre-wrap;
            background:#202d31;color:white;font-size:13px;padding:5px 11px;border-radius:6px; }
        .separator { margin:0 6px;height:18px;width:1px;background:#d9e3df; }
        .bottom { height:35px;padding:0 23px;border-top:1px solid #e1e7e5; }
        .popup { position:absolute;display:flex;flex-direction:column;background:white;border:1px solid #d5dfdb;
            box-shadow:0 5px 20px #173e3424;border-radius:9px;padding:12px;gap:6px;z-index:4; }
        .menu button { justify-content:flex-start; }
        .slash-menu { padding:6px;gap:0;overflow-y:auto; }
        .slash-item { flex:0 0 32px;flex-direction:row;gap:10px;padding:0 12px 0 8px;background:transparent; }
        .slash-item:hover { background:#eaf4f0; }
        .slash-icon { width:23px;display:flex;align-items:center;justify-content:center;font-size:13px;font-weight:bold; }
        .warning { background:#fff1cf;padding:6px 16px; }
        .find { right:23px;top:9px;width:478px;z-index:2; }
        .find input { flex:1; }
        .find button { font-size:13px; }
        .cell { flex:1;height:25px;border-radius:3px;padding:0;border:1px solid #d7e3df; }
        .track { position:absolute;right:0;top:0;bottom:0;width:13px; }
        .thumb { position:absolute;right:2px;width:8px;background:#c3d1cd;border-radius:4px;cursor:pointer; }
        .thumb:hover { background:#91a7a1; }
        """);
}
