using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace CrpInspector;

internal sealed partial class Workshop
{
    private readonly List<(Item File, string Type, string Name)> prefabs = new();
    private readonly List<(Item File, string Field, string Type, string Name)> roads = new();
    private readonly List<(Item File, string Full, string Short)> buildings = new();
    private readonly List<(Item File, Dictionary<string, bool> Paths)> animations = new();

    internal void BridgeAsset(Item file, Package package)
    {
        var parts = package.Rows.Where(x => x.Kind == "COMPONENT" && x.Layer == "object").ToLookup(x => x.Index);
        var settings = package.Rows.Where(x => x.Name == "MovableBridgeAIData" && x.Size == 20 &&
            x.Value("context") == "AssetDataWrapper+UserAssetData.m_AssetData").ToLookup(x => "#" + x.Index);
        foreach (var desc in package.Records.Where(x => x.IsDescription && x.Prefab != null))
        {
            var obj = desc.Prefab;
            string type = desc.Value("assetType") switch
            {
                "Building" => "BuildingInfo", "Road" or "RoadElevation" => "NetInfo",
                "Prop" or "PropVariation" => "PropInfo", _ => null
            };
            if (type == null) continue;
            var components = parts[obj.Index];
            var matches = components.Where(x => x.Name == type).Take(2).ToArray();
            if (matches.Length != 1 || obj.Name != obj.Value("name") || matches[0].Info.ContainsKey("assetLinksPartial"))
            {
                file.Review($"#{obj.Index} · incomplete or ambiguous {type} links.");
                continue;
            }
            var part = matches[0];
            string id = package.Name + "." + obj.Name;
            prefabs.Add((file, type, id));
            if (type == "BuildingInfo" && settings[desc.Value("target")].Any())
                file.Note($"{id} · linked MovableBridgeAIData (20 B). No proof of mod installation.");
            if (part.Value("m_UIEditorCategory") is "MovableBridge" or "MovableBridge_Static" or "MovableBridge_Movable")
                file.Note($"{id} · {type}.m_UIEditorCategory = {part.Value("m_UIEditorCategory")} (Movable Bridge category).");
            if (type == "BuildingInfo" && components.Any(x => x.Name is "UnityEngine.MeshRenderer" or "UnityEngine.SkinnedMeshRenderer"))
            {
                string name = obj.Name.EndsWith("_Data", StringComparison.Ordinal) ? obj.Name.Substring(0, obj.Name.Length - 5) : obj.Name;
                buildings.Add((file, $"assets/{package.Name}.{name}.prefab", $"assets/{name}.prefab"));
            }
            if (!part.Info.TryGetValue("assetLinks", out var links)) continue;
            foreach (var link in (List<string[]>)links)
            {
                if (roads.Count >= 32768) throw new InvalidDataException("Path and prop link limit.");
                if (link[0] == "path")
                    roads.Add((file, $"{id}.m_paths[{link[1]}].m_netInfo", "NetInfo", link[2]));
                if (link[0] == "laneProp" && link[3].Contains("."))
                    roads.Add((file, $"{id}.m_lanes[{link[1]}].m_laneProps.m_props[{link[2]}].m_prop", "PropInfo", link[3]));
            }
        }
    }

