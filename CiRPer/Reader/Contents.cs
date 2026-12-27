using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CrpInspector;

internal sealed partial class Package
{
    private static readonly Encoding Latin1 = Encoding.GetEncoding(28591);
    private static readonly string[] RoadBuilderNames =
        { "AnyStopFlag", "MarkingTransitionFlag", "HighCurbFlag", "StepBackwardFlag", "StepForwardFlag", "IsTailNodeFlag" };

    private string Signature(Resource block)
    {
        int p = block.Offset, n = block.Size;
        string head = Latin1.GetString(data, p, Math.Min(12, n));
        bool Has(string prefix) => head.StartsWith(prefix, StringComparison.Ordinal);
        uint Word(int at) => BitConverter.ToUInt32(data, p + at);
        if (n >= 33 && Has("\u0089PNG\r\n\u001a\n") && Word(8) == 0x0d000000 && Word(12) == 0x52444849) return "PNG";
        if (n >= 128 && Has("DDS ") && Word(4) == 124) return "DDS";
        if (n >= 10 && Has("\u00ff\u00d8\u00ff")) return "JPEG";
        if (Has("GIF89a") || Has("GIF87a")) return "GIF";
        if (Has("RIFF") && n >= 12 && head.Substring(8) is "WEBP" or "WAVE") return head.Substring(8);
        if (n >= 54 && Has("BM") && Word(2) == n) return "BMP";
        if (Has("PK\u0003\u0004") || Has("PK\u0005\u0006")) return "ZIP";
        if (n >= 18 && Has("\u001f\u008b\u0008")) return "GZIP";
        if (Has("7z\u00bc\u00af'\u001c")) return "7Z";
        if (Has("Rar!\u001a\u0007")) return "RAR";
        if (Has("OggS")) return "OGG";
        if (Has("%PDF-")) return "PDF";
        if (Has("CRAP")) return "CRAP";
        if (n >= 17 && data[p] == 0 && Word(9) == 1 && Word(13) == 0) return "NRBF";
        return "UNKNOWN";
    }

