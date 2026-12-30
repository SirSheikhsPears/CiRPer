using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace CrpInspector;

internal sealed partial class CiRPer
{
    internal static string Clean(string s)
    {
        if (s == null) return "—";
        var text = new StringBuilder(s.Length);
        foreach (char c in s)
            text.Append(char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format ||
                c == '\u2028' || c == '\u2029' ? '�' : c);
        return text.ToString();
    }

    internal static string LabelOf(Resource r) => r.Kind switch
    {
        "DOTNET" => ".NET", "NATIVE_PE" => "Native PE", "PE_CLI" => "PE / CLI",
        "Assembly" => "Assembly (index)", _ => Clean(r.Kind)
    };

    private Resource RecordOf(Resource r) => r.Index.HasValue ? package?.Records[r.Index.Value] : null;

    private static Color AssessmentColor(Resource r) => r.Priority == 2 ? Warning : r.Priority == 1 ? Attention :
        r.Protected || r.Info.ContainsKey("assessment") || r.Value("classification") == "Unresolved content" ||
        r.Info.ContainsKey("content") || r.Info.ContainsKey("aiAssembly") ? Primary : Normal;

    private readonly HashSet<string> toggled = new();
    private bool hasLinks;
    private Dictionary<int, string> itemText;
    private readonly List<(int Start, int End, string Key)> headings = new();
    private Package.AssetCard card;

    private Package.World world;
    private readonly TextBox recordedSearch = new() { Dock = DockStyle.Bottom, Visible = false, MaxLength = 256,
        AccessibleName = "Search recorded names or Workshop IDs", BorderStyle = BorderStyle.FixedSingle,
        BackColor = Canvas, ForeColor = Primary };

    private Package.ModList[] modFields = Array.Empty<Package.ModList>();
    private Package.ModList mods => Package.SingleMod(modFields);
    private static bool ModKey(string key) => key.StartsWith("mods:", StringComparison.Ordinal);
    private readonly TreeView results = new() { Dock = DockStyle.Bottom, Visible = false, ShowLines = false,
        BackColor = Surface, ForeColor = Primary, BorderStyle = BorderStyle.None, AccessibleName = "Search results" };

    private void FilterLists()
    {
        string query = recordedSearch.Text.Trim();
        bool Match(string value) => value?.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        var nodes = results.Nodes;
        results.BeginUpdate();
        try
        {
            nodes.Clear();
            if (!toggled.Contains("used"))
            {
                foreach (var list in modFields.Where(x => toggled.Contains(x.Key)))
                {
                    var root = nodes.Add("");
                    int hits = 0;
                    for (int i = 0; i < list.Entries.Count; i++)
                    {
                        var (name, raw, id) = list.Entries[i];
                        if (id == null && name is "0" or "18446744073709551615") name = "";
                        if (!Match(name) && !Match(id)) continue;
                        if (++hits > 256) continue;
                        string label = name.Length == 0 || name == id ? "" : Clean(name) + " · ";
                        root.Nodes.Add($"[{i}] {label}{id ?? "No usable Workshop ID (stored " + raw + ")"}");
                    }
                    int visible = root.Nodes.Count;
                    root.Text = $"Field [{list.Field}] · {visible}/{hits} shown · {hits - visible} hidden by limit · " +
                        $"{list.Entries.Count - hits} filtered · {list.Count - list.Entries.Count} unread";
                    if (hits == 0) root.Nodes.Add("No matches among read entries.");
                    root.Expand();
                }
            }
            else
            {
                int shown = 0;
                foreach (var group in world.Used)
                {
                    bool numeric = char.IsDigit(group.Key[0]);
                    bool all = query.Length == 0 || numeric && Match(group.Key);
                    TreeNode parent = null;
                    foreach (string value in group)
                    {
                        if (!all && !Match(value)) continue;
                        if (++shown > 2048) { nodes.Add("More matches · narrow your search."); return; }
                        parent ??= nodes.Add((numeric ? "Workshop " : "") + group.Key + $" ({group.Count()})");
                        parent.Nodes.Add(Clean(value));
                    }
                    if (query.Length > 0) parent?.Expand();
                }
            }
            if (nodes.Count == 0) nodes.Add("No matches. Try another name or ID.");
        }
        finally { results.EndUpdate(); }
    }

