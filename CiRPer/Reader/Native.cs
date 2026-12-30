using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Props = System.Collections.Generic.Dictionary<string, object>;

namespace CrpInspector;

// One bounded Package.Asset. Serialized type names are identifiers, never CLR types.
internal static class Native
{
    private static readonly HashSet<string> Strings = new(StringComparer.Ordinal)
    {
        "System.String", "System.DateTime", "ColossalFramework.Packaging.Package+Asset",
        "UnityEngine.GameObject", "UnityEngine.Mesh", "UnityEngine.Material",
        "CitizenColors", "RacerConfig", "MilestoneInfo",
        "BuildingInfoGen", "PropInfoGen", "TreeInfoGen", "VehicleInfoGen", "ItemClass",
        "CombinedMilestone", "ManualMilestone", "BuildingInfo", "TransportInfo", "NetInfo", "TreeInfo"
    };

    private static readonly HashSet<string> Integers = new(StringComparer.Ordinal)
    {
        "System.Int32", "System.UInt32", "System.Single", "ItemClass+Placement", "ItemClass+Availability",
        "ItemClass+Level", "ItemClass+Service", "ItemClass+SubService", "Vehicle+Flags", "CitizenInstance+Flags",
        "NetInfo+ConnectGroup", "SteamHelper+DLC_BitMask", "SteamHelper+ExpansionBitMask",
        "SteamHelper+ModderPackBitMask", "SteamHelper+ModderPackBitMask1", "SteamHelper+ModderPackBitMask2",
        "CustomAssetMetaData+Type", "VehicleInfo+VehicleType", "BuildingInfo+PlacementMode",
        "BuildingInfo+ZoningMode", "PropInfo+DoorType", "LightEffect+BlinkType", "UnlockManager+Milestone",
        "VehicleParked+Flags", "VehicleInfo+VehicleCategoryPart1", "VehicleInfo+VehicleCategoryPart2",
        "NetNode+Flags", "NetNode+Flags2", "Building+Flags", "Building+Flags2", "UnityEngine.Color32",
        "UnlockManager+Feature", "EventManager+EventType", "EventManager+EventGroup", "MonumentAI+AdditionalEffect",
        "CampusBuildingAI+BonusEffects", "Citizen+AgePhase", "Citizen+Gender", "Citizen+SubCulture",
        "DistrictPark+DeliveryCategories", "DistrictPark+SportIndex", "DistrictPark+Sports", "EventRouteData+Flags",
        "FishingBoatAI+FishType", "HotelAI+HotelStars", "IndustrySectorAI+Type", "InfoManager+InfoMode",
        "InfoManager+SubInfoMode", "InvestmentAI+Unit", "ItemClass+Layer", "NetLane+Flags", "NetSegment+Flags2",
        "RaceEventAI+RaceTier", "RadioContentInfo+ContentType", "StockExchangeAI+Level",
        "TransferManager+TransferReason", "TransportInfo+TransportType", "UniqueFacultyAI+FacultyBonus"
    };

    private static readonly string[] AssetTypes =
    {
        "Building", "Prop", "Tree", "Vehicle", "Trailer", "Unknown", "SubBuilding", "PropVariation",
        "Citizen", "Road", "RoadElevation", "Pillar", "Sponsor", "RaceTeam", "ParadeGroup", "RaceEvent"
    };

