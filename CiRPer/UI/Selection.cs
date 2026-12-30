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

    private bool UsesLayer(string name) =>
        package.world.Included.Contains(name) && !uncheckedFiles.Contains(Package.WorldPath + name);

    private void IncludeLayer(string name)
    {
        package.world.Included.Add(name);
        uncheckedFiles.Remove(Package.WorldPath + name);
    }

    private void Toggle(int i)
    {
        if (busy || i < 0 || i >= shown.Count) return;
        var item = shown[i];
        if (item.Layer == "terrain")
        {
            if (UsesLayer(item.Name)) package.world.Included.Remove(item.Name);
            else IncludeLayer(item.Name);
            Replan();
            return;
        }
        if (!item.CanExport) { Message(item.Protected ? "Protected range excluded from ordinary ZIP." : "No valid byte range to export.", true); return; }
        if (selected.Contains(item))
        {
            if (plan != null) uncheckedFiles.Remove(plan.Paths[item]);
            dismissed.Remove(item);
            manual.Remove(item);
            if (item.Type == 2 || item.Layer == "file" && item.Kind is "DDS" or "PNG" or "JPEG") excluded.Add(item);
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
