using System.Buffers.Binary;
using System.Text;
using TrueFrame.Core.Photos;

namespace TrueFrame.Core.Tests;

public class PhotoMetadataTests
{
    private const string VRChatXmp =
        """
        <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#" xmlns:xmp="http://ns.adobe.com/xap/1.0/">
        <rdf:Description><xmp:CreatorTool>VRChat</xmp:CreatorTool>
        <xmp:CreateDate>2026-12-05T00:08:29.3267458+09:00</xmp:CreateDate></rdf:Description>
        <rdf:Description xmlns:vrc="http://ns.vrchat.com/vrc/1.0/"><vrc:WorldDisplayName>Tea &amp; Cake 喫茶</vrc:WorldDisplayName></rdf:Description>
        </rdf:RDF></x:xmpmeta>
        """;

    private static readonly DateTime Taken =
        DateTimeOffset.Parse("2026-12-05T00:08:29.3267458+09:00", System.Globalization.CultureInfo.InvariantCulture).LocalDateTime;

    [Fact]
    public void Reads_size_time_and_world_from_a_VRChat_png()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "photo.png");
        File.WriteAllBytes(path, Png(2048, 1440, VRChatXmp));

        var metadata = PhotoMetadata.Read(path);

        Assert.Equal(Taken, metadata.TakenAt);
        Assert.Equal(2048, metadata.Width);
        Assert.Equal(1440, metadata.Height);
        Assert.Equal("Tea & Cake 喫茶", metadata.World);
    }

    [Fact]
    public void Reads_a_png_without_metadata_as_size_only()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "edited.png");
        File.WriteAllBytes(path, Png(2160, 2880, xmp: null));

        var metadata = PhotoMetadata.Read(path);

        Assert.Null(metadata.TakenAt);
        Assert.Null(metadata.World);
        Assert.Equal(2160, metadata.Width);
        Assert.Equal(2880, metadata.Height);
    }

    [Fact]
    public void Reads_attribute_style_xmp_from_a_jpeg()
    {
        const string xmp =
            """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF><rdf:Description rdf:about=""
              xmp:CreatorTool="Adobe Photoshop Lightroom Classic"
              xmp:CreateDate="2026-12-05T00:08:29.3267458+09:00"
              vrc:WorldDisplayName="Quiet Island"/></rdf:RDF></x:xmpmeta>
            """;
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "export.jpg");
        File.WriteAllBytes(path, Jpeg(3840, 2160, xmp));

        var metadata = PhotoMetadata.Read(path);

        Assert.Equal(Taken, metadata.TakenAt);
        Assert.Equal(3840, metadata.Width);
        Assert.Equal(2160, metadata.Height);
        Assert.Equal("Quiet Island", metadata.World);
    }

    [Fact]
    public void Returns_nothing_for_files_that_are_not_images()
    {
        using var temp = new TempFolder();

        Assert.Equal(PhotoMetadata.Empty, PhotoMetadata.Read(temp.Touch("notes.png", "not an image at all")));
        Assert.Equal(PhotoMetadata.Empty, PhotoMetadata.Read(Path.Combine(temp.Path, "missing.png")));
    }

    [Fact]
    public void Describe_prefers_metadata_over_the_file_name()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "VRChat_2020-01-01_00-00-00.000_100x100.png");
        File.WriteAllBytes(path, Png(2048, 1440, VRChatXmp));

        var photo = PhotoScanner.Describe(path);

        Assert.Equal(Taken, photo.TakenAt);
        Assert.Equal(2048, photo.Width);
        Assert.Equal("Tea & Cake 喫茶", photo.World);
    }

    [Fact]
    public void Describe_falls_back_to_the_file_name_when_the_file_has_no_metadata()
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, "VRChat_2026-10-12_22-18-42.698_3840x2160.png");
        File.WriteAllBytes(path, Png(2160, 2880, xmp: null));

        var photo = PhotoScanner.Describe(path);

        Assert.Equal(new DateTime(2026, 10, 12, 22, 18, 42, 698), photo.TakenAt);
        Assert.Equal(2160, photo.Width);
        Assert.Null(photo.World);
    }

    private static byte[] Png(int width, int height, string? xmp)
    {
        using var stream = new MemoryStream();
        stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        Chunk(stream, "IHDR", header);
        Chunk(stream, "pHYs", new byte[9]);
        if (xmp is not null)
        {
            // keyword, 0, compression flag, compression method, language, 0, translated keyword, 0, text
            Chunk(stream, "iTXt", [.. "XML:com.adobe.xmp"u8, 0, 0, 0, 0, 0, .. Encoding.UTF8.GetBytes(xmp)]);
        }

        Chunk(stream, "IDAT", new byte[32]);
        Chunk(stream, "IEND", []);
        return stream.ToArray();
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        stream.Write(Encoding.ASCII.GetBytes(type));
        stream.Write(data);
        stream.Write([0, 0, 0, 0]); // The reader does not check the CRC.
    }

    private static byte[] Jpeg(int width, int height, string xmp)
    {
        using var stream = new MemoryStream();
        stream.Write([0xFF, 0xD8]);
        Segment(stream, 0xE1, [.. "Exif\0\0"u8, .. new byte[20]]);
        Segment(stream, 0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Encoding.UTF8.GetBytes(xmp)]);

        var frame = new byte[15];
        frame[0] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(1), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(3), (ushort)width);
        Segment(stream, 0xC0, frame);
        stream.Write([0xFF, 0xDA, 0, 2, 0xFF, 0xD9]);
        return stream.ToArray();
    }

    private static void Segment(Stream stream, byte marker, byte[] data)
    {
        Span<byte> head = [0xFF, marker, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(head[2..], (ushort)(data.Length + 2));
        stream.Write(head);
        stream.Write(data);
    }
}
