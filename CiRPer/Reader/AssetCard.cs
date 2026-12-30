using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Property = (string Group, string Label, string Value, string Source);
using Fields = System.Collections.Generic.Dictionary<string, (string Wire, object Raw)>;
using ItemSpans = System.Collections.Generic.List<(string Kind, int Index, int Parent, int Start, int Size)>;

namespace CrpInspector;

internal sealed partial class Package
{
    internal sealed class AssetCard
    {
        internal string Title, Kind;
        internal Resource Model, Data, Info, AI;
        internal readonly List<Property> Rows = new();
        internal IEnumerable<Property> Report;
        internal readonly List<(string Label, string Value)> Summary = new();
        internal readonly List<(string Label, ItemSpans Items)> Collections = new();
        internal readonly List<string> Notices = new();
    }

    internal static string Caption(string name, bool reference = false)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        string s = Regex.Replace(name.Trim(), @"^\d{6,}\.|_Data$| - [a-fA-F0-9]{32}$", "");
        if (s.Length == 0 || s.StartsWith("m_", StringComparison.Ordinal) || s.StartsWith("Byte[] #", StringComparison.Ordinal) ||
            Regex.IsMatch(reference ? s.Replace(" #", " ") : s, @"(?:^|\s)(?:\d{7,}|[0-9a-fA-F]{32,}|[0-9a-fA-F-]{36}|System\..*|UnityEngine\..*|m_\w+|#\d+)(?:\s|$)")) return null;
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

