using System.Diagnostics;
using System.IO.Pipes;
using Mica;
using static Checks;

internal static class WindowManagement
{
    private sealed class Files : IDocumentDialogs
    {
        internal string? Path;
        internal bool Discard;
        internal int Prompts;
        public Task<DocumentFile?> Open() => Task.FromResult(Path == null ? null : DocumentFile.Local(Path));
        public Task<DocumentFile?> SaveAs(string name) => Open();
        public Task<bool> ConfirmDiscard() { Prompts++; return Task.FromResult(Discard); }
        public Task<IReadOnlyList<StorageFile>> PickImages(bool multiple) => Task.FromResult<IReadOnlyList<StorageFile>>([]);
    }

    private static void Send(string folder, string pipe, params string[] args)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { WorkingDirectory = folder, UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(info.FileName) == "dotnet")
            info.ArgumentList.Add(typeof(WindowManagement).Assembly.Location);
        info.ArgumentList.Add("--send-window-request");
        info.ArgumentList.Add(pipe);
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var child = Process.Start(info)!;
        WaitForUi(() => child.HasExited);
        Eq(child.ExitCode, 0, "다른 작업 폴더에서 실행한 프로세스가 요청을 전달하고 종료");
    }

    internal static void Run(DesktopApplicationLifetime lifetime, KeyModifiers ctrl, bool ipc)
    {
        var root = Directory.CreateTempSubdirectory("Mica-Windows-");
        var original = lifetime.Windows.ToArray();
        MainWindow[] Views() => lifetime.Windows.Except(original).Select(w => w.Content).OfType<MainWindow>().ToArray();
        void Key(MainWindow view, PhysicalKey key)
        {
            view.KeyDown(key, ctrl);
            if (!view.Window.IsClosed) view.KeyUp(key, ctrl);
        }

        string one = Path.Combine(root.FullName, "문서 1.md");
        string two = Path.Combine(root.FullName, "문서 2.md");
        string copy = Path.Combine(root.FullName, "사본.md");
        File.WriteAllText(one, "하나");
        File.WriteAllText(two, "둘");
        string pipe = "Test-" + Guid.NewGuid().ToString("N")[..12];
        string setting = Path.Combine(root.FullName, "원격 이미지 설정");
        var manager = new DocumentWindows(() => new RemoteImageSource(setting), root.CreateSubdirectory("복구").FullName);
        var files = new Files { Path = two };
        try
        {
            Eq(System.Text.Encoding.UTF8.GetByteCount(SingleInstance.PipeName), 17, "접두사와 해시를 합친 파이프 이름 길이");
            var options = StartupOptions.Parse(["--trace-pointer", one, "--software", "--", "--software"]);
            Eq((options.Trace, options.Software, options.Paths.Length, options.Paths[1]),
                (true, true, 2, Path.GetFullPath("--software")), "실행 옵션과 파일 이름 구분");
            using var instance = ipc ? new SingleInstance(pipe) : null;
            if (instance != null)
            {
                Eq(instance.TryAcquire(), true, "첫 프로세스가 창 관리 잠금 획득");
                var dispatcher = lifetime.PlatformBackend!.Dispatcher;
                instance.Listen(paths => dispatcher.Post(() => manager.Request(paths)));
            }
            var first = manager.First([one, one]);
            first.Model.Dialogs = files;
            first.Show();
            WaitForUi(() => !first.Model.Busy);
            Eq((Views().Length, first.Model.Editor.Doc.Text), (1, "하나"), "시작 인자의 중복 파일은 한 창에 열기");
            first.Model.Editor.Insert("수정");
            var before = first.Model.Editor;
            Key(first, PhysicalKey.KeyN);
            var second = Views().Single(v => v != first);
            second.Model.Dialogs = files;
            Eq((second.Model.Editor.Doc.Text, second.Model.Dirty, files.Prompts), ("", false, 0), "새 창에 빈 문서");
            Eq((first.Model.Editor, first.Model.Dirty, first.Model.CanUndo), (before, true, true), "기존 창의 변경과 기록 유지");
            second.Model.LoadRemoteImages = true;
            Eq(first.Model.LoadRemoteImages, true, "이미지 자동 로딩 설정은 모든 문서에 적용");
            first.Model.LoadRemoteImages = false;
            Eq(second.Model.LoadRemoteImages, false, "다른 창에서도 외부 이미지 끄기");
            Key(second, PhysicalKey.KeyO);
            WaitForUi(() => !second.Model.Busy);
            Eq((Views().Length, second.Model.Editor.Doc.Text), (2, "둘"), "빈 창에서 파일 열기");
            first.Window.Activate();
            first.Click("OpenButton");
            Eq((Views().Length, first.Model.Editor, files.Prompts), (2, before, 0), "열린 파일을 선택해도 기존 편집 보존");
            Eq(second.Window.IsActive, true, "이미 열린 문서 창 활성화");
            first.Model.SaveCopy();
            WaitForUi(() => !first.Model.Busy);
            Eq((first.Model.Dirty, File.ReadAllText(two)), (true, "둘"), "다른 창의 파일로 덮어쓰기 방지");
            files.Path = copy;
            first.Model.SaveCopy();
            WaitForUi(() => !first.Model.Busy);
            Eq((manager.Find(copy), manager.Find(one)), (first, (MainWindow?)null), "다른 이름으로 저장하면 경로 이동");
            second.Model.Editor.Insert("유지");
            files.Path = one;
            Key(second, PhysicalKey.KeyO);
            WaitForUi(() => manager.Find(one)?.Model.Busy == false);
            var third = manager.Find(one)!;
            Eq((Views().Length, second.Model.Editor.Doc.Text, files.Prompts), (3, "유지둘", 0), "편집 중 파일 열기는 새 창 사용");
            third.Click("NewButton");
            var blank = Views().Single(v => v != first && v != second && v != third);
            Eq((blank.Model.FileName, blank.Model.Dirty, blank.Surface.IsFocused),
                ("제목 없음.md", false, true), "더하기 버튼으로 만든 빈 창에서 바로 입력 가능");
            third.Model.Editor.Select(0, 2);
            third.Model.Toggle(Mark.Bold);
            third.Model.Copy(false);
            WaitForUi(() => !third.Model.Busy);
            blank.Model.Paste(false);
            WaitForUi(() => !blank.Model.Busy);
            Eq(Markdown.Write(blank.Model.Editor.Doc), "**하나**", "창 사이 서식 있는 복사와 붙여넣기");
            third.Model.Undo();
            blank.Model.Undo();
            Key(blank, PhysicalKey.KeyW);
            WaitForUi(() => blank.Window.IsClosed);
            Eq(Views().Length, 3, "현재 창만 닫기");
            Key(second, PhysicalKey.KeyW);
            Eq((second.Window.IsClosed, files.Prompts, second.Model.Dirty), (false, 1, true), "닫기 취소 시 변경 유지");
            files.Discard = true;
            Key(second, PhysicalKey.KeyW);
            WaitForUi(() => second.Window.IsClosed);
            Eq(manager.Find(two) == null, true, "닫은 파일은 다시 열 수 있음");

            if (ipc)
            {
                // 전송 도중 종료된 클라이언트가 다음 요청을 막으면 안 된다.
                using (var broken = new NamedPipeClientStream(".", pipe, PipeDirection.InOut))
                {
                    broken.Connect(2000);
                    broken.WriteByte(1);
                }
                Send(root.FullName, pipe, "--software", Path.GetFileName(two), "./문서 2.md", "문서 1.md");
            }
            else manager.Request([two, two, one]);
            WaitForUi(() => manager.Find(two)?.Model.Busy == false);
            Eq((Views().Length, manager.Find(two)!.Model.Editor.Doc.Text), (3, "둘"), "상대 경로 전달 및 중복 요청 처리");
            Eq(third.Window.IsActive, true, "마지막으로 요청한 창으로 전환");
            if (ipc) Send(root.FullName, pipe);
            else manager.Request([]);
            WaitForUi(() => Views().Length == 4);
            Eq(Views().Count(v => v.Model.UntitledAndEmpty), 1, "인자 없이 재실행하면 새 빈 창");
            first.Close();
            Eq((Views().Length, third.Model.Editor.Doc.Text), (3, "하나"), "처음 열린 창을 닫아도 다른 문서 유지");
            if (ipc) Send(root.FullName, pipe, Path.GetFileName(copy));
            else manager.Request([copy]);
            WaitForUi(() => manager.Find(copy)?.Model.Busy == false);
            Eq((Views().Length, manager.Find(copy)!.Model.Editor.Doc.Text), (3, "수정하나"), "기존 앱의 빈 창을 재사용");

            string recovery = root.CreateSubdirectory("재시작").FullName;
            using (var draft = new RecoveryFile(Path.Combine(recovery, "이전.draft")))
                draft.Write(new(new(3, "원고.md", one, false, 0, 0), Markdown.Read("복구할 내용")));
            var restart = new DocumentWindows(() => new RemoteImageSource(), recovery);
            var startup = restart.First([one]);
            startup.Model.Dialogs = files;
            startup.Show();
            WaitForUi(() => lifetime.Windows.Any(w => w.Content is RecoveryDialog));
            restart.Request([two, one]);
            Eq(restart.Find(one) == null && restart.Find(two) == null, true, "복구 대화상자가 열린 동안 요청 대기");
            lifetime.Windows.Select(w => w.Content).OfType<RecoveryDialog>().Single().Click("OpenButton");
            WaitForUi(() => restart.Find(one)?.Model.Busy == false && restart.Find(two)?.Model.Busy == false);
            Eq((startup.Model.Editor.Doc.Text, startup.Model.Dirty), ("복구할 내용", true), "복구본을 원본 파일로 교체하지 않음");
            Eq((restart.Find(one)!.Model.Editor.Doc.Text, restart.Find(two)!.Model.Editor.Doc.Text),
                ("하나", "둘"), "복구 후 명령줄 파일과 대기 중인 파일을 따로 열기");
        }
        finally
        {
            files.Discard = true;
            foreach (var view in Views()) { view.Model.Dialogs = files; view.Close(); }
            PumpUi();
            lifetime.MainWindow!.Activate();
            ((MainWindow)lifetime.MainWindow.Content!).Surface.Focus();
            root.Delete(true);
        }
    }
}
