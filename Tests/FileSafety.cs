using System.IO.Compression;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mica;
using static Checks;

static class FileSafety
{
    public static void Model()
    {
        var folder = Directory.CreateTempSubdirectory("Mica-Save-");
        try
        {
            string path = Path.Combine(folder.FullName, "공백 있는 이름.md");
            byte[] original = Encoding.UTF8.GetBytes("\uFEFF# 제목\r\n\r\n글");
            string version = LocalDocument.Save(path, original, null).GetAwaiter().GetResult();
            Eq(File.ReadAllBytes(path).SequenceEqual(original), true, "새 문서의 바이트 보존");
            Eq(version, LocalDocument.VersionAt(path), "저장 기준과 실제 파일 일치");
            foreach (bool faultAtWrite in new[] { true, false })
            {
                try
                {
                    AtomicFile.Write(path, stream =>
                    {
                        stream.Write("incomplete"u8);
                        if (faultAtWrite) throw new IOException();
                    }, _ => throw new IOException());
                    throw new Exception("오류가 전달되지 않았습니다.");
                }
                catch (IOException) { }
                Eq(File.ReadAllBytes(path).SequenceEqual(original), true, "쓰기나 교체가 실패하면 기존 파일 유지");
                Eq(folder.GetFiles().Length, 1, "실패한 임시 파일 정리");
            }
            var time = File.GetLastWriteTimeUtc(path);
            File.WriteAllText(path, "\uFEFF# 제목\r\n\r\n외");
            File.SetLastWriteTimeUtc(path, time);
            ExpectConflict(path, version);
            Eq(File.ReadAllText(path), "# 제목\r\n\r\n외", "같은 시각과 같은 길이의 변경도 감지");
            File.Delete(path);
            ExpectConflict(path, version);
            Eq(File.Exists(path), false, "삭제된 파일을 몰래 되살리지 않음");
            File.WriteAllBytes(path, original);
            ExpectConflict(path, null);
            var a = LocalDocument.Save(path, "first"u8.ToArray(), version);
            var b = LocalDocument.Save(path, "second"u8.ToArray(), version);
            try { Task.WhenAll(a, b).GetAwaiter().GetResult(); }
            catch (FileConflictException) { }
            Eq(a.IsCompletedSuccessfully ^ b.IsCompletedSuccessfully, true, "동시 저장 한 건만 반영");
            Eq(File.ReadAllText(path), a.IsCompletedSuccessfully ? "first" : "second", "충돌로 원본 훼손 없음");
            Eq(folder.GetFiles().Length, 1, "충돌 후 임시 파일 정리");

            const string raw = "#   제목\r\n\r\n*   **서식**  \r\n    줄\r\n\r\n| 이름 | 그림 |\r\n| :-- | --: |\r\n| 한글 | <img src='img/a.png' width='53' title='제목'> |\r\n\r\n~~~cs\r\n코드";
            var document = ImageStore.Bind(Markdown.Read(raw), Files.At(path));
            using var memory = new MemoryStream();
            using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, true)) RecoveryFormat.Write(zip, document);
            using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
            var restored = RecoveryFormat.Read(archive);
            Eq(Markdown.Write(restored), raw, "표 구분선, 목록 원문, 코드 펜스, 줄 끝 복원");
            Eq(restored.Blocks.SelectMany(b => b.Content.Images()).Single().Image,
                document.Blocks.SelectMany(b => b.Content.Images()).Single().Image, "그림 제목, 너비와 기준 문서 복원");
            Eq(restored.Blocks.SelectMany(b => b.Content.Styles).SequenceEqual(
                document.Blocks.SelectMany(b => b.Content.Styles)), true, "편집 가능한 서식 속성 복원");
        }
        finally { folder.Delete(true); }
    }

    private static void ExpectConflict(string path, string? expected)
    {
        try { LocalDocument.Save(path, "changed"u8.ToArray(), expected).GetAwaiter().GetResult(); }
        catch (FileConflictException e) { Eq(e.Version, LocalDocument.VersionAt(path), "충돌한 파일 상태"); return; }
        throw new Exception("원본 파일 변경을 감지하지 못했습니다.");
    }

    private sealed class Files : IDocumentDialogs
    {
        internal string? Source;
        internal string? Target;
        internal bool Discard = true;

        internal static DocumentFile? At(string? path) => path == null ? null :
            new(Path.GetFileName(path), () => throw new Exception("로컬 파일은 경로로 읽습니다."),
                () => throw new Exception("원본 스트림 직접 쓰기 금지"), LocalPath: path);

        public Task<DocumentFile?> Open() => Task.FromResult(At(Source));
        public Task<DocumentFile?> SaveAs(string name) => Task.FromResult(At(Target));
        public Task<bool> ConfirmDiscard() => Task.FromResult(Discard);
        public Task<IReadOnlyList<IStorageFile>> PickImages(bool multiple) => Task.FromResult<IReadOnlyList<IStorageFile>>([]);
    }

    private static void Pump(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            if (ready()) return;
            Thread.Sleep(10);
        } while (timer.Elapsed < TimeSpan.FromSeconds(12));
        throw new TimeoutException("파일 안전성 검사 대기 시간 초과");
    }

    private static void Click(Control control)
    {
        var top = TopLevel.GetTopLevel(control)!;
        var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, top)!.Value;
        top.MouseMove(point);
        top.MouseDown(point, MouseButton.Left);
        top.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    public static void Window(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        var root = Directory.CreateTempSubdirectory("Mica-FileUI-");
        var folder = root.CreateSubdirectory("복구").FullName;
        string path = Path.Combine(root.FullName, "문서.md");
        string copy = Path.Combine(root.FullName, "사본.md");
        var files = new Files { Source = path };
        var win = new MainWindow(new RemoteImageSource(), folder);
        var model = win.Model;
        model.Dialogs = files;
        win.Show();
        void Wait() => Pump(() => !model.Busy);
        try
        {
            Wait();
            File.WriteAllText(path, "\uFEFF# 제목\r\n\r\n본문");
            model.Open();
            Wait();
            model.Editor.Move(model.Editor.Doc.Text.Length);
            model.Editor.Insert(" 수정");
            model.Save();
            Wait();
            Eq(model.Dirty, false, "로컬 파일 저장 후 변경 상태 해제");
            Eq(Encoding.UTF8.GetString(File.ReadAllBytes(path)), "\uFEFF# 제목\r\n\r\n본문 수정", "로컬 저장에서 BOM과 CRLF 유지");
            model.Editor.Insert(" 중");
            var before = model.Editor.Doc;
            var attributes = File.GetAttributes(path);
            try
            {
                File.SetAttributes(path, attributes | FileAttributes.ReadOnly);
                model.Save();
                Wait();
                Eq(model.Dirty && model.Message.Contains("읽기 전용"), true, "쓰기 거부 시 오류와 미저장 상태 유지");
                Eq(File.ReadAllText(path), "# 제목\r\n\r\n본문 수정", "읽기 전용 파일 보호");
            }
            finally { File.SetAttributes(path, attributes); }
            File.WriteAllText(path, "외부에서 고침");
            Pump(() => model.HasFileWarning);
            Eq(win.ReloadButton.IsVisible && !model.FileMissing, true, "외부 변경 안내 표시");
            model.Save();
            Wait();
            Eq(File.ReadAllText(path), "외부에서 고침", "외부에서 변경한 문서 보호");
            Eq((model.Editor.Doc, model.Dirty), (before, true), "충돌 시 내 편집 내용 보존");
            files.Target = path;
            model.SaveDocument(true);
            Wait();
            Eq(File.ReadAllText(path), "외부에서 고침", "같은 경로로 다른 이름 저장 시 충돌 확인");
            files.Discard = false;
            Click(win.ReloadButton);
            Wait();
            Eq(model.Editor.Doc, before, "다시 열기 취소 시 편집 유지");
            files.Target = copy;
            Click(win.CopyButton);
            Wait();
            Eq(File.ReadAllText(copy), Markdown.Write(before), "편집한 내용을 별도 파일에 저장");
            Eq(File.ReadAllText(path), "외부에서 고침", "사본 저장 후에도 원본 보호");
            Eq(model.HasFileWarning, false, "사본으로 전환 후 충돌 해제");
            File.Delete(copy);
            model.Save();
            Wait();
            Eq((File.Exists(copy), model.FileMissing), (false, true), "삭제 시 명시적 복원 대기");
            File.WriteAllText(copy, "새 파일");
            model.Recreate();
            Wait();
            Eq(File.ReadAllText(copy), "새 파일", "삭제 후 다시 생긴 파일 보호");
            files.Discard = true;
            model.Reload();
            Wait();
            Eq((model.Editor.Doc.Text, model.Dirty, model.HasFileWarning), ("새 파일", false, false), "외부 버전 다시 읽기");
            File.Delete(copy);
            Pump(() => model.FileMissing);
            Eq(model.Message, "원본 확인 필요", "원본이 없으면 저장 완료 상태도 해제");
            Click(win.RecreateButton);
            Wait();
            Eq(File.ReadAllText(copy), "새 파일", "삭제된 경로에 명시적으로 다시 만들기");
            CheckRecovery(win, lifetime, files, folder, root.FullName);
        }
        finally
        {
            win.Close();
            Dispatcher.UIThread.RunJobs();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow).Surface.Focus();
            root.Delete(true);
        }
    }

    private static void CheckRecovery(MainWindow win, IClassicDesktopStyleApplicationLifetime lifetime,
        Files files, string folder, string root)
    {
        var model = win.Model;
        string Draft() => Directory.EnumerateFiles(folder, "*.draft").Single();
        bool HasDraft() => Directory.EnumerateFiles(folder, "*.draft").Any();
        void Wait() => Pump(() => !model.Busy);
        model.New();
        Wait();
        model.Editor.Insert("복원할 글");
        model.Editor.Enter();
        using var bitmap = new RenderTargetBitmap(new PixelSize(128, 64));
        bitmap.Render(win.Surface);
        var picture = ImageStore.Screenshot(bitmap) with { Width = 80 };
        model.Editor.InsertImages([picture, picture]);
        model.Editor.Move(model.Editor.Doc.Text.Length);
        model.Editor.Enter();
        var before = model.Editor.Doc;
        model.Editor.Compose("ㅎ", 1, 1);
        Pump(HasDraft);
        Eq(Directory.GetDirectories(root, "*.assets").Length, 0, "복구 기록은 문서 옆에 그림을 만들지 않음");
        string draft = Draft();
        using (var zip = ZipFile.OpenRead(draft))
            Eq(zip.Entries.Count(e => e.FullName.StartsWith("images/")), 1, "같은 미저장 이미지의 바이트 공유");
        using (var other = new RecoveryStore(folder, _ => { }))
        {
            var found = other.Find();
            Pump(() => found.IsCompleted);
            Eq(found.Result.Count, 0, "다른 창에서 사용 중인 복구본 제외");
        }
        string restart = Directory.CreateDirectory(Path.Combine(root, "재시작")).FullName;
        string recovered = Path.Combine(restart, "unfinished.draft");
        File.Copy(draft, recovered);
        string broken = Path.Combine(restart, "broken.draft");
        File.WriteAllText(broken, "손상된 파일");
        model.Editor.CancelComposition();
        files.Discard = false;
        model.New();
        Wait();
        Eq(HasDraft(), true, "버리기를 취소하면 복구본 유지");
        files.Discard = true;
        files.Source = Path.Combine(root, "잘못된 인코딩.md");
        File.WriteAllBytes(files.Source, [0xff]);
        model.Open();
        Wait();
        Eq((model.Editor.Doc, HasDraft()), (before, true), "열기 실패 시 기존 문서와 복구본 보존");
        files.Source = null;
        model.Open();
        Wait();
        Eq(HasDraft(), true, "열기 대화상자 취소 시에도 복구본 유지");
        model.New();
        Wait();
        Eq(HasDraft(), false, "명시적으로 버리면 복구본 제거");

        var later = new MainWindow(new RemoteImageSource(), restart);
        later.Show();
        Pump(() => lifetime.Windows.OfType<RecoveryDialog>().Any());
        var prompt = lifetime.Windows.OfType<RecoveryDialog>().Single();
        Click(prompt.RemoveButton);
        Eq(File.Exists(recovered), true, "삭제 확인 전에는 복구본 보존");
        Click(prompt.LaterButton);
        Pump(() => !later.Model.Busy);
        Eq(later.Model.Message.Contains("읽을 수 없는 복구"), true, "손상된 복구본은 알리고 정상 복구본만 제시");
        Eq(File.Exists(broken) && File.Exists(recovered), true, "나중에 복구를 선택하면 두 파일 모두 보존");
        later.Close();
        Dispatcher.UIThread.RunJobs();

        var window = new MainWindow(new RemoteImageSource(), restart);
        var next = window.Model;
        var target = new Files();
        next.Dialogs = target;
        window.Show();
        try
        {
            Pump(() => lifetime.Windows.OfType<RecoveryDialog>().Any());
            var dialog = lifetime.Windows.OfType<RecoveryDialog>().Single();
            Eq(dialog.Drafts.Items.Count, 1, "이전 실행의 복구본 제시");
            Click(dialog.OpenButton);
            Pump(() => !next.Busy);
            Eq(next.Dirty, true, "복구 문서는 미저장 상태");
            Eq(next.Editor.Doc.Text, before.Text, "마지막 빈 문단까지 복구하고 임시 조합 글자는 제외");
            Eq(next.Editor.Caret, before.Text.Length, "조합 전 캐럿 복원");
            var pictures = next.Editor.Doc.Blocks.SelectMany(b => b.Content.Images()).ToArray();
            Eq(pictures.Length, 2, "미저장 이미지 두 개 복구");
            Eq(pictures.All(item => item.Image.Width == 80 && item.Image.Data.SequenceEqual(picture.Data)), true,
                "이미지 너비와 원본 데이터 유지");
            next.Save();
            Pump(() => !next.Busy);
            Eq(File.Exists(recovered) && next.Dirty, true, "복구본의 첫 저장 취소 시 원본 유지");
            target.Target = Path.Combine(root, "저장한 복구본.md");
            next.Save();
            Pump(() => !next.Busy);
            Eq(next.Dirty, false, "복구본 저장 완료");
            Eq(File.Exists(recovered), false, "저장 성공 후 복구본 제거");
            Eq(Directory.GetFiles(Path.Combine(root, "저장한 복구본.assets")).Length, 1, "복원한 그림은 실제 저장 시 기록");
            Eq(File.ReadAllText(target.Target).Contains(Uri.EscapeDataString("저장한 복구본.assets") + "/"), true,
                "복구 시 선택한 문서 이름으로 이미지 경로 확정");
            Eq(File.ReadAllText(target.Target).Contains("width=\"80\""), true, "복구 후 편집 가능한 이미지 크기 유지");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            win.Activate();
        }
    }
}
