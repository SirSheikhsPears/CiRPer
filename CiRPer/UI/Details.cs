using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;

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

    private void Describe()
    {
        SampleButton();
        int i = grid.CurrentCell?.RowIndex ?? -1;
        if (package == null || i < 0 || i >= shown.Count)
        {
            technical.Visible = false;
            details.Text = "No resource selected.";
            return;
        }
        var r = shown[i];
        if (expandedDetails != r) expandedDetails = null;
        bool expandedInfo = expandedDetails != null;
        int technicalStart = 0;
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
            if (value.Length != 0) styles.Add((text.Length, value.Length, ink, face, label));
            text.Append(value);
        }
        void Section(string name)
        {
            Put("\t\t\n", Headings, rule);
            Put(name + "\n", Primary, bold);
            Put("\n", Primary, gap);
        }
        void Line(string label, object value, bool warning = false)
        {
            if (value == null) return;
            Put(Clean(label) + "\t", warning ? Attention : Secondary, label: true);
            Put(Clean(value.ToString()) + "\n", warning ? Attention : Primary);
        }

        string name = Clean(package.DisplayName(r));
        var shownImage = r.Type == 3 ? package.TextureImage(r) : r;
        var info = package.ImageInfo(shownImage);
        bool hasImage = info.Format != "—";
        Put((!hasImage && name.Length > 42 ? Reader.Clip(name, 42) + "…" : name) + "\n", Primary, title);
        string displayType = pe == null ? TableType(r) : type;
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
        if (r.Protected) Put(r.CanSample ? "Protected bytes · separate analysis ZIP only.\n" :
            "Protected bytes · unreliable record boundaries. Export unavailable.\n", Secondary);
        var entry = r.Entry ?? r;
        var bytes = r.Bytes;
        if (pe == null) Put(heading + "\n", AssessmentColor(r), bold);
        else if (metadata || category == "Standalone assembly") Line("Context", heading);
        var api = metadata ? pe?.Code?.Api : null;
        if (api != null && pe.Code.ApiCount > api.Count)
            Line("API relationships", $"Showing first {api.Count} of {(pe.Code.ApiIssue == null ? "" : "at least ")}{pe.Code.ApiCount}");
        if (api != null)
            foreach (var link in api)
            {
                string basis = link.Interface ? "Interface reference · " + link.Target : "Base class reference";
                Line("API relationship", $"{bytes.Library} · {basis}");
                if (!link.Interface) Line("Base class", link.Target);
            }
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
        string State(Resource item) => plan?.Saved.ContainsKey(item) == true ? "Yes" :
            selected.Contains(item) ? "Input only" : excluded.Contains(item) ? "Excluded" : "No";
        Line("Available", r.Protected ? "Excluded · protected range" : r.CanExport ? output : "No valid byte range");
        if (r.CanExport) Line("Original in ZIP", State(r));

        var relationships = package.RelationshipDetails(r, true).ToArray();
        int tableStart = text.Length;
        if (relationships.Length > 0)
        {
            Section("Resource relationships");
            if (r.Type == 4) Put("Selecting a mesh includes confirmed materials and DDS across all uses.\n", Secondary);
            bool columns = false, firstProperty = false;
            foreach (var (linkHeading, link) in package.LinkedTextures(r))
            {
                if (linkHeading != null)
                {
                    string caption = excluded.Contains(link.Material) ? linkHeading + " · Excluded" : linkHeading;
                    foreach (string part in caption.Split('\n')) Put(Clean(part) + "\n", Primary, bold);
                    columns = false;
                    firstProperty = true;
                    continue;
                }
                if (firstProperty) text.Append('\n');
                firstProperty = false;
                var img = link.Texture == null ? null : package.TextureImage(link.Texture);
                var spec = package.ImageInfo(img);
                string property = Clean(link.Property), number = link.Texture?.Index?.ToString() ?? "—";
                string format = link.Missing ?? (img == null ? "No separate image" :
                    spec.Format == "—" ? Clean(img.Kind) : spec.Format);
                string zipState = img == null ? "—" : State(img);
                bool Fits(string value, int width) => TextRenderer.MeasureText(value, grid.Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 3 < width * details.DeviceDpi / 96;
                if (compactLinks || img == null || !Fits(property, 95) || !Fits(number, 33) ||
                    !Fits(format, 82) || !Fits(spec.Resolution, 106))
                {
                    Put($"Texture2D\t{property}\nID\t{number}\nImage\t{format}\nResolution\t{spec.Resolution}\nZIP\t{zipState}\n", Primary);
                    columns = false;
                    continue;
                }
                if (!columns) Put("Texture2D\tID\tImage\tResolution\tZIP\n", Accent);
                columns = true;
                Put($"{property}\t{number}\t{format}\t{spec.Resolution}\t{zipState}\n", Primary);
            }
            foreach (string note in relationships)
                Put(Clean(note) + "\n", Secondary);
        }
        int tableEnd = text.Length;
        bool fold = relationships.Length > 0 || hasImage;
        bool fields = record != null && (r == record
            ? r.Info.ContainsKey("fields") || r.Value("root") == "UnityEngine.GameObject"
            : r.Layer == "object" && (r.Info.ContainsKey("fields") || r.Kind == "UNRESOLVED"));
        technical.Visible = fold || fields;
        technical.Text = (expandedInfo ? "− " : "+ ") + (fields ? "Stored fields" : "Technical details");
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

        if (!fold || expandedInfo)
        {
            technicalStart = text.Length;
            if (expandedInfo && fields)
            {
                Section("Stored fields");
                package.DescribeFields(r, (label, value) => Line(label, value));
            }
            if (fold)
            {
                Section("Technical details");
                Line("Record name", record?.Name);
                Line("Byte range", r.Sha256 != null ? $"[{r.Offset}, {r.End})" : "Unavailable");
                foreach (string link in package.RelationshipDetails(r, false)) Put(Clean(link) + "\n", Primary);
            }
            Section("Additional diagnostics");
            if (name.Length > 42) Line("Display name", name);
            Line("Original resource name", r.Name);
            Line("Record index", r.Index);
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
        }

        // Insert plain text once. Only the application supplies the formatting.
        details.Text = text.ToString();
        details.SelectAll();
        details.SelectionFont = grid.Font;
        details.SelectionColor = Primary;
        details.SelectionHangingIndent = 0;
        int column = 142 * details.DeviceDpi / 96;
        details.SelectionTabs = new[] { column, Math.Max(column + 1, details.ClientSize.Width - 6) };
        if (!compactLinks && tableEnd > tableStart)
        {
            details.Select(tableStart, tableEnd - tableStart);
            details.SelectionTabs = new[] { 95, 128, 210, 316 }.Select(x => x * details.DeviceDpi / 96).ToArray();
        }
        foreach (var style in styles)
        {
            details.Select(style.Start, style.Length);
            if (style.Label) details.SelectionHangingIndent = column;
            details.SelectionColor = style.Ink;
            if (style.Face != null) details.SelectionFont = style.Face;
        }
        details.Select(expandedInfo ? technicalStart : 0, 0);
        details.ScrollToCaret();
    }

}
