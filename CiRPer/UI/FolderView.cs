using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Item = CrpInspector.Workshop.Item;
using static CrpInspector.CiRPer;

namespace CrpInspector;

internal sealed class FolderView
{
    private readonly Button finding = ActionButton("Next finding", Headings);
    private readonly Button inspectFile = ActionButton("Inspect CRP", Accent);
    private readonly ComboBox targets = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList,
        DrawMode = DrawMode.OwnerDrawFixed, FlatStyle = FlatStyle.Flat, BackColor = Canvas, ForeColor = Primary,
        Cursor = Cursors.Hand, AccessibleName = "CRP to inspect" };
    private readonly Panel left = new() { Dock = DockStyle.Fill, Visible = false, BackColor = Surface };
    private readonly Panel right = new() { Dock = DockStyle.Fill, Visible = false, BackColor = Surface };
    private readonly DataGridView files = new();
    private readonly RichTextBox references = Readout(), evidence = Readout(), itemTitle = Readout(), trail = Readout();
    private readonly PictureBox snapshot = new() { Dock = DockStyle.Top, SizeMode = PictureBoxSizeMode.Zoom };
    private Workshop folder;
    private Item thumbnailRequest;
    internal Item Focused { get; private set; }
    internal event Action<Item> Inspect;
    internal event Action SelectionChanged;
    private bool loadingSnapshot;

    internal FolderView(SplitContainer host, Panel summary, DataGridView grid, Font heading)
    {
        inspectFile.ForeColor = Canvas;
        finding.Dock = DockStyle.Right;
        finding.Visible = trail.Visible = false;
        finding.Click += (_, _) =>
        {
            int first = files.CurrentCell?.RowIndex ?? -1;
            for (int step = 1; step <= files.RowCount; step++)
            {
                int i = (first + step) % files.RowCount;
                if (((Item)files.Rows[i].Tag).Priority == "—") continue;
                files.CurrentCell = files[0, i];
                break;
            }
        };
        summary.Controls.AddRange(new Control[] { trail, finding });
        trail.BringToFront();
        files.Dock = DockStyle.Fill;
        files.ReadOnly = true;
        files.MultiSelect = files.RowHeadersVisible = files.EnableHeadersVisualStyles = false;
        files.AllowUserToAddRows = files.AllowUserToDeleteRows = files.AllowUserToResizeRows = false;
        files.DefaultCellStyle = grid.DefaultCellStyle.Clone();
        files.DefaultCellStyle.SelectionBackColor = Teal;
        files.ColumnHeadersDefaultCellStyle = grid.ColumnHeadersDefaultCellStyle.Clone();
        files.GridColor = Headings;
        files.BackgroundColor = Surface;
        files.BorderStyle = BorderStyle.None;
        files.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        files.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        files.RowTemplate.Height = 40;
        files.ColumnHeadersHeight = 34;
        foreach (string title in new[] { "Name", "Type", "Relationship", "Size", "Priority" })
            files.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, SortMode = DataGridViewColumnSortMode.NotSortable });
        files.Columns[3].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        files.CellPainting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 0 || files.Rows[e.RowIndex].Tag is not Item item || item.Priority == "—") return;
            int width = (int)Math.Ceiling(e.Graphics.DpiY / 4);
            if (e.CellStyle.Padding.Left < width) e.CellStyle.Padding = new Padding(width, 0, 0, 0);
            e.Paint(e.ClipBounds, e.PaintParts);
            var area = e.CellBounds;
            area.Width = e.CellStyle.Padding.Left;
            DrawIssue(e.Graphics, area, files.Font, item.Priority != "Needs review");
            e.Handled = true;
        };
        references.Dock = DockStyle.Bottom;
        references.Height = 120;
        left.Controls.AddRange(new Control[] { files, references });
        host.Panel1.Controls.Add(left);
        left.BringToFront();
        inspectFile.Dock = itemTitle.Dock = DockStyle.Top;
        itemTitle.Height = 62;
        itemTitle.Font = heading;
        right.Controls.AddRange(new Control[] { evidence, inspectFile, targets, snapshot, itemTitle });
        targets.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= targets.Items.Count) return;
            var area = e.Bounds;
            var target = targets.Items[e.Index] as Item;
            string label = targets.Items[e.Index] as string;
            if (target != null)
            {
                label = Clean(target.Name);
                if (target != Focused)
                {
                    bool confirmed = Focused.Targets[target];
                    if (!confirmed)
                    {
                        int width = 24 * targets.DeviceDpi / 96;
                        DrawIssue(e.Graphics, new Rectangle(area.X, area.Y, width, area.Height), targets.Font, false);
                        area.X += width;
                        area.Width -= width;
                    }
                    label = (confirmed ? "Related CRP" : "Possible relationship") + $" · #{target.Id} · " + label;
                }
            }
            TextRenderer.DrawText(e.Graphics, label, targets.Font, area, e.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        };
        targets.SelectedIndexChanged += (_, _) => inspectFile.Enabled = targets.SelectedItem is Item;
        right.Padding = new Padding(12);
        right.Resize += (_, _) => snapshot.Height = Math.Min(240 * right.DeviceDpi / 96, Math.Max(0, right.Height / 3));
        host.Panel2.Controls.Add(right);
        right.BringToFront();
        files.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && Focused == null) SelectFile(files.Rows[e.RowIndex].Tag as Item);
        };
        files.CurrentCellChanged += (_, _) =>
        {
            if (folder != null && Visible && files.Enabled && files.CurrentRow?.Tag is Item item && item != Focused) SelectFile(item);
        };
        void Open()
        {
            if (targets.SelectedItem is Item target) Inspect?.Invoke(target);
        }
        files.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Open(); };
        files.KeyDown += Enter;
        targets.KeyDown += Enter;
        void Enter(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter || targets.DroppedDown) return;
            e.SuppressKeyPress = true;
            Open();
        }
        inspectFile.Click += (_, _) => Open();
        snapshot.Disposed += (_, _) => { thumbnailRequest = null; snapshot.Image?.Dispose(); };
        files.DpiChangedAfterParent += (_, _) => Fit();
        files.HandleCreated += (_, _) => Fit();
    }

    private void Fit()
    {
        files.Columns[0].MinimumWidth = 72 * files.DeviceDpi / 96;
        files.Columns[0].DefaultCellStyle.Padding = new Padding(24 * files.DeviceDpi / 96, 0, 0, 0);
        targets.ItemHeight = Math.Max(targets.Font.Height, 22 * targets.DeviceDpi / 96);
        files.AutoResizeColumns(DataGridViewAutoSizeColumnsMode.AllCells);
    }

    internal bool Enabled { set => left.Enabled = right.Enabled = finding.Enabled = value; }

    internal bool Visible
    {
        get => left.Visible;
        set
        {
            var selected = Focused;
            left.Visible = right.Visible = trail.Visible = value;
            finding.Visible = value && folder.Files.Any(i => i.Priority != "—");
            if (value)
            {
                if (selected == null) files.CurrentCell = null;
                SelectFile(selected);
            }
            else
            {
                thumbnailRequest = null;
                snapshot.Image?.Dispose();
                snapshot.Image = null;
            }
        }
    }

    internal void SetSource(Workshop source)
    {
        targets.Items.Clear();
        folder = null;
        Focused = null;
        files.Rows.Clear();
        if (source.Single)
        {
            references.Clear();
            evidence.Clear();
            itemTitle.Clear();
            trail.Clear();
            return;
        }
        int high = 0, suspicious = 0, review = 0;
        foreach (var item in source.Files.OrderBy(i => i.IsCrp ? (i.Kind == "Building" ? 0 : i.Kind == "Road" ? 1 : 2) : 3)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
        {
            string priority = item.Priority;
            if (priority == "High risk") high++;
            else if (priority == "Suspicious") suspicious++;
            else if (priority == "Needs review") review++;
            string relationship = item.Skipped ? "Analysis incomplete" :
                item.Ambiguous ? "Ambiguous" : item.Targets.Count > 1 ? item.Targets.Count + " CRP targets" :
                item.Targets.Count == 1 ? (item.Targets.First().Value ? "" : "Possible · ") + item.Targets.First().Key.Name :
                priority == "Suspicious" ? "No role established" : item.CodeRole == true ? "Declared code link" :
                item.CodeRole == false ? "Embedded code link" :
                item.External != null ? "External reference" : item.Issue != null ? "Analysis incomplete" :
                item.SoundPath ? "Sound declaration" :
                item.HasCode ? "See evidence" : item.IsCrp && item.Notes.Count > 1 ? "See evidence" : "—";
            var row = files.Rows[files.Rows.Add(Clean(item.Name), item.Kind, Clean(relationship),
                item.Sha256 == null ? "—" : $"{item.Size:N0} B", priority)];
            row.Tag = item;
            if (priority != "—")
                row.DefaultCellStyle.ForeColor = row.DefaultCellStyle.SelectionForeColor = priority == "Needs review" ? Attention : Warning;
        }
        files.CurrentCell = null;
        Fit();
        trail.ForeColor = high + suspicious > 0 ? Warning : review > 0 ? Attention : Primary;
        trail.Text = Clean(source.Title) + (source.FolderId == null ? "" : "   ›   " + source.FolderId) +
            $"\n{source.Files.Count} entries    ·    {source.Files.Count(i => i.IsCrp)} CRP    ·    " +
            $"{source.Files.Sum(i => i.Sha256 == null ? 0L : i.Size):N0} B read\n" +
            $"Needs review {review}    ·    Suspicious {suspicious}    ·    High risk {high}" +
            (source.Incomplete ? "\nAnalysis incomplete · some entries or relationships could not be checked." : "");
        string external = string.Join("\n", source.Files.Where(i => i.External != null)
            .Select(i => Clean(i.Name + "   →   " + i.External)));
        references.Text = ScopeNote + (external.Length == 0 ? "" : "\nExternal Workshop references\n" + external);
        folder = source;
    }

    private async void SelectFile(Item item)
    {
        targets.Items.Clear();
        Focused = item;
        snapshot.Image?.Dispose();
        snapshot.Image = null;
        snapshot.Visible = item?.Available == true && item.PreviewSize > 0;
        if (item?.Available == true)
        {
            if (item.IsCrp) targets.Items.Add(item);
            else foreach (var target in item.Targets.Keys)
                if (target.Available) targets.Items.Add(target);
        }
        if (targets.Items.Count > 1) targets.Items.Insert(0, "Choose a CRP…");
        targets.Visible = inspectFile.Visible = targets.Items.Count != 0;
        if (targets.Items.Count != 0) targets.SelectedIndex = 0;
        itemTitle.Text = item == null ? "Folder overview" : Clean(item.Name) + "\n" + item.Kind;
        evidence.Clear();
        void Put(string text, Color color)
        {
            evidence.SelectionColor = color;
            evidence.AppendText(text + "\n");
        }
        if (item == null)
        {
            if (folder.ArchiveHash != null) Put("ZIP SHA-256  " + folder.ArchiveHash, Secondary);
            Put($"Record MD5    {folder.Matched} of {folder.Records} match\n", Primary);
            if (folder.ZipIssue != null) Put(folder.ZipIssue, Attention);
            Put("Contents", Accent);
            foreach (var group in folder.Files.GroupBy(i => i.Kind)) Put(group.Key + "    × " + group.Count(), Primary);
            Put("\nRelationships", Accent);
            foreach (var f in folder.Files.Where(i => i.Targets.Count > 0))
                Put(Clean(f.Name) + "   →   " + f.Targets.Count + " CRP", Primary);
            Put("\nSelect a file for details.", Secondary);
        }
        else
        {
            if (item.Risk != null) Put("High risk · " + Clean(item.Risk), Warning);
            if (item.Priority == "Suspicious")
                Put("Suspicious · No role in the game, a mod or an asset was established from the inspected data.", Warning);
            if (item.CodeRole == false) Put("The code link applies to an embedded image. It does not explain the whole file.", Attention);
            if (item.Possible) Put("A CRP relationship is tentative or its target is unavailable.", Attention);
            if (item.SoundPath && item.Targets.Count == 0) Put("Sound path matched without a confirmed vehicle.", Attention);
            if (item.IsCrp && item.PreviewSize == 0) Put("No verified preview available.", Secondary);
            if (item.Skipped) Put("Entry or analysis skipped in part.", Attention);
            if (item.Issue != null) Put("Analysis incomplete · " + Clean(item.Issue), Attention);
            if (item.Calls) Put("Needs review · IL findings", Attention);
            if (targets.Items.Count == 0) Put("No available local CRP target.", Secondary);
            if (item.Targets.Count != 0)
            {
                Put("\nCRP targets", Accent);
                foreach (var pair in item.Targets)
                    Put((pair.Value ? "Related CRP" : "Possible relationship") + $" · #{pair.Key.Id} · " +
                        Clean(pair.Key.Name) + (pair.Key.Available ? "" : " · unavailable"), pair.Value ? Primary : Attention);
            }
            Put("\nEvidence", Accent);
            foreach (string note in item.Notes)
                if (note != item.Risk && note != item.Issue) Put(note, Primary);
            Put($"\nEntry #{item.Id} · " + (item.Sha256 == null ? "Unavailable" : $"{item.Size:N0} B\nSHA-256  {item.Sha256}"), Secondary);
            if (item.Sample) Put("BIN retains the original bytes and any risk.", Attention);
        }
        evidence.Select(0, 0);
        evidence.ScrollToCaret();
        SelectionChanged?.Invoke();
        thumbnailRequest = snapshot.Visible ? item : null;
        if (loadingSnapshot) return;
        loadingSnapshot = true;
        try
        {
            while (thumbnailRequest != null)
            {
                var request = thumbnailRequest;
                thumbnailRequest = null;
                Bitmap result = null;
                try
                {
                    result = await Task.Run(() =>
                    {
                        using var source = request.Source();
                        return Package.Thumbnail(request.Read(source), request.PreviewStart, request.PreviewSize);
                    });
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
                    ArgumentException or NotSupportedException or System.Security.SecurityException) { }
                if (snapshot.IsDisposed || !Visible || Focused != request || thumbnailRequest != null) result?.Dispose();
                else
                {
                    snapshot.Image = result;
                    if (result == null) { snapshot.Visible = false; Put("Preview unavailable. Recheck source.", Attention); }
                }
            }
        }
        finally { loadingSnapshot = false; }
    }
}
