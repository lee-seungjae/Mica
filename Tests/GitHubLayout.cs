using Oonmo;
using static Checks;

static class GitHubLayout
{
    private static void Near(float actual, float expected, string name) =>
        Eq(Math.Abs(actual - expected) < 0.05f, true, $"{name} (기대 {expected}, 실제 {actual})");

    internal static void Document(MainWindow window, Action<string> open)
    {
        var view = window.Surface;
        float original = window.Native.ClientSize.Width;
        open("# Title\n\nFirst  \nSecond\n\n## Heading\n\n> Quote\n\n- one\n- two\n\n```\ntext\n```");
        Rect Box(int i) => view.GetBlockBounds(i);
        foreach (var (width, margin, content) in new[] { (560, 32, 496), (1040, 32, 976), (1440, 214, 1012) })
        {
            window.Resize(width);
            Near(Box(0).Left, margin, "문서 가운데 정렬");
            Near(Box(0).Width, content, "문서 폭과 좌우 여백");
            Near(Box(0).Top, 32, "문서 상단 여백");
            Near(Box(0).Height, 50.6f, "제목 1과 아래 구분선");
            Near(Box(1).Top - Box(0).Bottom, 16, "제목 다음 문단 간격");
            Near(Box(1).Height, 48, "문단 내 강제 개행");
            Near(Box(2).Top - Box(1).Bottom, 24, "문단과 제목 사이 여백 합치기");
            Near(Box(2).Height, 38.2f, "제목 2와 아래 구분선");
            Near(Box(3).Left, margin + 20, "인용선과 왼쪽 여백");
            Near(Box(4).Left, margin + 32, "글머리 들여쓰기");
            Near(Box(5).Top - Box(4).Bottom, 4, "형제 항목 간격");
            Near(Box(6).Top - Box(5).Bottom, 16, "목록 다음 코드 블록 간격");
            Near(Box(6).Height, 51.72f, "코드 블록의 줄 높이와 안쪽 여백");
        }

        const string mixed = "한글 ABC def 123";
        window.Resize(1040);
        open($"ABC def 123\n\n한글 본문\n\n{mixed}\n\n> 인용 문단\n\n" +
            string.Join("  \n", Enumerable.Repeat(mixed, 100)));
        void CheckLineHeight(int index, string name, int lines = 1)
        {
            float height = Box(index).Height / lines;
            Eq(Math.Abs(height - 24) < 1, true, $"{name} 줄 높이 (기대 24px, 실제 {height}px)");
        }
        CheckLineHeight(0, "영문과 숫자");
        CheckLineHeight(1, "한글 본문");
        CheckLineHeight(2, "한글과 영문 혼합");
        CheckLineHeight(3, "한글 인용문");
        CheckLineHeight(4, "혼합 문장 100줄 평균", 100);
        window.Resize(original);
    }

    internal static void Resize(MainWindow window, Action<string> open)
    {
        var view = window.Surface;
        var original = window.Native.ClientSize;
        window.Resize(1440);
        string paragraph = new('한', 130);
        open(string.Join("\n\n", Enumerable.Repeat(paragraph, 30)));
        var editor = view.Editor;
        int end = editor.Doc.Text.Length;
        editor.Select(end - 3, end);
        var before = view.GetCaretRect();
        window.Resize(560);
        Near(view.GetCaretRect().Top, before.Top, "창 폭을 줄여도 선택 끝의 캐럿 위치 유지");
        Eq((editor.Anchor, editor.Caret), (end - 3, end), "줄바꿈은 문서 선택에 영향 없음");
        window.Native.SetClientSize(new(560, 480));
        PumpUi();
        var caret = view.GetCaretRect();
        Eq(caret.Top >= 0 && caret.Bottom <= view.Bounds.Height, true, "창 높이를 줄여도 캐럿 노출");
        Near(window.Ime.Client!.GetCaretRect().Top, view.Bounds.Top + caret.Top, "입력기에 새 캐럿 위치 전달");
        window.Native.SetClientSize(original);
        PumpUi();

        // 캐럿을 둔 곳에서 벗어나 긴 셀을 읽는 중에는 해당 셀의 화면 첫 줄을 따라간다.
        string cell = string.Concat(Enumerable.Repeat("일이삼사 오육칠팔 아홉 열", 250));
        window.Resize(1440);
        open($"첫 문단\n\n| A | B |\n| --- | --- |\n| 셀 | {cell} |\n\n끝");
        int at = view.Editor.Doc.Start(4) + cell.Length / 4;
        Rect Word() => view.GetTextBounds(at, 1);
        view.ScrollOffset = Word().Top - 8;
        foreach (int width in new[] { 1040, 768, 560 })
        {
            window.Resize(width);
            Eq(Word().Bottom > 0 && Word().Top < view.Bounds.Height, true, "표에서 읽던 글자가 화면에 남음");
            Eq(view.GetCaretRect().Bottom < 0, true, "문서 처음의 캐럿으로 돌아가지 않음");
        }
        window.Resize(1440);
        Near(Word().Top, 8, "창을 다시 넓히면 읽던 줄의 높이가 복원됨");
        window.Resize(original.Width);
    }

