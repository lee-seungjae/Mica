using AwAUI.Svg;

namespace Oonmo;

internal sealed partial class MainWindow
{
    private static SvgDocument Icon(string path) => SvgDocument.Parse(
        $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><path d='{path}' stroke='currentColor' fill='none' stroke-width='1.8' stroke-linecap='round' stroke-linejoin='round'/></svg>");

    private static readonly Dictionary<string, SvgDocument> Icons = new()
    {
        ["SearchButton"] = Icon("M16.5 10.5A6 6 0 1 1 4.5 10.5A6 6 0 1 1 16.5 10.5 M15 15L20 20"),
        ["FrontButton"] = Icon("M4 4H20V20H4Z M4 9H20 M8 13H10 M13 13H16 M8 16H10 M13 16H15"),
        ["NewButton"] = Icon("M5 12H19 M12 5V19"),
        ["OpenButton"] = Icon("M4 18V6H10L12 8H19V11 M4 18L7 11H21L18 18Z"),
        ["SaveButton"] = Icon("M5 5H16L19 8V19H5Z M9 19V13H15V19 M14 5V9"),
        ["UndoButton"] = Icon("M10 5L5 10L10 15 M5 10H14L17 11L19 14V18"),
        ["RedoButton"] = Icon("M14 5L19 10L14 15 M19 10H10L7 11L5 14V18"),
        ["ParagraphButton"] = Icon("M5 10L9 14L13 10"),
        ["ItalicButton"] = Icon("M11 6H18 M6 18H13 M15 6L9 18"),
        ["StrikeButton"] = Icon("M18 7Q17 4 12 4Q6 4 7 8L10 10 M14 14Q20 16 16 19Q10 22 6 17 M4 12H20"),
        ["CodeButton"] = Icon("M7 7L2 12L7 17 M17 7L22 12L17 17 M10 20L14 4"),
        ["RuleButton"] = Icon("M3 12H21"),
        ["MermaidButton"] = Icon("M8 3H16V9H8Z M12 9V12 M5 15V12H19V15 M2 15H8V21H2Z M16 15H22V21H16Z"),
        ["LinkButton"] = Icon("M9 15L15 9 M9 11L6.5 13.5A3.54 3.54 0 0 0 11.5 18.5L14 16 M10 8L12.5 5.5A3.54 3.54 0 0 1 17.5 10.5L15 13"),
        ["ImageButton"] = Icon("M5 4.5H19Q20.5 4.5 20.5 6V18Q20.5 19.5 19 19.5H5Q3.5 19.5 3.5 18V6Q3.5 4.5 5 4.5Z M4 17L9 12L12 15L16 10L20 14 M10 8.5A1.3 1.3 0 1 1 7.4 8.5A1.3 1.3 0 1 1 10 8.5"),
        ["TableButton"] = Icon("M5 4.5H19Q20.5 4.5 20.5 6V18Q20.5 19.5 19 19.5H5Q3.5 19.5 3.5 18V6Q3.5 4.5 5 4.5Z M4 9.5H20 M4 14.5H20 M10 10V19"),
        ["BulletButton"] = Icon("M9 6H21 M9 12H21 M9 18H21 M3 6H6 M3 12H6 M3 18H6"),
        ["NumberButton"] = Icon("M9 6H21 M9 12H21 M9 18H21 M3 6L5 5V9 M3 14Q7 12 6 15L3 18H6"),
        ["TaskButton"] = Icon("M8 5H16Q19 5 19 8V16Q19 19 16 19H8Q5 19 5 16V8Q5 5 8 5Z M8 12L11 15L16 9"),
        ["OutdentButton"] = Icon("M4 5H20 M11 10H20 M11 14H20 M4 19H20 M7 9L4 12L7 15"),
        ["IndentButton"] = Icon("M4 5H20 M11 10H20 M11 14H20 M4 19H20 M4 9L7 12L4 15"),
        ["ListSpacingButton"] = Icon("M5 4V20 M2 7L5 4L8 7 M2 17L5 20L8 17 M11 5H21 M11 12H21 M11 19H21"),
        ["QuoteButton"] = Icon("M5 7H11V13L9 17L6 19L5 17L8 15L9 13H5Z M14 7H20V13L18 17L15 19L14 17L17 15L18 13H14Z"),
        ["BoldButton"] = Icon("M7 5H13Q18 5 18 8.5T13 12H7V5 M7 12H14Q19 12 19 15.5T14 19H7V12"),
    };

    private bool toolDown, cancelled;
    private IDisposable? tooltipDelay;
    private (Element Anchor, string Text)? tooltip;

    private Button WithTooltip(Button button, string text)
    {
        button.OnPointerEnter = e =>
        {
            if (e.PointerType == PointerType.Touch || e.Buttons != PointerButtons.None) return;
            HideTooltip();
            var anchor = e.CurrentTarget!;
            tooltipDelay = Root!.Clock!.Schedule(TimeSpan.FromMilliseconds(300), () =>
            {
                tooltipDelay = null;
                if (!anchor.IsVisible || anchor.Root != Root) return;
                tooltip = (anchor, text);
                Refresh();
            });
        };
        button.OnPointerLeave = _ => HideTooltip();
        return button;
    }

    private void HideTooltip()
    {
        tooltipDelay?.Dispose();
        tooltipDelay = null;
        if (tooltip == null) return;
        tooltip = null;
        Refresh();
    }

    private void PositionTooltip()
    {
        if (tooltip is not { } tip || Find("ToolbarTooltip") is not { } box) return;
        var anchor = tip.Anchor.GetBoundingClientRect();
        // 버튼 모서리에서도 손 모양 포인터가 첫 글자를 덮지 않도록 두 축에 여백을 둔다.
        const float gap = 6, margin = 8;
        float right = Root!.ViewportSize.Width - margin - (anchor.Right + gap);
        float left = anchor.Left - gap - margin;
        // 어느 쪽에도 한 줄로 들어가지 않으면 넓은 쪽에서 줄을 바꾼다.
        float limit = MathF.Floor(Math.Max(right, left));
        box.SetStyleOverride("max-width", FormattableString.Invariant($"{limit}px"));
        float width = box.GetBoundingClientRect().Width;
        float x = width <= right || right >= left ? anchor.Right + gap : anchor.Left - gap - width;
        // 창을 좁혀도 직전 위치가 다음 너비 측정에 영향을 주지 않게 그릴 위치만 옮긴다.
        box.SetStyleOverride("transform", FormattableString.Invariant($"translate({MathF.Round(x)}px,{anchor.Bottom + gap}px)"));
    }

    private Button Tool(string id, string hint, Action run, bool enabled = true, bool active = false)
    {
        var button = new Button
        {
            Id = id, Ref = RefFor(id), TabIndex = -1, AriaLabel = hint,
            Class = "tool" + (active ? " linked" : ""),
            Disabled = Model.Busy || !enabled,
            OnPointerDown = e =>
            {
                e.PreventDefault();
                toolDown = true;
                cancelled = false;
            },
            OnClick = _ =>
            {
                if (cancelled || Model.Busy || !enabled) return;
                Surface.Focus();
                run();
            }
        };
        if (id == "ParagraphButton")
        {
            button.Style = "flex-basis:104px;gap:4px;font-size:13px;";
            button.Children.Add(Label("ParagraphLabel", Model.ParagraphStyle, "ellipsis"));
        }
        button.Children.Add(new AwAUI.UI.Svg(Icons[id]) { Width = 22, Height = 22, Style = "pointer-events:none;" });
        if (id == "SaveButton")
        {
            button.Class = "primary";
            button.Style = "gap:5px;min-width:80px;";
            button.Children.Add("저장");
        }
        return WithTooltip(button, hint);
    }

    private void SwitchMode(bool source)
    {
        Model.SetSourceMode(source);
        Surface.Focus();
    }

    private Button ModeButton(bool source)
    {
        var button = ActionButton(source ? "SourceMode" : "BodyMode", source ? "소스" : "본문",
            () => SwitchMode(source), !Model.Busy, "mode", Model.SourceMode == source);
        button.OnPointerDown = e => e.PreventDefault();
        return WithTooltip(button, OperatingSystem.IsMacOS() ? "본문 · 소스 전환   ⌘+/" : "본문 · 소스 전환   Ctrl+/");
    }

    private Node Header() => Box("row head",
        new Image { Source = Logo, Width = 36, Height = 36, Alt = "" },
        Label("AppName", "oonmo", "brand"), Label("DocumentName", Model.FileName, "grow ellipsis"),
        Box("row modes", ModeButton(false), ModeButton(true)),
        Tool("SearchButton", "찾기   Ctrl+F  ·  바꾸기   Ctrl+H", () => ShowSearch(false), active: Model.Search.IsOpen),
        Tool("NewButton", "새 문서   Ctrl+N", Model.New),
        Tool("OpenButton", "파일 열기   Ctrl+O", Model.Open),
        Tool("SaveButton", "저장   Ctrl+S", Model.Save));

    private Node Toolbar() => Box("row toolbar",
        Tool("UndoButton", "실행 취소   Ctrl+Z", Model.Undo, Model.CanUndo),
        Tool("RedoButton", "다시 실행   Ctrl+Shift+Z", Model.Redo, Model.CanRedo),
        Box("separator"),
        Tool("ParagraphButton", "문단 스타일", () => OpenPanel("Styles", "Body"), !Model.InTable),
        Box("separator"),
        Tool("BoldButton", "굵게   Ctrl+B", () => Model.Toggle(Mark.Bold), Model.CanFormatInline, Model.Bold),
        Tool("ItalicButton", "기울임   Ctrl+I", () => Model.Toggle(Mark.Italic), Model.CanFormatInline, Model.Italic),
        Tool("StrikeButton", "취소선   Ctrl+Shift+X", () => Model.Toggle(Mark.Strike), Model.CanFormatInline, Model.Strike),
        Tool("CodeButton", "인라인 코드   Ctrl+E", () => Model.Toggle(Mark.Code), Model.CanFormatInline, Model.InlineCode),
        Tool("LinkButton", "링크 삽입 또는 편집   Ctrl+K", Model.EditLink, Model.CanEditLink, Model.Linked),
        Tool("ImageButton", Model.ImageAction, Model.ImageCommand),
        Tool("TableButton", Model.TableActionLabel, ShowTableTools, Model.CanUseTable, Model.InTable),
        Tool("FrontButton", Metadata == null ? "Frontmatter 삽입" : "Frontmatter 편집", ShowProperties, active: property != null),
        Box("separator"),
        Tool("BulletButton", "글머리 목록", () => Model.ToggleBlock(Kind.Bullet), !Model.InTable, Model.Bullet),
        Tool("NumberButton", "번호 목록", () => Model.ToggleBlock(Kind.Number), !Model.InTable, Model.Number),
        Tool("TaskButton", "체크리스트", () => Model.ToggleBlock(Kind.Task), !Model.InTable, Model.TaskList),
        Tool("OutdentButton", "목록 내어쓰기   Shift+Tab", Model.Outdent, Model.CanOutdent),
        Tool("IndentButton", "목록 들여쓰기   Tab", Model.Indent, Model.CanIndent),
        Tool("ListSpacingButton", Model.ListSpacingHint, Model.ToggleListSpacing, Model.CanToggleListSpacing, Model.LooseList),
        Tool("QuoteButton", "인용문", () => Model.ToggleBlock(Kind.Quote), Model.CanFormatBlock, Model.Quote));

    private Node Footer() => Box("row bottom small",
        Label("StatusLabel", Model.Message, "grow ellipsis"),
        ActionButton("RemoteButton", Model.RemoteImagesLabel, () => OpenPanel("Remote", "RemoteCheck"),
            !Model.Busy, picked: Model.LoadRemoteImages),
        Label("CharacterCount", Model.Count));

    private Node FileWarning() => Box("row warning", Box("grow", Model.FileWarning),
        Model.FileMissing ? ActionButton("RecreateButton", "다시 만들기", Model.Recreate, !Model.Busy)
            : ActionButton("ReloadButton", "다시 열기", Model.Reload, !Model.Busy),
        ActionButton("CopyButton", "다른 이름으로 저장", Model.SaveCopy, !Model.Busy));
}
