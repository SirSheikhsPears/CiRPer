using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Text;
using Fields = System.Collections.Generic.Dictionary<string, (string Wire, object Raw)>;

namespace CrpInspector;

internal sealed partial class Package
{
    internal sealed class World
    {
        internal readonly AssetCard Card = new();
        internal Resource Root, Source, SteamPreview, Thumbnail;
        internal string HeaderError;
        internal ModList[] ModFields;
        internal ModList Mods => SingleMod(ModFields);
        internal List<(string Category, string Reason)> Problems;
        internal int Version;
        internal Dictionary<string, (int Start, int Size)> Sections;
        internal Dictionary<string, byte[]> Files = new();
        internal IEnumerable<string> Available => Lists.Concat(Layers).Where(Files.ContainsKey);
        internal Dictionary<string, string> Errors = new();
        internal readonly HashSet<string> Included = new();
        internal ILookup<string, string> Used;
        internal List<string> Missing;
        internal int Names, Ids;
        internal bool Read;

        internal World Copy()
        {
            var next = (World)MemberwiseClone();
            next.Files = new(Files);
            next.Errors = new(Errors);
            return next;
        }
    }

    internal World world;
    internal static readonly string[] Lists = { "Mods.txt", "Assets.txt", "Mods & Assets.txt" };

    internal sealed class ModList
    {
        internal readonly List<(string Name, string RawId, string Id)> Entries = new();
        internal string[] Ids = Array.Empty<string>();
        internal int Field, Start, Size;
        internal string Issue;
        internal string Key => "mods:" + Field;
        internal byte[] Txt;
        internal int? Count;
        internal string Summary => $"{Ids.Length} unique Workshop IDs · {Entries.Count - Ids.Length} skipped (missing or repeated ID)" +
            (Count == Entries.Count ? "" : $" · Partial read, {Count - Entries.Count} unread");
    }

    private static string WorkshopId(ulong id) =>
        id is 0 or ulong.MaxValue ? null : id.ToString(CultureInfo.InvariantCulture);

