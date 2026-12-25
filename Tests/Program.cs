using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mica;
using static Checks;

if (args is ["--roundtrip", .. var options])
{
    Environment.ExitCode = MarkdownProperties.Run(options);
    return;
}

Diagrams.Model();
FileSafety.Model();
Images.Model();
ImageResizing.Model();
RemoteImages.Model();
Tables.Model();
Containers.Legacy();
Containers.Structure();
if (Environment.GetEnvironmentVariable("MICA_TEST_WEBVIEW") == "1")
    Diagrams.Native().GetAwaiter().GetResult();

Checks.Run();
Paragraphs.Run();
NumberedLists.Run();
NestedLists.Run();
ListSpacing.Run();
Search.Model();
BlockPaste.Run();
Links.Model();
WordEditing.Model();
Formatting.Model();
Deletion.Run();
TypingHistory.Model();
Notifications.Model();
if (args is ["--model-only"])
{
    Console.WriteLine($"{Checks.Count} checks passed");
    return;
}

AppBuilder.Configure<App>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithClassicDesktopLifetime([]);
if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: MainWindow window } lifetime)
    throw new Exception("Mica window missing");
var workspace = window.Surface;
window.Show();
Dispatcher.UIThread.RunJobs();
var files = new TestDialogs();
window.Model.Dialogs = files;
var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
workspace.RaiseEvent(request);
var ime = request.Client ?? throw new Exception("Missing IME client");
var ctrl = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
if (args.Length > 0 && !args.Contains("--diagrams-only"))
{
    using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Missing frame");
    frame.Save(args[0], PngBitmapEncoderOptions.Default);
}

void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
{
    window.KeyPressQwerty(key, modifiers);
    window.KeyReleaseQwerty(key, modifiers);
}

void Text(string s) => window.KeyTextInput(s);
void Open(string source)
{
    files.NextOpen = new MemoryFile("test.md", source);
    Key(PhysicalKey.O, ctrl);
}

Eq(workspace.IsFocused, true, "surface focus");
Diagrams.Dialog(lifetime);
if (args.Contains("--diagrams-only"))
{
    window.Close();
    Console.WriteLine($"{Checks.Count} checks passed");
    return;
}
Images.Window(lifetime);
FileSafety.Window(lifetime);
ImageResizing.Window(lifetime);
RemoteImages.Window(lifetime);
Tables.Window(lifetime);
// 키보드 입력 전에 포인터 이벤트를 받는 컨트롤을 확인한다. 화면 배율을 바꾼 뒤에도 반복한다.
Point WindowPoint(Visual control, Point local) =>
    control.TranslatePoint(local, window) ?? throw new Exception("Detached control");
Point Center(Visual control) => WindowPoint(control, new Rect(control.Bounds.Size).Center);
Point InEditor(Point local) => WindowPoint(workspace, local);
bool Targets(Visual control, Point point) => window.InputHitTest(point) is Visual hit &&
    (hit == control || control.IsVisualAncestorOf(hit));

void ClickAt(Point point)
{
    window.MouseMove(point);
    window.MouseDown(point, MouseButton.Left);
    window.MouseUp(point, MouseButton.Left);
}

foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
{
    window.SetRenderScaling(scale);
    using var frame = window.CaptureRenderedFrame();
    var subtitle = InEditor(workspace.GetTextBounds(workspace.Editor.Doc.Start(1) + 2).Center);
    var margin = new Point(12, subtitle.Y);
    var bold = Center(window.BoldButton);
    Eq(Targets(workspace, subtitle), true, $"editor text target at scale {scale}");
    Eq(Targets(workspace, margin), true, $"editor margin target at scale {scale}");
    Eq(Targets(window.BoldButton, bold), true, $"native bold button at scale {scale}");
    Eq(Targets(window.SaveButton, Center(window.SaveButton)), true, $"native save button at scale {scale}");
    window.MouseMove(subtitle);
    Eq(workspace.Cursor?.ToString(), nameof(StandardCursorType.Ibeam), "text hover before a click");
    window.MouseMove(bold);
    Eq(window.BoldButton.Cursor?.ToString(), nameof(StandardCursorType.Hand), "toolbar hover before a click");
    Eq(window.BoldButton.IsPointerOver, true, "real toolbar control receives hover");
    Eq(window.StatusLabel.Text, "굵게   Ctrl+B", "toolbar hover updates status hint");
    ClickAt(subtitle);
    Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(1) + 2, "place caret in subtitle");
    ClickAt(margin);
    Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(1), "blank margin selects line start");
    ClickAt(bold);
    Eq(workspace.Editor.Style.Has(Mark.Bold), true, "toolbar receives click");
    Eq(workspace.IsFocused, true, "editor focus survives toolbar click");
    Eq(window.BoldButton.IsChecked, true, "bold toggle follows model");
    ClickAt(InEditor(workspace.GetTextBounds(0).Center));
    Eq(workspace.Editor.Caret, 0, "return to title with mouse");
    Eq(workspace.Editor.Style.Has(Mark.Bold), false, "moving clears pending style");
}
window.SetRenderScaling(1);

