using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mica;
using static Checks;

static class Tables
{
    private const string Sample = "| 장소 | 날짜 | 거리 |\n| :--- | :---: | ---: |\n| 제주 | 토 | 12 |\n| 서울 | 일 | 8 |";

    private static void RoundTrip(Document doc)
    {
        string saved = Markdown.Write(doc);
        var read = Markdown.Read(saved);
        Eq(Markdown.Write(read), saved, "표 반복 저장");
        Eq(read.Text, doc.Text, "셀 내용과 순서 유지");
        Eq(read.Blocks.Select(b => (b.Kind, b.Cell?.Column, b.Cell?.Header, b.Cell?.Alignment))
            .SequenceEqual(doc.Blocks.Select(b => (b.Kind, b.Cell?.Column, b.Cell?.Header, b.Cell?.Alignment))),
            true, "행과 열, 머리글, 정렬 유지");
        Eq(read.Blocks.SelectMany(b => b.Content.Styles).SequenceEqual(doc.Blocks.SelectMany(b => b.Content.Styles)),
            true, "인라인 서식과 링크, 이미지 유지");
    }

    public static void Model()
    {
        const string source = "# 표\r\n\r\nA  |   B\r\n :--| --: \r\n1|2\r\n|__굵게__ | [표시](https://example.org) |\r\n\r\n끝";
        var e = new Editor(Markdown.Read(source));
        Eq(Markdown.Write(e.Doc), source, "바꾸지 않은 표의 원문 보존");
        Eq(e.Doc.PlainText, "표\nA\tB\n1\t2\n굵게\t표시\n끝", "파이프와 정렬 기호 제외");
        e.Move(e.Doc.Start(4) + 1);
        e.Insert("3");
        Eq(Markdown.Write(e.Doc), source.Replace("1|2", "| 1 | 23 |"), "편집한 행만 다시 쓰기");
        e.Undo();
        e.AlignColumn(ColumnAlignment.Center);
        Eq(Markdown.Write(e.Doc), source.Replace(" :--| --: ", "| :--- | :---: |"), "정렬 구분선만 다시 쓰기");
        RoundTrip(e.Doc);
        foreach (string plain in new[] { "a | b\n---", "a | b\n--- | 글자", "a | b\n--- | --- | ---",
            "```\n| a |\n| --- |\n```", "    | a |\n    |---|" })
            Eq(Markdown.Read(plain).Blocks.Any(b => b.Cell != null), false, "본문과 코드 오인식 방지");

        foreach (string next in new[] { "<div>본문</div>", "[^x]: 각주", "<!-- 설명 -->", "<script>text</script>" })
        {
            string raw = Sample + "\n" + next;
            var boundary = Markdown.Read(raw);
            Eq(TableRange.At(boundary, 0).End, 9, $"표 뒤의 별도 블록 {next}");
            Eq(Markdown.Write(boundary), raw, "표 밖 원문 보존");
        }
        foreach (string next in new[] { "<span>본문</span>", "본문", "a | b" })
            Eq(TableRange.At(Markdown.Read(Sample + "\n" + next), 0).End, 12, "표에 이어지는 일반 행");

        var exit = new Editor(Markdown.Read(Sample));
        exit.Move(exit.Doc.Start(4));
        exit.Enter(after: true, lineBreak: true);
        Eq(exit.Row, 9, "Ctrl+Shift+Enter는 표 전체를 벗어남");
        exit.Insert("본문");
        RoundTrip(exit.Doc);

        var spaces = new Editor(Markdown.Read("| a | b |\n| --- | --- |\n| x | y |"));
        spaces.Move(spaces.Doc.Start(2));
        spaces.Insert("\t \t", false);
        spaces.Move(spaces.Doc.Start(3) - 1);
        spaces.Insert("&#9;\t\t ", false);
        RoundTrip(spaces.Doc);
        spaces.Move(spaces.Doc.Text.Length);
        spaces.Insert("\\\t ", false);
        RoundTrip(spaces.Doc);
        var ragged = new Editor(Markdown.Read("장소|거리\n---|---:\n제주\n서울|14|원문"));
        Eq(ragged.Doc.PlainText, "장소\t거리\n제주\t\n서울\t14", "부족한 셀은 채우고 넘치는 필드는 표시하지 않음");
        ragged.Move(ragged.Doc.Text.Length);
        ragged.Insert("0");
        Eq(Markdown.Write(ragged.Doc), "장소|거리\n---|---:\n제주\n| 서울 | 140 | 원문 |", "초과 필드 원문 보존");
        RoundTrip(ragged.Doc);
        ragged.Move(0);
        ragged.ChangeTable(TableAction.DeleteRow);
        RoundTrip(ragged.Doc);
        var one = Markdown.Read("제목\n|---|\n값");
        Eq(one.Blocks[0].Cell?.Header, true, "바깥 파이프 없는 한 열짜리 표");
        RoundTrip(one);

        var cell = new Editor(Markdown.Read("| 머리 |\n|---|\n| `a\\|b` **강조** [링크](https://example.org) |"));
        cell.Move(cell.Doc.Start(1));
        Eq(cell.Current.Text, "a|b 강조 링크", "코드 안의 파이프");
        cell.Insert(" | ", false);
        cell.Enter(lineBreak: true);
        cell.InsertImages([new DocumentImage("바다", "assets/sea.png")]);
        Eq(cell.Doc.Blocks.Count, 2, "한 셀 안에서 줄바꿈과 이미지 삽입");
        Eq(Markdown.Write(cell.Doc).Contains("<br>![바다](assets/sea.png)"), true, "셀 내 강제 줄바꿈과 인라인 이미지");
        RoundTrip(cell.Doc);
        cell.Select(cell.Doc.Start(1), cell.Doc.Text.Length);
        cell.Compose("ㅎ", 1, 1);
        cell.Compose("한", 1, 1);
        cell.Insert("한");
        Eq(cell.Current.Text, "한", "조합으로 셀 내용 교체");
        cell.Undo();
        Eq(cell.Current.Content.HasImages, true, "실행 취소 한 번에 조합 전 셀 복원");

        var styled = new Editor(Markdown.Read(Sample));
        styled.Select(styled.Doc.Start(3), styled.Doc.Start(3) + 2);
        styled.Toggle(Mark.Bold);
        styled.SetLink("https://example.com/place");
        Eq(Markdown.Write(styled.Doc).Contains("[**제주**](https://example.com/place)"), true, "선택한 셀 내용에 링크와 굵게");
        styled.ReplaceMatches(new SearchResults(styled.Doc, "제주"), "부산");
        Eq(styled.Doc.Blocks[3].Content.Styles[0], new Ink(Mark.Bold, "https://example.com/place"), "셀 안의 바꾸기와 서식 보존");
        RoundTrip(styled.Doc);
        var parent = new Editor(Markdown.Read("- 부모\n  - 자식"));
        parent.Move(2);
        parent.InsertTable(2, 2);
        Eq(parent.Row, 2, "자식 항목이 있는 목록 뒤에 표 삽입");
        RoundTrip(parent.Doc);
        var edit = new Editor(Markdown.Read("앞뒤"));
        edit.Move(1);
        edit.InsertTable(3, 2);
        Eq(edit.Caret, 2, "표를 삽입하고 첫 머리글에 캐럿");
        Eq(Markdown.Write(edit.Doc), "앞\n\n|  |  |\n| --- | --- |\n|  |  |\n|  |  |\n\n뒤", "문단 중간에 표 삽입");
        RoundTrip(edit.Doc);
        edit.Undo();
        Eq(edit.Doc.Text, "앞뒤", "삽입 취소");
        edit.Redo();
        edit.Insert("**제목**");
        edit.TabCell(false);
        edit.Insert("열2");
        edit.Enter();
        Eq(edit.Row, 4, "Enter로 같은 열의 다음 행");
        edit.Delete(true);
        Eq(edit.Current.Cell?.Column, 1, "빈 셀 Backspace로 앞 셀과 합쳐지지 않음");
        edit.TabCell(true);
        Eq(edit.Row, 3, "이전 셀");
        edit.Move(edit.Doc.Start(6));
        edit.TabCell(false);
        Eq(edit.Row, 7, "마지막 셀에서 Tab으로 다음 행 추가");
        Eq(edit.Current.Cell?.Column, 0, "새 행의 첫 셀로 이동");
        edit.Enter();
        Eq(edit.Current.Text, "뒤", "마지막 행에서 다음 본문으로");
        RoundTrip(edit.Doc);

        foreach (var operation in Enum.GetValues<TableAction>())
        {
            var op = new Editor(Markdown.Read(Sample));
            op.Move(op.Doc.Start(4));
            op.ChangeTable(operation);
            RoundTrip(op.Doc);
            op.Undo();
            Eq(Markdown.Write(op.Doc), Sample, $"{operation} 실행 취소");
            Eq(op.Row, 4, "구조 편집 전 위치 복구");
        }
        var table = new Editor(Markdown.Read(Sample));
        table.ChangeTable(TableAction.DeleteRow);
        Eq(table.Doc.Blocks[0].Text, "제주", "머리글 삭제 시 첫 데이터 행 승격");
        Eq(table.Doc.Blocks[2].Cell?.Alignment, ColumnAlignment.Right, "승격 후 정렬 보존");
        RoundTrip(table.Doc);
        table.ChangeTable(TableAction.ColumnLeft);
        Eq(TableRange.At(table.Doc, 0).Columns, 4, "전체 행에 열 추가");
        RoundTrip(table.Doc);
        table.ChangeTable(TableAction.DeleteColumn);
        RoundTrip(table.Doc);

        var copy = new Editor(Markdown.Read("앞\n\n" + Sample + "\n\n뒤"));
        copy.Select(copy.Doc.Start(1), copy.Doc.Start(10) - 1);
        Eq(copy.CopySelection().PlainText, "장소\t날짜\t거리\n제주\t토\t12\n서울\t일\t8", "표는 평문에 탭으로 구분");
        var pasted = new Editor(Markdown.Read("가나"));
        pasted.Move(1);
        pasted.Paste(copy.CopySelection());
        Eq(Markdown.Write(pasted.Doc), "가\n\n" + Sample + "\n\n나", "표 전체 붙여넣기");
        RoundTrip(pasted.Doc);
        var entire = new Editor(Markdown.Read(Sample));
        entire.Select(0, entire.Doc.Text.Length);
        entire.Paste(entire.CopySelection());
        Eq(Markdown.Write(entire.Doc), Sample, "표 전체를 선택하고 다시 붙여넣어도 구조 보존");
        RoundTrip(entire.Doc);
        copy.Select(copy.Doc.Start(4) + 1, copy.Doc.Start(6) + 1);
        Eq(copy.SelectedText, "주\t토\t1", "여러 셀의 일부를 선택해 복사");
        copy.Insert("X");
        Eq(copy.Doc.Blocks[4].Text, "제X", "시작 셀에 입력");
        Eq(copy.Doc.Blocks[5].Text, "", "중간 셀만 비움");
        Eq(copy.Doc.Blocks[6].Text, "2", "끝 셀 나머지 보존");
        RoundTrip(copy.Doc);
        copy.Undo();
        copy.Select(0, copy.Doc.Start(2) + 1);
        copy.Insert("한");
        RoundTrip(copy.Doc);
        copy.Undo();
        copy.Select(copy.Doc.Start(8), copy.Doc.Text.Length);
        copy.Delete(false);
        RoundTrip(copy.Doc);
        copy.Undo();
        copy.Select(0, copy.Doc.Text.Length);
        copy.Insert("전부");
        Eq(Markdown.Write(copy.Doc), "전부", "본문에서 표를 가로지르는 선택 교체");
    }

