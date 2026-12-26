using System.Net;
using System.Text;
using Oonmo;
using static Checks;

static class ImageResizing
{
    public static void Model()
    {
        const string original = "![바다](assets/beach.jpg)";
        const string resized = """<img src="assets/beach.jpg" alt="바다" width="320">""";
        var editor = new Editor(Markdown.Read(original));
        editor.Select(0, 1);
        editor.EditImage(editor.SelectedImage! with { Width = 320 });
        Eq(Markdown.Write(editor.Doc), resized, "너비를 지정한 그림만 HTML로 저장");
        Eq(editor.CopySelection().PlainText, "바다", "복사한 평문에 태그가 섞이지 않음");
        Eq(editor.CopySelection().Blocks[0].Content.OnlyImage?.Width, 320, "내부 복사에서 너비 보존");
        editor.Undo();
        Eq(Markdown.Write(editor.Doc), original, "크기 조절 실행 취소로 원문 복구");
        editor.Redo();
        Eq(editor.SelectedImage?.Width, 320, "크기 조절 다시 실행");
        editor = new Editor(Markdown.Read(resized));
        editor.Select(0, 1);
        editor.EditImage(editor.SelectedImage! with { Width = null });
        Eq(Markdown.Write(editor.Doc), original, "원본 크기 복원 시 마크다운 사용");

        void CheckBreak(string input, string expected)
        {
            var e = new Editor(Markdown.Read(input));
            int at = e.Doc.Text.IndexOf('\uFFFC');
            e.Select(at, at + 1);
            e.EditImage(e.SelectedImage! with { Width = 320 });
            string saved = Markdown.Write(e.Doc);
            Eq(saved, expected, "크기를 바꾼 그림과 다음 줄의 GFM 경계");
            var reopened = Markdown.Read(saved);
            Eq(reopened.Blocks.Count, e.Doc.Blocks.Count, "그림 앞뒤 문단 수 유지");
            Eq(reopened.Text, e.Doc.Text, "그림 앞뒤 공백과 강제 개행 유지");
            Eq(reopened.Blocks.SelectMany(b => b.Content.Styles).SequenceEqual(
                e.Doc.Blocks.SelectMany(b => b.Content.Styles)), true, "다음 줄 서식과 그림 속성 유지");
            Eq(Markdown.Write(reopened), saved, "그림과 줄바꿈 반복 저장");
        }
        CheckBreak("앞  \r\n" + original, "앞  \r\n" + resized);
        CheckBreak("앞\n" + original + "\n뒤", "앞\n" + resized + "\n뒤");
        CheckBreak(original + "  \r\n**강조**", resized + "\\\r\n**강조**");
        CheckBreak(original + "\n**강조**", resized + " **강조**");
        CheckBreak("- " + original + "  \n  뒤", "- " + resized + "\\\n  뒤");
        CheckBreak("> " + original + "  \n> 뒤", "> " + resized + "\\\n> 뒤");
        CheckBreak(original + "\n## 다음", resized + "\n\n## 다음");
        CheckBreak(original + "\n- 다음", resized + "\n\n- 다음");
        CheckBreak("- " + original + "\n- 다음", "- " + resized + "\n- 다음");
        CheckBreak("[" + original + "](url)  \n뒤", "[" + resized + "](url)  \n뒤");

        const string html = "<IMG alt='사진 &amp; [설명] &quot;작은&quot; &lt;꽃&gt;' WIDTH = '210px' src=\"https://img.example.com/a(b)?x=1&amp;y=2\" title='A &quot;B&quot;' />";
        foreach (var format in new[] { "@", "앞@뒤", "# @", "- @", "> @", "**@**",
            "[@](https://example.org)", "| 그림 |\n| --- |\n| @ |", "그대로  \r\n@\r\n\r\n*   보존" })
        {
            string input = format.Replace("@", html);
            var doc = Markdown.Read(input);
            Eq(Markdown.Write(doc), input, "안 건드린 태그와 줄 끝 보존");
            int index = doc.Text.IndexOf('\uFFFC');
            var e = new Editor(doc);
            e.Select(index, index + 1);
            var image = e.SelectedImage!;
            Eq(image.Width, 210, "대문자, 속성 순서와 공백 허용");
            Eq(image.Alt, "사진 & [설명] \"작은\" <꽃>", "대체 텍스트의 엔티티 해석");
            Eq(image.Target, "https://img.example.com/a(b)?x=1&y=2", "웹 주소의 쿼리 보존");
            var changed = image with { Width = 128, Alt = "글자 ] * > | < & \"따옴표\"" };
            e.EditImage(changed);
            string written = Markdown.Write(e.Doc);
            Eq(written.Contains("title=\"A &quot;B&quot;\""), true, "제목 속성 인코딩");
            var reopened = Markdown.Read(written);
            Eq(reopened.Text, doc.Text, "저장하고 다시 열어도 태그와 바깥 서식 기호 숨김");
            var ink = reopened.Blocks.SelectMany(b => b.Content.Styles).Single(i => i.Image != null);
            Eq(ink.Image, changed, "대체 텍스트, 제목, 이미지 경로와 너비 복원");
            Eq(ink.Link, e.CurrentLink, "링크 대상 유지");
            if (format == "**@**") Eq(ink.Has(Mark.Bold), true, "이미지 바깥 서식 복원");
            if (format.StartsWith("그대로")) Eq(written.StartsWith("그대로  \r\n"), true, "편집한 줄만 다시 생성");
        }

        Eq(Markdown.Parse("<img width=123 src=a.png>").OnlyImage?.Width, 123, "따옴표 없는 HTML 속성");
        Eq(Markdown.Parse("<img src=a.png width=80/>").OnlyImage?.Width, 80, "닫는 슬래시와 너비 구분");
        foreach (string plain in new[] { "`" + resized + "`", "\\" + resized, "<img alt=\"누락\">", "<img src=\"미완성>" })
            Eq(Markdown.Parse(plain).HasImages, false, "코드와 이스케이프, 잘못된 태그 보존");
        var literal = new Editor(Markdown.Read(""));
        literal.Insert(resized, false);
        Eq(Markdown.Read(Markdown.Write(literal.Doc)).Text, resized, "평문으로 입력한 태그 유지");
        var multi = new Editor(Markdown.Read(original + original));
        multi.Select(1, 2);
        multi.EditImage(multi.SelectedImage! with { Width = 51 });
        Eq(Markdown.Write(multi.Doc), original + resized.Replace("320", "51"), "같은 파일도 두 번째만 변경");
    }

