using System;
using System.Collections.Generic;
using System.Linq;
using DdsChoice = (CrpInspector.Resource Image, CrpInspector.Resource Material, string Property,
    CrpInspector.Resource Mesh, string Role, int? Slot);
using Binding = (CrpInspector.Resource Mesh, CrpInspector.Resource Material, CrpInspector.Resource Texture,
    string Use, string Property, string Detail, string ShortUse, string Missing, (int? Source, string Part, string Role, int? Slot) Model);

namespace CrpInspector;

internal sealed partial class Package
{
    private readonly Dictionary<Resource, List<Binding>> relationships = new();
    private readonly Dictionary<Resource, (string UsedBy, string Alias, string FileAlias, bool Shared)> labels = new();
    private readonly List<(Resource Owner, string Variant, int Index, string Mesh, string Material,
        string LodMesh, string LodMaterial)> tracks = new();
    private readonly List<(int Detail, int Lod)> lodObjects = new();
    private readonly Dictionary<Resource, string> elevations = new();
    private bool relationshipPartial, relationshipLimited;
    private static readonly string[] ResourceRoots = { "", "UnityEngine.GameObject", "UnityEngine.Material",
        "UnityEngine.Texture2D", "UnityEngine.Mesh" };

    private static bool Valid(Resource r, int type) => r != null && r.Type == type && r.CanExport &&
        r.Error == null && (type == 1 || r.Warning == null) && r.Value("root") == ResourceRoots[type];

    private static bool CompleteReferences(Resource r) => !r.Info.ContainsKey("resourceReferencesPartial");
    private static IEnumerable<string[]> References(Resource r, string kind) =>
        r.Info.TryGetValue("resourceReferences", out var value) && value is List<string[]> list
            ? list.Where(a => a[0] == kind) : Enumerable.Empty<string[]>();

    private static string ObjectName(Resource r) => r.Type is >= 1 and <= 4 &&
        r.Value("root") == ResourceRoots[r.Type] && r.Error == null && r.Value("name") is string name
        ? (name.Length > 0 ? name : "Unnamed " + r.Kind) : r.Name;

