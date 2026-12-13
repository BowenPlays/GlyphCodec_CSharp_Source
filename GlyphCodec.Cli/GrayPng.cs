using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

// Only desktop I/O lives here. The shared scanner continues to consume raw luminance.
internal static class GrayPng
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };
    private const int MaxInput = 128 * 1024 * 1024;

    internal static void Write(string path, byte[] gray, int width, int height)
    {
        using var output = File.Create(path);
        Write(output, gray, width, height);
    }

    internal static void Write(Stream output, byte[] gray, int width, int height) =>
        WritePixels(output, gray, width, height, 0, 1);

    internal static void WriteRgba(string path, byte[] rgba, int width, int height)
    {
        using var output=File.Create(path);
        WritePixels(output,rgba,width,height,6,4);
    }

    internal static byte[] ColorGlyph(byte[] coverage,byte r,byte g,byte b,bool transparent)
    {
        var rgba=new byte[checked(coverage.Length*4)];
        for(int i=0,j=0;i<coverage.Length;i++,j+=4)
        {
            byte a=coverage[i];
            // Straight alpha: white ink even in fully clear pixels, so
            // filtering in-game does not introduce a dark fringe.
            rgba[j]=transparent?(byte)255:Blend(255,r,a);
            rgba[j+1]=transparent?(byte)255:Blend(255,g,a);
            rgba[j+2]=transparent?(byte)255:Blend(255,b,a);
            rgba[j+3]=transparent?a:(byte)255;
        }
        return rgba;
    }

    private static byte Blend(int foreground,int background,int alpha) =>
        (byte)((foreground*alpha+background*(255-alpha)+127)/255);

    private static void WritePixels(Stream output,byte[] pixels,int width,int height,byte colorType,int channels)
    {
        if(width<1||height<1||(long)width*height*channels!=pixels.Length)
            throw new ArgumentException("Invalid PNG dimensions.");
        output.Write(Signature);
        var dimensions=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(dimensions,width);
        BinaryPrimitives.WriteInt32BigEndian(dimensions.AsSpan(4),height);
        dimensions[8]=8;
        dimensions[9]=colorType;
        Chunk(output,"IHDR",dimensions);
        using var data=new MemoryStream();
        int stride=checked(width*channels);
        using(var compressed=new ZLibStream(data,CompressionLevel.Optimal,true))
        {
            for(int y=0;y<height;y++)
            {
                compressed.WriteByte(0);
                compressed.Write(pixels,y*stride,stride);
            }
        }
        Chunk(output,"IDAT",data.ToArray());
        Chunk(output,"IEND",Array.Empty<byte>());
    }

    internal static (byte[] Gray, int Width, int Height) Read(string path)
    {
        using var input = File.OpenRead(path);
        return Read(input);
    }

    internal static (byte[] Gray, int Width, int Height) Read(Stream input)
    {
        if (input.Length > MaxInput)
            throw new InvalidDataException("PNG exceeds size limit.");
        Span<byte> signature = stackalloc byte[8];
        input.ReadExactly(signature);
        if (!signature.SequenceEqual(Signature))
            throw new InvalidDataException("Expected a PNG file.");
        using var data = new MemoryStream();
        var header = new byte[8];
        byte[] palette = null;
        int width = 0, height = 0, channels = 0, color = -1;
        while (true)
        {
            input.ReadExactly(header);
            int length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length < 0 || length > input.Length - input.Position - 4)
                throw new InvalidDataException("Invalid PNG chunk length.");
            string type = Encoding.ASCII.GetString(header, 4, 4);
            if (type == "IHDR")
            {
                if (length != 13 || color >= 0)
                    throw new InvalidDataException("Invalid PNG header.");
                var dims = new byte[13];
                input.ReadExactly(dims);
                width = BinaryPrimitives.ReadInt32BigEndian(dims);
                height = BinaryPrimitives.ReadInt32BigEndian(dims.AsSpan(4));
                color = dims[9];
                channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
                if (dims[8] != 8 || dims[10] != 0 || dims[11] != 0 || dims[12] != 0 || channels == 0 ||
                    width < 1 || height < 1 || (long)width * height > 32_000_000)
                    throw new InvalidDataException("Expected 8-bit non-interlaced PNG within size limit.");
            }
            else if (type == "IDAT")
            {
                if (channels == 0)
                    throw new InvalidDataException("Missing PNG header.");
                var block = new byte[length];
                input.ReadExactly(block);
                data.Write(block);
            }
            else if (type == "PLTE")
            {
                if (length == 0 || length > 768 || length % 3 != 0)
                    throw new InvalidDataException("Invalid PNG palette.");
                palette = new byte[length];
                input.ReadExactly(palette);
            }
            else input.Seek(length, SeekOrigin.Current);
            input.Seek(4, SeekOrigin.Current);
            if (type == "IEND") break;
        }
        if (channels == 0 || data.Length == 0 || (color == 3 && palette == null))
            throw new InvalidDataException("Missing PNG image data.");
        data.Position = 0;
        using var zipped = new ZLibStream(data, CompressionMode.Decompress);
        var result = new byte[checked(width * height)];
        var previous = new byte[checked(width * channels)];
        var row = new byte[previous.Length];
        for (int y = 0; y < height; y++)
        {
            int filter = zipped.ReadByte();
            if (filter is < 0 or > 4)
                throw new InvalidDataException("Invalid PNG row filter.");
            zipped.ReadExactly(row);
            for (int i = 0; i < row.Length; i++)
            {
                int a = i >= channels ? row[i - channels] : 0;
                int b = previous[i], c = i >= channels ? previous[i - channels] : 0;
                row[i] = unchecked((byte)(row[i] + (filter switch
                {
                    1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c), _ => 0
                })));
            }
            for (int x = 0; x < width; x++)
            {
                int index = x * channels;
                if (color == 3)
                {
                    int k = row[index] * 3;
                    if (k + 2 >= palette.Length) throw new InvalidDataException("PNG palette index out of range.");
                    result[y * width + x] = Luma(palette[k], palette[k + 1], palette[k + 2]);
                }
                else
                {
                    byte value=color is 0 or 4?row[index]:Luma(row[index],row[index+1],row[index+2]);
                    // Compose explicit alpha over the same neutral grey as the GUI.
                    if(color is 4 or 6)value=Blend(value,159,row[index+channels-1]);
                    result[y*width+x]=value;
                }
            }
            (row, previous) = (previous, row);
        }
        if (zipped.ReadByte() != -1) throw new InvalidDataException("Excess PNG data.");
        return (result, width, height);
    }

    private static byte Luma(int r, int g, int b) => (byte)((77 * r + 150 * g + 29 * b) >> 8);
    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
    private static void Chunk(Stream output, string type, byte[] payload)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, payload.Length);
        output.Write(number);
        byte[] name = Encoding.ASCII.GetBytes(type);
        output.Write(name);
        output.Write(payload);
        uint crc = UpdateCrc(UpdateCrc(0xffffffffu, name), payload) ^ 0xffffffffu;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        output.Write(number);
    }
    private static uint UpdateCrc(uint crc, byte[] data)
    {
        foreach (byte value in data)
        {
            crc ^= value;
            for (int i = 0; i < 8; i++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320u : crc >> 1;
        }
        return crc;
    }
}