    private sealed class BadgeServer : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            Interlocked.Increment(ref Count);
            const string svg = """
                <svg xmlns="http://www.w3.org/2000/svg" width="100" height="20">
                  <rect width="100" height="20" fill="#fff"/>
                  <rect x="50" width=".25" height="20" fill="#000"/>
                  <rect x="25" width=".125" height="20" fill="#000"/>
                </svg>
                """;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Headers = { CacheControl = new() { NoStore = true } },
                Content = new StringContent(svg, Encoding.UTF8, "image/svg+xml")
            });
        }
    }

    private static void Pump(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            PumpUi();
            if (ready()) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(8));
        throw new TimeoutException("이미지 크기 조절 검사 시간 초과");
    }

    private static void Click(Element control)
    {
        var top = Owner(control);
        var point = Center(control);
        top.MouseMove(point);
        top.MouseDown(point);
        top.MouseUp(point);
        PumpUi();
    }

    public static void Window(DesktopApplicationLifetime lifetime)
    {
        var root = Directory.CreateTempSubdirectory("Oonmo-Resize-");
        var server = new BadgeServer();
        var window = new MainWindow(new RemoteImageSource(handler: server));
        var model = window.Model;
        var surface = window.Surface;
        var dialogs = new TestDialogs();
        model.Dialogs = dialogs;
        window.Show();
        void Draw() { PumpUi(); using (window.Capture()) { } }
        void Wait() => Pump(() => !model.Busy);
        Rect Box(int at = 0) => surface.GetTextBounds(at, 1);
        Point Position(Point point) => ToWindow(surface, point);
        void Open(string source)
        {
            dialogs.NextOpen = new("그림.md", source, Path.Combine(root.FullName, "그림.md"));
            model.LoadFixture();
            Wait();
            Draw();
        }
        Point Begin(int at = 0)
        {
            model.Editor.Select(at, at + 1);
            Draw();
            var grip = Position(Box(at).BottomRight);
            window.MouseMove(grip);
            window.MouseDown(grip);
            return grip;
        }
        void Drag(int at, double delta)
        {
            var end = Begin(at) + new Point((float)delta, 0);
            window.MouseMove(end);
            window.MouseUp(end);
            Draw();
        }
        ImageDialog Dialog()
        {
            window.KeyDown(PhysicalKey.F2, KeyModifiers.None);
            Pump(() => lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Any());
            return lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Single();
        }
        try
        {
            const string src = "![사진](photo.png)";
            string path = Path.Combine(root.FullName, "photo.png");
            using (var image = SampleImage(surface, 180, 90))
            {
                PngCodec.Save(image, path);
            }
            var bytes = File.ReadAllBytes(path);
            Open(src + "\n\n뒤 문단");
            Pump(() => Box().Width == 180);
            var editor = model.Editor;
            double nextY = Box(2).Y;
            var point = Begin();
            window.MouseMove(point + new Point(140, 70));
            Draw();
            Eq(Box().Size, new Size(320, 160), "드래그 중 가로세로 비율");
            Eq(Math.Abs(Box(2).Y - nextY - 70) < 0.001, true, "뒤 문단 실시간 배치");
            Eq((model.Dirty, editor.CanUndo), (false, false), "미리보기 동안 문서 변경 없음");
            window.KeyDown(PhysicalKey.Escape, KeyModifiers.None);
            window.MouseUp(point);
            Eq(Box().Size, new Size(180, 90), "Esc로 화면 복원");
            Eq((editor.Start, editor.End), (0, 1), "취소 후 그림 선택 유지");
            point = Begin();
            window.MouseMove(point + new Point(0, 30));
            Eq(Box().Size, new Size(240, 120), "세로로 드래그해도 비율 유지");
            window.Host.Root.FocusManager.ClearFocus();
            window.MouseUp(point);
            surface.Focus();
            Eq((model.Dirty, Box().Width), (false, 180d), "포커스를 잃으면 드래그 취소");
            point = Begin();
            for (int i = 1; i <= 14; i++)
                window.MouseMove(point + new Point(i * 10, i * 5));
            window.MouseUp(point + new Point(140, 70));
            Eq(editor.SelectedImage?.Width, 320, "놓을 때 너비 확정");
            Eq(model.Dirty, true, "크기 변경을 저장 대상으로 표시");
            editor.Undo();
            Eq((editor.CanUndo, model.Dirty, Box().Width), (false, false, 180d), "여러 이동을 실행 취소 한 번으로 복원");
            editor.Redo();
            Eq(Box().Width, 320d, "다시 실행으로 크기 복구");
            model.Save();
            Wait();
            Eq(Encoding.UTF8.GetString(dialogs.NextOpen!.ReadAllBytes()),
                "<img src=\"photo.png\" alt=\"사진\" width=\"320\">\n\n뒤 문단", "크기 변경 저장");
            Eq(bytes.SequenceEqual(File.ReadAllBytes(path)), true, "원본 파일 유지");
            model.LoadFixture();
            Wait();
            Draw();
            Pump(() => Box().Size == new Size(320, 160));
            Drag(0, -500);
            Eq(model.Editor.SelectedImage?.Width, 16, "드래그 최소 너비");
            window.Resize(1200);
            Draw();
            Drag(0, 1200);
            Eq(model.Editor.SelectedImage?.Width, 1012, "본문 가용 너비 제한");
            window.Resize(560);
            Draw();
            Eq(Box().Width < 560 && model.Editor.SelectedImage?.Width == 1012, true, "좁은 창에서는 표시만 축소");
            Drag(0, 100);
            Eq(model.Editor.SelectedImage?.Width, 1012, "이미 화면을 채운 그림을 더 늘려도 원래 너비 유지");
            window.Resize(1200);
            Draw();
            Eq(Box().Width, 1012d, "넓은 창에서 크기 복원");
            var dialog = Dialog();
            Eq(dialog.Input("ImageWidth").Value, "1012", "대화상자에 지정 너비 표시");
            dialog.Fill("ImageWidth", "15");
            Click(dialog.Get("ApplyButton"));
            Eq(dialog.Window.IsVisible && dialog.Visible("WidthError"), true, "16 미만은 적용하지 않음");
            dialog.Fill("ImageWidth", "256");
            dialog.Input("ImageWidth").Focus();
            dialog.KeyDown(PhysicalKey.Enter, KeyModifiers.None);
            Wait();
            Eq(Box().Size, new Size(256, 128), "숫자로 너비 지정");
            dialog = Dialog();
            Click(dialog.Get("ResetWidth"));
            Click(dialog.Get("ApplyButton"));
            Wait();
            Eq(Box().Width, 180d, "대화상자에서 원본 크기 복귀");
            Eq(Markdown.Write(model.Editor.Doc), src + "\n\n뒤 문단", "원본 크기는 일반 마크다운으로 저장");

            window.Resize(774);
            Open("앞" + src + src + "뒤");
            Pump(() => Box(1).Width == 180 && Box(2).Width == 180);
            Drag(2, 80);
            Eq((Box(1).Width, Box(2).Width), (180d, 260d), "나란한 같은 그림을 따로 조절");
            Drag(2, 350);
            Eq(Box(2).Top > Box(1).Top, true, "그림이 다음 줄로 넘어가도 드래그 유지");
            Eq(model.Editor.SelectedImage?.Width, 610, "줄바꿈에 따른 위치 변화 제외");

            Open("| 사진 | 설명 |\n| --- | --- |\n| " + src + " | 다음 |");
            int cell = model.Editor.Doc.Text.IndexOf('\uFFFC');
            Pump(() => Box(cell).Width == 180);
            Drag(cell, 600);
            int expanded = (int)Box(cell).Width;
            Eq(expanded is > 333 and < 710 && Box(cell).Height == Math.Ceiling(expanded / 2d), true,
                "그림을 확대하면 열도 커지고 다른 열에 필요한 너비는 남김");
            Eq(surface.GetBlockBounds(3).Right <= 742, true, "그림을 키워도 표가 본문을 넘지 않음");
            Eq(Markdown.Read(Markdown.Write(model.Editor.Doc)).Blocks[2].Content.OnlyImage?.Width,
                expanded, "표 안 그림의 저장과 재열기");

            window.Resize(560);
            Open("| A | B |\n| --- | --- |\n| " + new string('m', 60) + " | " + src + " |");
            cell = model.Editor.Doc.Start(3);
            // 두 번째 열을 표의 오른쪽 경계까지 스크롤해 여백 뒤에 그림을 둔다.
            window.Wheel(Position(new Point(280, Box(cell).Center.Y)), 0, surface.GetBlockBounds(3).Left - 527.5f);
            var hidden = Position(new Point(Box(cell).Left + 8, Box(cell).Center.Y));
            Eq(hidden.X is > 528 and < 560, true, "표 바깥 여백 뒤에 그림이 놓이는 조건");
            window.MouseMove(hidden);
            window.MouseDown(hidden);
            window.MouseUp(hidden);
            Eq(model.Editor.SelectedImage == null && model.Editor.Row == 2, true, "잘려서 보이지 않는 그림은 선택하지 않음");
            window.Resize(774);

            model.LoadRemoteImages = true;
            Open("![배지](https://example.org/badge.svg)");
            Pump(() => Box().Width == 100);
            Drag(0, 300);
            Eq(Box().Size, new Size(400, 80), "배지 확대");
            // 원본에서 1픽셀보다 가는 선이 4배 확대 후 선명한 검은색 한 픽셀로 보이는지 확인한다.
            bool Sharp()
            {
                using var frame = window.Capture()!;
                var center = Position(Box().Center);
                double scale = window.Native.RenderScale;
                double x = center.X - (scale == 2 ? Box().Width / 4 : 0);
                return frame.GetPixel((int)(x * scale), (int)(center.Y * scale)).R < 40 / 255f;
            }
            Pump(Sharp);
            window.SetScale(2);
            Eq(window.Native.RenderScale, 2d, "고해상도 화면 배율 적용");
            Pump(Sharp);
            Eq(Box().Width, 400d, "화면 배율은 표시 너비에 영향을 주지 않음");
            window.SetScale(1);
            Eq(server.Count, 1, "캐시 금지 SVG도 크기 변경 시 재요청하지 않음");
        }
        finally
        {
            window.Close();
            PumpUi();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow.Content!).Surface.Focus();
            root.Delete(true);
        }
    }
}