// 드래그 중 포커스가 바뀌면 다른 앱이 마우스 버튼을 놓는 이벤트를 받을 수 있다.
IPointer? pointer = null;
void RememberPointer(object? sender, PointerPressedEventArgs e) => pointer = e.Pointer;
workspace.AddHandler(InputElement.PointerPressedEvent, RememberPointer, handledEventsToo: true);
var start = InEditor(new Point(50, workspace.GetTextBounds(0).Center.Y));
window.MouseDown(start, MouseButton.Left);
workspace.RemoveHandler(InputElement.PointerPressedEvent, RememberPointer);
Eq(pointer?.Captured == workspace, true, "drag captures the pointer");
window.FocusManager!.Focus(null);
Eq(workspace.IsFocused, false, "focus left the workspace");
Eq(pointer?.Captured == null, true, "release the pointer on focus loss before mouse-up");
window.MouseUp(start, MouseButton.Left);
workspace.Focus();
window.MouseMove(InEditor(workspace.GetTextBounds(2).Center));
Eq(workspace.Editor.HasSelection, false, "interrupted drag stays cancelled");

var newButton = Center(window.NewButton);
window.MouseDown(newButton, MouseButton.Left);
Eq(workspace.Editor.Doc.Text.Length > 0, true, "do not open a dialog or replace a document on mouse-down");
window.MouseUp(start, MouseButton.Left);
Eq(workspace.Editor.Doc.Text.Length > 0, true, "release outside cancels the toolbar command");
window.MouseDown(newButton, MouseButton.Left);
Key(PhysicalKey.Escape);
Eq(pointer?.Captured == null, true, "Escape releases the pressed toolbar button");
window.MouseUp(newButton, MouseButton.Left);
Eq(workspace.Editor.Doc.Text.Length > 0, true, "cancelled click cannot run on release");

Eq(window.DocumentName.Text, "제주 여행.md", "document name binding");
Eq(window.ParagraphLabel.Text, "제목 1", "heading style label");
Eq(window.UndoButton.IsEnabled, false, "undo unavailable initially");
Eq(window.DocumentScroll.IsVisible, false, "short document fits without scrolling");
ClickAt(Center(window.ParagraphButton));
var flyout = (MenuFlyout)window.ParagraphButton.Flyout!;
Eq(flyout.IsOpen, true, "open style menu");
var heading = flyout.Items.OfType<MenuItem>().Single(item => Equals(item.CommandParameter, Kind.H2));
var popup = TopLevel.GetTopLevel(heading) ?? throw new Exception("Missing style menu popup");
using (var menuFrame = popup.CaptureRenderedFrame())
{
    if (args.Length > 1) menuFrame?.Save(args[1], PngBitmapEncoderOptions.Default);
}
var headingPoint = heading.TranslatePoint(new Rect(heading.Bounds.Size).Center, popup)!.Value;
popup.MouseMove(headingPoint);
popup.MouseDown(headingPoint, MouseButton.Left);
popup.MouseUp(headingPoint, MouseButton.Left);
Dispatcher.UIThread.RunJobs();
Eq(flyout.IsOpen, false, "style menu dismisses");
Eq(workspace.Editor.Current.Kind, Kind.H2, "select heading via menu");
Eq(window.ParagraphLabel.Text, "제목 2", "updated heading label");
Eq(workspace.IsFocused, true, "focus returns from flyout");
Eq(window.DocumentName.Text, "제주 여행.md  •", "unsaved changes indicator");
Eq(window.UndoButton.IsEnabled, true, "undo available after style change");
ClickAt(Center(window.UndoButton));
Eq(workspace.Editor.Current.Kind, Kind.H1, "undo action from toolbar");
Eq(window.RedoButton.IsEnabled, true, "redo available after undo");
ClickAt(Center(window.RedoButton));
Eq(workspace.Editor.Current.Kind, Kind.H2, "redo action from toolbar");
Key(PhysicalKey.Z, ctrl);

