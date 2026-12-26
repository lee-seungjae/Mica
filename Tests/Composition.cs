using Oonmo;

static class Composition
{
    public static void Run(MainWindow window, EditorSurface view, ITextInputClient ime, Action<string> open,
        Action<PhysicalKey, KeyModifiers> Key, KeyModifiers ctrl)
    {
        const string source = "첫 번째 문단\n\n마지막 **문단**";
        var sample = Markdown.Read(source);

        void Check(bool ok, string message) => Checks.Eq(ok, true, message);

        void Reset()
        {
            open(source);
            Key(PhysicalKey.KeyA, ctrl);
        }

        void Expect(string text)
        {
            Check(ime.GetText(new(0, ime.Length)) == text && view.Editor.Doc.Text == text, $"Expected [{text}]");
            Check(view.Editor.Composition == null, "Composition still active");
            Check(ime.GetCaretRect().Height > 0, "Invalid caret");
        }

        // 입력기가 선택을 먼저 지우는 경우와 바로 조합을 시작하는 경우를 모두 검증한다.
        void Start()
        {
            if (view.Editor.HasSelection)
                window.Ime.ReplaceRange(ime.Selection, "");
            PumpUi();
        }

        void Preedit()
        {
            string before = view.Editor.CommittedInput.Text;
            foreach (var part in new[] { "ㅎ", "하", "한" })
            {
                window.Ime.Compose(part, 1);
                PumpUi();
                Check(view.Editor.CommittedInput.Text == before, "Temporary text leaked into committed text");
                Check(ime.Composition is { } range && ime.GetText(range) == part &&
                    view.Editor.Composition != null && view.Editor.Doc.Text.Contains(part), "No temporary text");
            }
        }

        void Commit(string text)
        {
            window.Ime.CommitComposition(text);
            PumpUi();
        }

        Reset();
        Check(view.IsFocused && view.Editor.SelectedText == sample.Text, "Initial selection");
        Start();
        Expect("");
        Preedit();
        Commit("한");
        Expect("한");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);
        Check(view.Editor.SelectedText == sample.Text && !view.Editor.CanUndo, "Undo should restore selection in one step");
        Check(Markdown.Write(view.Editor.Doc) == source, "Undo lost formatting or original Markdown");
        Key(PhysicalKey.KeyY, ctrl);
        Expect("한");

        open("");
        Start();
        Preedit();
        Commit("한");
        Start();
        window.Ime.Compose("ㄱ", 1);
        window.Ime.Compose("글", 1);
        Commit("글");
        Expect("한글");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect("");
        Key(PhysicalKey.KeyY, ctrl);
        Expect("한글");

