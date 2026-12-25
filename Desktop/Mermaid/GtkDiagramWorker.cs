using System.Runtime.InteropServices;

namespace Mica;

internal sealed class GtkDiagramWorker : DiagramWorker
{
    const string W = "libwebkit2gtk-4.1.so.0", G = "libgtk-3.so.0", J = "libjavascriptcoregtk-4.1.so.0",
        GL = "libglib-2.0.so.0", C = "libcairo.so.2";
    delegate void Done(nint caller, nint result, nint data);
    delegate int Write(nint user, nint data, uint count);
    [DllImport(G)] static extern int gtk_init_check(nint argc, nint argv);
    [DllImport(G)] static extern nint gtk_offscreen_window_new();
    [DllImport(G)] static extern void gtk_container_add(nint win, nint widget);
    [DllImport(G)] static extern void gtk_widget_set_size_request(nint widget, int w, int h);
    [DllImport(G)] static extern void gtk_widget_show_all(nint win);
    [DllImport(G)] static extern void gtk_widget_destroy(nint win);
    [DllImport(GL)] static extern int g_main_context_iteration(nint context, int block);
    [DllImport(GL)] static extern void g_error_free(nint error);
    [DllImport(GL)] static extern void g_free(nint memory);
    [DllImport("libgobject-2.0.so.0")] static extern void g_object_unref(nint obj);
    [DllImport(W)] static extern nint webkit_web_context_new_ephemeral();
    [DllImport(W)] static extern nint webkit_web_view_new_with_context(nint context);
    [DllImport(W)] static extern nint webkit_web_view_get_settings(nint view);
    [DllImport(W)] static extern void webkit_settings_set_hardware_acceleration_policy(nint settings, int policy);
    [DllImport(W)] static extern void webkit_web_view_load_uri(nint view, string uri);
    [DllImport(W)] static extern int webkit_web_view_is_loading(nint view);
    [DllImport(W)] static extern void webkit_web_view_evaluate_javascript(nint view, string js, nint len, nint world, nint uri, nint cancel, Done done, nint data);
    [DllImport(W)] static extern nint webkit_web_view_evaluate_javascript_finish(nint view, nint res, out nint error);
    [DllImport(W)] static extern void webkit_web_view_get_snapshot(nint view, int region, int options, nint cancel, Done done, nint data);
    [DllImport(W)] static extern nint webkit_web_view_get_snapshot_finish(nint view, nint res, out nint error);
    [DllImport(J)] static extern nint jsc_value_to_string(nint v);
    [DllImport(C)] static extern void cairo_surface_destroy(nint surf);
    [DllImport(C)] static extern int cairo_surface_write_to_png_stream(nint surf, Write callback, nint user);

    private readonly nint ctx, win, view;
    protected override void Pump()
    {
        while (g_main_context_iteration(0, 0) != 0) { }
    }

    public GtkDiagramWorker()
    {
        if (gtk_init_check(0, 0) == 0) throw new InvalidOperationException("GTK 화면을 열 수 없습니다.");
        ctx = webkit_web_context_new_ephemeral();
        win = gtk_offscreen_window_new();
        view = webkit_web_view_new_with_context(ctx);
        // GTK 오프스크린 창에서 하드웨어 합성 대신 소프트웨어로 캡처한다.
        webkit_settings_set_hardware_acceleration_policy(webkit_web_view_get_settings(view), 2);
        gtk_widget_set_size_request(view, Width, 1);
        gtk_container_add(win, view);
        gtk_widget_show_all(win);
        webkit_web_view_load_uri(view, new Uri(Page).AbsoluteUri);
        Wait(() => webkit_web_view_is_loading(view) == 0);
    }

    private static void Check(nint err)
    {
        if (err == 0) return;
        g_error_free(err);
        throw new InvalidOperationException("WebKitGTK 렌더링 오류");
    }

    protected override string Evaluate(string script)
    {
        nint value = 0, error = 0;
        Done js = (_, result, _) => value = webkit_web_view_evaluate_javascript_finish(view, result, out error);
        webkit_web_view_evaluate_javascript(view, script, -1, 0, 0, 0, js, 0);
        Wait(() => value != 0 || error != 0);
        GC.KeepAlive(js);
        Check(error);
        nint str = jsc_value_to_string(value);
        var info = Marshal.PtrToStringUTF8(str)!;
        g_free(str);
        g_object_unref(value);
        return info;
    }

    protected override byte[] Capture(int height)
    {
        nint surface = 0, error = 0;
        Done snap = (_, result, _) => surface = webkit_web_view_get_snapshot_finish(view, result, out error);
        webkit_web_view_get_snapshot(view, 1, 0, 0, snap, 0);
        Wait(() => surface != 0 || error != 0);
        GC.KeepAlive(snap);
        Check(error);
        using var bytes = new MemoryStream();
        int status = cairo_surface_write_to_png_stream(surface, (_, ptr, n) =>
        {
            var buf = new byte[(int)n];
            Marshal.Copy(ptr, buf, 0, (int)n);
            bytes.Write(buf);
            return 0;
        }, 0);
        cairo_surface_destroy(surface);
        if (status != 0) throw new InvalidDataException("PNG 인코딩 오류");
        return bytes.ToArray();
    }

    public override void Dispose()
    {
        gtk_widget_destroy(win);
        g_object_unref(ctx);
        Pump();
    }
}
