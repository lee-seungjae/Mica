using System.Runtime.InteropServices;

namespace Mica;

// macOS의 시스템 WebKit을 사용한다. 모든 AppKit 호출과 완료 블록은 주 스레드에서 실행한다.
internal sealed class MacDiagramWorker : DiagramWorker
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] private static extern nint objc_getClass(string name);
    [DllImport(ObjC)] private static extern nint sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Call(nint obj, nint selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Call(nint obj, nint selector, nint arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Call(nint obj, nint selector, nint a, nint b);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint Init(nint obj, nint selector, Frame frame, nint config);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern void Resize(nint obj, nint selector, Size size);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint String(nint obj, nint selector, string utf8);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern int CFRunLoopRunInMode(nint mode, double seconds, byte returnAfterSourceHandled);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Frame(double X, double Y, double W, double H);
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Size(double W, double H);
    private static nint Sel(string name) => sel_registerName(name);
    private static nint Get(nint obj, string name) => Call(obj, Sel(name));
    private static nint New(string name) => Get(objc_getClass(name), "new");
    private static nint Text(string str) => String(objc_getClass("NSString"), Sel("stringWithUTF8String:"), str);
    private static nint FileUrl(string path) => Call(objc_getClass("NSURL"), Sel("fileURLWithPath:"), Text(path));

    // evaluateJavaScript와 takeSnapshot의 공통 완료 블록. 직렬 처리하므로 동시에 한 콜백만 대기한다.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Completion(nint block, nint value, nint error);
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        public nint Isa;
        public int Flags, Reserved;
        public nint Invoke, Descriptor;
    }

    private readonly nint view, block, descriptor, mode;
    private readonly Completion completion;
    private bool completed;
    private nint result;

    public MacDiagramWorker()
    {
        NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
        NativeLibrary.Load("/System/Library/Frameworks/WebKit.framework/WebKit");
        var foundation = NativeLibrary.Load("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation");
        mode = Marshal.ReadIntPtr(NativeLibrary.GetExport(foundation, "kCFRunLoopDefaultMode"));
        var system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
        descriptor = Marshal.AllocHGlobal(2 * IntPtr.Size);
        Marshal.WriteIntPtr(descriptor, 0);
        Marshal.WriteIntPtr(descriptor, IntPtr.Size, Marshal.SizeOf<BlockLiteral>());
        completion = (_, value, error) =>
        {
            result = error == 0 && value != 0 ? Get(value, "retain") : 0;
            completed = true;
        };
        block = Marshal.AllocHGlobal(Marshal.SizeOf<BlockLiteral>());
        Marshal.StructureToPtr(new BlockLiteral
        {
            Isa = NativeLibrary.GetExport(system, "_NSConcreteGlobalBlock"),
            Flags = 1 << 28,
            Invoke = Marshal.GetFunctionPointerForDelegate(completion),
            Descriptor = descriptor
        }, block, false);

        var pool = New("NSAutoreleasePool");
        var app = Get(objc_getClass("NSApplication"), "sharedApplication");
        Call(app, Sel("setActivationPolicy:"), 2);
        Get(app, "finishLaunching");
        var config = New("WKWebViewConfiguration");
        Call(config, Sel("setWebsiteDataStore:"), Get(objc_getClass("WKWebsiteDataStore"), "nonPersistentDataStore"));
        view = Init(Get(objc_getClass("WKWebView"), "alloc"), Sel("initWithFrame:configuration:"),
            new Frame(0, 0, Width, 1), config);
        Get(config, "release");
        Call(view, Sel("loadFileURL:allowingReadAccessToURL:"), FileUrl(Page), FileUrl(Path.GetDirectoryName(Page)!));
        Wait(() => Get(view, "isLoading") == 0 && Get(view, "URL") != 0);
        Get(pool, "drain");
    }

    protected override void Pump()
    {
        var pool = New("NSAutoreleasePool");
        CFRunLoopRunInMode(mode, 0.002, 1);
        Get(pool, "drain");
    }

    private nint Perform(string action, nint argument)
    {
        completed = false;
        Call(view, Sel(action), argument, block);
        Wait(() => completed);
        if (result == 0) throw new InvalidOperationException("WebKit 오류");
        return Get(result, "autorelease");
    }

    protected override string Evaluate(string script)
    {
        var pool = New("NSAutoreleasePool");
        try
        {
            var value = Perform("evaluateJavaScript:completionHandler:", Text(script));
            return Marshal.PtrToStringUTF8(Get(value, "UTF8String"))!;
        }
        finally { Get(pool, "drain"); }
    }

    protected override byte[] Capture(int height)
    {
        var pool = New("NSAutoreleasePool");
        try
        {
            Resize(view, Sel("setFrameSize:"), new Size(Width, height));
            var image = Perform("takeSnapshotWithConfiguration:completionHandler:", 0);
            var bitmap = Call(objc_getClass("NSBitmapImageRep"), Sel("imageRepWithData:"), Get(image, "TIFFRepresentation"));
            var png = Call(bitmap, Sel("representationUsingType:properties:"), 4, Get(objc_getClass("NSDictionary"), "dictionary"));
            var count = Get(png, "length");
            if (count <= 0 || count > MaxBytes) throw new InvalidDataException();
            var bytes = new byte[(int)count];
            Marshal.Copy(Get(png, "bytes"), bytes, 0, bytes.Length);
            return bytes;
        }
        finally { Get(pool, "drain"); }
    }

    public override void Dispose()
    {
        Get(view, "release");
        Marshal.FreeHGlobal(block);
        Marshal.FreeHGlobal(descriptor);
        GC.KeepAlive(completion);
    }
}