        Reset();
        Start();
        Preedit();
        Commit("한");
        Key(PhysicalKey.Digit1, KeyModifiers.None);
        Expect("한");
        window.TextInput("1");
        Expect("한1");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect("한");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);

        foreach (var delimiter in new[] { "\"", "`" })
        {
            Reset();
            window.TextInput(delimiter);
            Start();
            Preedit();
            Commit("한");
            Preedit();
            Commit("글");
            window.TextInput(delimiter);
            bool code = delimiter == "`";
            Expect(code ? "한글" : "\"한글\"");
            Check(view.Editor.Current.Content.Styles.All(s => s.Has(Mark.Code) == code), "Closing delimiter after Hangul");
        }

        Reset();
        Start();
        Preedit();
        Key(PhysicalKey.KeyB, ctrl);
        Check(view.Editor.Composition != null, "Ctrl+B interrupted composition");
        Key(PhysicalKey.KeyZ, ctrl);
        Check(view.Editor.Composition != null, "Ctrl+Z interrupted composition");
        Commit("한");
        window.TextInput("x");
        Key(PhysicalKey.Enter, KeyModifiers.None);
        window.TextInput("y");
        Expect("한x\ny");
        Check(view.Editor.Doc.Blocks.Count == 2, "Lost paragraph break");
        Key(PhysicalKey.KeyB, ctrl);
        window.TextInput("z");
        Check(view.Editor.Current.Content.Styles[^1].Has(Mark.Bold), "Ctrl+B not working after composition");

        foreach (bool cancel in new[] { false, true })
        {
            const string link = "[**기존**](https://example.org)";
            open(link);
            Key(PhysicalKey.KeyA, ctrl);
            Start();
            Preedit();
            Checks.Eq(view.Editor.Style, new Ink(Mark.Bold, "https://example.org"), "선택한 링크의 서식으로 조합");
            if (cancel) window.Ime.CancelComposition();
            else Commit("한");
            Checks.Eq(view.Editor.Style, default, "조합이 끝나면 선택 교체에 쓴 서식 해제");
            window.TextInput("1");
            Checks.Eq(Markdown.Write(view.Editor.Doc), cancel ? "1" : "[**한**](https://example.org)1",
                "한글로 선택 교체 후 링크 밖에 숫자 입력");
            Key(PhysicalKey.KeyZ, ctrl);
            Key(PhysicalKey.KeyZ, ctrl);
            Checks.Eq(Markdown.Write(view.Editor.Doc), link, "숫자와 선택 교체를 각각 한 번씩 실행 취소");
        }

        foreach (bool cancel in new[] { false, true })
        {
            Reset();
            int start = sample.Start(1);
            Key(PhysicalKey.End, ctrl);
            Key(PhysicalKey.Home, KeyModifiers.Shift);
            Check(ime.Selection == new TextInputRange(sample.Text.Length, start), "Last paragraph selection");
            Start();
            Expect("첫 번째 문단\n");
            Preedit();
            if (cancel)
            {
                window.Ime.CancelComposition();
                PumpUi();
                Expect("첫 번째 문단\n");
            }
            else
            {
                Commit("한");
                Expect("첫 번째 문단\n한");
            }
            window.TextInput("x");
            Key(PhysicalKey.Enter, KeyModifiers.None);
            window.TextInput("y");
            Expect("첫 번째 문단\n" + (cancel ? "" : "한") + "x\ny");
            for (int n = 0; n < 3; n++) Key(PhysicalKey.KeyZ, ctrl);
            Expect("첫 번째 문단\n" + (cancel ? "" : "한"));
            Key(PhysicalKey.KeyZ, ctrl);
            Expect(sample.Text);
            Check(ime.Selection == new TextInputRange(sample.Text.Length, start), "Lost reverse selection");
        }

        Reset();
        Key(PhysicalKey.Delete, KeyModifiers.None);
        Preedit();
        Commit("한");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect("");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);

        Reset();
        window.Ime.Compose("ㅎ", 1);
        window.Ime.Compose("한", 1);
        window.TextInput("한");
        window.Ime.CancelComposition();
        Expect("한");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);

        const string withTable = "앞\n\n| 가 | 나 |\n| --- | --- |\n| 다 | 라 |\n\n## 뒤";
        foreach (bool deleteFirst in new[] { false, true })
        {
            open(withTable);
            var editor = view.Editor;
            int tableStart = editor.Doc.Start(1), tableEnd = editor.Doc.Start(5) - 1;
            editor.Select(tableEnd, tableStart);
            if (deleteFirst) Start();
            window.Ime.Compose("ㅎ", 1);
            Checks.Eq(editor.CommittedInput.Text, "앞\n뒤", "표를 선택해 조합하면 먼저 표만 삭제");
            Checks.Eq(editor.Doc.Text, "앞\nㅎ\n뒤", "표를 대체할 조합 문자는 다음 제목과 분리");
            Preedit();
            Commit("한");
            Expect("앞\n한\n뒤");
            Checks.Eq(Markdown.Write(editor.Doc), "앞\n\n한\n\n## 뒤", "표 위치에 본문을 쓰고 제목 유지");
            Key(PhysicalKey.KeyZ, ctrl);
            Checks.Eq(Markdown.Write(editor.Doc), withTable, "한 번에 원래 표 복원");
            Checks.Eq((editor.Anchor, editor.Caret), (tableEnd, tableStart), "표를 역방향으로 선택한 상태 복원");
            window.Ime.Compose("ㅎ", 1);
            window.Ime.CancelComposition();
            Expect("앞\n뒤");
            Key(PhysicalKey.KeyZ, ctrl);
            Checks.Eq(Markdown.Write(editor.Doc), withTable, "조합 취소 뒤 실행 취소로 표 복원");
        }

        Reset();
        Key(PhysicalKey.End, KeyModifiers.None);
        Point At(int offset)
        {
            ime.Selection = new TextInputRange(offset, offset);
            return ime.GetCaretRect().Center;
        }
        var from = At(2);
        var to = At(sample.Start(1) + 2);
        window.MouseDown(from);
        window.MouseMove(to);
        window.MouseUp(to);
        Check(ime.Selection == new TextInputRange(2, sample.Start(1) + 2), "Drag across paragraphs");
        Start();
        Preedit();
        Commit("한");
        Expect(sample.Text[..2] + "한" + sample.Text[(sample.Start(1) + 2)..]);
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);
        Check(ime.Selection == new TextInputRange(2, sample.Start(1) + 2), "Drag undo");

        Reset();
        Start();
        Preedit();
        window.Ime.CancelComposition();
        PumpUi();
        Expect("");
        window.TextInput("x");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect("");
        Key(PhysicalKey.KeyZ, ctrl);
        Expect(sample.Text);

        Reset();
        Start();
        Preedit();
        Commit("한");
        Key(PhysicalKey.KeyB, ctrl);
        window.TextInput("x");
        Key(PhysicalKey.Enter, KeyModifiers.None);
        window.TextInput("y");
        Expect("한x\ny");
        Check(view.Editor.Doc.Blocks[0].Content.Styles[1].Has(Mark.Bold), "Bold after commit");
        Check(!view.Editor.Style.Has(Mark.Bold), "Bold leaked across Enter");
    }
}
