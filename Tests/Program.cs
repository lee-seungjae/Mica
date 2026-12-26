using System.Text;
using Oonmo;
using static Checks;

if (args is ["--send-window-request", var name, .. var request])
{
    using var client = new SingleInstance(name);
    if (client.TryAcquire()) throw new Exception("실행 중인 앱의 잠금을 찾지 못했습니다.");
    client.Send(StartupOptions.Parse(request).Paths).GetAwaiter().GetResult();
    return;
}

if (args is ["--roundtrip", .. var options])
{
    Environment.ExitCode = MarkdownProperties.Run(options);
    return;
}

FrontmatterTests.Model();
SourceEditing.Model();
Diagrams.Model();
FileSafety.Model();
Images.Model();
ImageCodecs.Run();
ImageResizing.Model();
RemoteImages.Model();
Tables.Model();
Containers.Legacy();
Containers.Structure();
if (Environment.GetEnvironmentVariable("OONMO_TEST_WEBVIEW") == "1")
    Diagrams.Native().GetAwaiter().GetResult();

Checks.Run();
InlineMarkdown.Run();
Paragraphs.Run();
ParagraphBoundaries.Run();
NumberedLists.Run();
NestedLists.Run();
ListSpacing.Run();
Search.Model();
BlockPaste.Run();
Links.Model();
InlineDestinations.Run();
ReferenceLinks.Run();
WordEditing.Model();
Formatting.Model();
Deletion.Run();
TypingHistory.Model();
InputCharacters.Model();
Notifications.Model();
if (args is ["--model-only"])
{
    Console.WriteLine($"{Checks.Count} checks passed");
    return;
}

