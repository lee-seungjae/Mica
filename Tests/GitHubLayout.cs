using Mica;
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
        window.Resize(original);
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
        window.Resize(original);
    }
}