    internal void ResolveBridges()
    {
        var targets = prefabs.ToLookup(p => (p.Type, p.Name));
        foreach (var r in roads)
        {
            var hits = targets[(r.Type, r.Name)].Take(2).ToArray();
            string evidence = r.Field + " → " + r.Name;
            if (hits.Length == 1)
            {
                r.File.Link(hits[0].File, evidence);
                hits[0].File.Link(r.File, evidence);
            }
            else if (hits.Length > 1)
            {
                r.File.Ambiguous = true;
                foreach (var candidate in targets[(r.Type, r.Name)].Take(128))
                    r.File.Link(candidate.File, "Candidate · " + candidate.File.Name, false);
                r.File.Review(evidence + " · ambiguous package-qualified name.");
            }
            else
            {
                int dot = r.Name.IndexOf('.');
                string prefix = dot > 0 ? r.Name.Substring(0, dot) : "";
                if (ulong.TryParse(prefix, out ulong number) && number != 0 && number.ToString() == prefix &&
                    !r.Field.StartsWith(prefix + ".", StringComparison.Ordinal))
                {
                    r.File.External ??= r.Name + (FolderId == null ? "" : " · local folder " + FolderId);
                    r.File.Note(evidence + " · external Workshop reference, no exact local target.");
                }
                else r.File.Note(evidence + " · unresolved here.");
            }
        }

        foreach (var (bundle, paths) in animations)
        {
            string folder = DirectoryOf(bundle);
            if (!bundle.Name.Equals(folder + "animations.unity3d", StringComparison.OrdinalIgnoreCase))
            {
                bundle.Note("Custom Animation Loader (CAL) requires animations.unity3d beside the CRP.");
                continue;
            }
            var candidates = buildings.Where(b => DirectoryOf(b.File).Equals(folder, StringComparison.OrdinalIgnoreCase))
                .GroupBy(b => paths.ContainsKey(b.Full) ? b.Full : b.Short, StringComparer.OrdinalIgnoreCase);
            bool linked = false;
            foreach (var group in candidates)
            {
                if (!paths.TryGetValue(group.Key, out bool complete)) continue;
                bool multiple = group.Skip(1).Any();
                if (!complete || multiple)
                {
                    bundle.Ambiguous |= multiple;
                    foreach (var candidate in group.Take(128))
                        bundle.Link(candidate.File, "Candidate · " + candidate.File.Name, false);
                    if (multiple) bundle.Review(group.Key + " · multiple CAL targets.");
                    continue;
                }
                var asset = group.First().File;
                string proof = "CAL rule · same directory, BuildingInfo + renderer, " + group.Key +
                    " · loader installation and playback not verified.";
                bundle.Link(asset, proof);
                asset.Note(bundle.Name + " · " + proof);
                linked = true;
            }
            if (!linked) bundle.Note("No confirmed CAL pairing in this selection.");
        }
    }

    private byte[] UnityBlock(Reader r, int size, int codec)
    {
        if (size <= 0 || size > 64 * 1024 * 1024 || codec > 3)
            throw new InvalidDataException("Unsupported UnityFS block size or codec.");
        Charge(size);
        var bytes = new byte[size];
        int p = 0;
        void Copy(int distance, int length)
        {
            if (distance <= 0 || distance > p || length > size - p) throw new InvalidDataException("Invalid match.");
            for (int i = 0; i < length; i++, p++) bytes[p] = bytes[p - distance];
        }
        int Length(int n)
        {
            if (n == 15)
            {
                byte more;
                do { more = r.U8(); n += more; } while (n <= size && more == 255);
            }
            return n;
        }

        if (codec != 1)
        {
            while (r.Remaining > 0)
            {
                int token = codec == 0 ? 0 : r.U8();
                int literals = codec == 0 ? r.Remaining : Length(token >> 4);
                if (literals > size - p) throw new InvalidDataException("Invalid literal length.");
                for (int i = 0; i < literals; i++) bytes[p++] = r.U8();
                if (r.Remaining == 0) break;
                Copy(r.U16(), 4 + Length(token & 15));
            }
            if (p != size) throw new InvalidDataException("Short UnityFS block.");
            return bytes;
        }

        // Raw LZMA1. Only the Unity profile lc=3, lp=0, pb=2.
        if (r.U8() != 0x5D) throw new InvalidDataException("Unsupported LZMA properties.");
        uint dictionary = r.U32();
        if (dictionary == 0 || r.U8() != 0) throw new InvalidDataException("Invalid LZMA prefix.");
        uint code = (uint)IPAddress.NetworkToHostOrder(r.I32()), range = uint.MaxValue;
        var probability = Enumerable.Repeat(1024u, 1216 + 8 * 768).ToArray();
        int Bit(int index)
        {
            uint split = index < 0 ? range >> 1 : (range >> 11) * probability[index];
            int b = code < split ? 0 : 1;
            if (b == 1) code -= split;
            range = b == 0 || index < 0 ? split : range - split;
            if (index >= 0)
            {
                uint q = probability[index];
                probability[index] = b == 0 ? q + ((2048u - q) >> 5) : q - (q >> 5);
            }
            if (range < 1 << 24) { range <<= 8; code = (code << 8) | r.U8(); }
            return b;
        }
        int Tree(int start, int count, bool reverse = false)
        {
            int node = 1, value = 0;
            for (int i = 0; i < count; i++)
            {
                int b = Bit(start < 0 ? -1 : start + node);
                value |= b << i;
                node = node * 2 + b;
            }
            return reverse ? value : node - (1 << count);
        }
        int Match(int i) => Bit(i) == 0 ? 2 + Tree(i + 2 + 8 * (p & 3), 3) :
            Bit(i + 1) == 0 ? 10 + Tree(i + 34 + 8 * (p & 3), 3) : 18 + Tree(i + 66, 8);

        int state = 0, d0 = 1, d1 = 1, d2 = 1, d3 = 1;
        while (p < size || r.Remaining != 0 || code != 0)
        {
            int context = state * 4 + (p & 3);
            if (Bit(context) == 0)
            {
                if (p == size) throw new InvalidDataException("Excess LZMA data.");
                int model = 1216 + 768 * (p == 0 ? 0 : bytes[p - 1] >> 5);
                int symbol = 1, match = state >= 7 ? bytes[p - d0] : -1;
                while (symbol < 256)
                {
                    int predicted = match < 0 ? -1 : (match >> 7) & 1;
                    int b = Bit(model + symbol + 256 * (predicted + 1));
                    match = b == predicted ? match << 1 : -1;
                    symbol = symbol * 2 + b;
                }
                bytes[p++] = (byte)symbol;
                state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                continue;
            }

            int length;
            if (Bit(48 + state) == 0)
            {
                length = Match(560);
                int slot = Tree(160 + 64 * Math.Min(length - 2, 3), 6);
                long distance = slot;
                if (slot >= 4)
                {
                    int bits = (slot >> 1) - 1;
                    distance = (2L + (slot & 1)) << bits;
                    distance += slot < 14 ? Tree(416 + (int)distance - slot - 1, bits, true) :
                        ((long)Tree(-1, bits - 4) << 4) + Tree(544, 4, true);
                }
                if (distance == uint.MaxValue && length == 2 && p == size && r.Remaining == 0 && code == 0) break;
                if (distance >= p || distance >= dictionary) throw new InvalidDataException("Invalid LZMA distance.");
                (d3, d2, d1, d0) = (d2, d1, d0, (int)distance + 1);
                state = state < 7 ? 7 : 10;
            }
            else
            {
                bool single = false;
                if (Bit(60 + state) == 0) single = Bit(96 + context) == 0;
                else if (Bit(72 + state) == 0) (d0, d1) = (d1, d0);
                else if (Bit(84 + state) == 0) (d0, d1, d2) = (d2, d0, d1);
                else (d0, d1, d2, d3) = (d3, d0, d1, d2);
                length = single ? 1 : Match(882);
                state = state >= 7 ? 11 : single ? 9 : 8;
            }
            Copy(d0, length);
        }
        return bytes;
    }

