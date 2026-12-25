using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using Mica;

static class Composition
{
    public static void Run(Window window, EditorSurface view, TextInputMethodClient ime, Action<string> open,
        Action<PhysicalKey, RawInputModifiers> Key, RawInputModifiers ctrl)
    {
        const string source = "첫 번째 문단\n\n마지막 **문단**";
        var sample = Markdown.Read(source);

        void Check(bool ok, string message) => Checks.Eq(ok, true, message);

        void Reset()
        {
            open(source);
            Key(PhysicalKey.A, ctrl);
        }

        void Expect(string text)
        {
            Check(ime.SurroundingText == text && view.Editor.Doc.Text == text, $"Expected [{text}]");
            Check(view.Editor.Composition == null, "Composition still active");
            Check(ime.CursorRectangle.Height > 0, "Invalid caret");
        }

        // Win32는 SetPreeditText(null) 호출 직후 같은 메시지 안에서 Delete 또는 확정 문자를 보낸다.
        // 헤드리스 키 입력 도우미는 이벤트 사이에 대기 중인 작업을 실행한다.
        // 실제 입력 순서를 재현하기 위해 여기서는 라우팅 이벤트를 직접 발생시킨다.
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
                Check(view.Editor.Composition != null && view.Editor.Doc.Text.Contains(part), "No temporary text");
            }
        }

        void Commit(string text)
        {
            ime.SetPreeditText(null, null);
            view.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });
            ime.SetPreeditText(null, null);
            Dispatcher.UIThread.RunJobs();
        }

        Reset();
        Check(view.IsFocused && view.Editor.SelectedText == sample.Text, "Initial selection");
        Start();
        Expect("");
        Preedit();
        Commit("한");
        Expect("한");
        Key(PhysicalKey.Z, ctrl);
        Expect(sample.Text);
        Check(view.Editor.SelectedText == sample.Text && !view.Editor.CanUndo, "Undo should restore selection in one step");
        Check(Markdown.Write(view.Editor.Doc) == source, "Undo lost formatting or original Markdown");
        Key(PhysicalKey.Y, ctrl);
        Expect("한");

        open("");
        Start();
        Preedit();
        Commit("한");
        Start();
        ime.SetPreeditText("ㄱ", 1);
        ime.SetPreeditText("글", 1);
        Commit("글");
        Expect("한글");
        Key(PhysicalKey.Z, ctrl);
        Expect("");
        Key(PhysicalKey.Y, ctrl);
        Expect("한글");

        Reset();
        Start();
        Preedit();
        Commit("한");
        Key(PhysicalKey.Digit1, RawInputModifiers.None);
        Expect("한");
        window.KeyTextInput("1");
        Expect("한1");
        Key(PhysicalKey.Z, ctrl);
        Expect("한");
        Key(PhysicalKey.Z, ctrl);
        Expect(sample.Text);

        foreach (var delimiter in new[] { "\"", "`" })
        {
            Reset();
            window.KeyTextInput(delimiter);
            Start();
            Preedit();
            Commit("한");
            Preedit();
            Commit("글");
            window.KeyTextInput(delimiter);
            bool code = delimiter == "`";
            Expect(code ? "한글" : "\"한글\"");
            Check(view.Editor.Current.Content.Styles.All(s => s.Has(Mark.Code) == code), "Closing delimiter after Hangul");
        }

        Reset();
        Start();
        Preedit();
        Key(PhysicalKey.B, ctrl);
        Check(view.Editor.Composition != null, "Ctrl+B interrupted composition");
        Key(PhysicalKey.Z, ctrl);
        Check(view.Editor.Composition != null, "Ctrl+Z interrupted composition");
        Commit("한");
        window.KeyTextInput("x");
        Key(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyTextInput("y");
        Expect("한x\ny");
        Check(view.Editor.Doc.Blocks.Count == 2, "Lost paragraph break");
        Key(PhysicalKey.B, ctrl);
        window.KeyTextInput("z");
        Check(view.Editor.Current.Content.Styles[^1].Has(Mark.Bold), "Ctrl+B not working after composition");

        foreach (bool cancel in new[] { false, true })
        {
            const string link = "[**기존**](https://example.org)";
            open(link);
            Key(PhysicalKey.A, ctrl);
            Start();
            Preedit();
            Checks.Eq(view.Editor.Style, new Ink(Mark.Bold, "https://example.org"), "선택한 링크의 서식으로 조합");
            if (cancel) ime.SetPreeditText("", null);
            else Commit("한");
            Checks.Eq(view.Editor.Style, default, "조합이 끝나면 선택 교체에 쓴 서식 해제");
            window.KeyTextInput("1");
            Checks.Eq(Markdown.Write(view.Editor.Doc), cancel ? "1" : "[**한**](https://example.org)1",
                "한글로 선택 교체 후 링크 밖에 숫자 입력");
            Key(PhysicalKey.Z, ctrl);
            Key(PhysicalKey.Z, ctrl);
            Checks.Eq(Markdown.Write(view.Editor.Doc), link, "숫자와 선택 교체를 각각 한 번씩 실행 취소");
        }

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
            Key(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyTextInput("y");
            Expect("첫 번째 문단\n" + (cancel ? "" : "한") + "x\ny");
            for (int n = 0; n < 3; n++) Key(PhysicalKey.Z, ctrl);
            Expect("첫 번째 문단\n" + (cancel ? "" : "한"));
            Key(PhysicalKey.Z, ctrl);
            Expect(sample.Text);
            Check(ime.Selection == new TextSelection(sample.Text.Length, start), "Lost reverse selection");
        }

        Reset();
        Key(PhysicalKey.Delete, RawInputModifiers.None);
        Preedit();
        Commit("한");
        Key(PhysicalKey.Z, ctrl);
        Expect("");
        Key(PhysicalKey.Z, ctrl);
        Expect(sample.Text);

        Reset();
        ime.SetPreeditText("ㅎ", 1);
        ime.SetPreeditText("한", 1);
        window.KeyTextInput("한");
        ime.SetPreeditText(null, null);
        Expect("한");
        Key(PhysicalKey.Z, ctrl);
        Expect(sample.Text);

        Reset();
        Key(PhysicalKey.End, RawInputModifiers.None);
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

        Reset();
        Start();
        Preedit();
        Commit("한");
        Key(PhysicalKey.B, ctrl);
        window.KeyTextInput("x");
        Key(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyTextInput("y");
        Expect("한x\ny");
        Check(view.Editor.Doc.Blocks[0].Content.Styles[1].Has(Mark.Bold), "Bold after commit");
        Check(!view.Editor.Style.Has(Mark.Bold), "Bold leaked across Enter");
    }
}
