using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CrpInspector;

internal sealed partial class Package
{
    private sealed class ZipHashStream : CryptoStream
    {
        private readonly FileStream output;
        internal ZipHashStream(FileStream output, HashAlgorithm hash)
            : base(output, hash, CryptoStreamMode.Write, leaveOpen: true) => this.output = output;
        public override long Position
        {
            get => output.Position;
            set => throw new NotSupportedException();
        }
    }

    // A module name is evidence. Only the entry ordinal is used as a path.
    private static string EntryName(int i) => $"resources/{i + 1:D6}.bin";

    private static object Description(int i, Resource row)
    {
        string name = row.PE?.ModuleName ?? row.Value("sourceBlock") ?? row.Name;
        int dot = name.LastIndexOf('.');
        string suffix = dot > Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\')) && dot + 1 < name.Length
            ? name.Substring(dot) : null;
        string detected = row.PE != null ? (row.PE.Dll ? ".dll" : ".exe") : row.Kind switch
        {
            "CRAP" => ".crp", "JPEG" => ".jpg", "GZIP" => ".gz", "WAVE" => ".wav",
            "PNG" or "GIF" or "BMP" or "WEBP" or "DDS" or "ZIP" or "RAR" or "7Z" or "PDF" or "OGG"
                => "." + row.Kind.ToLowerInvariant(),
            _ => null
        };
        return new { output = EntryName(i), originalName = name, originalExtension = suffix,
            detectedExtension = detected, resource = row };
    }

    private void Manifest(ZipArchive zip, Resource[] chosen)
    {
        var json = new JavaScriptSerializer();
        using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open(), new UTF8Encoding(false, true));
        writer.Write("{\"source\":");
        writer.Write(json.Serialize(new { FileName, Sha256, Size, Name, Version, PackageVersion, Main,
            HeaderEnd, IndexEnd, DataStart, count = Records.Count, Matched, Warnings }));
        // Deduplicate provenance for many children of the same physical asset.
        writer.Write(",\n\"records\":[");
        bool comma = false;
        foreach (var index in chosen.Where(x => x.Index.HasValue).Select(x => x.Index.Value).Distinct())
        {
            if (comma) writer.Write(',');
            writer.WriteLine();
            writer.Write(json.Serialize(Records[index]));
            comma = true;
        }
        writer.Write("],\n\"entries\":[");
        for (int i = 0; i < chosen.Length; i++)
        {
            if (i != 0) writer.Write(',');
            writer.WriteLine();
            writer.Write(json.Serialize(Description(i, chosen[i])));
        }
        writer.WriteLine("]}");
    }

    public void Export(string path, Resource[] chosen)
    {
        if (chosen.Length == 0 || !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Select resources and choose a new .zip file.");
        LocalFile(path, false);
        using var input = OpenSource(source);
        using var hash = SHA256.Create();
        if (input.Length != Size || Hex(hash.ComputeHash(input)) != Sha256)
            throw new IOException("The CRP file has changed since inspection. Reopen the source.");
        var available = new HashSet<Resource>(Rows);
        foreach (var item in chosen)
            if (!available.Remove(item) || !item.CanExport || item.Offset < 0 ||
                item.Size < 0 || item.Offset > Size - item.Size)
                throw new InvalidDataException("Invalid or duplicate selection.");

        // One new file. Neither a loose payload nor a staging directory ever exists.
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        using var written = SHA256.Create();
        try
        {
            // Hash the outgoing ZIP byte stream. No second archive reader or extraction.
            using (var meter = new ZipHashStream(output, written))
            {
                using var zip = new ZipArchive(meter, ZipArchiveMode.Create, leaveOpen: true);
                for (int i = 0; i < chosen.Length; i++)
                {
                    var item = chosen[i];
                    if (Hex(hash.ComputeHash(data, item.Offset, item.Size)) != item.Sha256)
                        throw new InvalidDataException("Block contents have changed.");
                    var entry = zip.CreateEntry(EntryName(i), CompressionLevel.Fastest);
                    using var stream = entry.Open();
                    stream.Write(data, item.Offset, item.Size);
                }
                Manifest(zip, chosen);
            }
            output.Flush(true);
            output.Position = 0;
            if (!written.Hash.SequenceEqual(hash.ComputeHash(output)))
                throw new IOException("Written ZIP bytes do not match the outgoing stream.");
        }
        catch
        {
            // Truncate only the file created above, never delete by path.
            output.SetLength(0);
            throw;
        }
    }
}