// 창 너비를 최소로 줄여도 모든 도구가 보이고 문서 내용은 그대로여야 한다.
var originalWidth = window.Width;
window.Width = window.MinWidth;
using (var narrow = window.CaptureRenderedFrame())
{
    Eq(Targets(window.QuoteButton, Center(window.QuoteButton)), true, "last tool stays reachable");
    Eq(Targets(window.SaveButton, Center(window.SaveButton)), true, "save fits at minimum width");
    Eq(workspace.Bounds.Width, window.MinWidth, "editor rewraps to fit the window");
}
window.Width = originalWidth;
using (window.CaptureRenderedFrame()) { }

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
window.MouseDown(InEditor(new Point(task.X - 20, task.Center.Y)), MouseButton.Left);
window.MouseUp(InEditor(new Point(task.X - 20, task.Center.Y)), MouseButton.Left);
Eq(workspace.Editor.Doc.Blocks[8].Done, true, "check task");
Key(PhysicalKey.Z, ctrl);
Eq(workspace.Editor.Doc.Blocks[8].Done, false, "uncheck");
var word = workspace.GetTextBounds(0, 2);
window.MouseDown(InEditor(new Point(word.X, word.Center.Y)), MouseButton.Left);
window.MouseMove(InEditor(new Point(word.Right, word.Center.Y)));
window.MouseUp(InEditor(new Point(word.Right, word.Center.Y)), MouseButton.Left);
Eq(workspace.Editor.SelectedText, "제주", "drag");
Eq(window.CharacterCount.Text, "2자 선택", "selection count binding");
ClickAt(Center(window.ItalicButton));
Eq(workspace.Editor.SelectedText, "제주", "toolbar preserves selection");
Eq(workspace.Editor.Style.Has(Mark.Italic), true, "toolbar formats selected text");
Eq(window.ItalicButton.IsChecked, true, "selected state is displayed");
Key(PhysicalKey.Z, ctrl);
Eq(window.ItalicButton.IsChecked, false, "keyboard undo updates the toolbar");
ClickAt(Center(window.NewButton));
Eq(workspace.IsFocused, true, "new document keeps editor focus");
Eq(workspace.Length, 0, "new file");
Eq(window.StatusLabel.Text, "새 문서   Ctrl+N", "new button hint");
Text("#"); Text(" ");
Eq(workspace.Editor.Current.Kind, Kind.H1, "live heading");
ime.SetPreeditText("ㅎ", 1);
ime.SetPreeditText("하", 1);
Dispatcher.UIThread.RunJobs();
Eq(workspace.Editor.Doc.Text, "하", "preedit");
Text("한");
ime.SetPreeditText(null, null);
Dispatcher.UIThread.RunJobs();
Eq(workspace.Editor.Doc.Text, "한", "IME commit");
Key(PhysicalKey.Enter);
Text("**"); Text("본문"); Text("**");
Eq(workspace.Editor.Doc.Text, "한\n본문", "live shortcut");
var output = new MemoryFile("test.md", "");
files.NextSave = output;
ClickAt(Center(window.SaveButton));
window.MouseMove(InEditor(workspace.GetCaretRect().Center));
Eq(window.DocumentName.Text, "test.md", "name after using save button");
Eq(window.StatusLabel.Text, "저장 완료", "saved status binding");
Key(PhysicalKey.S, ctrl);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "# 한\n\n**본문**", "save file");

foreach (int firstNumber in new[] { 1, 5 })
{
    Key(PhysicalKey.N, ctrl);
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
    Key(PhysicalKey.S, ctrl);
    Eq(Encoding.UTF8.GetString(listFile.ReadAllBytes()),
        $"{firstNumber}. one\n{firstNumber + 1}. inserted\n{firstNumber + 2}. two\n{firstNumber + 3}. three", "중간 삽입 후 저장");
    files.NextOpen = listFile;
    Key(PhysicalKey.O, ctrl);
    ime.Selection = new TextSelection(workspace.Editor.Doc.Start(1), workspace.Editor.Doc.Start(2));
    Key(PhysicalKey.Delete);
    Eq(Markers(), $"{firstNumber}. {firstNumber + 1}. {firstNumber + 2}.", "선택 항목 삭제 직후 화면 번호");
    Key(PhysicalKey.S, ctrl);
    Eq(Encoding.UTF8.GetString(listFile.ReadAllBytes()),
        $"{firstNumber}. one\n{firstNumber + 1}. two\n{firstNumber + 2}. three", "중간 삭제 후 저장");
}

