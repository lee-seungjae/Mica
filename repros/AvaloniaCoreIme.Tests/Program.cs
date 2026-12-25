using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Mica;
using Mica.ImeProbe;

AppBuilder.Configure<App>().UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithClassicDesktopLifetime([]);
if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: ProbeWindow window })
    throw new Exception("Missing window");
window.Show();
Dispatcher.UIThread.RunJobs();
var view = window.Surface;
var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
view.RaiseEvent(request);
var ime = request.Client ?? throw new Exception("Missing IME client");
var sample = Markdown.Read(EditorSurface.Sample);
var ctrl = RawInputModifiers.Control;

void Check(bool ok, string message)
{
    if (!ok) throw new Exception($"{message}. Text=[{view.Model.Doc.Text}], selection={ime.Selection}");
}

void Expect(string text)
{
    Check(ime.SurroundingText == text && view.Model.Doc.Text == text, $"Expected [{text}]");
    Check(view.Model.Composition == null, "Composition still active");
    Check(ime.CursorRectangle.Height > 0, "Invalid caret");
}

void Capture(string name)
{
    if (args.Length == 0) return;
    using var frame = window.CaptureRenderedFrame() ?? throw new Exception("Missing frame");
    frame.Save($"{args[0]}-{name}.png", PngBitmapEncoderOptions.Default);
}

void Key(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
{
    window.KeyPressQwerty(key, modifiers);
    window.KeyReleaseQwerty(key, modifiers);
}

void Reset() => Key(PhysicalKey.F5);

// Win32 sends the Delete and the commit synchronously after calling
// SetPreeditText(null). The Headless key helpers pump the dispatcher between
// events, so use routed events to keep these pairs in one native dispatch.
void Start()
{
    ime.SetPreeditText(null, null);
    if (ime.SupportsSurroundingText && ime.Selection.Start != ime.Selection.End)
    {
        foreach (var ev in new[] { InputElement.KeyDownEvent, InputElement.KeyUpEvent })
            view.RaiseEvent(new KeyEventArgs { RoutedEvent = ev, Key = Avalonia.Input.Key.Delete, PhysicalKey = PhysicalKey.Delete });
    }
    Dispatcher.UIThread.RunJobs();
}

void Preedit()
{
    string before = ime.SurroundingText;
    foreach (var part in new[] { "ㅎ", "하", "한" })
    {
        ime.SetPreeditText(part, 1);
        Dispatcher.UIThread.RunJobs();
        Check(ime.SurroundingText == before, "Temporary text leaked into committed text");
        Check(view.Model.Composition != null && view.Model.Doc.Text.Contains(part), "No temporary text");
    }
}

void Commit(string text)
{
    ime.SetPreeditText(null, null);
    view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });
    ime.SetPreeditText(null, null);
    Dispatcher.UIThread.RunJobs();
}

Check(view.IsFocused && view.Model.SelectedText == sample.Text, "Initial selection");
Capture("start");
Start();
Expect("");
Preedit();
Capture("preedit");
Commit("한");
Expect("한");
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Check(view.Model.SelectedText == sample.Text && !view.Model.CanUndo, "Undo should restore selection in one step");
Check(Markdown.Write(view.Model.Doc) == EditorSurface.Sample, "Undo lost formatting or original Markdown");
Key(PhysicalKey.Y, ctrl);
Expect("한");
Console.WriteLine("PASS  Win32 selection removal, preedit, commit, single undo, redo");

Reset();
Start();
Preedit();
Commit("한");
Key(PhysicalKey.Digit1);
Expect("한");
window.KeyTextInput("1");
Expect("한1");
Capture("digit");
Key(PhysicalKey.Z, ctrl);
Expect("한");
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Console.WriteLine("PASS  한1, no character from KeyDown, separate undo for digit");

