using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace CrpInspector;

internal sealed class Resource
{
    public int? Index;
    public int Offset = -1, Size;
    public string Name, Kind, Layer, Sha256, Error, Warning;
    public Dictionary<string, object> Info = new();
    public PeImage PE;
    internal int Type = -1;
    internal List<(int Field, int Start, int Size)> ModFields;
    internal int PixelWidth, PixelHeight;
    internal bool HasAlpha;
    internal int SourceCount;
    internal int? SourceTriangles;
    internal Resource Prefab;
    internal string AssetIssue;
    internal Resource Entry;
    internal Nrbf.Block Bytes;
    internal string Library;
    internal bool IsDescription;
    internal int End => Offset + Size;
    internal bool Protected, CanSample;
    internal string Danger, Check;
    internal int Priority;
    internal bool InMetadata => Value("structure")?.StartsWith("Confirmed asset metadata / ", StringComparison.Ordinal) == true;
    internal string Issue => Error ?? Warning ?? AssetIssue ?? Value("linkIssue") ??
        (Layer is "record" or "gap" ? Value("scan") : null) ??
        (Layer == "gap" ? "Range outside the index" :
         Info.ContainsKey("resourceReferencesPartial") ? "Resource references incomplete" :
         Info.ContainsKey("assetLinksPartial") ? "Asset links incomplete" :
         Info.ContainsKey("partialPE") ? "Unconfirmed PE signature" :
         Kind == "GZIP" && InMetadata ? null : Value("review"));
    internal bool CanExport => Sha256 != null && !Protected;
    internal string Value(string key) => Info.TryGetValue(key, out var value) ? value?.ToString() : null;
    internal bool NeedsReview => PE != null || Error != null || Warning != null || Kind is "UNKNOWN" or "UNRESOLVED" ||
        Info.ContainsKey("review") || Info.ContainsKey("assessment") || Info.ContainsKey("linkIssue") ||
        Info.ContainsKey("scan") || Value("classification") is "Unresolved content" or "Invalid structure";
}

internal sealed partial class Package
{
    internal sealed class MetadataLimitException() : IOException("Package metadata budget exhausted.") { }

    internal const int MaxBytes = 256 * 1024 * 1024;
    private readonly byte[] data;
    internal readonly Workshop.Item Origin;
    private int children, candidates, images;
    private bool limited;
    public readonly string Name, Main, Sha256;
    public readonly int Version, DataStart, IndexEnd, HeaderEnd;
    public readonly uint PackageVersion;
    public int Size => data.Length;
    public string FileName => Path.GetFileName(Origin.Name);
    public readonly List<Resource> Records = new();
    public readonly List<Resource> Rows = new();
    public readonly List<string> Warnings = new();
    public int Matched { get; private set; }

    private static string TypeName(int type) => type switch
    {
        1 => "Object", 2 => "Material", 3 => "Texture", 4 => "StaticMesh",
        50 => "Text", 51 => "Assembly", 52 => "Data", 53 => "Package",
        80 => "Locale", 81 => "LocaleOverride", 100 => "MapMetaData", 101 => "SaveGameMetaData",
        102 => "SystemMapMetaData", 103 => "CustomAssetMetaData", 104 => "ColorCorrection",
        105 => "DistrictStyleMetaData", 106 => "MapThemeMetaData", 107 => "MapThemeMapMetaData",
        108 => "ScenarioMetaData", _ => "UNKNOWN"
    };

    internal static string Hex(byte[] value) => BitConverter.ToString(value).Replace("-", "").ToLowerInvariant();