foreach (var (key, expected, mark) in new[]
{
    (PhysicalKey.I, "a*b*c", Mark.Italic),
    (PhysicalKey.B, "a**b**c", Mark.Bold)
})
{
    Key(PhysicalKey.N, ctrl);
    Text("abc");
    ime.Selection = new TextSelection(1, 2);
    Key(key, ctrl);
    var file = new MemoryFile("word.md", "");
    files.NextSave = file;
    Key(PhysicalKey.S, ctrl);
    Eq(Encoding.UTF8.GetString(file.ReadAllBytes()), expected, "단어 안의 서식은 별표로 저장");
    files.NextOpen = file;
    Key(PhysicalKey.O, ctrl);
    Eq(workspace.Editor.Doc.Text, "abc", "단어 일부에 적용한 서식 재열기");
    Eq(workspace.Editor.Current.Content.Styles.Select(s => s.Marks).SequenceEqual([Mark.Plain, mark, Mark.Plain]),
        true, "가운데 글자에만 서식 유지");
}

foreach (var (key, modifiers, mark) in new[]
{
    (PhysicalKey.I, ctrl, Mark.Italic),
    (PhysicalKey.X, ctrl | RawInputModifiers.Shift, Mark.Strike)
})
{
    Key(PhysicalKey.N, ctrl);
    foreach (char ch in "**bold** plain") Text(ch.ToString());
    ime.Selection = new TextSelection(2, 7);
    Eq(workspace.Editor.SelectedText, "ld pl", "굵게와 일반 텍스트에 걸친 선택");
    Key(key, modifiers);
    var saved = new MemoryFile("overlap.md", "");
    files.NextSave = saved;
    Key(PhysicalKey.S, ctrl);
    var markdown = Encoding.UTF8.GetString(saved.ReadAllBytes());
    Eq(markdown, mark == Mark.Italic ? "**bo<em>ld</em>**<em> pl</em>ain" : "**bo~~ld~~**<del> pl</del>ain",
        "공백을 포함한 서식 경계 저장");
    files.NextOpen = saved;
    Key(PhysicalKey.O, ctrl);
    Eq(workspace.Editor.Doc.Text, "bold plain", "다시 열면 서식 기호 없이 표시");
    for (int i = 0; i < 10; i++)
    {
        var expected = (i < 4 ? Mark.Bold : Mark.Plain) | (i is >= 2 and < 7 ? mark : Mark.Plain);
        Eq(workspace.Editor.Current.Content.Styles[i].Marks, expected, $"다시 연 문서의 {i}번 문자 서식");
    }
}

Key(PhysicalKey.N, ctrl);
Text("첫 줄");
var firstLine = workspace.GetCaretRect();
Key(PhysicalKey.Enter, RawInputModifiers.Shift);
Eq(workspace.Editor.Row, 0, "live hard break");
Eq(workspace.GetCaretRect().Top > firstLine.Top, true, "caret moves to empty continuation");
Text("다음 줄");
Key(PhysicalKey.Enter);
Key(PhysicalKey.Enter);
Text("끝");
files.NextSave = output;
Key(PhysicalKey.S, ctrl | RawInputModifiers.Shift);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "첫 줄  \n다음 줄\n\n&nbsp;\n\n끝", "save paragraph and hard breaks");
files.NextOpen = output;
ClickAt(Center(window.OpenButton));
Eq(workspace.Editor.Doc.Text, "첫 줄\n다음 줄\n\n끝", "reopen without markup");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 0, "down stays inside paragraph");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 1, "down reaches intentionally empty paragraph");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 2, "down leaves empty paragraph");

