namespace CrpInspector;

internal sealed partial class CiRPer
{
    private void ClearSelection()
    {
        manual.Clear();
        excluded.Clear();
        dismissed.Clear();
        markedDds.Clear();
        markedPng.Clear();
        package?.world?.Included.Clear();
        uncheckedFiles.Clear();
        selected.Clear();
    }

    private void RebuildSelection(Resource added = null)
    {
        selected.Clear();
        selected.UnionWith(manual);
        package.IncludeLinks(manual, selected, excluded);
        Replan(added);
    }

    private void Toggle(int i)
    {
        if (busy || i < 0 || i >= shown.Count) return;
        var item = shown[i];
        if (!item.CanExport) { Message(item.Protected ? "Protected range excluded from ordinary ZIP." : "No valid byte range to export.", true); return; }
        if (selected.Contains(item))
        {
            if (plan != null) uncheckedFiles.Remove(plan.Paths[item]);
            dismissed.Remove(item);
            manual.Remove(item);
            if (item.Type == 2 || (item.Layer == "file" && item.Kind == "DDS")) excluded.Add(item);
        }
        else
        {
            manual.Add(item);
            dismissed.Remove(item);
            excluded.Remove(item);
        }
        RebuildSelection(item.Type == 4 && manual.Contains(item) ? item : null);
    }

}