    public static void Window(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var window = new MainWindow();
        var model = window.Model;
        model.Dialogs = new TestDialogs();
        var surface = window.Surface;
        window.Show();
        void Pump() => Dispatcher.UIThread.RunJobs();
        void Key(PhysicalKey key, RawInputModifiers mods = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, mods);
            window.KeyReleaseQwerty(key, mods);
            Pump();
        }
        void Click(Control target, Point? local = null)
        {
            var top = TopLevel.GetTopLevel(target)!;
            var point = target.TranslatePoint(local ?? new Rect(target.Bounds.Size).Center, top)!.Value;
            top.MouseMove(point);
            top.MouseDown(point, MouseButton.Left);
            top.MouseUp(point, MouseButton.Left);
            Pump();
        }
        try
        {
            Pump();
            model.New();
            Pump();
            Click(window.TableButton);
            Eq(window.TablePopup.IsOpen, true, "표 크기 선택창");
            Click(window.TablePanel.Sizes.Children[18]);
            var e = model.Editor;
            Eq(e.Doc.Blocks.Count, 9, "크기 선택으로 3행 3열 삽입");
            Eq(surface.IsFocused, true, "삽입 후 본문으로 포커스 복귀");
            Key(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Shift);
            Eq(e.Row, 9, "실제 키 입력으로 표 아래 이동");
            Eq(TableRange.At(e.Doc, 0).Rows, 3, "표의 모든 행 유지");
            e.Undo();
            window.KeyTextInput("제목");
            Key(PhysicalKey.Tab);
            window.KeyTextInput("분류");
            Key(PhysicalKey.Tab, RawInputModifiers.Shift);
            Eq(e.Row, 0, "Shift+Tab으로 첫 셀");
            Key(PhysicalKey.ArrowDown);
            Eq(e.Row, 3, "아래쪽으로 같은 열 이동");
            Key(PhysicalKey.ArrowRight);
            Eq(e.Row, 4, "빈 셀 사이 오른쪽 이동");
            var request = new TextInputMethodClientRequestedEventArgs { RoutedEvent = InputElement.TextInputMethodClientRequestedEvent };
            surface.RaiseEvent(request);
            var ime = request.Client!;
            ime.SetPreeditText("ㅎ", 1);
            ime.SetPreeditText("한", 1);
            window.KeyTextInput("한");
            window.KeyTextInput("1");
            Eq(e.Current.Text, "한1", "셀에서 조합 후 숫자");
            Key(PhysicalKey.ArrowUp);
            Eq(e.Row, 1, "위쪽으로 같은 열 이동");
            var before = surface.GetTextBounds(e.Doc.Start(4), 1);
            Click(surface, before.Center);
            Eq(e.Row, 4, "마우스로 두 번째 열의 셀 선택");
            Click(window.TableButton);
            Click(window.TablePanel.CenterColumn);
            Eq(e.CurrentAlignment, ColumnAlignment.Center, "도구 모음에서 가운데 정렬");
            var centered = surface.GetTextBounds(e.Doc.Start(4), 1);
            Eq(centered.X > before.X + 20, true, "정렬된 화면 위치");
            Click(surface, centered.Center);
            Eq(e.Row, 4, "정렬 후 클릭 위치");
            var last = surface.GetTextBounds(e.Doc.Start(4) + 1, 1);
            Click(surface, new Point(last.Right - 1, last.Center.Y));
            Eq(e.Caret, e.Doc.Start(4) + 2, "가운데 정렬 후 글자 끝 클릭");
            e.AlignColumn(ColumnAlignment.Right);
            var aligned = surface.GetTextBounds(e.Doc.Start(4), 1);
            Click(surface, new Point(aligned.Left + 1, aligned.Center.Y));
            Eq(e.Caret, e.Doc.Start(4), "오른쪽 정렬 후 글자 시작 클릭");
            Eq(Math.Abs(surface.GetCaretRect().Left - aligned.Left) < 1, true, "정렬 후 캐럿 사각형");
            e.AlignColumn(ColumnAlignment.Center);
            Click(window.TableButton);
            Click(window.TablePanel.AddRight);
            Eq(TableRange.At(e.Doc, e.Row).Columns, 4, "오른쪽에 열 추가");
            Click(window.TableButton);
            Click(window.TablePanel.AddBelow);
            Eq(TableRange.At(e.Doc, e.Row).Rows, 4, "아래에 행 추가");
            window.KeyTextInput("아주 긴 문장을 여러 번 적어서 자동으로 줄을 바꿉니다.");
            int here = e.Row;
            double bottom = surface.GetCaretRect().Bottom;
            var other = surface.GetTextBounds(e.Doc.Start(here + 4));
            Eq(other.Top > bottom, true, "가장 높은 셀 아래에 다음 행 배치");
            RoundTrip(e.Doc);

            var files = (TestDialogs)model.Dialogs;
            files.NextOpen = new MemoryFile("인용 안 표.md", Containers.Sample);
            model.Open();
            Pump();
            e = model.Editor;
            e.Move(e.Doc.Start(3));
            Pump();
            Eq(model.InTable && model.Quote && model.Bullet, true, "표·인용·목록 상태를 동시에 표시");
            Eq(window.QuoteButton.IsEnabled, true, "표 전체에 인용 명령 사용 가능");
            var heading = surface.GetTextBounds(e.Doc.Start(3), 1);
            var data = surface.GetTextBounds(e.Doc.Start(5), 1);
            Eq(data.Top > heading.Top, true, "인용 안 표의 행 위치");
            Click(surface, data.Center);
            Eq(e.Row, 5, "인용과 글머리 여백을 반영한 셀 클릭");
            Key(PhysicalKey.ArrowUp);
            Eq(e.Row, 3, "같은 열 머리글로 이동");
            Key(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Shift);
            Eq(Containers.Shape(e.Current), "Q/L/I", "셀을 벗어나도 바깥 항목 유지");
            e.Undo();
            Eq(Markdown.Write(e.Doc), Containers.Sample, "표 아래 문단 삽입 취소");
            files.NextOpen = new MemoryFile("표.md", "앞\n\n" + Sample + "\n\n뒤");
            model.Open();
            Pump();
            e = model.Editor;
            var first = surface.GetTextBounds(0, 1);
            var final = surface.GetTextBounds(e.Doc.Text.Length - 1, 1);
            var a = surface.TranslatePoint(new Point(first.Left + 1, first.Center.Y), window)!.Value;
            var b = surface.TranslatePoint(new Point(final.Right - 1, final.Center.Y), window)!.Value;
            window.MouseMove(a);
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(b, RawInputModifiers.LeftMouseButton);
            window.MouseUp(b, MouseButton.Left);
            Pump();
            Eq(e.SelectedText, e.Doc.PlainText, "본문에서 표를 지나 뒷문단까지 드래그");
            var fragment = e.CopySelection();
            Eq(Markdown.Write(fragment), "앞\n\n" + Sample + "\n\n뒤", "표를 포함한 전체 복사");
            window.KeyTextInput("교체");
            Eq(e.Doc.Text, "교체", "표를 가로지르는 선택 입력");
            e.Undo();
            Eq(Markdown.Write(e.Doc), Markdown.Write(fragment), "선택 교체 실행 취소로 표 복원");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow).Surface.Focus();
        }
    }
}