void Wheel(double steps) => window.MouseWheel(new Point(500, 400), new Vector(0, steps));
string navigation = "# 제목\n본문\n\n&nbsp;\n\n&nbsp;\n\n다음 문단\n\n" + string.Join("\n\n", Enumerable.Repeat("긴 문서", 40));
Open(navigation);
double top = workspace.GetCaretRect().Y;
Eq(window.DocumentScroll.IsVisible, true, "long document has a scrollbar");
Eq(window.DocumentScroll.Maximum > 0, true, "scroll extent tracks the text layout");
var thumb = window.DocumentScroll.GetVisualDescendants().OfType<Thumb>().Single();
var thumbPoint = Center(thumb);
window.MouseDown(thumbPoint, MouseButton.Left);
window.MouseMove(thumbPoint + new Vector(0, 50), RawInputModifiers.LeftMouseButton);
window.MouseUp(thumbPoint + new Vector(0, 50), MouseButton.Left);
Eq(workspace.GetCaretRect().Y < top, true, "dragging the scrollbar moves the document");
Wheel(100);
Eq(window.DocumentScroll.Value, 0d, "scrollbar tracks wheel and clamps at the top");
// 휠 한 칸은 논리 픽셀 48개에 해당한다. 트랙패드는 소수 단위로도 입력된다.
Wheel(-1);
Eq(window.DocumentScroll.Value, 48d, "wheel updates scrollbar thumb");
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
    Key(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
    Eq(workspace.Editor.Anchor, 0, "Shift+Down preserves the selection anchor");
    Eq(workspace.Editor.Row, i, "Shift+Down crosses consecutive empty rows");
}
Eq(workspace.Editor.SelectedText, "제목\n본문\n\n\n", "selection through empty rows");
int offset = workspace.Editor.Doc.Start(1) + 1;
ime.Selection = new TextSelection(offset, offset);
Dispatcher.UIThread.RunJobs();
for (int i = 0; i < 3; i++) Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(4) + 1, "restore column after empty rows");

Open("\uFEFF#   제목\r\n__내용__\r\n*  끝");
Eq(workspace.Editor.Doc.Text, "제목\n내용\n끝", "open file");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 1, "move to next row");
Eq(window.BoldButton.IsChecked, false, "굵은 문단 맨 앞에서는 평문으로 입력");
Key(PhysicalKey.B, ctrl);
Text("새 ");
files.NextSave = output;
Key(PhysicalKey.S, ctrl | RawInputModifiers.Shift);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "\uFEFF#   제목\r\n**새 내용**\r\n*  끝", "save as preserves BOM and source");
Key(PhysicalKey.Home);
Key(PhysicalKey.End, RawInputModifiers.Shift);
Key(PhysicalKey.C, ctrl);
Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "새 내용", "copy omits formatting");
Key(PhysicalKey.B, ctrl);
Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Plain, "toggle selected bold off");
Key(PhysicalKey.Z, ctrl);
Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Bold, "restore bold");
Key(PhysicalKey.End, ctrl);
Key(PhysicalKey.V, ctrl);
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

Key(PhysicalKey.N, ctrl);
Text("abcd");
Key(PhysicalKey.ArrowLeft);
Key(PhysicalKey.ArrowLeft);
const string fence = "```cs\nvar x = 1;\n```";
window.Clipboard!.SetTextAsync(fence).GetAwaiter().GetResult();
Key(PhysicalKey.V, ctrl);
Eq(workspace.Editor.Doc.Text, "ab\nvar x = 1;\ncd", "외부 코드 블록을 문단 사이에 삽입");
Eq(workspace.Editor.Doc.Blocks[1].Language, "cs", "붙여넣은 코드 언어 유지");
Eq(Markdown.Write(workspace.Editor.Doc), $"ab\n\n{fence}\n\ncd", "코드 펜스 보존");
Key(PhysicalKey.Z, ctrl);
Eq(workspace.Editor.Doc.Text, "abcd", "코드 블록 붙여넣기 취소");

foreach (var (source, at, fragment, expected) in new[]
{
    ("abcd", 2, "```cs\nvar x = 1;", $"ab\n\n{fence}\n\ncd"),
    ("# 제목\n다음", 2, "## 소제목\n본문", "# 제목\n\n## 소제목\n본문\n\n다음")
})
{
    var pastedFile = new MemoryFile("paste.md", source);
    files.NextOpen = pastedFile;
    Key(PhysicalKey.O, ctrl);
    ime.Selection = new TextSelection(at, at);
    window.Clipboard!.SetTextAsync(fragment).GetAwaiter().GetResult();
    Key(PhysicalKey.V, ctrl);
    var pasted = workspace.Editor.Doc;
    Key(PhysicalKey.S, ctrl);
    Eq(Encoding.UTF8.GetString(pastedFile.ReadAllBytes()), expected, "붙여넣기 후 파일에 블록 경계 저장");
    Key(PhysicalKey.O, ctrl);
    Eq(workspace.Editor.Doc.Text, pasted.Text, "저장 전후에 각 문단의 글자 유지");
    Eq(workspace.Editor.Doc.Blocks.Select(b => (b.Kind, b.Language)).SequenceEqual(
        pasted.Blocks.Select(b => (b.Kind, b.Language))), true, "저장 전후에 블록 종류와 언어 유지");
}

