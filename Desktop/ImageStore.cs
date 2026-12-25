using System.Collections.Immutable;
using System.Runtime.InteropServices;
using AwAUI.Imaging;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Mica;

internal static class ImageStore
{
    internal static readonly string[] Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.gif", "*.bmp"];
    private const int MaxBytes = 64 * 1024 * 1024;
    internal const long MaxPixels = 50_000_000;

    internal static bool Supported(string name) =>
        Patterns.Contains("*" + Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    internal static Uri? RemoteUri(DocumentImage image) =>
        image.Data.IsEmpty && Uri.TryCreate(image.Target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri : null;

    internal static string FailureMessage(DocumentImage image, RemoteImageSource? remote) =>
        RemoteUri(image) == null ? "이미지 파일을 열 수 없습니다" :
        remote?.Enabled == true ? "외부 이미지를 불러오지 못했습니다" : "외부 이미지 · 자동 로딩 꺼짐";

    // 문서에서 가져온 주소로 네트워크, 절대 경로, 다른 URI 스킴에 접근하지 않는다.
    internal static string? Resolve(DocumentImage image, string? directory)
    {
        directory = image.Directory ?? directory;
        if (string.IsNullOrEmpty(directory)) return null;
        string relative = Uri.UnescapeDataString(image.Target.Split(['?', '#'], 2)[0]).Replace('\\', '/');
        if (relative.StartsWith('/') || relative.Contains(':') || relative.Any(char.IsControl) ||
            !Supported(relative)) return null;
        return Path.GetFullPath(relative, directory);
    }

    internal static Document Bind(Document doc, DocumentFile? source)
    {
        if (source?.Directory is not { } directory) return doc;
        var blocks = doc.Blocks.ToBuilder();
        for (int i = 0; i < blocks.Count; i++)
            foreach (var (at, image) in blocks[i].Content.Images())
                if (image.Directory == null && image.Data.IsEmpty && RemoteUri(image) == null)
                    blocks[i] = blocks[i].WithImage(at, image with { Directory = directory, DocumentName = source.Name });
        var bound = blocks.ToImmutable();
        return ReferenceEquals(bound, doc.Blocks) ? doc : new Document(bound, doc.NewLine, doc.Preamble);
    }

    internal static async Task<byte[]> Read(Stream stream, CancellationToken token, int limit = MaxBytes)
    {
        if (stream.CanSeek && stream.Length > limit) throw new InvalidDataException($"이미지 파일이 {limit >> 20}MB를 넘습니다.");
        using var data = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (data.Length + read > limit) throw new InvalidDataException($"이미지 파일이 {limit >> 20}MB를 넘습니다.");
            data.Write(buffer, 0, read);
        }
        return data.ToArray();
    }

    internal static void CheckSize(int width, int height)
    {
        if (width <= 0 || height <= 0) throw new InvalidDataException("이미지 크기가 잘못되었습니다.");
        if ((long)width * height > MaxPixels)
            throw new InvalidDataException("이미지가 5천만 픽셀을 넘습니다.");
    }

    // 원격 캐시에는 헤더가 허용 범위인 파일만 넣는다. 픽셀은 표시할 때 한 번만 푼다.
    internal static void Validate(byte[] bytes)
    {
        ReadOnlySpan<byte> data = bytes;
        try
        {
            switch (ImageDecoder.DetectFormat(data))
            {
                case ImageFormat.Png:
                    PngImage.Inspect(data);
                    break;
                case ImageFormat.Jpeg:
                    var jpeg = JpegCodec.ReadInfo(bytes);
                    CheckSize(jpeg.Width, jpeg.Height);
                    break;
                case ImageFormat.WebP:
                    var webp = WebPCodec.ReadInfo(bytes);
                    CheckSize(webp.Width, webp.Height);
                    break;
                case ImageFormat.Gif when data.Length >= 13:
                    CheckSize(ReadUInt16LittleEndian(data[6..]), ReadUInt16LittleEndian(data[8..]));
                    break;
                case ImageFormat.Bmp when data.Length >= 26:
                    if (ReadUInt32LittleEndian(data[14..]) == 12)
                        CheckSize(ReadUInt16LittleEndian(data[18..]), ReadUInt16LittleEndian(data[20..]));
                    else
                        CheckSize(ReadInt32LittleEndian(data[18..]), Math.Abs(ReadInt32LittleEndian(data[22..])));
                    break;
                default:
                    throw new InvalidDataException("지원하지 않거나 손상된 이미지입니다.");
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or OverflowException)
        {
            throw new InvalidDataException("이미지 헤더가 잘못되었습니다.", ex);
        }
    }

    internal static Bitmap Decode(byte[] bytes)
    {
        var format = ImageDecoder.DetectFormat(bytes);
        if (format is not (ImageFormat.Png or ImageFormat.Jpeg or ImageFormat.Gif or ImageFormat.WebP or ImageFormat.Bmp))
            throw new InvalidDataException("지원하지 않거나 손상된 이미지입니다.");
        // 디코더가 버퍼를 할당하기 전에 파일에 기록된 픽셀 수를 제한한다.
        try
        {
            if (format == ImageFormat.Png) return PngImage.Decode(bytes);
            return ImageDecoder.Decode(bytes, MaxPixels);
        }
        catch (NotSupportedException ex) { throw new InvalidDataException("지원하지 않는 이미지 형식 또는 크기입니다.", ex); }
    }

    private static DocumentImage Pending(string name, byte[] bytes) =>
        new(Path.GetFileNameWithoutExtension(name), Uri.EscapeDataString(name))
        {
            Data = ImmutableCollectionsMarshal.AsImmutableArray(bytes)
        };

    internal static async Task<DocumentImage> Import(StorageFile file)
    {
        if (!Supported(file.Name)) throw new InvalidDataException("지원하지 않는 이미지 형식입니다.");
        await using var input = await file.OpenReadAsync();
        var data = await Read(input, default);
        await Task.Run(() => Decode(data).Dispose());
        return Pending(Path.GetFileName(file.Name), data);
    }

    internal static DocumentImage Screenshot(Bitmap bitmap)
    {
        CheckSize(bitmap.Width, bitmap.Height);
        var png = PngCodec.Encode(bitmap);
        if (png.Length > MaxBytes) throw new InvalidDataException("이미지 파일이 64MB를 넘습니다.");
        return Pending($"screenshot-{DateTime.Now:yyyyMMdd-HHmmss}.png", png) with { Alt = "스크린샷" };
    }

    internal static async Task<Bitmap> Load(DocumentImage image, string? directory, CancellationToken token = default,
        RemoteImageSource? remote = null, bool cachedOnly = false) =>
        (await LoadForDisplay(image, directory, token, remote, cachedOnly)).Bitmap;

    internal static async Task<(Bitmap Bitmap, byte[]? Svg)> LoadForDisplay(DocumentImage image,
        string? directory, CancellationToken token, RemoteImageSource? remote, bool cachedOnly = false)
    {
        byte[] data;
        byte[]? svg = null;
        if (!image.Data.IsEmpty)
            data = ImmutableCollectionsMarshal.AsArray(image.Data)!;
        else if (RemoteUri(image) is { } uri && remote != null)
            (data, svg) = await remote.Read(uri, token, cachedOnly);
        else
        {
            var path = Resolve(image, directory) ?? throw new FileNotFoundException();
            await using var stream = File.OpenRead(path);
            data = await Read(stream, token);
        }
        return (await Task.Run(() => Decode(data), token), svg);
    }

    // 먼저 필요한 이미지를 저장한다. 성공한 뒤에만 해당 상대 경로를 본문에 기록한다.
    internal static async Task<Document> Prepare(Document doc, DocumentFile destination)
    {
        var directory = destination.Directory;
        string folderName = Path.GetFileNameWithoutExtension(destination.Name) + ".assets";
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var blocks = doc.Blocks.ToBuilder();
        var paths = new Dictionary<DocumentImage, string>();
        for (int i = 0; i < blocks.Count; i++)
        {
            foreach (var (at, image) in blocks[i].Content.Images())
            {
                var original = Resolve(image, null);
                // 같은 문서의 기존 경로는 그대로 둔다. 다른 문서로 복사한 그림은 같은 폴더에서도 구분한다.
                bool sameDocument = string.Equals(image.Directory, directory, comparison) &&
                    (image.DocumentName == null || image.DocumentName.Equals(destination.Name, comparison));
                if (image.Data.IsEmpty && (sameDocument || original == null || !File.Exists(original)))
                    continue;
                if (directory == null) throw new IOException("이미지가 있는 문서는 로컬 폴더에 저장해 주세요.");
                if (!paths.TryGetValue(image, out var target))
                {
                    var bytes = image.Data;
                    if (bytes.IsEmpty)
                    {
                        // 다른 이름으로 저장할 때는 실제 이미지인지 확인한 파일만 새 폴더에 복사한다.
                        await using var input = File.OpenRead(original!);
                        var data = await Read(input, default);
                        await Task.Run(() => Decode(data).Dispose());
                        bytes = ImmutableCollectionsMarshal.AsImmutableArray(data);
                    }
                    string name = Path.GetFileName(original ?? Uri.UnescapeDataString(image.Target));
                    target = await Store(directory, folderName, name, bytes);
                    paths.Add(image, target);
                }
                blocks[i] = blocks[i].WithImage(at, image with
                {
                    Target = target, Data = [], Directory = directory, DocumentName = destination.Name
                });
            }
        }
        return paths.Count == 0 ? doc : new(blocks.ToImmutable(), doc.NewLine, doc.Preamble);
    }

    private static bool SamePixels(Bitmap a, Bitmap b)
    {
        if (a.Size != b.Size || a.Format != b.Format) return false;
        for (int y = 0; y < a.Height; y++)
            if (!a.GetRow(y).SequenceEqual(b.GetRow(y))) return false;
        return true;
    }

    private static string? FindExisting(string folder, string name, ImmutableArray<byte> data)
    {
        var bytes = ImmutableCollectionsMarshal.AsArray(data)!;
        var size = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? PngImage.ComparableSize(bytes) : null;
        Span<byte> prefix = stackalloc byte[24];
        Bitmap? original = null;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (!Supported(file.Name) || file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    file.Length > MaxBytes) continue;
                bool png = size.HasValue && file.Extension.Equals(".png", StringComparison.OrdinalIgnoreCase);
                if (!png && file.Length != bytes.Length) continue;
                try
                {
                    using var stream = file.OpenRead();
                    if (stream.Length > MaxBytes) continue;
                    // 크기가 다른 PNG는 IHDR까지만 읽고 건너뛴다.
                    if (png)
                    {
                        stream.ReadExactly(prefix);
                        if (!prefix[..8].SequenceEqual(bytes.AsSpan(0, 8)) ||
                            !prefix[16..24].SequenceEqual(bytes.AsSpan(16, 8))) continue;
                        stream.Position = 0;
                    }
                    var candidate = new byte[stream.Length];
                    stream.ReadExactly(candidate);
                    if (bytes.AsSpan().SequenceEqual(candidate)) return file.Name;
                    if (!png || PngImage.ComparableSize(candidate) != size) continue;
                    original ??= Decode(bytes);
                    using var bitmap = Decode(candidate);
                    if (SamePixels(original, bitmap)) return file.Name;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    // 읽을 수 없거나 손상된 파일은 재사용하지 않는다.
                }
            }
            return null;
        }
        finally { original?.Dispose(); }
    }

    private static async Task<string> Store(string directory, string folderName, string name, ImmutableArray<byte> data)
    {
        string folder = Path.Combine(directory, folderName);
        if (Path.GetFileName(name) != name || !Supported(name) || name.Contains(':') ||
            (Directory.CreateDirectory(folder).Attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("이미지를 저장할 폴더와 파일 이름을 확인해 주세요.");
        string Relative(string file) => Uri.EscapeDataString(folderName) + "/" + Uri.EscapeDataString(file);
        // 같은 이름이어도 내용이 다르면 별도 파일로 둔다. 다른 문서가 참조하는 파일은 건드리지 않는다.
        var existing = await Task.Run(() => FindExisting(folder, name, data));
        if (existing != null) return Relative(existing);
        string temp = Path.Combine(folder, $".mica-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await stream.WriteAsync(data.AsMemory());
            for (int n = 1; ; n++)
            {
                var candidate = n == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)}-{n}{Path.GetExtension(name)}";
                var path = Path.Combine(folder, candidate);
                try { File.Move(temp, path); return Relative(candidate); }
                catch (IOException) when (File.Exists(path) || Directory.Exists(path)) { }
            }
        }
        finally { File.Delete(temp); }
    }
}
