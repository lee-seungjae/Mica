using System.Security.Cryptography;

namespace Oonmo;

// 기록 도중 오류가 나면 임시 파일만 정리한다. 교체 직전 검사에 실패해도 원본을 직접 열어 쓰지 않는다.
internal static class AtomicFile
{
    internal static void Write(string path, Action<Stream> write, Action<string> publish)
    {
        string folder = Path.GetDirectoryName(path)!;
        string tmp = Path.Combine(folder, $".oonmo-{Guid.NewGuid():N}.tmp");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var stream = new FileStream(tmp, options);
        try
        {
            using (stream)
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            publish(tmp);
        }
        finally { File.Delete(tmp); }
    }
}

internal sealed class FileConflictException(string? version) : IOException
{
    internal string? Version { get; } = version;
}

internal static class LocalDocument
{
    internal static bool SamePath(string path, string? other) =>
        other != null && Path.GetFullPath(path).Equals(Path.GetFullPath(other),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static string Version(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    // Git에서 같은 길이의 다른 파일로 교체하거나 수정 시각을 복원해도 실제 내용으로 구분한다.
    internal static string? VersionAt(string path)
    {
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(input));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static Task<string> Save(string path, byte[] data, string? expected) => Task.Run(() =>
    {
        string version = Version(data);
        AtomicFile.Write(path, stream => stream.Write(data), tmp =>
        {
            // 같은 경로를 연 여러 oonmo 프로세스가 동시에 검사를 통과하지 않도록 교체 구간만 직렬화한다.
            string key = Path.GetFullPath(path);
            if (OperatingSystem.IsWindows()) key = key.ToUpperInvariant();
            using var mutex = new Mutex(false, "Oonmo-Save-" + Version(System.Text.Encoding.UTF8.GetBytes(key)));
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) throw new IOException("다른 창에서 저장 중입니다.");
            }
            catch (AbandonedMutexException) { /* 종료된 프로세스의 잠금을 인수하고 파일을 다시 검사한다. */ }
            try
            {
                string? actual = VersionAt(path);
                if (actual != expected) throw new FileConflictException(actual);
                if (actual == null)
                {
                    File.Move(tmp, path);
                    return;
                }
                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("읽기 전용 파일이나 연결된 파일은 다른 이름으로 저장해 주세요.");
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, File.GetUnixFileMode(path));
                File.Replace(tmp, path, null);
            }
            finally { mutex.ReleaseMutex(); }
        });
        return version;
    });
}
