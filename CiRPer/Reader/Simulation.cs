using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrpInspector;

internal sealed partial class Package
{
    private static int Big(Reader r, int width)
    {
        int value = 0;
        while (width-- > 0) value = (value << 8) | r.U8();
        return value;
    }

    private static string Text(Reader r, bool read = false)
    {
        int head = r.U8();
        if (head == 255) return null;
        int count = ((head & 127) << 16) | Big(r, 2), width = head < 128 ? 2 : 1;
        if (!read)
        {
            r.Skip(count * width);
            return null;
        }
        if (count > 4096) throw new InvalidDataException("Simulation name too long.");
        var text = new char[count];
        int c = 128;
        for (int i = 0; i < count; i++)
            text[i] = (char)(c = (c + Big(r, width)) & (width == 1 ? 255 : 65535));
        return new string(text);
    }

    private static void SkipNumbers(Reader r, int count, int width) => Numbers(r, count, width, true);

    private static int[] Numbers(Reader r, int count, int width, bool skip = false)
    {
        var result = skip ? null : new int[count];
        int value = 0, delta = 0;
        for (int p = 0; p < count;)
        {
            int tag = r.U8(), length = (tag & (width == 1 || tag >= 128 ? 127 : 63)) + 1;
            if (length > count - p) throw new InvalidDataException("Invalid encoded number run.");
            if (skip)
            {
                if (tag < 128) r.Skip(length * (width == 1 || tag < 64 ? width : width / 2));
                p += length;
                continue;
            }
            unchecked
            {
                for (int i = 0; i < length; i++)
                {
                    if (tag < 64 || width == 1 && tag < 128) delta = Big(r, width) - value;
                    else if (tag < 128) delta += width == 2 ? (sbyte)r.U8() : (short)Big(r, 2);
                    result[p++] = value = (value + delta) & (width == 2 ? 65535 : width == 1 ? 255 : -1);
                }
            }
        }
        return result;
    }

