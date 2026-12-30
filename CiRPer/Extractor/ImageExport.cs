using System;
using System.Linq;
using PixelFormats = System.Windows.Media.PixelFormats;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Wic = System.Windows.Media.Imaging;

namespace CrpInspector;

internal sealed partial class Package
{
    internal Resource Snapshot()
    {
        if (world != null) return world.Thumbnail ?? world.SteamPreview;
        var roots = recordsByName[Main];
        if (roots.Count() != 1) return null;
        var root = roots.First();
        if (!root.CanExport || !(root.Type == 103 && root.IsDescription || WorldRoot(root))) return null;
        return Snapshot(root, "imageRef").Image ?? Snapshot(root, "steamPreviewRef").Image;
    }

    private (Resource Image, string Status) Snapshot(Resource root, string key)
    {
        const string unresolved = "Unresolved image reference";
        const string failed = "Image could not be read";
        if (root.NeedsReview) return (null, "Image reference could not be read");
        if (root.Info.ContainsKey(key + "Invalid")) return (null, unresolved);
        string sum = root.Value(key);
        if (string.IsNullOrEmpty(sum)) return (null, "Not included in this CRP");
        var hits = recordsBySum[sum];
        if (sum.Length != 32 || hits.Count() != 1) return (null, unresolved);
        var hit = hits.First();
        if (hit.Type != 3 || hit.Value("stored") != sum) return (null, unresolved);
        if (hit.Error != null || hit.Warning != null) return (null, failed);
        if (hit.Value("root") != "ColossalFramework.Importers.Image") return (null, unresolved);
        var image = TextureImage(hit);
        if (image == null || ImageSuffix(image) == null) return (null, failed);
        string label = $"#{hit.Index} · {ImageInfo(image).Resolution}";
        int Word(int offset) => System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt32(data, image.Offset + offset));
        if (image.Kind == "PNG" && image.Size <= 4 * 1024 * 1024 && Word(16) <= 2048 && Word(20) <= 2048)
        {
            int p = 33;
            while (p <= image.Size - 12 && Word(p + 4) == 0x49444154) p += 12 + Word(p);
            if (p == image.Size - 12 && Word(p + 4) == 0x49454E44) return (image, label);
        }
        return (null, label + " · Preview unavailable");
    }

    internal Bitmap Thumbnail() => Snapshot() is Resource image ? Thumbnail(data, image.Offset, image.Size) : null;

    internal static Bitmap Thumbnail(byte[] data, int offset, int size)
    {
        try
        {
            using var input = new MemoryStream(data, offset, size, false);
            using var png = System.Drawing.Image.FromStream(input, false, true);
            return new Bitmap(png);
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException)
        { return null; }
    }

    internal static readonly string[] Layers =
    {
        "Heightmap.png", "NaturalResources.png", "Oil.png", "Ore.png", "Sand.png", "FertileLand.png", "Forest.png", "Shore.png"
    };

    internal void TerrainFiles(World w)
    {
        if (!ReadSections(w)) return;
        byte[][] cells = null;
        for (int i = 0; i < Layers.Length; i++)
        {
            string name = Layers[i];
            if (w.Files.ContainsKey(name)) continue;
            byte[] bytes;
            try
            {
                if (i == 0) bytes = Heights(Section(w, "TerrainManager"), w.Version);
                else
                {
                    cells ??= Resources(Section(w, "NaturalResourceManager"), w.Version);
                    bytes = cells[i - 1];
                }
            }
            catch (InvalidDataException e)
            {
                if (i == 0) w.Errors[name] = e.Message;
                else
                {
                    foreach (string layer in Layers.Skip(i))
                        if (!w.Files.ContainsKey(layer)) w.Errors[layer] = e.Message;
                    break;
                }
                continue;
            }

            try
            {
                int side = i == 0 ? 1081 : 512;
                var format = i == 0 ? PixelFormats.Gray16 : i == 1 ? PixelFormats.Rgb24 : PixelFormats.Gray8;
                var pixels = Wic.BitmapSource.Create(side, side, 96, 96, format, null, bytes, bytes.Length / side);
                var encoder = new Wic.PngBitmapEncoder();
                encoder.Frames.Add(Wic.BitmapFrame.Create(pixels));
                using var png = new PngBuffer();
                encoder.Save(png);
                var image = png.ToArray();
                if (image.Length < 33 || image[24] != (i == 0 ? 16 : 8) || image[25] != (i == 1 ? 2 : 0))
                    throw new InvalidDataException("Unexpected PNG format.");
                w.Files.Add(name, image);
                w.Errors.Remove(name);
            }
            catch (Exception e) when (e is (InvalidDataException or IOException or ArgumentException or FormatException or
                InvalidOperationException or NotSupportedException or ExternalException or OverflowException) &&
                e.GetBaseException() is not OutOfMemoryException && e.HResult != unchecked((int)0x8007000E))
            { w.Errors[name] = "Could not create this image. Retry loading the terrain."; }
        }
    }

    // Only the separate viewer requests the original pixels.
    internal Bitmap PreviewImage(Resource image, bool full, byte[] generated = null)
    {
        if (generated == null && ImageSuffix(image) == null) return null;
        int w, h;
        Size original;
        byte[] bgr = null, alpha = null;
        Wic.BitmapSource src = null;
        string kind = generated != null ? "PNG" : image.Kind;
        using var input = generated != null ? new MemoryStream(generated, false) :
            kind == "DDS" ? null : new MemoryStream(data, image.Offset, image.Size, false);
        if (kind == "DDS")
        {
            int p = image.Offset, start = 128;
            int block = data[p + 87] == '1' ? 8 : 16;
            w = BitConverter.ToInt32(data, p + 16);
            h = BitConverter.ToInt32(data, p + 12);
            if (MapPixels(w, h) == 0) return null;
            original = new Size(w, h);
            // Prefer a stored mip. Sample blocks directly if the chain ends too early.
            int levels = BitConverter.ToInt32(data, p + 28);
            while (!full && (w > 512 || h > 256) && levels-- > 1)
            {
                start += ((w + 3) / 4) * ((h + 3) / 4) * block;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            int step = 1;
            while (!full && (w > 512 * step || h > 256 * step)) step *= 2;
            bgr = DecodeMip(image, w, h, image.HasAlpha, out alpha, start, step);
            w = (w + step - 1) / step;
            h = (h + step - 1) / step;
        }
        else
        {
            if (kind is not ("PNG" or "JPEG") || input.Length > 32 * 1024 * 1024) return null;
            const Wic.BitmapCreateOptions flags = Wic.BitmapCreateOptions.IgnoreColorProfile;
            Wic.BitmapDecoder decoder = kind == "PNG"
                ? new Wic.PngBitmapDecoder(input, flags, Wic.BitmapCacheOption.None)
                : new Wic.JpegBitmapDecoder(input, flags, Wic.BitmapCacheOption.None);
            src = decoder.Frames[0];
            w = src.PixelWidth;
            h = src.PixelHeight;
            if (w <= 0 || h <= 0 || w > 8192 || h > 8192 || (long)w * h > 33554432) return null;
            original = new Size(w, h);
            double scale = Math.Min(512.0 / w, 256.0 / h);
            if (!full && scale < 1) src = new Wic.TransformedBitmap(src, new System.Windows.Media.ScaleTransform(scale, scale));
            src = new Wic.FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            w = src.PixelWidth;
            h = src.PixelHeight;
            if (w <= 0 || h <= 0 || (!full && (w > 512 || h > 256))) return null;
        }
        var result = new Bitmap(w, h, PixelFormat.Format32bppArgb) { Tag = original };
        try
        {
            var bits = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, result.PixelFormat);
            try
            {
                if (bits.Stride != 4 * w) throw new InvalidDataException("Unexpected preview stride.");
                if (src != null)
                    src.CopyPixels(System.Windows.Int32Rect.Empty, bits.Scan0, bits.Stride * h, bits.Stride);
                else
                {
                    var row = new byte[bits.Stride];
                    for (int y = 0; y < h; y++)
                    {
                        for (int x = 0; x < w; x++)
                        {
                            int i = y * w + x;
                            row[4 * x] = bgr[3 * i];
                            row[4 * x + 1] = bgr[3 * i + 1];
                            row[4 * x + 2] = bgr[3 * i + 2];
                            row[4 * x + 3] = alpha?[i] ?? (byte)255;
                        }
                        Marshal.Copy(row, 0, IntPtr.Add(bits.Scan0, y * bits.Stride), row.Length);
                    }
                }
            }
            finally { result.UnlockBits(bits); }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    private static int MapPixels(int width, int height) =>
        width is > 0 and <= 8192 && height is > 0 and <= 8192 && (long)width * height <= 16777216
            ? width * height : 0;

    internal static bool ImageError(Exception e) => e is ArgumentException or FormatException or InvalidOperationException or
        IOException or InvalidDataException or NotSupportedException or ExternalException or OverflowException;

    private string ImageIssue(Resource image)
    {
        if (!image.CanExport || image.Protected) return "Protected range. Conversion blocked.";
        if (ImageSuffix(image) == null) return "Incomplete, unverified or BIN only. No PNG generated.";
        if (image.Kind is not ("DDS" or "PNG" or "JPEG")) return "No decoder for " + image.Kind + ".";
        if (image.Kind != "DDS" && image.Size > 32 * 1024 * 1024) return "Encoded image exceeds 32 MiB.";
        return MapPixels(image.PixelWidth, image.PixelHeight) == 0 ? "Image exceeds 8192 per axis or 16777216 pixels." : null;
    }

    private byte[] ReadMap(Resource image, bool readAlpha, out byte[] alpha)
    {
        if (ImageIssue(image) is string issue) throw new InvalidDataException(issue);
        int w = image.PixelWidth, h = image.PixelHeight;
        if (image.Kind == "DDS") return DecodeMip(image, w, h, readAlpha, out alpha);
        using var bitmap = PreviewImage(image, true);
        if (bitmap == null || bitmap.Width != w || bitmap.Height != h)
            throw new InvalidDataException("Image dimensions could not be verified.");
        var pixels = new byte[3 * w * h];
        alpha = readAlpha ? new byte[w * h] : null;
        var bits = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, bitmap.PixelFormat);
        try
        {
            var row = new byte[4 * w];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(IntPtr.Add(bits.Scan0, y * bits.Stride), row, 0, row.Length);
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    for (int c = 0; c < 3; c++) pixels[i * 3 + c] = row[x * 4 + c];
                    if (readAlpha) alpha[i] = row[x * 4 + 3];
                }
            }
        }
        finally { bitmap.UnlockBits(bits); }
        return pixels;
    }

    internal Bitmap PreviewOutput(ZipPlan plan, string path)
    {
        if (path.StartsWith("resources/", StringComparison.Ordinal))
            return PreviewImage(plan.Paths.First(p => p.Value == path).Key, true);
        if (path.StartsWith(WorldPath, StringComparison.Ordinal))
            return PreviewImage(null, true, world.Files[plan.Derived.First(d => d.Name == path).Role]);
        var m = plan.Maps.First(x => x.Name == path);
        if (m.Channel == '*') return PreviewImage(m.Image, true);
        bool tree = m.Property == "_XYCAMap";
        var pixels = ReadMap(m.Image, tree && m.Channel == 'a', out var alpha);
        return MapBitmap(pixels, alpha, m.Image.PixelWidth, m.Image.PixelHeight, m.Channel, tree, m.FromXY);
    }

    private byte[] DecodeMip(Resource image, int width, int height, bool readAlpha, out byte[] alpha,
        int start = 128, int step = 1)
    {
        bool bc3 = data[image.Offset + 87] == '5';
        bool bc2 = data[image.Offset + 87] == '3';
        int block = bc2 || bc3 ? 16 : 8;
        if (MapPixels(width, height) == 0)
            throw new InvalidDataException("DDS exceeds the 8192-axis or 16777216-pixel limit.");
        long blocks = ((width + 3L) / 4) * ((height + 3L) / 4);
        long stride = (3L * width + 3) & ~3L;
        if (blocks * block > image.Size - (long)start || stride * height > int.MaxValue)
            throw new InvalidDataException("Invalid mip or RGB buffer size.");

        int cols = (width + step - 1) / step, rows = (height + step - 1) / step;
        int pixels = cols * rows;
        var bgr = new byte[3 * pixels];
        var palette = new byte[12];
        alpha = readAlpha ? new byte[pixels] : null;
        var opacity = readAlpha && bc3 ? new byte[8] : null;
        int span = Math.Max(4, step);
        for (int y = 0; y < height; y += span)
            for (int x = 0; x < width; x += span)
            {
                int p = image.Offset + start + (y / 4 * ((width + 3) / 4) + x / 4) * block;
                int color = p + block - 8;
                int a = BitConverter.ToUInt16(data, color), b = BitConverter.ToUInt16(data, color + 2);
                bool four = bc2 || bc3 || a > b;
                for (int c = 0; c < 3; c++)
                {
                    int shift = c == 0 ? 0 : c == 1 ? 5 : 11;
                    int u = Expand(a >> shift, c == 1), v = Expand(b >> shift, c == 1);
                    palette[c] = (byte)u;
                    palette[3 + c] = (byte)v;
                    palette[6 + c] = (byte)(four ? (2 * u + v) / 3 : (u + v) / 2);
                    palette[9 + c] = (byte)(four ? (u + 2 * v) / 3 : 0);
                }
                ulong alphaIndices = 0;
                if (opacity != null)
                {
                    int u = opacity[0] = data[p], v = opacity[1] = data[p + 1];
                    int steps = u > v ? 7 : 5;
                    opacity[6] = 0;
                    opacity[7] = 255;
                    for (int t = 1; t < steps; t++)
                        opacity[t + 1] = (byte)(((steps - t) * u + t * v) / steps);
                    alphaIndices = BitConverter.ToUInt64(data, p) >> 16;
                }
                uint indices = BitConverter.ToUInt32(data, color + 4);
                for (int j = 0; j < 4 && y + j < height; j += step)
                {
                    int dst = ((rows - 1 - (y + j) / step) * cols + x / step) * 3;
                    for (int i = 0; i < 4 && x + i < width; i += step)
                    {
                        int k = (int)(indices >> (8 * j + 2 * i) & 3) * 3;
                        if (alpha != null)
                            alpha[dst / 3] = bc3 ? opacity[(int)(alphaIndices >> (12 * j + 3 * i) & 7)] :
                                bc2 ? (byte)(17 * ((data[p + 2 * j + i / 2] >> (4 * (i & 1))) & 15)) :
                                (byte)(!four && k == 9 ? 0 : 255);
                        bgr[dst++] = palette[k];
                        bgr[dst++] = palette[k + 1];
                        bgr[dst++] = palette[k + 2];
                    }
                }
            }
        return bgr;

        static int Expand(int n, bool green)
        {
            n &= green ? 63 : 31;
            return green ? (n << 2) | (n >> 4) : (n << 3) | (n >> 2);
        }
    }

    private sealed class PngBuffer : MemoryStream
    {
        public override int Capacity
        {
            get => base.Capacity;
            set
            {
                const int limit = 64 * 1024 * 1024;
                if (value > limit) throw new NotSupportedException();
                // MemoryStream doubles capacity. Skip sizes that would double past the limit.
                base.Capacity = value > limit / 2 ? limit : value;
            }
        }
    }

    private static Bitmap MapBitmap(byte[] bgr, byte[] alpha, int width, int height, char channel,
        bool treeMask, bool calculateZ)
    {
        var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb) { Tag = new Size(width, height) };
        try { FillMap(bitmap, bgr, alpha, width, height, channel, treeMask, calculateZ); return bitmap; }
        catch { bitmap.Dispose(); throw; }
    }

    private static void FillMap(Bitmap bitmap, byte[] bgr, byte[] alpha, int width, int height, char channel,
        bool treeMask, bool calculateZ)
    {
        var bits = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        try
        {
            var row = new byte[width * 3];
            if (Math.Abs((long)bits.Stride) != ((row.Length + 3L) & ~3L))
                throw new InvalidDataException("Unexpected RGB stride.");
            for (int y = 0; y < height; y++)
            {
                // Both buffers use GDI+ byte order B,G,R. Never overwrite XYS.B.
                Buffer.BlockCopy(bgr, y * row.Length, row, 0, row.Length);
                if (channel != 'd')
                    for (int i = 0; i < row.Length; i += 3)
                    {
                        if (channel == 'n')
                        {
                            row[i] = 255;
                            if (calculateZ)
                            {
                                double nx = row[i + 2] / 127.5 - 1, ny = row[i + 1] / 127.5 - 1;
                                double z = Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny));
                                row[i] = (byte)Math.Floor(127.5 * (z + 1) + 0.5);
                            }
                            continue;
                        }
                        int value = channel switch
                        {
                            'a' when treeMask => 255 - alpha[y * width + i / 3],
                            'c' when treeMask => 255 - row[i],
                            's' => 255 - row[i],
                            'a' => 255 - row[i + 2],
                            'c' or 'p' => 255 - row[i + 1],
                            'i' or 'r' => row[i],
                            _ => throw new InvalidDataException("Unknown map channel.")
                        };
                        row[i] = row[i + 1] = row[i + 2] = (byte)value;
                    }
                Marshal.Copy(row, 0, IntPtr.Add(bits.Scan0, y * bits.Stride), row.Length);
            }
        }
        finally { bitmap.UnlockBits(bits); }
    }

    private int EncodeMap(Resource image, byte[] bgr, byte[] alpha, char channel,
        bool treeMask, bool calculateZ, PngBuffer output)
    {
        output.SetLength(0);
        bool full = channel == '*';
        using var bitmap = full ? PreviewImage(image, true) :
            MapBitmap(bgr, alpha, image.PixelWidth, image.PixelHeight, channel, treeMask, calculateZ);
        if (bitmap == null) throw new InvalidDataException("Image decoding failed.");
        if (full && image.Kind == "PNG")
        {
            output.Write(data, image.Offset, image.Size);
            return image.Size;
        }
        bitmap.Save(output, ImageFormat.Png);
        byte[] png = output.GetBuffer();
        int n = (int)output.Length;
        if (n < 45 || png[24] != 8 || png[25] != (full ? 6 : 2) || BitConverter.ToUInt32(png, n - 8) != 0x444E4549)
            throw new InvalidDataException("Incomplete PNG or unexpected pixel format.");
        return n;
    }

    internal static uint Crc32(byte[] data, int start, int count)
    {
        uint crc = uint.MaxValue;
        for (int j = start; j < start + count; j++)
        {
            crc ^= data[j];
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        return ~crc;
    }

    internal static string ImageConflict(byte[] data, string kind, int start, int size, string name, int pe)
    {
        if (pe == start && name?.EndsWith(".png", StringComparison.OrdinalIgnoreCase) == true)
            return $"PE at {pe} under a PNG name.";
        if (kind is not ("PNG" or "JPEG" or "DDS" or "GIF" or "BMP" or "WEBP")) return null;
        if (kind == "PNG")
        {
            CompleteImage(data, new Resource { Offset = start, Size = size, Kind = kind }, out _, out int end);
            if (end > 0 && pe >= end) return $"Additional PE at {pe} after PNG ending at {end}.";
        }
        return $"Additional PE at {pe} in {kind} data starting at {start}.";
    }

    // Signature already checked the magic and minimum header. Check framing, not decoded pixels.
    private static bool CompleteImage(byte[] data, Resource r, out string format, out int pngEnd)
    {
        pngEnd = 0;
        format = null;
        int n = r.Size;
        int B(int i) => data[r.Offset + i];
        int LE16(int i) => BitConverter.ToUInt16(data, r.Offset + i);
        int LE32(int i) => BitConverter.ToInt32(data, r.Offset + i);
        int BE16(int i) => B(i) << 8 | B(i + 1);
        int BE32(int i) => BE16(i) << 16 | BE16(i + 2);

        if (r.Kind == "DDS")
        {
            int w = LE32(16), h = LE32(12), mips = LE32(28);
            int block = LE32(84) switch { 0x31545844 => 8, 0x33545844 or 0x35545844 => 16, _ => 0 };
            if (block == 0 || w <= 0 || h <= 0 || (LE32(8) & 7) != 7 || LE32(24) != 0 || LE32(76) != 32 ||
                (LE32(80) & ~1) != 4 || (LE32(108) & 0x1000) == 0 || LE32(112) != 0) return false;
            if ((LE32(8) & 0x20000) == 0)
            {
                if (mips is not (0 or 1)) return false;
                mips = 1;
            }
            if (mips is < 1 or > 31) return false;
            long bytes = 128;
            for (int level = 0; level < mips; level++)
            {
                bytes += ((w + 3L) / 4) * ((h + 3L) / 4) * block;
                if (bytes > n || (w == 1 && h == 1 && level + 1 < mips)) return false;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            r.PixelWidth = LE32(16);
            r.PixelHeight = LE32(12);
            r.HasAlpha = block == 16 || (LE32(80) & 1) != 0;
            format = $"DDS {Latin1.GetString(data, r.Offset + 84, 4)} · {LE32(16)} × {LE32(12)}";
            return bytes == n;
        }
        if (r.Kind == "PNG")
        {
            int depth = B(24), color = B(25);
            if (BE32(16) <= 0 || BE32(20) <= 0 || BE16(26) != 0 || B(28) > 1 ||
                depth is not (1 or 2 or 4 or 8 or 16) || color is not (0 or 2 or 3 or 4 or 6) ||
                (color == 3 && depth > 8) || ((color is 2 or 4 or 6) && depth < 8)) return false;
            format = $"PNG · {BE32(16)} × {BE32(20)}";
            bool idat = false, ended = false;
            int compressed = 0, seen = 0, entries = 0;
            int declaredFrames = 0, frames = 0;
            for (int p = 8; p <= n - 12;)
            {
                int len = BE32(p), type = BE32(p + 4);
                if (len < 0 || len > n - p - 12) return false;
                for (int j = p + 4; j < p + 8; j++)
                    if (B(j) is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z')) return false;
                if ((B(p + 6) & 32) != 0) return false; // Reserved bit
                int crcAt = p + 8 + len;
                if (Crc32(data, r.Offset + p + 4, len + 4) != unchecked((uint)BE32(crcAt))) return false;
                if (type == 0x49454E44) // IEND
                {
                    if (compressed < 8 || len != 0 || frames != declaredFrames) return false;
                    r.PixelWidth = BE32(16);
                    r.PixelHeight = BE32(20);
                    r.HasAlpha = color is 4 or 6 || (seen & 0x400) != 0;
                    pngEnd = r.Offset + crcAt + 4;
                    return pngEnd == r.End;
                }
                if (type == 0x49444154) // IDAT
                {
                    if (ended || (color == 3 && entries == 0)) return false;
                    idat = true;
                    compressed += len;
                }
                else if (type == 0x504C5445) // PLTE
                {
                    if (entries != 0 || idat || color is 0 or 4 || len is < 3 or > 768 ||
                        len % 3 != 0 || (color == 3 && len / 3 > (1 << depth))) return false;
                    if ((seen & 0x700) != 0) return false; // PLTE must precede bKGD, hIST and tRNS.
                    entries = len / 3;
                }
                else if (p != 8)
                {
                    if ((B(p + 4) & 32) == 0) return false; // Duplicate IHDR or unknown critical chunk
                    if (idat) ended = true;
                    // PNG Table 7. Track singletons and their positions without allocating chunk names.
                    var (flag, size) = type switch
                    {
                        0x6348524D => (0x01, 32), // cHRM
                        0x63494350 => (0x02, 4),  // cICP
                        0x67414D41 => (0x04, 4),  // gAMA
                        0x69434350 => (0x08, len), // iCCP
                        0x6D444356 => (0x10, 24), // mDCV
                        0x634C4C49 => (0x20, 8),  // cLLI
                        0x73424954 => (0x40, color switch { 0 => 1, 4 => 2, 6 => 4, _ => 3 }), // sBIT
                        0x73524742 => (0x80, 1),  // sRGB
                        0x624B4744 => (0x100, color == 3 ? 1 : color is 0 or 4 ? 2 : 6), // bKGD
                        0x68495354 => (0x200, 2 * entries), // hIST
                        0x74524E53 => (0x400, color == 3 ? len : color == 0 ? 2 : 6), // tRNS
                        0x65584966 => (0x800, len), // eXIf
                        0x70485973 => (0x1000, 9), // pHYs
                        0x6163544C => (0x2000, 8), // acTL
                        0x74494D45 => (0x4000, 7), // tIME
                        _ => (0, len)
                    };
                    if (len != size || (seen & flag) != 0 || (entries != 0 && (flag & 0xFF) != 0) ||
                        (idat && ((flag & 0x3FFF) != 0 || type == 0x73504C54))) return false; // sPLT
                    if (flag == 0x08) // iCCP
                    {
                        int start = p + 8, sep = start;
                        while (sep < crcAt && B(sep) != 0)
                        {
                            int c = B(sep);
                            if (sep - start == 79 || c is < 32 or (> 126 and < 161) ||
                                (c == 32 && (sep == start || B(sep - 1) == 32))) return false;
                            sep++;
                        }
                        // Separator, method 0 and a nonempty zlib stream (at least 2 + 3 + 4 bytes).
                        if (sep == start || crcAt - sep < 11 || B(sep - 1) == 32 || B(sep + 1) != 0) return false;
                        int cmf = B(sep + 2);
                        if ((cmf & 15) != 8 || cmf > 0x78 || (B(sep + 3) & 32) != 0 ||
                            BE16(sep + 2) % 31 != 0) return false;
                    }
                    if (flag == 0x100 && color == 3 && B(p + 8) >= entries) return false;
                    if (flag == 0x200 && entries == 0) return false;
                    if (flag == 0x400 && (color is 4 or 6 || (color == 3 && (entries == 0 || len > entries)))) return false;
                    if (flag == 0x2000) // acTL
                    {
                        declaredFrames = BE32(p + 8);
                        if (declaredFrames <= 0) return false;
                    }
                    if (type == 0x6663544C) // fcTL
                    {
                        if (len != 26 || frames == declaredFrames || (!idat && frames != 0)) return false;
                        frames++;
                    }
                    if (type == 0x66644154 && (!idat || len < 4 || frames == 0)) return false; // fdAT
                    seen |= flag;
                }
                p = crcAt + 4;
            }
        }
        if (r.Kind == "JPEG")
        {
            bool scan = false, wideQuant = false;
            int frame = 0, precision = 0, missing = 0, huffman = 0, p = 2;
            int nonBaselineDc = 0;
            var quant = new int[4]; // Offset of each installed DQT definition
            var component = new (int Order, int Blocks, int Table, int Applied)[256];
            byte[,] levels = null;
            while (p < n)
            {
                if (B(p++) != 0xFF) return false;
                while (p < n && B(p) == 0xFF) p++;
                if (p == n) return false;
                int marker = B(p++);
                if (marker == 0xD9) return scan && missing == 0 && p == n;
                if (p > n - 2) return false;
                int len = BE16(p);
                if (len < 2 || len > n - p) return false;
                int q = p + 2, end = p + len;
                scan = false;
                if (marker is 0xC0 or 0xC1 or 0xC2)
                {
                    if (frame != 0 || len < 11 || BE16(p + 3) == 0 || BE16(p + 5) == 0) return false;
                    r.PixelWidth = BE16(p + 5);
                    r.PixelHeight = BE16(p + 3);
                    format = $"JPEG · {BE16(p + 5)} × {BE16(p + 3)}";
                    frame = marker;
                    precision = B(q);
                    if (precision != 8 && (frame == 0xC0 || precision != 12)) return false;
                    missing = B(p + 7);
                    if (len != 8 + 3 * missing || (frame == 0xC2 && missing > 4)) return false;
                    if (frame == 0xC2) levels = new byte[missing, 64];
                    int order = 0;
                    for (q = p + 8; q < end; q += 3)
                    {
                        int id = B(q), h = B(q + 1) >> 4, v = B(q + 1) & 15, t = B(q + 2);
                        if (component[id].Order != 0 || h is < 1 or > 4 || v is < 1 or > 4 || t > 3) return false;
                        component[id] = (++order, h * v, t, 0);
                    }
                }
                else if (marker is 0xDB or 0xC4)
                {
                    if (q == end) return false;
                    while (q < end)
                    {
                        int mode = B(q) >> 4, id = B(q++) & 15;
                        if (mode > 1 || id > 3) return false;
                        if (marker == 0xDB) // DQT
                        {
                            int width = mode + 1;
                            if (end - q < 64 * width) return false;
                            if (mode == 1) wideQuant = true;
                            quant[id] = q;
                            for (int j = 0; j < 64; j++, q += width)
                                if ((width == 1 ? B(q) : BE16(q)) == 0) return false;
                        }
                        else // DHT
                        {
                            if (end - q < 16) return false;
                            int symbols = 0, slots = 1;
                            for (int j = 0; j < 16; j++)
                            {
                                int count = B(q++);
                                slots = 2 * slots - count;
                                if (slots <= 0) return false; // Leave the all-ones code unused.
                                symbols += count;
                            }
                            if (symbols is < 1 or > 256 || symbols > end - q) return false;
                            if (mode == 0) // DHT may precede SOF. Track the current DC definition per destination.
                            {
                                nonBaselineDc &= ~(1 << id);
                                for (int j = 0; j < symbols; j++)
                                    if (B(q + j) > 11) nonBaselineDc |= 1 << id;
                            }
                            q += symbols;
                            huffman |= 1 << (4 * mode + id);
                        }
                    }
                }
                else if (marker == 0xDA)
                {
                    if (frame == 0 || len < 8) return false;
                    int count = B(q++), first = B(end - 3), last = B(end - 2);
                    int high = B(end - 1) >> 4, low = B(end - 1) & 15;
                    if (count > 4 || len != 6 + 2 * count) return false;
                    if (frame != 0xC2)
                    {
                        if (first != 0 || last != 63 || high != 0 || low != 0) return false;
                    }
                    else if (first > last || last > 63 || (first == 0 ? last != 0 : count != 1) ||
                        high > 13 || low > 13 || (high != 0 && high != low + 1)) return false;
                    int previous = 0, blocks = 0;
                    for (int j = 0; j < count; j++, q += 2)
                    {
                        ref var c = ref component[B(q)];
                        int dc = B(q + 1) >> 4, ac = B(q + 1) & 15;
                        if (c.Order <= previous || dc > 3 || ac > 3 || (frame == 0xC0 && (dc > 1 || ac > 1))) return false;
                        previous = c.Order;
                        blocks += c.Blocks;
                        if (quant[c.Table] == 0 || (c.Applied != 0 && (frame != 0xC2 || c.Applied != quant[c.Table]))) return false;
                        c.Applied = quant[c.Table];
                        if (first == 0 && high == 0)
                        {
                            if ((huffman & (1 << dc)) == 0 || (frame == 0xC0 && (nonBaselineDc & (1 << dc)) != 0)) return false;
                            missing--;
                        }
                        if (last > 0 && (huffman & (16 << ac)) == 0) return false;
                        if (frame != 0xC2) continue;
                        int index = c.Order - 1;
                        if (first > 0 && levels[index, 0] == 0) return false;
                        // Zero means unseen. Otherwise the next refinement must match the preceding Al.
                        for (int k = first; k <= last; k++)
                        {
                            if (levels[index, k] != (high == 0 ? 0 : high + 1)) return false;
                            levels[index, k] = (byte)(low + 1);
                        }
                    }
                    if (count > 1 && blocks > 10) return false;
                    scan = true;
                }
                else if (marker != 0xFE && marker is not (>= 0xE0 and <= 0xEF) && !(marker == 0xDD && len == 4)) return false;
                // Tables can occur before SOF. The baseline process only has DC/AC destinations 0 and 1.
                if ((precision == 8 && wideQuant) || (frame == 0xC0 && (huffman & 0xCC) != 0)) return false;
                p = end;
                if (!scan) continue;
                int start = p;
                while (p < n - 1)
                {
                    if (B(p) != 0xFF) p++;
                    else if (B(p + 1) is 0 or (>= 0xD0 and <= 0xD7)) p += 2;
                    else break;
                }
                if (start == p) return false;
            }
        }
        if (r.Kind == "GIF")
        {
            if (n < 14 || LE16(6) == 0 || LE16(8) == 0) return false;
            format = $"GIF · {LE16(6)} × {LE16(8)}";
            int Palette(int flags) => (flags & 128) == 0 ? 0 : 6 << (flags & 7);
            int global = Palette(B(10)), p = 13 + global;
            bool frame = false;
            while (p < n)
            {
                int tag = B(p++);
                if (tag == 0x3B) return frame && p == n;
                if (tag == 0x2C)
                {
                    if (p > n - 9 || LE16(p + 4) == 0 || LE16(p + 6) == 0 ||
                        LE16(p) + LE16(p + 4) > LE16(6) || LE16(p + 2) + LE16(p + 6) > LE16(8)) return false;
                    int local = Palette(B(p + 8));
                    p += 9 + local;
                    if (global + local == 0 || p > n - 2 || B(p) is < 2 or > 8 || B(p + 1) == 0) return false;
                    p++;
                    frame = true;
                }
                else if (tag == 0x21)
                {
                    if (p > n - 2) return false;
                    int label = B(p++);
                    if (label == 0xF9 && (B(p) != 4 || p > n - 6 || B(p + 5) != 0)) return false;
                    if (label == 0xFF && B(p) != 11) return false;
                    if (label is not (0xF9 or 0xFF or 0xFE)) return false;
                }
                else return false;
                while (p < n && B(p) != 0) p += 1 + B(p);
                if (p >= n) return false;
                p++;
            }
        }
        if (r.Kind == "BMP")
        {
            int w = LE32(18), bits = LE16(28);
            long h = Math.Abs((long)LE32(22));
            if (LE32(14) != 40 || LE32(10) != 54 || LE16(26) != 1 || LE32(30) != 0 ||
                bits is not (16 or 24 or 32) || w <= 0 || h == 0 || LE32(46) != 0) return false;
            format = $"BMP · {w} × {h}";
            long stride = ((long)w * bits + 31) / 32 * 4;
            if (LE32(34) != 0 && LE32(34) != n - 54) return false;
            return stride <= n && stride * h == n - 54;
        }
        if (r.Kind == "WEBP" && n >= 26 && LE32(4) == n - 8)
        {
            int len = LE32(16);
            if (len < 6 || len + (long)(len & 1) != n - 20 || ((len & 1) != 0 && B(n - 1) != 0)) return false;
            if (LE32(12) == 0x4C385056 && B(20) == 0x2F && B(24) < 32) // VP8L
            {
                int bits = LE32(21);
                format = $"WebP · {(bits & 16383) + 1} × {((bits >> 14) & 16383) + 1}";
                return true;
            }
            if (LE32(12) == 0x20385056 && len > 10 && (B(20) & 0x19) == 0x10 && // VP8
                B(23) == 0x9D && LE16(24) == 0x2A01 && (LE16(26) & 0x3FFF) != 0 && (LE16(28) & 0x3FFF) != 0)
            {
                format = $"WebP · {LE16(26) & 16383} × {LE16(28) & 16383}";
                int first = (LE32(20) & 0xFFFFFF) >> 5;
                if (first > 0 && first < len - 10) return true;
            }
        }
        return false;
    }
}