    private const string AnimatorSet = "System.Collections.Generic.HashSet`1[[System.Int32, mscorlib, " +
        "Version=2.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089]], System.Core, " +
        "Version=3.5.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";
    private static string Header(Reader r, out bool canonical, Props component = null)
    {
        canonical = false;
        if (r.Bool()) return null;
        string aqn = r.Str(2048);
        if (Regex.IsMatch(aqn, @"\ASystem\.Collections\.Generic\.Dictionary`2\[\[System\.String, mscorlib,[^\[\]]*\],\[System\.Byte\[\], mscorlib,[^\[\]]*\]\], mscorlib,[^\[\]]*\z"))
        {
            // The display token alone is not proof of the generic wire type.
            const string core = @"mscorlib, Version=[0-9]+(?:\.[0-9]+){3}, Culture=neutral, PublicKeyToken=b77a5c561934e089";
            canonical = Regex.IsMatch(aqn, @"\ASystem\.Collections\.Generic\.Dictionary`2\[\[System\.String, " +
                core + @"\],\[System\.Byte\[\], " + core + @"\]\], " + core + @"\z");
            return "Dictionary<string,byte[]>";
        }
        if (aqn.StartsWith("System.Collections.Generic.HashSet`1[", StringComparison.Ordinal))
            return aqn == AnimatorSet ? aqn : throw new InvalidDataException("Unknown type " + Reader.Clip(aqn, 150));
        string[] names = aqn.Split(new[] { ", " }, 3, StringSplitOptions.None);
        string type = names[0];
        string assembly = type.StartsWith("System.", StringComparison.Ordinal) ? "mscorlib" :
            type.StartsWith("UnityEngine.", StringComparison.Ordinal) ? "UnityEngine" :
            type.StartsWith("ColossalFramework.", StringComparison.Ordinal) ? "ColossalManaged" : "Assembly-CSharp";
        if (type.Length == 0 || names.Length < 2 || names[1] != assembly)
        {
            // Only a GameObject component may declare an external AI. Fields keep the strict header rules.
            var ai = component != null && assembly == "Assembly-CSharp" && names.Length == 3 &&
                type.EndsWith("AI", StringComparison.Ordinal) ? Regex.Match(aqn,
                @"\A(?:[\p{L}_]\w*[.+])*[\p{L}_]\w*AI, " +
                @"(?!(?i:mscorlib|System|UnityEngine|ColossalManaged|Assembly-CSharp)[.,])" +
                @"(?<library>[\w-]+(?:[. ][\w-]+)*), Version=(?<version>[0-9]{1,5}(?:\.[0-9]{1,5}){3}), " +
                @"Culture=neutral, PublicKeyToken=(?:null|[0-9a-fA-F]{16})\z") : null;
            if (ai?.Success != true || !Version.TryParse(ai.Groups["version"].Value, out var version) ||
                version.Major > 65535 || version.Minor > 65535 || version.Build > 65535 || version.Revision > 65535)
                throw new InvalidDataException("Unknown type " + Reader.Clip(aqn, 150));
            component["aiAssembly"] = ai.Groups["library"].Value;
            component["aiVersion"] = ai.Groups["version"].Value;
            component["aiToken"] = aqn.Substring(aqn.LastIndexOf('=') + 1).ToLowerInvariant();
        }
        if (type.EndsWith("MetaData", StringComparison.Ordinal) || type is
            "AssetDataWrapper+UserAssetData" or "ColossalFramework.Packaging.Package+Asset")
            canonical = names.Length == 3 && Regex.IsMatch(names[2],
                @"\AVersion=[0-9]+(?:\.[0-9]+){3}, Culture=neutral, PublicKeyToken=null\z");
        return type;
    }