    internal static void Table(MainWindow window, Action<string> open, Action<PhysicalKey, KeyModifiers> key)
    {
        var view = window.Surface;
        float original = window.Native.ClientSize.Width;
        Rect Cell(int i) => view.GetBlockBounds(i);
        Rect Text(int i) => view.GetTextBounds(view.Editor.Doc.Start(i), 1);
        window.Resize(1040);
        open("0123456789ABCDEF\n\n| I | Note | # |\n| --- | --- | ---: |\n| 1 | 긴 설명이 있는 셀입니다 | 123 |\n| 2 | x | 7 |\n\n뒤");
        Eq(Cell(2).Width > Cell(1).Width * 2 && Cell(3).Right < 540, true, "짧은 표는 열별 내용 폭에 맞춤");
        Near(Cell(1).Left, 32.5f, "표 바깥 테두리");
        Near(Cell(1).Height, 37, "한 줄짜리 머리글 높이");
        Near(Cell(1).Right, Cell(2).Left, "테두리 공유");
        Near(Cell(2).Width, Cell(5).Width, "행마다 동일한 열 너비");
        Near(Text(1).Center.X, Cell(1).Center.X, "기본 머리글 가운데 정렬");
        Near(Text(8).Left, Cell(8).Left + 13.5f, "기본 본문 왼쪽 정렬");
        Near(Text(9).Right, Cell(9).Right - 13.5f, "오른쪽 정렬");
        var e = view.Editor;
        e.Move(12);
        Eq(view.GetCaretRect().X > Cell(1).Right + Cell(1).Width && view.GetCaretRect().X < Cell(2).Right,
            true, "첫 열 폭 두 배보다 오른쪽에서 두 번째 열 진입");
        key(PhysicalKey.ArrowDown, KeyModifiers.None);
        Eq(e.Row, 2, "표 밖에서 실제 열 경계에 맞춰 아래로 이동");
        key(PhysicalKey.ArrowDown, KeyModifiers.None);
        Eq(e.Row, 5, "같은 열 아래로 이동");
        var oldWidth = Cell(2).Width;
        e.Move(e.Doc.Start(5));
        e.Insert(string.Concat(Enumerable.Repeat("more words ", 15)));
        Eq(Cell(2).Width > oldWidth, true, "입력 직후 가장 긴 셀을 반영");
        window.Resize(560);
        Near(Cell(3).Right, 527.5f, "좁은 창 가용 너비까지 축소");
        Eq(Cell(4).Height > Cell(1).Height, true, "긴 내용이 다음 줄까지 차지");
        Near(Text(4).Center.Y, Cell(4).Center.Y, "여러 줄 옆 짧은 글자 세로 가운데 배치");
        Eq(Cell(7).Top >= Cell(5).Bottom - 0.01f, true, "다음 행과 겹치지 않음");
        window.Resize(1040);
        e.Undo();
        Near(Cell(2).Width, oldWidth, "실행 취소로 원래 열 너비 복구");

        window.Resize(560);
        open("| A | B | C |\n| :--- | --- | --- |\n| " + new string('m', 30) + " | " +
            new string('n', 40) + " | " + new string('o', 50) + " |");
        Near(Text(0).Left, Cell(0).Left + 13.5f, "명시적으로 왼쪽 정렬한 머리글");
        e = view.Editor;
        e.Move(e.Doc.Start(5));
        Eq(view.GetCaretRect().X is > 32 and < 528, true, "표가 넘쳐도 마지막 열 캐럿 표시");
        e.Move(0);
        Near(Cell(0).Left, 32.5f, "첫 열 복귀 시 가로 위치 원상 복구");
        WideCells(window, open, key);
        window.Resize(original);
    }

