using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CrpInspector;

internal sealed class PeImage
{
    public int Size { get; private set; }
    public int Machine { get; private set; }
    public string Kind { get; private set; }
    public string Format { get; private set; }
    public bool Dll { get; private set; }
    public string Name { get; private set; }
    public string ModuleName { get; private set; }
    public string Version { get; private set; }
    public string Mvid { get; private set; }
    public string[] References { get; private set; } = Array.Empty<string>();
    internal CodeInspection Code { get; private set; }
    private long CorFlags;
    private Dictionary<string, string> Exports;
    public string Warning { get; private set; }

    internal string MatchExport(PeImage consumer, string name, bool exact, out bool mismatch)
    {
        mismatch = false;
        if ((Machine, Format) is not ((0x14c, "PE32") or (0x8664, "PE32+")) ||
            (consumer.Machine, consumer.Format) is not ((0x14c, "PE32") or (0x8664, "PE32+")) ||
            (consumer.CorFlags & 0x20000) != 0 || consumer.Machine == 0x8664 && (consumer.CorFlags & 2) != 0)
            return "Unsupported architecture or 32-bit preference.";
        bool anyCpu = consumer.Machine == 0x14c && (consumer.CorFlags & 3) == 1;
        if (!anyCpu && consumer.Machine != Machine)
        {
            mismatch = true;
            return "Incompatible machine types.";
        }
        if (Exports == null) return "Invalid, unsupported or over-limit export table.";
        if (!Exports.TryGetValue(name, out string issue))
        {
            if (!exact && (Exports.ContainsKey(name + "A") || Exports.ContainsKey(name + "W")))
                return "Only a possible charset variant. Exact export missing.";
            mismatch = true;
            return "Named export missing.";
        }
        if (issue == null && anyCpu && Machine == 0x14c) return "AnyCPU consumer needs a 32-bit host for this DLL.";
        return issue;
    }