    private static string Display(string wire, object value, bool full)
    {
        if (value is string text) return full || wire is "System.Single" or "UnityEngine.Vector3" ? text : Caption(text);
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
            "System.Int32" or "System.Byte" or "System.SByte" or "System.Int16" or "System.UInt16" => Number(n),
            "System.UInt32" => unchecked((uint)n).ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' '),
            "UnityEngine.Texture2D" => n > 0 ? "Included" : null,
            "UnityEngine.Color32" => $"Red {n & 255}, green {n >> 8 & 255}, blue {n >> 16 & 255}, alpha {n >> 24 & 255}",
            _ => Definition(wire, n)
        };
    }

    private static string Real(Reader value)
    {
        float f = value.F32();
        return float.IsNaN(f) || float.IsInfinity(f) ? null : f.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string Position(Reader value)
    {
        string x = Real(value), y = Real(value), z = Real(value);
        return x != null && y != null && z != null ? $"X {x}, Y {y}, Z {z}" : null;
    }

    private const int ItemLimit = 100000;

    // Retain offsets only for completed fields of the selection. Decode values on expansion.
    private void ReadCard(Resource record, Resource first, Fields fields, Resource second = null, Fields other = null,
        bool full = false, Dictionary<string, object> stopped = null)
    {
        if (record == null || !record.CanExport || record.Error != null || first == null && second == null) return;
        ItemSpans items = null;
        void Item(int offset, string kind, int index, int parent, int start, int size)
        {
            if (record.Offset + offset != first?.Offset && record.Offset + offset != second?.Offset) return;
            if (kind is not ("NetInfo+Lane[]" or "Lane prop" or "NetInfo+Segment[]" or "NetInfo+Node[]" or
                "ParadeGroupInfo+Vehicle" or "ParadeGroupInfo+Performer[]" or "ParadeGroupInfo+Prop[]" or
                "CitizenInfo[]" or "RaceEventAI+TierInfo[]" or "CitizenColors+ColorSet[]" or "Color")) return;
            items ??= new();
            var span = (kind, index, parent, record.Offset + start, size);
            if (items.Count <= ItemLimit) items.Add(span);
            // Keep the parent of the last retained child when the limit splits a group.
            if (parent < 0 && items.Count > ItemLimit && items[ItemLimit - 1].Parent == index)
                items[ItemLimit - 1] = span;
        }
        void Capture(int offset, string owner, int index, string key, string type, int start, int size, string literal)
        {
            var entries = items;
            items = null;
            if (key == null) return;
            var target = record.Offset + offset == first?.Offset ? fields :
                record.Offset + offset == second?.Offset ? other : null;
            if (target == null) return;
            if (target.ContainsKey(key)) { target[key] = default; return; }
            object raw = literal;
            if (literal == null)
            {
                var value = new Reader(data, record.Offset + start, size);
                bool metadata = owner.EndsWith("MetaData", StringComparison.Ordinal) && record.Type != 103;
                if (metadata && type == "System.Int64") raw = value.I64().ToString(CultureInfo.InvariantCulture);
                else if (metadata && type == "System.UInt64") raw = unchecked((ulong)value.I64()).ToString(CultureInfo.InvariantCulture);
                else if (type == "System.Single") raw = Real(value);
                else if (metadata && type is "UnityEngine.Color" or "UnityEngine.Vector4" or "UnityEngine.Vector2")
                {
                    var parts = Enumerable.Range(0, size / 4).Select(_ => Real(value)).ToArray();
                    if (parts.All(x => x != null)) raw = string.Join(", ", parts);
                }
                else if (type == "UnityEngine.Vector3") raw = Position(value);
                else if (type == "ParadeGroupInfo+Vehicle") raw = "Recorded";
                else if (full && type == "System.String[]") raw = value;
                else if (type == "System.String[]")
                {
                    int count = value.I32();
                    var names = new List<string>();
                    for (int i = 0; i < Math.Min(count, 16); i++)
                        if (Caption(value.Str(4096)) is string name) names.Add(Reader.Clip(name, 100));
                    raw = count == 0 && (key == "steamTags" || key.StartsWith("m_", StringComparison.Ordinal)) ? "None" :
                        names.Count == 0 ? null : string.Join(", ", names) + (count > 16 ? " …" : "");
                }
                else if (type is "System.Boolean" or "System.Byte") raw = (int)value.U8();
                else if (type == "System.SByte") raw = (int)unchecked((sbyte)value.U8());
                else if (type == "System.Int16") raw = (int)unchecked((short)value.U16());
                else if (type == "System.UInt16") raw = (int)value.U16();
                else if (size == 4 || type.EndsWith("[]", StringComparison.Ordinal) || type == "UnityEngine.Texture2D")
                    raw = value.I32();
            }
            if (entries != null && key is ("m_lanes" or "m_nodes" or "m_segments" or "m_vehicle" or
                "m_performers" or "m_variations" or "m_colorSets" or "m_tiers")) raw = (raw, entries);
            target[key] = (type, raw);
        }
        Native.Inspect(new Reader(data, record.Offset, record.Size), Version, (_, _, _, _, _) => { },
            out _, out _, Capture, Item, capture: stopped == null ? null : (first.Offset - record.Offset, stopped));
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
        "BuildingInfoBase" => "Building model", "VehicleInfoBase" => "Vehicle model",
        "ViewpointMarkerConfig" => "Viewpoint Marker", "CitizenColors" => "Citizen colors",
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

    // Native has validated the complete field. Read each string only as the report consumes it.
    private static IEnumerable<Property> Strings(Reader reader, string group, string label, string source)
    {
        int count = reader.Count();
        if (count == 0) yield return (group, label, null, source);
        for (int i = 0; i < count; i++)
            yield return (group, label, reader.Str(4096), source);
    }

    private static void MetadataRows(AssetCard card, Resource row, Fields fields)
    {
        const string group = "Recorded settings";
        if (row.Warning != null) card.Notices.Add("Only complete metadata fields are shown.");
        if (fields.Values.Any(f => f.Wire == null)) card.Notices.Add("Repeated fields are omitted from Properties.");
        bool worldMetadata = row.Type is 100 or 101;
        if (worldMetadata)
        {
            string assets = Get(fields, "assets", "ModInfo[]") is int count ? Number(count) + (count == 1 ? " entry" : " entries") :
                fields.ContainsKey("assets") ? "Unconfirmed field" : row.Warning != null ? "Incomplete read" : "Not recorded";
            card.Rows.Add((group, "Recorded assets (metadata)", assets, group));
        }
        foreach (var pair in fields)
        {
            var (wire, value) = pair.Value;
            if (value == null || pair.Key == "mods" && row.ModFields != null || worldMetadata && pair.Key == "assets") continue;
            string label = Words(pair.Key.StartsWith("m_", StringComparison.Ordinal) ? pair.Key.Substring(2) : pair.Key).Trim();
            if (label.Length == 0) continue;
            label = char.ToUpperInvariant(label[0]) + label.Substring(1);
            if (value is Reader list)
            {
                card.Report = card.Report.Concat(Strings(list, group, label, group));
                continue;
            }
            string shown = wire == "ColossalFramework.Packaging.Package+Asset" && card.Report == null ?
                (value is "" ? "Not assigned" : "Reference recorded") :
                value is "" ? "Empty" : value is string s && wire != "System.String" ? s : Display(wire, value, card.Report != null);
            if (shown != null) card.Rows.Add((group, label, shown, group));
        }
        if (card.Rows.Count == 0 && card.Report == null) card.Notices.Add("No supported settings could be read from this metadata.");
    }

    private IEnumerable<Resource> VehicleCandidates(int? exclude = null) => Rows.Where(x =>
        x.Kind == "COMPONENT" && x.Name == "VehicleInfo" && x.Index != exclude &&
        !x.Info.ContainsKey("assetLinksPartial") && x.Info.ContainsKey("assetLinks"));

    internal AssetCard PropertiesOf(Resource row, Func<string, IEnumerable<Resource>> vehicles = null)
    {
        var card = new AssetCard();
        bool full = vehicles != null;
        string Name(string value) => full ? value : Caption(value);
        if (full) card.Report = card.Rows;
        if (row.Index is not int id) return card;
        Resource record = Records[id];
        bool interrupted = row.Kind == "UNRESOLVED" && row.Layer == "object" && record.Info.ContainsKey("fieldStart");
        bool component = row.Kind == "COMPONENT" || interrupted;
        bool directAI = component && row.Name.EndsWith("AI", StringComparison.Ordinal);
        string root = record.Value("root");
        if (row == record && row.Type != 103 && TypeName(row.Type).EndsWith("MetaData", StringComparison.Ordinal))
        {
            card.Kind = Words(TypeName(row.Type).Replace("MetaData", ""));
            card.Title = Name(record.Value("name")) ?? Name(record.Name);
            if (root != TypeName(row.Type) || !record.CanExport || record.Error != null || record.Info.ContainsKey("linkIssue"))
            {
                card.Notices.Add("Metadata could not be verified. Properties are unavailable.");
                return card;
            }
            var values = new Fields();
            ReadCard(record, record, values, full: full);
            MetadataRows(card, record, values);
            if (row == world?.Root)
            {
                card.Kind = world.Card.Kind;
                card.Title = world.Card.Title;
                card.Summary.AddRange(world.Card.Summary);
                card.Notices.AddRange(world.Card.Notices.Except(card.Notices).ToArray());
            }
            else card.Summary.AddRange(card.Rows.Take(5).Select(x => (x.Label, x.Value)));
            return card;
        }
        if (row == record && row.Type == 104) card.Notices.Add("Color correction settings are unavailable for this layout.");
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
        bool colors = record.Type == 1 && root == "CitizenColors";
        if (!description && !generated && !colors && root != "UnityEngine.GameObject") return card;

        var meta = new Fields();
        var info = new Fields();
        var ai = new Fields();
        if (description)
        {
            ReadCard(record, record, meta, full: full);
            card.Title = Name(Get(meta, "name", "System.String") as string);
            if (Get(meta, "type", "CustomAssetMetaData+Type") is int && !record.Info.ContainsKey("resourceReferencesPartial") &&
                record.Info.TryGetValue("assetType", out var tag) && tag is string kind)
                card.Kind = kind;
            if (record.Value("target") is string target)
                card.Data = Records.FirstOrDefault(x => x.SourceCount > 0 && x.Value("stored") == record.Value("userDataRef") && "#" + x.Index == target);
        }
        card.Title ??= Name(record.Value("name")) ?? Name(record.Name);
        string expected = InfoType(card.Kind);
        Resource model = description ? (expected != null || card.Kind == "Unknown" ? record.Prefab : null) : record;
        Resource marker = null;
        var stopped = full && interrupted && row.Name is ("BuildingInfo" or "VehicleInfo")
            ? new Dictionary<string, object>() : null;
        if (model != null && model.CanExport && model.Error == null)
        {
            var parts = Rows.Where(x => x.Index == model.Index && x.Kind == "COMPONENT").ToArray();
            var bodies = parts.Where(x => x.Name != "ViewpointMarkerConfig" && KindOf(x.Name) != null).ToArray();
            if (bodies.Length > 1)
                bodies = bodies.Where(x => x.Name is not ("BuildingInfoBase" or "VehicleInfoBase")).ToArray();
            if (bodies.Length == 1 && card.Kind == "PropVariation" && bodies[0].Name == "TreeInfo")
            {
                card.Kind = "Tree variation";
                expected = "TreeInfo";
            }
            if (card.Kind == "Unknown" && bodies.Length == 1 && bodies[0].Name is ("EventInfo" or "TransportInfo" or
                "ParadePropInfo" or "InvestmentInfo" or "DisasterInfo" or "RadioContentInfo" or "RadioChannelInfo"))
            {
                expected = bodies[0].Name;
                card.Kind = KindOf(expected);
            }
            if (generated || colors) card.Info = model;
            else if (component && !directAI) card.Info = row;
            else if (bodies.Length == 1 && (!description || bodies[0].Name == expected)) card.Info = bodies[0];
            var brains = parts.Where(x => x.Name.EndsWith("AI", StringComparison.Ordinal)).Take(2).ToArray();
            if (directAI)
            {
                card.AI = row;
                if (brains.Length > 1) card.Info = null;
            }
            else if (bodies.Length == 1 && bodies[0] == card.Info && model.Warning == null &&
                card.Info.Name is not ("BuildingInfoBase" or "VehicleInfoBase" or "BuildingInfoSub" or "VehicleInfoSub"))
            {
                if (brains.Length == 1) card.AI = brains[0];
                var markers = parts.Where(x => x.Name == "ViewpointMarkerConfig").Take(2).ToArray();
                if (markers.Length == 1) marker = markers[0];
            }

            if (card.Info != null || card.AI != null) card.Model = model;
            ReadCard(model, card.Info, info, card.AI, ai, full, stopped);
        }
        string owner = generated || colors ? root : card.Info?.Name;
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
        if (description && (card.Kind == "RaceEvent" && !Is("RaceEventAI") || card.Kind == "Event" && Is("RaceEventAI") ||
            card.Kind is "Sponsor" or "RaceTeam" && Get(info, "m_sponsor", "System.Boolean") is int sponsor &&
            (sponsor != 0) != (card.Kind == "Sponsor")))
        {
            card.Model = card.Info = card.AI = null;
            owner = null;
            marker = null;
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
        if (full && meta.Values.Concat(info.Values).Concat(ai.Values).Any(field => field.Wire == null))
            card.Notices.Add("Repeated fields were excluded.");
        if (interrupted) card.Notices.Add(full ? record.Warning : "Reading stopped. Only completed fields are shown.");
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
        string Value(Fields fields, string key, string type) => Display(type, Get(fields, key, type), full);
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
                    Add("Trailers", "Trailer asset", Name(trailers[0]));
                    if (Is("TrainAI")) Add("Trailers", "Last trailer", Name(trailers[count - 1]));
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
        if (marker != null && !intersection && owner is ("BuildingInfo" or "VehicleInfo" or "TreeInfo" or
            "PropInfo" or "CitizenInfo" or "RaceTeamInfo" or "ParadeGroupInfo" or "EventInfo"))
        {
            var view = new Fields();
            ReadCard(model, marker, view);
            AddSettings(card, view, marker.Name, false, false);
        }
        if (building || road || vehicle || owner is "CitizenInfo" or "PropInfo" or "TransportInfo")
            Add(asset, "Class", Own("m_class", "ItemClass"));
        Add(asset, "AI", role);
        if (external && card.AI != null)
        {
            Add(links, "AI library", Name(card.AI.Value("aiAssembly")));
            Add(links, "Library version", card.AI.Value("aiVersion"));
        }
        bool prefab = owner != null && !generated && !colors && owner != "ViewpointMarkerConfig";
        if (prefab)
        {
            Add(asset, "Game category", Words(Own("m_UICategory", "System.String")));
            string editor = Own("m_UIEditorCategory", "System.String");
            Add(asset, "Editor category", editor == "SameAsGame" ? "Same as game" : Words(editor));
        }
        if (building || road || vehicle || owner is "CitizenInfo" or "PropInfo" or "TreeInfo" or "TransportInfo" or "DisasterInfo")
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
        if (owner == "RadioContentInfo")
        {
            Add(asset, "Content", Own("m_contentType", "RadioContentInfo+ContentType"));
            Add(asset, "Display name", Own("m_displayName", "System.String"));
            Add(asset, "Length in seconds", Own("m_lengthSeconds", "System.Int32"));
            Add(asset, "Volume", Own("m_volume", "System.Single"));
        }
        if (owner == "InvestmentInfo") Add(asset, "Investment", Own("m_name", "System.String"));
        if (owner == "DisasterInfo")
        {
            Add(asset, "Random probability", Own("m_randomProbability", "System.Int32"));
            Add(asset, "Cooldown in frames", Own("m_cooldownFrames", "System.Int32"));
        }
        if (owner is "RadioChannelInfo" or "ParadePropInfo")
        {
            bool radio = owner == "RadioChannelInfo";
            if (!radio) Add(asset, "Instrument index", Own("m_instrumentIndex", "System.Int32"));
            string count = radio ? Own("m_stateChain", "RadioChannelInfo+State[]") : Own("m_props", "ParadePropInfo+Prop[]");
            if (count != null) Add(asset, radio ? "Channel states" : "Props", count == "0" ? count : count + " · count only");
        }
        if (owner == "TransportInfo")
        {
            Add(asset, "Transport", Own("m_transportType", "TransportInfo+TransportType"));
            Add(asset, "Ticket price", Own("m_ticketPrice", "System.Int32"));
        }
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
        if (building || vehicle || owner == "BuildingInfoSub")
            Add(asset, "Sub-meshes", Own("m_subMeshes", vehicle ? "VehicleInfo+MeshInfo[]" : "BuildingInfo+MeshInfo[]"));
        bool structure = building || owner is "BuildingInfoBase" or "BuildingInfoSub";
        if (structure)
        {
            Add(asset, "Disable snow", Own("m_disableSnow", "System.Boolean"));
            Add(asset, "Different LOD shader expected", Own("m_lodHasDifferentShader", "System.Boolean"));
        }
        Fields dimensions = generated ? info : null;
        if (structure || vehicle || owner is "VehicleInfoBase" or "VehicleInfoSub")
        {
            string gen = structure ? "BuildingInfoGen" : "VehicleInfoGen";
            if (Get(info, "m_generatedInfo", gen) is string sum)
            {
                var target = LinkedObject(card.Info, gen, sum);
                Add(asset, "Generated model data", LinkStatus(sum, target));
                if (target != null) ReadCard(target, target, dimensions = new Fields());
            }
            if (Get(info, "m_lodObject", "UnityEngine.GameObject") is string lod)
                Add(asset, "LOD model", LinkStatus(lod, LinkedObject(card.Info, "UnityEngine.GameObject", lod)));
        }
        if (dimensions != null)
        {
            const string group = "Model dimensions";
            Add(group, "Size", Value(dimensions, "m_size", "UnityEngine.Vector3"));
            if (owner is "PropInfoGen" or "TreeInfoGen")
                Add(group, "Centre", Value(dimensions, "m_center", "UnityEngine.Vector3"));
            if (generated ? owner == "VehicleInfoGen" : !structure)
            {
                Add(group, "Wheelbase", Value(dimensions, "m_wheelBase", "System.Single"));
                Add(group, "Wheel gauge", Value(dimensions, "m_wheelGauge", "System.Single"));
                Add(group, "Tyres", Value(dimensions, "m_tyres", "UnityEngine.Vector4[]"));
            }
        }
        if (description)
        {
            foreach (var entry in meta)
                if (entry.Value.Wire is "System.SByte" or "System.Int16" or "System.UInt16")
                    Add(desc, Words(entry.Key), Display(entry.Value.Wire, entry.Value.Raw, full));
            if (Get(meta, "type", "CustomAssetMetaData+Type") is int && record.Info.TryGetValue("assetType", out var savedType))
                Add(desc, "Asset type", savedType is string savedName && CompleteReferences(record) ? Words(savedName) : "Unconfirmed type");
            if (Get(meta, "timeStamp", "System.DateTime") is string savedAt)
                Add(desc, "Saved", DateTimeOffset.TryParseExact(savedAt, "yyyy-MM-dd'T'HH:mm:ss.fffffffzzz",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)
                    ? stamp.ToString("dd MMM yyyy, HH:mm:ss zzz", CultureInfo.InvariantCulture) : "Unrecognized date");
            if (Get(meta, "templateName", "System.String") is string template)
                Add(desc, "Template", template.Length == 0 ? "Empty" : Name(template) ?? "See stored name");
            Add(desc, "Service", Described("service", "ItemClass+Service"));
            Add(desc, "Sub-service", Described("subService", "ItemClass+SubService"));
            if (Get(meta, "level", "ItemClass+Level") is int level && level is >= 0 and <= 4)
                Add(desc, "Level", new[] { "Level 1", "Level 2", "Level 3", "Level 4", "Level 5" }[level]);
            if (card.Kind is "Vehicle" or "Trailer") Add(desc, "Vehicle type", Described("vehicleType", "VehicleInfo+VehicleType"));
            if (full && Get(meta, "steamTags", "System.String[]") is Reader tags)
                card.Report = card.Report.Concat(Strings(tags, desc, "Tags", desc));
            else Add(desc, "Tags", Described("steamTags", "System.String[]"));
            void Link(string key, string title)
            {
                if (!meta.TryGetValue(key, out var field)) return;
                Add("Asset references", title, field.Wire == "ColossalFramework.Packaging.Package+Asset" && field.Raw is string sum
                    ? AssetReference(record, key, sum) : Version < 3 ? "Legacy reference" : "Repeated or invalid link");
            }
            Link("imageRef", "Asset image");
            Link("steamPreviewRef", "Workshop preview");
            Link("assetRef", "Asset object");
            Link("userDataRef", "User data");
            const string stats = "Recorded model statistics";
            Add(stats, "Triangles", Described("triangles", "System.Int32"));
            Add(stats, "Texture width (px)", Described("textureWidth", "System.Int32"));
            Add(stats, "Texture height (px)", Described("textureHeight", "System.Int32"));
            Add(stats, "LOD triangles", Described("lodTriangles", "System.Int32"));
            Add(stats, "LOD texture width (px)", Described("lodTextureWidth", "System.Int32"));
            Add(stats, "LOD texture height (px)", Described("lodTextureHeight", "System.Int32"));
        }
        if (road && elevations.TryGetValue(model, out string elevation) && elevation != null)
        {
            Add(asset, "Elevation", elevation == "Ground" ? "Basic" : elevation);
            foreach (var other in elevations.Where(x => x.Value != null && x.Key != model))
                if (elevation == "Ground" || other.Value == "Ground")
                    Add(links, other.Value == "Ground" ? "Basic" : other.Value, Name(ObjectName(other.Key)));
        }
        var references = stopped ?? card.Info?.Info;
        bool partialLinks = stopped != null || references?.ContainsKey("assetLinksPartial") == true;
        if (full && partialLinks)
            card.Notices.Add("Asset links incomplete. Stored names from limited or inconsistent lists do not confirm a link.");
        if (references != null && (full || !partialLinks) && references.TryGetValue("assetLinks", out var linksFound))
        {
            var entries = (List<string[]>)linksFound;
            IEnumerable<Property> Links()
            {
                int paths = Get(info, "m_paths", "BuildingInfo+PathInfo[]") as int? ?? 0;
                int trailers = Get(info, "m_trailers", "VehicleInfo+VehicleTrailer[]") as int? ?? 0;
                string group = partialLinks ? "Recorded names (links unconfirmed)" : links;
                int limit = full ? entries.Count : Math.Min(entries.Count, 256);
                for (int i = 0; i < limit; i++)
                {
                    var link = entries[i];
                    if (link[0] == "path" && paths-- > 0) yield return (group, "Path", link[2], group);
                    if (link[0] == "trailer" && trailers-- > 0) yield return (group, "Trailer", link[1], group);
                }
            }
            if (full) card.Report = card.Report.Concat(Links());
            else
            {
                foreach (var link in Links()) Add(links, link.Label, Caption(link.Value));
                if (entries.Count > 256) card.Notices.Add("Only the first 256 links are shown.");
            }
        }
        if (vehicle && Get(info, "m_placementStyle", "ItemClass+Placement") is 2 &&
            recordsByName[model.Name].Count() == 1 && model.Name == model.Value("name") && model.Warning == null)
        {
            if (full)
                card.Report = card.Report.Concat(vehicles(model.Name).Where(p => p != model)
                    .Select(p => (links, "Used by vehicle", ObjectName(p), links)));
            else foreach (var vehiclePart in VehicleCandidates(model.Index).Take(256))
            {
                var parent = Records[vehiclePart.Index.Value];
                if (Valid(parent, 1) && parent.Warning == null && ((List<string[]>)vehiclePart.Info["assetLinks"])
                    .Any(link => link[0] == "trailer" && link[1] == model.Name))
                    Add(links, "Used by vehicle", Caption(ObjectName(parent)));
            }
        }
        if (description || prefab)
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
            const string packages = "Package links";
            foreach (var item in Origin.Targets.Where(x => x.Value))
                Add(packages, "Related package", full ? item.Key.Name : Caption(item.Key.Name.Split('/').Last()));
            var related = Origin.Owner.Files.Where(x => x.Targets.TryGetValue(Origin, out bool linked) && linked);
            if (full)
            {
                card.Report = card.Report.Concat(related.Select(file => (packages, "Related file", file.Name, packages)));
                if (Origin.Owner.Incomplete || Origin.Owner.Files.Any(file => file.Ambiguous))
                    card.Notices.Add("Package links may be incomplete. Only confirmed links are listed.");
            }
            else
            {
                var files = related.Take(129).ToArray();
                foreach (var file in files.Take(128)) Add(packages, "Related file", Caption(file.Name.Split('/').Last()));
                if (files.Length > 128) card.Notices.Add("Only the first 128 related files are shown.");
            }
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
        if (card.Summary.Count < 3) Prefer(card.Rows.Where(x => x.Group is not ("Asset references" or "Recorded model statistics" or "Package links")).Select(x => x.Label).ToArray());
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
            if (dataRecord.SourceCount == 1)
            {
                string name = dataRecord.Prefab?.Value("name");
                Add("Linked asset", (card.Report == null ? Caption(name) : dataRecord.Prefab?.CanExport == true ? name : null)
                    ?? "Description linked · asset unresolved");
            }
            else Add("Linked descriptions", Number(dataRecord.SourceCount));
        }
        else card.Notices.Add("No link to an asset description was confirmed.");
        Add("Mod data keys", dataRecord.Value("keys"));
        Resource block = selected.Entry ?? selected;
        var blocks = Rows.Where(b => b.Index == dataRecord.Index && b.Entry == null && b.Info.ContainsKey("valueRange") &&
            (selected == dataRecord || b == (block.Entry ?? block)));
        if (card.Report != null)
        {
            // Only indexed declarations, never the contents of the value ranges.
            if (dataRecord.Protected) card.Notices.Add("Protected mod data. Only indexed declarations are listed.");
            IEnumerable<Property> Keys()
            {
                foreach (var b in blocks)
                {
                    yield return ("Mod data", "Key", b.Value("sourceBlock") ?? b.Name, "Mod data");
                    yield return ("Mod data", "Declared library", b.Library, "Mod data");
                }
            }
            card.Report = card.Report.Concat(Keys());
            return;
        }
        var shown = blocks.Take(257).ToArray();
        foreach (var b in shown.Take(256))
        {
            Add("Key", Caption(b.Value("sourceBlock") ?? b.Name));
            Add("Declared library", Caption(b.Library));
        }
        if (shown.Length > 256) card.Notices.Add("Only the first 256 metadata keys are shown.");
    }

    internal void DescribeItems(AssetCard card, Func<string, bool> expand, Action<string, int, int> show)
    {
        foreach (var (label, items) in card.Collections)
        {
            if (!expand(label)) continue;
            // Native finishes the children before reporting their enclosing element.
            int first = 0;
            bool page = true;
            int total = items.Count > 128 ? items.Count(x => x.Parent < 0) : items.Count;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item.Parent >= 0) continue;
                if (total > 128 && item.Index % 128 == 0)
                    page = expand($"{label} {item.Index}–{Math.Min(item.Index + 127, total - 1)}");
                if (!page) { first = i + 1; continue; }
                string heading = item.Kind switch
                {
                    "NetInfo+Lane[]" => "Lane", "NetInfo+Segment[]" => "Segment", "NetInfo+Node[]" => "Node",
                    "CitizenColors+ColorSet[]" => "Color set", "RaceEventAI+TierInfo[]" => "Tier",
                    "ParadeGroupInfo+Performer[]" => "Performer", "CitizenInfo[]" => "Variation",
                    _ => "Vehicle"
                };
                string title = heading + " " + item.Index;
                if (heading == "Vehicle" || expand(title))
                {
                    show(item.Kind, item.Start, item.Size);
                    bool children = true;
                    for (int j = first; j < i; j++)
                    {
                        if (i - first > 128 && (j - first) % 128 == 0)
                            children = expand($"{title} · entries {j - first}–{Math.Min(j + 127, i - 1) - first}");
                        if (!children) continue;
                        var child = items[j];
                        string part = child.Kind switch
                        {
                            "ParadeGroupInfo+Performer[]" => "Performer", "Color" => "Color", _ => "Prop"
                        };
                        if (expand((heading == "Vehicle" ? heading : title) + " · " + part + " " + child.Index))
                            show(child.Kind, child.Start, child.Size);
                    }
                }
                first = i + 1;
            }
        }
    }

    internal void DescribeItem(string kind, int start, int size, Action<string, string> line, bool full = false)
    {
        var r = new Reader(data, start, size);
        void Float(string label) => line(label, Real(r) ?? "Invalid number");
        void Flag(string label, string type) => line(label, Definition(type, r.I32()) ?? "Unrecognized setting");
        void Toggle(string label) => line(label, r.U8() switch { 0 => "No", 1 => "Yes", _ => "Invalid setting" });
        void Pair(string prefix, string type, string suffix = "")
        {
            Flag(prefix + "Required" + suffix, type);
            Flag(prefix + "Forbidden" + suffix, type);
        }
        void Text(string label, string type = null)
        {
            string name = r.Str(4096);
            if (full && type == null) { line(label, name); return; }
            if (name.Length == 0) { line(label, type == null ? "Empty" : "Not assigned"); return; }
            string text = full ? name : Caption(name, type != null);
            if (type != null)
            {
                bool local = LocalPrefab(name, type) != null;
                text = text == null ? "Unresolved reference" : text + (local ? " · local" : " · not resolved locally");
            }
            line(label, text ?? "Name unavailable");
        }
        void Tags(string label)
        {
            int count = r.Count();
            if (count == 0) line(label, "None");
            for (int i = 0; i < count; i++)
                if (full || i < 256) Text(label + " " + i);
                else r.Str(4096);
            if (!full && count > 256) line(label, $"Showing 256 of {count}");
        }

        switch (kind)
        {
            case "NetInfo+Lane[]":
                Float("Position");
                Float("Width");
                Float("Vertical Offset");
                Float("Stop Offset");
                Float("Speed Limit");
                Flag("Direction", "NetInfo+Direction");
                Flag("Lane Type", "NetInfo+LaneType");
                Flag("Vehicle Type", "VehicleInfo+VehicleType");
                Flag("Stop Type", "VehicleInfo+VehicleType");
                line("Props", Number(r.I32()));
                r.Skip(r.Remaining - (Version >= 9 ? 12 : 4));
                Toggle("Allow Connect");
                Toggle("Use Terrain Height");
                Toggle("Center Platform");
                Toggle("Elevated");
                if (Version >= 9)
                {
                    Flag("Vehicle Category Part 1", "VehicleInfo+VehicleCategoryPart1");
                    Flag("Vehicle Category Part 2", "VehicleInfo+VehicleCategoryPart2");
                }
                break;
            case "Lane prop":
                Pair("Flags ", "NetLane+Flags");
                Pair("Start Flags ", "NetNode+Flags");
                Pair("End Flags ", "NetNode+Flags");
                Flag("Color Mode", "NetLaneProps+ColorMode");
                Text("Prop", "PropInfo");
                Text("Tree", "TreeInfo");
                line("Position", Position(r) ?? "Invalid position");
                Float("Angle");
                Float("Segment Offset");
                Float("Repeat Distance");
                Float("Min Length");
                Float("Corner Angle");
                line("Probability", Number(r.I32()));
                if (Version >= 8) Toggle("Upgradable");
                if (Version >= 9)
                {
                    Pair("Start Flags ", "NetNode+Flags2", " 2");
                    Pair("End Flags ", "NetNode+Flags2", " 2");
                }
                break;
            case "NetInfo+Segment[]":
            case "NetInfo+Node[]":
                for (int i = 0; i < 4; i++) r.Str(4096);
                if (kind == "NetInfo+Segment[]")
                {
                    Pair("Forward ", "NetSegment+Flags");
                    Pair("Backward ", "NetSegment+Flags");
                    if (Version >= 11)
                    {
                        Pair("Forward ", "NetSegment+Flags2", " 2");
                        Pair("Backward ", "NetSegment+Flags2", " 2");
                    }
                    r.Skip(1);
                    Toggle("Disable Bend Nodes");
                    break;
                }
                Pair("Flags ", "NetNode+Flags");
                Flag("Connect Group", "NetInfo+ConnectGroup");
                Toggle("Direct Connect");
                r.Skip(1);
                if (Version >= 9)
                {
                    Pair("Flags ", "NetNode+Flags2", " 2");
                    Tags("Tags Required");
                    Tags("Tags Forbidden");
                    Toggle("Forbid Any Tags");
                    line("Min Segments with same Tags", Number(r.U8()));
                    line("Max Segments with same Tags", Number(r.U8()));
                    line("Min Segments with diff. Tags", Number(r.U8()));
                    line("Max Segments with diff. Tags", Number(r.U8()));
                }
                break;
            case "CitizenInfo[]": Text("Citizen", "CitizenInfo"); break;
            case "CitizenColors+ColorSet[]":
                Text("Name");
                line("Colors", Number(r.I32()));
                break;
            case "Color":
                Float("Red");
                Float("Green");
                Float("Blue");
                Float("Alpha");
                break;
            case "RaceEventAI+TierInfo[]":
                line("Max Participants", Number(r.I32()));
                line("Event Cost", Number(r.I32()));
                break;
            case "ParadeGroupInfo+Vehicle":
            case "ParadeGroupInfo+Performer[]":
            case "ParadeGroupInfo+Prop[]":
                if (kind == "ParadeGroupInfo+Vehicle") Text("Vehicle", "VehicleInfo");
                else if (kind == "ParadeGroupInfo+Performer[]") Text("Citizen", "CitizenInfo");
                else Text("Prop", "PropInfo");
                line("Position", Position(r) ?? "Invalid position");
                Float("Angle");
                if (kind == "ParadeGroupInfo+Performer[]") Text("Prop Name");
                if (kind == "ParadeGroupInfo+Vehicle")
                {
                    int count = r.Count();
                    line("Performers", Number(count));
                    for (int i = 0; i < count; i++) { r.Str(4096); r.Skip(16); r.Str(4096); }
                    line("Props", Number(r.I32()));
                }
                break;
        }
    }

    private Resource LinkedObject(Resource source, string type, string sum)
    {
        if (Version < 3 || sum.Length != 32 || source?.Kind != "COMPONENT") return null;
        var matches = recordsBySum[sum];
        if (matches.Count() != 1) return null;
        var target = matches.First();
        return target.Index != source.Index && target.Type == 1 && target.CanExport && target.Error == null && target.Warning == null &&
            target.Value("stored") == sum && target.Value("root") == type && recordsByName[target.Name].Count() == 1
            ? target : null;
    }

    private static string LinkStatus(string sum, Resource target) =>
        sum.Length == 0 ? "Not assigned" : target == null ? "Unresolved reference" : "Linked";

    private void AddSettings(AssetCard card, Fields fields, string owner, bool network, bool brain, bool external = false)
    {
        if (owner == null) return;
        string source = external ? "External AI" : brain ? "AI" : KindOf(owner);
        string Group(string group) => external ? "Declared AI settings" : group == "Properties" && network ? "Road Properties" :
            group.Length == 0 ? source : group;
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
                if (value is Reader strings)
                {
                    card.Report = card.Report.Concat(Strings(strings, Group(group), label, source));
                    break;
                }
                if (value is ValueTuple<object, ItemSpans> collection)
                {
                    if (collection.Item2.Count > ItemLimit)
                    {
                        collection.Item2.RemoveAt(ItemLimit);
                        card.Notices.Add(label + " · list incomplete. Showing only complete entries within the limit.");
                    }
                    card.Collections.Add((label, collection.Item2));
                    value = collection.Item1;
                }
                string result;
                if ((wire is "CitizenColors" or "MilestoneInfo") && value is string sum)
                {
                    var target = LinkedObject(brain ? card.AI : card.Info, wire, sum);
                    result = LinkStatus(sum, target);
                    if (target != null && wire == "CitizenColors")
                    {
                        var sets = new Fields();
                        ReadCard(target, target, sets);
                        AddSettings(card, sets, wire, false, false);
                    }
                }
                else result = value is "" ? (wire == "System.String" ? "Empty" : "Not assigned") : Display(wire, value, card.Report != null);
                if (result != null)
                {
                    if (network && order < 100) order += depth * 10;
                    options.Add((group, label, result, order));
                }
                break;
            }
        }
        var sorted = network ? options.OrderBy(x => x.Order) : options.OrderBy(x => x.Group.Length == 0)
            .ThenBy(x => x.Group, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Order)
            .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase);
        foreach (var x in sorted)
            card.Rows.Add((Group(x.Group), x.Label, x.Value, source));
    }
}