foreach (string prefix in new[] { "", "## ", "- ", "4) ", "- [x] ", "> " })
{
    var spacedFile = new MemoryFile("spaces.md", prefix + "한글");
    files.NextOpen = spacedFile;
    Key(PhysicalKey.O, ctrl);
    Text("  ");
    Key(PhysicalKey.S, ctrl);
    string saved = prefix + "&nbsp; 한글";
    Eq(Encoding.UTF8.GetString(spacedFile.ReadAllBytes()), saved, $"{prefix} 선두 공백 저장");
    Key(PhysicalKey.O, ctrl);
    Key(PhysicalKey.A, ctrl);
    Key(PhysicalKey.C, ctrl);
    Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "  한글", $"{prefix} 클립보드에 일반 공백 두 칸 전달");
    Key(PhysicalKey.N, ctrl);
    Key(PhysicalKey.V, ctrl);
    Eq(workspace.Editor.Doc.Text, "  한글", $"{prefix} 내부 붙여넣기에서 일반 공백 유지");
    Eq(Markdown.Write(workspace.Editor.Doc), saved, $"{prefix} 붙여넣은 블록을 다시 저장");
}

const string bullets = "- one\n- two\n- three";
Open(bullets);
Key(PhysicalKey.A, ctrl);
Key(PhysicalKey.C, ctrl);
Key(PhysicalKey.N, ctrl);
Text("para");
Key(PhysicalKey.ArrowLeft);
Key(PhysicalKey.ArrowLeft);
Key(PhysicalKey.V, ctrl);
Eq(Markdown.Write(workspace.Editor.Doc), $"pa\n\n{bullets}\n\nra", "내부 복사한 목록의 첫 항목과 마지막 항목 유지");
Text("X");
Eq(workspace.Editor.Current.Text, "Xra", "붙여넣기 직후 입력은 뒷문단으로");

Open("**서울**\n\n[제주](https://example.com)");
Key(PhysicalKey.A, ctrl);
Key(PhysicalKey.X, ctrl);
Eq(workspace.Editor.Doc.Text, "", "cut across paragraphs");
Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "서울\n제주", "external clipboard text");
Key(PhysicalKey.N, ctrl);
Key(PhysicalKey.V, ctrl);
Eq(Markdown.Write(workspace.Editor.Doc), "**서울**\n\n[제주](https://example.com)", "rich paste preserves links");
Key(PhysicalKey.Z, ctrl);
Eq(workspace.Editor.Doc.Text, "", "undo rich paste");
Key(PhysicalKey.V, ctrl | RawInputModifiers.Shift);
Eq(Markdown.Write(workspace.Editor.Doc), "서울\n\n제주", "plain paste drops formatting");
window.Clipboard!.SetTextAsync("**외부**").GetAwaiter().GetResult();
Key(PhysicalKey.A, ctrl);
Key(PhysicalKey.V, ctrl);
Eq(workspace.Editor.Doc.Text, "외부", "external Markdown replaces the selection");
Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Bold, "external Markdown parsed");
files.Discard = false;
Key(PhysicalKey.N, ctrl);
Eq(workspace.Editor.Doc.Text, "외부", "discard cancelled");
files.Discard = true;

