using AwAUI;
using AwAUI.Headless;
using AwAUI.Imaging;
using AwAUI.Platform;
using AwAUI.Render;
using AwAUI.Text;
using AwAUI.UI;
using Mica;
using static Checks;
using System.Text;

Checks.Run();
Paragraphs.Run();

var platform = new HeadlessPlatform();
using var renderer = new SoftwareRenderBackend();
var fonts = new FontCollection();
fonts.SystemFonts = new DirectorySystemFontProvider(
    OperatingSystem.IsLinux() ? ["/usr/share/fonts"] :
    OperatingSystem.IsWindows() ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts)] :
    ["/System/Library/Fonts", "/Library/Fonts"]);
var workspace = new Workspace();
using var host = AwApp.CreateHost(platform, new WindowOptions { Title = "Mica", Size = new Size(1040, 820) },
    renderer, new DefaultTextEngine(fonts), workspace);
var window = (HeadlessWindow)host.Window;
void Frames() { for (int i = 0; i < 4; i++) platform.RunFrame(); }
Frames();
if (args.Length > 0) PngCodec.Save(window.Framebuffer!, args[0]);
void Key(PhysicalKey key, KeyModifiers mods = KeyModifiers.None)
{
    window.SendKey(new RawKeyEvent(RawKeyEventType.Down, key, mods, false, 0, TimeSpan.Zero));
    window.SendKey(new RawKeyEvent(RawKeyEventType.Up, key, mods, false, 0, TimeSpan.Zero));
    Frames();
}
void Pointer(RawPointerEventType type, int x, int y)
{
    window.SendPointer(new RawPointerEvent(type, PointerType.Mouse, 1, new Point(x, y),
        type == RawPointerEventType.Move ? PointerButtons.None : PointerButtons.Left,
        type == RawPointerEventType.Up ? PointerButtons.None : PointerButtons.Left, KeyModifiers.None, TimeSpan.Zero));
    Frames();
}
Eq(window.TextInput!.Client == workspace, true, "surface focus");
// Walk the opening heading, its subtitle, the next heading and its paragraph.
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
var task = workspace.GetTextBounds(TextInputRange.Caret(workspace.Editor.Doc.Start(8)));
Pointer(RawPointerEventType.Down, (int)task.X - 20, (int)task.Center.Y);
Pointer(RawPointerEventType.Up, (int)task.X - 20, (int)task.Center.Y);
Eq(workspace.Editor.Doc.Blocks[8].Done, true, "check task");
Key(PhysicalKey.KeyZ, KeyModifiers.Control);
Eq(workspace.Editor.Doc.Blocks[8].Done, false, "uncheck");
var word = workspace.GetTextBounds(new(0, 2));
Pointer(RawPointerEventType.Down, (int)word.X, (int)word.Center.Y);
Pointer(RawPointerEventType.Move, (int)word.Right, (int)word.Center.Y);
Pointer(RawPointerEventType.Up, (int)word.Right, (int)word.Center.Y);
Eq(workspace.Editor.SelectedText, "제주", "drag");
Key(PhysicalKey.KeyN, KeyModifiers.Control);
Eq(workspace.Length, 0, "new file");
void Text(string s) { window.SendText(s); Frames(); }
Text("#"); Text(" ");
Eq(workspace.Editor.Current.Kind, Kind.H1, "live heading");
window.HeadlessTextInput.Compose("ㅎ");
window.HeadlessTextInput.Compose("하");
Frames();
Eq(workspace.Editor.Doc.Text, "하", "preedit");
window.HeadlessTextInput.CommitComposition("한");
Frames();
Eq(workspace.Editor.Doc.Text, "한", "IME commit");
Key(PhysicalKey.Enter);
Text("**"); Text("본문"); Text("**");
Eq(workspace.Editor.Doc.Text, "한\n본문", "live shortcut");
var files = platform.HeadlessStorageProvider;
var output = files.CreateFile("test.md", "");
files.EnqueueSaveFile(output);
Key(PhysicalKey.KeyS, KeyModifiers.Control);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "# 한\n\n**본문**", "save file");

Key(PhysicalKey.KeyN, KeyModifiers.Control);
Text("첫 줄");
var firstLine = workspace.GetCaretRect();
Key(PhysicalKey.Enter, KeyModifiers.Shift);
Eq(workspace.Editor.Row, 0, "live hard break");
Eq(workspace.GetCaretRect().Top > firstLine.Top, true, "caret moves to empty continuation");
Text("다음 줄");
Key(PhysicalKey.Enter);
Key(PhysicalKey.Enter);
Text("끝");
files.EnqueueSaveFile(output);
Key(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "첫 줄  \n다음 줄\n\n&nbsp;\n\n끝", "save paragraph and hard breaks");
files.EnqueueOpenFile(output);
Key(PhysicalKey.KeyO, KeyModifiers.Control);
Eq(workspace.Editor.Doc.Text, "첫 줄\n다음 줄\n\n끝", "reopen without markup");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 0, "down stays inside paragraph");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 1, "down reaches intentionally empty paragraph");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 2, "down leaves empty paragraph");

