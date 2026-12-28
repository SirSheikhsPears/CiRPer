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

    internal static string Signature(byte[] data, int p, int n)
    {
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

    private ILookup<string, Resource> recordsByName, recordsBySum;
    private ILookup<(int? Index, string Name), Resource> typedParts;

    private Resource LocalPrefab(string name, string type)
    {
        if (Version < 3) return null;
        var matches = recordsByName[name];
        var target = matches.FirstOrDefault();
        if (!Valid(target, 1) || target.Warning != null || target.Value("name") != name || matches.Count() != 1)
            return null;
        typedParts ??= Rows.Where(c => c.Kind == "COMPONENT").ToLookup(c => (c.Index, c.Name));
        return typedParts[(target.Index, type)].Count() == 1 ? target : null;
    }

    private void Classify(Action<Resource, string, string> note)
    {
        // Resolve only within this CRP, after both endpoints have been checked.
        var sums = recordsBySum = Records.ToLookup(r => r.Value("stored"), StringComparer.OrdinalIgnoreCase);
        var names = recordsByName = Records.ToLookup(r => r.Name, StringComparer.Ordinal);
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

    private string AssetReference(Resource source, string key, string value, bool technical = false)
    {
        var hit = recordsBySum[value].FirstOrDefault();
        string issue = value.Length == 0 ? "Not assigned" :
            Version < 3 ? "Legacy reference" :
            value.Length != 32 ? "Invalid reference length" :
            !source.IsDescription ? "Incomplete or unconfirmed description" :
            hit == null ? "No local match" :
            recordsBySum[value].Count() != 1 || recordsByName[hit.Name].Count() != 1 ? "Multiple possible matches" :
            hit.Value("stored") != value ? "Inexact checksum" :
            hit.Error != null || hit.Warning != null ? "Incomplete or invalid target" :
            key switch
            {
                "assetRef" when source.Prefab != hit => !CompleteReferences(source)
                    ? "Invalid or repeated asset link or type" : "No unique compatible game object",
                "userDataRef" when source.Value("target") != "#" + hit.Index => "Invalid or ambiguous user data link",
                "imageRef" or "steamPreviewRef" when source.Info.ContainsKey(key + "Invalid") => "Invalid or repeated image link",
                "imageRef" or "steamPreviewRef" when hit.Type != 3 || hit.Value("root") != "ColossalFramework.Importers.Image"
                    => "Target is not an asset image",
                _ => null
            };
        return technical ? value + " → " + (issue ?? $"#{hit.Index} · {hit.Kind}") : issue ?? Caption(hit.Name) ?? "Linked";
    }

    // Only the requested record is revisited. Native owns all field boundaries.
    internal void DescribeFields(Resource row, Action<string, string> write, Func<int, int, bool> showMods = null)
    {
        var record = Records[row.Index.Value];
        // Reserve one Display limit line, including the tab and newline.
        const int chars = 65536 - 41, rows = 1024 - 1;
        int budget = chars, lines = rows;
        bool TryWrite(string label, string value)
        {
            int cost = label.Length + value.Length + 2;
            if (cost >= budget || lines == 0) return false;
            budget -= cost;
            lines--;
            write(label, value);
            return true;
        }
        void Add(string label, string value)
        {
            if (budget <= 0 || TryWrite(label, value)) return;
            write("Display limit", "Remaining entries omitted.");
            budget = 0;
        }

        string root = record.Value("root");
        if (record.Info.ContainsKey("dictionary"))
        {
            Add($"#{record.Index} · m_AssetData", $"Dictionary<string,byte[]> · {record.Value("keys")} keys");
            Add("Metadata source", record.SourceCount > 1 ? $"Multiple sources ({record.SourceCount})" :
                record.Value("linkedBy") ?? "Unresolved");
            if (record.Warning != null) Add("Partial read", record.Warning);
            if (record.Value("keys") != "0") Add("Attribution", "See individual blocks for API evidence. A key alone does not establish a dependency.");
            foreach (var block in Rows.Where(b => b.Index == record.Index && b.Entry == null && b.Info.ContainsKey("valueRange")))
            {
                if (budget <= 0) break;
                string owner = string.IsNullOrEmpty(block.Library) ? "owner unresolved" : "declared library " + block.Library;
                Add(block.Value("sourceBlock") ?? block.Name, $"{block.Size} B · {block.Kind} · {block.Value("valueRange")} · {owner}");
            }
            return;
        }
        if (!record.CanExport || record.Error != null)
        {
            Add("Fields unavailable", record.Protected ? "Protected record" : "Unverified record");
            return;
        }

        var numbers = record.IsDescription ? new Dictionary<string, string>() : null;
        bool description = record.Type == 103 && root == "CustomAssetMetaData" && row == record;
        int named = 0, empty = 0;
        List<(int Field, int Start, int Size)> modLists = null;
        // Hold only the bounded field output until all completed mod lists are known.
        var output = write;
        List<(string Label, string Value)> fields = null;
        if (description && showMods != null && record.Info.ContainsKey("mods"))
        {
            fields = new();
            write = (label, value) => fields.Add((label, value));
        }
        string Reference(string type, string key, string value)
        {
            bool asset = type == "ColossalFramework.Packaging.Package+Asset";
            bool gen = type.EndsWith("InfoGen", StringComparison.Ordinal);
            int kind = Array.IndexOf(ResourceRoots, type);
            if (type is "NetInfo" or "BuildingInfo" or "TreeInfo" or "VehicleInfo" or "PropInfo" or "CitizenInfo")
            {
                if (value.Length == 0) return "(empty reference)";
                return LocalPrefab(value, type) is Resource local
                    ? $"{value} → #{local.Index} · local name" : value + " → unresolved locally";
            }
            if (asset && root == "CustomAssetMetaData") return AssetReference(record, key, value, true);
            if (!asset && !gen && kind < 1) return value.Length == 0 ? "(empty string)" : value;
            if (value.Length == 0) return "(empty reference)";
            if (Version < 3 || value.Length != 32) return value + " → unresolved";
            var target = recordsBySum[value].FirstOrDefault();
            if (target == null || recordsBySum[value].Count() != 1 || recordsByName[target.Name].Count() != 1 ||
                target.Value("stored") != value || target.Error != null || target.Warning != null ||
                (gen && (target.Type != 1 || target.Value("root") != type)) ||
                (kind > 0 && !Valid(target, kind))) return value + " → unresolved";
            return $"{value} → #{target.Index} · {target.Kind}";
        }

        void Field(int offset, string owner, int index, string key, string type, int start, int size, string literal)
        {
            if (description && index >= 0)
            {
                if (type == null) empty++;
                else named++;
                if (fields != null && key == "mods" && type == "ModInfo[]")
                {
                    modLists ??= new();
                    modLists.Add((index, start, size));
                    return;
                }
            }
            if (budget <= 0 || row != record && record.Offset + offset != row.Offset) return;
            if (index < 0)
            {
                Add($"#{record.Index} +{offset} · {owner}", $"{size} field slots");
                return;
            }
            if (type == null)
            {
                Add($"[{index}]", "Explicit null · no field name");
                return;
            }
            string label = $"[{index}] {key}";
            bool measure = numbers != null && key is ("triangles" or "lodTriangles" or "textureWidth" or
                "textureHeight" or "lodTextureWidth" or "lodTextureHeight");
            if (measure && (type != "System.Int32" || numbers.ContainsKey(key))) numbers[key] = null;
            if (literal != null)
            {
                Add(label, type + " · " + Reference(type, key, literal));
                return;
            }
            var value = new Reader(data, record.Offset + start, size);
            if (type.EndsWith("[]", StringComparison.Ordinal) || type == "Dictionary<string,byte[]>")
            {
                int count = value.I32();
                bool mods = type == "ModInfo[]";
                string note = mods ? " · recorded list only, dependencies unverified" : "";
                Add(label, $"{type} · count {count} · {size} B at +{start}" + note);
                if (count == 0) return;
                string element = type.Substring(0, type.Length - 2);
                if (!mods && element is not ("System.String" or "System.Boolean" or "System.Int32" or "System.Single" or
                    "UnityEngine.Vector2" or "UnityEngine.Vector3" or "UnityEngine.Vector4" or "UnityEngine.Quaternion" or
                    "UnityEngine.Color" or "UnityEngine.Matrix4x4"))
                {
                    Add("Elements", "Summary only · see available links and blocks.");
                    return;
                }
                for (int j = 0; j < Math.Min(count, 256) && budget > 0; j++)
                {
                    string item = mods ? $"{value.Str(4096)} · ID {unchecked((ulong)value.I64())}" : Scalar(element, value);
                    Add($"{key}[{j}]", item);
                }
                if (count > 256) Add("List limit", $"First 256 of {count} · {count - 256} omitted");
                return;
            }
            string scalar;
            if (description && type is ("ItemClass+Service" or "ItemClass+SubService" or "VehicleInfo+VehicleType"))
            {
                int n = value.I32();
                scalar = $"{n} · {Definition(type, n) ?? "Unrecognized setting"}";
            }
            else if (description && ((key is ("width" or "length") && type == "System.Int32") ||
                (key == "level" && type == "ItemClass+Level")))
            {
                int n = value.I32();
                scalar = n == -1 ? "-1 · not specified" : n.ToString();
            }
            else scalar = Scalar(type, value);
            if (measure && !numbers.ContainsKey(key)) numbers.Add(key, scalar);
            Add(label, type + " · " + scalar);
        }

        string Scalar(string type, Reader value)
        {
            string Real() => value.F32().ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            switch (type)
            {
                case "System.String": return "\"" + value.Str(4096) + "\"";
                case "System.Boolean": return value.U8() switch { 0 => "false", 1 => "true", _ => "invalid Boolean" };
                case "System.Byte" or "DistrictPark+ParkType": return value.U8().ToString();
                case "System.SByte": return unchecked((sbyte)value.U8()).ToString();
                case "System.Int16": return unchecked((short)value.U16()).ToString();
                case "System.UInt16": return value.U16().ToString();
                case "System.Int32": return value.I32().ToString();
                case "System.UInt32": return value.U32().ToString();
                case "System.Int64": return value.I64().ToString();
                case "System.UInt64": return unchecked((ulong)value.I64()).ToString();
                case "System.Single": return Real();
                case "UnityEngine.Vector2" or "UnityEngine.Vector3" or "UnityEngine.Vector4" or
                     "UnityEngine.Color" or "UnityEngine.Quaternion" or "UnityEngine.Matrix4x4":
                    int width = type switch { "UnityEngine.Vector2" => 2, "UnityEngine.Vector3" => 3,
                        "UnityEngine.Matrix4x4" => 16, _ => 4 };
                    return "(" + string.Join(", ", Enumerable.Range(0, width).Select(_ => Real())) + ")";
                case "UnityEngine.Texture2D": return $"{value.I32()} bytes";
                case "ColossalFramework.UI.UITextureAtlas": return $"{value.Str(1024)} · {value.Length} B";
                case "MessageInfo": return string.Join(" · ", Enumerable.Range(0, 4).Select(_ => "\"" + value.Str(4096) + "\""));
                case "CustomAssetMetaData+Type":
                    string kind = record.Info.TryGetValue("assetType", out var tag) && tag is string name &&
                        CompleteReferences(record) ? name : "Unconfirmed type";
                    return $"{value.I32()} · {kind}";
                default: return value.Length == 4 ? $"{value.I32()} (raw)" : $"{value.Length} B · unresolved";
            }
        }

        void Links(int offset, int length, string kind, string owner, Dictionary<string, object> info)
        {
            if (kind != "COMPONENT" || budget <= 0 || row != record && record.Offset + offset != row.Offset) return;
            if (info.TryGetValue("mesh", out var mesh))
                Add($"#{record.Index} · {owner}", Reference("UnityEngine.Mesh", "", (string)mesh));
            if (info.TryGetValue("resourceReferences", out var refs))
                foreach (var a in (List<string[]>)refs)
                {
                    if (budget <= 0) break;
                    if (a[0] == "renderer") Add(a[1], Reference("UnityEngine.Material", "", a[2]));
                    if (a[0] != "model") continue;
                    for (int i = 2; i < 6; i++)
                    {
                        string target = i % 2 == 0 ? "Mesh" : "Material";
                        Add(a[1] + (i < 4 ? " DETAIL " : " LOD ") + target, Reference("UnityEngine." + target, "", a[i]));
                    }
                }
            if (info.TryGetValue("assetLinks", out var assets))
                foreach (var a in (List<string[]>)assets)
                {
                    if (budget <= 0) break;
                    Add(a[0], a[0] == "trailer" ? Reference("VehicleInfo", "", a[1]) : string.Join(" · ", a.Skip(1)));
                }
        }

        Native.Inspect(new Reader(data, record.Offset, record.Size), Version, Links, out _, out _, Field);
        if (description && record.Info.TryGetValue("fields", out var total) && total is int slots)
            Add("Description fields", $"{slots} stored positions · {named} named fields read · " +
                $"{empty} unnamed empty positions · {slots - named - empty} unread");
        if (record.Warning != null) Add("Partial read", record.Warning);
        else if (budget > 0) Add("Field scope", "Unlisted names are absent from the decoded field tables. Null slots have no names.");
        if (record.Info.ContainsKey("resourceReferencesPartial") || record.Info.ContainsKey("assetLinksPartial"))
            Add("Links", "Partial · invalid, repeated or limited references.");
        if (numbers != null && budget > 0)
            CompareModels(record, numbers, Add);
        if (fields == null) return;

        // Reserve five lines per list: heading and gap (31),
        // explanation (85), range (50) and omission count (50).
        write = output;
        bool truncated = budget == 0;
        int lists = Math.Min(modLists?.Count ?? 0, (rows - 1) / 5);
        int omitted = (modLists?.Count ?? 0) - lists;
        budget = chars - 216 * lists;
        lines = rows - 5 * lists;
        if (omitted > 0)
        {
            budget -= 46;
            lines--;
        }
        foreach (var field in fields)
            Add(field.Label, field.Value);
        if (truncated) budget = 0;
        for (int i = 0; i < lists; i++)
        {
            var list = modLists[i];
            var mods = new Reader(data, record.Offset + list.Start, list.Size);
            int count = mods.I32();
            bool expanded = showMods(list.Field, count);
            write("Saved list", "Recorded in this CRP. No requirement or link to a folder file is implied.");
            if (!expanded) continue;
            write($"[{list.Field}] mods", $"ModInfo[] · {list.Size} B at +{list.Start}");
            int shown = 0;
            while (shown < Math.Min(count, 256) && budget > 0 && lines > 0)
            {
                string name = mods.Str(4096);
                ulong id = unchecked((ulong)mods.I64());
                string prefix = name.Length == 0 || name == id.ToString() ? "" : name + " · ";
                if (!TryWrite($"[{shown}]", prefix + (id is 0 or ulong.MaxValue
                    ? $"No usable Workshop ID (stored {id})" : $"Workshop ID {id}"))) break;
                shown++;
            }
            if (shown < count) write("List limit", $"Showing {shown} of {count} · {count - shown} omitted");
        }
        if (omitted > 0) write("List limit", $"{omitted} additional mod lists omitted.");
    }

    private void CompareModels(Resource metadata, Dictionary<string, string> numbers, Action<string, string> write)
    {
        if (metadata.Prefab is not Resource prefab || relationshipLimited)
        {
            write("Model comparison", "Unresolved prefab or relationship limit.");
            return;
        }
        var sources = new HashSet<int>(lodObjects.Where(pair => pair.Detail == prefab.Index).Select(pair => pair.Lod))
            { prefab.Index.Value };
        var uses = relationships.Where(p => p.Key.Type == 4).SelectMany(p => p.Value)
            .Where(b => b.Model.Source is int id && sources.Contains(id) && b.Model.Role != null);
        write($"Stored #{metadata.Index}", "Linked source values by use · before OBJ conversion · Slot = CiRPer binding index");
        int shown = 0;
        foreach (var b in uses)
        {
            if (++shown > 256) { write("Display limit", "Additional model links omitted."); break; }
            bool lod = b.Model.Role == "LOD";
            bool comparable = true;
            string Number(string key)
            {
                bool present = numbers.TryGetValue(key, out string value);
                if (value != null) return value;
                comparable = false;
                return present ? "invalid or repeated" : "absent";
            }
            string stored, actual, source = $"#{b.Model.Source} · {b.Model.Part} · {b.Model.Role}";
            if (b.Model.Slot is int slot) source += $" · Slot {slot}";
            if (b.Material != null) source += $" · Material #{b.Material.Index}";
            if (b.Property == null)
            {
                stored = Number(lod ? "lodTriangles" : "triangles");
                actual = b.Mesh.SourceTriangles?.ToString();
                source += $" · Mesh #{b.Mesh.Index} · triangles";
            }
            else
            {
                stored = Number(lod ? "lodTextureWidth" : "textureWidth") + " × " +
                    Number(lod ? "lodTextureHeight" : "textureHeight") + " px";
                var image = b.Texture == null ? null : TextureImage(b.Texture);
                actual = image != null && imageFormats.ContainsKey(image) ? ImageInfo(image).Resolution : null;
                source += $" → {b.Property} " +
                    (b.Texture == null ? b.Missing : $"#{b.Texture.Index}");
            }
            bool differs = comparable && actual != null && stored != actual;
            write(stored, $"{actual ?? "unresolved"} · {source}" + (differs ? " · differs" : ""));
        }
        if (shown == 0) write("Model comparison", "No confirmed model roles.");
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
            var info = Native.Inspect(new Reader(data, owner.Offset, owner.Size), Version, Emit, out owner.IsDescription, out owner.SourceTriangles);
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
            block.Kind = Signature(data, block.Offset, block.Size);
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
                 owner.Warning != null || Signature(data, whole.Offset, whole.Size) != "UNKNOWN") Examine(whole);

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
                    (block == whole ? owner : block).Protected = true;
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
            row.Danger = ImageConflict(data, block.Kind, block.Offset, block.Size, block.Name, p);
            if (row.Danger == null && p == owner.Offset)
                row.Danger = ImageConflict(data, owner.Kind, owner.Offset, owner.Size, owner.Name, p);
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
                block.Danger = row.Danger;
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