Links.Window(window, Open, Key, ctrl);
Search.Window(window, Open, Key, ctrl);
WordEditing.Window(window, Open, Key, ctrl);
Formatting.Window(window, Open, Key, ctrl);
TypingHistory.Window(window, Open, Key, ctrl);
Open(ListSpacing.Sample);
var spacingButton = window.ListSpacingButton;
double ItemY(int i) => workspace.GetTextBounds(workspace.Editor.Doc.Start(i), 1).Y;
double Gap(int i) => ItemY(i) - ItemY(i - 1);
Eq(spacingButton.IsEnabled, false, "목록 밖에서 목록 간격 비활성화");
workspace.Editor.Move(workspace.Editor.Doc.Start(1));
Eq((spacingButton.IsEnabled, spacingButton.IsChecked), (true, true), "기존 문서의 넓은 목록 감지");
double wide = Gap(2), tight = Gap(3);
Eq(wide > tight, true, "상위 항목에서 자식까지 넓게, 자식에서 손자까지 좁게 표시");
Eq((Gap(4), Gap(5), Gap(6), Gap(9)), (wide, wide, wide, tight), "목록 단위로 같은 간격 표시");
ClickAt(Center(spacingButton));
Eq((workspace.IsFocused, spacingButton.IsChecked), (true, false), "간격을 바꿔도 본문에 포커스 유지");
Eq((Gap(2), Gap(4), Gap(5), Gap(6)), (tight, tight, tight, wide), "바깥 목록만 좁아짐");
Key(PhysicalKey.Z, ctrl);
Eq((Gap(2), spacingButton.IsChecked), (wide, true), "키보드 실행 취소로 배치와 버튼 동시 복원");
ClickAt(InEditor(workspace.GetTextBounds(workspace.Editor.Doc.Start(3), 1).Center));
Eq((spacingButton.IsEnabled, spacingButton.IsChecked), (false, false), "한 문단뿐인 목록을 클릭하면 비활성화");
Open(ListSpacing.Multiple);
Eq((spacingButton.IsEnabled, spacingButton.IsChecked), (false, true), "필수 간격은 켜진 채 비활성화");
Eq(ToolTip.GetShowOnDisabled(spacingButton) && ToolTip.GetTip(spacingButton)?.ToString()?.Contains("문단") == true,
    true, "필수 간격의 이유를 비활성화된 버튼에서 안내");
Open("- 준비\n- [ ] 숙소\n- [ ] 교통");
Eq(window.IndentButton.IsEnabled, false, "첫 항목은 들여쓰기 비활성화");
Key(PhysicalKey.ArrowDown);
var itemStart = workspace.Editor.Doc.Start(1);
var beforeIndent = workspace.GetTextBounds(itemStart);
Eq(window.IndentButton.IsEnabled, true, "앞 형제가 있으면 들여쓰기 가능");
Key(PhysicalKey.Tab);
var indented = workspace.GetTextBounds(itemStart);
Eq(indented.X > beforeIndent.X, true, "Tab 후 항목의 실제 화면 위치 이동");
Eq((workspace.IsFocused, workspace.Editor.Caret), (true, itemStart), "Tab 후 편집 포커스와 캐럿 유지");
Eq(window.OutdentButton.IsEnabled, true, "하위 항목은 내어쓰기 가능");
Text("새 ");
Eq(Markdown.Write(workspace.Editor.Doc), "- 준비\n  - [ ] 새 숙소\n- [ ] 교통", "들여쓰기 직후 입력");
Key(PhysicalKey.Z, ctrl);
ClickAt(InEditor(new Point(indented.X - 20, indented.Center.Y)));
Eq(workspace.Editor.Doc.Blocks[1].Done, true, "하위 항목의 이동한 체크박스를 클릭");
Key(PhysicalKey.Tab, RawInputModifiers.Shift);
Eq(workspace.GetTextBounds(itemStart).X, beforeIndent.X, "Shift+Tab 후 원래 위치 복원");
ClickAt(Center(window.IndentButton));
Eq(workspace.Editor.Current.Depth, 1, "도구 모음에서 들여쓰기");
ClickAt(Center(window.OutdentButton));
Eq(workspace.Editor.Current.Depth, 0, "도구 모음에서 내어쓰기");
workspace.Editor.Select(workspace.Length, itemStart);
Key(PhysicalKey.Tab);
Eq(workspace.Editor.SelectedText, "숙소\n교통", "다중 선택 Tab 후 보이는 글자만 선택");
Key(PhysicalKey.C, ctrl);
Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "숙소\n교통", "외부 복사에 목록 여백과 기호 제외");
Key(PhysicalKey.Z, ctrl);
Eq(Markdown.Write(workspace.Editor.Doc), "- 준비\n- [x] 숙소\n- [ ] 교통", "다중 선택 들여쓰기 한 번에 취소");
Notifications.Window(window, ime);
Open("```\ncode\n```");
ClickAt(Center(window.BoldButton));
Eq(window.BoldButton.IsChecked, false, "unsupported formatting cannot leave a toggle checked");
Eq(workspace.Editor.CanUndo, false, "unsupported formatting creates no undo step");
workspace.Editor.Select(0, 4);
Eq(window.ItalicButton.IsEnabled, false, "selection within a code block cannot be styled");
workspace.Editor.Toggle(Mark.Italic);
Eq(workspace.Editor.CanUndo, false, "ignored formatting does not create an undo step");
workspace.Editor.SetKind(Kind.Body);
Eq(window.ItalicButton.IsEnabled, true, "formatting available again in a paragraph");