    public static Props Inspect(Reader r, int version, Action<int, int, string, string, Props> emit,
        out bool description, out int? triangles,
        Action<int, string, int, string, string, int, int, string> report = null,
        Action<int, string, int, int, int, int> item = null, Resource record = null,
        (int Offset, Props Fields)? capture = null)
    {
        triangles = null;
        var info = new Props();
        int offset = 0, blobs = 0;
        int fieldStart = -1, valueStart = -1;
        string key = null;
        string context = "UNKNOWN";
        int referenceBudget = 65536, assetBudget = 65536;
        Props pendingAI = null;

        // Capture existing reads only; do not extend the native parser's read range.
        void Capture(Props summary, params string[] reference)
            => Remember(summary, "resourceReferences", ref referenceBudget, reference);
        void Asset(Props summary, params string[] reference)
            => Remember(summary, "assetLinks", ref assetBudget, reference);
        void Remember(Props summary, string field, ref int budget, string[] reference)
        {
            if (summary == null) return;
            int cost = 32;
            foreach (string value in reference) cost += value?.Length ?? 0;
            if (cost > budget)
            {
                summary[field + "Partial"] = true;
                info[field + "Partial"] = true;
                return;
            }
            budget -= cost;
            if (!summary.TryGetValue(field, out var existing))
                summary[field] = existing = new List<string[]>();
            ((List<string[]>)existing).Add(reference);
        }

        void Blob(string name, string path, int stride = 1)
        {
            if (++blobs > 4096) throw new InvalidDataException("Record block limit exceeded");
            int size = r.Count(stride, r.Length) * stride;
            emit(r.Skip(size), size, "BLOB", name, new Props { ["context"] = path });
        }

        int ArrayOf(int stride, string kind = null, int parent = -1)
        {
            int count = r.Count(stride, r.Length);
            int first = r.Skip(count * stride);
            if (item != null && kind != null)
                for (int j = 0; j < count; j++)
                    item(offset, kind, j, parent, first + j * stride, stride);
            return count;
        }

        void ReadStrings(int count)
        {
            for (int i = 0; i < count; i++) r.Str(4096);
        }

        void ModelRefs(Props summary, string kind, int index)
        {
            if (summary == null) { ReadStrings(4); return; }
            Capture(summary, "model", $"{kind}[{index}]", r.Str(4096), r.Str(4096), r.Str(4096), r.Str(4096));
        }

        InvalidDataException Unsupported(string type)
        {
            info["unsupportedField"] = key;
            return new InvalidDataException($"Unsupported field {context}.{key} ({type})");
        }
        // PackageHelper.CustomDeserialize. Nested parade arrays have fixed element types.
        int Elements(string type, Props models = null, int parent = -1, int modField = -1)
        {
            int count = type == "ParadeGroupInfo+Vehicle" ? 1 : r.Count();
            void Mark()
            {
                if (modField >= 0)
                    record.ModFields[record.ModFields.Count - 1] = (modField, valueStart, r.Position - valueStart);
            }
            Mark();
            for (int i = 0; i < count; i++)
            {
                int begin = r.Position;
                switch (type)
                {
                    case "ModInfo[]": r.Str(4096); r.Skip(8); Mark(); break;
                    case "VehicleInfo+VehicleTrailer[]": Asset(models, "trailer", r.Str(4096)); r.Skip(8); break;
                    case "PropInfo+Variation[]" or "TreeInfo+Variation[]" or "DisasterProperties+DisasterSettings[]":
                        r.Str(4096); r.Skip(4); break;
                    case "PropInfo+Effect[]": r.Str(4096); r.Skip(24); break;
                    case "BuildingInfo+Prop[]": ReadStrings(2); r.Skip(21); break;
                    case "BuildingInfo+SubInfo[]": r.Str(4096); r.Skip(17); break;
                    case "BuildingInfo+MeshInfo[]": r.Str(4096); r.Skip(version >= 9 ? 28 : 24); break;
                    case "BuildingInfo+PathInfo[]":
                        Asset(models, "path", i.ToString(), r.Str(4096)); ArrayOf(12); ArrayOf(12); r.Skip(5);
                        if (version >= 5) { ArrayOf(1); ArrayOf(4); ArrayOf(1); }
                        if (version >= 11) r.Skip(2);
                        break;
                    case "VehicleInfo+Effect[]": Asset(models, "effect", r.Str(4096)); r.Skip(version >= 10 ? 24 : 16); break;
                    case "VehicleInfo+MeshInfo[]" or "ParadeGroupInfo+Prop[]": r.Str(4096); r.Skip(16); break;
                    case "CitizenInfo[]" when version >= 12:
                    case "BuildingInfo[]": r.Str(4096); break;
                    case "ParadeGroupInfo+Performer[]": r.Str(4096); r.Skip(16); r.Str(4096); break;
                    case "ParadeGroupInfo+Vehicle[]" or "ParadeGroupInfo+Vehicle":
                        r.Str(4096); r.Skip(16);
                        Elements("ParadeGroupInfo+Performer[]", parent: i);
                        Elements("ParadeGroupInfo+Prop[]", parent: i);
                        break;
                    case "CitizenColors+ColorSet[]": r.Str(4096); ArrayOf(16, "Color", i); break;
                    case "NetInfo+Lane[]":
                        r.Skip(36);
                        int props = r.Count(66);
                        for (int j = 0; j < props; j++)
                        {
                            int placement = r.Skip(28);
                            string prop = r.Str(4096);
                            if (prop.Length > 0) Asset(models, "laneProp", i.ToString(), j.ToString(), prop);
                            r.Str(4096); r.Skip(36);
                            if (version >= 8) r.Skip(1);
                            if (version >= 9) r.Skip(16);
                            item?.Invoke(offset, "Lane prop", j, i, placement, r.Position - placement);
                        }
                        r.Skip(version >= 9 ? 12 : 4);
                        break;
                    case "NetInfo+Segment[]": ModelRefs(models, "Segment", i); r.Skip(version >= 11 ? 34 : 18); break;
                    case "NetInfo+Node[]":
                        ModelRefs(models, "Node", i); r.Skip(14);
                        if (version >= 9)
                        {
                            r.Skip(8); ReadStrings(r.Count()); ReadStrings(r.Count()); r.Skip(5);
                        }
                        break;
                    default: throw Unsupported(type);
                }
                item?.Invoke(offset, type, i, parent, begin, r.Position - begin);
            }
            return count;
        }

        void Atlas(string name, string path)
        {
            if (version <= 3)
            {
                int width = r.I32(), height = r.I32();
                Blob(name, path + $" · Color[{width} × {height}]", 16);
            }
            else Blob(name, path);
            r.Str(4096); r.Skip(4);
            for (int j = r.Count(17); j > 0; j--) { r.Skip(16); r.Str(4096); }
        }

        void Fields(string owner, Props summary)
        {
            int count = r.Count(1, 4096);
            summary["fields"] = count;
            report?.Invoke(offset, owner, -1, null, null, r.Position, count, null);
            var modelFields = owner == "NetInfo" ? new HashSet<string>(StringComparer.Ordinal) : null;
            for (int i = 0; i < count; i++)
            {
                fieldStart = r.Position;
                valueStart = -1;
                string type = Header(r, out bool canonical);
                if (type == null)
                {
                    report?.Invoke(offset, owner, i, null, null, fieldStart, 1, null);
                    continue;
                }
                string literal = null;
                key = r.Str(512);
                valueStart = r.Position;
                string wanted = (owner, key) switch
                {
                    ("NetInfo", "m_lanes") => "NetInfo+Lane[]",
                    ("BuildingInfo", "m_paths") => "BuildingInfo+PathInfo[]",
                    ("VehicleInfo", "m_trailers") => "VehicleInfo+VehicleTrailer[]",
                    ("VehicleInfo", "m_effects") => "VehicleInfo+Effect[]",
                    ("BuildingInfo" or "NetInfo", "m_UIEditorCategory") => "System.String",
                    _ => null
                };
                if (wanted != null && (wanted != type || summary.ContainsKey(key))) summary["assetLinksPartial"] = true;
                if (owner == "NetInfo" && (key is "m_segments" or "m_nodes") &&
                    (!modelFields.Add(key) || type != (key == "m_segments" ? "NetInfo+Segment[]" : "NetInfo+Node[]")))
                    summary["resourceReferencesPartial"] = true;
                bool lod = key == "m_lodObject" && owner is "PropInfo" or "BuildingInfo" or "BuildingInfoSub" or "VehicleInfo" or "VehicleInfoSub";
                if (lod && type != "UnityEngine.GameObject")
                    summary["resourceReferencesPartial"] = true;
                if (owner == "CustomAssetMetaData" && (key == "type" || type == "CustomAssetMetaData+Type") &&
                    (key != "type" || type != "CustomAssetMetaData+Type" || summary.ContainsKey("assetType")))
                    summary["resourceReferencesPartial"] = true;
                bool metadata = owner is "CustomAssetMetaData" or "MapMetaData" or "SaveGameMetaData";
                bool mods = metadata && key == "mods" && record != null;
                if (mods) (record.ModFields ??= new()).Add((i, valueStart, -1));
                if (metadata && key == "assetRef" &&
                    (!canonical || type != "ColossalFramework.Packaging.Package+Asset" || summary.ContainsKey(key)))
                    summary["resourceReferencesPartial"] = true;
                if (metadata && (key is "imageRef" or "steamPreviewRef") &&
                    (!canonical || type != "ColossalFramework.Packaging.Package+Asset" || summary.ContainsKey(key)))
                    summary[key + "Invalid"] = true;
                bool link = owner == "CustomAssetMetaData" && key == "userDataRef";
                if (link && (summary.ContainsKey(key) || !canonical || type != "ColossalFramework.Packaging.Package+Asset"))
                    summary["linkIssue"] = "Repeated or unsupported userDataRef field";
                bool assetRef = key is "assetRef" or "imageRef" or "steamPreviewRef" or "userDataRef" or "localeOverrideRef";
                // Prior to v3 a legacy field targeting Package.Asset stores its checksum as a string.
                bool legacyAsset = version < 3 && assetRef &&
                    (owner is "MetaData" or "CustomAssetMetaData" or "SystemMapMetaData" or "MapMetaData" or "SaveGameMetaData")
                    && (type is "UnityEngine.Texture2D" or "System.Byte[]" or "System.String");
                if (Strings.Contains(type) || legacyAsset ||
                    (type == "PropInfo" && version >= 9) || ((type is "CitizenInfo" or "VehicleInfo") && version >= 12))
                {
                    string value = literal = r.Str(4096);
                    if (link && value.Length != 32) summary["linkIssue"] = "Invalid userDataRef length";
                    if (link && value.Length == 32) summary[key] = value;
                    else if (assetRef || key == "templateName" || wanted == type) summary[key] = Reader.Clip(value, 256);
                    if (lod && type == "UnityEngine.GameObject")
                        Capture(summary, "lodObject", key, value);
                    if (type == "NetInfo" && owner.EndsWith("AI", StringComparison.Ordinal) &&
                        key is "m_elevatedInfo" or "m_bridgeInfo" or "m_slopeInfo" or "m_tunnelInfo")
                        Capture(summary, "elevation", key, value);
                }
                else if (Integers.Contains(type))
                {
                    int value = r.I32();
                    if (type == "CustomAssetMetaData+Type")
                        summary["assetType"] = value >= 0 && value < AssetTypes.Length ? AssetTypes[value] : value;
                }
                else switch (type)
                {
                    case AnimatorSet when owner == "AnimatorInfo" && key is "m_parameterSet" or "m_stateSet":
                        throw Unsupported("recognized System.Core HashSet<Int32>, value unavailable");
                    case "Dictionary<string,byte[]>":
                        int keys = r.Count(5, 4096);
                        summary["keys"] = keys;
                        string path = owner + "." + key;
                        bool assetMap = owner == "AssetDataWrapper+UserAssetData" && count == 1 &&
                            key == "m_AssetData" && canonical;
                        var seen = assetMap ? new HashSet<string>(StringComparer.Ordinal) : null;
                        for (int j = 0; j < keys; j++)
                        {
                            string name = r.Str(1024);
                            if (assetMap && !seen.Add(name)) summary["linkIssue"] = "Duplicate dictionary key";
                            Blob(name, path);
                        }
                        if (assetMap) summary["dictionary"] = key;
                        break;
                    case "System.Byte[]" or "UnityEngine.Texture2D": Blob(key, owner); break;
                    case "ColossalFramework.UI.UITextureAtlas": Atlas(r.Str(1024), owner + "." + key); break;
                    case "MessageInfo": ReadStrings(4); break;
                    case "System.Boolean": r.Bool(); break;
                    case "System.Byte" or "System.SByte" or "DistrictPark+ParkType": r.Skip(1); break;
                    case "System.Int16" or "System.UInt16": r.Skip(2); break;
                    case "System.Int64" or "System.UInt64" or "UnityEngine.Vector2": r.Skip(8); break;
                    case "UnityEngine.Vector3": r.Skip(12); break;
                    case "UnityEngine.Vector4" or "UnityEngine.Color" or "UnityEngine.Quaternion": r.Skip(16); break;
                    case "UnityEngine.Matrix4x4": r.Skip(64); break;
                    case "System.String[]": ReadStrings(r.Count()); break;
                    case "System.Boolean[]": ArrayOf(1); break;
                    case "System.Int32[]" or "System.Single[]" or "TerrainModify+Surface[]" or "DistrictPolicies+Policies[]":
                        ArrayOf(4); break;
                    case "UnityEngine.Vector2[]": ArrayOf(8); break;
                    case "RaceEventAI+TierInfo[]": ArrayOf(8, type); break;
                    case "ParadeGroupInfo+Vehicle" when owner == "ParadeGroupInfo" && key == "m_vehicle":
                        Elements(type);
                        break;
                    // These arrays have a count but no element writer in PackageHelper.
                    case "ParadePropInfo+Prop[]" when owner == "ParadePropInfo" && key == "m_props":
                    case "RadioChannelInfo+State[]" when owner == "RadioChannelInfo" && key == "m_stateChain":
                    case "CountdownAI+Clock[]" when owner == "CountdownAI" && key == "m_clocks":
                    case "RandomRiskInvestmentAI+StateData[]" when key == "m_stateData" &&
                        owner is ("RandomRiskInvestmentAI" or "ChirpCoinAI" or "HealthCareSectorRandomAI"):
                        r.Count(0);
                        break;
                    case "UnityEngine.Vector3[]": ArrayOf(12); break;
                    case "UnityEngine.Vector4[]" or "UnityEngine.Color[]" or "UnityEngine.Quaternion[]" or "VehicleInfo+VehicleDoor[]":
                        ArrayOf(16); break;
                    case "DepotAI+SpawnPoint[]": ArrayOf(24); break;
                    case "PropInfo+SpecialPlace[]": ArrayOf(28); break;
                    case "BuildingAI+SpawnPoint[]": ArrayOf(32); break;
                    case "PropInfo+ParkingSpace[]": ArrayOf(36); break;
                    case "UnityEngine.Matrix4x4[]": ArrayOf(64); break;
                    default:
                        if (!type.EndsWith("[]", StringComparison.Ordinal))
                            throw Unsupported(type);
                        bool model = owner == "NetInfo" &&
                            ((key == "m_segments" && type == "NetInfo+Segment[]") ||
                             (key == "m_nodes" && type == "NetInfo+Node[]"));
                        int n = Elements(type, model || wanted == type ? summary : null,
                            modField: mods && type == "ModInfo[]" ? i : -1);
                        if (wanted == type || key is "m_lanes" or "m_segments" or "m_nodes" or "m_props" or "mods") summary[key] = n;
                        break;
                }
                report?.Invoke(offset, owner, i, key, type, valueStart, r.Position - valueStart, literal);
            }
            fieldStart = -1;
        }

        void GameObject()
        {
            info["tag"] = r.Str(512);
            info["layer"] = r.I32();
            info["active"] = r.Bool();
            int count = r.Count(1, 1024);
            info["components"] = count;
            for (int i = 0; i < count; i++)
            {
                offset = r.Position;
                context = $"GameObject[{i}]";
                var details = capture is { } target && target.Offset == offset ? target.Fields : new Props();
                string component = Header(r, out _, details);
                if (component == null) continue;
                context = component;
                switch (component)
                {
                    case "UnityEngine.Transform": r.Skip(40); break;
                    case "UnityEngine.Animator": r.Skip(9); break;
                    case "UnityEngine.MeshFilter": details["mesh"] = r.Str(128); break;
                    case "UnityEngine.SkinnedMeshRenderer" or "UnityEngine.MeshRenderer":
                        int materials = r.Count();
                        details["materials"] = materials;
                        for (int j = 0; j < materials; j++)
                            Capture(details, "renderer", $"Material[{j}]", r.Str(4096));
                        if (component == "UnityEngine.SkinnedMeshRenderer") details["mesh"] = r.Str(128);
                        break;
                    default:
                        if (component is not ("BuildingInfoBase" or "VehicleInfoBase" or "BuildingInfoSub" or
                            "VehicleInfoSub" or "ViewpointMarkerConfig") &&
                            !component.EndsWith("Info", StringComparison.Ordinal) && !component.EndsWith("AI", StringComparison.Ordinal))
                            throw new InvalidDataException("Unknown component");
                        if (details.ContainsKey("aiAssembly")) pendingAI = details;
                        Fields(component, details);
                        if (pendingAI != null && i == count - 1 && !r.ZerosLeft())
                            throw new InvalidDataException("Remaining bytes after external AI");
                        pendingAI = null;
                        break;
                }
                emit(offset, r.Position - offset, "COMPONENT", component, details);
            }
        }

        try
        {
            string root = Header(r, out bool knownIdentity) ?? throw new InvalidDataException("Empty object");
            context = root;
            info["root"] = root;
            if (!knownIdentity) record = null;
            if (!knownIdentity && (root.EndsWith("MetaData", StringComparison.Ordinal) || root == "AssetDataWrapper+UserAssetData"))
                info["linkIssue"] = "Unsupported native type identity";
            string name = r.Str(2048);
            info["name"] = name;
            switch (root)
            {
                case "UnityEngine.GameObject": GameObject(); break;
                case "UnityEngine.Texture2D" or "ColossalFramework.Importers.Image":
                    info["linear"] = r.Bool();
                    if (version >= 6) info["aniso"] = r.I32();
                    Blob(name, root);
                    break;
                case "ColossalFramework.UI.UITextureAtlas": Atlas(name, root); break;
                case "UnityEngine.Mesh":
                    info["vertices"] = ArrayOf(12);
                    info["colors"] = ArrayOf(16);
                    foreach (int stride in new[] { 8, 12, 16, 32, 64 }) ArrayOf(stride);
                    int subMeshes = r.Count(4);
                    info["subMeshes"] = subMeshes;
                    triangles = 0;
                    for (int i = 0; i < subMeshes; i++)
                    {
                        int indices = ArrayOf(4);
                        triangles = indices % 3 == 0 ? triangles + indices / 3 : null;
                    }
                    break;
                case "UnityEngine.Material":
                    info["shader"] = r.Str(2048);
                    int properties = r.Count(6);
                    info["properties"] = properties;
                    for (int i = 0; i < properties; i++)
                    {
                        int kind = r.I32();
                        string property = r.Str(4096);
                        if (kind is 0 or 1) r.Skip(16);
                        else if (kind == 2) r.Skip(4);
                        else if (kind == 3)
                            Capture(info, "texture", property, r.Bool() ? null : r.Str(4096));
                        else throw new InvalidDataException("Unknown material property");
                    }
                    break;
                default:
                    if (!root.EndsWith("MetaData", StringComparison.Ordinal) && !root.EndsWith("InfoGen", StringComparison.Ordinal) &&
                        root is not ("AssetDataWrapper+UserAssetData" or "CitizenColors" or "MilestoneInfo")) throw new InvalidDataException("Unknown object");
                    Fields(root, info);
                    break;
            }
            if (r.Remaining != 0)
            {
                offset = r.Position;
                context = root;
                // Some legacy records include zero-filled tails in the indexed size and MD5.
                if (!r.ZerosLeft()) throw new InvalidDataException("Remaining record bytes");
                emit(offset, r.Remaining, "UNKNOWN", "Zero-filled bytes after object", new Props { ["context"] = root });
            }
            description = knownIdentity && root == "CustomAssetMetaData";
        }
        catch (InvalidDataException error)
        {
            triangles = null;
            description = false;
            if (fieldStart >= 0)
            {
                info["fieldStart"] = fieldStart;
                if (valueStart >= 0) info["valueStart"] = valueStart;
            }
            info["warning"] = $"{error.Message} (+{r.Position})";
            if (offset < r.Length)
            {
                var failure = new Props { ["warning"] = info["warning"] };
                if (pendingAI != null)
                {
                    failure["aiAssembly"] = pendingAI["aiAssembly"];
                    failure["aiVersion"] = pendingAI["aiVersion"];
                }
                emit(offset, r.Length - offset, "UNRESOLVED", context, failure);
            }
        }
        return info;
    }
}
