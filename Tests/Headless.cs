global using AwAUI;
global using AwAUI.Graphics;
global using AwAUI.Headless;
global using AwAUI.Imaging;
global using AwAUI.Platform;
global using AwAUI.UI;
global using static Headless;
using AwAUI.Desktop;
using Oonmo;

// 실제 데스크톱과 동일한 창 수명, 입력 전달, 배치와 그리기를 사용한다.
internal static class Headless
{
    private static readonly HeadlessPlatform Platform = new();
    private static TimeSpan time = TimeSpan.FromSeconds(1);
    private static PointerButtons buttons;
    private static bool pumping;
    private static Exception? failure;

    private sealed class TestApp(Action<DesktopApplicationLifetime, MainWindow> test) : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            var desktop = (DesktopApplicationLifetime)Lifetime!;
            var main = new MainWindow(new RemoteImageSource());
            desktop.MainWindow = main.Window;
            desktop.WindowOpened += w =>
            {
                w.Host!.Root.UnhandledError += error => throw error.Exception;
                if (w != main.Window) return;
                Headless.Platform.Dispatcher.Post(() =>
                {
                    try { PumpUi(); test(desktop, main); }
                    catch (Exception ex) { failure = ex; }
                    finally { Headless.Platform.Exit(); }
                });
            };
        }
    }

    public static void RunDesktop(Action<DesktopApplicationLifetime, MainWindow> test)
    {
        var builder = AwAppBuilder.Create().UsePlatform(Platform).UseSoftwareRenderer();
        int code = builder.RunApplication(new TestApp(test));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        if (code != 0) throw new Exception($"헤드리스 앱 종료 코드 {code}");
    }

    public static void PumpUi()
    {
        if (pumping) return;
        pumping = true;
        try { Platform.RunFrame(); }
        finally { pumping = false; }
    }

    public static void WaitForUi(Func<bool> ready)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            PumpUi();
            if (ready()) return;
            Thread.Sleep(5);
        } while (timer.Elapsed < TimeSpan.FromSeconds(8));
        throw new TimeoutException("창의 비동기 작업이 끝나지 않았습니다.");
    }

    private static Element? Find(Element parent, string id)
    {
        if (parent.Id == id) return parent;
        for (var child = parent.FirstChild; child != null; child = child.NextSibling)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    public static WindowView Owner(Element control) => (WindowView)control.Root!.Host!.TopLevel!.Content!;
    public static Point Center(Element control) => control.GetBoundingClientRect().Center;
    public static Point ToWindow(EditorSurface surface, Point point) => surface.Bounds.TopLeft + point;

    public static Bitmap SampleImage(EditorSurface surface, int width, int height)
    {
        using var frame = surface.Element!.CaptureSnapshot(1)!;
        var image = new Bitmap(new(width, height), frame.Format);
        image.Clear(Color.FromRgb(255, 255, 255));
        int bytes = Math.Min(width, frame.Width) * 4;
        for (int y = 0; y < Math.Min(height, frame.Height); y++)
            frame.GetRow(y)[..bytes].CopyTo(image.GetRow(y));
        return image;
    }

    // 하나의 편집 영역을 재사용하는 검사는 창 명령과 분리해 입력 문서를 준비한다.
    extension(MainWindowViewModel model)
    {
        internal void Blank()
        {
            model.Edit(() => model.SetDocument(null, Markdown.Read("")));
            PumpUi();
        }

        internal void LoadFixture()
        {
            if (model.Dialogs.Open().GetAwaiter().GetResult() is { } target) model.OpenFile(target);
            PumpUi();
        }
    }

    extension(WindowView view)
    {
        public HeadlessWindow Native => (HeadlessWindow)view.Host.Window;
        public HeadlessTextInput Ime => view.Native.HeadlessTextInput;
        public Clipboard Clipboard => view.Host.Root.Input.Clipboard!;
        public Element Get(string id)
        {
            PumpUi();
            return Find(view.Host.Root.RootElement!, id) ?? throw new Exception("요소를 찾을 수 없습니다. " + id);
        }
        public bool Visible(string id)
        {
            PumpUi();
            return !view.Window.IsClosed && Find(view.Host.Root.RootElement!, id)?.IsVisible == true;
        }
        public InputElement Input(string id) => (InputElement)view.Get(id);
        public void Fill(string id, string value)
        {
            var field = view.Input(id);
            field.Focus();
            field.SelectAll();
            if (value.Length == 0) view.KeyDown(PhysicalKey.Backspace);
            else view.TextInput(value);
        }
        public void Click(string id)
        {
            var p = Center(view.Get(id));
            view.MouseMove(p);
            view.MouseDown(p);
            view.MouseUp(p);
        }
        public void Show() { view.Window.Show(); PumpUi(); }
        public void Close() { view.Window.Close(); PumpUi(); }
        public Bitmap Capture()
        {
            PumpUi();
            return view.Host.CaptureSnapshot((float)view.Native.RenderScale) ?? throw new Exception("화면 캡처 실패");
        }
        public void SetScale(double scale)
        {
            view.Native.SetClientSizeAndScale(view.Native.ClientSize, scale);
            PumpUi();
        }
        public void Resize(float width)
        {
            view.Native.SetClientSize(new(width, view.Native.ClientSize.Height));
            PumpUi();
        }
        public void KeyDown(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            view.Native.SendKey(new(RawKeyEventType.Down, key, modifiers, false, 0, time += TimeSpan.FromMilliseconds(25)));
            PumpUi();
        }
        public void KeyUp(PhysicalKey key, KeyModifiers modifiers = KeyModifiers.None)
        {
            view.Native.SendKey(new(RawKeyEventType.Up, key, modifiers, false, 0, time += TimeSpan.FromMilliseconds(25)));
            PumpUi();
        }
        public void TextInput(string text)
        {
            view.Native.SendText(text);
            PumpUi();
        }
        public void MouseMove(Point point, KeyModifiers modifiers = KeyModifiers.None) =>
            view.Pointer(RawPointerEventType.Move, point, modifiers);
        public void MouseDown(Point point, KeyModifiers modifiers = KeyModifiers.None) =>
            view.Pointer(RawPointerEventType.Down, point, modifiers);
        public void MouseUp(Point point, KeyModifiers modifiers = KeyModifiers.None) =>
            view.Pointer(RawPointerEventType.Up, point, modifiers);
        public void RightClick(Point point)
        {
            view.Pointer(RawPointerEventType.Down, point, KeyModifiers.None, PointerButtons.Right);
            view.Pointer(RawPointerEventType.Up, point, KeyModifiers.None, PointerButtons.Right);
        }
        private void Pointer(RawPointerEventType type, Point point, KeyModifiers modifiers, PointerButtons button = PointerButtons.Left)
        {
            if (type != RawPointerEventType.Move)
                buttons = type == RawPointerEventType.Down ? button : PointerButtons.None;
            view.Native.SendPointer(new(type, PointerType.Mouse, 1, point,
                type == RawPointerEventType.Move ? PointerButtons.None : button,
                buttons, modifiers, time += TimeSpan.FromMilliseconds(40)));
            PumpUi();
        }
        public void Wheel(Point point, float pixels, float horizontal = 0, KeyModifiers modifiers = KeyModifiers.None)
        {
            view.Native.SendPointer(RawPointerEvent.CreateWheel(point, -horizontal, -pixels, WheelDeltaMode.Pixel, true,
                default, default, default, modifiers, time += TimeSpan.FromMilliseconds(40), PointerType.Mouse, 1));
            PumpUi();
        }
    }
}
