using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Fields = System.Collections.Generic.Dictionary<string, (string Wire, object Raw)>;

namespace CrpInspector;

internal sealed partial class Package
{
    internal sealed class AssetCard
    {
        internal string Title, Kind;
        internal Resource Model, Data, Info, AI;
        internal readonly List<(string Group, string Label, string Value, string Source)> Rows = new();
        internal readonly List<(string Label, string Value)> Summary = new();
        internal readonly List<string> Notices = new();
    }

    internal static string Caption(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string s = Regex.Replace(name.Trim(), @"^\d{6,}\.|_Data$| - [a-fA-F0-9]{32}$", "");
        if (s.Length == 0 || s.StartsWith("m_", StringComparison.Ordinal) || s.StartsWith("Byte[] #", StringComparison.Ordinal) ||
            Regex.IsMatch(s, @"(?:^|\s)(?:\d{7,}|[0-9a-fA-F]{32,}|[0-9a-fA-F-]{36}|System\..*|UnityEngine\..*|m_\w+|#\d+)(?:\s|$)")) return null;
        return s;
    }

    private static string Words(string value) => value == null ? null :
        Regex.Replace(value.Replace('_', ' '), @"(?<=[a-z])(?=[A-Z0-9])", " ");

    private static string Number(int n) =>
        n.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');

    private static string Definition(string type, int code)
    {
        string name = NamedValue(type, code);
        if (name != null || !FlagNames.TryGetValue(type, out var names)) return name;
        var set = new List<string>();
        for (int i = 0; i < names.Length; i++)
            if ((code & (1 << i)) != 0 && names[i] != null)
            {
                set.Add(names[i]);
                code &= ~(1 << i);
            }
        return code == 0 && set.Count != 0 ? string.Join(", ", set) : null;
    }