    private static void WideCells(MainWindow window, Action<string> open, Action<PhysicalKey, KeyModifiers> key)
    {
        var view = window.Surface;
        const string segment = "abcdefghijklmnopqrstuvwxyz0123456789";
        const string url = "https://example.org/" + segment + segment + segment;
        const string single = "| 주소 |\n| --- |\n| " + url + " |";
        const string pair = "| 주소 | 설명 |\n| --- | --- |\n| " + url + " | 내용 |";
        bool Visible() => view.GetCaretRect() is { Left: >= 32, Right: <= 528 };
        Point At(int at) => ToWindow(view, view.GetTextBounds(at).Center);

        foreach (string raw in new[] { single, pair })
        {
            open(raw);
            var editor = view.Editor;
            int row = raw == single ? 1 : 2;
            int start = editor.Doc.Start(row), end = start + url.Length;
            editor.Move(start);
            Eq(view.GetBlockBounds(row).Width > 496 && view.TableThumb(0) != null, true, "긴 주소 한 셀만으로도 가로 스크롤");
            Near(At(start).Y, At(end).Y, "주소의 슬래시나 경로 중간에서 줄을 바꾸지 않음");
            editor.Move(end - 1);
            key(PhysicalKey.ArrowRight, KeyModifiers.None);
            Eq((editor.Caret, Visible()), (end, true), "넓은 셀 끝의 캐럿을 따라 오른쪽으로 이동");
            editor.Move(start + 1);
            key(PhysicalKey.ArrowLeft, KeyModifiers.None);
            Eq((editor.Caret, Visible()), (start, true), "넓은 셀 시작의 캐럿을 따라 왼쪽으로 이동");
            if (raw == pair)
            {
                key(PhysicalKey.Tab, KeyModifiers.None);
                Eq((editor.Row, Visible()), (3, true), "넓은 셀 다음 열도 화면에 표시");
            }
        }

        string document = "본문\n\n" + single + "\n\n" + pair;
        open(document);
        var e = view.Editor;
        int first = e.Doc.Start(2);
        float other = view.GetBlockBounds(5).Left;
        window.Wheel(At(first + 1), 0, 85);
        Eq(view.GetBlockBounds(2).Left < 0, true, "첫 번째 표만 가로 이동");
        Near(view.GetBlockBounds(5).Left, other, "다른 표의 가로 위치 유지");
        Near(view.GetBlockBounds(0).Width, 496, "본문 폭 유지");
        var from = At(first + 12);
        var to = At(first + 38);
        window.MouseDown(from);
        window.MouseMove(to);
        window.MouseUp(to);
        Eq(e.SelectedText, url[12..38], "가로 이동한 셀에서 슬래시를 가로질러 드래그");
        key(PhysicalKey.KeyC, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);
        Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), url[12..38], "표시한 범위와 복사한 주소 일치");
        window.Resize(900);
        window.Resize(560);
        Eq((Markdown.Write(e.Doc), e.CanUndo, window.Model.Dirty), (document, false, false), "표 이동과 창 크기 변경은 원문과 편집 기록을 유지");

        foreach (var text in new[]
        {
            new string('x', 128), $"<{url}>", $"[{url}](https://example.net)",
            $"[https://example.org/**{segment}{segment}{segment}**](https://example.net)"
        })
        {
            open(single.Replace(url, text));
            Eq(view.GetBlockBounds(1).Width > 496 && view.TableThumb(0) != null, true, "표시 문자열의 최소 폭 보존");
            Near(At(view.Editor.Doc.Start(1)).Y, At(view.Length).Y, "서식이나 링크 종류와 무관하게 표시 문자열을 한 줄로 유지");
        }
        foreach (var text in new[] { $"[제주]({url})", string.Concat(Enumerable.Repeat("일반 문장 ", 30)),
            string.Join("-", Enumerable.Repeat(segment[..8], 16)) })
        {
            open(single.Replace(url, text));
            Eq(view.GetBlockBounds(1).Width <= 496 && view.TableThumb(0) == null, true, "짧은 표시 글자와 줄바꿈 가능한 문장은 본문 폭 안에 배치");
        }
    }
}
