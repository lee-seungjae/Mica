using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mica;
using static Checks;

static class Images
{
    public static void Model()
    {
        const string source = "앞\r\n![첫 \\[사진\\]](<assets/a b.png> \"원본\")\r\n뒤";
        var doc = Markdown.Read(source);
        Eq(doc.Blocks.Count, 3, "한 줄 이미지의 문단 경계");
        Eq(doc.Blocks[1].Image?.Target, "assets/a b.png", "꺾쇠 안의 이미지 주소");
        Eq(doc.Blocks[1].Image?.Alt, "첫 [사진]", "이스케이프한 대체 텍스트");
        Eq(Markdown.Write(doc), source, "수정하지 않은 이미지와 개행 보존");
        foreach (var original in new[] { "문장 ![인라인](a.png) 끝", "`![코드](a.png)`", "```\n![코드](a.png)\n```" })
        {
            var parsed = Markdown.Read(original);
            Eq(parsed.Blocks.Any(b => b.IsFigure), false, "인라인 구문과 코드 블록은 이미지에서 제외");
            Eq(Markdown.Write(parsed), original, "지원 범위 밖의 원문 보존");
        }
        var editor = new Editor(Markdown.Read("앞뒤"));
        var image = new DocumentImage("바다", "assets/beach.png");
        editor.Move(1);
        editor.InsertImages([image]);
        Eq(Markdown.Write(editor.Doc), "앞\n\n![바다](assets/beach.png)\n\n뒤", "본문 중간 삽입");
        Eq((editor.Row, editor.Caret), (2, editor.Doc.Start(2)), "이미지 뒤에서 바로 입력");
        editor.Delete(true);
        Eq(editor.SelectedText, "바다", "그림 앞뒤의 삭제는 먼저 그림을 선택");
        Eq(editor.CanFormatInline || editor.CanEditLink, false, "이미지에 글자 서식 적용 금지");
        editor.SetKind(Kind.H1);
        Eq(editor.Current.Image, image, "블록 변환으로 이미지 유실 방지");
        Eq(new SearchResults(editor.Doc, "바다").Matches.Length, 0, "이미지 설명은 본문 검색에서 제외");
        var fragment = editor.CopySelection();
        Eq(fragment.PlainText, "바다", "클립보드 평문에는 대체 텍스트만 전달");
        editor.EditImage(image with { Alt = @"[풍경] \ *새 사진*" });
        Eq(Markdown.Read(Markdown.Write(editor.Doc)).Blocks[1].Image, editor.Current.Image, "대체 텍스트 수정과 재열기");
        editor.Undo();
        editor.Delete(false);
        Eq(Markdown.Write(editor.Doc), "앞\n\n뒤", "이미지 한 개만 삭제");
        editor.Undo();
        Eq(editor.Current.Image, image, "이미지 복원");
        editor.Undo();
        Eq(editor.Doc.Text, "앞뒤", "실행 취소 한 번으로 삽입 전 복원");
        editor.Redo();
        editor.Move(editor.Doc.Start(1));
        Eq(editor.Step(true), editor.Doc.Start(1) + 1, "이미지를 한 번에 통과");
        editor.Move(editor.Step(true));
        Eq(editor.Step(false), editor.Doc.Start(1), "이미지 뒤에서 앞으로 이동");
        editor.Insert("추가");
        Eq(editor.Doc.Blocks[1].Image, image, "그림 경계에서 바로 타이핑해도 원본 유지");
        var empty = new Editor(Markdown.Read(""));
        empty.Paste(fragment);
        Eq(empty.Doc.Blocks[0].Image, image, "빈 문서에 이미지 붙여넣기");
        Eq(empty.Current.Kind, Kind.Body, "문서 끝에 그림 다음 입력 자리 생성");
        empty.Compose("한", 1, 1);
        empty.Insert("한");
        empty.Insert("1");
        Eq(Markdown.Write(empty.Doc), "![바다](assets/beach.png)\n\n한1", "이미지 다음 한글 조합");
        var code = new Editor(Markdown.Read("```cs\nabc\n```"));
        code.Move(1);
        code.InsertImages([image]);
        Eq(code.Doc.Blocks[1].Image, image, "코드에서 파일 삽입 시 코드 다음에 배치");
        Eq(code.Doc.Blocks[0].Text, "abc", "코드 원문 유지");
        var before = new Editor(Markdown.Read("![바다](assets/beach.png)"));
        before.Paste("문단");
        Eq(before.Current.Kind, Kind.Body, "이미지 앞에 입력한 글자는 독립 문단");
        Eq(before.Doc.Blocks[1].Image, image, "그림 앞에 입력해도 기존 이미지 유지");
        var caption = new Editor(Markdown.Read("![설명](assets/x.png \"참고\")"));
        caption.EditImage(caption.Current.Image! with { Alt = "변경" });
        Eq(Markdown.Write(caption.Doc), "![변경](assets/x.png \"참고\")", "설명을 바꿔도 기존 제목과 주소 보존");
        var multiple = new Editor(Markdown.Read("기존 문단\n\n다음 문단"));
        multiple.Select(0, 5);
        multiple.InsertImages([image, image]);
        Eq(multiple.Row, 2, "여러 이미지 삽입 후 다음 문단에서 입력");
        Eq(multiple.Doc.Blocks.Count, 3, "여러 이미지 뒤의 기존 문단 재사용");
        multiple.Undo();
        Eq(multiple.SelectedText, "기존 문단", "다중 삽입 취소로 선택 원문 복원");
        var web = Markdown.Read("![외부](https://example.com/photo.png)");
        Eq(ImageStore.Resolve(web.Blocks[0].Image!, "/work"), null, "외부 주소는 열지 않음");
        Eq(Markdown.Write(web), "![외부](https://example.com/photo.png)", "외부 주소 유지");
        Eq(ImageStore.Resolve(new("", "%5C%5Cserver/f.png"), "/work"), null, "인코딩된 네트워크 경로 차단");
    }

