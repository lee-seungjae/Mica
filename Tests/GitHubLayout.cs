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
}
