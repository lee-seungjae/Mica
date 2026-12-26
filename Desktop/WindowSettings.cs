using System.Text.Json;

namespace Oonmo;

internal sealed class WindowSettings(string path, Screens? screens)
{
    private sealed record SavedWindow(float X, float Y, float Width, float Height, bool Maximized);

    internal static WindowSettings? ForUser(Screens? screens)
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(root) ? null : new(Path.Combine(root, "Oonmo", "window.json"), screens);
    }

    internal void Restore(Window window)
    {
        if (screens == null || !File.Exists(path)) return;
        try
        {
            using var stream = File.OpenRead(path);
            var saved = JsonSerializer.Deserialize<SavedWindow>(stream);
            if (saved is not { Width: > 0, Height: > 0 } || !float.IsFinite(saved.X) || !float.IsFinite(saved.Y)
                || !float.IsFinite(saved.Width) || !float.IsFinite(saved.Height)) return;
            DocumentWindowLayout.Restore(window, new(new(saved.X, saved.Y), new(saved.Width, saved.Height),
                saved.Maximized ? WindowState.Maximized : WindowState.Normal), screens);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Diagnostics.Debug.WriteLine($"창 설정을 읽을 수 없습니다. {e.Message}");
        }
    }

    internal Action Track(Window window)
    {
        WindowPlacement normal = default;
        bool maximized = false;
        void CaptureState(Window w)
        {
            // 최소화한 채 닫으면 최소화 직전의 상태로 다시 연다.
            if (w.WindowState != WindowState.Minimized) maximized = w.WindowState == WindowState.Maximized;
        }

        void CaptureBounds(Window w)
        {
            if (w.WindowState == WindowState.Normal) normal = w.GetPlacement();
        }

        window.Opened += w =>
        {
            normal = w.GetPlacement();
            CaptureState(w);
            // AwAUI 0.3.23은 위치를 그대로 두고 크기만 바꾸면 최대화 전의 경계를 갱신하지 않을 수 있다.
            w.Host!.Root.LayoutCompleted += _ =>
            {
                if (w.ClientSize != normal.Size) CaptureBounds(w);
            };
        };
        window.StateChanged += CaptureState;
        window.PositionChanged += CaptureBounds;
        window.ClosingRequested += e =>
        {
            if (e.Cancel) return;
            CaptureBounds(window);
            CaptureState(window);
        };
        return () => Save(new(normal.Position.X, normal.Position.Y, normal.Size.Width, normal.Size.Height, maximized));
    }

    private void Save(SavedWindow saved)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.Write(path, stream => JsonSerializer.Serialize(stream, saved),
                tmp => File.Move(tmp, path, overwrite: true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"창 설정을 저장할 수 없습니다. {e.Message}");
        }
    }
}
