using System.Text;
using Oonmo;
using static Checks;

static class Images
{
    public static void Model()
    {
        using (var sample = Bitmap.FromRgbaUnpremultiplied([255, 0, 0, 255, 0, 0, 255, 255], new(1, 2)))
        {
            var dib = WindowsClipboard.EncodeDib(sample);
            Eq((BitConverter.ToInt32(dib, 4), BitConverter.ToInt32(dib, 8)), (1, 2), "클립보드 그림의 가로와 세로");
            Eq(dib.AsSpan(40).SequenceEqual(new byte[] { 255, 0, 0, 255, 0, 0, 255, 255 }), true,
                "Windows 클립보드의 BGRA 채널과 상하 방향");
        }
        const string source = "앞\r\n![첫 \\[사진\\]](<assets/a b.png> \"원본\")\r\n뒤";
        var doc = Markdown.Read(source);
        Eq(doc.Blocks.Count, 1, "이미지만 있는 줄도 단일 개행은 같은 문단");
        Eq(doc.PlainText, "앞 첫 [사진] 뒤", "단일 개행은 공백으로 연결");
        Eq(doc.Blocks[0].Content.Styles[2].Image?.Target, "assets/a b.png", "꺾쇠 안의 이미지 주소");
        Eq(doc.Blocks[0].Content.Styles[2].Image?.Alt, "첫 [사진]", "이스케이프한 대체 텍스트");
        Eq(Markdown.Write(doc), source, "수정하지 않은 이미지와 개행 보존");
        foreach (var original in new[] { "\\![일반](a.png)", "`![코드](a.png)`", "```\n![코드](a.png)\n```" })
        {
            var parsed = Markdown.Read(original);
            Eq(parsed.Blocks.Any(b => b.Content.HasImages), false, "이스케이프와 코드는 이미지에서 제외");
            Eq(Markdown.Write(parsed), original, "지원 범위 밖의 원문 보존");
        }
        var editor = new Editor(Markdown.Read("앞뒤"));
        var image = new DocumentImage("바다", "assets/beach.png");
        editor.Move(1);
        editor.InsertImages([image]);
        Eq(Markdown.Write(editor.Doc), "앞\n\n![바다](assets/beach.png)\n\n뒤", "본문 중간 삽입");
        Eq((editor.Row, editor.Caret), (2, editor.Doc.Start(2)), "이미지 뒤에서 바로 입력");
        editor.Delete(true);
        Eq(Markdown.Write(editor.Doc), "앞\n\n![바다](assets/beach.png)뒤", "문단 경계를 지우면 뒷글자와 합치기");
        editor.Undo();
        editor.Select(editor.Doc.Start(1), editor.Doc.Start(1) + 1);
        Eq(editor.SelectedText, "바다", "선택한 그림의 대체 텍스트");
        Eq(editor.CanFormatInline, false, "이미지에 글자 서식 적용 금지");
        Eq(editor.CanEditLink, true, "이미지 링크 허용");
        editor.SetKind(Kind.Code);
        Eq(editor.Current.Content.OnlyImage, image, "블록 변환으로 이미지 유실 방지");
        Eq(new SearchResults(editor.Doc, "바다").Matches.Length, 0, "이미지 설명은 본문 검색에서 제외");
        var fragment = editor.CopySelection();
        Eq(fragment.PlainText, "바다", "클립보드 평문에는 대체 텍스트만 전달");
        editor.EditImage(image with { Alt = @"[풍경] \ *새 사진*" });
        Eq(Markdown.Read(Markdown.Write(editor.Doc)).Blocks[1].Content.OnlyImage, editor.Current.Content.OnlyImage, "대체 텍스트 수정과 재열기");
        editor.Undo();
        editor.Delete(false);
        Eq(Markdown.Write(editor.Doc), "앞\n\n뒤", "이미지 한 개만 삭제");
        editor.Undo();
        Eq(editor.Current.Content.OnlyImage, image, "이미지 복원");
        editor.Undo();
        Eq(editor.Doc.Text, "앞뒤", "실행 취소 한 번으로 삽입 전 복원");
        editor.Redo();
        editor.Move(editor.Doc.Start(1));
        Eq(editor.Step(true), editor.Doc.Start(1) + 1, "이미지를 한 번에 통과");
        editor.Move(editor.Step(true));
        Eq(editor.Step(false), editor.Doc.Start(1), "이미지 뒤에서 앞으로 이동");
        editor.Insert("추가");
        Eq(editor.Doc.Blocks[1].Content.Styles[0].Image, image, "그림 경계에서 바로 타이핑해도 원본 유지");
        var empty = new Editor(Markdown.Read(""));
        empty.Paste(fragment);
        Eq(empty.Doc.Blocks[0].Content.OnlyImage, image, "빈 문서에 이미지 붙여넣기");
        Eq(empty.Current.Kind, Kind.Body, "문서 끝에 그림 다음 입력 자리 생성");
        empty.Compose("한", 1, 1);
        empty.Insert("한");
        empty.Insert("1");
        Eq(Markdown.Write(empty.Doc), "![바다](assets/beach.png)\n\n한1", "이미지 다음 한글 조합");
        var code = new Editor(Markdown.Read("```cs\nabc\n```"));
        code.Move(1);
        code.InsertImages([image]);
        Eq(code.Doc.Blocks[1].Content.OnlyImage, image, "코드에서 파일 삽입 시 코드 다음에 배치");
        Eq(code.Doc.Blocks[0].Text, "abc", "코드 원문 유지");
        var before = new Editor(Markdown.Read("![바다](assets/beach.png)"));
        before.Paste("문단");
        Eq(before.Doc.Blocks.Count, 1, "이미지 앞에 입력한 글자도 같은 문단");
        Eq(before.Doc.Blocks[0].Content.Styles[2].Image, image, "그림 앞에 입력해도 기존 이미지 유지");
        var caption = new Editor(Markdown.Read("![설명](assets/x.png \"참고\")"));
        caption.Select(0, 1);
        caption.EditImage(caption.Current.Content.OnlyImage! with { Alt = "변경" });
        Eq(Markdown.Write(caption.Doc), "![변경](assets/x.png \"참고\")", "설명을 바꿔도 기존 제목과 주소 보존");
        var multiple = new Editor(Markdown.Read("기존 문단\n\n다음 문단"));
        multiple.Select(0, 5);
        multiple.InsertImages([image, image]);
        Eq(multiple.Row, 2, "여러 이미지 삽입 후 다음 문단에서 입력");
        Eq(multiple.Doc.Blocks.Count, 3, "여러 이미지 뒤의 기존 문단 재사용");
        multiple.Undo();
        Eq(multiple.SelectedText, "기존 문단", "다중 삽입 취소로 선택 원문 복원");
        Inline(image);
        var web = Markdown.Read("![외부](https://example.com/photo.png)");
        Eq(ImageStore.Resolve(web.Blocks[0].Content.OnlyImage!, "/work"), null, "외부 주소는 열지 않음");
        Eq(Markdown.Write(web), "![외부](https://example.com/photo.png)", "외부 주소 유지");
        Eq(ImageStore.Resolve(new("", "%5C%5Cserver/f.png"), "/work"), null, "인코딩된 네트워크 경로 차단");
    }

