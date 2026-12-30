using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrpInspector;

internal sealed partial class Package
{
    private delegate void Use(string category, int[] flags, int[] indices, string[] names, int offset = 0);

    private static string[] Prefabs(Reader r, string[] prior = null)
    {
        int count = Big(r, 2);
        var names = prior ?? new string[count];
        if (names.Length < count) Array.Resize(ref names, count);
        int budget = 4 * 1024 * 1024;
        for (int i = 0; i < count; i++)
        {
            names[i] = Text(r, true) ?? names[i];
            budget -= names[i]?.Length ?? 0;
            if (budget < 0) throw new InvalidDataException("Prefab name limit exceeded.");
        }
        return names;
    }

    internal void UsedAssets(World w)
    {
        if (!ReadSections(w)) return;
        w.Missing = new();
        w.Problems = new();
        var seen = new HashSet<string>();
        var entries = new List<(string Name, string Group)>();
        void Collect(string category, int[] flags, int[] indices, string[] names, int offset = 0)
        {
            var counted = new bool[names.Length];
            bool incomplete = false;
            foreach (int flagsValue in flags)
            {
                if (flagsValue == 0) continue;
                int index = indices[offset++];
                if ((flagsValue & 3) != 1) continue; // Created without Deleted
                if (index >= names.Length || string.IsNullOrWhiteSpace(names[index]))
                {
                    incomplete = true;
                    continue;
                }
                if (counted[index]) continue;
                counted[index] = true;
                string name = names[index];
                if (!seen.Add(name)) continue;
                string id = WorkshopId(name, out int dot);
                entries.Add((name, id ?? (dot >= 0 || name.EndsWith("_Data", StringComparison.Ordinal)
                    ? "Local / no Workshop ID" : "Built-in names / origin unverified")));
            }
            if (incomplete)
            {
                w.Missing.Add(category + " (missing names)");
                w.Problems.Add((category, "Some active definitions have missing or invalid name references."));
            }
            w.Read = true;
        }

        foreach (string part in new[] { "Building", "Net", "Prop", "Tree", "MoreTrees", "Vehicle", "Citizen" })
        {
            try
            {
                var r = Section(w, part == "MoreTrees" ? part : part + "Manager");
                switch (part)
                {
                    case "Building": Buildings(r, w.Version, Collect); break;
                    case "Net": Networks(r, w.Version, Collect); break;
                    case "Vehicle": Vehicles(r, w.Version, Collect); break;
                    case "Citizen": Citizens(r, w.Version, Collect); break;
                    default:
                        if (r != null) PropsAndTrees(r, w.Version, Collect, part == "MoreTrees" ? part : part + "s");
                        break;
                }
            }
            catch (InvalidDataException error)
            {
                string category = part switch
                {
                    "Net" => "Nodes, segments or attachments",
                    "Vehicle" => "Moving and parked vehicles",
                    "Citizen" => "Citizens and animals",
                    "MoreTrees" => "Additional trees",
                    _ => part + "s"
                };
                w.Missing.Add(category);
                w.Problems.Add((category, error.Message));
            }
        }
        w.Used = entries.ToLookup(e => e.Group, e => e.Name);
        w.Names = entries.Count;
        var ids = w.Used.Select(g => g.Key).Where(id => char.IsDigit(id[0])).ToArray();
        w.Ids = ids.Length;
        if (!w.Read) return;
        if (ids.Length > 0) w.Files.Add(Lists[1], Skyve(ids));
        if (w.Mods != null && (w.Mods.Count == 0 || w.Mods.Entries.Count > 0) &&
            (ids.Length > 0 || w.Mods.Ids.Length > 0 && w.Missing.Count == 0))
            w.Files.Add(Lists[2], Skyve(w.Mods.Ids.Union(ids)));
    }

    private static void Buildings(Reader r, int version, Use use)
    {
        var flags = Numbers(r, version >= 222 ? 49151 : 32767, 4);
        if (version >= 112030) SkipNumbers(r, flags.Length, 4);
        int extra = Big(r, 2) + Big(r, 2); // Guides and milestones follow the instance indices.
        var indices = Numbers(r, flags.Count(f => f != 0) + extra, 2);
        use("Buildings", flags, indices, Prefabs(r));
    }

    private static void Networks(Reader r, int version, Use use)
    {
        if (version < 115018) throw new InvalidDataException("Unsupported network layout.");
        int lanes = Numbers(r, 262143, 2).Count(f => f != 0);
        r.Skip(lanes * 3);
        for (int i = 0; i < 3; i++) SkipNumbers(r, lanes, 1);
        SkipNumbers(r, lanes, 2);

        var nodes = Numbers(r, 32767 * 2, 4).Where((_, i) => (i & 1) == 0).ToArray();
        int n = nodes.Count(f => f != 0);
        SkipNumbers(r, n * 2, 8);
        SkipNumbers(r, n, 1);
        SkipNumbers(r, n * 2, 2);
        for (int i = 0; i < n; i++)
        {
            r.Skip(12);
            int links = r.U8();
            if (links > 8) throw new InvalidDataException("Invalid node links.");
            r.Skip(links * 2 + (version >= 121007 ? 17 : 15));
        }

        var segments = Numbers(r, 36863, 4);
        SkipNumbers(r, segments.Length, 4);
        int s = segments.Count(f => f != 0);
        SkipNumbers(r, s * 2, 8);
        SkipNumbers(r, s * 2, 4);
        for (int i = 0; i < 3; i++) SkipNumbers(r, s, 1);
        SkipNumbers(r, s, 2);
        SkipNumbers(r, s, 1);
        if (version >= 121030) SkipNumbers(r, s, 1);

        string[] labels = { "Segment trees", "Left fences", "Right fences" };
        var attached = new int[version >= 120003 ? 3 : 1][];
        for (int j = 0; j < attached.Length; j++) attached[j] = new int[segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            if (segments[i] == 0) continue;
            segments[i] &= ~1024; // NetManager clears PathLength before resolving prefabs.
            if (segments[i] == 0) s--;
            r.Skip(56);
            foreach (var flags in attached)
                if (r.Bool()) flags[i] = segments[i];
            if (version >= 121005) r.Skip(4);
        }
        int extra = Big(r, 2) + Big(r, 2);
        var indices = Numbers(r, n + s + extra, 2);
        var names = Prefabs(r);
        use("Nodes", nodes, indices, names);
        use("Segments", segments, indices, names, n);
        for (int j = 0; j < attached.Length; j++)
        {
            var flags = attached[j];
            indices = Numbers(r, flags.Count(f => f != 0), 2);
            if (j != 0) names = Prefabs(r, names); // Fence tables extend NetInfo.
            use(labels[j], flags, indices, j == 0 ? Prefabs(r) : names);
        }
    }