    // Offsets below are relative to the candidate. Keep arithmetic in Int64
    // until the range has been checked against the enclosing CRP block.
    public static PeImage Parse(byte[] bytes, int start, int stop, string library, out bool signature, bool readExports = false)
    {
        signature = false;
        if (start < 0 || stop > bytes.Length || stop < start || stop - start < 64 ||
            bytes[start] != 'M' || bytes[start + 1] != 'Z') return null;
        int available = stop - start;
        int U16(long p) => BitConverter.ToUInt16(bytes, start + (int)p);
        long U32(long p) => BitConverter.ToUInt32(bytes, start + (int)p);

        long pe = U32(60);
        if (pe < 64 || pe + 4 > available || U32(pe) != 0x4550) return null;
        signature = true;
        if (pe + 24 > available) return null;
        int machine = U16(pe + 4), count = U16(pe + 6), flags = U16(pe + 22);
        long opt = pe + 24, table = opt + U16(pe + 20);
        if (machine == 0 || (flags & 2) == 0 || count < 1 || count > 96 ||
            table + count * 40 > available) return null;
        int magic = U16(opt);
        if (magic != 0x10b && magic != 0x20b) return null;
        long directories = opt + (magic == 0x10b ? 96 : 112);
        if (directories > table) return null;
        long dirCount = U32(directories - 4);
        if (directories + dirCount * 8 > table) return null;
        long alignment = U32(opt + 32), fileAlign = U32(opt + 36);
        long imageSize = U32(opt + 56), headers = U32(opt + 60);
        if (fileAlign == 0 || (fileAlign & (fileAlign - 1)) != 0 || alignment < fileAlign ||
            (alignment & (alignment - 1)) != 0 || headers % fileAlign != 0 || imageSize % alignment != 0 ||
            headers < table + count * 40 || headers > available || headers > imageSize) return null;

        long size = headers, virtualEnd = headers;
        var sections = new List<(long Va, long Offset, long Length, long Backed, bool Executable)>(count);
        for (int i = 0; i < count; i++)
        {
            long row = table + 40 * i;
            long va = U32(row + 12), length = U32(row + 16), offset = U32(row + 20);
            if (va < virtualEnd || va % alignment != 0) return null;
            long virtualSize = U32(row + 8);
            virtualEnd = va + Math.Max(length, virtualSize);
            if (virtualEnd > imageSize) return null;
            if (length == 0) continue;
            if (offset < headers || offset % fileAlign != 0 || offset + length > available) return null;
            foreach (var s in sections)
                if (s.Offset < offset + length && offset < s.Offset + s.Length) return null;
            sections.Add((va, offset, length, Math.Min(length, virtualSize), readExports && (U32(row + 36) & 0x20000000) != 0));
            size = Math.Max(size, offset + length);
        }
        if (sections.Count == 0) return null;
        if (dirCount > 4)
        {
            // The certificate directory holds a file offset, not an RVA.
            long cert = U32(directories + 32), length = U32(directories + 36);
            if (cert != 0 || length != 0)
            {
                if (cert < size || cert % 8 != 0 || length < 8 || cert + length > available) return null;
                size = cert + length;
                int entries = 0;
                for (long p = cert; p < size;)
                {
                    if (++entries > 128 || p + 8 > size || U32(p) < 8) return null;
                    p += (U32(p) + 7) & ~7L;
                    if (p > size) return null;
                }
            }
        }

        var image = new PeImage
        {
            Size = (int)size, Kind = "NATIVE_PE", Machine = machine,
            Format = magic == 0x10b ? "PE32" : "PE32+", Dll = (flags & 0x2000) != 0
        };
        long cli = directories + 14 * 8;
        if (dirCount > 14 && (U32(cli) != 0 || U32(cli + 4) != 0)) image.Kind = "PE_CLI";
        else if (!readExports || !image.Dll) return image;

        static void Check(bool valid)
        {
            if (!valid) throw new InvalidDataException();
        }
        long Map(long rva, long length)
        {
            foreach (var s in sections)
                if (s.Va <= rva && rva + length <= s.Va + (image.Kind == "NATIVE_PE" ? s.Backed : s.Length))
                    return s.Offset + rva - s.Va;
            throw new InvalidDataException();
        }
        var utf8 = new UTF8Encoding(false, true);
        string ReadName(long at, long end, int max)
        {
            long p = at;
            while (p < end && p - at <= max && bytes[start + (int)p] != 0) p++;
            Check(p > at && p < end && p - at <= max);
            return utf8.GetString(bytes, start + (int)at, (int)(p - at));
        }

        try
        {
            if (image.Kind == "NATIVE_PE")
            {
                var exports = new Dictionary<string, string>(StringComparer.Ordinal);
                if (dirCount != 0 && (U32(directories) != 0 || U32(directories + 4) != 0))
                {
                    long begin = U32(directories), span = U32(directories + 4);
                    Check(span >= 40);
                    long directory = Map(begin, span);
                    long functions = U32(directory + 20), names = U32(directory + 24);
                    Check(functions <= 4096 && names <= 4096);
                    long addresses = functions == 0 ? 0 : Map(U32(directory + 28), functions * 4);
                    long pointers = names == 0 ? 0 : Map(U32(directory + 32), names * 4);
                    long ordinals = names == 0 ? 0 : Map(U32(directory + 36), names * 2);
                    string prior = null;
                    int budget = 65536;
                    for (int i = 0; i < names; i++)
                    {
                        long rva = U32(pointers + i * 4);
                        string symbol = ReadName(Map(rva, 1), size, 256);
                        Check((budget -= symbol.Length) >= 0 && string.CompareOrdinal(prior, symbol) < 0);
                        foreach (char c in symbol) Check(c is >= '!' and <= '~');
                        Map(rva, symbol.Length + 1);
                        prior = symbol;
                        int index = U16(ordinals + i * 2);
                        Check(index < functions);
                        long target = U32(addresses + index * 4);
                        exports.Add(symbol, target >= begin && target < begin + span ? "Forwarded export." :
                            sections.Any(s => s.Executable && target >= s.Va && target < s.Va + s.Backed)
                                ? null : "No file-backed executable export address.");
                    }
                }
                image.Exports = exports;
                return image;
            }

            long corSize = U32(cli + 4);
            Check(corSize >= 72);
            long cor = Map(U32(cli), corSize);
            Check(U32(cor) >= 72 && U32(cor) <= corSize);
            long length = U32(cor + 12);
            long root = Map(U32(cor + 8), length), end = root + length;
            Check(length >= 20 && U32(root) == 0x424a5342);
            long versionBytes = U32(root + 12);
            Check(versionBytes > 0 && versionBytes % 4 == 0 && versionBytes <= 256);
            long pos = root + 16 + versionBytes;
            Check(pos + 4 <= end);
            int streamCount = U16(pos + 2);
            Check(streamCount <= 32);
            pos += 4;
            var streams = new Dictionary<string, (long Begin, long End)>();
            for (int i = 0; i < streamCount; i++)
            {
                Check(pos + 8 <= end);
                long at = root + U32(pos), limit = at + U32(pos + 4);
                string key = ReadName(pos + 8, end, 31);
                Check(limit <= end && !streams.ContainsKey(key));
                foreach (char c in key) Check(c >= '!' && c <= '~');
                streams.Add(key, (at, limit));
                pos += 8 + ((key.Length + 4) & ~3);
            }
            foreach (var stream in streams.Values.OrderBy(s => s.Begin))
            {
                Check(stream.Begin >= pos);
                pos = stream.End;
            }
            Check(streams.TryGetValue("#~", out var tables) || streams.TryGetValue("#-", out tables));
            Check(streams.TryGetValue("#Strings", out var strings));
            Check(streams.TryGetValue("#GUID", out var guid));
            Check(tables.Begin + 24 <= tables.End);
            int first = start + (int)tables.Begin, heaps = bytes[first + 6];
            int str = (heaps & 1) != 0 ? 4 : 2, id = (heaps & 2) != 0 ? 4 : 2, blob = (heaps & 4) != 0 ? 4 : 2;
            var rows = new long[45];
            pos = tables.Begin + 24;
            for (int i = 0; i < 64; i++)
            {
                if ((bytes[first + 8 + (i >> 3)] & (1 << (i % 8))) == 0) continue;
                Check(i < rows.Length && pos + 4 <= tables.End);
                rows[i] = U32(pos);
                pos += 4;
            }
            if ((heaps & 0x40) != 0) pos += 4;
            Check(rows[0] == 1 && rows[32] == 1 && rows[35] <= 512);

            // ECMA-335 II.22. Calculate table positions without allocating rows.
            int Width(int tags, params int[] ids)
            {
                foreach (int i in ids) if (rows[i] >= (65536 >> tags)) return 4;
                return 2;
            }
            int Index(int i) => rows[i] >= 65536 ? 4 : 2;
            int type = Width(2, 2, 1, 27), method = Width(1, 6, 10), impl = Width(2, 38, 35, 39);
            int attribute = Width(5, 6,4,1,2,8,9,10,0,14,23,20,17,26,27,32,35,38,39,40,42,44,43);
            int[] widths =
            {
                2 + str + 3 * id, Width(2, 0,26,35,1) + 2 * str, 4 + 2 * str + type + Index(4) + Index(6),
                Index(4), 2 + str + blob, Index(6), 8 + str + blob + Index(8), Index(8), 4 + str,
                Index(2) + type, Width(3, 2,1,26,6,27) + str + blob, 2 + Width(2, 4,8,23) + blob,
                attribute + Width(3, 6,10) + blob, Width(1, 4,8) + blob, 2 + Width(2, 2,6,32) + blob,
                6 + Index(2), 4 + Index(4), blob, Index(2) + Index(20), Index(20), 2 + str + type,
                Index(2) + Index(23), Index(23), 2 + str + blob, 2 + Index(6) + Width(1, 20,23),
                Index(2) + 2 * method, str, blob, 2 + Width(1, 4,6) + str + Index(26), 4 + Index(4), 8, 4,
                16 + blob + 2 * str, 4, 12, 12 + 2 * blob + 2 * str, 4 + Index(35), 12 + Index(35),
                4 + str + blob, 8 + 2 * str + impl, 8 + str + impl, 2 * Index(2),
                4 + Width(1, 2,6) + str, method + blob, Index(42) + type
            };
            var offsets = new long[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                offsets[i] = pos;
                pos += widths[i] * rows[i];
                Check(pos <= tables.End);
            }
            long ReadIndex(long at, int width) => width == 4 ? U32(at) : U16(at);
            string NameAt(long at) => ReadName(strings.Begin + ReadIndex(at, str), strings.End, 1024);
            string VersionAt(long at) => $"{U16(at)}.{U16(at + 2)}.{U16(at + 4)}.{U16(at + 6)}";

            long mvidIndex = ReadIndex(offsets[0] + 2 + str, id);
            long mvidAt = guid.Begin + 16 * (mvidIndex - 1);
            Check(mvidIndex > 0 && mvidAt + 16 <= guid.End);
            var mvid = new byte[16];
            Buffer.BlockCopy(bytes, start + (int)mvidAt, mvid, 0, mvid.Length);
            string name = NameAt(offsets[32] + 16 + blob);
            var references = new string[(int)rows[35]];
            int chars = 0;
            for (int i = 0; i < references.Length; i++)
            {
                long row = offsets[35] + widths[35] * i;
                string reference = NameAt(row + 12 + blob);
                chars += reference.Length;
                Check(chars <= 32768);
                references[i] = reference + ", Version=" + VersionAt(row);
            }
            image.Kind = "DOTNET";
            image.Name = name;
            image.Version = VersionAt(offsets[32] + 4);
            image.Mvid = new Guid(mvid).ToString("D");
            image.References = references;
            image.CorFlags = U32(cor + 16);
            image.Code = CodeInspection.Inspect(bytes, start, name, rows, widths, offsets, str, blob,
                streams, Map, (image.CorFlags & 1) != 0, image.Size == available ? library : null, cor);
            // Optional original filename. It must never become an export path.
            if (ReadIndex(offsets[0] + 2, str) != 0)
                image.ModuleName = NameAt(offsets[0] + 2);
        }
        catch (Exception e) when (e is InvalidDataException || e is DecoderFallbackException)
        {
            if (image.Kind == "NATIVE_PE") return image;
            image.Warning = image.Kind == "DOTNET" ? "Invalid module name." :
                "Unrecognized or incomplete CLI metadata, module without a manifest, or limit exceeded.";
        }
        return image;
    }
}