    private static string WorkshopId(string name, out int dot)
    {
        dot = name.IndexOf('.');
        return dot > 0 && dot < name.Length - 1 &&
            ulong.TryParse(name.Substring(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out ulong value)
            ? WorkshopId(value) : null;
    }

    private static byte[] Skyve(IEnumerable<string> ids) =>
        Encoding.ASCII.GetBytes(string.Concat(ids.Select(id => id + "\r\n")));

    internal static ModList SingleMod(ModList[] lists) =>
        lists?.Length == 1 && lists[0].Count.HasValue ? lists[0] : null;

    internal ModList[] ModsOf(Resource row)
    {
        if (world != null && row == world.Root) return world.ModFields;
        if (row.ModFields == null || !row.CanExport || row.Error != null ||
            row.Type is not (100 or 101 or 103) || row.Value("root") != TypeName(row.Type)) return Array.Empty<ModList>();
        int budget = 16 * 1024 * 1024, left = 100000;
        var lists = new List<ModList>();
        foreach (var (field, start, size) in row.ModFields)
        {
            var list = new ModList { Field = field, Start = start, Size = size };
            lists.Add(list);
            if (size < 4 || start < 0 || start > row.Size - size)
            { list.Issue = "Unsupported list type or unconfirmed range."; continue; }
            if (budget < 4) { list.Issue = "Recorded mods byte limit."; continue; }
            var r = new Reader(data, row.Offset + start, Math.Min(size, budget));
            budget -= r.Length;
            try
            {
                int count = r.Count(0);
                list.Count = count;
                for (int i = 0; i < count; i++)
                {
                    if (left == 0) { list.Issue = "Recorded mods entry limit."; break; }
                    string name = r.Str(4096);
                    ulong raw = unchecked((ulong)r.I64());
                    string id = WorkshopId(raw);
                    list.Entries.Add((name, id ?? raw.ToString(CultureInfo.InvariantCulture), id));
                    left--;
                }
            }
            catch (InvalidDataException e)
            { list.Issue = r.Length < size ? "Recorded mods byte limit." : row.Warning ?? e.Message; }
            list.Ids = list.Entries.Select(e => e.Id).Where(id => id != null).Distinct().ToArray();
            if (row.ModFields.Count == 1) list.Txt = Skyve(list.Ids);
        }
        return lists.ToArray();
    }

    internal bool WorldRoot(Resource row) => row.Type is (100 or 101) && Main.Length > 0 && row.Name == Main &&
        row.Value("root") == TypeName(row.Type) && row.CanExport && row.Error == null &&
        !row.Info.ContainsKey("linkIssue") && recordsByName[Main].Count() == 1 && recordsByName[Main].First() == row;

    internal World WorldOf(Resource row)
    {
        if (world != null) return row == world.Root || row == world.Source ? world : null;
        if (!WorldRoot(row)) return null;
        var result = new World { Root = row, ModFields = ModsOf(row) };
        var card = result.Card;
        var fields = new Fields();
        ReadCard(row, row, fields);
        MetadataRows(card, row, fields);
        string Missing(string key) => fields.ContainsKey(key) ? "Unconfirmed" :
            row.Warning == null ? "Not recorded" : "Incomplete read";
        string Value(string key, string wire = "System.String") =>
            Get(fields, key, wire) is string s && s.Length > 0 ? s : Missing(key);
        bool map = row.Type == 100;
        card.Kind = map ? "Map" : "Savegame";
        card.Title = map && Get(fields, "mapName", "System.String") is string { Length: > 0 } title ? title : row.Name;
        var show = card.Summary;
        if (!map) show.Add(("City", Value("cityName")));
        string date = Value("timeStamp", "System.DateTime");
        show.Add(("Saved", DateTimeOffset.TryParseExact(date, "o", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var stamp) ? stamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) : date));
        show.Add(("Environment", Value("environment")));
        string theme = Value("mapThemeRef");
        string id = WorkshopId(theme, out int dot);
        show.Add(("Map theme", id == null ? theme : theme.Substring(dot + 1) + " · Workshop ID " + id));
        if (map)
        {
            string Count(string key, string suffix = "") => Get(fields, key, "System.Int32") is int n && n >= 0
                ? Number(n) + suffix : Missing(key);
            show.Add(("Buildable land", Count("buildableArea", "%")));
            double.TryParse(Get(fields, "maxResourceAmount", "System.Single") as string,
                NumberStyles.Float, CultureInfo.InvariantCulture, out double maximum);
            foreach (var (label, key) in new[] { ("Oil", "oil"), ("Ore", "ore"), ("Forest", "forest"),
                ("Fertile land", "fertileLand"), ("Water", "water") })
            {
                string field = key + "Amount";
                if (Get(fields, field, "System.UInt32") is not int n) { show.Add((label, Missing(field))); continue; }
                if (n == 0) { show.Add((label, "0")); continue; }
                if (!(maximum > 0) || double.IsInfinity(maximum)) { show.Add((label, "Scale unavailable")); continue; }
                double percent = unchecked((uint)n) * 100.0 / maximum;
                show.Add((label, (percent < 0.01 ? "<0.01" : percent.ToString("0.##", CultureInfo.InvariantCulture)) + "% of scale"));
            }
            show.Add(("Outside connections", "Incoming / outgoing"));
            foreach (var (label, key) in new[] { ("Road", "Roads"), ("Train", "TrainTracks"), ("Ship", "ShipPath"), ("Plane", "PlanePath") })
                show.Add((label, Count("incoming" + key) + " / " + Count("outgoing" + key)));
        }
        else
        {
            show.Add(("Population", Value("population")));
            show.Add(("Funds", Value("cash")));
            show.Add(("Achievements", Get(fields, "achievementsDisabled", "System.Boolean") is int disabled
                ? disabled == 0 ? "Enabled" : "Disabled" : Missing("achievementsDisabled")));
        }
        (result.SteamPreview, string steam) = Snapshot(row, "steamPreviewRef");
        (result.Thumbnail, string thumbnail) = Snapshot(row, "imageRef");
        show.Add(("Steam Preview", steam));
        show.Add(("Thumbnail / Snapshot", thumbnail));

        if (result.Mods?.Ids.Length > 0) result.Files.Add(Lists[0], result.Mods.Txt);
        if (row.Warning == null && CompleteReferences(row) &&
            Get(fields, "assetRef", "ColossalFramework.Packaging.Package+Asset") is string { Length: 32 } sum)
        {
            var matches = recordsBySum[sum];
            if (matches.Count() == 1 && matches.First() is { Type: 52, Error: null, CanExport: true } source &&
                source.Value("stored") == sum && recordsByName[source.Name].Count() == 1)
                result.Source = source;
        }
        if (result.Source == null) card.Notices.Add("No confirmed world data. Used assets and terrain are unavailable. Try a complete copy.");
        return world = result;
    }
}
