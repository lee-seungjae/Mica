using System.Buffers.Binary;
using AwAUI.Imaging;
using PngSharp.Api;
using PngSharp.Api.Exceptions;
using PngSharp.Spec.Chunks.IHDR;

namespace Oonmo;

internal readonly record struct PngImage(PixelSize Size, bool NeedsFallback, bool Comparable)
{
    // 청크 길이는 파일에서 읽으므로 덧셈 전에 남은 공간과 비교한다.
    private static ReadOnlySpan<byte> Next(ref ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) throw new InvalidDataException();
        uint length = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (length > data.Length - 12) throw new InvalidDataException();
        var chunk = data[..((int)length + 12)];
        data = data[chunk.Length..];
        return chunk;
    }

    internal static PngImage Inspect(ReadOnlySpan<byte> data)
    {
        if (!PngCodec.CanDecode(data)) throw new InvalidDataException();
        data = data[8..];
        var header = Next(ref data);
        if (header.Length != 25 || !header[4..8].SequenceEqual("IHDR"u8)) throw new InvalidDataException();
        int width = BinaryPrimitives.ReadInt32BigEndian(header[8..]);
        int height = BinaryPrimitives.ReadInt32BigEndian(header[12..]);
        ImageStore.CheckSize(width, height);
        byte depth = header[16], color = header[17];
        if (depth is not (1 or 2 or 4 or 8 or 16) || header[20] > 1) throw new InvalidDataException();
        bool fallback = depth < 8 || header[20] != 0;
        bool comparable = depth <= 8;
        bool pixels = false;
        while (true)
        {
            var chunk = Next(ref data);
            var type = chunk[4..8];
            if (type.SequenceEqual("IHDR"u8)) throw new InvalidDataException();
            if (type.SequenceEqual("IDAT"u8)) pixels = true;
            else if (type.SequenceEqual("tRNS"u8)) fallback |= color is 0 or 2;
            else if (type.SequenceEqual("acTL"u8) || type.SequenceEqual("fcTL"u8) || type.SequenceEqual("fdAT"u8) ||
                type.SequenceEqual("eXIf"u8) || type.SequenceEqual("iCCP"u8) || type.SequenceEqual("cICP"u8) ||
                type.SequenceEqual("gAMA"u8) || type.SequenceEqual("cHRM"u8)) comparable = false;
            else if (type.SequenceEqual("IEND"u8))
            {
                if (!pixels || chunk.Length != 12) throw new InvalidDataException();
                return new(new PixelSize(width, height), fallback, comparable);
            }
        }
    }

    // 클립보드에서 sRGB 정보만 추가한 PNG는 픽셀을 비교한다. 애니메이션, 회전,
    // 색공간 또는 고정밀 정보가 있으면 파일 전체가 일치할 때만 재사용한다.
    internal static PixelSize? ComparableSize(byte[] bytes)
    {
        if (!PngCodec.CanDecode(bytes)) return null;
        var info = Inspect(bytes);
        return info.Comparable ? info.Size : null;
    }

    // AwAUI 0.3.23이 지원하지 않는 Adam7, 1·2·4비트, 회색조·RGB 투명색만 처리한다.
    internal static Bitmap Decode(byte[] bytes)
    {
        if (!Inspect(bytes).NeedsFallback) return ImageDecoder.Decode(bytes, ImageStore.MaxPixels);
        return DecodeFallback(bytes);
    }

    private static Bitmap DecodeFallback(byte[] bytes)
    {
        try
        {
            // 압축된 텍스트·프로필을 풀지 않도록 픽셀에 필요한 청크만 전달한다.
            using var input = new MemoryStream(bytes.Length);
            input.Write(bytes.AsSpan(0, 8));
            ReadOnlySpan<byte> data = bytes.AsSpan(8);
            while (true)
            {
                var chunk = Next(ref data);
                var type = chunk[4..8];
                if ((type[0] & 32) == 0 || type.SequenceEqual("tRNS"u8)) input.Write(chunk);
                if (type.SequenceEqual("IEND"u8)) break;
            }
            input.Position = 0;
            return ToBitmap(Png.DecodeFromStream(input));
        }
        catch (Exception ex) when (ex is PngFormatException or ArgumentException or OverflowException or
            IndexOutOfRangeException or NotSupportedException or EndOfStreamException)
        {
            throw new InvalidDataException("손상된 PNG입니다.", ex);
        }
    }

    private static Bitmap ToBitmap(IRawPng png)
    {
        var header = png.Ihdr;
        var size = new PixelSize((int)header.Width, (int)header.Height);
        int depth = header.BitDepth;
        int step = depth == 16 ? 2 : 1;
        ReadOnlySpan<byte> source = png.PixelData;
        ReadOnlySpan<byte> palette = png.Plte?.Entries;
        ReadOnlySpan<byte> key = png.Trns?.Data;
        if (depth == 8 && header.ColorType == ColorType.TrueColorWithAlpha)
            return Bitmap.FromRgbaUnpremultiplied(source, size);

        bool gray = header.ColorType is ColorType.Grayscale or ColorType.GrayscaleWithAlpha;
        bool alpha = header.ColorType is ColorType.GrayscaleWithAlpha or ColorType.TrueColorWithAlpha;
        int samples = gray ? 1 : 3;
        int scale = depth < 8 ? 255 / ((1 << depth) - 1) : 1;
        var bitmap = new Bitmap(size, PixelFormat.Rgba8888);
        try
        {
            for (int y = 0; y < size.Height; y++)
            {
                var row = bitmap.GetRow(y);
                for (int i = 0; i < row.Length; i += 4)
                {
                    int r, g, b, a = 255;
                    if (header.ColorType == ColorType.IndexedColor)
                    {
                        int index = source[0];
                        r = palette[index * 3];
                        g = palette[index * 3 + 1];
                        b = palette[index * 3 + 2];
                        if (index < key.Length) a = key[index];
                        source = source[1..];
                    }
                    else
                    {
                        r = source[0] * scale;
                        g = gray ? r : source[step];
                        b = gray ? r : source[2 * step];
                        if (alpha) a = source[samples * step];
                        else if (!key.IsEmpty && MatchesKey(source, key, samples, step)) a = 0;
                        source = source[((samples + (alpha ? 1 : 0)) * step)..];
                    }
                    // AwAUI 비트맵에 미리 곱한 RGBA를 직접 써서 전체 크기의 중간 버퍼를 피한다.
                    row[i] = (byte)((r * a + 127) / 255);
                    row[i + 1] = (byte)((g * a + 127) / 255);
                    row[i + 2] = (byte)((b * a + 127) / 255);
                    row[i + 3] = (byte)a;
                }
            }
            bitmap.Invalidate();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static bool MatchesKey(ReadOnlySpan<byte> source, ReadOnlySpan<byte> key, int samples, int step)
    {
        // tRNS는 원본의 비트 수와 무관하게 채널당 2바이트로 저장된다.
        if (step == 2) return source[..(samples * 2)].SequenceEqual(key);
        for (int i = 0; i < samples; i++)
            if (source[i] != BinaryPrimitives.ReadUInt16BigEndian(key[(2 * i)..])) return false;
        return true;
    }
}