    private static void Inline(DocumentImage image)
    {
        const string badge = "![바다](assets/beach.png)";
        const string link = "[![바다](assets/beach.png)](https://example.com)";
        foreach (var prefix in new[] { "", "# ", "- ", "1. ", "- [x] ", "> " })
        {
            var editor = new Editor(Markdown.Read(prefix + "앞" + link + badge + badge + "뒤"));
            Eq(editor.Doc.Text, "앞\uFFFC\uFFFC\uFFFC뒤", "연속 이미지와 글자 위치");
            Eq(editor.Doc.PlainText, "앞바다바다바다뒤", "연속 이미지의 대체 텍스트");
            editor.Select(1, 2);
            Eq(editor.CurrentLink, "https://example.com", "링크 안의 이미지");
            Eq(editor.SelectedImage, image, "문장 속 이미지 선택");
            editor.EditImage(image with { Alt = "풍경" });
            Eq(Markdown.Write(editor.Doc), prefix + "앞" + link.Replace("바다", "풍경") + badge + badge + "뒤", "링크와 이웃 이미지 보존");
            editor.SetLink(null);
            Eq(editor.SelectedImage?.Alt, "풍경", "링크만 제거");
            editor.SetLink("https://example.com");
            editor.EditImage(image);
            var reopened = Markdown.Read(Markdown.Write(editor.Doc));
            Eq(reopened.Blocks[0].Content.Styles.SequenceEqual(editor.Current.Content.Styles), true, "이미지 세 장과 링크 왕복");
            var fragment = editor.CopySelection();
            editor.Move(4);
            editor.Paste(fragment);
            Eq(editor.Doc.Blocks.Count, 1, "문장 속 이미지 하나를 복사해도 인라인으로 삽입");
            Eq(editor.Current.Content.Styles[4].Link, "https://example.com", "링크도 함께 복사");
            editor.Delete(true);
            Eq(editor.Doc.PlainText, "앞바다바다바다뒤", "이미지 하나씩 삭제");
            Eq(editor.WordAt(2), (2, 3), "연속 이미지도 각각 한 단위");
            editor.Select(1, 4);
            editor.Insert("한1");
            Eq(editor.Doc.PlainText, "앞한1뒤", "선택 교체 시 이미지 속성이 글자로 옮겨가지 않음");
        }
        var special = new Editor(Markdown.Read("![바다 [봄]](<assets/(봄.png>)![]()"));
        Eq(special.Current.Content.Images().Count(), 2, "괄호가 있는 설명과 경로, 빈 경로");
        special.Insert("제주 ");
        var saved = Markdown.Read(Markdown.Write(special.Doc));
        Eq(saved.Blocks[0].Content.Images().SequenceEqual(special.Current.Content.Images()), true, "설명과 주소의 괄호 보존");
        var edges = new Editor(Markdown.Read("앞" + badge + "\n\n중간\n\n" + badge + "뒤"));
        edges.Select(1, edges.Doc.Text.Length - 1);
        var destination = new Editor(Markdown.Read("가나"));
        destination.Move(1);
        destination.Paste(edges.CopySelection());
        Eq(Markdown.Write(destination.Doc), "가" + badge + "\n\n중간\n\n" + badge + "나", "첫 문장과 마지막 문장의 일부분 복사");
        var mixed = new Editor(Markdown.Read(badge + "글자"));
        mixed.Select(0, 3);
        mixed.Toggle(Mark.Bold);
        Eq(Markdown.Write(mixed.Doc), badge + "**글자**", "이미지에서 시작한 범위의 글자만 굵게 표시");
        mixed.Toggle(Mark.Bold);
        Eq(Markdown.Write(mixed.Doc), badge + "글자", "그림 뒤의 글자를 기준으로 굵게 해제");
        mixed.SetKind(Kind.H2);
        Eq(Markdown.Write(mixed.Doc), "## " + badge + "글자", "이미지를 포함한 문단을 제목으로 전환");
        var hard = new Editor(Markdown.Read("앞  \n" + badge + "  \n뒤"));
        Eq(hard.Doc.Text, "앞\n\uFFFC\n뒤", "강제 개행 다음 이미지도 같은 문단");
        hard.Select(2, 3);
        hard.EditImage(image with { Alt = "하늘" });
        Eq(Markdown.Write(hard.Doc), "앞  \n![하늘](assets/beach.png)  \n뒤", "이미지를 바꿔도 주변 줄 유지");
        var e = new Editor(Markdown.Read("앞뒤"));
        e.Move(1);
        e.InsertImages([image, image]);
        Eq(Markdown.Write(e.Doc), $"앞\n\n{badge}\n\n{badge}\n\n뒤", "여러 그림도 한 장씩 별도 문단에 삽입");
        e.Undo();
        Eq(e.Doc.Text, "앞뒤", "여러 그림을 한 번에 삽입 취소");
        e.InsertImages([image]);
        e.Delete(true);
        e.Move(e.Step(false));
        e.Delete(true);
        Eq(Markdown.Write(e.Doc), "앞" + badge + "뒤", "삽입 직후 Backspace, 왼쪽, Backspace로 문장에 합치기");
        e.Move(e.Step(true));
        e.Enter();
        e.Move(1);
        e.Enter();
        Eq(Markdown.Write(e.Doc), "앞\n\n" + badge + "\n\n뒤", "Enter 두 번으로 이미지 문단 분리");
        e.Delete(true);
        e.Move(e.Doc.Start(1));
        e.Delete(true);
        Eq(Markdown.Write(e.Doc), "앞" + badge + "뒤", "Backspace 두 번으로 다시 문장에 합치기");
        e.Select(0, 3);
        e.Toggle(Mark.Code);
        Eq(Markdown.Write(e.Doc), "`앞`" + badge + "`뒤`", "코드 서식은 이미지 양쪽 글자만 변환");
        e.Select(1, 2);
        e.Compose("한", 1, 1);
        e.Insert("한");
        Eq(e.Doc.PlainText, "앞한뒤", "이미지 선택 후 한글 조합");
        e.Undo();
        Eq(e.SelectedImage, image, "한글 조합 취소로 이미지 복원");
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
        throw new TimeoutException("이미지 작업이 끝나지 않았습니다.");
    }