    private static void PropsAndTrees(Reader r, int version, Use use, string category)
    {
        bool trees = category != "Props";
        int slots = trees ? 262143 : 65535;
        if (category == "MoreTrees")
        {
            if (Big(r, 4) != 0 || Big(r, 2) != 0xFEFE ||
                Text(r, true) != "TreeControl.ExpandedData.TreeDataContainer, TreeControl, Version=1.0.1.0, Culture=neutral, PublicKeyToken=null" ||
                Big(r, 4) != 0) throw new InvalidDataException("Unsupported MoreTrees format.");
            int size = Big(r, 4);
            if (size <= 262144 || size > 2097152) throw new InvalidDataException("Invalid MoreTrees capacity.");
            slots = size - 262144;
        }
        var flags = Numbers(r, slots, 2);
        if (trees)
            for (int i = 0; i < flags.Length; i++) flags[i] &= ~192; // Fire state is stored separately.
        int count = flags.Count(f => f != 0);
        var indices = Numbers(r, count, 2);
        var names = Prefabs(r);
        SkipNumbers(r, count, 2); // X
        SkipNumbers(r, count, 2); // Z
        if (trees)
        {
            if (version >= 266 || category == "MoreTrees") r.Skip(Big(r, 3) * 5);
        }
        else
        {
            SkipNumbers(r, count, 2); // Angle
            if (version >= 121026)
                for (int logo = 256; logo <= 512; logo *= 2)
                {
                    SkipNumbers(r, flags.Count(f => (f & 768) == logo), 2);
                    Prefabs(r); // Race teams and events are not PropInfo.
                }
        }
        if (r.Remaining != 0) throw new InvalidDataException("Unexpected scenery data.");
        use(category, flags, indices, names);
    }

    private static void Vehicles(Reader r, int version, Use use)
    {
        if (version < 205) throw new InvalidDataException("Unsupported vehicle layout.");
        var moving = Numbers(r, version >= 274 ? 32766 : 16383, 4);
        Array.Resize(ref moving, 16383); // Flags2 shares the stream, but does not signal occupancy.
        var parked = Numbers(r, 32767, 2);
        int m = moving.Count(f => f != 0), p = parked.Count(f => f != 0);
        var indices = Numbers(r, m + p, 2);
        var names = Prefabs(r);
        SkipNumbers(r, m, 1); // Gate
        if (version >= 121008) SkipNumbers(r, m, 2);
        if (version >= 121012)
        {
            SkipNumbers(r, m, 1);
            SkipNumbers(r, m, 1);
        }
        if (version >= 273) SkipNumbers(r, m, 2); // Water source
        r.Skip(m * (version >= 113012 ? 133 : 131) + p * 31);
        if (version >= 315) r.Skip(9);
        if (version >= 116013) r.Skip(8);
        if (r.Remaining != 0) throw new InvalidDataException("Unexpected vehicle data.");
        use("Moving vehicles", moving, indices, names);
        use("Parked vehicles", parked, indices, names, m);
    }

    private static void Citizens(Reader r, int version, Use use)
    {
        if (version < 204) throw new InvalidDataException("Unsupported citizen layout.");
        int residents = Numbers(r, 1048575, 4).Count(f => f != 0);
        SkipNumbers(r, residents, 1); // Health
        SkipNumbers(r, residents, 1); // Wellbeing
        SkipNumbers(r, residents, version >= 113007 ? 2 : 1); // Age
        SkipNumbers(r, residents, 1); // Family
        if (version >= 112007) SkipNumbers(r, residents, 1);
        if (version >= 117002) SkipNumbers(r, residents, 1);
        int units = Numbers(r, 524287, 2).Count(f => f != 0);
        for (int i = 0; i < units; i++)
        {
            int mask = r.U8();
            if (mask > 63) throw new InvalidDataException("Invalid citizen unit mask.");
            for (; mask != 0; mask &= mask - 1) r.Skip(3); // Five citizen slots and next unit
        }
        SkipNumbers(r, units, 2); // Goods
        var flags = Numbers(r, 65535, 4);
        int count = flags.Count(f => f != 0);
        var indices = Numbers(r, count, 2);
        var names = Prefabs(r);
        int stride = version < 121028 ? 62 : version == 121028 ? 66 : 64;
        r.Skip(count * stride + 8);
        if (version >= 247) r.Skip(3 * flags.Count(f => (f & 0x1000000) != 0));
        if (r.Remaining != 0) throw new InvalidDataException("Unexpected citizen data.");
        use("Citizens & animals", flags, indices, names);
    }
}