// 자동 줄바꿈 경계에서는 앞줄 끝과 다음 줄 시작의 문서 위치가 같을 수 있다.
Open(new string('가', 150));
Key(PhysicalKey.End);
var wrapOffset = workspace.Editor.Caret;
var firstEnd = ime.CursorRectangle;
var nextStart = workspace.GetTextBounds(wrapOffset, 1);
int moved = 0;
void CaretMoved(object? sender, EventArgs args) => moved++;
ime.CursorRectangleChanged += CaretMoved;
ClickAt(InEditor(new Point(nextStart.X + 1, nextStart.Center.Y)));
ime.CursorRectangleChanged -= CaretMoved;
Eq(workspace.Editor.Caret, wrapOffset, "visual move preserves wrap offset");
Eq(ime.CursorRectangle.Y > firstEnd.Y && moved > 0, true, "new visual caret position reported to IME");

// 줄 배치 캐시를 유지할 때와 비울 때 같은 편집 과정을 재생한다.
var baseline = Replay(false).ToArray();
Eq(baseline[0].Selection, new TextSelection(2, 2), "click at the end of a bold run");
Eq(baseline[1].Markdown.StartsWith("**한** 문단"), true, "Backspace removes a letter at the bold boundary");
Eq(Replay(true).SequenceEqual(baseline), true, "layout cache is transparent to editing");
IEnumerable<(string Markdown, TextSelection Selection, Rect Caret, (int, int)? Composition)> Replay(bool clear)
{
    Open("**한글** 문단\n\n&nbsp;\n\n" + new string('나', 100));
    void Click(Point point)
    {
        window.MouseDown(InEditor(point), MouseButton.Left);
        window.MouseUp(InEditor(point), MouseButton.Left);
    }
    // 빠른 재생 중에 더블 클릭으로 인식되지 않도록 먼저 다른 위치를 클릭한다.
    Click(workspace.GetTextBounds(workspace.Editor.Doc.Start(1)).Center);
    var point = workspace.GetTextBounds(2).Center;
    Action[] steps =
    [
        () => Click(point), () => Key(PhysicalKey.Backspace), () => Key(PhysicalKey.Z, ctrl),
        () => Key(PhysicalKey.ArrowDown), () => Key(PhysicalKey.ArrowDown),
        () => Key(PhysicalKey.End), () => Key(PhysicalKey.ArrowDown, RawInputModifiers.Shift),
        () => ime.SetPreeditText("ㅎ", 1), () => Text("한"),
        () => Key(PhysicalKey.Z, ctrl), () => Key(PhysicalKey.Y, ctrl)
    ];
    foreach (var step in steps)
    {
        if (clear) workspace.ClearLayoutCache();
        step();
        yield return (Markdown.Write(workspace.Editor.Doc), ime.Selection, ime.CursorRectangle, workspace.Editor.Composition);
    }
}

Composition.Run(window, workspace, ime, Open, Key, ctrl);
// 앞선 검사가 실행 취소로 끝나더라도 저장 확인 창을 검사할 수 있게 변경을 만든다.
Key(PhysicalKey.N, ctrl);
Text("저장하지 않은 문서");
window.Model.Dialogs = new DocumentDialogs(window);
var original = workspace.Editor.Doc;
window.MouseDown(newButton, MouseButton.Left);
Eq(lifetime.Windows.Count, 1, "wait for mouse-up before showing the discard prompt");
window.MouseUp(newButton, MouseButton.Left);
Eq(pointer?.Captured == null, true, "the editor released the pointer for the dialog");
var dialog = lifetime.Windows.Single(w => w != window);
Eq(dialog is DiscardDialog, true, "AXAML discard dialog");
Eq(((DiscardDialog)dialog).CancelButton.IsFocused, true, "safe default focus");
dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
Eq(dialog.IsVisible, false, "Escape cancels the discard dialog");
Eq(workspace.Editor.Doc, original, "cancel leaves unsaved changes intact");
window.Model.Dialogs = files;
window.Close();
Dispatcher.UIThread.RunJobs();
Eq(window.IsVisible, false, "close after discarding changes");
Console.WriteLine($"{Checks.Count} checks passed");
