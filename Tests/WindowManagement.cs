using System.Diagnostics;
using System.IO.Pipes;
using Oonmo;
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

    private static void Placement(HeadlessScreens screens)
    {
        var original = screens.All.ToArray();
        var left = new Screen("왼쪽", new(-1600, 0, 1600, 1080), new(-1580, 40, 1580, 1040), 1.5, false);
        var manager = new DocumentWindows(() => new RemoteImageSource(), null);
        try
        {
            screens.SetScreens([.. original, left]);
            var first = manager.First([]);
            first.Show();
            var initial = first.Window.ClientSize;
            first.Window.Resize(new(800, 600));
            first.Window.Position = new(-820, 450);
            var edge = manager.New(first.Model);
            Eq((edge.Window.Position, edge.Window.ClientSize), (left.WorkingArea.TopLeft, new Size(800, 600)),
                "보조 화면 끝에서 작업 표시줄을 피해 왼쪽 위부터 다시 배치");
            first.Window.WindowState = WindowState.Maximized;
            var next = manager.New(first.Model);
            Eq((next.Window.CurrentScreen?.Name, next.Window.ClientSize, next.Window.WindowState),
                (left.Name, initial, WindowState.Normal), "최대화한 창에서 같은 화면에 기본 크기의 일반 창 열기");
            Eq(first.Window.WindowState, WindowState.Maximized, "기존 창의 최대화 유지");
            first.Close();
            next.Close();

            var small = new Rect(-800, 40, 800, 600);
            screens.SetScreens([.. original, new Screen("작은 화면", new(-800, 0, 800, 640), small, 1, false)]);
            edge.Window.Position = small.TopLeft;
            for (int i = 0; i < 3; i++)
            {
                var child = manager.New(edge.Model);
                var p = child.Window.GetPlacement();
                Eq(p.Position != edge.Window.Position && p.Position.X >= small.Left && p.Position.Y >= small.Top &&
                    p.Position.X + p.Size.Width <= small.Right && p.Position.Y + p.Size.Height <= small.Bottom,
                    true, "작업 영역을 채운 창에서도 연속으로 연 창이 직전 창과 구분되고 화면 안에 들어옴");
                edge.Close();
                edge = child;
            }
            edge.Close();
        }
        finally { screens.SetScreens(original); }
    }

    private static void Restore(HeadlessScreens screens, string folder)
    {
        var path = Path.Combine(folder, "설정", "window.json");
        var original = screens.All.ToArray();
        var left = new Screen("왼쪽", new(-1600, 0, 1600, 1080), new(-1580, 40, 1580, 1040), 1.5, false);
        DocumentWindows Start() => new(() => new RemoteImageSource(), null, settings: new(path, screens));
        MainWindow Open(DocumentWindows app)
        {
            var first = app.First([]);
            first.Show();
            return first;
        }
        try
        {
            screens.SetScreens([.. original, left]);
            var app = Start();
            var first = Open(app);
            Eq(first.Window.StartupLocation, WindowStartupLocation.CenterScreen, "저장된 위치가 없으면 중앙에서 시작");
            var last = app.New(first.Model);
            first.Close();
            Eq(File.Exists(path), false, "다른 문서 창이 남아 있으면 설정을 기록하지 않음");
            var files = new Files();
            last.Model.Dialogs = files;
            last.Model.Editor.Insert("편집 중");
            last.Close();
            Eq((last.Window.IsClosed, File.Exists(path)), (false, false), "닫기 취소 시 설정을 기록하지 않음");
            files.Discard = true;
            last.Native.SendPositionChanged(new(-1300, 140));
            last.Native.SetClientSize(new(800, 570));
            PumpUi();
            last.Close();
            WaitForUi(() => last.Window.IsClosed);

            var normal = Open(Start());
            Eq(normal.Window.GetPlacement(), new WindowPlacement(new(-1300, 140), new(800, 570), WindowState.Normal),
                "마지막으로 닫은 문서 창의 위치와 크기를 보조 화면에 복원");
            normal.Native.SendPositionChanged(new(-1400, 95));
            normal.Native.SetClientSize(new(900, 680));
            PumpUi();
            normal.Native.SendStateChanged(WindowState.Maximized);
            normal.Native.SendPositionChanged(left.WorkingArea.TopLeft);
            normal.Native.SetClientSize(left.WorkingArea.Size);
            PumpUi();
            normal.Close();

            var restarted = Start();
            var maximized = Open(restarted);
            Eq(maximized.Window.WindowState, WindowState.Maximized, "최대화된 상태로 재시작");
            var child = restarted.New(maximized.Model);
            Eq(child.Window.WindowState, WindowState.Normal, "저장된 최대화 상태는 첫 창에만 적용");
            child.Close();
            maximized.Close();
            var again = Open(Start());
            Eq(again.Window.WindowState, WindowState.Maximized, "최대화한 채 다시 종료해도 상태 유지");
            again.Window.WindowState = WindowState.Normal;
            PumpUi();
            Eq(again.Window.GetPlacement(), new WindowPlacement(new(-1400, 95), new(900, 680), WindowState.Normal),
                "최대화 해제 시 최대화 직전의 위치와 크기로 복귀");
            again.Close();

            var toMinimize = Open(Start());
            var beforeMaximize = toMinimize.Window.GetPlacement();
            toMinimize.Native.SendStateChanged(WindowState.Maximized);
            toMinimize.Native.SendStateChanged(WindowState.Minimized);
            toMinimize.Close();

            var resumed = Open(Start());
            Eq(resumed.Window.WindowState, WindowState.Maximized, "최대화 후 최소화한 채 닫아도 최대화 상태로 복원");
            resumed.Native.SendStateChanged(WindowState.Minimized);
            resumed.Close();

            var restored = Open(Start());
            Eq(restored.Window.WindowState, WindowState.Maximized, "최대화로 열린 창을 바로 최소화하고 닫아도 최대화 유지");
            restored.Native.SendStateChanged(WindowState.Normal);
            PumpUi();
            Eq(restored.Window.GetPlacement(), beforeMaximize,
                "최소화한 채 닫은 창도 최대화 해제 시 원래 위치와 크기로 복귀");
            restored.Native.SendStateChanged(WindowState.Minimized);
            restored.Close();

            var reduced = new Rect(-1200, 120, 1200, 800);
            screens.SetScreens([.. original, new Screen("왼쪽", new(-1200, 0, 1200, 920), reduced, 1.5, false)]);
            var clamped = Open(Start());
            Eq(clamped.Window.WindowState, WindowState.Normal, "최대화를 해제한 뒤 최소화하고 닫으면 일반 창으로 복원");
            Eq((clamped.Window.Position, clamped.Window.ClientSize), (reduced.TopLeft, new Size(900, 680)),
                "기존 화면이 작아져도 창이 들어가면 크기를 유지하고 벗어난 위치만 보정");
            clamped.Native.SendStateChanged(WindowState.Minimized);
            clamped.Close();

            var work = new Rect(20, 35, 780, 565);
            screens.SetScreens([new Screen("주 화면", new(0, 0, 800, 600), work, 1, true)]);
            var moved = Open(Start());
            var p = moved.Window.GetPlacement();
            Eq(p.State, WindowState.Normal, "최소화한 채 닫아도 다음 실행에서 창 표시");
            Eq(p.Position.X >= work.Left && p.Position.Y >= work.Top &&
                p.Position.X + p.Size.Width <= work.Right && p.Position.Y + p.Size.Height <= work.Bottom,
                true, "보조 화면을 분리하고 해상도를 낮추면 주 화면의 작업 영역에 맞춤");
            moved.Close();

            File.WriteAllText(path, "{");
            var fallback = Open(Start());
            Eq(fallback.Window.StartupLocation, WindowStartupLocation.CenterScreen, "손상된 창 설정은 무시하고 기본 배치");
            fallback.Close();
        }
        finally { screens.SetScreens(original); }
    }

    private static void RelativeLinks(DirectoryInfo root, DocumentWindows manager, KeyModifiers ctrl)
    {
        string folder = root.CreateSubdirectory("docs").FullName;
        string index = Path.Combine(folder, "목차.md");
        string path = Path.Combine(folder, "안내.md");
        File.WriteAllText(index, "[안내](./안내.md) [옆](안내.md) [상위](../docs/안내.md) [없음](없는.md) [자신](목차.md)");
        File.WriteAllText(path, "원본");
        var source = manager.New();
        var model = source.Model;
        model.Dialogs = new TestDialogs();
        int launched = 0;
        model.LaunchUri = _ => { launched++; return Task.FromResult(true); };
        void Follow(string label)
        {
            int at = model.Editor.Doc.Text.IndexOf(label, StringComparison.Ordinal);
            var point = ToWindow(source.Surface, source.Surface.GetTextBounds(at, 1).Center);
            source.Window.Activate();
            source.MouseMove(point, ctrl);
            Eq(model.Message.Contains("+클릭"), true, "상대 경로 링크에 열기 안내");
            source.MouseDown(point, ctrl);
            source.MouseUp(point, ctrl);
            WaitForUi(() => !model.Busy);
        }

        model.Editor.Paste("[안내](./안내.md)");
        Follow("안내");
        Eq((model.Message.Contains("저장"), model.Dirty), (true, true), "기준 폴더가 없으면 저장 안내와 원고 유지");
        model.OpenFile(DocumentFile.Local(index));
        WaitForUi(() => !model.Busy);
        model.Editor.Insert("수정 ");
        var before = model.Editor.Doc;
        Follow("없음");
        Eq(model.Message.Contains("찾을 수 없"), true, "연결한 파일이 없으면 원래 창에 안내");
        Follow("안내");
        WaitForUi(() => manager.Find(path)?.Model.Busy == false);
        var target = manager.Find(path)!;
        target.Model.Dialogs = new TestDialogs();
        Eq((target != source, target.Model.Editor.Doc.Text), (true, "원본"), "같은 폴더의 문서를 새 창에 열기");
        target.Model.Editor.Insert("편집");
        foreach (string label in new[] { "옆", "상위", "안내" })
        {
            Follow(label);
            Eq((target.Window.IsActive, target.Model.Editor.Doc.Text, target.Model.Dirty),
                (true, "편집원본", true), "같은 경로는 저장 전 편집을 유지하고 해당 창 활성화");
        }
        Follow("자신");
        Eq((model.Editor.Doc, model.Dirty, launched), (before, true, 0), "원본 변경 유지와 브라우저 호출 방지");
        target.Close();
        source.Close();
    }

    internal static void Run(DesktopApplicationLifetime lifetime, KeyModifiers ctrl, bool ipc)
    {
        var root = Directory.CreateTempSubdirectory("Oonmo-Windows-");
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
            var screens = (HeadlessScreens)lifetime.PlatformBackend!.Screens!;
            Placement(screens);
            Restore(screens, root.FullName);
            RelativeLinks(root, manager, ctrl);
            Eq(Views().Length, 0, "링크를 따라간 두 창 외에 빈 창이나 중복 창이 남지 않음");
            Eq(System.Text.Encoding.UTF8.GetByteCount(SingleInstance.PipeName), 18, "접두사와 해시를 합친 파이프 이름 길이");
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
            Eq((first.Get("AppName").TextContent, first.Window.Title), ("oonmo", "문서 1.md — oonmo"), "앱 이름과 창 제목");
            Eq(first.Native.Icon is { Width: 256, Height: 256, IsDisposed: false }, true, "새 창에 내장 아이콘 적용");
            first.Model.Editor.Insert("수정");
            var before = first.Model.Editor;
            first.Window.Resize(new(840, 620));
            first.Window.Position = new(100, 80);
            var placement = first.Window.GetPlacement();
            Key(first, PhysicalKey.KeyN);
            var second = Views().Single(v => v != first);
            Eq((second.Window.Position, second.Window.ClientSize), (new Point(132, 112), placement.Size),
                "Ctrl+N은 기존 창 크기를 유지하고 오른쪽 아래로 이동");
            Eq(first.Window.GetPlacement(), placement, "기존 창의 위치와 크기 보존");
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
            Eq(second.Window.Position, new Point(132, 112), "빈 창 재사용과 열린 창 활성화 시 위치 유지");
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
            Eq(third.Window.Position, new Point(164, 144), "다른 파일을 여는 새 창도 같은 간격으로 이동");
            Eq((Views().Length, second.Model.Editor.Doc.Text, files.Prompts), (3, "유지둘", 0), "편집 중 파일 열기는 새 창 사용");
            third.Click("NewButton");
            var blank = Views().Single(v => v != first && v != second && v != third);
            Eq(blank.Window.Position, new Point(196, 176), "더하기 버튼도 직전 문서 창 기준으로 이동");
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