RunDesktop((lifetime, window) =>
{
    var workspace = window.Surface;
    var files = new TestDialogs();
    window.Model.Dialogs = files;
    Eq((workspace.Editor.Doc.Text, window.Model.FileName, window.Model.Dirty), ("", "제목 없음.md", false), "빈 문서로 시작");
    using var sample = new StreamReader(typeof(Checks).Assembly.GetManifestResourceStream("jeju.md")!);
    files.NextOpen = new MemoryFile("제주 여행.md", sample.ReadToEnd());
    window.Model.LoadFixture();
    PumpUi();
    var ime = window.Ime.Client ?? throw new Exception("Missing IME client");
    var ctrl = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
    if (args.Length > 0 && !args.Contains("--diagrams-only") && !args.Contains("--windows-only"))
    {
        using var frame = window.Capture() ?? throw new Exception("Missing frame");
        PngCodec.Save(frame, args[0]);
    }

    void Key(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
    {
        window.KeyDown(key, modifiers);
        window.KeyUp(key, modifiers);
    }

    void Text(string s) => window.TextInput(s);
    void Open(string source)
    {
        files.NextOpen = new MemoryFile("test.md", source);
        window.Model.LoadFixture();
    }

    Eq(workspace.IsFocused, true, "surface focus");
    if (!args.Contains("--diagrams-only"))
        WindowManagement.Run(lifetime, ctrl, args.Contains("--windows-only") || Environment.GetEnvironmentVariable("OONMO_TEST_IPC") == "1");
    if (args.Contains("--windows-only"))
    {
        window.Close();
        Console.WriteLine($"{Checks.Count} checks passed");
        return;
    }
    Diagrams.Dialog(lifetime);
    if (args.Contains("--diagrams-only"))
    {
        window.Close();
        Console.WriteLine($"{Checks.Count} checks passed");
        return;
    }
    FrontmatterTests.Window(lifetime);
    Images.Window(lifetime);
    FileSafety.Window(lifetime);
    ImageResizing.Window(lifetime);
    RemoteImages.Window(lifetime);
    Tables.Window(lifetime);
    SlashMenuTests.Window();
    // 키보드 입력 전에 포인터 이벤트를 받는 컨트롤을 확인한다. 화면 배율을 바꾼 뒤에도 반복한다.
    Point InEditor(Point local) => ToWindow(workspace, local);
    bool Targets(Element control, Point point) => window.Host.Root.Input.HitTester!.HitTest(point) is Element hit &&
        control.IsInclusiveAncestorOf(hit);

    void ClickAt(Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point);
        window.MouseUp(point);
    }

    foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
    {
        window.SetScale(scale);
        using var frame = window.Capture();
        var subtitle = InEditor(workspace.GetTextBounds(workspace.Editor.Doc.Start(1) + 2).Center);
        var margin = new Point(12, subtitle.Y);
        var bold = Center(window.Get("BoldButton"));
        Eq(Targets(workspace.Element!, subtitle), true, $"editor text target at scale {scale}");
        Eq(Targets(workspace.Element!, margin), true, $"editor margin target at scale {scale}");
        Eq(Targets(window.Get("BoldButton"), bold), true, $"native bold button at scale {scale}");
        Eq(Targets(window.Get("SaveButton"), Center(window.Get("SaveButton"))), true, $"native save button at scale {scale}");
        window.MouseMove(subtitle);
        Eq(workspace.Element!.ComputedStyle!.Cursor.ToString(), "Text", "text hover before a click");
        var status = window.Get("StatusLabel").TextContent;
        window.MouseMove(bold);
        Eq(window.Get("BoldButton").ComputedStyle!.Cursor.ToString(), "Pointer", "toolbar hover before a click");
        Eq(window.Get("BoldButton").States.HasFlag(PseudoStates.Hover), true, "real toolbar control receives hover");
        WaitForUi(() => window.Visible("ToolbarTooltip"));
        var tip = window.Get("ToolbarTooltip");
        Eq(tip.TextContent, "굵게   Ctrl+B", "굵게 버튼의 기능과 단축키 표시");
        Eq(window.Get("StatusLabel").TextContent, status, "툴팁을 읽는 동안 저장 상태 유지");
        var bounds = tip.GetBoundingClientRect();
        var anchor = window.Get("BoldButton").GetBoundingClientRect();
        Eq(Math.Abs(bounds.Left - anchor.Right - 6) <= 1 && Math.Abs(bounds.Top - anchor.Bottom - 6) <= 1,
            true, $"배율 {scale}에서 굵게 버튼 오른쪽 아래에 툴팁 배치");
        window.MouseMove(new Point(anchor.Right - 2, anchor.Bottom - 2));
        Eq(tip.GetBoundingClientRect(), bounds, "버튼 안에서 포인터를 움직여도 툴팁 위치 고정");
        Eq(Targets(workspace.Element!, bounds.Center), true, "툴팁 위치의 클릭은 본문에 전달");
        ClickAt(subtitle);
        Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(1) + 2, "place caret in subtitle");
        ClickAt(margin);
        Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(1), "blank margin selects line start");
        ClickAt(bold);
        Eq(workspace.Editor.Style.Has(Mark.Bold), true, "toolbar receives click");
        Eq(workspace.IsFocused, true, "editor focus survives toolbar click");
        Eq(window.Get("BoldButton").HasClass("linked"), true, "bold toggle follows model");
        ClickAt(InEditor(workspace.GetTextBounds(0).Center));
        Eq(workspace.Editor.Caret, 0, "return to title with mouse");
        Eq(workspace.Editor.Style.Has(Mark.Bold), false, "moving clears pending style");
    }
    window.SetScale(1);
    ToolbarTooltips.Window(window);

    // 드래그 중 포커스가 바뀌면 다른 앱이 마우스 버튼을 놓는 이벤트를 받을 수 있다.
    var start = InEditor(workspace.GetTextBounds(0).Center - new Point(12, 0));
    window.MouseDown(start);
    Eq(workspace.Element!.HasPointerCapture(1), true, "drag captures the pointer");
    window.Host.Root.FocusManager.ClearFocus();
    Eq(workspace.IsFocused, false, "focus left the workspace");
    Eq(!workspace.Element!.HasPointerCapture(1), true, "release the pointer on focus loss before mouse-up");
    window.MouseUp(start);
    workspace.Focus();
    window.MouseMove(InEditor(workspace.GetTextBounds(2).Center));
    Eq(workspace.Editor.HasSelection, false, "interrupted drag stays cancelled");

    var newButton = Center(window.Get("NewButton"));
    window.MouseDown(newButton);
    Eq(workspace.Editor.Doc.Text.Length > 0, true, "do not open a dialog or replace a document on mouse-down");
    window.MouseUp(start);
    Eq(workspace.Editor.Doc.Text.Length > 0, true, "release outside cancels the toolbar command");
    window.MouseDown(newButton);
    Key(PhysicalKey.Escape);
    Eq(!window.Get("NewButton").HasPointerCapture(1), true, "Escape releases the pressed toolbar button");
    window.MouseUp(newButton);
    Eq(workspace.Editor.Doc.Text.Length > 0, true, "cancelled click cannot run on release");

    Eq(window.Get("DocumentName").TextContent, "제주 여행.md", "document name binding");
    Eq(window.Get("ParagraphLabel").TextContent, "제목 1", "heading style label");
    Eq(!window.Get("UndoButton").IsDisabled, false, "undo unavailable initially");
    Eq(window.Visible("DocumentScroll"), false, "short document fits without scrolling");
    ClickAt(Center(window.Get("ParagraphButton")));
    Eq(window.Visible("Styles"), true, "open style menu");
    var heading = window.Get("H2");
    var popup = window;
    using (var menuFrame = popup.Capture())
    {
        if (args.Length > 1) PngCodec.Save(menuFrame, args[1]);
    }
    var headingPoint = Center(heading);
    popup.MouseMove(headingPoint);
    popup.MouseDown(headingPoint);
    popup.MouseUp(headingPoint);
    PumpUi();
    Eq(window.Visible("Styles"), false, "style menu dismisses");
    Eq(workspace.Editor.Current.Kind, Kind.H2, "select heading via menu");
    Eq(window.Get("ParagraphLabel").TextContent, "제목 2", "updated heading label");
    Eq(workspace.IsFocused, true, "focus returns from flyout");
    Eq(window.Get("DocumentName").TextContent, "제주 여행.md  •", "unsaved changes indicator");
    Eq(!window.Get("UndoButton").IsDisabled, true, "undo available after style change");
    ClickAt(Center(window.Get("UndoButton")));
    Eq(workspace.Editor.Current.Kind, Kind.H1, "undo action from toolbar");
    Eq(!window.Get("RedoButton").IsDisabled, true, "redo available after undo");
    ClickAt(Center(window.Get("RedoButton")));
    Eq(workspace.Editor.Current.Kind, Kind.H2, "redo action from toolbar");
    Key(PhysicalKey.KeyZ, ctrl);

    // 창 너비를 최소로 줄여도 모든 도구가 보이고 문서 내용은 그대로여야 한다.
    var originalWidth = window.Native.ClientSize.Width;
    window.Resize((float)window.Window.Options.MinWidth!.Value);
    using (var narrow = window.Capture())
    {
        Eq(Targets(window.Get("QuoteButton"), Center(window.Get("QuoteButton"))), true, "last tool stays reachable");
        Eq(Targets(window.Get("SaveButton"), Center(window.Get("SaveButton"))), true, "save fits at minimum width");
        Eq(workspace.Bounds.Width, (float)window.Window.Options.MinWidth!.Value, "editor rewraps to fit the window");
    }
    window.Resize(originalWidth);
    using (window.Capture()) { }

    // 첫 제목부터 부제, 다음 제목과 본문까지 차례로 이동한다.
    for (int i = 1; i <= 3; i++)
    {
        Key(PhysicalKey.ArrowDown);
        Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(i), $"sample down to row {i}");
    }
    for (int i = 2; i >= 0; i--)
    {
        Key(PhysicalKey.ArrowUp);
        Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(i), $"sample up to row {i}");
    }
    var task = workspace.GetTextBounds(workspace.Editor.Doc.Start(8));
    window.MouseDown(InEditor(new Point(task.X - 20, task.Center.Y)));
    window.MouseUp(InEditor(new Point(task.X - 20, task.Center.Y)));
    Eq(workspace.Editor.Doc.Blocks[8].Done, true, "check task");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.Editor.Doc.Blocks[8].Done, false, "uncheck");
    var word = workspace.GetTextBounds(0, 2);
    window.MouseDown(InEditor(new Point(word.X, word.Center.Y)));
    window.MouseMove(InEditor(new Point(word.Right, word.Center.Y)));
    window.MouseUp(InEditor(new Point(word.Right, word.Center.Y)));
    Eq(workspace.Editor.SelectedText, "제주", "drag");
    Eq(window.Get("CharacterCount").TextContent, "2자 선택", "selection count binding");
    ClickAt(Center(window.Get("ItalicButton")));
    Eq(workspace.Editor.SelectedText, "제주", "toolbar preserves selection");
    Eq(workspace.Editor.Style.Has(Mark.Italic), true, "toolbar formats selected text");
    Eq(window.Get("ItalicButton").HasClass("linked"), true, "selected state is displayed");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(window.Get("ItalicButton").HasClass("linked"), false, "keyboard undo updates the toolbar");
    window.MouseMove(Center(window.Get("NewButton")));
    WaitForUi(() => window.Visible("ToolbarTooltip"));
    Eq(window.Get("ToolbarTooltip").TextContent, "새 문서   Ctrl+N", "상단 새 문서 버튼에도 툴팁 표시");
    window.Model.Blank();
    Text("#"); Text(" ");
    Eq(workspace.Editor.Current.Kind, Kind.H1, "live heading");
    window.Ime.Compose("ㅎ", 1);
    window.Ime.Compose("하", 1);
    PumpUi();
    Eq(workspace.Editor.Doc.Text, "하", "preedit");
    Text("한");
    window.Ime.CancelComposition();
    PumpUi();
    Eq(workspace.Editor.Doc.Text, "한", "IME commit");
    Key(PhysicalKey.Enter);
    Text("**"); Text("본문"); Text("**");
    Eq(workspace.Editor.Doc.Text, "한\n본문", "live shortcut");
    var output = new MemoryFile("test.md", "");
    files.NextSave = output;
    ClickAt(Center(window.Get("SaveButton")));
    window.MouseMove(InEditor(workspace.GetCaretRect().Center));
    Eq(window.Get("DocumentName").TextContent, "test.md", "name after using save button");
    Eq(window.Get("StatusLabel").TextContent, "저장 완료", "saved status binding");
    Key(PhysicalKey.KeyS, ctrl);
    Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "# 한\n\n**본문**", "save file");

    foreach (int firstNumber in new[] { 1, 5 })
    {
        window.Model.Blank();
        Text($"{firstNumber}. "); Text("one");
        Key(PhysicalKey.Enter); Text("two");
        Key(PhysicalKey.Enter); Text("three");
        Key(PhysicalKey.Home, ctrl);
        Key(PhysicalKey.End);
        Key(PhysicalKey.Enter); Text("inserted");
        string Markers() => string.Join(" ", workspace.Editor.Doc.Blocks.Select(b => b.NumberMarker));
        Eq(Markers(), $"{firstNumber}. {firstNumber + 1}. {firstNumber + 2}. {firstNumber + 3}.", "중간 삽입 직후 화면 번호");
        var listFile = new MemoryFile("list.md", "");
        files.NextSave = listFile;
        Key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(listFile.ReadAllBytes()),
            $"{firstNumber}. one\n{firstNumber + 1}. inserted\n{firstNumber + 2}. two\n{firstNumber + 3}. three", "중간 삽입 후 저장");
        files.NextOpen = listFile;
        window.Model.LoadFixture();
        ime.Selection = new TextInputRange(workspace.Editor.Doc.Start(1), workspace.Editor.Doc.Start(2));
        Key(PhysicalKey.Delete);
        Eq(Markers(), $"{firstNumber}. {firstNumber + 1}. {firstNumber + 2}.", "선택 항목 삭제 직후 화면 번호");
        Key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(listFile.ReadAllBytes()),
            $"{firstNumber}. one\n{firstNumber + 1}. two\n{firstNumber + 2}. three", "중간 삭제 후 저장");
    }

    foreach (var (key, expected, mark) in new[]
    {
        (PhysicalKey.KeyI, "a*b*c", Mark.Italic),
        (PhysicalKey.KeyB, "a**b**c", Mark.Bold)
    })
    {
        window.Model.Blank();
        Text("abc");
        ime.Selection = new TextInputRange(1, 2);
        Key(key, ctrl);
        var file = new MemoryFile("word.md", "");
        files.NextSave = file;
        Key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(file.ReadAllBytes()), expected, "단어 안의 서식은 별표로 저장");
        files.NextOpen = file;
        window.Model.LoadFixture();
        Eq(workspace.Editor.Doc.Text, "abc", "단어 일부에 적용한 서식 재열기");
        Eq(workspace.Editor.Current.Content.Styles.Select(s => s.Marks).SequenceEqual([Mark.Plain, mark, Mark.Plain]),
            true, "가운데 글자에만 서식 유지");
    }

    foreach (var (key, modifiers, mark) in new[]
    {
        (PhysicalKey.KeyI, ctrl, Mark.Italic),
        (PhysicalKey.KeyX, ctrl | KeyModifiers.Shift, Mark.Strike)
    })
    {
        window.Model.Blank();
        foreach (char ch in "**bold** plain") Text(ch.ToString());
        ime.Selection = new TextInputRange(2, 7);
        Eq(workspace.Editor.SelectedText, "ld pl", "굵게와 일반 텍스트에 걸친 선택");
        Key(key, modifiers);
        var saved = new MemoryFile("overlap.md", "");
        files.NextSave = saved;
        Key(PhysicalKey.KeyS, ctrl);
        var markdown = Encoding.UTF8.GetString(saved.ReadAllBytes());
        Eq(markdown, mark == Mark.Italic ? "**bo<em>ld</em>**<em> pl</em>ain" : "**bo~~ld~~**<del> pl</del>ain",
            "공백을 포함한 서식 경계 저장");
        files.NextOpen = saved;
        window.Model.LoadFixture();
        Eq(workspace.Editor.Doc.Text, "bold plain", "다시 열면 서식 기호 없이 표시");
        for (int i = 0; i < 10; i++)
        {
            var expected = (i < 4 ? Mark.Bold : Mark.Plain) | (i is >= 2 and < 7 ? mark : Mark.Plain);
            Eq(workspace.Editor.Current.Content.Styles[i].Marks, expected, $"다시 연 문서의 {i}번 문자 서식");
        }
    }

    window.Model.Blank();
    Text("첫 줄");
    var firstLine = workspace.GetCaretRect();
    Key(PhysicalKey.Enter, KeyModifiers.Shift);
    Eq(workspace.Editor.Row, 0, "live hard break");
    Eq(workspace.GetCaretRect().Top > firstLine.Top, true, "caret moves to empty continuation");
    Text("다음 줄");
    Key(PhysicalKey.Enter);
    Key(PhysicalKey.Enter);
    Text("끝");
    files.NextSave = output;
    Key(PhysicalKey.KeyS, ctrl | KeyModifiers.Shift);
    Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "첫 줄  \n다음 줄\n\n&nbsp;\n\n끝", "save paragraph and hard breaks");
    files.NextOpen = output;
    window.Model.LoadFixture();
    Eq(workspace.Editor.Doc.Text, "첫 줄\n다음 줄\n\n끝", "reopen without markup");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Row, 0, "down stays inside paragraph");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Row, 1, "down reaches intentionally empty paragraph");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Row, 2, "down leaves empty paragraph");

    void Wheel(double steps) => window.Wheel(new Point(500, 400), (float)(-steps * 48));
    string navigation = "# 제목\n본문\n\n&nbsp;\n\n&nbsp;\n\n다음 문단\n\n" + string.Join("\n\n", Enumerable.Repeat("긴 문서", 40));
    Open(navigation);
    double top = workspace.GetCaretRect().Y;
    Eq(window.Visible("DocumentScroll"), true, "long document has a scrollbar");
    Eq(window.Surface.ScrollMaximum > 0, true, "scroll extent tracks the text layout");
    var thumb = window.Get("Thumb");
    var thumbPoint = Center(thumb);
    window.MouseDown(thumbPoint);
    window.MouseMove(thumbPoint + new Point(0, 50));
    window.MouseUp(thumbPoint + new Point(0, 50));
    Eq(workspace.GetCaretRect().Y < top, true, "dragging the scrollbar moves the document");
    Wheel(100);
    Eq(window.Surface.ScrollOffset, 0d, "scrollbar tracks wheel and clamps at the top");
    // 휠 한 칸은 논리 픽셀 48개에 해당한다. 트랙패드는 소수 단위로도 입력된다.
    Wheel(-1);
    Eq(window.Surface.ScrollOffset, 48d, "wheel updates scrollbar thumb");
    Eq(workspace.GetCaretRect().Y, top - 48, "wheel down scrolls once by the supplied distance");
    Wheel(1);
    Eq(workspace.GetCaretRect().Y, top, "wheel up returns to top");
    Wheel(-12.5 / 48);
    Eq(workspace.GetCaretRect().Y, top - 12.5f, "trackpad down");
    Wheel(20d / 48);
    Eq(workspace.GetCaretRect().Y, top, "trackpad up stops at top");
    Eq(workspace.Editor.Caret, 0, "scrolling leaves the caret in place");
    for (int i = 1; i <= 4; i++)
    {
        Key(PhysicalKey.ArrowDown, KeyModifiers.Shift);
        Eq(workspace.Editor.Anchor, 0, "Shift+Down preserves the selection anchor");
        Eq(workspace.Editor.Row, i, "Shift+Down crosses consecutive empty rows");
    }
    Eq(workspace.Editor.SelectedText, "제목\n본문\n\n\n", "selection through empty rows");
    int offset = workspace.Editor.Doc.Start(1) + 1;
    ime.Selection = new TextInputRange(offset, offset);
    PumpUi();
    for (int i = 0; i < 3; i++) Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(4) + 1, "restore column after empty rows");

    Open("\uFEFF#   제목\r\n__내용__\r\n*  끝");
    Eq(workspace.Editor.Doc.Text, "제목\n내용\n끝", "open file");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Row, 1, "move to next row");
    Eq(window.Get("BoldButton").HasClass("linked"), false, "굵은 문단 맨 앞에서는 평문으로 입력");
    Key(PhysicalKey.KeyB, ctrl);
    Text("새 ");
    files.NextSave = output;
    Key(PhysicalKey.KeyS, ctrl | KeyModifiers.Shift);
    Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "\uFEFF#   제목\r\n**새 내용**\r\n*  끝", "save as preserves BOM and source");
    Key(PhysicalKey.Home);
    Key(PhysicalKey.End, KeyModifiers.Shift);
    var clipboard = (HeadlessClipboard)window.Clipboard;
    clipboard.DenyAccess = true;
    try
    {
        Key(PhysicalKey.KeyX, ctrl);
        Eq(workspace.Editor.SelectedText, "새 내용", "클립보드 접근이 거부되면 잘라낼 내용을 보존");
    }
    finally { clipboard.DenyAccess = false; }
    Key(PhysicalKey.KeyC, ctrl);
    Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "새 내용", "copy omits formatting");
    Key(PhysicalKey.KeyB, ctrl);
    Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Plain, "toggle selected bold off");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Bold, "restore bold");
    Key(PhysicalKey.End, ctrl);
    Key(PhysicalKey.KeyV, ctrl);
    Eq(workspace.Editor.Current.Text, "끝새 내용", "paste");
    Eq(workspace.Editor.Current.Content.Styles[^1].Marks, Mark.Bold, "local paste keeps bold");
    Key(PhysicalKey.Enter);
    Text(new string('가', 160));
    var wrapped = workspace.GetCaretRect();
    Key(PhysicalKey.ArrowUp);
    Eq(workspace.GetCaretRect().Y < wrapped.Y, true, "wrapped line navigation");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.GetCaretRect(), wrapped, "down returns to the same column on the last wrapped line");
    Key(PhysicalKey.ArrowDown);
    Eq(workspace.Editor.Caret, workspace.Length, "down at document end stays in place");

    window.Model.Blank();
    Text("abcd");
    Key(PhysicalKey.ArrowLeft);
    Key(PhysicalKey.ArrowLeft);
    const string fence = "```cs\nvar x = 1;\n```";
    window.Clipboard!.ClearAsync().GetAwaiter().GetResult();
    window.Clipboard!.SetTextAsync(fence).GetAwaiter().GetResult();
    Key(PhysicalKey.KeyV, ctrl);
    Eq(workspace.Editor.Doc.Text, "ab\nvar x = 1;\ncd", "외부 코드 블록을 문단 사이에 삽입");
    Eq(workspace.Editor.Doc.Blocks[1].Language, "cs", "붙여넣은 코드 언어 유지");
    Eq(Markdown.Write(workspace.Editor.Doc), $"ab\n\n{fence}\n\ncd", "코드 펜스 보존");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.Editor.Doc.Text, "abcd", "코드 블록 붙여넣기 취소");

    foreach (var (source, at, fragment, expected) in new[]
    {
        ("앞뒤", 1, "\t", "앞\t뒤"),
        ("  앞뒤  \r\n\r\n# 제목  ", 1, " 단어 ", "앞 단어 뒤\r\n\r\n# 제목  "),
        ("ab", 1, " + ", "a + b"),
        ("앞뒤", 1, "\uFFFC\u001B", "앞\uFFFD\uFFFD뒤"),
        ("", 0, "- 가\r\n- \r\n  - 나", "- 가\r\n- \r\n  - 나"),
        ("- 항목\n\n- 다음", 0, "---\n", "- ***\n  항목\n\n- 다음"),
        // 빈 줄이 있으면 빈 자식 항목에, 없으면 밑줄 제목 뒤의 같은 목록 항목에 인용문을 붙인다.
        ("- 부모\n\n  - ", 3, "> 나\n>\n> 후속", "- 부모\n\n  - > 나\n    >\n    > 후속"),
        ("- 부모\n  - ", 2, "> 나\n>\n> 후속", "- 부모\n  - \n\n  > 나\n  >\n  > 후속"),
        ("- [ ] 가\n- [ ] 나", 2, "1. x\r\n", "- [ ] 가\n1. x\n- [ ] 나"),
        ("- [ ] 가\n- [x] 나", 2, "1) [ ] 새 항목\n", "- [ ] 가\n1) [ ] 새 항목\n- [x] 나"),
        ("abcd", 2, "```cs\nvar x = 1;", $"ab\n\n{fence}\n\ncd"),
        ("# 제목\n다음", 2, "## 소제목\n본문", "# 제목\n\n## 소제목\n본문\n\n다음")
    })
    {
        var pastedFile = new MemoryFile("paste.md", source);
        files.NextOpen = pastedFile;
        window.Model.LoadFixture();
        ime.Selection = new TextInputRange(at, at);
        window.Clipboard!.ClearAsync().GetAwaiter().GetResult();
        window.Clipboard!.SetTextAsync(fragment).GetAwaiter().GetResult();
        Key(PhysicalKey.KeyV, ctrl);
        var pasted = workspace.Editor.Doc;
        Key(PhysicalKey.KeyS, ctrl);
        Eq(Encoding.UTF8.GetString(pastedFile.ReadAllBytes()), expected, "붙여넣기 후 파일에 블록 경계 저장");
        window.Model.LoadFixture();
        Eq(workspace.Editor.Doc.Text, pasted.Text, "저장 전후에 각 문단의 글자 유지");
        Eq(workspace.Editor.Doc.Blocks.Select(b => (b.Kind, b.Language, b.Marker, Containers.Shape(b))).SequenceEqual(
            pasted.Blocks.Select(b => (b.Kind, b.Language, b.Marker, Containers.Shape(b)))), true,
            "저장 전후에 블록 종류와 언어, 목록 기호와 체크 상태, 목록·인용 중첩 구조 유지");
    }

    foreach (string prefix in new[] { "", "## ", "- ", "4) ", "- [x] ", "> " })
    {
        var spacedFile = new MemoryFile("spaces.md", prefix + "한글");
        files.NextOpen = spacedFile;
        window.Model.LoadFixture();
        Text("  ");
        Key(PhysicalKey.KeyS, ctrl);
        string saved = prefix + "&nbsp; 한글";
        Eq(Encoding.UTF8.GetString(spacedFile.ReadAllBytes()), saved, $"{prefix} 선두 공백 저장");
        window.Model.LoadFixture();
        Key(PhysicalKey.KeyA, ctrl);
        Key(PhysicalKey.KeyC, ctrl);
        Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "  한글", $"{prefix} 클립보드에 일반 공백 두 칸 전달");
        window.Model.Blank();
        Key(PhysicalKey.KeyV, ctrl);
        Eq(workspace.Editor.Doc.Text, "  한글", $"{prefix} 내부 붙여넣기에서 일반 공백 유지");
        Eq(Markdown.Write(workspace.Editor.Doc), saved, $"{prefix} 붙여넣은 블록을 다시 저장");
    }

    Open("부제\n\n- - -");
    Key(PhysicalKey.End, ctrl);
    Eq(workspace.Editor.Current.Kind, Kind.Rule, "Ctrl+End로 문서 끝 구분선에 이동");
    Text("X");
    Eq(Markdown.Write(workspace.Editor.Doc), "부제\n\n- - -\n\nX", "구분선 아래에 새 본문으로 입력");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.Editor.Current.Kind, Kind.Rule, "한 번에 구분선 위치로 복귀");
    window.Ime.Compose("ㅎ", 1);
    window.Ime.Compose("한", 1);
    Text("한");
    Eq(Markdown.Write(workspace.Editor.Doc), "부제\n\n- - -\n\n한", "한글 조합 확정 후 구분선 보존");

    const string bullets = "- one\n- two\n- three";
    Open(bullets);
    Key(PhysicalKey.KeyA, ctrl);
    Key(PhysicalKey.KeyC, ctrl);
    window.Model.Blank();
    Text("para");
    Key(PhysicalKey.ArrowLeft);
    Key(PhysicalKey.ArrowLeft);
    Key(PhysicalKey.KeyV, ctrl);
    Eq(Markdown.Write(workspace.Editor.Doc), $"pa\n\n{bullets}\n\nra", "내부 복사한 목록의 첫 항목과 마지막 항목 유지");
    Text("X");
    Eq(workspace.Editor.Current.Text, "Xra", "붙여넣기 직후 입력은 뒷문단으로");

    Open("**서울**\n\n[제주](https://example.com)");
    Key(PhysicalKey.KeyA, ctrl);
    Key(PhysicalKey.KeyX, ctrl);
    Eq(workspace.Editor.Doc.Text, "", "cut across paragraphs");
    Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "서울\n제주", "external clipboard text");
    window.Model.Blank();
    Key(PhysicalKey.KeyV, ctrl);
    Eq(Markdown.Write(workspace.Editor.Doc), "**서울**\n\n[제주](https://example.com)", "rich paste preserves links");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.Editor.Doc.Text, "", "undo rich paste");
    Key(PhysicalKey.KeyV, ctrl | KeyModifiers.Shift);
    Eq(Markdown.Write(workspace.Editor.Doc), "서울\n\n제주", "plain paste drops formatting");
    window.Clipboard!.ClearAsync().GetAwaiter().GetResult();
    window.Clipboard!.SetTextAsync("**외부**").GetAwaiter().GetResult();
    Key(PhysicalKey.KeyA, ctrl);
    Key(PhysicalKey.KeyV, ctrl);
    Eq(workspace.Editor.Doc.Text, "외부", "external Markdown replaces the selection");
    Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Bold, "external Markdown parsed");
    Key(PhysicalKey.KeyA, ctrl);
    Key(PhysicalKey.Insert, ctrl);
    Eq(window.Clipboard.GetTextAsync().GetAwaiter().GetResult(), "외부", "Ctrl+Insert로 표시 글자 복사");
    Key(PhysicalKey.End);
    Key(PhysicalKey.Insert, KeyModifiers.Shift);
    Eq(Markdown.Write(workspace.Editor.Doc), "**외부외부**", "Shift+Insert로 내부 서식을 유지해 붙여넣기");
    Key(PhysicalKey.KeyZ, ctrl);
    files.Discard = false;
    Key(PhysicalKey.KeyW, ctrl);
    Eq(workspace.Editor.Doc.Text, "외부", "discard cancelled");
    files.Discard = true;

    PageNavigation.Window(window, Open, Key, ctrl);
    Links.Window(window, Open, Key, ctrl);
    Search.Window(window, Open, Key, ctrl);
    WordEditing.Window(window, Open, Key, ctrl);
    Formatting.Window(window, Open, Key, ctrl);
    SourceEditing.Window(window, files, Key, ctrl);
    TypingHistory.Window(window, Open, Key, ctrl);
    CodeCopy.Window(window, Open);
    GitHubLayout.Document(window, Open);
    GitHubLayout.Resize(window, Open);
    GitHubLayout.Table(window, Open, Key);
    Open(ListSpacing.Sample);
    Element SpacingButton() => window.Get("ListSpacingButton");
    double ItemY(int i) => workspace.GetTextBounds(workspace.Editor.Doc.Start(i), 1).Y;
    double Gap(int i) => Math.Round(ItemY(i) - ItemY(i - 1), 3);
    Eq(!SpacingButton().IsDisabled, false, "목록 밖에서 목록 간격 비활성화");
    workspace.Editor.Move(workspace.Editor.Doc.Start(1));
    Eq((!SpacingButton().IsDisabled, SpacingButton().HasClass("linked")), (true, true), "기존 문서의 넓은 목록 감지");
    double wide = Gap(2), tight = Gap(3);
    Eq(wide > tight, true, "상위 항목에서 자식까지 넓게, 자식에서 손자까지 좁게 표시");
    Eq((Gap(4), Gap(5), Gap(6), Gap(9)), (wide, wide, wide, tight), "목록 단위로 같은 간격 표시");
    ClickAt(Center(SpacingButton()));
    Eq((workspace.IsFocused, SpacingButton().HasClass("linked")), (true, false), "간격을 바꿔도 본문에 포커스 유지");
    Eq((Gap(2), Gap(4), Gap(5), Gap(6)), (tight, tight + 4, tight, wide), "바깥 목록만 좁아지고 형제 사이는 4px 추가");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq((Gap(2), SpacingButton().HasClass("linked")), (wide, true), "키보드 실행 취소로 배치와 버튼 동시 복원");
    ClickAt(InEditor(workspace.GetTextBounds(workspace.Editor.Doc.Start(3), 1).Center));
    Eq((!SpacingButton().IsDisabled, SpacingButton().HasClass("linked")), (false, false), "한 문단뿐인 목록을 클릭하면 비활성화");
    Open(ListSpacing.Multiple);
    Eq((!SpacingButton().IsDisabled, SpacingButton().HasClass("linked")), (false, true), "필수 간격은 켜진 채 비활성화");
    var spacingWidth = window.Native.ClientSize.Width;
    window.Resize(560);
    window.MouseMove(Center(SpacingButton()));
    WaitForUi(() => window.Visible("ToolbarTooltip"));
    var spacingTip = window.Get("ToolbarTooltip");
    Eq(spacingTip.TextContent.Contains("문단") && spacingTip.TextContent == SpacingButton().AriaLabel,
        true, "필수 간격의 이유를 비활성화된 버튼에서 안내");
    var spacingBounds = spacingTip.GetBoundingClientRect();
    Eq(spacingBounds.Left >= 7 && Math.Abs(SpacingButton().GetBoundingClientRect().Left - spacingBounds.Right - 6) <= 1,
        true, "좁은 창에서 긴 목록 간격 설명을 버튼 왼쪽 아래에 배치");
    ClickAt(Center(SpacingButton()));
    Eq((window.Visible("ToolbarTooltip"), SpacingButton().IsDisabled), (false, true), "비활성 버튼 클릭 시 안내만 닫힘");
    window.Resize(spacingWidth);
    Open("- 하나\n- > - 둘");
    Key(PhysicalKey.KeyA, ctrl);
    ClickAt(Center(window.Get("ParagraphButton")));
    var bodyStyle = window.Get("Styles").FirstChild!;
    Eq(bodyStyle.Id, "Body", "문단 스타일의 첫 항목은 본문");
    ClickAt(Center(bodyStyle));
    Eq(Markdown.Write(workspace.Editor.Doc), "하나\n\n둘", "전체 선택 후 문단 스타일에서 중첩 목록을 본문으로 변환");
    Eq(window.Get("ParagraphLabel").TextContent, "본문", "본문 변환 후 문단 스타일 표시");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(Markdown.Write(workspace.Editor.Doc), "- 하나\n- > - 둘", "한 번의 실행 취소로 중첩 목록 복원");
    Open("- [ ] 가\n- [ ] 나");
    Key(PhysicalKey.ArrowDown);
    Eq((window.Get("QuoteButton").IsDisabled, window.Get("CodeButton").IsDisabled), (true, false),
        "체크 항목 첫 문단에서 인용은 비활성화하고 인라인 코드는 허용");
    ClickAt(Center(window.Get("ParagraphButton")));
    Eq((window.Get("H1").IsDisabled, window.Get("H6").IsDisabled, window.Get("Code").IsDisabled, window.Get("Body").IsDisabled),
        (true, true, true, false), "체크 항목에서 제목과 코드 블록은 비활성화하고 본문 전환은 허용");
    Key(PhysicalKey.Escape);
    var taskStart = workspace.GetTextBounds(workspace.Editor.Caret);
    foreach (char c in "1. ") Text(c.ToString());
    Eq(workspace.Editor.Current.Text, "1. 나", "체크 항목 맨 앞에서 번호 단축키를 그대로 입력");
    Eq(workspace.GetTextBounds(workspace.Editor.Doc.Start(1)).X, taskStart.X, "체크박스 아래의 하위 목록으로 들여쓰지 않음");
    Key(PhysicalKey.KeyS, ctrl);
    Eq(Encoding.UTF8.GetString(files.NextOpen!.ReadAllBytes()), "- [ ] 가\n- [ ] 1. 나", "체크 항목의 번호 기호를 원문 그대로 저장");
    window.Model.LoadFixture();
    Eq((workspace.Editor.Doc.Blocks[1].Kind, workspace.Editor.Doc.Blocks[1].Text), (Kind.Task, "1. 나"),
        "재열기 후에도 같은 줄의 체크 항목 유지");
    Key(PhysicalKey.Enter, ctrl | KeyModifiers.Shift);
    Eq(window.Get("QuoteButton").IsDisabled, false, "체크 항목의 후속 문단에서 인용 허용");
    ClickAt(Center(window.Get("ParagraphButton")));
    Eq((window.Get("H1").IsDisabled, window.Get("Code").IsDisabled), (false, false), "후속 문단에서 제목과 코드 블록 허용");
    Key(PhysicalKey.Escape);
    Open("- 부모\n   - 자식\n     - 손자\n- 형제");
    var childX = workspace.GetTextBounds(workspace.Editor.Doc.Start(1)).X;
    Key(PhysicalKey.End);
    Key(PhysicalKey.Delete);
    Eq(Markdown.Write(workspace.Editor.Doc), "- 부모자식\n  - 손자\n- 형제", "부모 끝에서 Delete로 자식 병합");
    Eq(workspace.GetTextBounds(workspace.Editor.Doc.Start(1)).X, childX, "손자를 원래 자식 위치에 표시");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(workspace.GetTextBounds(workspace.Editor.Doc.Start(2)).X > childX, true, "실행 취소로 손자의 들여쓰기 복원");
    Open("1. [ ] 일\n2. [x] 이");
    var taskText = workspace.GetTextBounds(0);
    ClickAt(InEditor(new Point(taskText.X - 20, taskText.Center.Y)));
    Eq(Markdown.Write(workspace.Editor.Doc), "1. [x] 일\n2. [x] 이", "번호 작업 항목의 체크박스 클릭");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(Markdown.Write(workspace.Editor.Doc), "1. [ ] 일\n2. [x] 이", "번호 작업 항목 체크 취소");
    Open("- 준비\n- [ ] 숙소\n- [ ] 교통");
    Eq(!window.Get("IndentButton").IsDisabled, false, "첫 항목은 들여쓰기 비활성화");
    Key(PhysicalKey.ArrowDown);
    var itemStart = workspace.Editor.Doc.Start(1);
    var beforeIndent = workspace.GetTextBounds(itemStart);
    Eq(!window.Get("IndentButton").IsDisabled, true, "앞 형제가 있으면 들여쓰기 가능");
    Key(PhysicalKey.Tab);
    var indented = workspace.GetTextBounds(itemStart);
    Eq(indented.X > beforeIndent.X, true, "Tab 후 항목의 실제 화면 위치 이동");
    Eq((workspace.IsFocused, workspace.Editor.Caret), (true, itemStart), "Tab 후 편집 포커스와 캐럿 유지");
    Eq(!window.Get("OutdentButton").IsDisabled, true, "하위 항목은 내어쓰기 가능");
    Text("새 ");
    Eq(Markdown.Write(workspace.Editor.Doc), "- 준비\n  - [ ] 새 숙소\n- [ ] 교통", "들여쓰기 직후 입력");
    Key(PhysicalKey.KeyZ, ctrl);
    ClickAt(InEditor(new Point(indented.X - 20, indented.Center.Y)));
    Eq(workspace.Editor.Doc.Blocks[1].Done, true, "하위 항목의 이동한 체크박스를 클릭");
    Key(PhysicalKey.Tab, KeyModifiers.Shift);
    Eq(workspace.GetTextBounds(itemStart).X, beforeIndent.X, "Shift+Tab 후 원래 위치 복원");
    ClickAt(Center(window.Get("IndentButton")));
    Eq(workspace.Editor.Current.Depth, 1, "도구 모음에서 들여쓰기");
    ClickAt(Center(window.Get("OutdentButton")));
    Eq(workspace.Editor.Current.Depth, 0, "도구 모음에서 내어쓰기");
    workspace.Editor.Select(workspace.Length, itemStart);
    Key(PhysicalKey.Tab);
    Eq(workspace.Editor.SelectedText, "숙소\n교통", "다중 선택 Tab 후 보이는 글자만 선택");
    Key(PhysicalKey.KeyC, ctrl);
    Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "숙소\n교통", "외부 복사에 목록 여백과 기호 제외");
    Key(PhysicalKey.KeyZ, ctrl);
    Eq(Markdown.Write(workspace.Editor.Doc), "- 준비\n- [x] 숙소\n- [ ] 교통", "다중 선택 들여쓰기 한 번에 취소");
    Notifications.Window(window, ime);
    Open("```\ncode\n```");
    ClickAt(Center(window.Get("BoldButton")));
    Eq(window.Get("BoldButton").HasClass("linked"), false, "unsupported formatting cannot leave a toggle checked");
    Eq(workspace.Editor.CanUndo, false, "unsupported formatting creates no undo step");
    workspace.Editor.Select(0, 4);
    Eq(!window.Get("ItalicButton").IsDisabled, false, "selection within a code block cannot be styled");
    workspace.Editor.Toggle(Mark.Italic);
    Eq(workspace.Editor.CanUndo, false, "ignored formatting does not create an undo step");
    workspace.Editor.SetKind(Kind.Body);
    Eq(!window.Get("ItalicButton").IsDisabled, true, "formatting available again in a paragraph");

    // 자동 줄바꿈 경계에서는 앞줄 끝과 다음 줄 시작의 문서 위치가 같을 수 있다.
    Open(new string('가', 150));
    Key(PhysicalKey.End);
    var wrapOffset = workspace.Editor.Caret;
    var firstEnd = ime.GetCaretRect();
    var nextStart = workspace.GetTextBounds(wrapOffset, 1);
    int moved = window.Ime.StateChangedCount;
    ClickAt(InEditor(new Point(nextStart.X + 1, nextStart.Center.Y)));
    Eq(workspace.Editor.Caret, wrapOffset, "visual move preserves wrap offset");
    Eq(ime.GetCaretRect().Y > firstEnd.Y && window.Ime.StateChangedCount > moved, true, "new visual caret position reported to IME");

    // 줄 배치 캐시를 유지할 때와 비울 때 같은 편집 과정을 재생한다.
    var baseline = Replay(false).ToArray();
    Eq(baseline[0].Selection, new TextInputRange(2, 2), "click at the end of a bold run");
    Eq(baseline[1].Markdown.StartsWith("**한** 문단"), true, "Backspace removes a letter at the bold boundary");
    Eq(Replay(true).SequenceEqual(baseline), true, "layout cache is transparent to editing");
    IEnumerable<(string Markdown, TextInputRange Selection, Rect Caret, (int, int)? Composition)> Replay(bool clear)
    {
        Open("**한글** 문단\n\n&nbsp;\n\n" + new string('나', 100));
        void Click(Point point)
        {
            window.MouseDown(InEditor(point));
            window.MouseUp(InEditor(point));
        }
        // 빠른 재생 중에 더블 클릭으로 인식되지 않도록 먼저 다른 위치를 클릭한다.
        Click(workspace.GetTextBounds(workspace.Editor.Doc.Start(1)).Center);
        var point = workspace.GetTextBounds(2).Center;
        Action[] steps =
        [
            () => Click(point), () => Key(PhysicalKey.Backspace), () => Key(PhysicalKey.KeyZ, ctrl),
            () => Key(PhysicalKey.ArrowDown), () => Key(PhysicalKey.ArrowDown),
            () => Key(PhysicalKey.End), () => Key(PhysicalKey.ArrowDown, KeyModifiers.Shift),
            () => window.Ime.Compose("ㅎ", 1), () => Text("한"),
            () => Key(PhysicalKey.KeyZ, ctrl), () => Key(PhysicalKey.KeyY, ctrl)
        ];
        foreach (var step in steps)
        {
            if (clear) workspace.ClearLayoutCache();
            step();
            yield return (Markdown.Write(workspace.Editor.Doc), ime.Selection, ime.GetCaretRect(), workspace.Editor.Composition);
        }
    }

    Composition.Run(window, workspace, ime, Open, Key, ctrl);
    // 앞선 검사가 실행 취소로 끝나더라도 저장 확인 창을 검사할 수 있게 변경을 만든다.
    window.Model.Blank();
    Text("저장하지 않은 문서");
    window.Model.Dialogs = new DocumentDialogs(window);
    var original = workspace.Editor.Doc;
    Key(PhysicalKey.KeyW, ctrl);
    Eq(!workspace.Element!.HasPointerCapture(1), true, "the editor released the pointer for the dialog");
    var dialog = (WindowView)lifetime.Windows.Single(w => w != window.Window).Content!;
    Eq(dialog is DiscardDialog, true, "AwAUI discard dialog");
    Eq(dialog.Get("CancelButton").IsFocused, true, "safe default focus");
    dialog.KeyDown(PhysicalKey.Escape, KeyModifiers.None);
    WaitForUi(() => !window.Model.Busy);
    Eq(dialog.Window.IsVisible, false, "Escape cancels the discard dialog");
    Eq(workspace.Editor.Doc, original, "cancel leaves unsaved changes intact");
    window.Model.Dialogs = files;
    window.Close();
    WaitForUi(() => window.Window.IsClosed);
    Eq(window.Window.IsVisible, false, "close after discarding changes");
    Console.WriteLine($"{Checks.Count} checks passed");
});
