using System;
using System.Collections.Generic;
using System.Linq;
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
        return r.Type == 3 && r.Value("name") == "" && labels.TryGetValue(r, out var label) &&
            label.Alias != null ? (file ? label.FileAlias : label.Alias) : ObjectName(r);
    }

    internal string UsedBy(Resource row) => RelationshipRecord(row) is Resource r &&
        labels.TryGetValue(r, out var label) ? label.UsedBy ?? "—" : "—";

    private bool SharedTexture(Resource texture) => labels.TryGetValue(texture, out var label) && label.Shared;

    internal IEnumerable<string> RelationshipDetails(Resource row, bool includeNotes = true)
    {
        var r = RelationshipRecord(row);
        if (r == null) yield break;
        if (relationships.TryGetValue(r, out var links))
            foreach (var binding in links) yield return binding.Detail;
        if (!includeNotes) yield break;
        if (links == null) yield return "No local relationship confirmed. This does not mean the resource is unused.";
        if (relationshipLimited || relationshipPartial) yield return "Relationship coverage is partial.";
        yield return "Scope: local NetInfo, supported GameObject renderers and Adaptive Networks Track bindings. " +
            "Stored uses do not establish which models the game will render.";
    }

    private readonly Dictionary<int, Resource> textureImages = new();

    internal Resource TextureImage(Resource texture) =>
        texture.Index is int id && textureImages.TryGetValue(id, out var image) ? image : null;

    private readonly Dictionary<Resource, string> imageFormats = new();

    // Network parts share (Source, Part). A GameObject points to another object, not a renderer slot.
    private IEnumerable<object> ModelPairs(Dictionary<Resource, string> paths)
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
                yield return new { detail = End(first.Model.Role == "DETAIL" ? first : last),
                    lod = End(first.Model.Role == "LOD" ? first : last) };
            }
        }
        foreach (var (detail, lod) in lodObjects)
            if (chosen.Contains(detail) || chosen.Contains(lod))
            {
                renderers.TryGetValue(detail, out int? detailMesh);
                renderers.TryGetValue(lod, out int? lodMesh);
                yield return new { detailSource = detail, lodSource = lod, field = "m_lodObject", detailMesh, lodMesh };
            }
    }

    internal void IncludeLinks(HashSet<Resource> manual, HashSet<Resource> selected, HashSet<Resource> excluded)
    {
        foreach (var mesh in manual.Where(r => r.Type == 4))
            if (relationships.TryGetValue(mesh, out var uses))
                foreach (var use in uses)
                    if (use.Property == null && use.Material != null && !excluded.Contains(use.Material))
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

    internal IEnumerable<string> LinkedTextures(Resource mesh, HashSet<Resource> selected, HashSet<Resource> excluded)
    {
        if (!relationships.TryGetValue(mesh, out var links))
        {
            yield return "No local model use confirmed.";
            yield break;
        }
        yield return "Only texture properties stored in the material are listed.";
        for (int i = 0; i < links.Count; i++)
        {
            var link = links[i];
            if (link.Property == null)
            {
                if (link.Material == null) { yield return link.Detail; continue; }
                string choice = excluded.Contains(link.Material) ? "Excluded by you" :
                    selected.Contains(link.Material) ? "In ZIP" : "Available";
                yield return $"{link.Use} · #{link.Material.Index} {ObjectName(link.Material)} · {choice}";
                if (i + 1 == links.Count || links[i + 1].Property == null)
                    yield return relationshipLimited || !CompleteReferences(link.Material)
                        ? "Texture links not confirmed." : "No texture properties.";
                continue;
            }
            if (link.Texture == null) { yield return link.Detail; continue; }
            var image = TextureImage(link.Texture);
            string state = excluded.Contains(link.Material) ? "Material excluded" :
                image == null ? "No separate image confirmed" :
                !image.CanExport ? "No valid byte range" :
                !imageFormats.TryGetValue(image, out string format) ? image.Kind + " · BIN only" :
                format + " · " + (selected.Contains(image) ? "In ZIP" :
                    image.Kind != "DDS" ? "Manual selection" : excluded.Contains(image) ? "Excluded from ZIP" : "Available");
            string alias = link.Texture.Value("name") == "" ? "Alias: " : "";
            yield return $"{link.Property} · #{link.Texture.Index} {alias}{DisplayName(link.Texture, file: true)} · {state}";
        }
        if (relationshipLimited || relationshipPartial) yield return "Some links could not be confirmed.";
    }

    private void BuildRelationships()
    {
        foreach (var image in Rows.Where(r => r.Layer == "file" && r.Index.HasValue &&
            r.Kind is "DDS" or "PNG" or "JPEG" or "GIF" or "BMP" or "WEBP"))
        {
            if (image.CanExport && CandidateImageSuffix(image) != null && CompleteImage(image, out string format))
                imageFormats.Add(image, format);
            if (image.Value("context") is not ("UnityEngine.Texture2D" or "ColossalFramework.Importers.Image")) continue;
            int id = image.Index.Value;
            textureImages[id] = textureImages.ContainsKey(id) ? null : image;
        }
        if (Version < 3) { relationshipPartial = true; return; }
        // Integrity accepts either MD5 casing. Reject ambiguous hashes, still require exact reference text.
        var sums = Records.ToLookup(r => r.Value("stored"), StringComparer.OrdinalIgnoreCase);
        var names = Records.ToLookup(r => r.Name, StringComparer.Ordinal);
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
        var elevations = new Dictionary<Resource, string>();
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
            string shortUse = road ? prefix + label : use;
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
                r.Type == 2 ? b.ShortUse : ObjectName(b.Material);
            bool shared = r.Type == 3 && items.Select(b => b.Mesh).Distinct().Skip(1).Any();
            bool unnamed = r.Type == 3 && r.Value("name") == "";
            string Alias(Binding b) => User(b) + " · " + b.Property;
            labels[r] = (Compact(items.Select(User), 3), unnamed ? Compact(items.Select(Alias), 1) : null,
                unnamed ? Alias(items.First()) : null, shared);
        }
    }
}
