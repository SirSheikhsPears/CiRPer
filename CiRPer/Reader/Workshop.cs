using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CrpInspector;

internal sealed partial class Workshop
{
    internal sealed class Item
    {
        internal readonly Workshop Owner;
        internal readonly int Id;
        internal string Name, Kind = "Unknown data", Sha256, External, Risk, Issue;
        internal int Size, Start, Packed, PreviewStart, PreviewSize;
        internal uint Crc;
        internal bool Deflated, IsCrp, Ambiguous, HasCode, Calls, Skipped, Possible, SoundPath;
        internal bool? CodeRole; // null = no link, false = embedded image only, true = outer PE
        internal readonly Dictionary<Item, bool> Targets = new();
        internal readonly List<string> Notes = new();
        private int remaining = 32768;
        private bool notesOmitted;

        internal Item(Workshop owner, string name, int id)
        {
            Owner = owner;
            Name = name;
            Id = id;
        }

        internal void Note(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            // Allow for the separator. One shared notice per item stays outside the text budgets.
            if (s.Length >= remaining || s.Length >= Owner.textBudget)
            {
                if (!notesOmitted) Notes.Add("Evidence display limit reached.");
                notesOmitted = true;
                return;
            }
            remaining -= s.Length + 1;
            Owner.textBudget -= s.Length + 1;
            Notes.Add(CiRPer.Clean(s));
        }

        internal void Review(string reason)
        {
            Issue ??= reason;
            Note(reason);
        }

        internal void High(string reason)
        {
            Risk ??= reason;
            Note(reason);
        }

        internal void Link(Item crp, string evidence, bool confirmed = true)
        {
            if (crp != this && crp.IsCrp)
            {
                Possible |= !confirmed || !crp.Available;
                bool known = Targets.TryGetValue(crp, out bool linked);
                if (Targets.Count >= 128 && !known)
                {
                    Ambiguous = true;
                    Review("CRP link limit reached.");
                    return;
                }
                if (!known || confirmed && !linked) Targets[crp] = confirmed;
            }
            Note(evidence);
        }

        internal string Priority => Risk != null ? "High risk" :
            Issue != null || Calls || Ambiguous || Possible || CodeRole == false || Skipped ? "Needs review" :
            IsCrp || CodeRole == true || Targets.Count != 0 ? "—" : SoundPath ? "Needs review" : "Suspicious";
        internal bool Sample => !IsCrp && Size > 0 && Sha256 != null && (HasCode || Issue != null);
        internal bool Available => !Skipped && Sha256 != null;

        internal FileStream Source() => Package.OpenSource(Owner.ArchiveHash != null || Owner.Single
            ? Owner.path : Path.Combine(Owner.path, Name.Replace('/', '\\')));

        internal void Verify(Stream stream)
        {
            using var sha = SHA256.Create();
            if (stream.Length != (Owner.ArchiveHash == null ? Size : Owner.archiveSize) ||
                Package.Hex(sha.ComputeHash(stream)) != (Owner.ArchiveHash ?? Sha256))
                throw new IOException("Source changed. Reopen it.");
        }

        internal byte[] Read(Stream source)
        {
            byte[] data;
            if (Owner.ArchiveHash == null)
            {
                if (source.Length != Size) throw new IOException("File size changed.");
                data = Exact(source, Size);
            }
            else
            {
                if (Sha256 != null) Verify(source);
                source.Position = Start;
                data = Exact(source, Packed);
                if (Deflated)
                {
                    using var input = new MemoryStream(data, false);
                    using var unzip = new DeflateStream(input, CompressionMode.Decompress);
                    data = Exact(unzip, Size);
                    if (unzip.ReadByte() != -1 || input.Position != input.Length)
                        throw new InvalidDataException("Unexpected ZIP data length.");
                }
                if (Package.Crc32(data, 0, Size) != Crc) throw new InvalidDataException("ZIP CRC mismatch.");
            }
            using var hash = SHA256.Create();
            string actual = Package.Hex(hash.ComputeHash(data));
            if (Sha256 != null && actual != Sha256) throw new IOException("Source changed. Reopen it.");
            if (Sha256 == null) Sha256 = actual;
            return data;
        }