    // Index once. A header error applies to every section, a missing range only to its caller.
    private bool ReadSections(World w)
    {
        if (w.Sections != null) return w.HeaderError == null;
        try
        {
            w.Sections = new();
            var source = w.Source ?? throw new InvalidDataException("Missing simulation record.");
            var r = new Reader(data, source.Offset, source.Size);
            int StreamVersion()
            {
                int high = Big(r, 2), low = Big(r, 2);
                return high <= 1 && low <= 322 ? low : (high << 16) | low;
            }
            const string assembly = ", Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
            string ObjectType()
            {
                if (r.U16() != 0xfefe) throw new InvalidDataException("Unsupported simulation object reference.");
                return Text(r, true);
            }
            int version = StreamVersion();
            if (ObjectType() != "SimulationMetaData" + assembly)
                throw new InvalidDataException("Unexpected simulation object type.");
            if (version is < 154 or > 121034)
            {
                w.HeaderError = "This simulation version is not supported yet.";
                return false;
            }
            if (version >= 161) Text(r);
            Text(r);
            if (version >= 292) Text(r);
            if (version >= 290) { Text(r); r.Skip(2); }
            if (version >= 322 && version != 109000) { r.Skip(8); Text(r); }
            if (version >= 298)
            {
                int overrides = Big(r, 4);
                if (overrides is < 0 or > 100000) throw new InvalidDataException("Invalid override count.");
                for (int i = 0; i < overrides; i++) { Text(r); r.Bool(); }
            }
            r.Skip(1);
            if (version >= 192) r.Skip(1);
            if (version >= 183) r.Skip(8);
            if (version >= 212) r.Skip(4);
            if (version >= 197) r.Skip(8);
            if (version >= 191) r.Skip(8);

            if (StreamVersion() != version || ObjectType() != "SimulationManager+Data" + assembly ||
                r.U8() != 254 || Text(r, true) != "SimulationManager")
                throw new InvalidDataException("Inconsistent simulation streams.");
            r.Skip(20);
            if (version >= 212) r.Skip(4);
            if (version < 183) r.Skip(8);
            if (version >= 164) r.Skip(32 * 4);
            int count = Big(r, 3);
            if (count is < 1 or > 512) throw new InvalidDataException("Invalid manager count.");
            var managers = new Dictionary<string, int>();
            for (int i = 0; i < count; i++)
            {
                string type = ObjectType() ?? throw new InvalidDataException("Missing manager type.");
                managers[type] = managers.ContainsKey(type) ? -1 : i;
            }
            if (version >= 186)
            {
                int blobs = Big(r, 4);
                if (blobs is < 0 or > 100000) throw new InvalidDataException("Invalid mod data count.");
                for (int i = 0; i < blobs; i++)
                {
                    string key = Text(r, true);
                    int high = r.U8();
                    int size = high == 255 ? 0 : (high << 16) | Big(r, 2);
                    if (key == "MoreTrees")
                        w.Sections[key] = w.Sections.ContainsKey(key) ? default : (source.Offset + r.Position, size);
                    r.Skip(size);
                }
            }
            if (r.U16() != 0) throw new InvalidDataException("Invalid simulation end tag.");

            // Only profiler labels outside mod blobs, with both neighbours in the manager list.
            string[][] chains =
            {
                new[] { "GameAreaManager", "TerrainManager", "WaterSimulation" },
                new[] { "InstanceManager", "NetManager", "BuildingManager", "CitizenManager", "TransferManager" },
                new[] { "TransferManager", "NaturalResourceManager", "ImmaterialResourceManager" },
                new[] { "ZoneManager", "PropManager", "TreeManager", "WeatherManager" },
                new[] { "WeatherManager", "VehicleManager", "TransportManager" }
            };
            var labels = chains.SelectMany(c => c).Distinct().ToArray();
            var tags = labels.ToDictionary(key => key, _ => -1);
            for (int p = source.Offset + r.Position; p <= source.End - 4; p++)
            {
                if (data[p] != 254 || data[p + 1] != 128 || data[p + 2] != 0) continue;
                foreach (string key in labels)
                {
                    if (key.Length != data[p + 3] || key.Length > source.End - p - 4) continue;
                    int j = 0;
                    while (j < key.Length && data[p + 4 + j] == ((key[j] - (j == 0 ? 128 : key[j - 1])) & 255)) j++;
                    if (j == key.Length) tags[key] = tags[key] == -1 ? p : -2;
                }
            }

            const string suffix = "+Data" + assembly;
            foreach (var chain in chains)
                for (int j = 1; j + 1 < chain.Length; j++)
                {
                    string prior = chain[j - 1], key = chain[j], next = chain[j + 1];
                    if (!managers.TryGetValue(key + suffix, out int i))
                    {
                        if (!managers.Keys.Any(k => k.StartsWith(key + "+Data,", StringComparison.Ordinal)))
                            w.Sections[key] = (-1, 0);
                        continue;
                    }
                    if (i <= 0 ||
                        !managers.TryGetValue(prior + suffix, out int left) || left != i - 1 ||
                        !managers.TryGetValue(next + suffix, out int right) || right != i + 1) continue;
                    int before = tags[prior], start = tags[key], end = tags[next];
                    if (before < 0 || start - before < prior.Length + 6 || end - start <= key.Length + 6) continue;
                    int previous = (data[start - 2] << 8) | data[start - 1];
                    int closing = (data[end - 2] << 8) | data[end - 1];
                    // BuildingManager may intern extra shared strings before CitizenManager starts.
                    if (previous < i || closing >= 0xfe00 || closing <= previous ||
                        key != "CitizenManager" && closing != previous + 1) continue;
                    start += 4 + key.Length;
                    w.Sections.Add(key, (start, end - 2 - start));
                }
            w.Version = version;
            return true;
        }
        catch (InvalidDataException e)
        {
            w.HeaderError = "Could not read the simulation header. " + e.Message;
            return false;
        }
    }

    private Reader Section(World w, string name)
    {
        if (!w.Sections.TryGetValue(name, out var span) && name == "MoreTrees") return null;
        if (span.Start == -1) throw new InvalidDataException("Section absent from the manager list.");
        if (span.Size == 0) throw new InvalidDataException("Unconfirmed simulation section: " + name);
        return new Reader(data, span.Start, span.Size);
    }

