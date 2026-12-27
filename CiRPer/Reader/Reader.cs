using System;
using System.IO;
using System.Text;

namespace CrpInspector;

// All positions are relative to one bounded region. The caller owns the byte array.
internal sealed class Reader
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    private readonly byte[] data;
    private readonly int start;
    public int Position { get; private set; }
    public int Length { get; }
    public int Remaining => Length - Position;

    public Reader(byte[] data, int start, int length)
    {
        if (start < 0 || length < 0 || start > data.Length - length)
            throw new InvalidDataException("Invalid block range.");
        this.data = data;
        this.start = start;
        Length = length;
    }

    public int Skip(int n)
    {
        if (n < 0 || n > Remaining) throw new InvalidDataException($"Range outside block at +{Position}.");
        int old = Position;
        Position += n;
        return old;
    }

    public byte Peek() => Remaining > 0 ? data[start + Position] : throw new InvalidDataException("End of block.");
    public byte U8() => data[start + Skip(1)];
    public ushort U16() => BitConverter.ToUInt16(data, start + Skip(2));
    public int I32() => BitConverter.ToInt32(data, start + Skip(4));
    internal float F32() => BitConverter.ToSingle(data, start + Skip(4));
    public uint U32() => BitConverter.ToUInt32(data, start + Skip(4));
    public long I64() => BitConverter.ToInt64(data, start + Skip(8));

    public bool ZerosLeft()
    {
        for (int i = Position; i < Length; i++)
            if (data[start + i] != 0) return false;
        return true;
    }

    public bool Bool()
    {
        byte b = U8();
        if (b > 1) throw new InvalidDataException("Invalid Boolean value.");
        return b == 1;
    }

    public int Count(int minStride = 1, int maxCount = 100000)
    {
        int n = I32();
        if (n < 0 || n > maxCount || (long)n * minStride > Remaining)
            throw new InvalidDataException($"Invalid element count at +{Position - 4}.");
        return n;
    }

    public static string Clip(string value, int limit = 100)
    {
        if (value.Length <= limit) return value;
        return value.Substring(0, char.IsHighSurrogate(value[limit - 1]) ? limit - 1 : limit);
    }

    public string Str(int maxBytes = 65536)
    {
        int n = 0;
        for (int shift = 0; shift <= 28; shift += 7)
        {
            byte b = U8();
            if (shift == 28 && b > 7) break;
            n |= (b & 127) << shift;
            if (b >= 128) continue;
            if (n > maxBytes) throw new InvalidDataException("String length limit exceeded.");
            int offset = start + Skip(n);
            try { return Utf8.GetString(data, offset, n); }
            catch (DecoderFallbackException e) { throw new InvalidDataException("Invalid UTF-8 text.", e); }
        }
        throw new InvalidDataException("Invalid string length prefix.");
    }
}