        internal Package Inspect(Item from, Package current)
        {
            if (from != this && Owner.ArchiveHash == null)
            {
                using var link = from.Source();
                from.Verify(link);
            }
            using var source = Source();
            if (current?.Origin != this) return new Package(this, Read(source));
            Verify(source);
            return current;
        }
    }

    internal readonly List<Item> Files = new();
    internal bool Single;
    private bool contentIncomplete, incompleteIndex;
    private string codeGap;
    internal bool Incomplete => contentIncomplete || codeGap != null;
    internal string FolderId, ArchiveHash, ZipIssue;
    internal int Matched, Records;
    private readonly string path;
    private int archiveSize, textBudget = 4194304, candidates, codeCount;
    private long budget = 1L << 30;
    internal string Title => Path.GetFileName(path);

    private Workshop(string source) => path = source;

    private void Charge(int bytes)
    {
        if (bytes < 0 || bytes > budget) throw new InvalidDataException("1 GiB read budget exhausted.");
        budget -= bytes;
    }

    private static byte[] Exact(Stream input, int length)
    {
        var data = new byte[length];
        for (int p = 0; p < length;)
        {
            int read = input.Read(data, p, length - p);
            if (read == 0) throw new EndOfStreamException();
            p += read;
        }
        return data;
    }

    private static string DirectoryOf(Item file) => file.Name.Substring(0, file.Name.LastIndexOf('/') + 1);

