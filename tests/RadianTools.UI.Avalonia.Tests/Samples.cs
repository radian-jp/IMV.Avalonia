using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace RadianTools.UI.Tests;

/// <summary>
/// テスト用のファイルの内容を作る。IMV.Tests でも使用する
/// </summary>
internal static class Samples
{
    #region 画像

    /// <param name="colorSpace">ファイルに付けるプロファイル（ICC）。画素の値は、<paramref name="color"/> のまま変えない</param>
    public static byte[] Image(
        SKEncodedImageFormat format, int width, int height, SKColor color, SKColorSpace? colorSpace = null)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var pixmap = new SKPixmap(bitmap.Info.WithColorSpace(colorSpace), bitmap.GetPixels(), bitmap.RowBytes);

        // WebP は、色が変わらない可逆圧縮にする
        if (format == SKEncodedImageFormat.Webp)
        {
            using var webp = pixmap.Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 100))!;
            return webp.ToArray();
        }

        using var data = pixmap.Encode(format, 100);
        return data.ToArray();
    }

    public static SKColorSpace DisplayP3()
        => SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);

    /// <summary>64×32 の AVIF。表示するときに回転と反転を行う情報が付いている</summary>
    public static byte[] Avif() => Convert.FromBase64String(
        "AAAAGGZ0eXBhdmlmAAAAAG1pZjFtaWFmAAAA5m1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAHBpY3QAAAAAAAAAAAAAAAAAAAAADnBpdG0AAAAAAA" +
        "EAAAAeaWxvYwAAAABEAAABAAEAAAABAAABBgAAAFcAAAAjaWluZgAAAAAAAQAAABVpbmZlAgAAAAABAABhdjAxAAAAAGppcHJwAAAASmlwY28A" +
        "AAAUaXNwZQAAAAAAAABAAAAAIAAAAAxhdjFDgT8AAAAAABBwaXhpAAAAAAMICAgAAAAJaXJvdAAAAAAJaW1pcgAAAAAYaXBtYQAAAAAAAAABAA" +
        "EFAYIDhIUAAABfbWRhdBIACgk/1T/5aAhoNoAySGSqI0kvFQTAACAAEAAAAAAAAAAAAAAirAiSKJWnOttWx6cJPHD4ZRKTIAYXEmxTR7jebA0U" +
        "KD9ngTZtY0DgLhUY02Ugwhz4gA==");

    /// <summary>1色で塗った DDS（DXT1）</summary>
    /// <param name="width">4 の倍数</param>
    /// <param name="height">4 の倍数</param>
    public static byte[] Dds(int width, int height, SKColor color)
    {
        var blocks = width * height / 16;
        var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("DDS "u8);
        var header = new int[31];
        (header[0], header[1], header[2], header[3], header[4]) = (124, 0x81007, height, width, blocks * 8);
        (header[18], header[19], header[20]) = (32, 4, 'D' | 'X' << 8 | 'T' << 16 | '1' << 24);
        header[26] = 0x1000;
        foreach (var value in header)
            writer.Write(value);

        // 4×4 画素ごとに、2つの色と、どちらを使うかの番号（すべて 0）を並べる
        var color565 = (ushort)(color.Red >> 3 << 11 | color.Green >> 2 << 5 | color.Blue >> 3);
        for (var i = 0; i < blocks; i++)
        {
            writer.Write((uint)color565);
            writer.Write(0);
        }
        return stream.ToArray();
    }

    /// <summary>透明な RGBA の PNG。大きくても、メモリをあまり使わずに作る</summary>
    /// <param name="writePixels">false の場合は、大きさの情報だけを書く</param>
    public static byte[] LargePng(int width, int height, bool writePixels = true)
    {
        var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9]) = (8, 6);
        WriteChunk("IHDR", header);

        var pixels = new MemoryStream();
        using (var zlib = new ZLibStream(pixels, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; writePixels && y < height; y++)
                zlib.Write(row);
        }
        WriteChunk("IDAT", pixels.ToArray());
        WriteChunk("IEND", []);
        return stream.ToArray();

        void WriteChunk(string type, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(type), .. data];
            var number = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            stream.Write(number);
            stream.Write(body);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(body));
            stream.Write(number);
        }

        static uint Crc32(byte[] data)
        {
            var crc = uint.MaxValue;
            foreach (var x in data)
            {
                crc ^= x;
                for (var i = 0; i < 8; i++)
                    crc = crc >> 1 ^ (0xEDB88320 & (0 - (crc & 1)));
            }
            return ~crc;
        }
    }

    /// <summary>向き情報（EXIF の Orientation）を付けた JPEG</summary>
    public static byte[] JpegWithOrientation(int width, int height, SKColor color, byte orientation)
    {
        var jpeg = Image(SKEncodedImageFormat.Jpeg, width, height, color);
        byte[] exif =
        [
            0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0
        ];
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    /// <param name="subfileTypes">ページごとの NewSubfileType（0: 通常、1: 縮小版、4: マスク）</param>
    /// <param name="big">4GB を超えるファイル向けの BigTIFF にする</param>
    public static byte[] Tiff(uint[] subfileTypes, bool littleEndian = true, bool big = false)
    {
        const int width = 8, height = 4;
        using var stream = new MemoryStream();

        void Number(ulong value, int size)
        {
            for (var i = 0; i < size; i++)
                stream.WriteByte((byte)(value >> 8 * (littleEndian ? i : size - 1 - i)));
        }

        void Tag(int id, int type, ulong value)
        {
            var size = type == 3 ? 2 : 4;
            var valueSize = big ? 8 : 4;
            Number((ulong)id, 2);
            Number((ulong)type, 2);
            Number(1, big ? 8 : 4);
            Number(value, size);
            stream.Write(new byte[valueSize - size]);
        }

        stream.Write(littleEndian ? "II"u8 : "MM"u8);
        Number(big ? 43u : 42u, 2);
        if (big)
        {
            Number(8, 2);
            Number(0, 2);
        }

        var offsetSize = big ? 8 : 4;
        var linkPosition = stream.Position;
        Number(0, offsetSize);
        foreach (var type in subfileTypes)
        {
            var data = stream.Position;
            stream.Write(Enumerable.Repeat((byte)200, width * height).ToArray());

            // 直前の「次のページの位置」に、このページの位置を書き込む
            var directory = stream.Position;
            stream.Position = linkPosition;
            Number((ulong)directory, offsetSize);
            stream.Position = directory;

            Number(10, big ? 8 : 2);
            Tag(254, 4, type);
            Tag(256, 3, width);
            Tag(257, 3, height);
            Tag(258, 3, 8);
            Tag(259, 3, 1);
            Tag(262, 3, 1);
            Tag(273, 4, (ulong)data);
            Tag(277, 3, 1);
            Tag(278, 3, height);
            Tag(279, 4, width * height);
            linkPosition = stream.Position;
            Number(0, offsetSize);
        }
        return stream.ToArray();
    }

    #endregion

    #region PDF

    /// <summary>72×144pt のページを並べた PDF。各ページは、全体を指定した色で塗る</summary>
    public static byte[] Pdf(params SKColor[] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Count {pages.Length} /Kids [{string.Join(" ", pages.Select((_, i) => $"{3 + i * 2} 0 R"))}] >>"
        };
        for (var i = 0; i < pages.Length; i++)
        {
            var content = FormattableString.Invariant(
                $"{pages[i].Red / 255.0} {pages[i].Green / 255.0} {pages[i].Blue / 255.0} rg 0 0 72 144 re f");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 72 144] /Contents {4 + i * 2} 0 R >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        var text = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(text.Length);
            text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var start = text.Length;
        text.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
            text.Append($"{offset:D10} 00000 n \n");
        text.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    #endregion

    #region アニメーション

    /// <summary>
    /// 10×10 の GIF。各フレームは、指定した範囲を1色で塗る
    /// </summary>
    /// <param name="frames">X、Y、幅、高さ、色の番号（0: 赤、1: 緑、2: 青）、間隔（1/100 秒）、表示後の処理（1: 残す、3: 直前に戻す）</param>
    public static byte[] Gif(params (int X, int Y, int Width, int Height, byte Color, int Delay, int Disposal)[] frames)
    {
        using var stream = new MemoryStream();
        stream.Write("GIF89a"u8);
        stream.Write([10, 0, 10, 0, 0xF6, 0, 0]); // 128 色のパレット
        var palette = new byte[128 * 3];
        palette[0] = palette[4] = palette[8] = 255;
        stream.Write(palette);

        foreach (var (x, y, width, height, color, delay, disposal) in frames)
        {
            stream.Write([0x21, 0xF9, 4, (byte)(disposal << 2), (byte)delay, (byte)(delay >> 8), 0, 0]);
            stream.Write([0x2C, (byte)x, 0, (byte)y, 0, (byte)width, 0, (byte)height, 0, 0]);

            // 100 画素までなら、符号は 8 ビットのままなので、圧縮せずに並べられる（0x80: 開始、0x81: 終了）
            stream.Write([7, (byte)(width * height + 2), 0x80]);
            stream.Write(Enumerable.Repeat(color, width * height).ToArray());
            stream.Write([0x81, 0]);
        }
        stream.WriteByte(0x3B);
        return stream.ToArray();
    }

    /// <summary>各フレームを1色で塗った、10×10 のアニメーション WebP</summary>
    public static byte[] AnimatedWebp(int delay, params SKColor[] frames)
    {
        using var body = new MemoryStream();
        body.Write("WEBP"u8);
        Chunk("VP8X", [0x02, 0, 0, 0, 9, 0, 0, 9, 0, 0]);
        Chunk("ANIM", [0, 0, 0, 0, 0, 0]);
        foreach (var color in frames)
        {
            // 静止画から、画素のチャンク（VP8L）だけを取り出して使う
            var image = Image(SKEncodedImageFormat.Webp, 10, 10, color)[12..];
            Assert.AreEqual("VP8L", Encoding.ASCII.GetString(image, 0, 4));
            Chunk("ANMF", [0, 0, 0, 0, 0, 0, 9, 0, 0, 9, 0, 0, (byte)delay, (byte)(delay >> 8), 0, 0x02, .. image]);
        }

        var data = body.ToArray();
        return [.. "RIFF"u8, .. BitConverter.GetBytes(data.Length), .. data];

        void Chunk(string name, byte[] data)
        {
            body.Write(Encoding.ASCII.GetBytes(name));
            body.Write(BitConverter.GetBytes(data.Length));
            body.Write(data);
            if (data.Length % 2 != 0)
                body.WriteByte(0);
        }
    }

    /// <summary>アニメーション WebP に、プロファイル（ICC）を付ける</summary>
    public static byte[] WithProfile(byte[] animatedWebp, SKColorSpace colorSpace)
    {
        // プロファイルのチャンク（ICCP）は、静止画から取り出す。どちらも、30 バイト目までは RIFF、WEBP、VP8X
        var still = Image(SKEncodedImageFormat.Webp, 10, 10, SKColors.Red, colorSpace);
        Assert.AreEqual("ICCP", Encoding.ASCII.GetString(still, 30, 4));
        var size = BitConverter.ToInt32(still, 34);
        byte[] data = [.. animatedWebp[..30], .. still[30..(38 + size + size % 2)], .. animatedWebp[30..]];
        data[20] |= 0x20;
        BitConverter.TryWriteBytes(data.AsSpan(4), data.Length - 8);
        return data;
    }

    #endregion

    public static byte[] Zip(Encoding encoding, params (string Name, byte[] Data, bool Compress)[] entries)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, encoding))
        {
            foreach (var (name, data, compress) in entries)
            {
                var entry = archive.CreateEntry(name, compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                using var target = entry.Open();
                target.Write(data);
            }
        }
        return stream.ToArray();
    }

    public static byte[] Zip(params (string Name, byte[] Data)[] entries)
        => Zip(Encoding.UTF8, entries.Select(x => (x.Name, x.Data, true)).ToArray());

    /// <summary>画像の指定した位置の色を取得する。</summary>
    public static SKColor GetPixel(this Bitmap bitmap, int x, int y)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var buffer = new LockedFramebuffer(
                handle.AddrOfPinnedObject(), size, stride, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul, null);
            bitmap.CopyPixels(buffer);
        }
        finally
        {
            handle.Free();
        }

        var i = y * stride + x * 4;
        return new SKColor(pixels[i + 2], pixels[i + 1], pixels[i], pixels[i + 3]);
    }

    public static void AssertColor(SKColor expected, SKColor actual, int tolerance = 0)
        => Assert.IsTrue(
            Math.Abs(expected.Red - actual.Red) <= tolerance && Math.Abs(expected.Green - actual.Green) <= tolerance
                && Math.Abs(expected.Blue - actual.Blue) <= tolerance && expected.Alpha == actual.Alpha,
            $"色が違います。期待: {expected}、実際: {actual}");
}
