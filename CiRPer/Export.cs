using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CrpInspector;

internal sealed partial class Package
{
    private sealed class ZipHashStream : CryptoStream
    {
        private readonly FileStream output;
        internal ZipHashStream(FileStream output, HashAlgorithm hash)
            : base(output, hash, CryptoStreamMode.Write, leaveOpen: true) => this.output = output;
        public override long Position
        {
            get => output.Position;
            set => throw new NotSupportedException();
        }
    }

    internal string ImageSuffix(Resource row) => imageFormats.ContainsKey(row) ? CandidateImageSuffix(row) : null;

    private string CandidateImageSuffix(Resource row)
    {
        if (row.Layer != "file" || row.NeedsReview || row.Index is not int id ||
            row.Info.ContainsKey("partialPE") || row.Info.ContainsKey("containsPE")) return null;
        var owner = Records[id];
        if (owner.NeedsReview || owner.Info.ContainsKey("partialPE") || owner.Info.ContainsKey("containsPE")) return null;
        return row.Kind switch
        {
            "JPEG" => ".jpg",
            "PNG" or "GIF" or "BMP" or "WEBP" or "DDS" => "." + row.Kind.ToLowerInvariant(),
            _ => null
        };
    }

    private static string Stem(string name, string fallback)
    {
        var stem = new StringBuilder();
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '-') stem.Append(c);
            else if (stem.Length > 0 && stem[stem.Length - 1] != '_') stem.Append('_');
            if (stem.Length == 72) break;
        }
        return stem.Length == 0 ? fallback : stem.ToString().TrimEnd('_');
    }

    private string EntryName(int i, Resource row)
    {
        string name = DisplayName(row, file: true);
        if ((name.Length is 32 or 64) && name.All(Uri.IsHexDigit)) name = row.Kind;
        string suffix = ImageSuffix(row) ?? ".bin";
        return $"resources/{i + 1:D6}_{Stem(name, "resource")}{suffix}";
    }

    internal sealed class ZipPlan
    {
        internal readonly Resource[] Originals, Excluded;
        internal readonly HashSet<Resource> Manual;
        internal readonly Dictionary<Resource, string> Paths = new();
        internal readonly List<(Resource Row, string Name, string Role)> Derived = new();
        internal const string ManifestName = "manifest.json";
        internal readonly string Guide;
        internal int Count => Originals.Length == 0 ? 0 : Originals.Length + Derived.Count + (Guide == null ? 1 : 2);

        internal ZipPlan(Package package, HashSet<Resource> selected, HashSet<Resource> manual,
            HashSet<Resource> excluded, bool obj, bool json)
        {
            Manual = new HashSet<Resource>(manual);
            Originals = new Resource[selected.Count];
            Excluded = new Resource[excluded.Count];
            int included = 0, omitted = 0;
            var pending = new HashSet<Resource>(selected);
            void Take(Resource row)
            {
                if (row != null && pending.Remove(row)) Originals[included++] = row;
            }
            // Keep the source row number in the path. Show shared items only at their first use.
            for (int i = 0; i < package.Rows.Count; i++)
            {
                var row = package.Rows[i];
                if (excluded.Contains(row)) Excluded[omitted++] = row;
                if (!selected.Contains(row)) continue;
                Paths.Add(row, package.EntryName(i, row));
                if (row.Type != 4) continue;
                Guide = "README.txt";
                Take(row);
                if (!package.relationships.TryGetValue(row, out var links)) continue;
                foreach (var b in links)
                {
                    if (b.Property == null) Take(b.Material);
                    else if (b.Texture != null && selected.Contains(b.Material)) Take(package.TextureImage(b.Texture));
                }
            }
            if (pending.Count != 0)
                foreach (var row in package.Rows) Take(row);
            foreach (var row in Originals)
            {
                if (!(obj && row.Type == 4 || json && row.Type == 2)) continue;
                string role = package.ModelRole(row);
                string stem = Path.GetFileNameWithoutExtension(Paths[row]);
                string suffix = role == "unspecified" ? "" : "_" + role;
                Derived.Add((row, "derived/" + stem + suffix + (row.Type == 4 ? ".obj" : ".json"), role));
            }
        }
    }

    private static object Description(string output, Resource row, bool manual)
    {
        string name = row.PE?.ModuleName ?? row.Value("sourceBlock") ?? row.Name;
        int dot = name.LastIndexOf('.');
        string suffix = dot > Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\')) && dot + 1 < name.Length
            ? name.Substring(dot) : null;
        string detected = row.PE != null ? (row.PE.Dll ? ".dll" : ".exe") : row.Kind switch
        {
            "CRAP" => ".crp", "JPEG" => ".jpg", "GZIP" => ".gz", "WAVE" => ".wav",
            "PNG" or "GIF" or "BMP" or "WEBP" or "DDS" or "ZIP" or "RAR" or "7Z" or "PDF" or "OGG"
                => "." + row.Kind.ToLowerInvariant(),
            _ => null
        };
        return new { output, manual, originalName = name, originalExtension = suffix,
            detectedExtension = detected, resource = row };
    }

    private void Readme(ZipArchive zip, ZipPlan plan, List<(Resource Row, string Result)> conversions)
    {
        var chosen = plan.Originals;
        var paths = plan.Paths;
        var results = conversions.ToLookup(c => c.Row, c => c.Result);
        // Only generated ZIP names can supply paths. Keep untrusted labels on one line.
        static string Label(string value)
        {
            var text = new StringBuilder(value.Length);
            foreach (char c in value)
                text.Append(char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ||
                    c is '\u2028' or '\u2029' or '/' or '\\' or ':' or '|' ? ' ' : c);
            return text.ToString();
        }

        string Result(Resource row) => results.Contains(row) ? string.Join(", ", results[row]) : "not requested.";
        using var writer = new StreamWriter(zip.CreateEntry(plan.Guide).Open(), new UTF8Encoding(false, true));
        writer.WriteLine($"CiRPer  |  {Label(Name)}  |  {Label(Main)}");
        writer.WriteLine("Keep the BIN files. They contain the original records.");
        writer.WriteLine("Open any listed OBJ in your 3D editor. Assign the textures below to each material manually.");
        writer.WriteLine("OBJ omits vertex colors and tangents. See manifest.json for face counts and channel omissions. Material JSON lists shader settings and texture references.");
        writer.WriteLine("See manifest.json for the complete list of exported DDS links.");
        if (relationshipLimited || relationshipPartial) writer.WriteLine("Some resource links could not be confirmed.");

        foreach (var mesh in chosen.Where(r => r.Type == 4))
        {
            writer.WriteLine();
            writer.WriteLine($"Mesh #{mesh.Index} | {Label(ObjectName(mesh))}");
            writer.WriteLine("BIN " + paths[mesh]);
            string obj = Result(mesh);
            writer.WriteLine("OBJ " + obj);
            if (obj.StartsWith("skipped.", StringComparison.Ordinal))
            {
                writer.WriteLine("The BIN file contains the original mesh.");
                if (LinkedDds(mesh, paths).Any())
                    writer.WriteLine("You can still use the included DDS textures.");
            }
            if (mesh.Info.TryGetValue("colors", out var colors) && colors is int n && n > 0)
                writer.WriteLine("Vertex colors are present in the BIN. OBJ omits them.");
            if (!relationships.TryGetValue(mesh, out var links))
            {
                writer.WriteLine("No local model use confirmed.");
                continue;
            }

            // The same material supplies the same property set for every use of this mesh.
            foreach (var group in links.GroupBy(b => b.Material))
            {
                var material = group.Key;
                writer.WriteLine();
                if (material != null)
                {
                    bool included = paths.TryGetValue(material, out string path);
                    writer.WriteLine($"Material #{material.Index} | {path ?? "Excluded from ZIP"}");
                    if (included) writer.WriteLine("JSON " + Result(material));
                }
                foreach (var use in group.Where(b => b.Property == null))
                    writer.WriteLine("Use " + Label(use.Use) + (material == null ? " | Material: " + use.Missing : ""));
                if (material == null || !paths.ContainsKey(material)) continue;
                if (!group.Any(b => b.Property != null))
                    writer.WriteLine(relationshipLimited || !CompleteReferences(material)
                        ? "Texture links not confirmed." : "No texture properties.");
                foreach (var property in group.Where(b => b.Property != null).GroupBy(b => b.Property))
                {
                    var link = property.First();
                    string key = "  " + Label(link.Property);
                    if (link.Texture == null)
                    {
                        writer.WriteLine(key + " | " + link.Missing);
                        continue;
                    }
                    var image = TextureImage(link.Texture);
                    string location = image == null ? "No separate image confirmed" :
                        !image.CanExport ? "No valid byte range" :
                        paths.TryGetValue(image, out string saved) ? saved :
                        ImageSuffix(image) == ".dds" ? "Excluded from ZIP" :
                        ImageSuffix(image) == null ? "BIN only, not selected" : "Not selected";
                    writer.WriteLine($"{key} #{link.Texture.Index} | {location}");
                    if (SharedTexture(link.Texture))
                        writer.WriteLine($"    Texture #{link.Texture.Index} is shared across models." +
                            (link.Texture.Value("name") == "" ? " The first confirmed use gives it the alias " +
                                Label(DisplayName(link.Texture, file: true)) + "." : ""));
                }
            }
        }
        foreach (var item in conversions)
            if (item.Row.Type == 2 && item.Result.StartsWith("skipped.", StringComparison.Ordinal) &&
                (!relationships.TryGetValue(item.Row, out var uses) ||
                 !uses.Any(b => b.Mesh != null && paths.ContainsKey(b.Mesh))))
                writer.WriteLine($"Other material #{item.Row.Index} | JSON {item.Result}");
    }

    private void Manifest(ZipArchive zip, ZipPlan plan, List<object> derived, int skipped)
    {
        var chosen = plan.Originals;
        var paths = plan.Paths;
        var json = new JavaScriptSerializer();
        using var writer = new StreamWriter(zip.CreateEntry(ZipPlan.ManifestName).Open(), new UTF8Encoding(false, true));
        writer.Write("{\"source\":");
        writer.Write(json.Serialize(new { FileName, Sha256, Size, Name, Version, PackageVersion, Main,
            HeaderEnd, IndexEnd, DataStart, count = Records.Count, Matched, Warnings,
            planned = plan.Count, written = plan.Count - skipped,
            guide = plan.Guide, manifest = ZipPlan.ManifestName }));
        // Deduplicate provenance for many children of the same physical asset.
        writer.Write(",\n\"records\":[");
        bool comma = false;
        foreach (var index in chosen.Where(x => x.Index.HasValue).Select(x => x.Index.Value).Distinct())
        {
            if (comma) writer.Write(',');
            writer.WriteLine();
            writer.Write(json.Serialize(Records[index]));
            comma = true;
        }
        writer.Write("],\n\"entries\":[");
        for (int i = 0; i < chosen.Length; i++)
        {
            if (i != 0) writer.Write(',');
            writer.WriteLine();
            writer.Write(json.Serialize(Description(paths[chosen[i]], chosen[i], plan.Manual.Contains(chosen[i]))));
        }
        writer.Write("],\n\"excluded\":[");
        comma = false;
        foreach (var row in plan.Excluded)
        {
            if (comma) writer.Write(',');
            writer.Write(json.Serialize(new { row.Index, row.Layer, row.Offset, row.Size, row.Sha256 }));
            comma = true;
        }
        writer.Write("],\n\"modelUses\":[");
        comma = false;
        foreach (var mesh in chosen.Where(r => r.Type == 4))
            if (relationships.TryGetValue(mesh, out var uses))
                foreach (var b in uses.Where(b => b.Property == null))
                {
                    if (comma) writer.Write(',');
                    bool active = b.Material != null && paths.ContainsKey(b.Material);
                    writer.Write(json.Serialize(new { mesh = mesh.Index, b.Model.Source, b.Model.Part, b.Model.Role, b.Model.Slot,
                        use = b.Use, material = active ? b.Material.Index : null,
                        excludedMaterial = active ? null : b.Material?.Index,
                        state = active ? "included" : b.Missing?.ToLowerInvariant() ?? "excluded" }));
                    comma = true;
                }
        // Source references only. The plan alone determines which resources are written.
        writer.Write("],\n\"sourceModelPairs\":[");
        comma = false;
        if (chosen.Any(r => r.Type == 4))
            foreach (var pair in ModelPairs(paths))
            {
                if (comma) writer.Write(',');
                writer.Write(json.Serialize(pair));
                comma = true;
            }
        // One assignment per source property, even without an exportable image.
        writer.Write("],\n\"textureAssignments\":[");
        comma = false;
        var excluded = new HashSet<Resource>(plan.Excluded);
        foreach (var material in chosen.Where(r => r.Type == 2))
            if (relationships.TryGetValue(material, out var bindings))
                foreach (var b in bindings.TakeWhile(b => b.Use == null))
                {
                    if (comma) writer.Write(',');
                    var image = b.Texture == null ? null : TextureImage(b.Texture);
                    string state = b.Missing?.ToLowerInvariant() ?? (image == null ? "no separate image" :
                        paths.ContainsKey(image) ? "included" : excluded.Contains(image) ? "excluded" : "not selected");
                    writer.Write(json.Serialize(new { material = material.Index, property = b.Property,
                        texture = b.Texture?.Index, state }));
                    comma = true;
                }
        writer.Write("],\n\"linkedTextures\":[");
        comma = false;
        foreach (var row in chosen.Where(r => r.Type is 2 or 4))
            foreach (var (image, link) in LinkedDds(row, paths))
            {
                if (comma) writer.Write(',');
                writer.WriteLine();
                writer.Write(json.Serialize(new { mesh = link.Mesh?.Index, use = link.Use, material = link.Material.Index,
                    link.Model.Source, link.Model.Part, link.Model.Role, link.Model.Slot,
                    property = link.Property, texture = image.Index, output = paths[image] }));
                comma = true;
            }
        if (derived.Count != 0)
        {
            writer.Write("],\n\"derived\":[");
            for (int i = 0; i < derived.Count; i++)
            {
                if (i != 0) writer.Write(',');
                writer.WriteLine();
                writer.Write(json.Serialize(derived[i]));
            }
        }
        writer.WriteLine("]}");
    }

    internal (int Generated, int Skipped) Export(string path, ZipPlan plan)
    {
        var chosen = plan.Originals;
        var paths = plan.Paths;
        if (chosen.Length == 0 || !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select resources and choose a new .zip file.");
        LocalFile(path, false);
        using var input = OpenSource(source);
        using var hash = SHA256.Create();
        if (input.Length != Size || Hex(hash.ComputeHash(input)) != Sha256)
            throw new IOException("The CRP file has changed since inspection. Reopen the source.");
        var available = new HashSet<Resource>(Rows);
        foreach (var item in chosen)
            if (!available.Remove(item) || !item.CanExport || item.Offset < 0 ||
                item.Size < 0 || item.Offset > Size - item.Size)
                throw new InvalidDataException("Invalid or duplicate selection.");

        // One new file. Neither a loose payload nor a staging directory ever exists.
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var written = SHA256.Create();
        int generated = 0, skipped = 0;
        try
        {
            // Hash the outgoing ZIP byte stream. No second archive reader or extraction.
            using (var meter = new ZipHashStream(output, written))
            {
                using var zip = new ZipArchive(meter, ZipArchiveMode.Create, leaveOpen: true);
                for (int i = 0; i < chosen.Length; i++)
                {
                    var item = chosen[i];
                    if (Hex(hash.ComputeHash(data, item.Offset, item.Size)) != item.Sha256)
                        throw new InvalidDataException("Block contents have changed.");
                    string name = paths[item];
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    using var stream = entry.Open();
                    stream.Write(data, item.Offset, item.Size);
                }
                var derived = new List<object>();
                var conversions = new List<(Resource Row, string Result)>();
                if (plan.Derived.Count != 0)
                {
                    int remaining = MaxBytes;
                    foreach (var (row, outputName, role) in plan.Derived)
                    {
                        string original = paths[row];
                        const string limit = "The 256 MiB budget for derived files would be exceeded.";
                        string extension = null, reason = limit;
                        object geometry = null;
                        var bytes = remaining == 0 ? null : Reconstruct(row, out extension, out reason, out geometry);
                        if (bytes == null || bytes.Length > remaining)
                        {
                            skipped++;
                            if (bytes != null) reason = limit;
                            conversions.Add((row, "skipped. " + reason));
                            derived.Add(new { original, row.Index, sourceSha256 = row.Sha256, planned = outputName, skipped = reason });
                            continue;
                        }
                        remaining -= bytes.Length;
                        var entry = zip.CreateEntry(outputName, CompressionLevel.Fastest);
                        using (var stream = entry.Open()) stream.Write(bytes, 0, bytes.Length);
                        conversions.Add((row, outputName));
                        generated++;
                        derived.Add(new { original, row.Index, row.Offset, row.Size, sourceSha256 = row.Sha256,
                            output = outputName, length = bytes.Length, sha256 = Hex(hash.ComputeHash(bytes)), role, geometry,
                            operation = extension == ".obj"
                                ? "Static OBJ: local (x,y,-z), optional normals (x,y,-z), triangles (a,c,b), one-based indices, optional UV unchanged, groups by submesh. No colors, tangents or materials."
                                : "Material JSON: ordered shader properties and texture checksums. No submesh assignment." });
                    }
                }
                if (plan.Guide != null) Readme(zip, plan, conversions);
                Manifest(zip, plan, derived, skipped);
            }
            output.Flush(true);
            output.Position = 0;
            if (!written.Hash.SequenceEqual(hash.ComputeHash(output)))
                throw new IOException("Written ZIP bytes do not match the outgoing stream.");
            return (generated, skipped);
        }
        catch
        {
            // Truncate only the file created above, never delete by path.
            try { output.SetLength(0); }
            catch (IOException) { } // Preserve the original write failure.
            throw;
        }
    }
}