    private void SaveList(string name)
    {
        bool onlyMods = name == Package.Lists[0];
        if (name != Package.Lists[1] && mods == null) return;
        if (onlyMods && mods.Ids.Length == 0) { Message("No Workshop IDs to save. " + mods.Summary); return; }
        byte[] content = onlyMods ? mods.Txt : world.Files[name];
        bool incomplete = name != Package.Lists[1] && mods.Entries.Count != mods.Count ||
            !onlyMods && world.Missing.Count != 0;
        using var dialog = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt", FileName = name,
            DefaultExt = "txt", RestoreDirectory = true, OverwritePrompt = false, DereferenceLinks = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            string path = dialog.FileName;
            if (!path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) throw new IOException();
            Package.LocalFile(path, false);
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                file.Write(content, 0, content.Length);
            string summary = onlyMods ? mods.Summary : name + (incomplete ? " · Partial read. Only readable IDs were saved." : "");
            Message("Saved " + summary, incomplete);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or System.Security.SecurityException)
        { Message("TXT not completed. Choose a new .txt name in a writable local folder.", true); }
    }

    private void PreviewWorld(string start = null)
    {
        var files = package.world.Files;
        var layers = Package.Layers.Where(files.ContainsKey).ToArray();
        int index = start == null ? 0 : Array.IndexOf(layers, start);
        if (index < 0 || layers.Length == 0) return;
        int side = layers[index] == Package.Layers[0] ? 1081 : 512;
        TexturePreview window = null;
        void MoveLayer(int step)
        {
            if (index + step < 0 || index + step >= layers.Length) return;
            index += step;
            string file = layers[index];
            string label = file switch
            {
                "NaturalResources.png" => "Natural Resources RGB",
                "FertileLand.png" => "Fertile Land",
                _ => Path.GetFileNameWithoutExtension(file)
            };
            window.BeginImage();
            Bitmap bitmap = null;
            try { bitmap = package.PreviewImage(null, true, files[file]); }
            catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException or
                IOException or InvalidDataException or NotSupportedException or OverflowException or
                System.Runtime.InteropServices.ExternalException)
            { Message("Image preview failed. Try another layer.", true); }
            catch (OutOfMemoryException) { Message("Insufficient memory. Close the preview.", true); return; }
            window.Display(bitmap, label, index > 0, index + 1 < layers.Length, sameMap: true);
        }
        using (window = new TexturePreview(Icon, new Size(side, side), MoveLayer))
        {
            MoveLayer(0);
            window.ShowDialog(this);
        }
    }

    private int DetailHit(Point point)
    {
        if (busy || headings.Count == 0 || !details.ClientRectangle.Contains(point) ||
            Control.MouseButtons == MouseButtons.Left && details.SelectionLength != 0) return -1;
        int pos = details.GetCharIndexFromPosition(point);
        var origin = details.GetPositionFromCharIndex(pos);
        if (origin.X > point.X && pos > 0) origin = details.GetPositionFromCharIndex(--pos);
        if (point.X < origin.X || point.Y < origin.Y || point.Y >= origin.Y + details.Font.Height + 4) return -1;
        foreach (var item in headings)
        {
            if (pos < item.Start) break;
            if (pos > item.End) continue;
            var next = details.GetPositionFromCharIndex(pos + 1);
            return point.X < (next.Y == origin.Y ? next.X : origin.X + details.Font.Height) ? pos : -1;
        }
        return -1;
    }

    private async void ToggleDetails(int position)
    {
        foreach (var item in headings)
            if (position >= item.Start && position <= item.End)
            {
                if (busy) return;
                if (Package.Lists.Contains(item.Key)) { SaveList(item.Key); return; }
                if (item.Key == "steam") { ShowImage(world.SteamPreview); return; }
                if (item.Key == "snapshot") { ShowImage(world.Thumbnail); return; }
                if (item.Key == "preview")
                {
                    PreviewWorld(detailOwner.Layer == "terrain" ? detailOwner.Name : null);
                    return;
                }
                if (item.Key == "add")
                {
                    foreach (string name in Package.Layers.Where(world.Files.ContainsKey)) IncludeLayer(name);
                    Replan(focus: item.Key);
                    return;
                }
                if (item.Key is "terrain" or "read")
                {
                    bool terrain = item.Key == "terrain";
                    var owner = package;
                    var previous = world;
                    busy = true;
                    UpdateCount();
                    try
                    {
                        var next = previous.Copy();
                        await Task.Run(() =>
                        {
                            if (terrain) owner.TerrainFiles(next);
                            else owner.UsedAssets(next);
                        });
                        if (IsDisposed || Disposing || package != owner || owner.world != previous) return;
                        owner.world = next;
                        if (world == previous) world = next;
                        if (terrain && next.Files.Count != previous.Files.Count) ShowRows(CurrentRow, item.Key);
                        else if (!terrain && next.Files.Count != previous.Files.Count && selected.Contains(next.Root))
                            Replan(focus: item.Key);
                        else if (details.Visible && world == next) Describe(item.Key);
                    }
                    catch (Exception error) when (error.GetBaseException() is OutOfMemoryException || error.HResult == unchecked((int)0x8007000E))
                    { Message("Insufficient memory. Free memory before retrying.", true); }
                    finally
                    {
                        busy = false;
                        if (!IsDisposed && !Disposing) UpdateCount();
                    }
                    return;
                }
                if (item.Key == "used") toggled.RemoveWhere(ModKey);
                else if (ModKey(item.Key)) toggled.Remove("used");
                if (!toggled.Add(item.Key)) toggled.Remove(item.Key);
                else if (item.Key == "properties") toggled.RemoveWhere(k => k.StartsWith("properties/", StringComparison.Ordinal));
                if (item.Key == "used" || ModKey(item.Key))
                {
                    bool any = toggled.Contains("used") || toggled.Any(ModKey);
                    results.Visible = recordedSearch.Visible = any;
                    if (any) FilterLists();
                }
                Describe(item.Key);
                return;
            }
    }

    private void Describe(string focus = null)
    {
        SampleButton();
        bool keep = focus is "terrain" or "read" or "add";
        int top = keep ? details.GetCharIndexFromPosition(Point.Empty) : 0;
        int cursor = keep ? details.SelectionStart : 0;
        headings.Clear();
        hasLinks = false;
        var r = CurrentRow;
        if (package == null || r == null)
        {
            detailOwner = null;
            world = null;
            modFields = Array.Empty<Package.ModList>();
            results.Visible = recordedSearch.Visible = false;
            results.Nodes.Clear();
            card = null;
            itemText = null;
            details.Text = "No resource selected.";
            return;
        }
        if (detailOwner != r)
        {
            toggled.Clear();
            toggled.Add("properties");
            itemText = null;
            results.Visible = recordedSearch.Visible = false;
            results.Nodes.Clear();
            recordedSearch.Clear();
            world = package.WorldOf(r);
            modFields = world?.ModFields ?? package.ModsOf(r);
            card = world?.Card ?? package.PropertiesOf(r);
            detailOwner = r;
        }
        int tableStart = 0, tableEnd = 0, caret = 0, technicalOffset = int.MaxValue;
        int[] tabs = null;
        var record = RecordOf(r);
        string partial = record?.Value("partialObject");
        bool description = r.Type == 103 && r.IsDescription && r.Error == null;
        var pe = r.PE;
        string category = r.Value("classification"), structure = r.Value("structure");
        bool metadata = r.InMetadata;
        string fileType = pe == null ? null : pe.Dll ? "DLL" : "EXE";
        string context = structure switch
        {
            "Unresolved context" when partial != null && pe == null => "Partial GameObject",
            "Unresolved context" => "Unresolved",
            _ when r.Info.ContainsKey("linkIssue") => "Unresolved",
            _ when r.Info.ContainsKey("linkedBy") => "Linked user data record",
            _ when r.Info.ContainsKey("target") => "Linked metadata source",
            _ when metadata => "Confirmed",
            _ => "Not confirmed"
        };
        string type = pe != null ? (pe.Kind == "DOTNET" ? ".NET assembly" : "PE executable") + "   ·   " + fileType :
            r.Kind switch
            {
                "UNKNOWN" or "UNRESOLVED" => "Unknown data",
                "Data" => "Raw binary", "NRBF" => "Metadata block", _ => LabelOf(r)
            };
        string heading = category switch
        {
            "Executable metadata" => "Code in asset metadata",
            "Unexpected executable content" => "Executable outside confirmed metadata",
            "Standalone assembly" => "Separate .NET assembly",
            "Invalid structure" => "Invalid resource structure",
            null or "Unresolved content" when description => "CS1 asset description",
            "Unresolved content" when partial != null => r == record ? "Partial GameObject" :
                r.Kind == "COMPONENT" ? "Component read" : r.Layer == "file" ? "Embedded file signature" : "Unresolved data",
            "Unresolved content" => "Unidentified content",
            "Uninspected content" => "Contents not fully inspected",
            "Contains PE" => "Contains executable code",
            "Asset metadata" => "Asset metadata",
            _ when r.Value("content") != null => "Unidentified content",
            _ when r.Info.ContainsKey("aiAssembly") => "External AI component",
            _ => "Standard resource"
        };
        string explanation = category switch
        {
            "Executable metadata" => "Executable data was found inside a confirmed asset metadata value. This identifies its location only.",
            "Unexpected executable content" => "PE outside a confirmed metadata value. Dependency evidence is shown separately.",
            "Standalone assembly" => "A .NET assembly occupies the entire assembly record.",
            "Invalid structure" => "The record failed a range or integrity check. See the error below.",
            null or "Unresolved content" when description => "CustomAssetMetaData recognized. Asset and user data links are checked separately.",
            "Unresolved content" when partial != null => r == record ? $"Reading stopped in record #{r.Index}." :
                r.Kind == "UNRESOLVED" ? $"This range includes the interrupted component. See record #{record.Index}." :
                $"The parent record #{record.Index} was read only in part.",
            "Unresolved content" => "The content or its context could not be fully resolved. Check the details below.",
            "Uninspected content" => "Inspection was incomplete. Some content may remain unidentified.",
            "Contains PE" => "This resource contains executable data. Use PE / .NET to inspect each file.",
            "Asset metadata" => "Asset metadata was identified. This does not rule out scripts or other code.",
            _ when r.Info.ContainsKey("aiAssembly") => "The GameObject declares this component. Its fields were read from the CRP.",
            _ => r.Value("content") ?? (r.Layer == "file" ? "This file is stored inside a larger block. Export it separately to keep just its bytes." :
                r.Kind == "Texture2D" ? "This BIN includes the full texture record and its settings." :
                r.Kind == "Mesh" ? "This record stores model geometry, including vertices and triangles." :
                r.Kind == "ColossalFramework.Importers.Image" ? "This BIN includes the full serialized image record." :
                r.Kind == "Material" ? "This record describes a shader, its settings and any texture references." :
                "CiRPer lists this resource by its format or package type.")
        };

        using var title = new Font(Font.FontFamily, 12, FontStyle.Bold);
        using var bold = new Font(Font.FontFamily, 10, FontStyle.Bold);
        using var rule = new Font(Font.FontFamily, 8, FontStyle.Strikeout);
        using var gap = new Font(Font.FontFamily, 3);
        var text = new StringBuilder();
        var styles = new List<(int Start, int Length, Color Ink, Font Face, bool Label)>();
        void Put(string value, Color ink, Font face = null, bool label = false)
        {
            if (value.Length != 0 && (ink != Primary || face != null || label))
                styles.Add((text.Length, value.Length, ink, face, label));
            text.Append(value);
        }
        void Section(string name)
        {
            Put("\t\t\n", Headings, rule);
            Put(name + "\n", Primary, bold);
            Put("\n", Primary, gap);
        }
        int column = Math.Min(170 * details.DeviceDpi / 96, Math.Max(90, details.ClientSize.Width / 2));
        string Tab(string label) => TextRenderer.MeasureText(label, grid.Font).Width < column ? "\t" : "\n";
        void Line(string label, object value, bool warning = false)
        {
            if (value == null) return;
            Put(Clean(label) + (text.Length >= technicalOffset ? "\t" : Tab(label)), warning ? Attention : Secondary, label: true);
            Put(Clean(value.ToString()) + "\n", warning ? Attention : Primary);
        }

        string name = Clean(package.DisplayName(r));
        var shownImage = r.Layer == "record" ? package.TextureImage(r) ?? r : r;
        var info = package.ImageInfo(shownImage);
        bool hasImage = info.Format != "—";
        void Link(string key, string label, bool primary = false)
        {
            int start = text.Length;
            if (focus == key) caret = start;
            Put(label, primary ? Primary : ReaderBlue, bold);
            headings.Add((start, text.Length - 1, key));
        }
        bool Disclosure(string key, string label, bool nested = false)
        {
            bool open = toggled.Contains(key) != key.StartsWith("properties/", StringComparison.Ordinal);
            if (nested) Put("    ", Primary);
            Link(key, (open ? "▼  " : "▶  ") + Clean(label), !nested);
            if (mods != null && key == mods.Key)
            {
                Put("    ", Primary);
                Link(Package.Lists[0], "Export mods to TXT");
            }
            Put("\n", Primary);
            Put("\n", Primary, gap);
            return open;
        }
        string displayType = pe == null ? TableType(r) : type;
        bool simulation = r == world?.Source;
        string kind = simulation ? displayType : r.Layer == "terrain" ? "Terrain image" :
            pe != null ? "Executable" : card.Kind ?? (hasImage ? "Image" : r.Kind switch
        {
            "Mesh" => "Mesh", "Material" => "Material", "Texture2D" => "Texture",
            "UNRESOLVED" or "UNKNOWN" => "Unidentified data", _ => "Resource"
        });
        Put(kind.ToUpperInvariant(), ReaderBlue, bold);
        Put("\tDETAILS\n", Secondary);
        int headerEnd = text.Length;
        Put(Clean(card.Title ?? (card.Kind != null || r.Layer == "object" ? kind : Package.Caption(name) ?? kind)) + "\n", Primary, title);
        Put("\t\t\n", Headings, rule);
        bool first = true;
        void Feature(string label, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            Put(Clean(label) + Tab(label), Secondary, label: true);
            Put(Clean(value) + "\n", first ? Accent : Primary, first ? bold : null);
            Put("\n", Primary, gap);
            first = false;
        }
        if (r.Layer == "terrain")
        {
            var source = package.world;
            Feature("Generated from", $"{source.Card.Title} · {source.Card.Kind} simulation data #{source.Source.Index}");
            bool height = r.Name == Package.Layers[0];
            Feature("Resolution", height ? "1081 × 1081 px" : "512 × 512 px");
            Feature("Format", height ? "PNG · 16-bit grayscale" : r.Name == Package.Layers[1] ? "PNG · 24-bit RGB" : "PNG · 8-bit grayscale");
            Feature("Size", $"{r.Size:N0} bytes");
            Link("preview", "Texture Preview");
            Put("\n", Primary);
            Render();
            return;
        }
        var entry = r.Entry ?? r;
        var bytes = r.Bytes;
        var api = metadata ? pe?.Code?.Api : null;
        if (pe != null)
        {
            Feature("Context", pe.Code?.GameApi == null ? heading : heading + " · Cities: Skylines API reference");
            if (api != null)
            {
                string parent = api.FirstOrDefault(x => !x.Interface).Target;
                string contract = api.FirstOrDefault(x => x.Interface).Target;
                string relation = pe.Code.ApiCount == 1 && pe.Code.ApiIssue == null
                    ? (parent == null ? "Interface reference" : "Base class reference")
                    : $"Links found · {(pe.Code.ApiIssue == null ? "" : "at least ")}{pe.Code.ApiCount}";
                Feature("API relationship", bytes.Library.Split(',')[0] + " · " + relation);
                if (parent != null) Feature("Base class", parent.Substring(parent.LastIndexOf('.') + 1));
                if (contract != null) Feature("Interface", contract.Substring(contract.LastIndexOf('.') + 1));
            }
            if (metadata)
            {
                string key = Package.Caption(r.Value("key") ?? entry.Value("sourceBlock") ?? entry.Name);
                Feature("Metadata", bytes?.Ambiguous == true ? "Multiple field declarations" :
                    r.Value("scripted") == "True" ? "Scripted Flags" + (key == null ? "" : " · " + key) : key);
                if (api == null && bytes?.Ambiguous != true)
                    Feature("Declared library", Package.Caption((bytes == null ? entry.Library : bytes.Library)?.Split(',')[0]));
            }
            if (pe.Name == null) Feature("File type", fileType);
            else Feature("Assembly", $"{fileType} · Version {pe.Version}");
        }
        else
        {
            if (simulation) Feature("Linked metadata", $"#{world.Root.Index} · {world.Root.Name}");
            foreach (var row in card.Summary)
                if (!simulation || row.Label == "City") Feature(row.Label, row.Value);
            if (r == world?.Root && world.SteamPreview != null && world.Thumbnail != null)
            {
                Link("steam", "Show Steam Preview");
                Put("    ", Primary);
                Link("snapshot", "Show Thumbnail / Snapshot");
                Put("\n", Primary);
            }
            if (r.Info.ContainsKey("containsPE")) Feature("Content", "Contains executable code");
        }
        if (hasImage)
        {
            Feature("Resolution", info.Resolution);
            Feature("Format", info.Format);
        }
        if (first && r.Kind == "Mesh")
        {
            Feature("Vertices", r.Value("vertices"));
            Feature("Triangles", r.SourceTriangles?.ToString("N0"));
            Feature("Sub-meshes", r.Value("subMeshes"));
        }
        if (first && r.Kind == "Material") Feature("Settings", r.Value("properties"));
        if (first) Put("No confirmed properties for this selection.\n", Secondary);

        var notices = new HashSet<string>();
        void Notice(string message, bool high = false)
        {
            if (notices.Add(message)) Put(Clean(message) + "\n", high ? Warning : Attention, bold);
        }
        void Review(Resource item)
        {
            if (item == null) return;
            if (item.Danger != null)
                Notice(item.Danger.Contains("under a PNG name") ? "High risk · An executable has a PNG name." :
                    item.Danger.Contains("after PNG") ? "High risk · Executable code follows the PNG image." :
                    "High risk · Executable code is embedded in image data.", true);
            var inspectionResult = item.PE?.Code;
            if (item.Check is string check)
            {
                if (check.StartsWith("High risk", StringComparison.Ordinal))
                    Notice("High risk · No confirmed connection to the game, mod or asset.", true);
                else if (check.StartsWith("Analysis incomplete · Duplicate full assembly identity", StringComparison.Ordinal))
                    Notice("Multiple assemblies share the same identity.");
                else if (check.EndsWith("Ambiguous local target.", StringComparison.Ordinal))
                    Notice("More than one local library matches a dependency.");
                else if (check.EndsWith("Local identity mismatch.", StringComparison.Ordinal) ||
                    check.StartsWith("Analysis incomplete · Incompatible declaration from", StringComparison.Ordinal))
                    Notice("A local library does not match the requested version or identity.");
                else if (check.StartsWith("Analysis incomplete · No confirmed TypeDef for", StringComparison.Ordinal) ||
                    check.StartsWith("Analysis incomplete · Unresolved declaration from", StringComparison.Ordinal))
                    Notice("An asset declaration could not be matched to a unique local implementation.");
                else if ((inspectionResult?.GraphIssue ?? inspectionResult?.ImportIssue ?? inspectionResult?.HintIssue) is string issue)
                    Notice(issue);
                else if (item.Warning == null && inspectionResult?.Incomplete != true && inspectionResult?.ApiIssue == null)
                    Notice(check.EndsWith("no graph result.", StringComparison.Ordinal) ? "No dependency analysis is available for this file." :
                        "A library dependency could not be confirmed.");
            }
            if (item.Error != null) Notice(item.Error);
            if (item.Warning != null || item.Value("warning") != null)
                Notice(item.PE?.Warning ?? "Some content could not be read.");
            if (item.Value("review") == "No confirmed local userDataRef chain")
                Notice("No link to an asset description was confirmed.");
            if (item.AssetIssue != null || item.Value("assetAddress") != null) Notice("The linked asset could not be confirmed. Showing the description only.");
            if (item.Value("linkIssue") != null) Notice("The mod data link could not be confirmed.");
            if (item.Info.ContainsKey("partialPE")) Notice("Possible executable content could not be confirmed.");
            if (item.Info.ContainsKey("scan")) Notice("The scan did not cover all content.");
            if (item.Info.ContainsKey("assetLinksPartial") || item.Info.ContainsKey("resourceReferencesPartial"))
                Notice("Some resource links could not be confirmed.");
            if (inspectionResult?.Calls > 0) Notice("Code references · " + CodeInspection.Describe(inspectionResult.Operations));
            if (inspectionResult?.Incomplete == true) Notice("Code inspection is incomplete.");
            if (inspectionResult?.ApiIssue != null) Notice("Some API relationships could not be checked.");
            if (item.Layer == "gap") Notice("Data was found outside the package index.");
            if (item.Value("review") == "Container interior not inspected" && item.Issue != null)
                Notice("The contents of this container were not inspected.");
            if (item.Type == 51 && item.Value("review") != null) Notice("The complete assembly could not be confirmed.");
        }
        Review(r);
        if (record != r) Review(record);
        if (card.Data != record) Review(card.Data);
        if (card.Info != r) Review(card.Info);
        if (card.AI != r) Review(card.AI);
        if (card.Model != record) Review(card.Model);
        if (hiddenIssues.TryGetValue(r, out var hidden))
        {
            Notice("Expand the selected row to review the flagged content.", hidden.Priority == 2);
            Review(hidden);
        }
        foreach (var message in card.Notices) Notice(message);
        if (r.Protected) Put(r.CanSample ? "Export · Separate sample ZIP only.\n" : "Export unavailable · Uncertain boundaries.\n", Secondary);
        Put("\t\t\n", Headings, rule);
        if (!simulation && card.Kind != null && Disclosure("properties", "Properties"))
        {
            if (card.Rows.Count == 0) Put("No additional settings were confirmed.\n", Secondary);
            foreach (var group in card.Rows.GroupBy(x => x.Group).OrderBy(g =>
                g.Key is "Asset description" or "Asset references" or "Recorded model statistics" or
                    "Asset information" or "Connections" or "Mod data" or "Package links"))
            {
                if (!Disclosure("properties/group:" + group.Key, group.Key, true)) continue;
                string last = null;
                foreach (var field in group)
                {
                    if (field.Source != last && field.Source != group.Key)
                        Put(field.Source + "\n", Secondary, bold);
                    last = field.Source;
                    Line(field.Label, field.Value);
                }
                Put("\n", Primary, gap);
            }
            // One plain-text block per element instead of styling each field through RichEdit.
            void ShowItem(string itemKind, int start, int size)
            {
                itemText ??= new();
                if (!itemText.TryGetValue(start, out var block))
                {
                    var lines = new StringBuilder();
                    package.DescribeItem(itemKind, start, size, (label, value) =>
                        lines.Append(label).Append('\t').Append(Clean(value)).Append('\n'));
                    itemText[start] = block = lines.ToString();
                }
                text.Append(block);
            }
            package.DescribeItems(card, label => Disclosure("properties/items:" + label, label, true), ShowItem);
        }
        if (modFields.Length > 0)
        {
            if (modFields.Length > 1) Notice("Multiple recorded lists. Mods and combined TXT are unavailable.");
            foreach (var list in modFields)
            {
                if (list.Count == null) { Notice($"Recorded mods · field [{list.Field}] · {list.Issue}"); continue; }
                if (Disclosure(list.Key, $"Recorded mods ({list.Count}) · Field [{list.Field}]"))
                    Put($"Search by name or Workshop ID. Confirmed bytes at +{list.Start} · {list.Size} B.\n", Secondary);
                Put(list.Summary + (mods == null ? " for ID selection.\n" : " in TXT.\n"), Secondary);
                if (list.Issue != null) Notice(list.Issue + " Only complete entries are available.");
            }
            Put("Recorded when saved. This list does not prove which mods are required.\n", Secondary);
        }
        else if (r.Type is 100 or 101 or 103)
        {
            if (r.ModFields != null || r.Warning != null || r.Error != null || r.Protected || r.Info.ContainsKey("linkIssue"))
                Notice("Recorded mods unavailable. The list is incomplete or ambiguous. Try an intact copy.");
            else Line("Recorded mods", "Not recorded");
        }
        if (world != null)
        {
            if (world.HeaderError != null) Notice(world.HeaderError);
            else if (world.Source != null)
            {
                if (world.Used == null) Disclosure("read", "Read used assets");
                else if (!world.Read) Notice("Used assets unavailable. No supported section could be read.");
                else
                {
                    if (world.Names != 0)
                    {
                        if (Disclosure("used", $"Used assets ({world.Names}) · {world.Ids} Workshop IDs"))
                            Put("Search below by name or Workshop ID. Expand a group to see full names.\n", Secondary);
                    }
                    else Line("Used assets", world.Missing.Count == 0 ? "0 in supported sections" : "None confirmed yet");
                    if (world.Files.ContainsKey(Package.Lists[1]))
                    {
                        Link(Package.Lists[1], "Export assets to TXT");
                        Put("\n", Primary);
                    }
                    if (world.Files.ContainsKey(Package.Lists[2]))
                    {
                        Link(Package.Lists[2], "Export mods and assets to TXT");
                        Put("\n", Primary);
                    }
                    if (world.Missing.Count != 0) Notice("Partial list. Only confirmed entries are included.");
                    Put("Only direct uses found in this save. Other assets may still be needed.\n", Secondary);
                }
                if (world.Problems != null)
                    foreach (var problem in world.Problems) Notice(problem.Category + " · " + problem.Reason);
                int available = Package.Layers.Count(world.Files.ContainsKey);
                if (available < Package.Layers.Length)
                    Disclosure("terrain", world.Errors.Count == 0 ? "Load terrain & resources" : "Retry missing images");
                if (world.Errors.Count > 0)
                    Notice("These images could not be read or created. Retry missing images · " + string.Join(", ", world.Errors.Keys));
                if (available != 0)
                {
                    Put("Preview does not select images. Importing the combined image may change resource placement.\n", Secondary);
                    Disclosure("preview", $"Preview ({available})");
                    int chosenLayers = world.Included.Count(UsesLayer);
                    if (available > chosenLayers) Disclosure("add", "Add to ZIP");
                    if (chosenLayers > 0) Put("Choose individual images in ZIP Contents.\n", Secondary);
                    if (world.Version < 223) Put("This older save uses water for the shore layer.\n", Secondary);
                }
            }
            if (Package.Lists.Any(world.Files.ContainsKey))
                Put("For TXT in ZIP, select the metadata record. Choose individual lists in ZIP Contents.\n", Secondary);
        }
        string State(Resource item) => plan?.Saved.ContainsKey(item) == true ? "Yes" :
            selected.Contains(item) || plan?.Inputs.Contains(item) == true ? "Input only" : excluded.Contains(item) ? "Excluded" : "No";
        var relationships = package.RelationshipDetails(r, true).ToArray();
        tableStart = text.Length;
        hasLinks = relationships.Length > 0;
        if (hasLinks)
        {
            Section("Resource relationships");
            if (r.Type == 4) Put("Selecting a mesh includes confirmed materials and DDS across all uses.\n", Secondary);
            using var surface = details.CreateGraphics();
            // All groups use the same tab stops, including incomplete texture rows.
            void Row(string property, string id, string image, string resolution, string state, Color ink)
            {
                tabs ??= new int[4];
                void Measure(int index, string cell)
                {
                    int width = TextRenderer.MeasureText(surface, cell, grid.Font, Size.Empty,
                        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                    tabs[index] = Math.Max(tabs[index], width + 12 * details.DeviceDpi / 96);
                }
                Measure(0, property);
                Measure(1, id);
                Measure(2, image);
                Measure(3, resolution);
                Put($"{property}\t{id}\t{image}\t{resolution}\t{state}\n", ink);
            }
            bool columns = false;
            foreach (var (linkHeading, link) in package.LinkedTextures(r))
            {
                if (linkHeading != null)
                {
                    string caption = excluded.Contains(link.Material) ? linkHeading + " · Excluded" : linkHeading;
                    foreach (string part in caption.Split('\n')) Put(Clean(part) + "\n", Primary, bold);
                    columns = false;
                    continue;
                }
                if (!columns)
                {
                    text.Append('\n');
                    Row("Texture2D", "ID", "Image", "Resolution", "ZIP", Accent);
                    columns = true;
                }
                var img = link.Texture == null ? null : package.TextureImage(link.Texture);
                var spec = package.ImageInfo(img);
                string property = Clean(link.Property), number = link.Texture?.Index?.ToString() ?? "—";
                string format = link.Missing ?? (img == null ? "No separate image" :
                    spec.Format == "—" ? img.Kind : spec.Format);
                string zipState = img == null ? "—" : State(img);
                Row(property, number, Clean(format), spec.Resolution, zipState, Primary);
            }
            foreach (string note in relationships)
                Put(Clean(note) + "\n", Secondary);
        }
        tableEnd = text.Length;
        if (!Disclosure("technical", "Technical details"))
        {
            Render();
            return;
        }
        technicalOffset = text.Length;
        Put((!hasImage && name.Length > 42 ? Reader.Clip(name, 42) + "…" : name) + "\n", Primary, title);
        if (hasImage)
        {
            Line("Resolution", info.Resolution);
            Line("Format", info.Format);
            Line("Size", $"{shownImage.Size:N0} bytes");
        }
        else Put(displayType + (r.Sha256 != null ? $"   ·   {r.Size:N0} B" : "") + "\n", Secondary);
        Section("Assessment");
        if (r.Danger != null) Put("High risk · " + Clean(r.Danger) + "\n", Warning, bold);
        if (r.Check != null) Put(Clean(r.Check) + "\n", AssessmentColor(r), bold);
        if (hiddenIssues.TryGetValue(r, out var child))
        {
            string reason = child.Danger ?? child.Check ?? child.Issue ?? child.PE?.Code?.Summary;
            Put(Clean($"Expand for {child.Name} · {reason}") + "\n", AssessmentColor(child), bold);
        }
        if (pe == null) Put(heading + "\n", AssessmentColor(r), bold);
        if (api != null && pe.Code.ApiCount > api.Count)
            Line("API relationships", $"Showing first {api.Count} of {(pe.Code.ApiIssue == null ? "" : "at least ")}{pe.Code.ApiCount}");
        void Declarations(string label)
        {
            if (bytes is { Ambiguous: false, Owner: { Length: > 0 } owner, Field: { Length: > 0 } })
                Line(label, (bytes.Reachable ? "Field · " : "Declared field · ") +
                    owner.Substring(owner.LastIndexOf('.') + 1) + "." + bytes.Field);
            if (bytes?.Ambiguous == true) Line(label, "Multiple field declarations");
            string library = bytes == null ? entry.Library : bytes.Ambiguous ? null : bytes.Library;
            if (!string.IsNullOrEmpty(library)) Line(label, "Library · " + library);
        }
        if (metadata) Declarations("Metadata");
        if (pe?.Name != null) Line("Assembly", $"{pe.Name} · {r.Size:N0} B");
        if (category == "Unexpected executable content")
            Line("Location", "No confirmed metadata link");
        if (pe?.Code is CodeInspection inspection)
            Put(Clean(inspection.Summary) + "\n", inspection.Calls > 0 || inspection.Incomplete ? Attention : Primary, bold);
        Put("\n", Primary, gap);
        text.Append(Clean(explanation)).Append('\n');
        Line("Error", r.Error, true);
        string resourceWarning = r.Warning ?? (partial != null && r != record && r.Layer == "object" && r.Kind == "UNRESOLVED"
            ? null : r.Value("warning"));
        Line("Warning", resourceWarning, true);
        if (record != null && record != r)
        {
            Line("Record error", record.Error, true);
            if (partial == null && record.Warning != resourceWarning) Line("Record warning", record.Warning, true);
            Line("Record link", record.Value("linkIssue"), true);
        }
        Line("Link issue", r.Value("linkIssue"), true);
        Line("Scan", r.Value("scan"), true);
        Line("Review", r.Value("review"), !(metadata && r.Kind == "GZIP"));

        if (pe != null)
        {
            Section("Code inspection");
            if (pe.Code is CodeInspection code)
            {
                Put(Clean(code.Coverage) + "\n", Secondary);
                foreach (string line in code.Details) Put(Clean(line) + "\n", Primary);
            }
            else if (pe.Kind == "NATIVE_PE")
                Put("Native executable. .NET code inspection does not apply.\n", Secondary);
            else Put("Code inspection incomplete. CLI metadata could not be resolved.\n", Attention);
            Line("Declared CS1 API", pe.Code?.GameApi);
            Line("Dependency tables", pe.Code?.GraphIssue, true);
            if (package.Origin.Owner.Single)
            {
                Section("Package dependency evidence");
                Put(string.Join("\n", package.Origin.Notes) + "\n", Secondary);
            }
        }

        if (r.Layer == "record" && r.Type == 3 && r.Index is int id)
        {
            string hint = package.TextureImage(r) is not Resource image ? "No separate image confirmed." :
                image.Protected ? "Protected image." : !image.CanExport ? "The image has no valid byte range." :
                !expandable.Contains(id) ? "Clear Search and use Files to select the image separately." :
                expanded.Contains(id) ? "Select the image row below for the image alone." :
                "Use the arrow to reveal the separate image row.";
            Put(hint + "\n", Secondary);
        }

        Section("Resource information");
        Line("Resource", r.Layer == "record" ? "Package record" : r.Layer == "file" ? "Embedded file" : type);
        Line("Format", displayType);
        string output = package.ImageSuffix(r) is string suffix ? $"Original {suffix}" :
            "Original bytes (.bin)";
        if (r.Layer == "record" && r.Type is 2 or 4 && !r.NeedsReview)
            output += r.Type == 4 ? " + optional OBJ if supported" : " + optional material info (JSON) if supported";
        Line("Available", r.Protected ? "Excluded · protected range" : r.CanExport ? output : "No valid byte range");
        if (r.CanExport) Line("Original in ZIP", State(r));

        bool fold = hasLinks || hasImage;
        bool fields = record != null && (r == record
            ? r.Info.ContainsKey("fields") || r.Value("root") == "UnityEngine.GameObject"
            : r.Layer == "object" && (r.Info.ContainsKey("fields") || r.Kind == "UNRESOLVED"));
        Section("Technical information");
        Line("Content type", pe == null ? type : (pe.Kind == "DOTNET" ? ".NET " : "PE ") + fileType);
        Line("Metadata context", context, context == "Unresolved");
        if (!metadata) Declarations("NRBF");
        if (api != null)
            foreach (var link in api)
                Line(link.Interface ? "Interface link" : "Base class link", $"{link.Source} → {link.Target}");
        if (description)
        {
            if (r.Prefab == null) Line("Asset link", r.AssetIssue ?? r.Value("assetAddress") ?? "No named assetRef", r.AssetIssue != null);
            if (!r.Info.ContainsKey("linkIssue")) Line("User data", r.Value("target") ?? "No named userDataRef");
        }
        if (r.Value("dictionary") != null) Line("Dictionary entries", r.Value("keys"));
        if (record?.SourceCount > 1) Line("Metadata sources", record.SourceCount);
        else if (record?.Prefab is Resource prefab)
            Line("Prefab", $"#{prefab.Index} · {prefab.Value("name")}");
        if (r.Info.ContainsKey("valueRange"))
        {
            Line("Key", entry.Value("sourceBlock") ?? entry.Name);
            string extent = pe == null ? "" :
                r.Offset == entry.Offset && r.End == entry.End ? " · Full value" : " · Part of value";
            Line("Value", $"{r.Value("valueRange")} · {entry.Size:N0} B" + extent);
        }
        if (bytes != null)
        {
            int start = entry.Offset + bytes.Offset;
            Line("Byte array", $"#{bytes.Id} · [{start}, {start + bytes.Size}) · {bytes.Size:N0} B");
        }
        Line("Source block warning", r.Entry?.Warning, true);
        if (r.Layer == "gap") Line("Review", "Range outside the index", true);
        if (r.Info.ContainsKey("resourceReferencesPartial"))
            Line("Review", "Resource references incomplete", true);
        if (r.Info.ContainsKey("assetLinksPartial"))
            Line("Review", "Asset links incomplete", true);
        Line("PE / CLI structure", pe?.Kind switch
        {
            "DOTNET" => "PE and CLI recognized", "PE_CLI" => "PE recognized, CLI unresolved",
            "NATIVE_PE" => "PE recognized, no CLI declared",
            _ => r.Info.ContainsKey("partialPE") ? "Unconfirmed PE signature" :
                r.Info.ContainsKey("containsPE") ? "See embedded images" : "—"
        }, pe?.Kind == "PE_CLI" || r.Info.ContainsKey("partialPE"));
        Line(record == r ? "Record" : "Parent record", record == null ? "Outside the index" :
            fold ? $"#{r.Index}" : $"#{r.Index} {record.Name}");
        string md5 = record?.Value("md5"), stored = record?.Value("stored");
        bool compared = md5 != null && stored != null;
        bool mismatch = compared && !string.Equals(md5, stored, StringComparison.OrdinalIgnoreCase);
        Line("Record MD5", !compared ? "Not checked" : mismatch ? "Mismatch" : "Matches", mismatch);
        Line("Format", pe == null ? r.Kind : $"{pe.Format} · 0x{pe.Machine:X4} · {fileType}");
        if (r.CanExport && r.Error == null) Line("Source triangles", r.SourceTriangles);
        Line("Size", r.Sha256 != null ? $"{r.Size:N0} B" : "Unavailable");
        if (!fold) Line("Byte range", r.Sha256 != null ? $"[{r.Offset}, {r.End})" : "Unavailable");
        Line("Review", pe?.Code?.ApiIssue, true);
        Line("PE candidate at", r.Value("partialPE"), true);

        Section("Identification");
        if (r.Value("aiAssembly") is string aiAssembly)
        {
            Line("Component type", r.Name);
            Line("Declared assembly", aiAssembly);
            Line("Declared version", r.Value("aiVersion"));
        }
        Line("Module", pe?.ModuleName);
        Line("Version", pe?.Version);
        Line("SHA-256", r.Sha256);
        Line("Record MD5", md5, mismatch);
        Line("Stored MD5", stored, mismatch);
        Line("MVID", pe?.Mvid);
        if (pe?.References.Length > 0)
        {
            Put($"References ({pe.References.Length})\n", Secondary, bold);
            foreach (var reference in pe.References) text.Append(Clean(reference)).Append('\n');
        }

        if (fields)
        {
            Section("Stored fields");
            package.DescribeFields(r, (label, value) => Line(label, value));
        }
        if (card.AI != null && card.AI != r)
        {
            Line("AI component", card.AI.Name);
            Line("Declared assembly", card.AI.Value("aiAssembly"));
            Line("Declared version", card.AI.Value("aiVersion"));
        }
        if (card.Model != null && card.Model != record)
        {
            Section("Linked object");
            Line("Asset", $"#{card.Model.Index} · {card.Model.Name}");
            package.DescribeFields(card.Model, (label, value) => Line(label, value));
        }
        if (card.Data != null && card.Data != record)
        {
            Section("Linked mod data");
            package.DescribeFields(card.Data, (label, value) => Line(label, value));
        }
        if (fold)
        {
            Line("Record name", record?.Name);
            Line("Byte range", r.Sha256 != null ? $"[{r.Offset}, {r.End})" : "Unavailable");
            foreach (string link in package.RelationshipDetails(r, false)) Put(Clean(link) + "\n", Primary);
        }
        Section("Additional diagnostics");
        if (name.Length > 42) Line("Display name", name);
        Line("Original resource name", r.Name);
        Line("Record index", r.Index);
        if (world?.Version > 0) Line("Simulation version", world.Version);
        if (world != null)
            foreach (var error in world.Errors) Line(error.Key, error.Value, true);
        Line("Original object name", record?.Value("name"));
        Line("Kind / layer", r.Kind + " · " + r.Layer);
        if (pe != null && r.Value("scripted") == "True")
            Line("Path label", r.Value("roadBuilderNames") == "True" ? "Road Builder name set" : "ExpressionWrapper");
        foreach (var pair in r.Info)
            if (pair.Key is ("resourceReferences" or "assetLinks") && pair.Value is List<string[]> references)
            {
                foreach (var reference in references) Line("Reference", string.Join(" · ", reference));
            }
            else if (pair.Key is not ("assessment" or "warning" or "review" or "linkIssue" or "scan" or "partialPE" or
                "aiAssembly" or "aiVersion" or "partialObject" or "unsupportedField" or "assetAddress") && !(description && pair.Key == "target") &&
                !(pair.Key == "keys" && r.Value("dictionary") != null))
                Line(pair.Key, pair.Value ?? "—");

        Render();

        void Render()
        {
            // Insert plain text once. Only the application supplies the formatting.
            details.WordWrap = tabs == null;
            details.Text = text.ToString();
            details.SelectAll();
            details.SelectionFont = grid.Font;
            details.SelectionColor = Primary;
            details.SelectionHangingIndent = 0;
            details.SelectionTabs = new[] { column, Math.Max(column + 1, details.ClientSize.Width - 6) };
            int edge = details.ClientSize.Width - TextRenderer.MeasureText("DETAILS", grid.Font).Width - 8;
            details.Select(0, headerEnd);
            details.SelectionTabs = new[] { Math.Max(1, edge) };
            if (tabs != null)
            {
                details.Select(tableStart, tableEnd - tableStart);
                for (int i = 1; i < tabs.Length; i++) tabs[i] += tabs[i - 1];
                details.SelectionTabs = tabs;
            }
            foreach (var style in styles)
            {
                details.Select(style.Start, style.Length);
                if (style.Label) details.SelectionHangingIndent = column;
                details.SelectionColor = style.Ink;
                if (style.Face != null) details.SelectionFont = style.Face;
            }
            if (keep)
            {
                details.Select(details.TextLength, 0);
                details.ScrollToCaret();
            }
            details.Select(keep ? Math.Min(top, details.TextLength) : caret, 0);
            details.ScrollToCaret();
            if (keep) details.Select(Math.Min(cursor, details.TextLength), 0);
        }
    }

}