    private void Classify(Action<Resource, string, string> note)
    {
        // Resolve only within this CRP, after both endpoints have been checked.
        var sums = Records.ToLookup(r => r.Value("stored"), StringComparer.OrdinalIgnoreCase);
        var names = Records.ToLookup(r => r.Name, StringComparer.Ordinal);
        bool Unique(Resource r) => !names[r.Name].Skip(1).Any() && !sums[r.Value("stored")].Skip(1).Any();
        bool Complete(Resource r) => r.Error == null && r.Warning == null && !r.Info.ContainsKey("linkIssue");
        foreach (var source in Records)
        {
            if (source.Type == 103 && source.IsDescription && source.Error == null)
            {
                if (!CompleteReferences(source))
                    source.AssetIssue = "Invalid or repeated assetRef or asset type.";
                else if (source.Value("assetRef") is string asset)
                {
                    var prefab = sums[asset].FirstOrDefault();
                    if (Version < 3) source.AssetIssue = "Legacy assetRef unresolved.";
                    else if (prefab == null) source.AssetIssue = "No local assetRef target.";
                    else if (!Unique(source) || !Unique(prefab)) source.AssetIssue = "Ambiguous asset reference.";
                    else if (prefab.Value("stored") != asset) source.AssetIssue = "Inexact assetRef checksum.";
                    else if (prefab.Info.ContainsKey("partialObject") && !prefab.Info.ContainsKey("linkIssue"))
                        note(source, "assetAddress", $"#{prefab.Index} · partial GameObject, prefab not confirmed");
                    else if (!Valid(prefab, 1) || !Complete(prefab))
                        source.AssetIssue = $"Incomplete or incompatible GameObject at #{prefab.Index}.";
                    else source.Prefab = prefab;
                }
            }
            if (!Complete(source)) continue;
            bool custom = source.Value("root") == "CustomAssetMetaData";
            if ((source.Type == 103) != custom)
            {
                note(source, "linkIssue", "CustomAssetMetaData root and record type disagree");
                continue;
            }
            string key = source.Value("userDataRef");
            if (!custom || key == null) continue;
            var target = sums[key].FirstOrDefault();
            string issue = Version < 3 ? "Legacy reference resolution not confirmed" :
                target == null ? "No local userDataRef target" :
                !Unique(source) || !Unique(target) ? "Ambiguous record name or checksum" :
                target.Value("stored") != key ? "Inexact userDataRef checksum" :
                target.Type != 1 || !Complete(target) || !target.Info.ContainsKey("dictionary") ?
                    $"Incomplete or incompatible user data record at #{target.Index}" : null;
            if (issue != null)
            {
                note(source, "linkIssue", issue);
                continue;
            }
            note(source, "target", "#" + target.Index);
            target.Prefab = source.Prefab;
            target.SourceCount++;
            if (!target.Info.ContainsKey("linkedBy"))
                note(target, "linkedBy", "CustomAssetMetaData #" + source.Index + " via userDataRef");
        }

        // Append emits each record or gap before its children, including those without an index.
        Resource owner = null;
        foreach (var row in Rows)
        {
            if (row.Layer is "record" or "gap") owner = row;
            string link = owner.Value("linkedBy");
            bool record = row == owner && row.Index.HasValue;
            bool wrapper = owner.Value("root") == "AssetDataWrapper+UserAssetData";
            bool metadata = link != null && row.Info.ContainsKey("valueRange");
            bool unresolved = !Complete(owner) || (wrapper && link == null);
            bool full = row.Offset == owner.Offset && row.Size == owner.Size && row.Index.HasValue;
            bool image = row.PE != null || row.Info.ContainsKey("containsPE");
            bool opaque = row.Kind is "GZIP" or "ZIP" or "7Z" or "RAR" or "CRAP" ||
                (row.Kind == "NRBF" && !row.Info.ContainsKey("summary"));
            string scan = owner.Value("scan");
            if (scan != null && row != owner) note(row, "scan", scan);
            if (image) note(row, "assessment", "Code safety: Not verified");
            note(row, "structure", metadata ? "Confirmed asset metadata / " +
                (owner.SourceCount > 1 ? "Multiple sources via userDataRef" : link) + " / m_AssetData" :
                unresolved ? "Unresolved context" : full ? "Package record" : "Outside confirmed metadata values");

            string review = opaque ? "Container interior not inspected" :
                row.Info.ContainsKey("partialPE") ? "Unconfirmed PE signature at the indicated offset" :
                row.PE?.Kind == "PE_CLI" ? "PE confirmed, CLI unresolved" :
                record && wrapper && link == null ? "No confirmed local userDataRef chain" :
                record && owner.Type == 51 && !owner.Info.ContainsKey("wholeAssembly") ? "No complete record-sized assembly" :
                null;
            if (review != null) note(row, "review", review);

            // A text encoding says nothing about script semantics. Keep the original kind.
            bool text = !image && !row.Info.ContainsKey("partialPE") &&
                ((row.Kind == "UNKNOWN" && row.Layer == "metadata") || row.Type == 50) &&
                row.Size is > 0 and <= 65536 && row.CanExport && Encoding.UTF8.GetString(data, row.Offset, row.Size)
                    .All(c => c != '\uFFFD' && (!char.IsControl(c) || c is '\t' or '\r' or '\n'));
            if (text) note(row, "content", "UTF-8 text candidate, syntax and script status unverified");

            string category = null;
            if (full && owner.Info.ContainsKey("wholeAssembly")) category = "Standalone assembly";
            else if (row.PE != null) category = metadata ? "Executable metadata" : "Unexpected executable content";
            else if (owner.Error != null) category = "Invalid structure";
            else if (opaque) category = "Uninspected content";
            else if (image) category = metadata ? "Executable metadata" : "Contains PE";
            else if (unresolved || row.Info.ContainsKey("partialPE") || row.Kind == "UNRESOLVED" || row.Type == 51)
                category = "Unresolved content";
            else if (scan != null) category = "Uninspected content";
            else if (!text && (row.Kind == "UNKNOWN" || row.Type == 50)) category = "Unresolved content";
            else if (metadata || (record && wrapper && owner.Value("keys") == "0")) category = "Asset metadata";
            if (category != null) note(row, "classification", category);
        }
    }

