using Oonmo;
using static Checks;

internal static class CodeCopy
{
    internal static void Window(MainWindow window, Action<string> open)
    {
        var surface = window.Surface;
        var model = window.Model;
        var clipboard = (HeadlessClipboard)window.Clipboard;
        string? Text() => clipboard.GetTextAsync().GetAwaiter().GetResult();
        Point Button(int index)
        {
            var box = surface.GetBlockBounds(index);
            return ToWindow(surface, new Point(box.Right - 24, box.Top + 24));
        }
        void Click(int index)
        {
            var point = Button(index);
            window.MouseMove(point);
            window.MouseDown(point);
            window.MouseUp(point);
            WaitForUi(() => !model.Busy);
        }
        bool Checked(int index)
        {
            using var frame = window.Capture();
            var center = Button(index);
            float scale = (float)window.Native.RenderScale;
            for (int y = (int)((center.Y - 8) * scale); y < (center.Y + 8) * scale; y++)
                for (int x = (int)((center.X - 8) * scale); x < (center.X + 8) * scale; x++)
                    if (frame.GetPixel(x, y) is { R: < 0.2f, G: > 0.4f }) return true;
            return false;
        }

        open("  ```py\r\n  print(1)\r\n  if ok:\r\n      print(2)\r\n  ```\r\n\r\n```a\\+b\n본문 \\+ &ouml;\n```");
        Eq(model.Editor.Doc.Blocks[1].Language, "a+b", "파일을 열 때 언어 이름의 이스케이프 해석");
        Click(0);
        Eq(Text(), "print(1)\nif ok:\n    print(2)", "코드 복사 시 펜스의 들여쓰기만 제거");
        Click(1);
        Eq(Text(), @"본문 \+ &ouml;", "언어 이름과 달리 코드 본문의 기호는 그대로 복사");

        const string yaml = """
            ---
            title: 제주의 초여름
            author: 김하늘
            date: 2026-06-01
            tags: [제주, 여행, 산책]
            draft: true
            ---
            """;
        open($"```yaml\n{yaml}\n```\n\n중간\n\n> - ~~~cs\n>   int n = 1;\n>   \tprint(n);\n>   \n>     // 끝  \n>   ~~~");
        var editor = surface.Editor;
        int start = editor.Doc.Start(1);
        editor.Select(start + 2, start);
        window.MouseMove(Button(0));
        Eq(surface.Cursor, "pointer", "코드 복사 버튼에 손 모양 포인터 표시");
        Click(0);
        Eq(Text(), yaml.ReplaceLineEndings("\n"), "YAML의 양쪽 구분선을 포함한 일곱 줄만 복사");
        Eq((editor.Anchor, editor.Caret, model.Dirty, model.CanUndo), (start + 2, start, false, false),
            "코드 복사 후 역방향 선택과 저장 상태, 실행 취소 기록 유지");
        Eq(Checked(0), true, "복사 성공한 블록에 체크 표시");

        window.MouseDown(Button(0));
        window.MouseMove(Button(2));
        window.MouseUp(Button(2));
        Eq(Text(), yaml.ReplaceLineEndings("\n"), "다른 블록의 버튼에서 놓으면 복사 취소");
        Click(2);
        const string nested = "int n = 1;\n\tprint(n);\n\n  // 끝  ";
        Eq(Text(), nested, "인용과 목록 기호만 빼고 탭, 빈 줄, 코드 앞뒤 공백 유지");
        Eq((Checked(0), Checked(2)), (false, true), "마지막으로 복사한 블록만 성공 표시");
        clipboard.DenyAccess = true;
        try
        {
            Click(2);
            Eq((model.Message.Contains("클립보드"), Checked(2)), (true, false), "클립보드 쓰기 실패 시 오류만 표시");
        }
        finally { clipboard.DenyAccess = false; }

        editor.Move(editor.Doc.Text.Length);
        window.TextInput("추가");
        window.Ime.Compose("한", 1);
        Click(2);
        Eq((Text(), editor.Composition == null, model.Dirty), (nested + "추가한", true, true),
            "저장 전 편집과 확정한 한글 조합을 포함한 최신 코드 복사");
        window.TextInput("1");
        Eq(editor.Current.Text, nested + "추가한1", "조합 중 복사 후 이어서 입력");
        model.Undo();
        Eq(editor.Current.Text, nested + "추가한", "복사 후 입력을 한 번에 실행 취소");

        open("**abc**\n\n```\nabc\n```");
        model.Editor.Select(0, 3);
        model.Copy(false);
        WaitForUi(() => !model.Busy);
        Click(1);
        open("");
        model.Paste(false);
        WaitForUi(() => !model.Busy);
        Eq(Markdown.Write(model.Editor.Doc), "abc", "이전 복사본과 같은 글자라도 코드에 굵은 서식을 붙이지 않음");

        float width = window.Native.ClientSize.Width;
        window.Resize(560);
        string longLine = new('m', 160);
        open($"```\n{longLine}\n```");
        Eq(surface.GetBlockBounds(0).Height > 70, true, "좁은 창에서 긴 코드 줄바꿈");
        float limit = surface.GetBlockBounds(0).Right - 40;
        Eq(Enumerable.Range(0, longLine.Length).All(i => surface.GetTextBounds(i, 1).Right < limit),
            true, "코드가 버튼 자리까지 침범하지 않음");
        using (var image = SampleImage(surface, 16, 16)) clipboard.SetImageAsync(image).GetAwaiter().GetResult();
        Click(0);
        Eq(Text(), longLine, "화면의 자동 줄바꿈은 복사하지 않음");
        using (var image = clipboard.GetImageAsync().GetAwaiter().GetResult())
            Eq(image == null, true, "코드 복사 후 이전 그림이 클립보드에 남지 않음");
        model.SetSourceMode(true);
        PumpUi();
        window.MouseMove(Button(0));
        Eq(surface.Cursor, "text", "소스 모드에 코드 복사 버튼 없음");
        model.SetSourceMode(false);
        window.Resize(width);

        open(string.Concat(Enumerable.Repeat("앞 문단\n\n", 40)) + "```\n스크롤 뒤\n```");
        surface.ScrollOffset = surface.GetBlockBounds(40).Top - 32;
        float offset = surface.ScrollOffset;
        Click(40);
        Eq((Text(), surface.ScrollOffset, model.Editor.Caret), ("스크롤 뒤", offset, 0),
            "스크롤 뒤 보이는 버튼에서 복사해도 화면 밖 캐럿으로 되돌아가지 않음");
    }
}
