using System;
using System.Collections.Generic;
using System.IO;

namespace CrpInspector;

// Read only the NRBF wire graph. Names and object IDs never identify live CLR objects.
internal static class Nrbf
{
    internal sealed class Block
    {
        public int Offset, Size, Id;
        public string Path = "";
        public bool Scripted;
    }

    private sealed class Schema
    {
        public string Type;
        public string[] Names;
        public byte[] Types, Args;
        public readonly Dictionary<string, int> Members = new(StringComparer.Ordinal);
    }

    private sealed class Node
    {
        public int Id;
        public string Text;
        public Schema Schema;
        public Block Block;
        public Dictionary<int, int> Links; // Array index or member ordinal -> object ID
    }

    private static readonly byte[] Widths = { 0,1,1,0,0,0,8,2,4,8,1,4,8,8,2,4,8 };
    private static readonly string[] Variants = { "Ground", "Elevated", "Bridge", "Slope", "Tunnel" };

    private static void Check(bool ok, string reason = "Corrupted structure")
    {
        if (!ok) throw new InvalidDataException(reason);
    }

    public static List<Block> Inspect(Reader r, out string summary, out string warning)
    {
        var nodes = new Dictionary<int, Node>();
        var schemas = new Dictionary<int, Schema>();
        var libraries = new HashSet<int>();
        var used = new HashSet<int>();
        var references = new HashSet<int>();
        var blocks = new List<Block>();
        int records = 0, fields = 0, textBytes = 0;

        string Text()
        {
            int start = r.Position;
            string value = r.Str();
            textBytes += r.Position - start;
            Check(textBytes <= 4194304, "Text limit exceeded");
            return value;
        }

        byte Extra(int type)
        {
            Check(type <= 7, "Unknown element type");
            if (type is 0 or 7) return r.U8();
            if (type is 3 or 4) Text();
            if (type == 4) used.Add(r.I32());
            return 0;
        }

        void Primitive(int type, int count = 1)
        {
            if (type >= Widths.Length || Widths[type] == 0)
                throw new InvalidDataException("Unsupported primitive type " + type);
            Check(count <= r.Remaining / Widths[type]);
            r.Skip(count * Widths[type]);
        }

        Schema ReadSchema(int tag, int id)
        {
            if (tag == 1)
            {
                Check(schemas.TryGetValue(r.I32(), out var old), "Missing schema");
                return old;
            }
            string type = Text();
            int n = r.Count(2, 1024);
            var def = new Schema { Type = type, Names = new string[n], Types = new byte[n], Args = new byte[n] };
            for (int i = 0; i < n; i++)
            {
                string name = def.Names[i] = Text();
                Check(!def.Members.ContainsKey(name), "Duplicate field");
                def.Members.Add(name, i);
            }
            for (int i = 0; i < n; i++) def.Types[i] = r.U8();
            for (int i = 0; i < n; i++) def.Args[i] = Extra(def.Types[i]);
            if (tag == 5) used.Add(r.I32());
            schemas.Add(id, def);
            return def;
        }

        void ReadArray(int tag, Node node, int depth)
        {
            int count = 1, type;
            if (tag == 7)
            {
                int shape = r.U8(), rank = r.I32();
                Check(shape <= 5 && rank > 0 && rank <= 32);
                for (int i = 0; i < rank; i++)
                {
                    int length = r.I32();
                    Check(length >= 0 && (long)count * length <= int.MaxValue);
                    count *= length;
                }
                if (shape >= 3) r.Skip(rank * 4);
                type = r.U8();
            }
            else
            {
                count = r.I32();
                Check(count >= 0);
                type = tag == 15 ? 0 : tag == 16 ? 2 : 1;
            }
            byte arg = Extra(type);
            if (type == 0 && arg == 2)
            {
                Check(blocks.Count < 4096, "Byte array limit exceeded");
                node.Block = new Block { Offset = r.Skip(count), Size = count, Id = node.Id };
                blocks.Add(node.Block);
            }
            else if (type == 0) Primitive(arg, count);
            else for (int i = 0; i < count;) i += Record(node, i, depth + 1, count - i);
        }

        int Record(Node parent, int field, int depth, int slots = 0)
        {
            Check(depth <= 64, "Nesting limit exceeded");
            int tag;
            do
            {
                Check(++records <= 150000, "Record limit exceeded");
                tag = r.U8();
                if (tag == 12)
                {
                    Check(libraries.Add(r.I32()), "Duplicate library");
                    Text();
                }
            } while (tag == 12);
            if (tag == 10) return 1;
            if (tag is 13 or 14)
            {
                int run = tag == 13 ? r.U8() : r.I32();
                Check(run > 0 && run <= slots);
                return run;
            }
            if (tag == 8)
            {
                Primitive(r.U8());
                return 1;
            }
            if (tag is not (1 or 4 or 5 or 6 or 7 or 9 or 15 or 16 or 17))
                throw new InvalidDataException("Unsupported record " + tag);
            int id = r.I32();
            if (parent != null)
            {
                parent.Links ??= new Dictionary<int, int>();
                parent.Links[field] = id;
            }
            if (tag == 9)
            {
                references.Add(id);
                return 1;
            }
            Check(id != 0 && !nodes.ContainsKey(id), "Duplicate or zero ID");
            var node = new Node { Id = id };
            nodes.Add(id, node);
            if (tag == 6) node.Text = Reader.Clip(Text());
            else if (tag >= 7) ReadArray(tag, node, depth);
            else
            {
                var def = node.Schema = ReadSchema(tag, id);
                fields += def.Names.Length;
                Check(fields <= 500000, "Field limit exceeded");
                for (int i = 0; i < def.Names.Length; i++)
                {
                    if (def.Types[i] == 0) Primitive(def.Args[i]);
                    else Record(node, i, depth + 1);
                }
            }
            return 1;
        }

        // Follow a fixed number of links only after all reference IDs have been checked.
        Node Follow(Node node, string key)
        {
            if (node?.Schema == null || node.Links == null || !node.Schema.Members.TryGetValue(key, out int field))
                return null;
            return node.Links.TryGetValue(field, out int id) ? nodes[id] : null;
        }

        void Scripts(Node root)
        {
            if (root.Schema?.Type != "AdaptiveRoads.Manager.AssetData") return;
            foreach (string variant in Variants)
            {
                var net = Follow(Follow(root, variant), "NetData");
                var pairs = Follow(Follow(net, "ScriptedFlags"), "KeyValuePairs");
                if (pairs?.Links == null || pairs.Schema != null) continue;
                foreach (var pair in pairs.Links)
                {
                    var wrapper = Follow(nodes[pair.Value], "value");
                    if (wrapper?.Schema?.Type != "AdaptiveRoads.CustomScript.ExpressionWrapper") continue;
                    var block = Follow(wrapper, "AssemblyData")?.Block;
                    if (block == null || block.Path.Length >= 1024) continue;
                    string label = Follow(wrapper, "Name")?.Text;
                    if (string.IsNullOrEmpty(label)) label = "#" + wrapper.Id;
                    string path = $"{variant}.NetData.ScriptedFlags.KeyValuePairs[{pair.Key}].value.ExpressionWrapper.AssemblyData ({label})";
                    block.Path = block.Scripted ? Reader.Clip(block.Path + " | " + path, 1024) : path;
                    block.Scripted = true;
                }
            }
        }

        void LabelOtherArrays()
        {
            foreach (var owner in nodes.Values)
            {
                if (owner.Links == null) continue;
                foreach (var link in owner.Links)
                {
                    var block = nodes[link.Value].Block;
                    if (block == null || block.Path.Length != 0) continue;
                    var def = owner.Schema;
                    string member = def == null ? $"[{link.Key}]" : "." + Reader.Clip(def.Names[link.Key]);
                    string type = string.IsNullOrEmpty(def?.Type) ? "Array" : Reader.Clip(def.Type);
                    block.Path = $"#{owner.Id} {type}{member} → NRBF Byte[] #{block.Id}";
                }
            }
        }

        summary = "NRBF · UNRESOLVED";
        warning = null;
        try
        {
            Check(r.U8() == 0);
            int rootId = r.I32();
            r.Skip(4); // HeaderId
            Check(r.I32() == 1 && r.I32() == 0, "Version other than 1.0");
            while (r.Peek() != 11) Record(null, 0, 0);
            r.Skip(1);
            Check(r.Remaining == 0, "Data after MessageEnd");
            Check(nodes.TryGetValue(rootId, out var root), "Missing root");
            foreach (int id in references) Check(nodes.ContainsKey(id), "Missing object");
            Check(used.IsSubsetOf(libraries), "Missing library");
            Scripts(root);
            if (blocks.Exists(b => !b.Scripted)) LabelOtherArrays();
            string label = string.IsNullOrEmpty(root.Schema?.Type) ? "#" + rootId : Reader.Clip(root.Schema.Type, 200);
            summary = $"NRBF 1.0 · {label} · objects: {nodes.Count}";
        }
        catch (InvalidDataException e)
        {
            warning = $"NRBF +{r.Position} · {e.Message}";
        }
        foreach (var block in blocks)
            if (block.Path.Length == 0) block.Path = "NRBF Byte[] #" + block.Id;
        return blocks;
    }
}