    private static bool SafeName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 512 || name.Contains("\\")) return false;
        foreach (var part in name.Split('/'))
        {
            if (part.Length is 0 or > 255 || part.Last() is '.' or ' ' || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                part != CiRPer.Clean(part)) return false;
            string stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (stem is "NUL" or "AUX" or "CON" or "PRN" or "CONIN$" or "CONOUT$" ||
                (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                 "0123456789¹²³".Contains(stem[3]))) return false;
        }
        return true;
    }

    private void Skip(Item file, string reason, bool scanned = false)
    {
        file.Skipped = true;
        if (scanned) contentIncomplete = true;
        else codeGap ??= "Skipped input or incomplete index. A consumer may be missing.";
        file.Review(reason);
    }

    private void IndexFolder()
    {
        var pending = new Stack<string>();
        pending.Push("");
        int id = 0;
        while (pending.Count != 0)
        {
            string dir = pending.Pop();
            try
            {
                string full = Path.Combine(path, dir.TrimEnd('/'));
                Package.LocalFile(full, true);
                foreach (string entry in Directory.EnumerateFileSystemEntries(full))
                {
                    var file = new Item(this, dir + Path.GetFileName(entry), ++id);
                    if (id > 4096)
                    {
                        Files.Add(file);
                        Skip(file, "Traversal stopped at 4096 entries.");
                        return;
                    }
                    try
                    {
                        if (!SafeName(file.Name)) throw new InvalidDataException("Invalid relative name.");
                        Package.LocalFile(entry, true);
                        if ((File.GetAttributes(entry) & FileAttributes.Directory) != 0)
                        {
                            pending.Push(file.Name + "/");
                            continue;
                        }
                        file.Size = checked((int)new FileInfo(entry).Length);
                    }
                    catch (Exception e) when (Recoverable(e)) { Skip(file, "Unsafe, oversized or inaccessible entry."); }
                    Files.Add(file);
                }
            }
            catch (Exception e) when (Recoverable(e) && dir.Length > 0)
            {
                var folder = new Item(this, dir, ++id);
                Files.Add(folder);
                Skip(folder, "Folder enumeration incomplete.");
            }
        }
    }

    private void IndexZip(FileStream input)
    {
        if (input.Length > 512L << 20) throw new InvalidDataException("ZIP exceeds 512 MiB.");
        byte[] zip = Exact(input, archiveSize = (int)input.Length);
        using var sha = SHA256.Create();
        ArchiveHash = Package.Hex(sha.ComputeHash(zip));
        int end = -1;
        for (int p = zip.Length - 22; p >= Math.Max(0, zip.Length - 65557); p--)
            if (BitConverter.ToUInt32(zip, p) == 0x06054b50 && p + 22 + BitConverter.ToUInt16(zip, p + 20) == zip.Length)
            {
                if (end != -1) throw new InvalidDataException("Ambiguous end of ZIP.");
                end = p;
            }
        if (end < 0) throw new InvalidDataException("Missing end of ZIP.");
        var tail = new Reader(zip, end + 4, 16);
        int disk = tail.I32(), count = tail.U16(), total = tail.U16(), length = tail.I32(), start = tail.I32();
        if (disk != 0 || total != count || count > 4096 || start < 0 || length != end - start || length < 0)
            throw new InvalidDataException("Invalid ZIP index, ZIP64, split archive or over 4096 entries.");
        var index = new Reader(zip, start, length);
        var spans = new List<(int First, int Last, Item File)>();
        for (int id = 1; id <= count; id++)
        {
            if (index.U32() != 0x02014b50) throw new InvalidDataException("Invalid ZIP directory.");
            index.Skip(4);
            int flags = index.U16(), method = index.U16();
            index.Skip(4);
            var file = new Item(this, "#" + id, id) { Crc = index.U32(), Packed = index.I32(), Size = index.I32() };
            int n = index.U16(), extra = index.U16(), comment = index.U16(), part = index.U16();
            index.Skip(2);
            uint attr = index.U32();
            int first = index.I32(), name = start + index.Skip(n);
            index.Skip(extra + comment);
            try
            {
                if (n > 2048) throw new InvalidDataException("ZIP name too long.");
                file.Name = ((flags & 2048) != 0 ? new UTF8Encoding(false, true) : Encoding.GetEncoding(437)).GetString(zip, name, n);
                bool dir = file.Name.EndsWith("/", StringComparison.Ordinal);
                var local = new Reader(zip, first, start - first);
                if (local.U32() != 0x04034b50) throw new InvalidDataException("Invalid local ZIP header.");
                local.Skip(2);
                int localFlags = local.U16(), localMethod = local.U16();
                bool same = localFlags == flags && localMethod == method;
                local.Skip(4);
                uint crc = local.U32();
                int packed = local.I32(), size = local.I32(), width = local.U16(), more = local.U16();
                int localName = first + local.Skip(width);
                local.Skip(more);
                file.Start = first + local.Skip(file.Packed);
                if ((flags & 8) != 0)
                {
                    uint word = local.U32();
                    uint descriptorCrc = word == 0x08074b50 ? local.U32() : word;
                    int descriptorPacked = local.I32(), descriptorSize = local.I32();
                    same &= descriptorCrc == file.Crc && descriptorPacked == file.Packed && descriptorSize == file.Size;
                    same &= (crc == 0 || crc == file.Crc) && (size == 0 || size == file.Size) &&
                        (packed == 0 || packed == file.Packed);
                }
                else same &= crc == file.Crc && packed == file.Packed && size == file.Size;
                spans.Add((first, first + local.Position, file));
                for (int j = 0; width == n && j < n; j++) same &= zip[localName + j] == zip[name + j];
                if (!same || width != n ||
                    part != 0 || (flags & ~0x80e) != 0 || method is not (0 or 8) || file.Size < 0 ||
                    (method == 0 && file.Packed != file.Size) || (method == 8 && file.Packed == 0) ||
                    (attr & 0x1400) != 0 || ((attr >> 28) is not (0 or 4 or 8)) ||
                    !SafeName(dir ? file.Name.Substring(0, file.Name.Length - 1) : file.Name))
                    throw new InvalidDataException("Unsafe path, inconsistent header or unsupported ZIP entry.");
                file.Deflated = method == 8;
                if (dir && file.Size == 0 && file.Crc == 0 && (attr >> 28) != 8 &&
                    (file.Packed == 0 || (method == 8 && file.Packed == 2 && BitConverter.ToUInt16(zip, file.Start) == 3)))
                {
                    file.Kind = "Directory";
                    Files.Add(file);
                    continue;
                }
                if (dir || (attr & 16) != 0 || (attr >> 28) == 4) throw new InvalidDataException("Invalid ZIP directory entry.");
            }
            catch (Exception e) when (Recoverable(e)) { Skip(file, "Skipped ZIP entry #" + id + " · " + e.Message); }
            Files.Add(file);
        }
        if (index.Remaining != 0) throw new InvalidDataException("Unexpected central directory length.");
        Item previous = null;
        int stop = 0;
        foreach (var range in spans.OrderBy(s => s.First))
        {
            if (range.First > stop) codeGap ??= "Unindexed ZIP data. A consumer may be missing.";
            if (range.First < stop)
            {
                Skip(previous, "Overlapping ZIP entries.");
                Skip(range.File, "Overlapping ZIP entries.");
            }
            if (range.Last > stop) { stop = range.Last; previous = range.File; }
        }
        if (stop != start) codeGap ??= "Unindexed ZIP data. A consumer may be missing.";
        if (Incomplete) ZipIssue = "Unindexed bytes, invalid headers or skipped entries. Only validated ZIP members inspected.";
    }

    private static bool Recoverable(Exception e) => e is IOException or InvalidDataException or ArgumentException or
        UnauthorizedAccessException or NotSupportedException or InvalidOperationException or OverflowException or
        System.Security.SecurityException or System.Xml.XmlException;

    internal static (Workshop Set, Package Active) Open(string path)
    {
        Package.LocalFile(path, true);
        bool folder = (File.GetAttributes(path) & FileAttributes.Directory) != 0;
        var set = new Workshop(path.TrimEnd('\\'));
        bool archive = !folder && path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        if (!folder && !archive)
        {
            if (!path.EndsWith(".crp", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose one folder, CRP or ZIP.");
            set.Single = true;
            set.Files.Add(new Item(set, set.Title, 1) { Size = checked((int)new FileInfo(path).Length) });
        }
        else if (folder) set.IndexFolder();
        using var zip = archive ? Package.OpenSource(path) : null;
        if (archive) set.IndexZip(zip);
        var names = set.Files.ToLookup(i => i.Name.TrimEnd('/'), StringComparer.OrdinalIgnoreCase);
        foreach (var group in names)
            if (group.Skip(1).Any())
                foreach (var i in group) set.Skip(i, "Duplicate or conflicting path.");
        foreach (var file in set.Files.Where(i => !i.Skipped))
        {
            for (int p = file.Name.Length - 2; p > 0; p--)
                if (file.Name[p] == '/')
                    foreach (var conflict in names[file.Name.Substring(0, p)].Where(i => i.Kind != "Directory"))
                    {
                        set.Skip(file, "Path crosses a file.");
                        if (!conflict.Skipped) set.Skip(conflict, "Also used as directory.");
                        break;
                    }
        }
        set.Files.RemoveAll(i => i.Kind == "Directory" && !i.Skipped);
        string root = folder ? set.Title : archive ? set.Files.Select(i => i.Name.Split('/')[0]).FirstOrDefault() : null;
        if (root?.Length is > 0 and <= 20 && root.All(c => c >= '0' && c <= '9') &&
            (folder || set.Files.All(i => i.Name.StartsWith(root + "/", StringComparison.Ordinal))))
            set.FolderId = root;
        set.incompleteIndex = set.Incomplete;
        Package active = null;
        foreach (var file in set.Files.Where(i => !i.Skipped).OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            bool scanned = false;
            try
            {
                if (file.Size > Package.MaxBytes || file.Packed > Package.MaxBytes || (archive && file.Size > file.Packed * 256L))
                    throw new InvalidDataException("Entry exceeds 256 MiB or 256:1.");
                set.Charge(file.Size);
                using var input = archive ? null : file.Source();
                var bytes = file.Read(zip ?? input);
                file.Kind = Package.Signature(bytes, 0, bytes.Length);
                if (file.Kind == "CRAP" || set.Single)
                {
                    Package package;
                    try { package = new Package(file, bytes); }
                    catch (Exception e) when (!set.Single && Recoverable(e))
                    {
                        bool exhausted = e is Package.MetadataLimitException;
                        file.Kind = exhausted ? "CRP inspection limit" : "Invalid CRP";
                        set.Skip(file, (exhausted ? e.Message : "CRP parsing failed.") + " Scanning unstructured bytes.");
                        set.ScanCode(file, bytes, "file");
                        continue;
                    }
                    if (set.Single) active = package;
                    file.IsCrp = true;
                    set.Matched += package.Matched;
                    set.Records += package.Records.Count;
                    var main = package.Records.Where(r => r.Name == package.Main).Take(2).ToArray();
                    if (package.Records.Count == 0) file.Review("Empty CRP · no asset records.");
                    else if (package.Main.Length != 0 && main.Length > 1) file.Review("Ambiguous main asset name.");
                    if (main.Length == 1 && package.WorldRoot(main[0]))
                        file.Kind = main[0].Type == 100 ? "Map" : "Savegame";
                    else
                    {
                        file.Kind = main.Length == 1 && main[0].IsDescription && main[0].Error == null
                            ? main[0].Value("assetType") ?? "CRP" : "CRP";
                        if (package.Records.Any(r => r.Type is 100 or 101))
                            file.Review("World type unclear. Check the main record in Details.");
                    }
                    file.Note($"CRP v{package.Version} · {package.Name} · {package.Main} · MD5 {package.Matched}/{package.Records.Count}");
                    foreach (string warning in package.Warnings) file.Review(warning);
                    if (package.Rows.Any(r => r.Error != null || r.Info.ContainsKey("scan") || r.Info.ContainsKey("partialPE")))
                        set.codeGap ??= "Invalid CRP record or incomplete PE scan. A consumer may be missing.";
                    if (!set.Single && package.Snapshot() is Resource image)
                    {
                        file.PreviewStart = image.Offset;
                        file.PreviewSize = image.Size;
                    }
                    foreach (var r in package.Rows)
                    {
                        if (r.Danger != null) file.High(r.Danger);
                        if (r.PE != null) set.AddCode(file, r);
                        else if (!set.Single && r.Issue is string reason) file.Review($"CRP @{r.Offset} · {reason}");
                    }
                    set.CollectAI(file, package);
                    scanned = true;
                    if (!set.Single)
                    {
                        set.BridgeAsset(file, package);
                        set.VehicleAsset(file, package);
                    }
                }
                else
                {
                    if (file.Name.EndsWith(".crp", StringComparison.OrdinalIgnoreCase))
                        file.Review("Missing CRP signature.");
                    set.ScanCode(file, bytes, "file");
                    set.Animation(file, bytes, ref scanned);
                    set.Effects(file, bytes);
                }
            }
            catch (Exception e) when (!set.Single && Recoverable(e))
            {
                if (file.Sha256 == null) set.incompleteIndex = true;
                set.Skip(file, e is InvalidDataException ? e.Message : "Read or analysis failed: " + e.GetType().Name, scanned);
            }
        }
        set.ResolveBridges();
        try { set.ResolveEffects(); }
        catch (InvalidDataException e)
        {
            set.contentIncomplete = true;
            foreach (var (file, _) in set.definitions) file.Review(e.Message);
        }
        try { set.ResolveCode(); }
        catch (InvalidDataException e)
        {
            set.codeGap = e.Message;
            foreach (var node in set.codeNodes) node.Missing(e.Message);
        }
        return (set, active);
    }

    private void AddCode(Item file, Resource row)
    {
        file.HasCode = true;
        if (++codeCount > 128)
        {
            codeGap ??= "128 PE graph limit reached.";
            file.Review("128 PE graph limit reached.");
            return;
        }
        file.Calls |= row.PE.Code?.Calls > 0;
        CollectCode(file, row);
    }

    private void ScanCode(Item file, byte[] bytes, string layer)
    {
        string kind = layer == "file" ? file.Kind : Package.Signature(bytes, 0, bytes.Length);
        for (int p = 0; p + 1 < bytes.Length; p++)
        {
            if (bytes[p] != 'M' || bytes[p + 1] != 'Z') continue;
            bool standalone = layer == "file" && p == 0;
            if (++candidates > 65536 || codeCount >= 128)
            {
                if (standalone) incompleteIndex = true;
                codeGap ??= "PE scan incomplete: candidate or image limit.";
                file.Review("PE scan incomplete: candidate or image limit.");
                return;
            }
            var pe = PeImage.Parse(bytes, p, bytes.Length, null, out bool signature, standalone);
            if (pe == null)
            {
                if (signature)
                {
                    if (standalone) incompleteIndex = true;
                    codeGap ??= "Unresolved PE structure. A consumer may be missing.";
                    file.Review($"{layer} +{p}: unresolved PE signature.");
                }
                continue;
            }
            if (standalone) file.Kind = pe.Kind;
            string danger = file.Risk != null ? null : Package.ImageConflict(bytes, kind, 0, bytes.Length, layer == "file" ? file.Name : null, p);
            if (danger != null) file.High(layer + " · " + danger);
            using var sha = SHA256.Create();
            AddCode(file, new Resource { Name = pe.Name ?? file.Name, Kind = pe.Kind, Layer = layer,
                Offset = p, Size = pe.Size, PE = pe, Warning = pe.Warning, Sha256 = Package.Hex(sha.ComputeHash(bytes, p, pe.Size)) });
        }
    }

    internal void Assess(Item file, Resource row)
    {
        if (row.PE != null)
        {
            var node = codeNodes.FirstOrDefault(n => n.File == file && n.Offset == row.Offset && n.Layer == "file");
            row.Check = node?.Risk != null ? "High risk · " + node.Risk :
                node?.Gap != null ? "Analysis incomplete · " + node.Gap :
                node == null ? "Analysis incomplete · no graph result." : null;
            if (node?.Risk != null) row.Priority = 2;
        }
        if (row.Danger != null) row.Priority = 2;
        else if (row.Priority == 0 && (row.Issue != null || row.Check != null || row.PE?.Code?.Calls > 0))
            row.Priority = 1;
    }

    internal static string Reason(Item file, Resource row) =>
        row?.Danger ?? row?.Check ??
        (row == null ? file.Risk ?? file.Issue : row.Value("scan") ?? row.Value("review")) ??
        (row?.PE == null && row != null ? "Protected range · may include additional data." : "Executable content · safety not verified.");

    internal static void SaveSample(string path, Item file, Resource row)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || file.Sha256 == null ||
            (row == null ? !file.Sample : !file.IsCrp || !row.CanSample || row.Sha256 == null))
            throw new InvalidDataException("Choose a verified sample and a new ZIP.");
        Package.LocalFile(path, false);
        using var source = file.Source();
        var data = file.Read(source);
        int start = row?.Offset ?? 0, length = row?.Size ?? file.Size;
        if (start < 0 || length <= 0 || start > data.Length - length)
            throw new InvalidDataException("Unreliable sample range.");
        using var sha = SHA256.Create();
        string digest = Package.Hex(sha.ComputeHash(data, start, length));
        if (digest != (row?.Sha256 ?? file.Sha256)) throw new IOException("Sample changed.");
        var owner = file.Owner;
        var manifest = new
        {
            source = owner.Title, sourceType = owner.Single ? "CRP" : owner.ArchiveHash == null ? "folder" : "ZIP",
            workshopFolder = owner.FolderId, archiveSha256 = owner.ArchiveHash,
            relativePath = file.Name, entryId = file.Id, fileSha256 = file.Sha256, fileSize = file.Size,
            zipPayload = owner.ArchiveHash == null ? null : new { offset = file.Start, length = file.Packed, file.Deflated },
            crp = file.IsCrp ? file.Name : null, recordIndex = row?.Index, resource = row?.Name,
            layer = row?.Layer ?? "whole file", space = owner.ArchiveHash == null ? "file" : "uncompressed ZIP entry",
            start, endExclusive = start + length, length, sha256 = digest, detected = row?.Kind ?? file.Kind,
            boundary = row?.Value("boundary"), structure = row?.Value("structure"), reason = Reason(file, row),
            sourceBlock = row?.Value("sourceBlock"), filePriority = file.Priority, file.Issue, file.Risk,
            file.Notes, owner.Incomplete, owner.ZipIssue,
            caution = "Original untrusted bytes. Static local evidence only. No execution or safety verification."
        };
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
            {
                using (var entry = zip.CreateEntry("sample.bin", CompressionLevel.NoCompression).Open())
                    entry.Write(data, start, length);
                using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open(), new UTF8Encoding(false, true));
                writer.Write(new JavaScriptSerializer().Serialize(manifest));
            }
            output.Position = 0;
            using var check = new ZipArchive(output, ZipArchiveMode.Read, true);
            var stored = check.GetEntry("sample.bin");
            if (check.Entries.Count != 2 || check.GetEntry("manifest.json") == null || stored?.Length != length)
                throw new IOException("Invalid sample archive.");
            using var sample = new CryptoStream(stored.Open(), sha, CryptoStreamMode.Read);
            var buffer = new byte[65536];
            int total = 0;
            for (int n; (n = sample.Read(buffer, 0, buffer.Length)) != 0;)
                for (int i = 0; i < n; i++)
                    if (total >= length || data[start + total++] != buffer[i]) throw new IOException("Sample mismatch.");
            if (total != length || Package.Hex(sha.Hash) != digest) throw new IOException("Sample verification failed.");
        }
        catch
        {
            output.SetLength(0);
            throw;
        }
    }
}