    private static byte[] Heights(Reader r, int version)
    {
        const int size = 1081;
        var pixels = new byte[size * size * 2];
        int value = 0, delta = 0, blocks = 0, index = 0;
        while (index < size * size)
        {
            int tag = r.U8(), length = (tag & (tag < 128 ? 63 : 127)) + 1;
            if (length > size * size - index) throw new InvalidDataException("Invalid height run.");
            for (int i = 0; i < length; i++, index++)
            {
                if (tag < 64) delta = ((r.U8() << 8) | r.U8()) - value;
                else if (tag < 128) delta += unchecked((sbyte)r.U8());
                value = (value + delta) & 65535;
                if (value != 0) blocks++;
                // Unity rows start at the bottom. Gray16 input to WPF is little-endian.
                int p = ((size - 1 - index / size) * size + index % size) * 2;
                pixels[p] = (byte)(value & 255);
                pixels[p + 1] = (byte)(value >> 8);
            }
        }
        SkipNumbers(r, blocks, 2);
        if (version >= 243) r.Skip(4);
        if (version >= 244)
            for (int i = 0; i < 3; i++)
                if (r.U8() != 255) r.Skip(2);
        if (r.Remaining != 0) throw new InvalidDataException("Unexpected terrain data.");
        return pixels;
    }

    private static byte[][] Resources(Reader r, int version)
    {
        const int size = 512 * 512;
        byte[] Plane(byte[] wooded = null)
        {
            var values = new byte[size];
            int tag = 0, left = 0, value = 0, delta = 0;
            // EncodedArray.Byte uses literal bytes or repeats the last delta. Unity stores bottom row first.
            for (int y = 511; y >= 0; y--)
            for (int p = y * 512; p < (y + 1) * 512; p++)
            {
                if (wooded != null && wooded[p] != 0) continue;
                if (left == 0)
                {
                    tag = r.U8();
                    left = (tag & 127) + 1;
                }
                if (tag < 128) delta = r.U8() - value;
                value = (value + delta) & 255;
                values[p] = (byte)value;
                left--;
            }
            if (left != 0) throw new InvalidDataException("Resource run exceeds its layer.");
            return values;
        }

        byte[] ore = Plane(), oil = Plane(), sand = Plane(), forest = Plane();
        int trees = 0;
        foreach (byte value in forest) if (value != 0) trees++;
        SkipNumbers(r, trees, 1);
        byte[] fertility = Plane(forest);
        if (version >= 223) SkipNumbers(r, size, 1); // Water
        byte[] shore = Plane(); // Before v223 Water doubles as Shore.
        SkipNumbers(r, size, 1); // Pollution
        if (version >= 265)
        {
            SkipNumbers(r, size, 1); // Burned
            SkipNumbers(r, size, 1); // Destroyed
        }
        SkipNumbers(r, 81 * 10, 4);
        r.Skip(32 + 2);
        if (r.Remaining != 0) throw new InvalidDataException("Unexpected natural resource data.");

        // UpdateTexture / AddResource. Weight sum 62, RGB24 rounds to the nearest byte.
        static int Sum(byte[] a, int p) => 14 * a[p] +
            7 * (a[p - 1] + a[p + 1] + a[p - 512] + a[p + 512]) +
            5 * (a[p - 513] + a[p - 511] + a[p + 511] + a[p + 513]);
        static byte Channel(int v) => (byte)((15810 + v + 62) / 124);
        var rgb = new byte[size * 3];
        for (int p = 0; p < size; p++)
        {
            int k = p * 3;
            if (p < 512 || p >= size - 512 || (p & 511) is 0 or 511)
            {
                rgb[k] = rgb[k + 1] = rgb[k + 2] = 128;
                continue;
            }
            rgb[k] = Channel(Sum(ore, p) - Sum(oil, p));
            rgb[k + 1] = Channel(Sum(sand, p) - Sum(fertility, p));
            int blue = 4 * Sum(shore, p) - Sum(forest, p);
            rgb[k + 2] = Channel(blue > 0 ? blue / 4 : blue);
        }
        return new[] { rgb, oil, ore, sand, fertility, forest, shore };
    }
}
