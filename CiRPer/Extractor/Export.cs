using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using DdsChoice = (CrpInspector.Resource Image, CrpInspector.Resource Material, string Property,
    CrpInspector.Resource Mesh, string Role, int? Slot);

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
        if (!owner.CanExport || owner.NeedsReview || owner.Info.ContainsKey("partialPE") || owner.Info.ContainsKey("containsPE")) return null;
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

    internal string EntryName(Resource row)
    {
        string name = DisplayName(row, file: true);
        if ((name.Length is 32 or 64) && name.All(Uri.IsHexDigit)) name = row.Kind;
        string suffix = ImageSuffix(row) ?? ".bin";
        if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
            suffix == ".jpg" && name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.LastIndexOf('.'));
        return Stem(name, "resource") + suffix;
    }

    internal const string WorldPath = "derived/world/";

    internal sealed class ZipPlan
    {
        internal readonly Resource[] Originals, Excluded;
        internal readonly HashSet<Resource> Manual;
        internal readonly Dictionary<Resource, string> Paths = new();
        internal readonly List<(Resource Row, string Name, string Role, string Key)> Derived = new();
        internal readonly List<(Resource Image, string Name, string Set, string Role, string Property,
            char Channel, bool FromXY, string Key)> Maps = new();
        internal readonly List<(Resource Mesh, Resource Material, string Role, int? Slot, string Set, string Target)> MapUses = new();
        internal readonly List<string> MapNotes = new();
        internal Dictionary<int, (Resource Image, Resource Substitute)> ExclusionNotes;
        internal readonly (object Record, int? Detail, int? Lod)[] Pairs;
        internal readonly bool Constant, CalculateZ;
        internal DdsChoice[] Choices;
        internal readonly Dictionary<Resource, DdsChoice> Decisions = new();
        internal readonly HashSet<Resource> Inputs = new();
        internal int Choice = -1;
        internal readonly List<object> Contexts = new();
        internal readonly HashSet<string> Omitted = new();
        internal Dictionary<string, string[]> Merged;
        internal HashSet<string> Conflicts;
        internal readonly Dictionary<(Resource Dds, string Map), HashSet<Resource>> Gaps = new();
        internal Dictionary<Resource, string> Saved;
        internal int DerivedCount;
        internal const string ManifestName = "CiRPer Report.json";
        internal readonly string Guide;
        internal int Count => Saved.Count + DerivedCount == 0 ? 0 : Saved.Count + DerivedCount + (Guide == null ? 1 : 2);

        internal ZipPlan(Package package, HashSet<Resource> selected, HashSet<Resource> manual,
            HashSet<Resource> excluded, bool obj, bool json, bool maps, bool constant, bool calculateZ,
            ZipPlan previous, int? choice, HashSet<string> uncheckedFiles)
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
                Paths.Add(row, $"resources/{i + 1:D6}_" + package.EntryName(row));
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
            Dictionary<Resource, Resource> roots = null;
            if (Guide != null && (obj || maps))
            {
                Pairs = package.ModelPairs(Paths).ToArray();
                var edges = Pairs.Select(p => (p.Detail, p.Lod)).Distinct().ToArray();
                var partners = edges.ToLookup(p => p.Detail);
                roots = new();
                foreach (var group in edges.Where(p => p.Lod.HasValue).GroupBy(p => p.Lod.Value))
                {
                    var lod = package.Records[group.Key];
                    if (!Paths.ContainsKey(lod)) continue;
                    var detail = group.First().Detail;
                    if (package.relationshipLimited || group.Count() != 1 || partners[detail].Count() != 1)
                        MapNotes.Add($"Mesh #{group.Key} · Pair not unique or incomplete. Match names manually.");
                    else if (detail.HasValue && Paths.ContainsKey(package.Records[detail.Value]))
                        roots.Add(lod, package.Records[detail.Value]);
                }
            }
            HashSet<Resource> loose = null;
            bool materialSelected = false;
            foreach (var row in Originals)
            {
                if (maps && row.Type == 2) materialSelected = true;
                if (maps && manual.Contains(row))
                {
                    bool parent = row.Layer == "record" && (row.Type == 3 || row.Value("root") == "ColossalFramework.UI.UITextureAtlas");
                    var image = parent ? package.TextureImage(row) : row.Layer == "file" &&
                        row.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP" ? row : null;
                    if (parent && image != null && excluded.Contains(image)) MapNotes.Add($"#{row.Index} · Image excluded. Restore it to generate PNG.");
                    if (parent && image == null) MapNotes.Add($"#{row.Index} · No unique encoded image.");
                    if (image != null && !excluded.Contains(image))
                    {
                        if (package.ImageIssue(image) is string issue) MapNotes.Add($"#{image.Index} · {issue}");
                        else (loose ??= new()).Add(image);
                    }
                }
                if (!(obj && row.Type == 4 || json && row.Type == 2)) continue;
                string role = package.ModelRole(row);
                string name = row.Type == 4
                    ? ModelStem(row, role == "lod", roots) + (role == "lod" ? "_lod.obj" : ".obj")
                    : Path.GetFileNameWithoutExtension(Paths[row]) + (role == "unspecified" ? "" : "_" + role) + ".json";
                string path = "derived/" + name;
                Derived.Add((row, path, role, row.Type == 4 ? $"obj:{row.Index}" : path));
            }
            if (package.world is World world)
            {
                foreach (string file in world.Available)
                {
                    if (file.EndsWith(".txt", StringComparison.Ordinal) ? !Paths.ContainsKey(world.Root) :
                        !world.Included.Contains(file)) continue;
                    Guide = "README.txt";
                    string output = WorldPath + file;
                    Derived.Add((world.Root, output, file, output));
                }
            }
            if (previous != null && manual.Count != 0)
            {
                bool Active(Resource image) => manual.Contains(image) || manual.Contains(package.Records[image.Index.Value]);
                var slots = new HashSet<(Resource, Resource, string, int?)>();
                foreach (var c in previous.Decisions.Values)
                    if (c.Material != null && Active(c.Image)) slots.Add((c.Material, c.Mesh, c.Role, c.Slot));
                foreach (var c in previous.Decisions.Values)
                    if (Active(c.Image) || slots.Contains((c.Material, c.Mesh, c.Role, c.Slot))) Decisions.Add(c.Image, c);
            }
            if (choice is int index && previous?.Choices != null)
            {
                if (index >= 0 && index < previous.Choices.Length)
                {
                    var picked = previous.Choices[index];
                    Decisions[picked.Image] = picked;
                }
                else if (previous.Choice >= 0) Decisions.Remove(previous.Choices[previous.Choice].Image);
            }
            if (maps && (materialSelected || loose != null || MapNotes.Count != 0))
            {
                Constant = constant;
                CalculateZ = calculateZ;
                Guide = "README.txt";
                package.PlanMaps(this, roots, loose, excluded, uncheckedFiles);
                foreach (var map in Maps)
                    if (!Paths.ContainsKey(map.Image)) Inputs.Add(map.Image);
            }
            SelectOutputs(uncheckedFiles);
        }

        internal void Gap(Resource dds, string map, Resource mesh)
        {
            if (!Gaps.TryGetValue((dds, map), out var users)) Gaps.Add((dds, map), users = new());
            if (mesh != null) users.Add(mesh);
        }

        // A ZIP checkbox changes only the output list, not the inputs or map assignments.
        private void SelectOutputs(HashSet<string> uncheckedFiles)
        {
            Saved = Paths;
            DerivedCount = Derived.Count + Maps.Count;
            if (uncheckedFiles.Count == 0) return;
            foreach (var row in Originals)
                if (uncheckedFiles.Contains(Paths[row])) SetOutput(row, Paths[row], true);
            foreach (var d in Derived)
                if (uncheckedFiles.Contains(d.Key)) SetOutput(null, d.Name, true);
            ILookup<string, Resource> users = null;
            foreach (var m in Maps)
            {
                bool omit = uncheckedFiles.Contains(m.Key);
                if (Merged != null && Merged.TryGetValue(m.Key, out var keys) &&
                    keys.Any(k => uncheckedFiles.Contains(k) != omit))
                {
                    (Conflicts ??= new()).Add(m.Name);
                    SetOutput(null, m.Name, true);
                    continue;
                }
                if (omit)
                {
                    SetOutput(null, m.Name, true);
                    if (m.Channel == '*') continue;
                    users ??= MapUses.Where(u => Paths.ContainsKey(u.Material)).ToLookup(u => u.Set, u => u.Mesh);
                    foreach (var mesh in users[m.Set]) Gap(null, m.Name, mesh);
                    if (!users.Contains(m.Set)) Gap(null, m.Name, null);
                }
            }
        }

        internal void ToggleOutput(HashSet<string> uncheckedFiles, string key, string path, Resource original)
        {
            bool omit = !Omitted.Contains(path);
            void Remember(string id)
            {
                if (omit) uncheckedFiles.Add(id);
                else uncheckedFiles.Remove(id);
            }
            if (Merged != null && Merged.TryGetValue(key, out var keys))
            {
                foreach (string id in keys) Remember(id);
                Conflicts?.Remove(path);
            }
            else Remember(key);
            SetOutput(original, path, omit);
            if (original != null || !path.EndsWith(".png", StringComparison.Ordinal) ||
                path.StartsWith(WorldPath, StringComparison.Ordinal)) return;
            if (Maps.Any(m => m.Name == path && m.Channel == '*')) return;
            if (!omit) Gaps.Remove((null, path));
            else
            {
                Gap(null, path, null);
                string set = Maps.First(m => m.Name == path).Set;
                foreach (var u in MapUses)
                    if (u.Set == set && Paths.ContainsKey(u.Material)) Gap(null, path, u.Mesh);
            }
        }

        private void SetOutput(Resource original, string path, bool omit)
        {
            if (omit) Omitted.Add(path);
            else Omitted.Remove(path);
            if (original == null) DerivedCount += omit ? -1 : 1;
            else if (!omit) Saved[original] = path;
            else
            {
                if (Saved == Paths) Saved = new Dictionary<Resource, string>(Paths);
                Saved.Remove(original);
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

    private void Readme(ZipArchive zip, ZipPlan plan, List<(Resource Row, string Result, string Set)> conversions)
    {
        var chosen = plan.Originals;
        var paths = plan.Saved;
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

        string Source(Resource row) => paths.TryGetValue(row, out string path) ? path :
            plan.Paths.ContainsKey(row) || plan.Inputs.Contains(row) ? "Input only" : plan.Excluded.Contains(row) ? "Excluded by you" :
            row.Protected ? "Protected" : !row.CanExport ? "No valid byte range" :
            row.Layer == "file" && ImageSuffix(row) == null ? "BIN only, not selected" : "Not selected";
        string Result(Resource row) => results.Contains(row) ? string.Join(", ", results[row]) : "not requested or unchecked.";
        using var writer = new StreamWriter(zip.CreateEntry(plan.Guide).Open(), new UTF8Encoding(false, true));
        writer.WriteLine($"CiRPer  |  {Label(Name)}  |  {Label(Main)}");
        writer.WriteLine("Included BIN files contain the original records. Unchecked inputs are not written.");
        writer.WriteLine($"See {ZipPlan.ManifestName} for inspection results, outputs, face counts, channel omissions and DDS links.");
        foreach (var image in plan.Inputs)
            writer.WriteLine($"Input only | #{image.Index} +{image.Offset} | {imageFormats[image]}");
        if (plan.Maps.Any(m => m.Channel == '*')) writer.WriteLine("Full images preserve color and available alpha. No channel separation.");
        if (plan.Derived.Any(d => d.Row.Type is 100 or 101))
        {
            foreach (var result in conversions.Where(c => c.Row.Type is 100 or 101))
            {
                string file = result.Result;
                if (file.StartsWith("skipped.", StringComparison.Ordinal)) continue;
                string use = Path.GetFileName(file) switch
                {
                    "Heightmap.png" => "Save-time terrain. Preserve 1081 x 1081 and 16-bit grayscale. Check orientation in Map Editor.",
                    "NaturalResources.png" => "Filtered game RGB for reference. Shore affects blue. Not a lossless import map.",
                    "Shore.png" when world.Version < 223 => "Unfiltered shore mask reconstructed from water.",
                    "Shore.png" => "Shore at save time. Water affects this mask. Keep it separate from forest.",
                    "FertileLand.png" => "Unfiltered fertility mask. Zero in forest cells by game rule.",
                    _ when file.EndsWith(".txt", StringComparison.Ordinal) =>
                        "Skyve CS1 > Import From Text. " +
                        (file == WorldPath + Lists[1] ? "" :
                            "Mods recorded when saved, not proven requirements. " + world.Mods.Summary + ". ") +
                        (file == WorldPath + Lists[0] ? "" :
                            "Direct asset uses only. Indirect or mod data may be missing. " +
                            (world.Missing.Count == 0 ? "" : "Incomplete · " + string.Join(", ", world.Missing))),
                    _ => "Unfiltered 8-bit resource mask for editing."
                };
                writer.WriteLine($"{file} | {use}");
            }
            if (!chosen.Any(row => row.Type is 2 or 4) && plan.Maps.Count == 0)
            {
                foreach (string note in plan.MapNotes) writer.WriteLine(note);
                return;
            }
        }
        writer.WriteLine("Open any listed OBJ in your 3D editor. Assign the textures below to each material manually.");
        writer.WriteLine("OBJ omits vertex colors and tangents. Material JSON lists shader settings and texture references.");
        if (relationshipLimited || relationshipPartial) writer.WriteLine("Some resource links could not be confirmed.");

        foreach (var mesh in chosen.Where(r => r.Type == 4))
        {
            writer.WriteLine();
            writer.WriteLine($"Mesh #{mesh.Index} | {Label(ObjectName(mesh))}");
            writer.WriteLine("BIN " + Source(mesh));
            string obj = Result(mesh);
            writer.WriteLine("OBJ " + obj);
            if (obj.StartsWith("skipped.", StringComparison.Ordinal))
            {
                if (paths.ContainsKey(mesh)) writer.WriteLine("The BIN file contains the original mesh.");
                if (LinkedDds(mesh, plan.Paths).Any(t => paths.ContainsKey(t.Image)))
                    writer.WriteLine("You can still use the included DDS textures.");
            }
            if (mesh.Info.TryGetValue("colors", out var colors) && colors is int n && n > 0)
                writer.WriteLine("The source mesh has vertex colors. OBJ omits them.");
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
                    writer.WriteLine($"Material #{material.Index} | {Source(material)}");
                    if (plan.Paths.ContainsKey(material)) writer.WriteLine("JSON " + Result(material));
                }
                foreach (var use in group.Where(b => b.Property == null))
                    writer.WriteLine("Use " + Label(use.Use) + (material == null ? " | Material: " + use.Missing : ""));
                if (material == null || !plan.Paths.ContainsKey(material)) continue;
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
                    string location = image == null ? "No separate image confirmed" : Source(image);
                    writer.WriteLine($"{key} #{link.Texture.Index} | {location}");
                    if (SharedTexture(link.Texture))
                        writer.WriteLine($"    Texture #{link.Texture.Index} is shared across models." +
                            (link.Texture.Value("name") == "" ? " The first confirmed use gives it the alias " +
                                Label(DisplayName(link.Texture, file: true)) + "." : ""));
                }
            }
        }
        if (paths.Count != chosen.Length)
            foreach (var row in chosen)
                if (row.Type != 4 && !paths.ContainsKey(row))
                    writer.WriteLine($"Input only | {plan.Paths[row]}");
        foreach (var item in conversions)
            if (item.Row.Type == 2 && item.Result.StartsWith("skipped.", StringComparison.Ordinal) &&
                (!relationships.TryGetValue(item.Row, out var uses) ||
                 !uses.Any(b => b.Mesh != null && plan.Paths.ContainsKey(b.Mesh))))
                writer.WriteLine($"Other material #{item.Row.Index} | JSON {item.Result}");
        var included = conversions.Where(c => c.Set != null).ToLookup(c => c.Set, c => c.Result);
        if (included.Count != 0)
        {
            writer.WriteLine();
            writer.WriteLine("Texture sets · Only copy the PNGs listed under each set. Replace the set prefix with the target when different.");
            writer.WriteLine("Match the OBJ name, keeping _lod before the channel suffix and any -t material ID before _lod.");
            writer.WriteLine("An unspecified role or material alone requires manual naming. No geometry is implied.");
            writer.WriteLine("Check the predicted vertical flip and LOD padding. Masks may be constant. Recompression is lossy.");
            foreach (var set in included)
            {
                writer.WriteLine($"Set {set.Key}");
                foreach (string file in set) writer.WriteLine("  " + file);
            }
            foreach (var u in plan.MapUses)
                if (included.Contains(u.Set))
                    writer.WriteLine($"Mesh {u.Mesh?.Index.ToString() ?? "(none)"} | {u.Role} | Slot {u.Slot} | Material #{u.Material.Index} | " +
                        $"Set {u.Set} -> {u.Target}");
        }
        if (plan.Maps.Count != 0)
        {
            writer.WriteLine("The original Z is unknown. Reconstructed files may differ from the creator’s original source files.");
            foreach (var map in plan.Maps)
                if (plan.Omitted.Contains(map.Name)) writer.WriteLine("Unchecked | " + map.Name);
            foreach (var c in conversions)
                if (c.Row.Layer == "file" && c.Set == null) writer.WriteLine($"Image #{c.Row.Index} | {c.Result}");
        }
        foreach (string note in plan.MapNotes) writer.WriteLine(note);
    }

    private void Manifest(ZipArchive zip, ZipPlan plan, List<object> derived, int skipped)
    {
        var chosen = plan.Originals;
        var paths = plan.Saved;
        var json = new JavaScriptSerializer();
        using var writer = new StreamWriter(zip.CreateEntry(ZipPlan.ManifestName).Open(), new UTF8Encoding(false, true));
        // Keep large lists out of the serializer's per-value buffer.
        void WriteList<T>(IEnumerable<T> values)
        {
            writer.Write('[');
            bool more = false;
            foreach (var value in values)
            {
                if (more) writer.Write(',');
                writer.Write(json.Serialize(value));
                more = true;
            }
            writer.Write(']');
        }

        writer.Write("{\"source\":");
        writer.Write(json.Serialize(new { FileName, Sha256, Size, Name, Version, PackageVersion, Main,
            HeaderEnd, IndexEnd, DataStart, count = Records.Count, Matched, Warnings,
            origin = Origin.Owner.Title, relativePath = Origin.Name, entryId = Origin.Id, archiveSha256 = Origin.Owner.ArchiveHash,
            planned = plan.Count, written = plan.Count - skipped,
            guide = plan.Guide, manifest = ZipPlan.ManifestName, ddsContext = plan.Contexts.Count == 1 ? plan.Contexts[0] : null }));
        if (plan.Contexts.Count > 1)
        {
            writer.Write(",\"ddsContexts\":");
            WriteList(plan.Contexts);
        }
        writer.Write(",\n\"inspection\":{\"version\":");
        writer.Write(json.Serialize(typeof(Package).Assembly.GetName().Version.ToString()));
        writer.Write(",\"exportedAt\":");
        writer.Write(json.Serialize(DateTimeOffset.Now.ToString("o", System.Globalization.CultureInfo.InvariantCulture)));
        writer.Write(",\"recordedModsNote\":\"Recorded at save time. Entries do not prove which mods are required.\",\"cards\":[");
        bool comma = false;
        ILookup<string, Resource> parents = null;
        IEnumerable<Resource> Vehicles(string trailer)
        {
            parents ??= (from part in VehicleCandidates()
                         let parent = Records[part.Index.Value]
                         where Valid(parent, 1) && parent.Warning == null
                         from link in ((List<string[]>)part.Info["assetLinks"])
                         where link[0] == "trailer"
                         select (link, parent)).ToLookup(x => x.link[1], x => x.parent, StringComparer.Ordinal);
            return parents[trailer].Distinct();
        }
        Func<string, IEnumerable<Resource>> vehicles = Vehicles;
        var covered = new HashSet<Resource>();
        // A stopped GameObject component can still expose preceding, fully decoded fields.
        var interrupted = Rows.Where(r => r.Kind == "UNRESOLVED" && r.Layer == "object" && r.Index is int i &&
            Valid(Records[i], 1) && Records[i].Info.ContainsKey("fieldStart") &&
            (KindOf(r.Name) != null || r.Name.EndsWith("AI", StringComparison.Ordinal)));
        foreach (var row in Records.Where(r => TypeName(r.Type).EndsWith("MetaData", StringComparison.Ordinal))
            .Concat(Records.Where(r => r.Type == 1)).Concat(interrupted))
        {
            if (covered.Contains(row)) continue;
            bool metadata = row.Type is 100 or 101 or 103;
            var card = row.CanExport && row.Error == null ? PropertiesOf(row, vehicles) : null;
            if (!metadata && card?.Kind == null) continue;
            if (comma) writer.Write(',');
            comma = true;
            writer.Write("{\"record\":");
            writer.Write(json.Serialize(new { row.Index, row.Name, row.Kind, row.Sha256, md5 = row.Value("md5"),
                row.Protected, row.Error, row.Warning, row.AssetIssue, model = card?.Model?.Index,
                worldIssue = row.Type is 100 or 101 && row != world?.Root ? "Unconfirmed world metadata" : null }));
            if (card?.Kind != null)
            {
                if (card.Model != null) covered.Add(card.Model);
                if (card.Data != null) covered.Add(card.Data);
                writer.Write(",\"asset\":");
                writer.Write(json.Serialize(new { card.Kind, card.Title, card.Notices,
                    summary = card.Summary.Select(x => new { x.Label, x.Value }) }));
                writer.Write(",\"properties\":");
                WriteList((card.Report ?? card.Rows).Select(x => new { x.Group, x.Label, x.Value, x.Source }));
                if (card.Collections.Count != 0)
                {
                    writer.Write(",\"items\":[");
                    bool more = false;
                    foreach (var (label, items) in card.Collections)
                        foreach (var item in items)
                        {
                            if (more) writer.Write(',');
                            more = true;
                            writer.Write("{\"group\":");
                            writer.Write(json.Serialize(new { label, item.Kind, item.Index, item.Parent }));
                            writer.Write(",\"fields\":[");
                            bool another = false;
                            DescribeItem(item.Kind, item.Start, item.Size, (key, value) =>
                            {
                                if (another) writer.Write(',');
                                writer.Write(json.Serialize(new { label = key, value }));
                                another = true;
                            }, full: true);
                            writer.Write("]}");
                        }
                    writer.Write(']');
                }
            }
            if (metadata)
            {
                var lists = ModsOf(row);
                var mods = SingleMod(lists);
                string status = lists.Length > 1 ? "Ambiguous" : mods != null ? (mods.Count == mods.Entries.Count ? "Read" : "Partial") :
                    row.ModFields == null && row.Warning == null && row.Error == null && !row.Protected &&
                    !row.Info.ContainsKey("linkIssue") ? "Not recorded" : "Unavailable";
                writer.Write(",\"recordedMods\":");
                writer.Write(json.Serialize(new { status, count = mods?.Count, read = mods?.Entries.Count,
                    uniqueIds = mods?.Ids.Length, aggregateBlocked = lists.Length > 1 }));
                void Entries(ModList list)
                {
                    writer.Write(",\"modEntries\":");
                    WriteList(list.Entries.Select((m, index) => new { index, m.Name, m.RawId, m.Id }));
                }
                if (mods != null) Entries(mods);
                writer.Write(",\"modFields\":[");
                foreach (var list in lists)
                {
                    if (list != lists[0]) writer.Write(',');
                    int? read = list.Count.HasValue ? list.Entries.Count : null;
                    writer.Write("{\"field\":");
                    writer.Write(json.Serialize(new { list.Field, list.Start, confirmedBytes = list.Size < 0 ? (int?)null : list.Size,
                        list.Count, read, unread = list.Count - read, missingOrRepeatedIds = read - list.Ids.Length, list.Issue }));
                    if (mods == null && read.HasValue) Entries(list);
                    writer.Write('}');
                }
                writer.Write(']');
            }
            writer.Write('}');
        }
        writer.Write("],\"issues\":");
        WriteList(Rows.Where(r => r.Priority != 0 || r.Protected).Select(r =>
            new { r.Index, r.Layer, r.Offset, r.Size, r.Priority, r.Protected, r.Issue, r.Check, r.Danger }));
        writer.Write('}');
        if (world != null)
        {
            string reason = world.Source == null ? "No confirmed simulation record" : world.HeaderError;
            int layers = Layers.Count(world.Files.ContainsKey);
            writer.Write(",\n\"world\":");
            writer.Write(json.Serialize(new { metadata = world.Root.Index, metadataSha256 = world.Root.Sha256,
                simulationRecord = world.Source?.Index, simulationSha256 = world.Source?.Sha256,
                simulationVersion = world.Version == 0 ? (int?)null : world.Version, recordedMods = world.Mods?.Summary,
                usedAssets = reason ?? (world.Used == null ? "Not read" : !world.Read ? "Unavailable" :
                    world.Missing.Count > 0 ? "Partial" : "Direct references in supported sections"),
                definitions = world.Read ? world.Names : (int?)null, uniqueIds = world.Read ? world.Ids : (int?)null,
                incomplete = world.Missing, imageErrors = world.Errors, available = world.Available,
                sectionIssues = world.Problems?.Select(p => new { p.Category, p.Reason }),
                terrain = reason ?? (layers == Layers.Length ? "Read" : layers > 0 ? "Partial" :
                    world.Errors.Count == 0 ? "Not read" : "Unavailable") }));
            if (world.Read)
            {
                writer.Write(",\n\"usedAssetGroups\":[");
                comma = false;
                foreach (var group in world.Used)
                {
                    if (comma) writer.Write(',');
                    comma = true;
                    writer.Write("{\"group\":");
                    writer.Write(json.Serialize(group.Key));
                    writer.Write(",\"workshopId\":");
                    writer.Write(json.Serialize(char.IsDigit(group.Key[0]) ? group.Key : null));
                    writer.Write(",\"definitions\":");
                    WriteList(group);
                    writer.Write('}');
                }
                writer.Write(']');
            }
        }
        writer.Write(",\n\"export\":{\"result\":");
        writer.Write(json.Serialize(new { originalsWritten = paths.Count, generatedPlanned = plan.DerivedCount,
            generatedWritten = plan.DerivedCount - skipped, skipped, uncheckedReason = "Deselected in ZIP Contents",
            excludedReason = "Excluded by user", plan.Conflicts }));
        writer.Write(",\"inputs\":");
        WriteList(chosen.Concat(plan.Inputs).Select(r => new { r.Index, r.Layer, r.Offset, r.Size, r.Sha256,
            manual = plan.Manual.Contains(r), planned = plan.Paths.TryGetValue(r, out var path) ? path : null, written = paths.ContainsKey(r) }));
        writer.Write("},\n\"uncheckedFiles\":");
        WriteList(chosen.Select(r => plan.Paths[r]).Concat(plan.Derived.Select(d => d.Name))
            .Concat(plan.Maps.Select(m => m.Name)).Where(plan.Omitted.Contains));
        // Deduplicate provenance for many children of the same physical asset.
        writer.Write(",\n\"records\":");
        WriteList(chosen.Where(r => r.Index.HasValue).Select(r => r.Index.Value).Distinct().Select(i => Records[i]));
        writer.Write(",\n\"entries\":");
        WriteList(chosen.Where(paths.ContainsKey).Select(r => Description(paths[r], r, plan.Manual.Contains(r))));
        writer.Write(",\n\"excluded\":");
        WriteList(plan.Excluded.Select(r => new { r.Index, r.Layer, r.Offset, r.Size, r.Sha256 }));
        writer.Write(",\n\"modelUses\":[");
        comma = false;
        foreach (var mesh in chosen.Where(r => r.Type == 4))
            if (relationships.TryGetValue(mesh, out var uses))
                foreach (var b in uses.Where(b => b.Property == null))
                {
                    if (comma) writer.Write(',');
                    bool active = b.Material != null && plan.Paths.ContainsKey(b.Material);
                    writer.Write(json.Serialize(new { mesh = mesh.Index, b.Model.Source, b.Model.Part, b.Model.Role, b.Model.Slot,
                        use = b.Use, material = active ? b.Material.Index : null,
                        excludedMaterial = active ? null : b.Material?.Index,
                        state = active ? (paths.ContainsKey(b.Material) ? "included" : "input only") :
                            b.Missing?.ToLowerInvariant() ?? "excluded" }));
                    comma = true;
                }
        // Source references only. The plan alone determines which resources are written.
        writer.Write("],\n\"sourceModelPairs\":[");
        comma = false;
        if (chosen.Any(r => r.Type == 4))
            foreach (var pair in plan.Pairs ?? ModelPairs(plan.Paths))
            {
                if (comma) writer.Write(',');
                writer.Write(json.Serialize(pair.Record));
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
                        paths.ContainsKey(image) ? "included" : plan.Paths.ContainsKey(image) || plan.Inputs.Contains(image) ? "input only" :
                        excluded.Contains(image) ? "excluded" : "not selected");
                    writer.Write(json.Serialize(new { material = material.Index, property = b.Property,
                        texture = b.Texture?.Index, state }));
                    comma = true;
                }
        writer.Write("],\n\"linkedTextures\":[");
        comma = false;
        foreach (var row in chosen.Where(r => r.Type is 2 or 4))
            foreach (var (image, link) in LinkedDds(row, plan.Paths))
            {
                if (!paths.TryGetValue(image, out string output)) continue;
                if (comma) writer.Write(',');
                writer.WriteLine();
                writer.Write(json.Serialize(new { mesh = link.Mesh?.Index, use = link.Use, material = link.Material.Index,
                    link.Model.Source, link.Model.Part, link.Model.Role, link.Model.Slot,
                    property = link.Property, texture = image.Index, output }));
                comma = true;
            }
        if (plan.MapUses.Count != 0 || plan.MapNotes.Count != 0)
        {
            writer.Write("],\n\"mapUses\":[");
            comma = false;
            foreach (var u in plan.MapUses)
            {
                if (comma) writer.Write(',');
                writer.Write(json.Serialize(new { mesh = u.Mesh?.Index, material = u.Material.Index,
                    u.Role, u.Slot, u.Set, u.Target }));
                comma = true;
            }
            writer.Write("],\n\"mapNotes\":[");
            for (int i = 0; i < plan.MapNotes.Count; i++)
            {
                if (i != 0) writer.Write(',');
                writer.Write(json.Serialize(plan.MapNotes[i]));
            }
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
        var paths = plan.Saved;
        if (plan.Count == 0 || !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select resources and choose a new .zip file.");
        LocalFile(path, false);
        using var input = Origin.Source();
        using var hash = SHA256.Create();
        Origin.Verify(input);
        var available = new HashSet<Resource>(Rows);
        foreach (var item in chosen.Concat(plan.Inputs))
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
                foreach (var image in plan.Inputs)
                    if (ImageIssue(image) != null || Hex(hash.ComputeHash(data, image.Offset, image.Size)) != image.Sha256)
                        throw new InvalidDataException("Image input changed or is no longer available.");
                for (int i = 0; i < chosen.Length; i++)
                {
                    var item = chosen[i];
                    if (Hex(hash.ComputeHash(data, item.Offset, item.Size)) != item.Sha256)
                        throw new InvalidDataException("Block contents have changed.");
                    if (!paths.TryGetValue(item, out string name)) continue;
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    using var stream = entry.Open();
                    stream.Write(data, item.Offset, item.Size);
                }
                var derived = new List<object>();
                var conversions = new List<(Resource Row, string Result, string Set)>();
                if (plan.DerivedCount != 0)
                {
                    int remaining = MaxBytes;
                    const string limit = "The 256 MiB budget for derived files would be exceeded.";
                    void Write(string name, byte[] bytes, int length)
                    {
                        remaining -= length;
                        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                        using var stream = entry.Open();
                        stream.Write(bytes, 0, length);
                        generated++;
                    }
                    foreach (var (row, outputName, role, _) in plan.Derived)
                    {
                        if (plan.Omitted.Contains(outputName)) continue;
                        bool recorded = row.Type is 100 or 101;
                        bool imageOutput = recorded && role.EndsWith(".png", StringComparison.Ordinal);
                        var inputRow = recorded && role != Lists[0] ? world.Source : row;
                        paths.TryGetValue(inputRow, out string original);
                        string extension = null, reason = limit;
                        object geometry = null;
                        var bytes = recorded ? world.Files[role] :
                            remaining == 0 ? null : Reconstruct(row, out extension, out reason, out geometry);
                        if (bytes == null || bytes.Length > remaining)
                        {
                            skipped++;
                            if (bytes != null) reason = limit;
                            conversions.Add((row, "skipped. " + reason, null));
                            derived.Add(new { original, inputRow.Index, sourceSha256 = inputRow.Sha256, planned = outputName, skipped = reason });
                            continue;
                        }
                        Write(outputName, bytes, bytes.Length);
                        conversions.Add((row, outputName, null));
                        if (recorded)
                        {
                            derived.Add(new { original, metadata = row.Index, inputRow.Index, inputRow.Offset, inputRow.Size,
                                sourceSha256 = inputRow.Sha256, simulationVersion = inputRow != row ? (int?)world.Version : null,
                                output = outputName, length = bytes.Length, sha256 = Hex(hash.ComputeHash(bytes)),
                                operation = imageOutput ? "Saved simulation layer" : role == Lists[0] ?
                                    "Recorded mods" : role == Lists[1] ? "Used assets" : "Recorded mods and used assets" });
                            continue;
                        }
                        derived.Add(new { original, row.Index, row.Offset, row.Size, sourceSha256 = row.Sha256,
                            output = outputName, length = bytes.Length, sha256 = Hex(hash.ComputeHash(bytes)), role, geometry,
                            operation = extension == ".obj"
                                ? "Static OBJ: local (x,y,-z), optional normals (x,y,-z), triangles (a,c,b), one-based indices, optional UV unchanged, groups by submesh. No colors, tangents or materials."
                                : "Material JSON: ordered shader properties and texture checksums. No submesh assignment." });
                    }

                    var maps = plan.Maps.Where(m => !plan.Omitted.Contains(m.Name)).ToArray();
                    using var png = maps.Length == 0 || remaining == 0 ? null : new PngBuffer();
                    int initial = png == null ? 0 : Math.Max(16384, 4 * maps.Max(m => MapPixels(m.Image.PixelWidth, m.Image.PixelHeight)));
                    foreach (var sourceMaps in maps.GroupBy(m => (m.Image.Sha256, m.Image.Size)))
                    {
                        var image = sourceMaps.First().Image;
                        int width = image.PixelWidth, height = image.PixelHeight;
                        byte[] bgr = null, alpha = null;
                        string failure = null;
                        if (remaining > 0 && sourceMaps.Any(m => m.Channel != '*'))
                        {
                            try
                            {
                                bool readAlpha = sourceMaps.Any(m => m.Property == "_XYCAMap" && m.Channel == 'a');
                                bgr = ReadMap(image, readAlpha, out alpha);
                            }
                            catch (InvalidDataException e) { failure = e.Message; }
                            catch (OutOfMemoryException) { failure = "Not enough memory for image pixels."; }
                            catch (Exception e) when (ImageError(e)) { failure = "Invalid or unsupported image data."; }
                        }
                        foreach (var channel in sourceMaps.GroupBy(m => (m.Channel, m.FromXY,
                            TreeMask: m.Property == "_XYCAMap" && (m.Channel is 'a' or 'c'))))
                        {
                            var (c, fromXY, treeMask) = channel.Key;
                            string blue = c != 'n' ? null : fromXY ? "Z = f(X,Y)" : "Z = 1";
                            string operation = c switch
                            {
                                '*' => image.Kind == "PNG" ? "Original PNG" : "Full RGBA",
                                'd' => "RGB", 'n' => "RG + generated B", 's' => "255-B",
                                'a' when treeMask => "255-A", 'c' when treeMask => "255-B",
                                'a' => "255-R", 'c' or 'p' => "255-G", _ => "B"
                            };
                            int length = 0;
                            string reason = c == '*' ? null : failure, digest = null;
                            if ((c == '*' || bgr != null) && remaining > 0)
                            {
                                try
                                {
                                    if (png.Capacity == 0) png.Capacity = initial;
                                    length = EncodeMap(image, bgr, alpha, c, treeMask, fromXY, png);
                                }
                                catch (InvalidDataException e) { reason = e.Message; }
                                catch (NotSupportedException) { reason = "PNG exceeds the 64 MiB buffer."; }
                                catch (OutOfMemoryException) { reason = "Not enough memory for PNG."; }
                                catch (Exception e) when (ImageError(e))
                                { reason = "PNG encoding failed within the 64 MiB buffer."; }
                            }
                            foreach (var map in channel)
                            {
                                if (remaining == 0 || length > remaining) reason = limit;
                                if (reason == null)
                                {
                                    var buffer = png.GetBuffer();
                                    digest ??= Hex(hash.ComputeHash(buffer, 0, length));
                                    Write(map.Name, buffer, length);
                                }
                                else skipped++;
                                paths.TryGetValue(map.Image, out string original);
                                conversions.Add((map.Image, map.Name + (blue == null ? "" : " · " + blue) +
                                    (reason == null ? "" : " skipped. " + reason), reason == null && c != '*' ? map.Set : null));
                                derived.Add(new { map.Set, map.Role, map.Property, channel = c == '*' ? null : "_" + c, operation,
                                    original, map.Image.Index, sourceSha256 = map.Image.Sha256,
                                    format = imageFormats[map.Image], width, height, mip = 0,
                                    orientation = image.Kind == "DDS" ? "Predicted: yPNG = H-1-yDDS. Verified on Road Builder reference samples only." : "Stored row order",
                                    fidelity = c == '*' ? operation : c == 'n' ? "Partial" : "Reconstructed", blue,
                                    planned = map.Name, output = reason == null ? map.Name : null,
                                    length = reason == null ? length : (int?)null,
                                    sha256 = reason == null ? digest : null, skipped = reason });
                            }
                        }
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