    private static string Display(string wire, object value)
    {
        if (value is string text) return wire is "System.Single" or "UnityEngine.Vector3" ? text : Caption(text);
        if (value is not int n) return null;
        if (wire.EndsWith("[]", StringComparison.Ordinal))
            return wire switch
            {
                "UnityEngine.Vector3[]" => Number(n) + (n == 1 ? " position" : " positions"),
                "NetInfo+Lane[]" or "NetInfo+Node[]" or "NetInfo+Segment[]" or "RaceEventAI+TierInfo[]" or
                    "DistrictPolicies+Policies[]" => Number(n) + (n == 1 ? " entry" : " entries"),
                _ => Number(n)
            };
        return wire switch
        {
            "System.Boolean" => n == 0 ? "No" : "Yes",
            "System.Int32" or "System.Byte" => Number(n),
            "System.UInt32" => unchecked((uint)n).ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' '),
            "UnityEngine.Texture2D" => n > 0 ? "Included" : null,
            "UnityEngine.Color32" => $"Red {n & 255}, green {n >> 8 & 255}, blue {n >> 16 & 255}, alpha {n >> 24 & 255}",
            _ => Definition(wire, n)
        };
    }

    // One bounded replay per selected source. Only completed named fields at the requested offsets count.
    private void ReadCard(Resource record, Resource first, Fields fields, Resource second = null, Fields other = null)
    {
        if (record == null || !record.CanExport || record.Error != null || first == null && second == null) return;
        void Capture(int offset, string owner, int index, string key, string type, int start, int size, string literal)
        {
            if (key == null) return;
            var target = record.Offset + offset == first?.Offset ? fields :
                record.Offset + offset == second?.Offset ? other : null;
            if (target == null) return;
            if (target.ContainsKey(key)) { target[key] = default; return; }
            object raw = literal;
            if (literal == null)
            {
                var value = new Reader(data, record.Offset + start, size);
                string Real()
                {
                    float f = value.F32();
                    return float.IsNaN(f) || float.IsInfinity(f) ? null : f.ToString("R", CultureInfo.InvariantCulture);
                }
                if (type == "System.Single") raw = Real();
                else if (type == "UnityEngine.Vector3")
                {
                    string x = Real(), y = Real(), z = Real();
                    if (x != null && y != null && z != null) raw = $"X {x}, Y {y}, Z {z}";
                }
                else if (type == "System.String[]")
                {
                    int count = value.I32();
                    var names = new List<string>();
                    for (int i = 0; i < Math.Min(count, 16); i++)
                        if (Caption(value.Str(4096)) is string name) names.Add(Reader.Clip(name, 100));
                    raw = names.Count == 0 ? null : string.Join(", ", names) + (count > 16 ? " …" : "");
                }
                else if (type is "System.Boolean" or "System.Byte") raw = (int)value.U8();
                else if (size == 4 || type.EndsWith("[]", StringComparison.Ordinal) || type == "UnityEngine.Texture2D")
                    raw = value.I32();
            }
            target[key] = (type, raw);
        }
        Native.Inspect(new Reader(data, record.Offset, record.Size), Version, (_, _, _, _, _) => { },
            out _, out _, Capture);
    }

    private static object Get(Fields source, string key, string wire) =>
        source.TryGetValue(key, out var field) && field.Wire == wire ? field.Raw : null;

    private static readonly string[] Expansions =
    {
        null, "Deluxe", "After Dark", "Snowfall", "Natural Disasters", "Mass Transit", "Green Cities", "Parklife",
        "Industries", "Campus", "Sunset Harbor", "Airports", "Plazas & Promenades", "Financial Districts",
        "Hotels & Retreats", "Race Day", null, null, null, null, null, "Match Day", "Stadiums: European Club Pack",
        "Concerts", "Carols, Candles and Candy"
    };

    private static readonly string[] Creators =
    {
        null, "Pearls From the East", "Art Deco", "High-Tech Buildings", "European Suburbia", "University City",
        "Modern City Center", "Modern Japan", "Train Stations", "Bridges & Piers", "Map Pack", "Vehicles of the World",
        "Mid-Century Modern", "Seaside Resorts", "Skyscrapers", "Heart of Korea", "Map Pack 2", "Shopping Malls",
        "Sports Venues", "Africa in Miniature", "Railroads of Japan", "Industrial Evolution", "Brooklyn & Queens",
        "Mountain Village", "Map Pack 3", "Countryside", "Emerging Downtown", "Shops of Shibuya", "Map Pack 4",
        "Iconic Brutalism", "Renewed History", "Holiday Getaways", "Mansions & Manors"
    };

    private static readonly string[] Legacy =
    {
        "Deluxe", "After Dark", "Snowfall", "Natural Disasters", "Mass Transit", "Green Cities", "Parklife", "Industries",
        "Campus", "Sunset Harbor", "Bridges & Piers", "Train Stations", "Seaside Resorts", "Plazas & Promenades",
        "Vehicles of the World", "Map Pack", "Match Day", "Stadiums: European Club Pack", "Relaxation Station",
        "Pearls From the East", "Rock City Radio", "Concerts", "Carols, Candles and Candy", "Mid-Century Modern",
        "Art Deco", "High-Tech Buildings", "European Suburbia", "University City", "Modern City Center", "Modern Japan", "Airports"
    };

    private string Requirements(Fields fields, bool prefab, bool complete)
    {
        string old = prefab ? "m_dlcRequired" : "dlcMask", expansion = prefab ? "m_requiredExpansion" : "expansionMask";
        string pack = prefab ? "m_requiredModderPack" : "modderPackMask";
        var found = new SortedSet<string>(StringComparer.Ordinal);
        void Mask(string key, string wire, string[] titles, int start = 0)
        {
            if (Get(fields, key, "SteamHelper+" + wire) is not int mask) { complete = false; return; }
            for (int bit = 0; bit < 32; bit++)
                if ((mask & (1 << bit)) != 0)
                {
                    if (start + bit >= titles.Length || titles[start + bit] == null) complete = false;
                    else found.Add(titles[start + bit]);
                }
        }
        bool modern = fields.ContainsKey(expansion) || fields.ContainsKey(pack) ||
            fields.ContainsKey(pack + "1") || fields.ContainsKey(pack + "2");
        if (!modern && Version >= 10 || Version >= 13 && fields.ContainsKey(pack)) complete = false;
        if (!modern || fields.ContainsKey(old)) Mask(old, "DLC_BitMask", Legacy);
        if (modern)
        {
            Mask(expansion, "ExpansionBitMask", Expansions);
            if (fields.ContainsKey(pack)) Mask(pack, "ModderPackBitMask", Creators);
            if (!fields.ContainsKey(pack) || fields.ContainsKey(pack + "1") || fields.ContainsKey(pack + "2"))
            {
                Mask(pack + "1", "ModderPackBitMask1", Creators);
                Mask(pack + "2", "ModderPackBitMask2", Creators, 32);
            }
        }
        return found.Count == 0 ? (complete ? "None" : "Not confirmed") :
            string.Join(" · ", found) + (complete ? "" : " · incomplete");
    }

    private static string InfoType(string kind) => kind switch
    {
        "Building" or "SubBuilding" or "Pillar" => "BuildingInfo",
        "Road" or "RoadElevation" => "NetInfo",
        "Vehicle" or "Trailer" => "VehicleInfo",
        "Prop" or "PropVariation" => "PropInfo",
        "Tree" => "TreeInfo",
        "Citizen" => "CitizenInfo",
        "Sponsor" or "RaceTeam" => "RaceTeamInfo",
        "ParadeGroup" => "ParadeGroupInfo",
        "RaceEvent" => "EventInfo",
        _ => null
    };

    private static string KindOf(string owner) => owner switch
    {
        "BuildingInfo" => "Building", "BuildingInfoSub" => "Building sub-mesh",
        "NetInfo" => "Network", "VehicleInfo" => "Vehicle", "VehicleInfoSub" => "Vehicle sub-mesh",
        "PropInfo" => "Prop", "TreeInfo" => "Tree", "CitizenInfo" => "Citizen",
        "RaceTeamInfo" => "Race team", "ParadeGroupInfo" => "Parade group", "EventInfo" => "Event",
        "TransportInfo" => "Transport", "ParadePropInfo" => "Parade prop", "InvestmentInfo" => "Investment",
        "DisasterInfo" => "Disaster", "RadioContentInfo" => "Radio content", "RadioChannelInfo" => "Radio channel",
        "BuildingInfoGen" or "PropInfoGen" or "TreeInfoGen" or "VehicleInfoGen" => "Model dimensions",
        _ => null
    };

    private static IEnumerable<string> Lineage(string type)
    {
        for (; type != null; type = ParentAI(type)) yield return type;
    }

    internal AssetCard PropertiesOf(Resource row)
    {
        var card = new AssetCard();
        if (row.Index is not int id) return card;
        Resource record = Records[id];
        bool component = row.Kind == "COMPONENT", directAI = component && row.Name.EndsWith("AI", StringComparison.Ordinal);
        string root = record.Value("root");
        if (root == "AssetDataWrapper+UserAssetData")
        {
            card.Data = record;
            card.Kind = "Mod data";
            card.Title = row.PE != null ? Caption(row.PE.Name ?? row.Name) :
                row == record ? "Asset metadata" : Caption(row.Entry?.Name ?? row.Value("sourceBlock") ?? row.Name);
            AddModData(card, row);
            card.Summary.AddRange(card.Rows.Take(row.PE == null ? 5 : 2).Select(x => (x.Label, x.Value)));
            return card;
        }
        if (row != record && !component || component && !directAI && KindOf(row.Name) == null) return card;
        bool description = record.Type == 103 && root == "CustomAssetMetaData";
        bool generated = root != null && root.EndsWith("InfoGen", StringComparison.Ordinal) && KindOf(root) != null;
        if (!description && !generated && root != "UnityEngine.GameObject") return card;

        var meta = new Fields();
        var info = new Fields();
        var ai = new Fields();
        if (description)
        {
            ReadCard(record, record, meta);
            card.Title = Caption(Get(meta, "name", "System.String") as string);
            if (Get(meta, "type", "CustomAssetMetaData+Type") is int && !record.Info.ContainsKey("resourceReferencesPartial") &&
                record.Info.TryGetValue("assetType", out var tag) && tag is string kind)
                card.Kind = kind;
            if (record.Value("target") is string target)
                card.Data = Records.FirstOrDefault(x => x.SourceCount > 0 && x.Value("stored") == record.Value("userDataRef") && "#" + x.Index == target);
        }
        card.Title ??= Caption(record.Value("name")) ?? Caption(record.Name);
        string expected = InfoType(card.Kind);
        Resource model = description ? (expected == null ? null : record.Prefab) : record;
        if (model != null && model.CanExport && model.Error == null)
        {
            var parts = Rows.Where(x => x.Index == model.Index && x.Kind == "COMPONENT").ToArray();
            var bodies = parts.Where(x => KindOf(x.Name) != null).Take(2).ToArray();
            if (generated) card.Info = model;
            else if (component && !directAI) card.Info = row;
            else if (bodies.Length == 1 && (expected == null || bodies[0].Name == expected)) card.Info = bodies[0];
            var brains = parts.Where(x => x.Name.EndsWith("AI", StringComparison.Ordinal)).Take(2).ToArray();
            if (directAI)
            {
                card.AI = row;
                if (brains.Length > 1) card.Info = null;
            }
            else if (brains.Length == 1 && bodies.Length == 1 && bodies[0] == card.Info && model.Warning == null)
                card.AI = brains[0];

            if (card.Info != null || card.AI != null) card.Model = model;
            ReadCard(model, card.Info, info, card.AI, ai);
        }
        string owner = generated ? root : card.Info?.Name;
        bool external = card.AI?.Value("aiAssembly") != null;
        string aiType = card.AI?.Name;
        string family = external ? null : Lineage(aiType).LastOrDefault();
        string required = owner switch
        {
            "NetInfo" => "NetAI", "BuildingInfo" => "BuildingAI", "VehicleInfo" => "VehicleAI",
            "CitizenInfo" => "CitizenAI", "EventInfo" => "EventAI", "DisasterInfo" => "DisasterAI",
            "InvestmentInfo" => "InvestmentAI", _ => null
        };
        bool Is(string type) => !external && Lineage(aiType).Contains(type);
        bool mismatch = card.AI != null && (required == null || !external && family != required);
        if (description && (card.Kind == "RaceEvent" && !Is("RaceEventAI") ||
            card.Kind is "Sponsor" or "RaceTeam" && Get(info, "m_sponsor", "System.Boolean") is int sponsor &&
            (sponsor != 0) != (card.Kind == "Sponsor")))
        {
            card.Model = card.Info = card.AI = null;
            owner = null;
            info.Clear();
            ai.Clear();
        }
        if (mismatch && !directAI)
        {
            card.AI = null;
            ai.Clear();
            card.Notices.Add("The behaviour does not match this asset.");
        }
        if (directAI && (mismatch || model?.Warning != null))
        {
            owner = null;
            info.Clear();
            card.Info = null;
        }
        if (description && expected != null && card.Info == null)
            card.Notices.Add("The linked asset could not be confirmed. Showing the description only.");
        else if (required != null && card.AI == null && !mismatch && card.Info != null && owner != "EventInfo")
            card.Notices.Add("No single matching behaviour was confirmed.");
        if (description && expected == null) card.Notices.Add("The asset type could not be confirmed.");

        string role = card.AI == null ? null : external ? "Custom behaviour" :
            family is "NetAI" or "BuildingAI" or "VehicleAI" or "EventAI" or "CitizenAI" or "DisasterAI" or "InvestmentAI"
                ? Words(aiType.Substring(0, aiType.Length - 2)) : "Unidentified behaviour";
        card.Kind = directAI ? "Asset behaviour" : card.Kind switch
        {
            "SubBuilding" => "Sub-building", "PropVariation" => "Prop variation", "RoadElevation" => "Road elevation",
            "RaceEvent" => "Race event", "RaceTeam" => "Race team", "ParadeGroup" => "Parade group",
            "Unknown" => "Asset description", _ => card.Kind ?? KindOf(owner) ?? (description ? "Asset description" : "Object")
        };
        bool building = owner == "BuildingInfo", road = owner == "NetInfo", vehicle = owner == "VehicleInfo";
        bool intersection = card.AI != null && Is("IntersectionAI");
        void Add(string group, string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) card.Rows.Add((group, label, value, group));
        }
        string Value(Fields fields, string key, string type) => Display(type, Get(fields, key, type));
        string Own(string key, string type) => Value(info, key, type);
        string Described(string key, string type) => Value(meta, key, type);
        const string asset = "Asset information", desc = "Asset description", links = "Connections";
        string sizeLabel = "Width × Length";
        if (!intersection && (building || expected == "BuildingInfo"))
        {
            bool offset = card.AI != null && Is("PrivateBuildingAI") &&
                Get(info, "m_zoningMode", "BuildingInfo+ZoningMode") is 0;
            if (offset) sizeLabel = "Width × Offset";
            string Size(Fields source, string w, string h) =>
                Get(source, w, "System.Int32") is int width && width > 0 &&
                Get(source, h, "System.Int32") is int length && (length > 0 || offset && length == 0)
                    ? $"{width} × {length} U" : null;
            string described = Size(meta, "width", "length"), actual = Size(info, "m_cellWidth", "m_cellLength");
            if (described != null && actual != null && described != actual)
            {
                Add(desc, "Description size", described);
                Add(asset, "Building size", actual);
                card.Notices.Add("The description and building have different dimensions.");
            }
            else Add(described != null ? desc : asset, sizeLabel, described ?? actual);
        }
        if (vehicle && card.AI != null && !external && !Is("BicycleAI") && Get(info, "m_placementStyle", "ItemClass+Placement") is 0 or 1)
        {
            Add("Trailers", "Trailer count", Own("m_trailers", "VehicleInfo+VehicleTrailer[]"));
            if (Get(info, "m_trailers", "VehicleInfo+VehicleTrailer[]") is int count && count > 0 &&
                !card.Info.Info.ContainsKey("assetLinksPartial") && card.Info.Info.TryGetValue("assetLinks", out var assets))
            {
                var trailers = ((List<string[]>)assets).Where(x => x[0] == "trailer").Select(x => x[1]).ToArray();
                if (trailers.Length == count)
                {
                    Add("Trailers", "Trailer asset", Caption(trailers[0]));
                    if (Is("TrainAI")) Add("Trailers", "Last trailer", Caption(trailers[count - 1]));
                    var match = Records.Where(x => x.Name == trailers[0]).Take(2).ToArray();
                    if (match.Length == 1 && match[0] != model && Valid(match[0], 1) &&
                        match[0].Warning == null && match[0].Value("name") == trailers[0])
                    {
                        var parts = Rows.Where(x => x.Index == match[0].Index && x.Kind == "COMPONENT" && x.Name == "VehicleInfo").Take(2).ToArray();
                        if (parts.Length == 1)
                        {
                            var firstTrailer = new Fields();
                            ReadCard(match[0], parts[0], firstTrailer);
                            Add("Trailers", "Trailer offset", Value(firstTrailer, "m_attachOffsetFront", "System.Single"));
                        }
                    }
                }
            }
        }
        if (!intersection)
        {
            AddSettings(card, info, owner, road, false);
            if (card.AI != null)
                AddSettings(card, ai, external ? required + " fields" : aiType, road, true, external);
        }
        if (owner != "TreeInfo") Add(asset, "Class", Own("m_class", "ItemClass"));
        Add(asset, "AI", role);
        if (external && card.AI != null)
        {
            Add(links, "AI library", Caption(card.AI.Value("aiAssembly")));
            Add(links, "Library version", card.AI.Value("aiVersion"));
        }
        Add(asset, "Game category", Words(Own("m_UICategory", "System.String")));
        string editor = Own("m_UIEditorCategory", "System.String");
        Add(asset, "Editor category", editor == "SameAsGame" ? "Same as game" : Words(editor));
        Add(asset, "Placement style", Own("m_placementStyle", "ItemClass+Placement"));
        if (building)
        {
            Add(asset, "Placement", Own("m_placementMode", "BuildingInfo+PlacementMode"));
            Add(asset, "Milestone", Own("m_UnlockMilestone", "CombinedMilestone") ?? Own("m_UnlockMilestone", "ManualMilestone"));
            Add(asset, "Cell surfaces", Own("m_cellSurfaces", "TerrainModify+Surface[]"));
            Add(asset, "Object placements", Own("m_props", "BuildingInfo+Prop[]"));
            Add(asset, "Sub buildings", Own("m_subBuildings", "BuildingInfo+SubInfo[]"));
            Add(asset, "Paths", Own("m_paths", "BuildingInfo+PathInfo[]"));
        }
        if (owner is "PropInfo" or "TreeInfo")
            Add(asset, "Variations", Own("m_variations", owner + "+Variation[]"));
        if (owner == "PropInfo")
        {
            Add(asset, "Parking spaces", Own("m_parkingSpaces", "PropInfo+ParkingSpace[]"));
            Add(asset, "Special places", Own("m_specialPlaces", "PropInfo+SpecialPlace[]"));
        }
        if (owner == "CitizenInfo") Add(asset, "Subculture", Own("m_subCulture", "Citizen+SubCulture"));
        if (owner == "EventInfo") Add(asset, "Event", Own("m_type", "EventManager+EventType"));
        if (owner == "RadioContentInfo") Add(asset, "Content", Own("m_contentType", "RadioContentInfo+ContentType"));
        if (owner == "TransportInfo") Add(asset, "Transport", Own("m_transportType", "TransportInfo+TransportType"));
        if (vehicle)
        {
            Add(asset, "Vehicle type", Own("m_vehicleType", "VehicleInfo+VehicleType"));
            Add(asset, "Transport", Value(ai, "m_transportInfo", "TransportInfo"));
            Add(asset, "Acceleration", Own("m_acceleration", "System.Single"));
            Add(asset, "Braking", Own("m_braking", "System.Single"));
            Add(asset, "Turning", Own("m_turning", "System.Single"));
            Add(asset, "Doors", Own("m_doors", "VehicleInfo+VehicleDoor[]"));
        }
        if (vehicle || owner == "PropInfo") Add(asset, "Effects", Own("m_effects", owner + "+Effect[]"));
        if (owner is "BuildingInfo" or "BuildingInfoSub" or "VehicleInfo" or "VehicleInfoSub")
            Add(asset, "Sub-meshes", Own("m_subMeshes", owner.Replace("InfoSub", "Info") + "+MeshInfo[]"));
        if (generated)
        {
            Add(asset, "Size", Own("m_size", "UnityEngine.Vector3"));
            Add(asset, "Centre", Own("m_center", "UnityEngine.Vector3"));
            Add(asset, "Wheelbase", Own("m_wheelBase", "System.Single"));
            Add(asset, "Wheel gauge", Own("m_wheelGauge", "System.Single"));
            Add(asset, "Tyres", Own("m_tyres", "UnityEngine.Vector4[]"));
        }
        if (description)
        {
            Add(desc, "Template", Described("templateName", "System.String"));
            Add(desc, "Service", Described("service", "ItemClass+Service"));
            Add(desc, "Sub-service", Described("subService", "ItemClass+SubService"));
            if (Get(meta, "level", "ItemClass+Level") is int level && level is >= 0 and <= 4)
                Add(desc, "Level", new[] { "Level 1", "Level 2", "Level 3", "Level 4", "Level 5" }[level]);
            if (card.Kind is "Vehicle" or "Trailer") Add(desc, "Vehicle type", Described("vehicleType", "VehicleInfo+VehicleType"));
            Add(desc, "Tags", Described("steamTags", "System.String[]"));
            Add(desc, "Triangles", Described("triangles", "System.Int32"));
            if (Get(meta, "mods", "ModInfo[]") is int mods)
                Add(desc, "Author’s mod list", Number(mods) + " recorded · requirements unknown");
        }
        if (road && elevations.TryGetValue(model, out string elevation) && elevation != null)
        {
            Add(asset, "Elevation", elevation == "Ground" ? "Basic" : elevation);
            foreach (var other in elevations.Where(x => x.Value != null && x.Key != model))
                if (elevation == "Ground" || other.Value == "Ground")
                    Add(links, other.Value == "Ground" ? "Basic" : other.Value, Caption(ObjectName(other.Key)));
        }
        if (card.Info != null && !card.Info.Info.ContainsKey("assetLinksPartial") &&
            card.Info.Info.TryGetValue("assetLinks", out var linksFound))
        {
            foreach (var link in ((List<string[]>)linksFound).Take(256))
            {
                if (link[0] == "path" && Get(info, "m_paths", "BuildingInfo+PathInfo[]") != null)
                    Add(links, "Path", Caption(link[2]));
                if (link[0] == "trailer" && Get(info, "m_trailers", "VehicleInfo+VehicleTrailer[]") != null)
                    Add(links, "Trailer", Caption(link[1]));
            }
            if (((List<string[]>)linksFound).Count > 256) card.Notices.Add("Only the first 256 links are shown.");
        }
        if (vehicle && Get(info, "m_placementStyle", "ItemClass+Placement") is 2 &&
            Records.Count(x => x.Name == model.Name) == 1 && model.Name == model.Value("name") && model.Warning == null)
        {
            foreach (var vehiclePart in Rows.Where(x => x.Kind == "COMPONENT" && x.Name == "VehicleInfo" &&
                x.Index != model.Index && !x.Info.ContainsKey("assetLinksPartial") && x.Info.ContainsKey("assetLinks")).Take(256))
            {
                var parent = Records[vehiclePart.Index.Value];
                if (Valid(parent, 1) && parent.Warning == null && ((List<string[]>)vehiclePart.Info["assetLinks"])
                    .Any(link => link[0] == "trailer" && link[1] == model.Name))
                    Add(links, "Used by vehicle", Caption(ObjectName(parent)));
            }
        }
        if (description || owner != null && !generated)
        {
            string declared = description ? Requirements(meta, false, record.IsDescription && record.Error == null) : null;
            string saved = owner == null ? null : Requirements(info, true, model.Warning == null);
            string dlc = declared ?? saved;
            if (description && (saved == null || declared != saved))
            {
                bool incomplete = saved == null || saved == "Not confirmed" || declared == "Not confirmed" ||
                    declared.EndsWith(" · incomplete", StringComparison.Ordinal) || saved.EndsWith(" · incomplete", StringComparison.Ordinal);
                Add(desc, "DLC declaration", declared == "None" ? "No entries" : declared);
                Add(asset, "DLC declaration", saved == "None" ? "No entries" : saved);
                card.Notices.Add(incomplete ? "DLC requirements could not be fully checked." :
                    "DLC declarations differ. Check both sources in Properties.");
                dlc = incomplete ? "Not confirmed" : declared == "None" ? saved : saved == "None" ? declared : "Check both declarations";
            }
            Add(links, "Required DLC", dlc);
        }
        if (card.Data != null) AddModData(card, card.Data);
        else if (description && record.IsDescription && !record.Info.ContainsKey("userDataRef") && record.Value("linkIssue") == null)
            Add(links, "Mod data link", "No reference recorded");
        if (description && !Origin.Owner.Single)
        {
            foreach (var item in Origin.Targets.Where(x => x.Value))
                Add("Package links", "Related package", Caption(item.Key.Name.Split('/').Last()));
            var related = Origin.Owner.Files.Where(x => x.Targets.TryGetValue(Origin, out bool linked) && linked).Take(129).ToArray();
            foreach (var file in related.Take(128)) Add("Package links", "Related file", Caption(file.Name.Split('/').Last()));
            if (related.Length > 128) card.Notices.Add("Only the first 128 related files are shown.");
        }

        void Prefer(params string[] labels)
        {
            foreach (string label in labels)
            {
                if (card.Summary.Count == 6) break;
                var match = card.Rows.FirstOrDefault(x => x.Label == label);
                if (match.Value != null && !card.Summary.Any(x => x.Label == label))
                    card.Summary.Add((label, match.Value));
            }
        }
        if (directAI)
        {
            Prefer("PassengerCapacity", "Passenger capacity", "Construction Cost", "Maintenance Cost", "Monument Level",
                "Enable Zoning", "Traffic Lights", "Highway Rules", "Garbage Accumulation", "Electricity Consumption");
            Prefer(card.Rows.Where(x => x.Source == "AI" || x.Source == "External AI").Select(x => x.Label).ToArray());
            Prefer("AI", "AI library", "Library version", "Transport");
        }
        else if (building || expected == "BuildingInfo")
            Prefer(card.Kind == "Pillar" ? "Class" : sizeLabel, "Use color variations", "Flatten terrain", "Construction Cost", "Maintenance Cost",
                "Required DLC", "Class", "Placement", "AI");
        else if (road)
            Prefer("Elevation", "Half Width", "Lanes", "Enable Zoning", "Traffic Lights", "AI library", "Class", "AI");
        else if (vehicle)
            Prefer("Class", "Transport", "PassengerCapacity", "Passenger capacity", "Doors", "Trailer count", "Used by vehicle", "Max speed", "Vehicle type");
        else if (owner is "TreeInfo" or "PropInfo")
            Prefer("Class", "Min scale", "Max scale", "Use color variations", "Create ruining", "Always active", "Variations", "Availability");
        else Prefer("Class", "Gender", "Age phase", "Subculture", "Tiers", "Event Tiers", "Event", "Segment Flags", "Transport");
        if (card.Summary.Count < 3)
            Prefer("AI", "Template", "Service", "Required DLC", "Mod data keys", "Triangles");
        if (card.Summary.Count < 3) Prefer(card.Rows.Where(x => x.Label != "Author’s mod list" && x.Group != "Package links").Select(x => x.Label).ToArray());
        return card;
    }

    private void AddModData(AssetCard card, Resource selected)
    {
        Resource dataRecord = card.Data;
        if (!dataRecord.Info.ContainsKey("dictionary"))
        {
            card.Notices.Add("The mod data dictionary could not be confirmed.");
            return;
        }
        void Add(string label, string value)
        {
            if (value != null) card.Rows.Add(("Mod data", label, value, "Mod data"));
        }
        if (dataRecord.SourceCount > 0)
        {
            if (dataRecord.SourceCount == 1) Add("Linked asset", Caption(dataRecord.Prefab?.Value("name")) ?? "Description linked · asset unresolved");
            else Add("Linked descriptions", Number(dataRecord.SourceCount));
        }
        else card.Notices.Add("No link to an asset description was confirmed.");
        Add("Mod data keys", dataRecord.Value("keys"));
        Resource block = selected.Entry ?? selected;
        var blocks = Rows.Where(b => b.Index == dataRecord.Index && b.Entry == null && b.Info.ContainsKey("valueRange") &&
            (selected == dataRecord || b == (block.Entry ?? block))).Take(257).ToArray();
        foreach (var b in blocks.Take(256))
        {
            Add("Key", Caption(b.Value("sourceBlock") ?? b.Name));
            Add("Declared library", Caption(b.Library));
        }
        if (blocks.Length > 256) card.Notices.Add("Only the first 256 metadata keys are shown.");
    }

    private static void AddSettings(AssetCard card, Fields fields, string owner, bool network, bool brain, bool external = false)
    {
        if (owner == null) return;
        var options = new List<(string Group, string Label, string Value, int Order)>();
        bool sponsor = owner == "RaceTeamInfo" && (card.Kind == "Sponsor" || Get(fields, "m_sponsor", "System.Boolean") is 1);
        foreach (var pair in fields)
        {
            var (wire, value) = pair.Value;
            if (value == null) continue;
            int depth = 0;
            foreach (string type in Lineage(owner))
            {
                var (label, group, order) = Setting(type, pair.Key, wire);
                if (label == null) { depth++; continue; }
                if (sponsor && group == "Race Team") break;
                string result = Display(wire, value);
                if (result != null)
                {
                    if (network && order < 100) order += depth * 10;
                    options.Add((group, label, result, order));
                }
                break;
            }
        }
        string source = external ? "External AI" : brain ? "AI" : KindOf(owner);
        var sorted = network ? options.OrderBy(x => x.Order) : options.OrderBy(x => x.Group.Length == 0)
            .ThenBy(x => x.Group, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Order)
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase);
        foreach (var x in sorted)
            card.Rows.Add((external ? "Declared AI settings" : x.Group == "Properties" && network ? "Road Properties" :
                x.Group.Length == 0 ? source : x.Group, x.Label, x.Value, source));
    }
}