    private static void Pump(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            if (ready()) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(8));
        throw new TimeoutException("이미지 작업이 끝나지 않았습니다.");
    }

    public static void Window(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var root = Directory.CreateTempSubdirectory("Mica-Images-");
        var window = new MainWindow();
        var model = window.Model;
        var surface = window.Surface;
        var dialogs = new TestDialogs();
        model.Dialogs = dialogs;
        window.Show();
        var ctrl = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;
        void Wait() => Pump(() => !model.Busy);
        void Click(Control control, Point local)
        {
            var point = control.TranslatePoint(local, window)!.Value;
            window.MouseMove(point);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Wait();
        }
        try
        {
            Wait();
            model.New();
            Wait();
            var imagePath = Path.Combine(root.FullName, "제주 바다.png");
            using var bitmap = new RenderTargetBitmap(new PixelSize(180, 90));
            bitmap.Render(surface);
            bitmap.Save(imagePath, PngBitmapEncoderOptions.Default);
            var bytes = File.ReadAllBytes(imagePath);
            var picker = window.StorageProvider.TryGetFileFromPathAsync(new Uri(imagePath));
            Pump(() => picker.IsCompleted);
            var selected = picker.Result ?? throw new Exception("테스트용 이미지 파일을 열 수 없습니다.");
            dialogs.Images = [selected];
            var assets = Path.Combine(root.FullName, "assets");
            var save = new MemoryFile("여행.md", "", Path.Combine(root.FullName, "여행.md"));
            dialogs.NextSave = save;
            model.Editor.Insert("앞뒤");
            model.Editor.Move(1);
            Click(window.ImageButton, new Rect(window.ImageButton.Bounds.Size).Center);
            var editor = model.Editor;
            Eq(editor.Doc.Blocks[1].Image!.Data.Length, bytes.Length, "삽입한 원본을 메모리에 보관");
            Eq(Directory.Exists(assets), false, "첫 저장 전에는 폴더를 만들지 않음");
            using (window.CaptureRenderedFrame()) { }
            int start = editor.Doc.Start(1);
            Pump(() => surface.GetTextBounds(start, 1).Height == 90);
            var box = surface.GetTextBounds(start, 1);
            Eq(box.Width, 180d, "작은 그림을 강제로 키우지 않음");
            Click(surface, box.Center);
            Eq(editor.SelectedText, "제주 바다", "한 번 클릭하면 이미지 선택");
            Eq(model.Count, "이미지 선택", "그림을 선택할 때 대체 텍스트를 글자 수에 포함하지 않음");
            window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            Pump(() => lifetime.Windows.OfType<ImageDialog>().Any());
            var modal = lifetime.Windows.OfType<ImageDialog>().Single();
            modal.Alt.Text = "제주 해변";
            modal.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Wait();
            Eq(editor.Current.Image?.Alt, "제주 해변", "대체 텍스트 편집 적용");
            model.Save();
            Wait();
            var written = Encoding.UTF8.GetString(save.ReadAllBytes());
            Eq(written, $"앞\n\n![제주 해변](assets/{Uri.EscapeDataString("제주 바다.png")})\n\n뒤", "저장 시 상대 경로로 기록");
            Eq(model.Dirty, false, "이미지 경로 확정 후 저장 상태");
            Eq(File.ReadAllBytes(Directory.GetFiles(assets).Single()).SequenceEqual(bytes), true, "원본 바이트 유지");
            editor.Undo();
            Eq(editor.Current.Image?.Alt, "제주 바다", "저장은 별도 실행 취소 단위를 만들지 않음");
            editor.Redo();
            Eq(model.Dirty, false, "다시 실행으로 저장 지점 복귀");
            model.Copy(false);
            Wait();
            Eq(window.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult(), "제주 해변", "일반 클립보드 복사");
            editor.Move(editor.Doc.Text.Length);
            model.Paste(false);
            Wait();
            Eq(editor.Doc.Blocks.Count(b => b.Image != null), 2, "내부 클립보드에서 이미지 복원");
            dialogs.NextOpen = save;
            model.Open();
            Wait();
            Eq(model.Editor.Doc.Blocks[1].Image?.Alt, "제주 해변", "저장 후 파일 재열기");
            var other = root.CreateSubdirectory("다른 폴더");
            var renamed = new MemoryFile("사본.md", "", Path.Combine(other.FullName, "사본.md"));
            dialogs.NextSave = renamed;
            model.SaveDocument(true);
            Wait();
            Eq(File.ReadAllBytes(Directory.GetFiles(Path.Combine(other.FullName, "assets")).Single()).SequenceEqual(bytes),
                true, "다른 폴더에 저장할 때 사본에서도 이미지 표시");

            model.New();
            Wait();
            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateFile(selected));
            var drop = new DragEventArgs(DragDrop.DropEvent, transfer, surface, surface.GetTextBounds(0).Center, KeyModifiers.None);
            surface.RaiseEvent(drop);
            Wait();
            Eq(drop.DragEffects, DragDropEffects.Copy, "드롭한 파일을 복사");
            var second = new MemoryFile("두번째.md", "", Path.Combine(root.FullName, "두번째.md"));
            dialogs.NextSave = second;
            model.Save();
            Wait();
            Eq(Directory.GetFiles(assets).Length, 1, "두 문서가 동일한 assets 파일 공유");
            Eq(model.Editor.Doc.Blocks[0].Image?.Target, Markdown.Read(written).Blocks[1].Image?.Target, "두 문서의 상대 경로 일치");
            using var different = new RenderTargetBitmap(new PixelSize(1200, 600));
            different.Render(surface);
            different.Save(imagePath, PngBitmapEncoderOptions.Default);
            model.ImageCommand();
            Wait();
            model.Save();
            Wait();
            Eq(Directory.GetFiles(assets).Length, 2, "같은 이름의 다른 이미지는 별도 저장");
            Eq(File.ReadAllBytes(Path.Combine(assets, "제주 바다.png")).SequenceEqual(bytes), true, "공유 파일 덮어쓰기 금지");
            model.Editor.Select(0, 1);
            model.Editor.Delete(true);
            model.Save();
            Wait();
            Eq(Directory.GetFiles(assets).Length, 2, "참조 삭제가 실제 파일을 지우지 않음");
            model.Editor.Select(0, 1);
            var previous = model.Editor.Doc;
            window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
            Pump(() => lifetime.Windows.OfType<ImageDialog>().Any());
            modal = lifetime.Windows.OfType<ImageDialog>().Single();
            modal.Alt.Text = "취소할 변경";
            modal.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Wait();
            Eq(model.Editor.Doc, previous, "이미지 편집 취소 시 문서 그대로");
            var replacementFile = window.StorageProvider.TryGetFileFromPathAsync(new Uri(Path.Combine(assets, "제주 바다.png")));
            Pump(() => replacementFile.IsCompleted);
            dialogs.Images = [replacementFile.Result!];
            model.ImageCommand();
            Pump(() => lifetime.Windows.OfType<ImageDialog>().Any());
            modal = lifetime.Windows.OfType<ImageDialog>().Single();
            Pump(() => modal.Preview.Source != null);
            var point = modal.ReplaceImage.TranslatePoint(new Rect(modal.ReplaceImage.Bounds.Size).Center, modal)!.Value;
            modal.MouseMove(point);
            modal.MouseDown(point, MouseButton.Left);
            modal.MouseUp(point, MouseButton.Left);
            Pump(() => modal.ApplyButton.IsEnabled && modal.Preview.Source?.Size.Width == 180);
            modal.Alt.Text = "교체한 그림";
            modal.Alt.Focus();
            modal.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Wait();
            Eq(model.Editor.Current.Image?.Alt, "교체한 그림", "교체와 대체 텍스트 적용");
            Eq(model.Editor.Current.Image?.Data.Length, bytes.Length, "교체한 파일 적용");
            model.Editor.Undo();
            Eq(model.Editor.Doc, previous, "한 번에 교체와 설명 편집 실행 취소");
            var clipboard = new DataTransfer();
            var item = new DataTransferItem();
            item.SetBitmap(new Bitmap(imagePath));
            clipboard.Add(item);
            window.Clipboard!.SetDataAsync(clipboard).GetAwaiter().GetResult();
            model.New();
            Wait();
            window.KeyPressQwerty(PhysicalKey.V, ctrl);
            Wait();
            Eq(model.Editor.Doc.Blocks[0].Image?.Alt, "스크린샷", "클립보드 비트맵 Ctrl+V");
            using (window.CaptureRenderedFrame()) { }
            Pump(() => surface.GetTextBounds(0, 1).Height > 100);
            var large = surface.GetTextBounds(0, 1);
            Eq(large.Width <= 710 && large.Height == Math.Ceiling(large.Width / 2), true, "본문 너비 안에서 비율 유지");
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
            model.Open();
            Wait();
            using (window.CaptureRenderedFrame()) { }
            Pump(() => surface.GetTextBounds(0, 1).Height > 62);
            Eq(Markdown.Write(model.Editor.Doc), missing, "읽을 수 없는 이미지의 설명과 원래 주소 보존");
            model.New();
            Wait();
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow).Surface.Focus();
            root.Delete(true);
        }
    }
}
