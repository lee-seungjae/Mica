namespace Oonmo;

internal sealed record RemoteImageData(byte[] Bytes, byte[]? Svg)
{
    internal int Length => Bytes.Length + (Svg?.Length ?? 0);
}

// 창마다 요청과 인코딩된 이미지 바이트를 공유한다. 비트맵의 수명은 각 표시 위치가 관리한다.
internal sealed class RemoteImageSource : IDisposable
{
    private sealed record Cached(RemoteImageData Data, DateTimeOffset Expires);
    private sealed class Request
    {
        internal readonly CancellationTokenSource Stop = new();
        internal Task<RemoteImageData> Result = null!;
        internal int Readers;
    }

    private readonly Dictionary<string, Cached> cache = [];
    private readonly Dictionary<string, Request> pending = [];
    private readonly SemaphoreSlim slots = new(4);
    private readonly Lock gate = new();
    private readonly HttpClient client;
    private readonly string? preference;
    private int cacheSize;
    internal bool Enabled { get; private set; }

    internal static RemoteImageSource ForUser()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(string.IsNullOrEmpty(root) ? null : Path.Combine(root, "Oonmo", "load-remote-images"));
    }

    internal RemoteImageSource(string? preference = null, HttpMessageHandler? handler = null)
    {
        this.preference = preference;
        client = new(handler ?? RemoteImageHttp.CreateHandler());
        client.DefaultRequestHeaders.UserAgent.ParseAdd("oonmo/1.0");
        if (preference == null) return;
        try { Enabled = File.Exists(preference) && File.ReadAllText(preference) == "1"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    internal void ApplyEnabled(bool value)
    {
        lock (gate)
        {
            Enabled = value;
            if (!value) Clear();
        }
    }

    internal bool SetEnabled(bool value)
    {
        ApplyEnabled(value);
        if (preference == null) return false;
        try
        {
            if (value)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(preference)!);
                File.WriteAllText(preference, "1");
            }
            else File.Delete(preference);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Clear()
    {
        cache.Clear();
        cacheSize = 0;
        var requests = pending.Values.ToArray();
        pending.Clear();
        foreach (var request in requests) request.Stop.Cancel();
    }

    internal async Task<RemoteImageData> Read(Uri uri, CancellationToken token, bool cachedOnly = false)
    {
        token.ThrowIfCancellationRequested();
        string key = uri.GetLeftPart(UriPartial.Query);
        Request request;
        lock (gate)
        {
            if (!Enabled || !RemoteImageHttp.Allowed(uri)) throw new IOException();
            if (cache.TryGetValue(key, out var hit) && hit.Expires > DateTimeOffset.UtcNow) return hit.Data;
            if (cachedOnly) throw new FileNotFoundException();
            if (!pending.TryGetValue(key, out request!))
            {
                request = new();
                pending.Add(key, request);
                request.Result = Task.Run(() => Fetch(key, request));
            }
            request.Readers++;
        }
        try { return await request.Result.WaitAsync(token).ConfigureAwait(false); }
        finally
        {
            lock (gate)
            {
                // 스크롤이나 미리보기 닫기로 한 곳이 사라져도 다른 곳에서 기다리는 요청은 살린다.
                if (--request.Readers == 0 && pending.GetValueOrDefault(key) == request)
                {
                    pending.Remove(key);
                    request.Stop.Cancel();
                }
            }
        }
    }

    private async Task<RemoteImageData> Fetch(string key, Request request)
    {
        var token = request.Stop.Token;
        try
        {
            await slots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                request.Stop.CancelAfter(TimeSpan.FromSeconds(15));
                var (data, lifetime) = await RemoteImageHttp.Download(client, new Uri(key), token).ConfigureAwait(false);
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (lifetime > TimeSpan.Zero) Store(key, data, lifetime);
                }
                return data;
            }
            finally { slots.Release(); }
        }
        catch (OperationCanceledException ex) { throw new IOException("외부 이미지 요청이 중단되었습니다.", ex); }
        finally
        {
            lock (gate)
            {
                if (pending.GetValueOrDefault(key) == request) pending.Remove(key);
                request.Stop.Dispose();
            }
        }
    }

    private void Store(string key, RemoteImageData data, TimeSpan lifetime)
    {
        if (cache.Remove(key, out var old)) cacheSize -= old.Data.Length;
        while (cache.Count >= 128 || cacheSize + data.Length > 32 * 1024 * 1024)
        {
            var first = cache.MinBy(pair => pair.Value.Expires);
            cache.Remove(first.Key);
            cacheSize -= first.Value.Data.Length;
        }
        cache.Add(key, new(data, DateTimeOffset.UtcNow + lifetime));
        cacheSize += data.Length;
    }

    public void Dispose()
    {
        lock (gate)
        {
            Enabled = false;
            Clear();
        }
        client.Dispose();
    }
}
