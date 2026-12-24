using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace CrpInspector;

internal sealed partial class Package
{
    private string ModelRole(Resource row)
    {
        bool detail = false, lod = false;
        if (relationships.TryGetValue(row, out var links))
            foreach (var link in links)
            {
                if (link.Texture != null || link.Use == null) continue;
                detail |= link.Use.EndsWith(" · DETAIL", StringComparison.Ordinal);
                lod |= link.Use.EndsWith(" · LOD", StringComparison.Ordinal);
            }
        return detail && lod ? "shared" : detail ? "detail" : lod ? "lod" : "unspecified";
    }

    // Called only for a selected physical record. Null leaves the original BIN intact.
    private byte[] Reconstruct(Resource row, out string extension, out string reason)
    {
        extension = null;
        reason = "Unsupported record layout.";
        if (Version is < 3 or 11 or > 13 || row.Layer != "record") return null;
        if (row.NeedsReview || !(Valid(row, 4) || Valid(row, 2)))
        {
            reason = row.Error != null ? "Record integrity check failed." :
                row.Warning != null ? "Incomplete or unsupported record data." : "Record structure not confirmed.";
            return null;
        }

        string channel = "material";
        var r = new Reader(data, row.Offset, row.Size);
        float Scalar()
        {
            float value = BitConverter.ToSingle(data, row.Offset + r.Skip(4));
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException($"Some {channel} values are invalid.");
            return value;
        }

        try
        {
            if (r.Bool()) return null;
            r.Str(2048); // Native.Inspect already checked the root and assembly.
            string name = r.Str(2048);
            if (row.Type == 2)
            {
                if (row.Size > 256 * 1024)
                    throw new InvalidDataException("Material exceeds the 256 KiB limit.");
                string shader = r.Str(2048);
                int count = r.Count(6);
                if (count > 4096) throw new InvalidDataException("Material property count limit exceeded.");
                var json = new JavaScriptSerializer();
                var result = new StringBuilder("{\n  \"name\": ").Append(json.Serialize(name))
                    .Append(",\n  \"shader\": ").Append(json.Serialize(shader)).Append(",\n  \"properties\": [");
                for (int i = 0; i < count; i++)
                {
                    int tag = r.I32();
                    string property = r.Str(4096);
                    object descriptor = tag switch
                    {
                        0 => new { property, rgba = new[] { Scalar(), Scalar(), Scalar(), Scalar() } },
                        1 => new { property, xyzw = new[] { Scalar(), Scalar(), Scalar(), Scalar() } },
                        2 => new { property, value = Scalar() },
                        3 => new { property, textureChecksum = r.Bool() ? null : r.Str(4096) },
                        _ => throw new InvalidDataException("Unsupported material property.")
                    };
                    if (i != 0) result.Append(',');
                    result.Append("\n    ").Append(json.Serialize(descriptor));
                }
                if (!r.ZerosLeft()) throw new InvalidDataException("Unexpected material data.");
                extension = ".json";
                return Encoding.UTF8.GetBytes(result.Append("\n  ]\n}\n").ToString());
            }

            using var bytes = new MemoryStream();
            using var writer = new StreamWriter(bytes, new UTF8Encoding(false), 4096, true) { NewLine = "\n" };
            int budget = 32 * 1024 * 1024;
            void Emit(FormattableString line)
            {
                string text = FormattableString.Invariant(line);
                budget -= Encoding.UTF8.GetByteCount(text) + 1;
                if (budget < 0) throw new InvalidDataException("OBJ exceeds the 32 MiB limit.");
                writer.WriteLine(text);
            }

            int vertices = r.Count(12, r.Length);
            if (vertices == 0) throw new InvalidDataException("Empty mesh — no vertices");
            int Channel(int width, string label)
            {
                channel = label;
                int n = r.Count(4 * width, vertices);
                if (n != 0 && n != vertices) throw new InvalidDataException($"Incomplete {label} channel.");
                return n;
            }

            // Unity +Z forward to OBJ -Z forward, both Y up. Reverse triangle order below.
            string model = Stem(name, $"mesh_{row.Index}");
            Emit($"o {model}");
            channel = "position";
            for (int i = 0; i < vertices; i++)
                Emit($"v {Scalar():G9} {Scalar():G9} {-Scalar():G9}");
            int colors = Channel(4, "vertex color");
            for (int i = 0; i < colors * 4; i++) Scalar();
            int uv = Channel(2, "UV");
            for (int i = 0; i < uv; i++)
                Emit($"vt {Scalar():G9} {Scalar():G9}");
            int normals = Channel(3, "normal");
            for (int i = 0; i < normals; i++)
                Emit($"vn {Scalar():G9} {Scalar():G9} {-Scalar():G9}");
            int tangents = Channel(4, "tangent");
            for (int i = 0; i < tangents * 4; i++) Scalar();
            if (r.Count(32, r.Length) != 0 || r.Count(64, r.Length) != 0) return null; // Skin data.

            string Corner()
            {
                int index = r.I32();
                if (index < 0 || index >= vertices) throw new InvalidDataException("Invalid vertex index.");
                string v = (index + 1).ToString(CultureInfo.InvariantCulture);
                if (normals == 0) return uv == 0 ? v : v + "/" + v;
                return uv == 0 ? v + "//" + v : v + "/" + v + "/" + v;
            }

            int groups = r.Count(4);
            bool faces = false;
            for (int group = 0; group < groups; group++)
            {
                int indices = r.Count(4, r.Length);
                if (indices % 3 != 0) throw new InvalidDataException("Incomplete triangle data.");
                Emit($"g submesh_{group}");
                for (int i = 0; i < indices; i += 3)
                {
                    string a = Corner(), b = Corner(), c = Corner();
                    Emit($"f {a} {c} {b}");
                    faces = true;
                }
            }
            if (!faces) throw new InvalidDataException("No triangles.");
            if (!r.ZerosLeft()) throw new InvalidDataException("Unexpected mesh data.");
            writer.Flush();
            extension = ".obj";
            return bytes.ToArray();
        }
        catch (InvalidDataException error)
        {
            reason = error.Message;
            return null;
        }
    }
}
