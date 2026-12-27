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
                if (link.Property != null || link.Use == null) continue;
                if (link.Model.Role == null) return "unspecified";
                detail |= link.Model.Role == "DETAIL";
                lod |= link.Model.Role == "LOD";
            }
        return detail && lod ? "shared" : detail ? "detail" : lod ? "lod" : "unspecified";
    }

    // Called only for a selected physical record. Null leaves the original BIN intact.
    private byte[] Reconstruct(Resource row, out string extension, out string reason, out object geometry)
    {
        geometry = null;
        extension = null;
        reason = "Unsupported record layout.";
        if (Version is < 3 or 11 or > 13 || row.Layer != "record") return null;
        if (row.NeedsReview || !(Valid(row, 4) || Valid(row, 2)))
        {
            reason = row.Error != null ? "Record integrity check failed." :
                row.Warning != null ? "Incomplete or unsupported record data." : "Record structure not confirmed.";
            return null;
        }

        var r = new Reader(data, row.Offset, row.Size);
        float Scalar()
        {
            float value = BitConverter.ToSingle(data, row.Offset + r.Skip(4));
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new InvalidDataException("Some material values are invalid.");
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
            int positions = r.Skip(vertices * 12);
            int Channel(int width, string label)
            {
                int n = r.Count(4 * width, vertices);
                if (n == 0) return -1;
                if (n != vertices) throw new InvalidDataException($"Incomplete {label} channel.");
                return r.Skip(n * width * 4);
            }
            Channel(4, "vertex color");
            int uv = Channel(2, "UV"), normals = Channel(3, "normal");
            Channel(4, "tangent");
            if (r.Count(32, r.Length) != 0 || r.Count(64, r.Length) != 0) return null; // Skin data.

            float F(int offset) => BitConverter.ToSingle(data, row.Offset + offset);
            static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
            bool Valid3(int p) => Finite(F(p)) && Finite(F(p + 4)) && Finite(F(p + 8));

            // Products of two finite Singles are exact in Double. Keep each rounding residual
            // when summing the six products of a projected triangle's signed double area.
            var terms = new double[6];
            bool Flat(int a, int b, int c, int u, int v)
            {
                int n = 0;
                void Add(double x)
                {
                    int kept = 0;
                    for (int i = 0; i < n; i++)
                    {
                        double y = terms[i], sum = x + y, z = sum - x;
                        double error = (x - (sum - z)) + (y - z);
                        if (error != 0) terms[kept++] = error;
                        x = sum;
                    }
                    if (x != 0) terms[kept++] = x;
                    n = kept;
                }
                Add((double)F(a + u) * F(b + v));
                Add((double)F(b + u) * F(c + v));
                Add((double)F(c + u) * F(a + v));
                Add(-(double)F(a + v) * F(b + u));
                Add(-(double)F(b + v) * F(c + u));
                Add(-(double)F(c + v) * F(a + u));
                return n == 0;
            }

            int groups = r.Count(4), start = r.Position;
            var ids = new int[vertices];
            var removed = new System.Collections.BitArray(r.Remaining / 12);
            int triangles = 0, skipped = 0;
            int Index()
            {
                int index = r.I32();
                if (index < 0 || index >= vertices) throw new InvalidDataException("Invalid vertex index.");
                return index;
            }
            for (int group = 0; group < groups; group++)
            {
                int indices = r.Count(4, r.Length);
                if (indices % 3 != 0) throw new InvalidDataException("Incomplete triangle data.");
                for (int i = 0; i < indices; i += 3, triangles++)
                {
                    int ia = Index(), ib = Index(), ic = Index();
                    int a = positions + ia * 12, b = positions + ib * 12, c = positions + ic * 12;
                    if (!Valid3(a) || !Valid3(b) || !Valid3(c))
                        throw new InvalidDataException("Invalid position referenced by a triangle.");
                    if (Flat(a, b, c, 0, 4) && Flat(a, b, c, 4, 8) && Flat(a, b, c, 8, 0))
                    {
                        removed[triangles] = true;
                        skipped++;
                    }
                    else ids[ia] = ids[ib] = ids[ic] = -1;
                }
            }
            if (!r.ZerosLeft()) throw new InvalidDataException("Unexpected mesh data.");
            if (triangles == skipped) throw new InvalidDataException($"No triangles left. Zero-area triangles: {skipped}.");

            bool BadUV(int i) => uv >= 0 && (!Finite(F(uv + i * 8)) || !Finite(F(uv + i * 8 + 4)));
            int badUVs = 0, badNormals = 0;
            for (int i = 0; i < vertices; i++)
            {
                if (ids[i] == 0) continue;
                if (BadUV(i)) badUVs++;
                int p = normals + i * 12;
                if (normals >= 0 && (!Valid3(p) || (F(p) == 0 && F(p + 4) == 0 && F(p + 8) == 0))) badNormals++;
            }
            if (badUVs != 0) uv = -1;
            if (badNormals != 0) normals = -1;

            // Keep the original point order across all surviving channels.
            string model = Stem(name, $"mesh_{row.Index}");
            Emit($"o {model}");
            int keptPoints = 0;
            for (int i = 0; i < vertices; i++)
            {
                int p = positions + i * 12;
                if (ids[i] == 0 && (!Valid3(p) || BadUV(i) || (normals >= 0 && !Valid3(normals + i * 12)))) continue;
                ids[i] = ++keptPoints;
                Emit($"v {F(p):G9} {F(p + 4):G9} {-F(p + 8):G9}");
            }
            if (uv >= 0)
                for (int i = 0; i < vertices; i++)
                    if (ids[i] != 0) Emit($"vt {F(uv + i * 8):G9} {F(uv + i * 8 + 4):G9}");
            if (normals >= 0)
                for (int i = 0; i < vertices; i++)
                {
                    if (ids[i] == 0) continue;
                    int p = normals + i * 12;
                    Emit($"vn {F(p):G9} {F(p + 4):G9} {-F(p + 8):G9}");
                }

            string Corner()
            {
                string v = ids[r.I32()].ToString(CultureInfo.InvariantCulture);
                if (normals < 0) return uv < 0 ? v : v + "/" + v;
                return uv < 0 ? v + "//" + v : v + "/" + v + "/" + v;
            }
            r = new Reader(data, row.Offset, row.Size);
            r.Skip(start);
            int face = 0;
            for (int group = 0; group < groups; group++)
            {
                int indices = r.Count(4, r.Length);
                Emit($"g submesh_{group}");
                for (int i = 0; i < indices; i += 3, face++)
                {
                    if (removed[face]) { r.Skip(12); continue; }
                    string a = Corner(), b = Corner(), c = Corner();
                    Emit($"f {a} {c} {b}");
                }
            }
            geometry = new { triangles, skippedZeroArea = skipped, writtenTriangles = triangles - skipped,
                removedUnusedVertices = vertices - keptPoints, invalidActiveUVs = badUVs, invalidActiveNormals = badNormals,
                uvWritten = uv >= 0, normalsWritten = normals >= 0 };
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