    internal static void LocalFile(string path, bool input)
    {
        if (path.Length < 4 || path[1] != ':' || path[2] != '\\' || path.IndexOf(':', 2) >= 0 ||
            new DriveInfo(path.Substring(0, 3)).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException("Select a file on a local drive.");
        for (var dir = Directory.GetParent(path); dir != null; dir = dir.Parent)
            if ((dir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new IOException("Select a local directory without redirection.");
        if (input && (File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
            throw new IOException("A regular local copy of the source is required.");
    }

    internal static FileStream OpenSource(string path)
    {
        LocalFile(path, true);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
    }

    internal Package(Workshop.Item origin, byte[] bytes)
    {
        Origin = origin;
        data = bytes;
        var r = new Reader(data, 0, Size);
        if (r.U32() != 0x50415243) throw new InvalidDataException("Missing CRAP header.");
        Version = r.U16();
        if (Version > 13) throw new InvalidDataException("Unknown CRAP format v" + Version);
        if (Version == 0) Warnings.Add("v0 • Game compatibility rule for versions < 2. No evidence of a released format.");
        Name = r.Str(4096);
        r.Str(); // Encrypted author, left opaque.
        PackageVersion = r.U32();
        Main = r.Str(4096);
        int count = r.Count(22, 32768);
        long first = r.I64();
        HeaderEnd = r.Position;
        if (first < HeaderEnd || first > Size) throw new InvalidDataException("Invalid data start offset.");
        DataStart = (int)first;
        r = new Reader(data, 0, Math.Min(DataStart, 16 * 1024 * 1024));
        r.Skip(HeaderEnd);
        for (int i = 0; i < count; i++)
        {
            int indexOffset = r.Position;
            string name = r.Str(4096), stored = r.Str(256);
            int rawType = r.I32();
            // Package.RemapAssetType maps only the four original non-Unity codes.
            int type = Version < 2 && rawType is >= 5 and <= 8 ? rawType + 45 : rawType;
            long relative = r.I64(), length = r.I64();
            var row = new Resource
            {
                Layer = "record", Index = i, Name = name, Kind = TypeName(type), Type = type,
                Info = { ["indexOffset"] = indexOffset, ["rawType"] = rawType, ["type"] = type,
                    ["relative"] = relative.ToString(), ["declaredLength"] = length.ToString(), ["stored"] = stored }
            };
            // Validate Int64 operands before either addition or narrowing.
            if (relative < 0 || relative > Size - first || length < 0 || length > Size - first - relative)
                row.Error = "Invalid record range";
            else
            {
                row.Offset = DataStart + (int)relative;
                row.Size = (int)length;
            }
            Records.Add(row);
        }
        IndexEnd = r.Position;
        var gaps = FindGaps();
        using var sha = SHA256.Create();
        using var md5 = MD5.Create();
        Sha256 = origin.Sha256;
        long work = 5L * Size + 16777216;
        long metadataBudget = 32 * 1024 * 1024;
        void Charge(Resource item)
        {
            work -= item.Size;
            if (work < 0) throw new InvalidDataException("Total range size limit exceeded.");
            item.Sha256 = Hex(sha.ComputeHash(data, item.Offset, item.Size));
        }
        void Append(Resource item)
        {
            // Charge stored input, not formatted numbers, range labels or diagnostics.
            foreach (var entry in item.Info)
            {
                if (entry.Value is string text && entry.Key is
                    "stored" or "root" or "name" or "tag" or "shader" or "mesh" or "unsupportedField" or
                    "aiAssembly" or "aiVersion" or "aiToken" or "assetRef" or "imageRef" or "steamPreviewRef" or
                    "userDataRef" or "localeOverrideRef" or "templateName" or "m_UIEditorCategory")
                    metadataBudget -= text.Length;
                else if (entry.Value is List<string[]> links)
                    foreach (var link in links)
                    {
                        // Native emits a fixed kind and, for some kinds, generated indices.
                        // All slots cost space even when empty, null or used for an index.
                        metadataBudget -= 2 + 3 * link.Length + link[0].Length;
                        int first = link[0] switch
                        {
                            "laneProp" => 3,
                            "path" or "model" or "renderer" => 2,
                            _ => 1
                        };
                        for (int i = first; i < link.Length; i++) metadataBudget -= link[i]?.Length ?? 0;
                    }
            }
            if (metadataBudget < 0) throw new MetadataLimitException();
            Rows.Add(item);
        }

        foreach (var owner in Records.Concat(gaps))
        {
            if (owner.Offset < 0) { Append(owner); continue; }
            Charge(owner);
            if (owner.Layer == "record")
            {
                string hash = Hex(md5.ComputeHash(data, owner.Offset, owner.Size));
                owner.Info["md5"] = hash;
                if (string.Equals(hash, owner.Value("stored"), StringComparison.OrdinalIgnoreCase)) Matched++;
                else owner.Error = owner.Error == null ? "MD5 mismatch" : owner.Error + " · MD5 mismatch";
            }
            var parts = Contents(owner);
            Append(owner);
            foreach (var part in parts)
            {
                Charge(part);
                Append(part);
            }
        }
        Classify((item, key, value) => item.Info.Add(key, value));
        var blocked = Rows.Where(r => r.Size > 0 && (r.PE != null || r.Protected ||
            r.Info.ContainsKey("scan") || r.Type == 51)).OrderBy(r => r.Offset).ToArray();
        if (blocked.Length != 0)
        {
            int next = 0, end = 0;
            foreach (var row in Rows.Where(r => r.Size > 0).OrderBy(r => r.End))
            {
                while (next < blocked.Length && blocked[next].Offset < row.End)
                    end = Math.Max(end, blocked[next++].End);
                row.Protected = end > row.Offset;
                row.CanSample = row.Protected && (row.Index is not int id || Records[id].Error?.Contains("Overlapping") != true);
            }
        }
        BuildRelationships();
        int errors = Records.Count(x => x.Error != null);
        if (errors > 0) Warnings.Add($"Range or MD5 errors in {errors} records.");
        if (gaps.Count > 0) Warnings.Add($"Unindexed ranges: {gaps.Count}.");
        if (limited) Warnings.Add("MZ signature limit reached. PE scan incomplete.");
        if (Main.Length > 0 && !Records.Any(x => x.Name == Main)) Warnings.Add("Main asset missing from index.");
    }

    private List<Resource> FindGaps()
    {
        var gaps = new List<Resource>();
        void Gap(int start, int end)
        {
            if (end > start) gaps.Add(new Resource { Layer = "gap", Name = "Unindexed data",
                Kind = "UNKNOWN", Offset = start, Size = end - start });
        }
        Gap(IndexEnd, DataStart);
        int stop = DataStart;
        Resource last = null;
        foreach (var row in Records.Where(x => x.Size > 0).OrderBy(x => x.Offset))
        {
            if (row.Offset < stop) row.Error = last.Error = "Overlapping ranges";
            else Gap(stop, row.Offset);
            if (row.End > stop) { stop = row.End; last = row; }
        }
        Gap(stop, Size);
        return gaps;
    }
}
