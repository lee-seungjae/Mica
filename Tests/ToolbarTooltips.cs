using Oonmo;
using static Checks;

internal static class ToolbarTooltips
{
    internal static void Window(MainWindow window)
    {
        var root = window.Host.Root;
        var clock = new ManualUIClock();
        var original = root.Clock;
        float width = window.Native.ClientSize.Width;
        void Move(string id) => window.MouseMove(Center(window.Get(id)));
        void Advance(int milliseconds)
        {
            clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
            PumpUi();
        }
        void Hidden(string reason) => Eq(window.Visible("ToolbarTooltip"), false, reason);
        Element Tip() => window.Get("ToolbarTooltip");
        try
        {
            root.Clock = clock;
            window.Resize(560);
            window.Model.OpenLink("#없는-제목");
            string error = window.Get("StatusLabel").TextContent;
            Eq(error.Contains("제목을 찾을 수 없"), true, "상태 표시줄에 오류 표시");
            Move("BoldButton");
            Advance(250);
            Move("ItalicButton");
            Advance(299);
            Hidden("스쳐 지나간 버튼의 예약 취소와 새 버튼의 표시 지연");
            Advance(1);
            Eq(Tip().TextContent, "기울임   Ctrl+I", "300ms 뒤 마지막으로 가리킨 버튼의 툴팁 표시");
            Eq(window.Get("StatusLabel").TextContent, error, "오류 메시지 위에 도구 설명을 덮어쓰지 않음");
            Move("ParagraphButton");
            Hidden("다른 버튼으로 이동하는 즉시 이전 툴팁 숨김");
            Advance(300);
            Eq(Tip().TextContent, "문단 스타일", "단축키가 없는 버튼도 기능 안내");
            window.MouseMove(window.Surface.Bounds.Center);
            Hidden("버튼을 벗어나면 툴팁 숨김");

            foreach (string id in new[] { "UndoButton", "QuoteButton", "SaveButton", "SearchButton", "SourceMode" })
            {
                Move(id);
                Advance(300);
                var box = Tip().GetBoundingClientRect();
                var anchor = window.Get(id).GetBoundingClientRect();
                Eq(box.Left >= 7 && box.Right <= root.ViewportSize.Width - 7 && Math.Abs(box.Top - anchor.Bottom - 6) <= 1,
                    true, $"좁은 창에서 {id} 안내가 화면 안에 표시됨");
                float gap = anchor.Right + 6 + box.Width <= root.ViewportSize.Width - 8
                    ? box.Left - anchor.Right : anchor.Left - box.Right;
                Eq(Math.Abs(gap - 6) <= 1, true, $"{id} 오른쪽부터 배치하고 공간이 부족하면 왼쪽으로 전환");
            }
            Eq(Tip().TextContent, OperatingSystem.IsMacOS() ? "본문 · 소스 전환   ⌘+/" : "본문 · 소스 전환   Ctrl+/",
                "편집 모드 전환 단축키 안내");
            Move("BoldButton");
            Advance(300);
            var bold = Center(window.Get("BoldButton"));
            window.MouseDown(bold);
            Hidden("버튼을 누르는 즉시 툴팁 숨김");
            window.MouseUp(bold);
            Advance(500);
            Hidden("클릭 후 마우스를 움직이지 않으면 다시 표시하지 않음");
            Eq((window.Model.Bold, window.Surface.IsFocused), (true, true), "클릭으로 굵게 적용 후 편집 포커스 유지");
            window.Click("BoldButton");
            Move("NewButton");
            Advance(200);
            window.MouseMove(window.Surface.Bounds.Center);
            Advance(300);
            Hidden("버튼을 벗어나면 표시 대기도 취소");
        }
        finally
        {
            root.Clock = original;
            window.Resize(width);
        }
    }
}