    private List<Resource> Contents(Resource owner)
    {
        var parts = new List<Resource>();
        var slots = new List<Resource>();
        var ranges = new List<Resource>();
        void Add(Resource row)
        {
            if (++children > 32768) throw new IOException("Object count limit exceeded.");
            if (row.Offset < owner.Offset || row.Size < 0 || row.Offset > owner.End - row.Size)
                throw new IOException("Range outside record.");
            row.Index = owner.Index;
            parts.Add(row);
        }
        void Emit(int relative, int size, string kind, string name, Dictionary<string, object> details)
        {
            var item = new Resource { Offset = owner.Offset + relative, Size = size,
                Kind = kind, Name = name, Info = details, Layer = "object" };
            if (kind == "BLOB") slots.Add(item);
            else Add(item);
        }

        if (owner.Type is >= 1 and <= 4 or >= 100)
        {
            var info = Native.Inspect(new Reader(data, owner.Offset, owner.Size), Version, Emit, out owner.IsDescription);
            foreach (var pair in info) owner.Info[pair.Key] = pair.Value;
            owner.Warning = owner.Value("warning");
            if (info.ContainsKey("unsupportedField") && Valid(owner, 1))
            {
                var component = parts.FirstOrDefault(x => x.Kind == "COMPONENT" &&
                    x.Name is "BuildingInfo" or "PropInfo" or "TreeInfo" or "VehicleInfo" or "CitizenInfo" or "NetInfo" or "TransportInfo");
                owner.Info["partialObject"] = (component == null ? "GameObject" : "GameObject with " + component.Name) + " · partial";
            }
            string root = owner.Value("root");
            if (root != null && owner.Warning == null)
            {
                foreach (string prefix in new[] { "UnityEngine.", "AssetDataWrapper+" })
                    if (root.StartsWith(prefix, StringComparison.Ordinal)) root = root.Substring(prefix.Length);
                owner.Kind = root;
            }
        }

        var whole = new Resource { Name = owner.Name, Offset = owner.Offset, Size = owner.Size,
            Info = { ["context"] = owner.Kind } };
        void Examine(Resource block, Resource parent = null)
        {
            block.Kind = Signature(block);
            if (block != whole && owner.Info.ContainsKey("dictionary"))
            {
                var value = parent ?? block;
                block.Info["valueRange"] = $"[{value.Offset}, {value.End})";
            }
            bool adaptive = Version >= 3 && parent == null && block != whole &&
                block.Name == "AdvancedRoadEditor_NetInfoExt" && owner.Value("dictionary") == "m_AssetData";
            if (adaptive && (block.Kind != "NRBF" || owner.Error != null || owner.Warning != null ||
                owner.Info.ContainsKey("linkIssue")))
            {
                relationshipPartial = true;
                adaptive = false;
            }
            if (block.Kind == "NRBF" && parent == null)
            {
                bool Track(string variant, int index, string mesh, string material, string lodMesh, string lodMaterial)
                {
                    if (tracks.Count >= 4096) return false;
                    tracks.Add((owner, variant, index, mesh, material, lodMesh, lodMaterial));
                    return true;
                }
                var arrays = Nrbf.Inspect(new Reader(data, block.Offset, block.Size), out var summary, out var warning,
                    adaptive ? Track : null, out bool complete, out block.Library);
                if (adaptive && (!complete || warning != null)) relationshipPartial = true;
                block.Layer = "metadata";
                block.Info["summary"] = summary;
                block.Warning = warning;
                if (warning != null) block.Kind = "UNRESOLVED";
                Add(block);
                foreach (var a in arrays)
                {
                    Examine(new Resource
                    {
                        Name = (a.Scripted ? "Scripted Flags · #" : "Byte[] #") + a.Id,
                        Offset = block.Offset + a.Offset, Size = a.Size,
                        Entry = block, Bytes = a,
                        Info = { ["key"] = block.Name, ["context"] = block.Value("context"),
                            ["path"] = a.Path, ["objectId"] = a.Id, ["scripted"] = a.Scripted }
                    }, block);
                }
                return;
            }
            ranges.Add(block);
            if (block != whole || block.Kind != "UNKNOWN" || owner.Type is 51 or 52 or 53)
            {
                block.Layer = block.Kind == "UNKNOWN" ? "metadata" : "file";
                Add(block);
            }
        }
        if (slots.Count > 0)
            foreach (var slot in slots) Examine(slot);
        else if (owner.Index == null || owner.Type is 51 or 52 or 53 || owner.Kind == "UNKNOWN" ||
                 owner.Warning != null || Signature(whole) != "UNKNOWN") Examine(whole);

        // A damaged NRBF stream must not borrow bytes from the next metadata key.
        // Slots and byte arrays are emitted in stream order, without overlaps.
        int next = 0, field = 0;
        for (int p = owner.Offset; !limited && p + 1 < owner.End; p++)
        {
            if (data[p] != 'M' || data[p + 1] != 'Z') continue;
            if (++candidates > 32768) { limited = true; break; }
            while (next < ranges.Count && ranges[next].End <= p) next++;
            while (field < slots.Count && slots[field].End <= p) field++;
            var range = next < ranges.Count ? ranges[next] : null;
            var slot = field < slots.Count ? slots[field] : null;
            var block = whole;
            int stop = owner.End;
            if (slot != null)
            {
                if (slot.Offset <= p) { block = slot; stop = slot.End; }
                else stop = slot.Offset;
            }
            if (range != null)
            {
                if (range.Offset <= p) { block = range; stop = Math.Min(stop, range.End); }
                else stop = Math.Min(stop, range.Offset);
            }
            string library = p == block.Offset && block.Info.ContainsKey("valueRange") &&
                block.Bytes is { Reachable: true, Ambiguous: false }
                ? block.Bytes.Library : null;
            var pe = PeImage.Parse(data, p, stop, library, out bool signature);
            if (pe == null)
            {
                if (signature)
                {
                    owner.Info["partialPE"] = p;
                    block.Info["partialPE"] = p;
                    if (slot != null && slot.Offset <= p) slot.Info["partialPE"] = p;
                }
                continue;
            }
            if (++images > 256) throw new InvalidDataException("PE image count limit exceeded.");
            bool exact = p == block.Offset && pe.Size == block.Size;
            var row = new Resource { Name = pe.Name ?? block.Name, Layer = "file", Offset = p, Size = pe.Size,
                Entry = block.Entry ?? (slot == block ? slot : null), Bytes = block.Bytes,
                Kind = pe.Kind, PE = pe, Warning = pe.Warning, Info = new Dictionary<string, object>(block.Info) };
            // Do not copy findings about a different image in the enclosing block.
            row.Info.Remove("partialPE");
            row.Info.Remove("containsPE");
            row.Info["sourceBlock"] = block.Name;
            row.Info["boundary"] = exact ? "Exact block boundary" : "Range from PE headers";
            if (p != block.Offset) row.Info["scripted"] = false;
            if (exact && block.Layer != null && block.Kind != "UNRESOLVED" && block.Kind != "NRBF")
            {
                block.Name = row.Name;
                block.Layer = row.Layer;
                block.Kind = row.Kind;
                block.PE = pe;
                block.Info = row.Info;
                block.Warning = row.Warning;
            }
            else Add(row);
            owner.Info["containsPE"] = true;
            if (owner.Type == 51 && owner.Error == null && pe.Kind == "DOTNET" &&
                p == owner.Offset && pe.Size == owner.Size) owner.Info["wholeAssembly"] = true;
            if (slot != null && slot.Offset <= p) slot.Info["containsPE"] = true;
            if (!exact) block.Info["containsPE"] = true;
        }

        if (limited) owner.Info["scan"] = "PE scan incomplete: MZ limit";
        var scripts = parts.Where(x => x.Kind == "DOTNET" && x.Value("scripted") == "True" &&
            x.Value("key") == "AdvancedRoadEditor_NetInfoExt").ToList();
        if (scripts.Count >= 6 && RoadBuilderNames.All(n => scripts.Any(x => x.Name == n)))
            foreach (var script in scripts)
                if (RoadBuilderNames.Contains(script.Name)) script.Info["roadBuilderNames"] = true;
        return parts.OrderBy(x => x.Offset).ThenByDescending(x => x.Size).ToList();
    }
}