    private Resource RelationshipRecord(Resource r)
    {
        if (r.Layer == "record" && r.Type is >= 2 and <= 4) return r;
        if (r.Layer == "file" && r.Index.HasValue && r.PE == null &&
            r.Value("context") == "UnityEngine.Texture2D" &&
            (r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP") && Valid(Records[r.Index.Value], 3))
            return Records[r.Index.Value];
        return null;
    }

    internal string DisplayName(Resource row, bool file = false)
    {
        var r = RelationshipRecord(row);
        if (r == null) return row.Layer == "record" ? ObjectName(row) : row.Name;
        if (r.Type == 2)
        {
            string name = r.Value("name") ?? r.Name ?? "";
            string trimmed = name.TrimEnd();
            const string tail = "(Instance)";
            while (trimmed.EndsWith(tail, StringComparison.Ordinal))
                name = trimmed = trimmed.Substring(0, trimmed.Length - tail.Length).TrimEnd();
            return trimmed.Length == 0 ? $"Material #{r.Index}" : name;
        }
        return r.Type == 3 && r.Value("name") == "" && labels.TryGetValue(r, out var label) &&
            label.Alias != null ? (file ? label.FileAlias : label.Alias) : ObjectName(r);
    }

    internal string UsedBy(Resource row) => RelationshipRecord(row) is Resource r &&
        labels.TryGetValue(r, out var label) ? label.UsedBy ?? "—" : "—";

    private bool SharedTexture(Resource texture) => labels.TryGetValue(texture, out var label) && label.Shared;

    internal IEnumerable<string> RelationshipDetails(Resource row, bool notesOnly)
    {
        var r = RelationshipRecord(row);
        if (r == null) yield break;
        relationships.TryGetValue(r, out var links);
        if (!notesOnly)
        {
            if (links != null) foreach (var binding in links) yield return binding.Detail;
            yield break;
        }
        if (links == null) yield return "No local relationship confirmed. This does not mean the resource is unused.";
        if (relationshipLimited || relationshipPartial) yield return "Relationship coverage is partial.";
        yield return "Scope: local NetInfo, supported GameObject renderers and Adaptive Networks Track bindings. " +
            "Stored uses do not establish which models the game will render.";
    }

    private readonly Dictionary<int, Resource> textureImages = new();

    internal Resource TextureImage(Resource texture) =>
        texture.Index is int id && textureImages.TryGetValue(id, out var image) ? image : null;

    private readonly Dictionary<Resource, string> imageFormats = new();

    internal (string Format, string Resolution) ImageInfo(Resource image)
    {
        if (image == null || !imageFormats.TryGetValue(image, out string format)) return ("—", "—");
        int split = format.IndexOf(" · ", StringComparison.Ordinal);
        return (format.Substring(0, split), format.Substring(split + 3) + " px");
    }


    // Network parts share (Source, Part). A GameObject points to another object, not a renderer slot.
    private IEnumerable<(object Record, int? Detail, int? Lod)> ModelPairs(Dictionary<Resource, string> paths)
    {
        var uses = relationships.Where(p => p.Key.Type == 4).SelectMany(p => p.Value)
            .Where(b => b.Property == null && b.Model.Role != null).ToLookup(b => b.Model.Source.Value);
        object End(Binding b) => new { source = b.Model.Source, part = b.Model.Part, mesh = b.Mesh.Index,
            material = b.Material?.Index, slot = b.Model.Slot };
        var chosen = new HashSet<int>();
        var renderers = new Dictionary<int, int?>();
        foreach (var source in uses)
        {
            var parts = source.GroupBy(b => b.Model.Part).ToArray();
            if (!relationshipLimited && parts.Length == 1 && parts[0].All(b => b.Mesh == parts[0].First().Mesh))
                renderers[source.Key] = parts[0].First().Mesh.Index;
            if (!source.Any(b => paths.ContainsKey(b.Mesh))) continue;
            chosen.Add(source.Key);
            foreach (var part in parts)
            {
                if (part.Count() != 2 || !part.Any(b => paths.ContainsKey(b.Mesh))) continue;
                var first = part.First();
                var last = part.Last();
                if (first.Model.Role == last.Model.Role) continue;
                var detail = first.Model.Role == "DETAIL" ? first : last;
                var lod = first.Model.Role == "LOD" ? first : last;
                yield return (new { detail = End(detail), lod = End(lod) }, detail.Mesh.Index, lod.Mesh.Index);
            }
        }
        foreach (var (detail, lod) in lodObjects)
            if (chosen.Contains(detail) || chosen.Contains(lod))
            {
                renderers.TryGetValue(detail, out int? detailMesh);
                renderers.TryGetValue(lod, out int? lodMesh);
                yield return (new { detailSource = detail, lodSource = lod, field = "m_lodObject", detailMesh, lodMesh },
                    detailMesh, lodMesh);
            }
    }

    private static string ModelStem(Resource mesh, bool lod, Dictionary<Resource, Resource> roots)
    {
        var root = lod && roots != null && roots.TryGetValue(mesh, out var detail) ? detail : mesh;
        string name = (roots == null ? mesh.Value("name") ?? "" : ObjectName(root)).TrimEnd();
        if (lod && root == mesh && name.Length > 3 && name.EndsWith("LOD", StringComparison.OrdinalIgnoreCase) &&
            !char.IsLetterOrDigit(name[name.Length - 4]))
            name = name.Substring(0, name.Length - 4);
        if (roots == null) return Stem(name, $"Model-{mesh.Index}");
        return Stem(name, "Model") + "-m" + root.Index;
    }

    private void PlanMaps(ZipPlan plan, Dictionary<Resource, Resource> roots, HashSet<Resource> loose,
        HashSet<Resource> excluded, HashSet<string> uncheckedFiles)
    {
        var details = roots == null ? null : new HashSet<Resource>(roots.Values);
        var uses = new List<(int Rank, Resource Material, Resource Mesh, string Role, string Stem,
            string Mask, Resource Main, Resource Xys, Resource Packed, string Family, int? Slot)>();
        var bySlot = new Dictionary<(Resource, Resource, string, int?), int>();

        ILookup<(string, int), Resource> substitutes = null;
        static string Decision(string family, string role, string mask, string property, char c, bool xy) =>
            $"{family}:{role}:{mask}:{property}:{c}:{xy}";
        IEnumerable<(char Channel, bool FromXY)> Outputs(Resource image, string property, string set)
        {
            string channels = property switch
            {
                "_MainTex" => "d", "_XYSMap" => "ns", "_APRMap" => "apr", "_ACIMap" => "aci",
                _ => image.HasAlpha ? "nca" : "nc"
            };
            if (channels == "nc" && set != null) plan.MapNotes.Add($"{set} · XYCA has no confirmed alpha channel.");
            foreach (char c in channels)
            {
                if (c != 'n' || plan.Constant) yield return (c, false);
                if (c == 'n' && plan.CalculateZ) yield return (c, true);
            }
        }

        DdsChoice? single = null;
        var full = new List<Resource>();
        var choices = new List<DdsChoice>();
        IEnumerable<Resource> Materials()
        {
            foreach (var row in plan.Originals)
                if (row.Type == 2) yield return row;
            if (loose == null) yield break;
            foreach (var image in loose.OrderBy(i => i.Offset).ToArray())
            {
                if (!loose.Contains(image)) continue;
                var texture = RelationshipRecord(image);
                if (texture == null || TextureImage(texture) != image ||
                    !relationshipLimited && !relationships.ContainsKey(texture))
                {
                    full.Add(image);
                    continue;
                }
                var options = relationshipLimited ? new List<DdsChoice>() : relationships[texture].GroupBy(b => (b.Material, b.Property))
                    .SelectMany(g => g.Any(b => b.Use != null) ? g.Where(b => b.Use != null) : g)
                    .Select(b => (Image: image, b.Material, b.Property, b.Mesh, b.Model.Role, b.Model.Slot))
                    .Distinct().ToList();
                if (options.Count != 1)
                {
                    options.Add((image, null, null, null, null, null));
                    int pick = plan.Decisions.TryGetValue(image, out var saved) ? options.IndexOf(saved) : -1;
                    if (pick >= 0) plan.Choice = choices.Count + pick;
                    choices.AddRange(options);
                    if (pick < 0)
                    {
                        plan.MapNotes.Add($"#{image.Index} · " + (relationshipLimited ?
                            "Link limit reached. Select full image." : "Select material or full image."));
                        continue;
                    }
                    single = options[pick];
                }
                else single = options[0];
                var b = single.Value;
                if (b.Material != null && excluded.Contains(b.Material))
                {
                    plan.MapNotes.Add($"#{image.Index} · Material #{b.Material.Index} excluded. Restore it to interpret channels.");
                    continue;
                }
                if (b.Material == null) { full.Add(image); continue; }
                yield return b.Material;
                if (!loose.Contains(image))
                {
                    plan.Contexts.Add(new { texture = texture.Index, material = b.Material.Index, b.Property,
                        shader = b.Material.Value("shader"), mesh = b.Mesh?.Index, b.Role, b.Slot });
                    continue;
                }
                // An unsupported binding did not consume this input. Multiple choices already offer the full image.
                if (options.Count != 1) continue;
                DdsChoice whole = (image, null, null, null, null, null);
                choices.Add(whole);
                if (plan.Decisions.TryGetValue(image, out var chosen) && chosen.Equals(whole))
                {
                    plan.Choice = choices.Count - 1;
                    full.Add(image);
                }
                else plan.MapNotes.Add($"#{image.Index} · Select full image to keep all channels.");
            }
            if (choices.Count > 0) plan.Choices = choices.ToArray();
        }
        foreach (var material in Materials())
        {
            string label = $"Material #{material.Index}";
            if (material.NeedsReview || !Valid(material, 2) || !CompleteReferences(material))
            {
                plan.MapNotes.Add(label + " · Unconfirmed material or links.");
                continue;
            }
            relationships.TryGetValue(material, out var links);
            var slots = links?.TakeWhile(b => b.Use == null).ToDictionary(b => b.Property);
            if (slots == null || slots.Values.All(b => b.Missing is "Explicit null" or "Not assigned"))
            {
                plan.MapNotes.Add(label + ((slots?.Count ?? 0) == References(material, "texture").Count()
                    ? " · No texture assigned" : " · Unconfirmed material or links."));
                continue;
            }
            string shader = material.Value("shader");
            string mask = shader switch
            {
                "Custom/Net/Road" or "Custom/Net/RoadBridge" or "Custom/Net/Train" or "Custom/Net/TrainBridge" or
                    "Custom/Net/Fence" or "Custom/Net/Metro" or "Custom/Net/Water" => "_APRMap",
                "Custom/Buildings/Building/Default" or "Custom/Buildings/Building/AnimUV" or
                    "Custom/Buildings/Building/Basement" or "Custom/Buildings/Building/Construction" or
                    "Custom/Buildings/Building/Fence" or "Custom/Buildings/Building/Floating" or
                    "Custom/Buildings/Building/NoBase" or "Custom/Buildings/Building/Water" or
                    "Custom/Buildings/Building/WaterFlow" or "Custom/Buildings/Building/WindTurbine" or
                    "Custom/Props/Prop/Default" or "Custom/Props/Prop/AnimUV" or "Custom/Props/Prop/Fence" or
                    "Custom/Props/Prop/Flag" or "Custom/Props/Prop/Floating" or "Custom/Props/Prop/Rotating" or
                    "Custom/Props/Prop/TrafficLight" or "Custom/Props/Decal/Blend" or "Custom/Props/Decal/Solid" or
                    "Custom/Props/Decal/Scene" or "Custom/Citizens/Citizen/Default" or "Custom/Citizens/Citizen/Underground" or
                    "Custom/Vehicles/Vehicle/Default" or "Custom/Vehicles/Vehicle/Aircraft" or
                    "Custom/Vehicles/Vehicle/Billboard" or "Custom/Vehicles/Vehicle/Rotors" or
                    "Custom/Vehicles/Vehicle/Ship" or "Custom/Vehicles/Vehicle/Train" or
                    "Custom/Vehicles/Vehicle/Underground" => "_ACIMap",
                "Custom/Trees/Default" => "_XYCAMap",
                "Custom/Particles/Additive (Soft)" or "Legacy Shaders/Diffuse" => "",
                _ => null
            };
            if (mask == null)
            {
                plan.MapNotes.Add(label + (shader == "Custom/Net/Electricity"
                    ? " · No import maps for this shader" : " · Unsupported shader."));
                continue;
            }
            int notes = plan.MapNotes.Count;
            Resource Source(string property)
            {
                string reason;
                if (!slots.TryGetValue(property, out var link)) reason = "No binding confirmed";
                else if (link.Texture == null) reason = link.Missing;
                else if (TextureImage(link.Texture) is not Resource image) reason = "No unique image";
                else if (ImageIssue(image) is string issue) reason = issue;
                else return image;
                if (!single.HasValue || single.Value.Property == property)
                    plan.MapNotes.Add($"{label} · {property} · {reason}");
                return null;
            }
            bool xysSlot = mask is "_APRMap" or "_ACIMap";
            foreach (string slot in slots.Keys)
                if ((!single.HasValue || single.Value.Property == slot) && slot != mask &&
                    (slot is "_ACIMap" or "_APRMap" or "_XYCAMap" or "_CCCMap" ||
                    slot == "_XYSMap" && !xysSlot))
                    plan.MapNotes.Add($"{label} · {slot} · Not supported for this shader");
            // One material has at most one confirmed binding per property. Only the output grouping depends on bytes.
            var diffuse = Source("_MainTex");
            var normal = xysSlot ? Source("_XYSMap") : null;
            var channels = mask.Length == 0 ? null : Source(mask);
            string family = $"material:{material.Index}";
            List<(Resource Image, string Property)> missing = null;
            Resource Input(Resource image, string property)
            {
                if (image == null || single.HasValue && single.Value.Property != property) return null;
                if (!plan.Paths.ContainsKey(image) && single?.Image != image)
                {
                    if (excluded.Contains(image) && image.Kind != "DDS") return null;
                    if (image.Kind != "DDS") { loose?.Remove(image); return image; }
                    if (!excluded.Contains(image) && plan.Manual.Contains(Records[image.Index.Value]))
                    { loose?.Remove(image); return image; }
                    substitutes ??= plan.Originals.Where(r => r.Kind == "DDS" && ImageSuffix(r) == ".dds")
                        .ToLookup(r => (r.Sha256, r.Size));
                    var other = substitutes[(image.Sha256, image.Size)].FirstOrDefault();
                    (plan.ExclusionNotes ??= new()).Add(plan.MapNotes.Count, (image, other));
                    if (other == null)
                    {
                        (missing ??= new()).Add((image, property));
                        plan.MapNotes.Add($"{label} · {property} · DDS #{image.Index} excluded by you");
                        return null;
                    }
                    plan.MapNotes.Add($"{label} · {property} · DDS #{image.Index} replaced by identical DDS #{other.Index}");
                    image = other;
                }
                loose?.Remove(image);
                return image;
            }
            var main = Input(diffuse, "_MainTex");
            var xys = Input(normal, "_XYSMap");
            var packed = Input(channels, mask);
            bool empty = main == null && xys == null && packed == null;
            if (empty && missing == null)
            {
                if (single.HasValue && plan.MapNotes.Count == notes)
                    plan.MapNotes.Add($"{label} · The selected DDS property is not an import map for this shader.");
                continue;
            }

            if (single is DdsChoice context)
            {
                var key = (material, context.Mesh, context.Role, context.Slot);
                if (bySlot.TryGetValue(key, out int match))
                {
                    var prior = uses[match];
                    prior.Main ??= main;
                    prior.Xys ??= xys;
                    prior.Packed ??= packed;
                    uses[match] = prior;
                    continue;
                }
                bySlot.Add(key, uses.Count);
                string name = context.Mesh == null ? $"Material-{material.Index}" :
                    ModelStem(context.Mesh, context.Role == "LOD", plan.Paths.ContainsKey(context.Mesh) ? roots : null);
                uses.Add((3, material, context.Mesh, context.Role ?? "unspecified", name, mask, main, xys, packed, family, context.Slot));
                continue;
            }

            var models = links.Where(b => b.Mesh != null && plan.Paths.ContainsKey(b.Mesh))
                .Select(b => (b.Mesh, Role: b.Model.Role ?? "unspecified", b.Model.Slot)).Distinct().ToList();
            if (models.Count == 0)
                models.Add((null, ModelRole(material) switch { "detail" => "DETAIL", "lod" => "LOD", _ => "unspecified" }, null));
            foreach (var (mesh, role, slotIndex) in models)
            {
                if (missing != null)
                    foreach (var (image, property) in missing)
                        foreach (var (c, xy) in Outputs(image, property, null))
                            if (!uncheckedFiles.Contains(Decision(family, role, mask, property, c, xy)))
                                plan.Gap(image, c != 'n' ? "_" + c : xy ? "_n Z = f(X,Y)" :
                                    plan.CalculateZ ? "_n Z = 1" : "_n", mesh);
                if (empty) continue;
                int rank = 2;
                string stem = $"Material-{material.Index}";
                if (mesh != null && role != "unspecified")
                {
                    rank = (role == "LOD" ? roots.ContainsKey(mesh) : details.Contains(mesh)) ? 0 : 1;
                    stem = ModelStem(mesh, role == "LOD", roots);
                }
                uses.Add((rank, material, mesh, role, stem, mask, main, xys, packed, family, slotIndex));
            }
        }

        // A selected pair names the set before a lone model or a material-only selection.
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static string Key(Resource image) => image == null ? null : image.Sha256 + "-" + image.Size;
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var groups = uses.OrderBy(u => u.Rank).ThenBy(u => u.Material.Index).ThenBy(u => u.Mesh?.Index)
            .GroupBy(u => (u.Role, u.Mask, Main: Key(u.Main), Xys: Key(u.Xys), Packed: Key(u.Packed)));
        foreach (var group in groups)
        {
            var families = group.Select(u => u.Family).Distinct().ToArray();
            string set = null;
            foreach (var (_, material, mesh, role, stem, mask, main, xys, packed, _, slot) in group)
            {
                string suffix = role == "LOD" ? "_lod" : "";
                string target = stem + suffix;
                if (!targets.TryGetValue(target, out string prior)) targets.Add(target, set ?? target);
                else if (prior != set) target = stem + "-t" + material.Index + suffix;
                if (set == null && !reserved.Add(target))
                {
                    int n = 2;
                    while (!reserved.Add(target = stem + "-t" + material.Index + "-" + n++ + suffix)) { }
                }
                plan.MapUses.Add((mesh, material, role, slot, set ?? target, target));
                if (set != null) continue;
                set = target;
                void Add(Resource image, string property)
                {
                    if (image == null) return;
                    foreach (var (c, xy) in Outputs(image, property, set))
                    {
                        string folder = c != 'n' || !plan.Constant || !plan.CalculateZ ? "" :
                            xy ? "Z_from_XY/" : "Z255/";
                        string Id(string family) => Decision(family, role, mask, property, c, xy);
                        string key = Id(families[0]);
                        if (families.Length > 1)
                            (plan.Merged ??= new()).Add(key, families.Select(Id).ToArray());
                        plan.Maps.Add((image, $"derived/{folder}{set}_{c}.png", set, role, property, c, xy, key));
                    }
                }
                Add(main, "_MainTex");
                Add(xys, "_XYSMap");
                Add(packed, mask);
            }
        }
        var paths = new HashSet<string>(plan.Maps.Select(m => m.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var image in full)
        {
            if (image.Kind == "PNG" && plan.Paths.ContainsKey(image)) continue;
            string raw = DisplayName(image, file: true);
            string ext = ImageSuffix(image);
            if (raw.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) raw = raw.Substring(0, raw.Length - ext.Length);
            string name = Stem(raw, "Texture");
            string path = $"derived/{name}.png";
            int n = 1;
            while (!paths.Add(path)) path = $"derived/{name}-{image.Index}-{n++}.png";
            plan.Maps.Add((image, path, path, "Full image", null, '*', false, $"full:{image.Offset}:{image.Size}"));
        }
    }

    internal void IncludeLinks(HashSet<Resource> manual, HashSet<Resource> selected, HashSet<Resource> excluded)
    {
        foreach (var mesh in manual.Where(r => r.Type == 4))
            if (relationships.TryGetValue(mesh, out var uses))
                foreach (var use in uses)
                    if (use.Property == null && use.Material?.CanExport == true && !excluded.Contains(use.Material))
                        selected.Add(use.Material);
        foreach (var material in selected.Where(r => r.Type == 2).ToArray())
            if (relationships.TryGetValue(material, out var links))
                foreach (var link in links.TakeWhile(b => b.Use == null))
                    if (link.Texture != null && TextureImage(link.Texture) is Resource image &&
                        image.Kind == "DDS" && imageFormats.ContainsKey(image) && !excluded.Contains(image))
                        selected.Add(image);
    }

    private IEnumerable<(Resource Image, Binding Link)> LinkedDds(Resource row, Dictionary<Resource, string> paths)
    {
        if (!relationships.TryGetValue(row, out var links)) yield break;
        if (row.Type == 2 && !relationshipLimited && links.Any(b => b.Mesh != null && paths.ContainsKey(b.Mesh))) yield break;
        foreach (var link in links)
            if (link.Texture != null && paths.ContainsKey(link.Material) && TextureImage(link.Texture) is Resource image &&
                image.Kind == "DDS" && imageFormats.ContainsKey(image) && paths.ContainsKey(image))
                yield return (image, link);
    }

    private static string PartName(string part)
    {
        int at = part.LastIndexOf(" @", StringComparison.Ordinal);
        return at < 0 ? part : part.Substring(0, at).Replace("UnityEngine.", "");
    }

    internal IEnumerable<(string Heading, Binding Link)> LinkedTextures(Resource row)
    {
        var record = RelationshipRecord(row);
        if (record == null) yield break;
        relationships.TryGetValue(record, out var links);
        bool NoTextures(Resource material) => Version >= 3 && !relationshipLimited && Valid(material, 2) &&
            CompleteReferences(material) && !References(material, "texture").Any();
        if (links == null)
        {
            if (NoTextures(record)) yield return ($"Material #{record.Index} · No texture assigned", default);
            yield break;
        }
        var uses = links.Where(b => b.Use != null).GroupBy(b => (b.Model, b.Mesh, b.Material));
        var used = new HashSet<Resource>();
        foreach (var use in uses)
        {
            var (model, mesh, material) = use.Key;
            used.Add(material);
            var source = Records[model.Source.Value];
            string title = $"GameObject #{source.Index} {ObjectName(source)} · {PartName(model.Part)} {model.Role}\n" +
                (mesh == null ? "Mesh unavailable" : $"Mesh #{mesh.Index} {ObjectName(mesh)}") +
                $" · Slot {model.Slot?.ToString() ?? "—"} · " +
                (material == null ? use.First().Missing : $"Material #{material.Index} {DisplayName(material)}");
            if (NoTextures(material)) title += " · No texture assigned";
            yield return (title, use.First());
            var properties = record.Type == 2 ? links.TakeWhile(b => b.Use == null) : use;
            foreach (var b in properties.Where(b => b.Property != null))
                yield return (null, b);
        }
        foreach (var group in links.Where(b => b.Use == null && !used.Contains(b.Material)).GroupBy(b => b.Material))
        {
            yield return ($"Material #{group.Key.Index} {DisplayName(group.Key)}", group.First());
            foreach (var b in group)
                yield return (null, b);
        }
    }

    private void BuildRelationships()
    {
        foreach (var image in Rows.Where(r => r.Layer == "file" && r.Index.HasValue &&
            r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP"))
        {
            if (image.CanExport && CandidateImageSuffix(image) != null && CompleteImage(data, image, out string format, out _))
                imageFormats.Add(image, format);
            if (image.Value("context") is not ("UnityEngine.Texture2D" or "ColossalFramework.Importers.Image" or "ColossalFramework.UI.UITextureAtlas")) continue;
            int id = image.Index.Value;
            textureImages[id] = textureImages.ContainsKey(id) ? null : image;
        }
        if (Version < 3) { relationshipPartial = true; return; }
        // Integrity accepts either MD5 casing. Reject ambiguous hashes, still require exact reference text.
        var sums = recordsBySum;
        var names = recordsByName;
        bool Unique(Resource r) => !sums[r.Value("stored")].Skip(1).Any() && !names[r.Name].Skip(1).Any();
        Resource Resolve(string checksum, int type)
        {
            if (string.IsNullOrEmpty(checksum)) return null;
            var target = sums[checksum].FirstOrDefault();
            if (checksum.Length == 32 && Valid(target, type) && Unique(target) &&
                target.Value("stored") == checksum) return target;
            relationshipPartial = true;
            return null;
        }
        string Label(Resource r) => ObjectName(r) + " [#" + r.Index + "]";
        static string Missing(string reference) => reference == null ? "Explicit null" :
            reference.Length == 0 ? "Not assigned" : "Unresolved";
        int steps = 65536, textBudget = 2 * 1024 * 1024;
        bool Step()
        {
            if (relationshipLimited || --steps < 0) { relationshipLimited = true; return false; }
            return true;
        }
        // A binding is shared by its records. Charge all associations before retaining any of them.
        void Add(Binding binding, params Resource[] targets)
        {
            if (relationshipLimited) return;
            textBudget -= (64 + 2 * binding.Detail.Length) * targets.Count(r => r != null);
            if (textBudget < 0) { relationshipLimited = true; return; }
            foreach (var r in targets.Where(r => r != null))
            {
                if (!relationships.TryGetValue(r, out var links)) relationships.Add(r, links = new List<Binding>());
                links.Add(binding);
            }
        }
        relationshipPartial |= Rows.Any(r => !CompleteReferences(r));
        foreach (var material in Records.Where(r => Valid(r, 2) && Unique(r) && CompleteReferences(r)))
        {
            if (relationshipLimited) break;
            foreach (var property in References(material, "texture").GroupBy(a => a[1], StringComparer.Ordinal))
            {
                if (!Step()) break;
                string checksum = property.First()[2];
                bool repeated = property.Skip(1).Any();
                var texture = repeated ? null : Resolve(checksum, 3);
                if (repeated) relationshipPartial = true;
                string missing = repeated ? "Unresolved" : texture == null ? Missing(checksum) : null;
                string detail = "Material: " + Label(material) + " · " + property.Key + ": " +
                    (repeated ? "Repeated property; binding not confirmed" : missing ?? Label(texture));
                Add((null, material, texture, null, property.Key, detail, null, missing, default), material, texture);
            }
        }

        var components = Rows.Where(r => r.Layer == "object" && r.Kind == "COMPONENT" && r.Index.HasValue).ToLookup(r => r.Index.Value);
        var primary = names[Main].FirstOrDefault();
        var asset = primary != null && Unique(primary) && primary.Error == null && primary.Warning == null &&
            CompleteReferences(primary) && !primary.Info.ContainsKey("linkIssue") && primary.Type == 103 &&
            primary.Value("root") == "CustomAssetMetaData" && (primary.Value("assetType") is "Road" or "Prop")
            ? Resolve(primary.Value("assetRef"), 1) : null;
        var ground = primary?.Value("assetType") == "Road" ? asset : null;
        var roles = new Dictionary<Resource, string>();
        void Mark(Resource item, string role)
        {
            roles[item] = roles.TryGetValue(item, out var old) && old != role ? null : role;
        }
        foreach (var source in Records.Where(r => Valid(r, 1) && Unique(r) && r.Warning == null && CompleteReferences(r)))
        {
            var owners = components[source.Index.Value].Where(c =>
                c.Name is "BuildingInfo" or "BuildingInfoSub" or "VehicleInfo" or "VehicleInfoSub" ||
                (c.Name == "PropInfo" && source == asset && ground == null)).Take(2).ToArray();
            if (owners.Length == 0) continue;
            if (owners.Length != 1 || !CompleteReferences(owners[0])) { relationshipPartial = true; continue; }
            var fields = References(owners[0], "lodObject").Take(2).ToArray();
            if (fields.Length == 0) continue;
            if (fields.Length != 1 || Resolve(fields[0][2], 1) is not Resource target ||
                target == source || target.Warning != null || !CompleteReferences(target))
            { relationshipPartial = true; continue; }
            Mark(source, "DETAIL");
            Mark(target, "LOD");
            lodObjects.Add((source.Index.Value, target.Index.Value));
        }
        lodObjects.RemoveAll(p => roles[Records[p.Detail]] != "DETAIL" || roles[Records[p.Lod]] != "LOD");
        bool IsNetwork(Resource r) => r != null && components[r.Index.Value].Any(c => c.Name == "NetInfo");
        if (IsNetwork(ground))
        {
            elevations[ground] = "Ground";
            foreach (var field in components[ground.Index.Value].Where(CompleteReferences)
                .SelectMany(c => References(c, "elevation")).GroupBy(a => a[1], StringComparer.Ordinal))
            {
                var target = names[field.First()[2]].FirstOrDefault();
                if (field.Skip(1).Any() || !Valid(target, 1) || !Unique(target) || !IsNetwork(target))
                { relationshipPartial = true; continue; }
                string elevation = char.ToUpperInvariant(field.Key[2]) + field.Key.Substring(3, field.Key.Length - 7);
                if (elevations.TryGetValue(target, out var old) && old != elevation) elevations[target] = null;
                else elevations[target] = elevation;
            }
        }

        void Model(Resource source, string slot, string meshRef, string materialRef, string role, int? materialSlot = 0, bool road = true)
        {
            if (!Step()) return;
            var mesh = Resolve(meshRef, 4);
            var material = Resolve(materialRef, 2);
            if (mesh == null && material == null) return;
            string prefix = elevations.TryGetValue(source, out string elevation) && elevation != null ? elevation + " · " : "";
            string label = slot + (road || materialSlot == null ? "" : $" · Material[{materialSlot}]") +
                (role == null ? "" : " · " + role);
            string use = prefix + ObjectName(source) + " · " + label;
            string shortUse = road ? prefix + label : ObjectName(source) + " · " + PartName(slot) + label.Substring(slot.Length);
            var model = (source.Index, slot, role, materialSlot);
            string missing = material == null ? Missing(materialRef) : null;
            string path = use + " [#" + source.Index + "] · Mesh: " + (mesh == null ? Missing(meshRef) : Label(mesh)) +
                " · Material: " + (missing ?? Label(material));
            Add((mesh, material, null, use, null, path, shortUse, missing, model), mesh, material);
            if (material == null || !relationships.TryGetValue(material, out var links)) return;
            // Direct material bindings precede model uses in the same list. Never rescan model uses.
            foreach (var edge in links.TakeWhile(b => b.Use == null))
            {
                if (!Step()) break;
                if (edge.Texture == null)
                {
                    if (mesh != null) Add((mesh, material, null, use, edge.Property, edge.Detail, shortUse, edge.Missing, model), mesh);
                    continue;
                }
                Add((mesh, material, edge.Texture, use, edge.Property,
                    path + " · " + edge.Property + ": " + Label(edge.Texture), shortUse, null, model), mesh, edge.Texture);
            }
        }
        foreach (var source in Records.Where(r => Valid(r, 1) && Unique(r)))
        {
            if (relationshipLimited) break;
            var group = components[source.Index.Value];
            var net = group.Where(c => c.Name == "NetInfo").Take(2).ToArray();
            if (net.Length == 1 && CompleteReferences(net[0]))
                foreach (var model in References(net[0], "model"))
                {
                    if (relationshipLimited) break;
                    Model(source, model[1], model[2], model[3], "DETAIL");
                    Model(source, model[1], model[4], model[5], "LOD");
                }
            else if (net.Length > 0) relationshipPartial = true;
            if (source.Warning != null) { relationshipPartial = true; continue; }
            var filters = group.Where(c => c.Name == "UnityEngine.MeshFilter").Take(2).ToArray();
            var renderers = group.Where(c => c.Name == "UnityEngine.MeshRenderer").Take(2).ToArray();
            if (filters.Length == 1 && renderers.Length == 1 && CompleteReferences(renderers[0]))
                Render(renderers[0], filters[0].Value("mesh"));
            else if (filters.Length > 0 || renderers.Length > 0) relationshipPartial = true;
            foreach (var renderer in group.Where(c => c.Name == "UnityEngine.SkinnedMeshRenderer" && CompleteReferences(c)))
                Render(renderer, renderer.Value("mesh"));
            void Render(Resource renderer, string mesh)
            {
                roles.TryGetValue(source, out string role);
                string rendererId = $"{renderer.Name} @{renderer.Offset}";
                int slot = 0;
                foreach (var reference in References(renderer, "renderer"))
                {
                    if (relationshipLimited) break;
                    Model(source, rendererId, mesh ?? "", reference[2], role, slot++, false);
                }
                if (slot == 0) Model(source, rendererId, mesh ?? "", "", role, null, false);
            }
        }
        if (tracks.Count != 0)
        {
            // Join only the main road's confirmed userDataRef to its native NetInfo variants.
            string target = primary?.Value("target");
            string key = primary?.Value("userDataRef");
            var userData = target != null && Records.Count(r => r.Value("target") == target) == 1
                ? sums[key].FirstOrDefault() : null;
            if (userData == null || !Unique(userData) || userData.Value("stored") != key ||
                target != "#" + userData.Index) userData = null;
            var roads = elevations.Where(e => e.Value != null && e.Key.Warning == null &&
                components[e.Key.Index.Value].Count(c => c.Name == "NetInfo") == 1)
                .ToLookup(e => e.Value, e => e.Key, StringComparer.Ordinal);
            foreach (var t in tracks)
            {
                if (relationshipLimited) break;
                var road = roads[t.Variant];
                if (t.Owner != userData || !roads.Contains("Ground") || road.Count() != 1)
                { relationshipPartial = true; continue; }
                Model(road.First(), $"Track[{t.Index}]", t.Mesh, t.Material, "DETAIL");
                Model(road.First(), $"Track[{t.Index}]", t.LodMesh, t.LodMaterial, "LOD");
            }
            tracks.Clear();
        }
        // Derive the two compact UI strings once from the same bindings; keep full details above.
        string Compact(IEnumerable<string> values, int count)
        {
            var unique = values.Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.Ordinal).ToArray();
            return unique.Length == 0 ? null : string.Join("; ", unique.Take(count).Select(s => Reader.Clip(s, 256))) +
                (unique.Length > count ? $" (+{unique.Length - count} more)" : "");
        }
        foreach (var pair in relationships)
        {
            var r = pair.Key;
            IEnumerable<Binding> items = pair.Value;
            if (r.Type == 3 && items.Any(b => b.Mesh != null)) items = items.Where(b => b.Mesh != null);
            string User(Binding b) => r.Type == 4 ? b.ShortUse : b.Mesh != null ? ObjectName(b.Mesh) :
                r.Type == 2 ? b.ShortUse : DisplayName(b.Material);
            bool shared = r.Type == 3 && items.Select(b => b.Mesh).Distinct().Skip(1).Any();
            bool unnamed = r.Type == 3 && r.Value("name") == "";
            string Alias(Binding b) => User(b) + " · " + b.Property;
            labels[r] = (Compact(items.Select(User), 3), unnamed ? Compact(items.Select(Alias), 1) : null,
                unnamed ? Alias(items.First()) : null, shared);
        }
    }
}