Reset();
Start();
Preedit();
Key(PhysicalKey.B, ctrl);
Check(view.Model.Composition != null, "Ctrl+B interrupted composition");
Key(PhysicalKey.Z, ctrl);
Check(view.Model.Composition != null, "Ctrl+Z interrupted composition");
Commit("한");
window.KeyTextInput("x");
Key(PhysicalKey.Enter);
window.KeyTextInput("y");
Expect("한x\ny");
Check(view.Model.Doc.Blocks.Count == 2, "Lost paragraph break");
Capture("shortcut");
Key(PhysicalKey.B, ctrl);
window.KeyTextInput("z");
Check(view.Model.Current.Content.Styles[^1].Has(Mark.Bold), "Ctrl+B not working after composition");
Console.WriteLine("PASS  shortcut guards, x / Enter / y, normal Ctrl+B after commit");

foreach (bool cancel in new[] { false, true })
{
    Reset();
    int start = sample.Start(1);
    Key(PhysicalKey.End, ctrl);
    Key(PhysicalKey.Home, RawInputModifiers.Shift);
    Check(ime.Selection == new TextSelection(sample.Text.Length, start), "Last paragraph selection");
    Start();
    Expect("첫 번째 문단\n");
    Preedit();
    if (cancel)
    {
        ime.SetPreeditText("", null);
        ime.SetPreeditText(null, null);
        Dispatcher.UIThread.RunJobs();
        Expect("첫 번째 문단\n");
    }
    else
    {
        Commit("한");
        Expect("첫 번째 문단\n한");
    }
    window.KeyTextInput("x");
    Key(PhysicalKey.Enter);
    window.KeyTextInput("y");
    Expect("첫 번째 문단\n" + (cancel ? "" : "한") + "x\ny");
    for (int n = 0; n < 3; n++) Key(PhysicalKey.Z, ctrl);
    Expect("첫 번째 문단\n" + (cancel ? "" : "한"));
    Key(PhysicalKey.Z, ctrl);
    Expect(sample.Text);
    Check(ime.Selection == new TextSelection(sample.Text.Length, start), "Lost reverse selection");
}
Console.WriteLine("PASS  last paragraph, cancel and commit, subsequent input and reverse selection");

Reset();
Key(PhysicalKey.Delete);
Preedit();
Commit("한");
Key(PhysicalKey.Z, ctrl);
Expect("");
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Console.WriteLine("PASS  deliberate Delete is separate from the next composition");

Reset();
ime.SetPreeditText("ㅎ", 1);
ime.SetPreeditText("한", 1);
window.KeyTextInput("한");
ime.SetPreeditText(null, null);
Expect("한");
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Console.WriteLine("PASS  direct preedit, text before clear");

Reset();
Key(PhysicalKey.End);
Point At(int offset)
{
    ime.Selection = new TextSelection(offset, offset);
    return view.TranslatePoint(ime.CursorRectangle.Center, window) ?? throw new Exception("No window transform");
}
var from = At(2);
var to = At(sample.Start(1) + 2);
window.MouseDown(from, MouseButton.Left);
window.MouseMove(to);
window.MouseUp(to, MouseButton.Left);
Check(ime.Selection == new TextSelection(2, sample.Start(1) + 2), "Drag across paragraphs");
Start();
Preedit();
Commit("한");
Expect(sample.Text[..2] + "한" + sample.Text[(sample.Start(1) + 2)..]);
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Check(ime.Selection == new TextSelection(2, sample.Start(1) + 2), "Drag undo");
Console.WriteLine("PASS  partial drag across paragraphs and selection restore");

Reset();
Start();
Preedit();
ime.SetPreeditText(null, null);
Dispatcher.UIThread.RunJobs();
Expect("");
window.KeyTextInput("x");
Key(PhysicalKey.Z, ctrl);
Expect("");
Key(PhysicalKey.Z, ctrl);
Expect(sample.Text);
Console.WriteLine("PASS  preedit clear without commit cannot absorb the next edit");

Reset();
Start();
Preedit();
Commit("한");
Key(PhysicalKey.B, ctrl);
window.KeyTextInput("x");
Key(PhysicalKey.Enter);
window.KeyTextInput("y");
Expect("한x\ny");
Check(view.Model.Doc.Blocks[0].Content.Styles[1].Has(Mark.Bold), "Bold after commit");
Check(!view.Model.Style.Has(Mark.Bold), "Bold leaked across Enter");
Console.WriteLine("PASS  IME commits before Ctrl+B");

window.Close();
