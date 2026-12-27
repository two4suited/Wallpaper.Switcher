using System.Buffers.Binary;

namespace Wallpaper.Core;

/// <summary>Reads the pixel size from a PNG or JPEG file's header.</summary>
public static class ImageSize
{
    /// <summary>Null when the file isn't a PNG or JPEG that says its size.</summary>
    public static (int Width, int Height)? Read(string path)
    {
        using var stream = File.OpenRead(path);
        Span<byte> header = stackalloc byte[24];
        if (stream.ReadAtLeast(header, 2, throwOnEndOfStream: false) < 2)
        {
            return null;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']))
        {
            stream.Position = 0;
            return stream.ReadAtLeast(header, 24, throwOnEndOfStream: false) == 24
                ? (BinaryPrimitives.ReadInt32BigEndian(header[16..]), BinaryPrimitives.ReadInt32BigEndian(header[20..]))
                : null;
        }

        return header[0] == 0xFF && header[1] == 0xD8 ? ReadJpeg(stream) : null;
    }

    // Walks the segments to the frame header, which holds the size.
    private static (int, int)? ReadJpeg(Stream stream)
    {
        stream.Position = 2;
        Span<byte> bytes = stackalloc byte[7];
        while (true)
        {
            int marker;
            if (stream.ReadByte() != 0xFF)
            {
                return null;
            }

            do
            {
                marker = stream.ReadByte();
            }
            while (marker == 0xFF);

            if (stream.ReadAtLeast(bytes[..2], 2, throwOnEndOfStream: false) < 2)
            {
                return null;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes);
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return stream.ReadAtLeast(bytes[..5], 5, throwOnEndOfStream: false) == 5
                    ? (BinaryPrimitives.ReadUInt16BigEndian(bytes[3..]), BinaryPrimitives.ReadUInt16BigEndian(bytes[1..]))
                    : null;
            }

            if (marker is < 0 or 0xD9 or 0xDA || length < 2)
            {
                return null;
            }

            stream.Position += length - 2;
        }
    }
}