    internal void Animation(Item file, byte[] input, ref bool scanned)
    {
        scanned = input.Length < 8 || Encoding.ASCII.GetString(input, 0, 8) != "UnityFS\0";
        if (scanned) return;
        file.Kind = "UnityFS";
        var h = new Reader(input, 8, input.Length - 8);
        static void Require(bool ok, string why)
        {
            if (!ok) throw new InvalidDataException("Invalid or unsupported Unity data: " + why);
        }
        static int Big(Reader s) => IPAddress.NetworkToHostOrder(s.I32());
        static void Align(Reader s) => s.Skip((-s.Position) & 3);
        static string Zero(Reader s)
        {
            var text = new StringBuilder();
            byte b;
            while ((b = s.U8()) != 0)
            {
                Require(b >= 32 && b <= 126 && text.Length < 256, "header string");
                text.Append((char)b);
            }
            return text.ToString();
        }

        int version = Big(h);
        string player = Zero(h), engine = Zero(h);
        file.Note($"UnityFS v{version} · {player} / {engine}");
        Require(version == 6 && IPAddress.NetworkToHostOrder(h.I64()) == input.Length, "bundle version or size");
        int packed = Big(h), unpacked = Big(h), flags = Big(h);
        Require((flags & ~3) == 0x40 && unpacked <= 65536, "directory layout");
        var index = UnityBlock(new Reader(input, 8 + h.Skip(packed), packed), unpacked, flags & 3);
        var map = new Reader(index, 0, index.Length);
        map.Skip(16);
        Require(Big(map) == 1, "expected one data block");
        int size = Big(map), compressed = Big(map), mode = map.U8() * 256 + map.U8();
        Require((mode & ~0x43) == 0 && compressed == h.Remaining, "block layout");
        Require(Big(map) == 1 && map.I64() == 0 && IPAddress.NetworkToHostOrder(map.I64()) == size && Big(map) == 4,
            "expected one complete serialized file");
        string cab = Zero(map);
        Require(map.Remaining == 0, "trailing directory data");
        string[] codecs = { "raw", "LZMA", "LZ4", "LZ4HC" };
        file.Note($"{cab} · index {codecs[flags & 3]} {packed} → {unpacked} B · {codecs[mode & 3]} {compressed} → {size} B");
        var data = UnityBlock(h, size, mode & 3);
        ScanCode(file, data, "UnityFS logical data");
        scanned = true;

        var header = new Reader(data, 0, size);
        int metadata = Big(header);
        Require(Big(header) == size && Big(header) == 17, "serialized file version or size");
        int start = Big(header);
        Require(header.I32() == 0 && start <= size && metadata >= 0 && start >= 20 && metadata <= start - 20, "header");
        var r = new Reader(data, 20, metadata);
        Require(Zero(r) == engine && engine.StartsWith("5.6.", StringComparison.Ordinal) && r.I32() == 19 && r.Bool(),
            "expected Unity 5.6 Win64 with a type tree");
        int[] classes = new int[r.Count(31, 512)];
        int tree = 0, nodes = 0, names = 0;
        for (int i = 0; i < classes.Length; i++)
        {
            int type = classes[i] = r.I32();
            r.Skip(type == 114 ? 35 : 19);
            int count = r.Count(24, 8192), strings = r.Count(1, metadata);
            if (type == 91)
            {
                Require(tree == 0, "duplicate AnimatorController schema");
                tree = 20 + r.Position;
                nodes = count;
                names = strings;
            }
            r.Skip(count * 24);
            r.Skip(strings);
        }
        int total = r.Count(20, 16384);
        Align(r);
        var objects = new Dictionary<long, (int Type, int Offset, int Size)>();
        long bundle = 0;
        for (int i = 0; i < total; i++)
        {
            long id = r.I64();
            int offset = r.I32(), length = r.I32(), indexOfType = r.I32();
            Require(id != 0 && !objects.ContainsKey(id) && offset >= 0 && length > 0 && offset <= size - start - length &&
                (uint)indexOfType < classes.Length, "object table");
            int type = classes[indexOfType];
            objects.Add(id, (type, start + offset, length));
            if (type != 142) continue;
            Require(bundle == 0, "multiple AssetBundle objects");
            bundle = id;
        }
        int end = start;
        foreach (var o in objects.Values.OrderBy(x => x.Offset))
        {
            Require(o.Offset >= end, "overlapping objects");
            end = o.Offset + o.Size;
        }

        int budget = 1000000;
        Reader ObjectAt(long id, int expected)
        {
            Require(--budget >= 0 && objects.ContainsKey(id), $"missing path ID {id} or graph limit");
            var o = objects[id];
            Require(o.Type == expected, $"path ID {id}, expected class {expected}");
            return new Reader(data, o.Offset, o.Size);
        }
        long Pointer(Reader s)
        {
            Require(s.I32() == 0, "external PPtr");
            long id = s.I64();
            Require(objects.ContainsKey(id), $"missing path ID {id}");
            return id;
        }
        var utf8 = new UTF8Encoding(false, true);
        string TextAt(Reader s)
        {
            int count = s.Count(1, 1024);
            var bytes = new byte[count];
            for (int i = 0; i < count; i++) bytes[i] = s.U8();
            Align(s);
            try { return utf8.GetString(bytes); }
            catch (DecoderFallbackException) { throw new InvalidDataException("Invalid Unity UTF-8."); }
        }

        // m_ControllerSize is not the serialized byte count. Follow the type tree to m_AnimationClips.
        void Clips(long id)
        {
            var ctrl = ObjectAt(id, 91);
            file.Note($"AnimatorController {id} · {TextAt(ObjectAt(id, 91))}");
            int limit = tree + nodes * 24;
            int Next(int field)
            {
                int next = field + 24;
                while (next < limit && data[next + 2] > data[field + 2])
                {
                    Require(--budget >= 0, "controller work limit");
                    next += 24;
                }
                return next;
            }
            void Skip(int field)
            {
                Require(--budget >= 0 && field < limit && data[field + 2] <= 32, "controller tree depth or work limit");
                int length = BitConverter.ToInt32(data, field + 12);
                if (data[field + 3] == 1)
                {
                    Require(field + 48 < Next(field), "array schema");
                    for (int j = ctrl.Count(); j > 0; j--) Skip(field + 48);
                }
                else if (length >= 0) ctrl.Skip(length);
                else
                {
                    int stop = Next(field);
                    Require(stop > field + 24, "missing field schema");
                    for (int j = field + 24; j < stop; j = Next(j)) Skip(j);
                }
                if ((BitConverter.ToInt32(data, field + 20) & 0x4000) != 0) Align(ctrl);
            }
            for (int field = tree + 24; field < limit; field = Next(field))
            {
                Require(data[field + 2] == 1, "controller field");
                int key = BitConverter.ToInt32(data, field + 8);
                const string label = "m_AnimationClips\0";
                if (key >= 0 && key <= names - label.Length && Encoding.ASCII.GetString(data, limit + key, label.Length) == label)
                {
                    int count = ctrl.Count(12, 512);
                    Require(count > 0, "empty m_AnimationClips");
                    for (int i = 0; i < count; i++)
                    {
                        long clip = Pointer(ctrl);
                        file.Note($"m_AnimationClips[{i}] → AnimationClip {clip} · {TextAt(ObjectAt(clip, 74))}");
                    }
                    return;
                }
                Skip(field);
            }
            throw new InvalidDataException("Missing m_AnimationClips schema.");
        }

        void Graph(long root)
        {
            var pending = new Queue<(long Go, long Transform, long Parent)>();
            var seen = new HashSet<long>();
            pending.Enqueue((root, 0, 0));
            bool animated = false, rendered = false;
            while (pending.Count != 0)
            {
                var (go, transform, parent) = pending.Dequeue();
                Require(seen.Add(go), "cycle or repeated GameObject");
                var obj = ObjectAt(go, 1);
                bool located = false;
                for (int n = obj.Count(12, 256); n > 0; n--)
                {
                    long id = Pointer(obj);
                    int type = objects[id].Type;
                    var component = ObjectAt(id, type);
                    Require(Pointer(component) == go, "component owner");
                    if (type == 4)
                    {
                        Require(!located && (transform == 0 || transform == id), "Transform backlink");
                        located = true;
                        component.Skip(40);
                        for (int j = component.Count(12, total); j > 0; j--)
                        {
                            long child = Pointer(component);
                            pending.Enqueue((Pointer(ObjectAt(child, 4)), child, id));
                        }
                        Require(component.I32() == 0 && component.I64() == parent, "Transform parent");
                    }
                    else if (type == 95)
                    {
                        component.Skip(16);
                        long controller = Pointer(component);
                        file.Note($"GameObject {go} → Animator {id} → controller {controller}");
                        Clips(controller);
                        animated = true;
                    }
                    else if (type == 137)
                    {
                        component.Skip(44);
                        component.Skip(component.Count(12) * 12);
                        component.Skip(56); // Static batch, three PPtrs, sorting, quality and aligned flags.
                        long mesh = Pointer(component);
                        file.Note($"GameObject {go} → SkinnedMeshRenderer {id} → Mesh {mesh} · {TextAt(ObjectAt(mesh, 43))}");
                        rendered = true;
                    }
                }
                Require(located, "missing Transform");
                obj.Skip(4);
                file.Note($"GameObject {go} · {TextAt(obj)}");
            }
            Require(animated && rendered, "missing Animator or skinned mesh");
        }

        var container = ObjectAt(bundle, 142);
        string name = TextAt(container);
        file.Note($"AssetBundle {name} · {total} objects, {classes.Length} types");
        if (name == "animations.unity3d") file.Note("CAL expects a unique internal bundle name.");
        int preload = container.Count(12);
        container.Skip(preload * 12);
        var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int i = container.Count(24, 256); i > 0; i--)
        {
            string path = TextAt(container);
            int first = container.I32(), count = container.I32();
            Require(first >= 0 && count >= 0 && first <= preload - count, "preload range");
            if (!path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)) { container.Skip(12); continue; }
            Require(!paths.ContainsKey(path), "duplicate prefab path");
            paths[path] = false;
            int local = container.I32();
            long root = container.I64();
            file.Note($"m_Container · {path} → file {local}, path ID {root}");
            try
            {
                Require(local == 0, "external prefab");
                Graph(root);
                paths[path] = true;
            }
            catch (InvalidDataException ex)
            {
                file.Review(path + " · incomplete animation graph. " + ex.Message);
            }
        }
        if (paths.Count == 0) file.Note("No prefab entry in m_Container.");
        else
        {
            if (paths.Values.Any(x => x)) file.Kind = "UnityFS / animation bundle";
            animations.Add((file, paths));
        }
    }
}