void Wheel(float delta, WheelDeltaMode mode)
{
    window.SendPointer(RawPointerEvent.CreateWheel(new Point(500, 400), 0, delta, mode,
        mode == WheelDeltaMode.Pixel, ScrollPhase.None, ScrollPhase.None,
        PointerButtons.None, KeyModifiers.None, TimeSpan.Zero));
    Frames();
}
string navigation = "# 제목\n본문\n\n&nbsp;\n\n&nbsp;\n\n다음 문단\n\n" + string.Join("\n\n", Enumerable.Repeat("긴 문서", 40));
files.EnqueueOpenFile(files.CreateFile("navigation.md", navigation));
Key(PhysicalKey.KeyO, KeyModifiers.Control);
float top = workspace.GetCaretRect().Y;
// Raw wheel events are positive upwards and already use logical pixels.
Wheel(-48, WheelDeltaMode.Line);
Eq(workspace.GetCaretRect().Y, top - 48, "wheel down scrolls once by the supplied distance");
Wheel(48, WheelDeltaMode.Line);
Eq(workspace.GetCaretRect().Y, top, "wheel up returns to top");
Wheel(-12.5f, WheelDeltaMode.Pixel);
Eq(workspace.GetCaretRect().Y, top - 12.5f, "trackpad down");
Wheel(20, WheelDeltaMode.Pixel);
Eq(workspace.GetCaretRect().Y, top, "trackpad up stops at top");
Eq(workspace.Editor.Caret, 0, "scrolling leaves the caret in place");
for (int i = 1; i <= 4; i++)
{
    Key(PhysicalKey.ArrowDown, KeyModifiers.Shift);
    Eq(workspace.Editor.Anchor, 0, "Shift+Down preserves the selection anchor");
    Eq(workspace.Editor.Row, i, "Shift+Down crosses consecutive empty rows");
}
Eq(workspace.Editor.SelectedText, "제목\n본문\n\n\n", "selection through empty rows");
workspace.Selection = TextInputRange.Caret(workspace.Editor.Doc.Start(1) + 1);
Frames();
for (int i = 0; i < 3; i++) Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Caret, workspace.Editor.Doc.Start(4) + 1, "restore column after empty rows");

files.EnqueueOpenFile(files.CreateFile("notes.md", "\uFEFF#   제목\r\n__내용__\r\n*  끝"));
Key(PhysicalKey.KeyO, KeyModifiers.Control);
Eq(workspace.Editor.Doc.Text, "제목\n내용\n끝", "open file");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Row, 1, "move to next row");
Text("새 ");
files.EnqueueSaveFile(output);
Key(PhysicalKey.KeyS, KeyModifiers.Control | KeyModifiers.Shift);
Eq(Encoding.UTF8.GetString(output.ReadAllBytes()), "\uFEFF#   제목\r\n**새 내용**\r\n*  끝", "save as preserves BOM and source");
Key(PhysicalKey.Home);
Key(PhysicalKey.End, KeyModifiers.Shift);
Key(PhysicalKey.KeyC, KeyModifiers.Control);
Eq(platform.HeadlessClipboard.Text, "새 내용", "copy omits formatting");
Key(PhysicalKey.KeyB, KeyModifiers.Control);
Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Plain, "toggle selected bold off");
Key(PhysicalKey.KeyZ, KeyModifiers.Control);
Eq(workspace.Editor.Current.Content.Styles[0].Marks, Mark.Bold, "restore bold");
Key(PhysicalKey.End, KeyModifiers.Control);
Key(PhysicalKey.KeyV, KeyModifiers.Control);
Eq(workspace.Editor.Current.Text, "끝새 내용", "paste");
Key(PhysicalKey.Enter);
Text(new string('가', 160));
var wrapped = workspace.GetCaretRect();
Key(PhysicalKey.ArrowUp);
Eq(workspace.GetCaretRect().Y < wrapped.Y, true, "wrapped line navigation");
Key(PhysicalKey.ArrowDown);
Eq(workspace.GetCaretRect(), wrapped, "down returns to the same column on the last wrapped line");
Key(PhysicalKey.ArrowDown);
Eq(workspace.Editor.Caret, workspace.Length, "down at document end stays in place");
Console.WriteLine($"{Checks.Count} checks passed");