    public static void Window(DesktopApplicationLifetime lifetime)
    {
        var root = Directory.CreateTempSubdirectory("Oonmo-Images-");
        var window = new MainWindow(new RemoteImageSource());
        var model = window.Model;
        var surface = window.Surface;
        var dialogs = new TestDialogs();
        model.Dialogs = dialogs;
        window.Show();
        var ctrl = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        void Wait() => Pump(() => !model.Busy);
        void Click(Element control, Point local)
        {
            var point = control.GetBoundingClientRect().TopLeft + local;
            window.MouseMove(point);
            window.MouseDown(point);
            window.MouseUp(point);
            Wait();
        }
        try
        {
            Wait();
            model.Blank();
            Wait();
            var imagePath = Path.Combine(root.FullName, "제주 바다.png");
            using var bitmap = SampleImage(surface, 180, 90);
            PngCodec.Save(bitmap, imagePath);
            var bytes = File.ReadAllBytes(imagePath);
            var picker = window.Native.StorageProvider!.TryGetFileFromPathAsync(imagePath);
            Pump(() => picker.IsCompleted);
            var selected = picker.Result ?? throw new Exception("테스트용 이미지 파일을 열 수 없습니다.");
            dialogs.Images = [selected];
            window.TextInput("/이미지");
            window.Click("SlashImage");
            Wait();
            Eq(model.Editor.Doc.Blocks[0].Content.OnlyImage?.Data.Length, bytes.Length, "슬래시 메뉴에서 원본 이미지 삽입");
            model.Undo();
            Eq((model.Dirty, model.Editor.CanUndo), (false, false), "그림 선택을 포함한 슬래시 명령 취소");
            var firstAssets = Path.Combine(root.FullName, "여행.assets");
            var save = new MemoryFile("여행.md", "", Path.Combine(root.FullName, "여행.md"));
            dialogs.NextSave = save;
            model.Editor.Insert("앞뒤");
            model.Editor.Move(1);
            Click(window.Get("ImageButton"), new Rect(default, window.Get("ImageButton").GetBoundingClientRect().Size).Center);
            var editor = model.Editor;
            Eq(editor.Doc.Blocks[1].Content.OnlyImage!.Data.Length, bytes.Length, "삽입한 원본을 메모리에 보관");
            Eq(root.GetDirectories().Length, 0, "첫 저장 전에는 폴더를 만들지 않음");
            using (window.Capture()) { }
            int start = editor.Doc.Start(1);
            Pump(() => surface.GetTextBounds(start, 1).Height == 90);
            var box = surface.GetTextBounds(start, 1);
            Eq(box.Width, 180d, "작은 그림을 강제로 키우지 않음");
            Click(surface.Element!, box.Center);
            Eq(editor.SelectedText, "제주 바다", "한 번 클릭하면 이미지 선택");
            Eq(model.Count, "이미지 선택", "그림을 선택할 때 대체 텍스트를 글자 수에 포함하지 않음");
            window.KeyDown(PhysicalKey.F2, KeyModifiers.None);
            Pump(() => lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Any());
            var modal = lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Single();
            modal.Fill("Alt", "제주 해변");
            modal.KeyDown(PhysicalKey.Enter, KeyModifiers.None);
            Wait();
            Eq(editor.Current.Content.OnlyImage?.Alt, "제주 해변", "대체 텍스트 편집 적용");
            model.Save();
            Wait();
            var written = Encoding.UTF8.GetString(save.ReadAllBytes());
            string photo = Uri.EscapeDataString("제주 바다.png");
            Eq(written, $"앞\n\n![제주 해변]({Uri.EscapeDataString("여행")}.assets/{photo})\n\n뒤", "문서 이름에서 확장자를 뺀 상대 경로로 기록");
            Eq(model.Dirty, false, "이미지 경로 확정 후 저장 상태");
            Eq(File.ReadAllBytes(Directory.GetFiles(firstAssets).Single()).SequenceEqual(bytes), true, "원본 바이트 유지");
            editor.Undo();
            Eq(editor.Current.Content.OnlyImage?.Alt, "제주 바다", "저장은 별도 실행 취소 단위를 만들지 않음");
            editor.Redo();
            Eq(model.Dirty, false, "다시 실행으로 저장 지점 복귀");
            model.Copy(false);
            Wait();
            Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "제주 해변", "일반 클립보드 복사");
            editor.Move(editor.Doc.Text.Length);
            model.Paste(false);
            Wait();
            Eq(editor.Doc.Blocks.Count(b => b.Content.HasImages), 2, "내부 클립보드에서 이미지 복원");
            dialogs.NextOpen = save;
            model.LoadFixture();
            Wait();
            Eq(model.Editor.Doc.Blocks[1].Content.OnlyImage?.Alt, "제주 해변", "저장 후 파일 재열기");
            const string stem = "여행.봄 #1 (50%)";
            var localCopy = new MemoryFile(stem + ".md", "", Path.Combine(root.FullName, stem + ".md"));
            dialogs.NextSave = localCopy;
            model.SaveDocument(true);
            Wait();
            var localPath = Path.Combine(root.FullName, stem + ".assets", "제주 바다.png");
            Eq(File.ReadAllBytes(localPath).SequenceEqual(bytes), true, "같은 폴더에 다른 이름으로 저장해도 이미지 독립");
            Eq(Encoding.UTF8.GetString(save.ReadAllBytes()), written, "사본을 만들어도 원본 문서 유지");
            var copyText = Encoding.UTF8.GetString(localCopy.ReadAllBytes());
            Eq(copyText.Contains(Uri.EscapeDataString(stem) + ".assets/" + photo), true, "폴더명과 파일명은 각각 인코딩");
            dialogs.NextOpen = localCopy;
            model.LoadFixture();
            Wait();
            Eq(ImageStore.Resolve(model.Editor.Doc.Blocks[1].Content.OnlyImage!, null), localPath, "특수 문자 경로 재열기");
            model.Save();
            Wait();
            Eq(Encoding.UTF8.GetString(localCopy.ReadAllBytes()), copyText, "반복 저장 시 경로 중복 인코딩 방지");
            var other = root.CreateSubdirectory("다른 폴더");
            var renamed = new MemoryFile("사본.md", "", Path.Combine(other.FullName, "사본.md"));
            dialogs.NextSave = renamed;
            model.SaveDocument(true);
            Wait();
            Eq(File.ReadAllBytes(Directory.GetFiles(Path.Combine(other.FullName, "사본.assets")).Single()).SequenceEqual(bytes),
                true, "다른 폴더에 저장할 때 사본에서도 이미지 표시");

            model.Blank();
            Wait();
            model.Paste(false);
            Wait();
            var pasted = new MemoryFile("붙여넣기.md", "", Path.Combine(root.FullName, "붙여넣기.md"));
            dialogs.NextSave = pasted;
            model.Save();
            Wait();
            Eq(File.ReadAllBytes(Path.Combine(root.FullName, "붙여넣기.assets", "제주 바다.png")).SequenceEqual(bytes),
                true, "같은 디렉터리의 다른 문서로 복사한 그림도 대상 문서에 저장");
            Eq(model.Editor.Doc.Blocks[0].Content.OnlyImage?.Alt, "제주 해변", "복사한 그림의 대체 텍스트 유지");
            Eq(Directory.Exists(Path.Combine(root.FullName, "assets")), false, "새 이미지는 공용 폴더를 만들지 않음");

            model.Blank();
            Wait();
            var transfer = new DataTransfer { Files = [selected] };
            var target = ToWindow(surface, surface.GetTextBounds(0).Center);
            window.Native.SendDragEnter(transfer, target, DragDropEffects.Copy);
            var drop = window.Native.SendDrop(transfer, target, DragDropEffects.Copy);
            Wait();
            Eq(drop, DragDropEffects.Copy, "드롭한 파일을 복사");
            var second = new MemoryFile("두번째.md", "", Path.Combine(root.FullName, "두번째.md"));
            dialogs.NextSave = second;
            model.Save();
            Wait();
            var assets = Path.Combine(root.FullName, "두번째.assets");
            Eq(File.ReadAllBytes(Directory.GetFiles(assets).Single()).SequenceEqual(bytes), true, "같은 사진도 문서별로 저장");
            Eq(model.Editor.Doc.Blocks[0].Content.OnlyImage?.Target, Uri.EscapeDataString("두번째") + ".assets/" + photo,
                "두 번째 문서는 자체 폴더를 참조");
            using var different = SampleImage(surface, 1200, 600);
            PngCodec.Save(different, imagePath);
            model.ImageCommand();
            Wait();
            model.Save();
            Wait();
            Eq(Directory.GetFiles(assets).Length, 2, "같은 이름의 다른 이미지는 별도 저장");
            Eq(File.ReadAllBytes(Path.Combine(assets, "제주 바다.png")).SequenceEqual(bytes), true, "기존 파일 덮어쓰기 금지");
            Eq(Directory.GetFiles(firstAssets).Length, 1, "새 이미지가 다른 문서의 폴더에 섞이지 않음");
            model.Editor.Select(0, 1);
            model.Editor.Delete(true);
            model.Save();
            Wait();
            Eq(Directory.GetFiles(assets).Length, 2, "참조 삭제가 실제 파일을 지우지 않음");
            model.Editor.Select(0, 1);
            var previous = model.Editor.Doc;
            window.KeyDown(PhysicalKey.F2, KeyModifiers.None);
            Pump(() => lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Any());
            modal = lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Single();
            modal.Fill("Alt", "취소할 변경");
            modal.KeyDown(PhysicalKey.Escape, KeyModifiers.None);
            Wait();
            Eq(model.Editor.Doc, previous, "이미지 편집 취소 시 문서 그대로");
            var replacementFile = window.Native.StorageProvider!.TryGetFileFromPathAsync(Path.Combine(assets, "제주 바다.png"));
            Pump(() => replacementFile.IsCompleted);
            dialogs.Images = [replacementFile.Result!];
            ImageDialog ReplaceImage()
            {
                model.ImageCommand();
                Pump(() => lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Any());
                var dialog = lifetime.Windows.Select(w => w.Content).OfType<ImageDialog>().Single();
                Pump(() => dialog.Preview != null);
                dialog.Click("ReplaceImage");
                Pump(() => !dialog.Get("ApplyButton").IsDisabled && dialog.Preview?.Size.Width == 180);
                return dialog;
            }
            modal = ReplaceImage();
            modal.Fill("Alt", "교체한 그림");
            modal.Input("Alt").Focus();
            modal.KeyDown(PhysicalKey.Enter, KeyModifiers.None);
            Wait();
            Eq(model.Editor.Current.Content.OnlyImage?.Alt, "교체한 그림", "교체와 대체 텍스트 적용");
            Eq(model.Editor.Current.Content.OnlyImage?.Data.Length, bytes.Length, "교체한 파일 적용");
            model.Editor.Undo();
            Eq(model.Editor.Doc, previous, "한 번에 교체와 설명 편집 실행 취소");

            foreach (string source in new[]
            {
                $"![대체]({photo} \"제목\")",
                $"<img src=\"{photo}\" alt=\"대체\" width=\"90\" title=\"제목\">"
            })
            {
                var titled = new MemoryFile("replace.md", source, Path.Combine(root.FullName, "replace.md"));
                dialogs.NextOpen = titled;
                model.LoadFixture();
                Wait();
                model.Editor.Select(0, 1);
                ReplaceImage().Click("ApplyButton");
                Wait();
                model.Save();
                Wait();
                string saved = Encoding.UTF8.GetString(titled.ReadAllBytes());
                Eq(saved, source.Replace(photo, "replace.assets/" + photo), "이미지 교체 후 경로만 바꾸고 제목과 설명, 너비 보존");
                model.LoadFixture();
                Wait();
                Eq(model.Editor.Current.Content.OnlyImage?.Title, " \"제목\"", "교체한 이미지의 제목을 다시 읽음");
            }

            // 기존 파일에만 sRGB 청크를 넣어 바이트가 다른 같은 그림의 재사용을 검증한다.
            var largeFile = Directory.GetFiles(assets).Single(path => Path.GetFileName(path) != "제주 바다.png");
            var originalPng = File.ReadAllBytes(largeFile);
            var srgb = Convert.FromBase64String("AAAAAXNSR0IArs4c6Q==");
            File.WriteAllBytes(largeFile, [.. originalPng[..33], .. srgb, .. originalPng[33..]]);
            using var screenshot = ImageStore.Decode(File.ReadAllBytes(imagePath));
            window.Clipboard!.ClearAsync().GetAwaiter().GetResult();
            window.Clipboard!.SetImageAsync(screenshot).GetAwaiter().GetResult();
            model.Blank();
            Wait();
            window.KeyDown(PhysicalKey.KeyV, ctrl);
            Wait();
            Eq(model.Editor.Doc.Blocks[0].Content.OnlyImage?.Alt, "스크린샷", "클립보드 비트맵 Ctrl+V");
            using (window.Capture()) { }
            Pump(() => surface.GetTextBounds(0, 1).Height > 100);
            var large = surface.GetTextBounds(0, 1);
            Eq(large.Width <= Math.Min(1012, surface.Bounds.Width - 64) && large.Height == Math.Ceiling(large.Width / 2), true, "본문 너비 안에서 비율 유지");
            var failed = new MemoryFile("실패.md", "기존 내용", Path.Combine(imagePath, "실패.md"));
            dialogs.NextSave = failed;
            model.Save();
            Wait();
            Eq(model.Dirty, true, "이미지를 저장하지 못하면 수정 상태 유지");
            Eq(Encoding.UTF8.GetString(failed.ReadAllBytes()), "기존 내용", "이미지 저장 실패 시 마크다운은 건드리지 않음");
            dialogs.NextSave = second;
            model.Save();
            Wait();
            Eq(model.Dirty, false, "저장 실패 뒤 새 위치로 재시도 가능");
            Eq(Directory.GetFiles(assets).Length, 2, "스크린샷과 동일한 내용의 기존 파일 재사용");
            const string missing = "![사라진 그림](assets/missing.png)\n\n![외부](https://example.com/image.png)";
            dialogs.NextOpen = new MemoryFile("누락.md", missing, Path.Combine(root.FullName, "누락.md"));
            model.LoadFixture();
            Wait();
            using (window.Capture()) { }
            Pump(() => surface.GetTextBounds(0, 1).Height > 62);
            Eq(Markdown.Write(model.Editor.Doc), missing, "읽을 수 없는 이미지의 설명과 원래 주소 보존");
            var oldFolder = root.CreateSubdirectory("assets");
            var oldFile = Path.Combine(oldFolder.FullName, "beach.png");
            File.WriteAllBytes(oldFile, bytes);
            const string legacyText = "![원본](assets/beach.png \"보존\")\n\n본문";
            var legacy = new MemoryFile("A.md", legacyText, Path.Combine(root.FullName, "A.md"));
            dialogs.NextOpen = legacy;
            model.LoadFixture();
            Wait();
            model.Save();
            Wait();
            Eq(Encoding.UTF8.GetString(legacy.ReadAllBytes()), legacyText, "제자리 저장에서 기존 경로와 제목 보존");
            Eq(Directory.Exists(Path.Combine(root.FullName, "A.assets")), false, "새 그림이 없으면 문서 전용 폴더를 만들지 않음");
            model.Editor.Move(model.Editor.Doc.Text.Length);
            model.Editor.InsertImages([ImageStore.Screenshot(bitmap)]);
            model.Save();
            Wait();
            var mixed = Encoding.UTF8.GetString(legacy.ReadAllBytes());
            Eq(mixed.StartsWith(legacyText) && mixed.Contains("](A.assets/"), true, "새 그림만 문서 전용 폴더에 기록");
            Eq(File.ReadAllBytes(oldFile).SequenceEqual(bytes) && oldFolder.GetFiles().Length == 1, true, "기존 폴더에 변경 없음");
            model.LoadFixture();
            Wait();
            var pictures = model.Editor.Doc.Blocks.SelectMany(b => b.Content.Images()).ToArray();
            Eq(pictures.Length == 2 && pictures.All(p => File.Exists(ImageStore.Resolve(p.Image, null))), true,
                "공유 폴더와 문서별 폴더가 섞인 문서 재열기");
            InlineWindow(window, root, dialogs, replacementFile.Result!, selected, ctrl);
            model.Blank();
            Wait();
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

    private static void InlineWindow(MainWindow window, DirectoryInfo root, TestDialogs dialogs,
        StorageFile small, StorageFile large, KeyModifiers ctrl)
    {
        var model = window.Model;
        var surface = window.Surface;
        void Wait() => Pump(() => !model.Busy);
        Point InWindow(Point point) => ToWindow(surface, point);
        void Click(Point point, KeyModifiers mods = KeyModifiers.None)
        {
            window.MouseMove(point, mods);
            window.MouseDown(point, mods);
            window.MouseUp(point, mods);
            Wait();
        }
        model.Blank();
        Wait();
        var editor = model.Editor;
        editor.Paste("`코드`앞뒤");
        editor.Move(3);
        void InsertAndJoin(params StorageFile[] files)
        {
            dialogs.Images = files;
            var button = window.Get("ImageButton");
            Click(Center(button));
            Eq(editor.Doc.Blocks.Count, files.Length + 2, "본문 중간에 그림마다 문단 하나씩 생성");
            window.KeyDown(PhysicalKey.Backspace, KeyModifiers.None);
            foreach (var _ in files)
            {
                window.KeyDown(PhysicalKey.ArrowLeft, KeyModifiers.None);
                window.KeyDown(PhysicalKey.Backspace, KeyModifiers.None);
            }
            Eq(editor.Doc.Blocks.Count, 1, "Backspace로 그림과 앞뒤 문단 합치기");
        }
        InsertAndJoin(small, small);
        Eq(editor.Doc.Text, "코드앞\uFFFC\uFFFC뒤", "두 그림을 코드 옆에 나란히 배치");
        Eq(editor.Caret, 3, "문단을 합친 뒤 첫 그림 앞에 캐럿");
        window.KeyDown(PhysicalKey.ArrowRight, KeyModifiers.None);
        window.KeyDown(PhysicalKey.ArrowRight, KeyModifiers.None);
        Eq(editor.Caret, 5, "마지막 이미지와 뒤 글자 사이에 캐럿");
        Eq(editor.Step(false, true), 4, "그림 사이로 단어 단위 이동");
        using (window.Capture()) { }
        Pump(() => surface.GetTextBounds(3, 1).Width == 180 && surface.GetTextBounds(4, 1).Width == 180);
        var first = surface.GetTextBounds(3, 1);
        var second = surface.GetTextBounds(4, 1);
        Eq(first.Right, second.Left, "같은 이미지를 나란히 배치");
        Eq(surface.GetCaretRect().X, second.Right, "이미지 다음 캐럿과 실제 배치 일치");
        Eq(surface.GetCaretRect().Height < second.Height, true, "캐럿은 그림보다 낮게 글자 높이로 표시");
        var left = InWindow(new(first.Left - 1, first.Bottom - 4));
        var right = InWindow(new(second.Right + 1, second.Bottom - 4));
        window.MouseMove(left);
        window.MouseDown(left);
        window.MouseMove(right);
        window.MouseUp(right);
        Wait();
        Eq((editor.Start, editor.End), (3, 5), "글자 사이에서 두 이미지를 가로질러 드래그");
        Click(InWindow(second.Center));
        Eq((editor.Start, editor.End), (4, 5), "인라인 코드 여백 뒤의 두 번째 이미지 클릭");
        editor.SetLink("https://example.com/");
        var launched = new List<Uri>();
        model.LaunchUri = uri => { launched.Add(uri); return Task.FromResult(true); };
        Click(InWindow(new(second.Right - 2, second.Top + 3)), ctrl);
        Eq(launched.Single().AbsoluteUri, "https://example.com/", "배지 오른쪽 위에서도 Ctrl+클릭");
        model.Copy(false);
        Wait();
        editor.Move(3);
        model.Paste(false);
        Wait();
        Eq(editor.Doc.Text, "코드앞\uFFFC\uFFFC\uFFFC뒤", "문장 안의 이미지 복사와 붙여넣기");
        Eq(editor.Current.Content.Styles[3].Link, "https://example.com/", "내부 클립보드에서 링크 복원");
        editor.Undo();
        editor.Select(0, editor.Doc.Text.Length);
        model.Copy(false);
        Wait();
        Eq(window.Clipboard!.GetTextAsync().GetAwaiter().GetResult(), "코드앞제주 바다제주 바다뒤", "혼합 선택의 평문 복사");
        editor.Move(4);
        InsertAndJoin(large);
        using (window.Capture()) { }
        Pump(() => surface.GetTextBounds(4, 1).Width > 400);
        var wide = surface.GetTextBounds(4, 1);
        Eq(wide.Top >= surface.GetTextBounds(3, 1).Bottom, true, "넓은 이미지는 다음 줄로 이동");
        var last = surface.GetTextBounds(5, 1);
        Eq(last.Top >= wide.Bottom, true, "이미지 높이를 반영해 다음 줄 배치");
        var caret = surface.GetTextBounds(6);
        Eq(caret.Height > 0 && caret.Height < last.Height, true, "줄바꿈 뒤 그림 옆 캐럿의 높이");
        Eq(caret.Top < last.Bottom && caret.Bottom > last.Bottom, true, "마지막 그림과 캐럿의 기준선 일치");
        Click(InWindow(wide.Center));
        Eq((editor.Start, editor.End), (4, 5), "줄이 바뀌어도 이미지 클릭 위치 유지");
        var folder = root.CreateSubdirectory("배지");
        var save = new MemoryFile("배지.md", "", Path.Combine(folder.FullName, "배지.md"));
        dialogs.NextSave = save;
        model.Save();
        Wait();
        Eq(Directory.GetFiles(Path.Combine(folder.FullName, "배지.assets")).Length, 2, "혼합 문단의 서로 다른 두 파일만 저장");
        var written = Encoding.UTF8.GetString(save.ReadAllBytes());
        Eq(written.Contains('\uFFFC'), false, "저장 파일에 개체 대체 문자 없음");
        Eq(written.StartsWith("`코드`앞!["), true, "이미지 앞 인라인 코드 유지");
        dialogs.NextOpen = save;
        model.LoadFixture();
        Wait();
        var content = model.Editor.Current.Content;
        Eq(content.Images().Count(), 3, "다른 경로로 저장한 후 그림 세 개 복원");
        Eq(content.Images().All(p => File.Exists(ImageStore.Resolve(p.Image, null))), true, "모든 이미지의 새 기준 폴더 적용");
        Eq(content.Styles[5].Link, "https://example.com/", "다시 연 배지의 링크 유지");
    }
}
