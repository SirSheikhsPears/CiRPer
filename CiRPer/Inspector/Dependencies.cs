using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CrpInspector;

internal sealed partial class Workshop
{
    private sealed class CodeNode(Item file, Resource row)
    {
        internal readonly Item File = file;
        internal readonly PeImage PE = row.PE;
        internal readonly int Offset = row.Offset;
        internal readonly string Layer = row.Layer;
        internal readonly string Label = $"{file.Name} / {row.PE.Name ?? row.PE.Kind} · {row.Layer} @{row.Offset}";
        internal readonly HashSet<CodeNode> Targets = new();
        internal readonly HashSet<Item> Assets = new();
        internal string Gap, Risk;
        internal bool Linked;

        internal void Missing(string reason)
        {
            File.Owner.contentIncomplete = true;
            Gap ??= reason;
            File.Review(Label + " · " + reason);
        }

        internal void Edge(CodeNode target, string evidence)
        {
            Targets.Add(target);
            File.Note($"{Label} → {target.Label} · {evidence}");
            if (File != target.File) target.File.Note($"From {Label} → {target.Label} · {evidence}");
        }
    }

    private readonly List<CodeNode> codeNodes = new();
    private readonly List<(Item File, int Record, string Key, string Type)> declarations = new();

    internal void CollectAI(Item file, Package package)
    {
        foreach (var row in package.Rows)
        {
            if (row.Index is not int id || package.Records[id].Error != null) continue;
            string type = null, key;
            if (row.Value("aiAssembly") is string name)
            {
                if (row.Kind != "COMPONENT")
                {
                    file.Review($"#{id} · Unresolved external AI declaration for {name}.");
                    codeGap ??= "Unresolved external AI declaration. A consumer may be missing.";
                    continue;
                }
                type = row.Name;
                key = $"{name}, Version={row.Value("aiVersion")}, Culture=neutral, PublicKeyToken={row.Value("aiToken")}";
            }
            else if (row.Kind == "NRBF" && row.Library != null && row.Value("classification") is "Asset metadata" or "Executable metadata")
                key = row.Library;
            else continue;
            if (declarations.Count >= 4096 || key.Length > 1024 || type?.Length > 512)
            {
                codeGap ??= "Asset code declaration limit.";
                file.Review("Asset code declaration limit.");
                return;
            }
            declarations.Add((file, id, key, type));
        }
    }

    internal void CollectCode(Item file, Resource row)
    {
        var node = new CodeNode(file, row);
        codeNodes.Add(node);
        var pe = node.PE;
        var code = pe.Code;
        file.Note($"{node.Label} · {pe.Format} · {pe.Size} B · SHA-256 {row.Sha256} · {row.Value("classification")}");
        if (row.Value("classification") == "Executable metadata")
        {
            node.Linked = true;
            node.Assets.Add(file);
            file.Note($"#{row.Index} · {row.Value("structure")} · {row.Value("valueRange")} · {row.Bytes?.Path}");
            if (row.Bytes is { Reachable: true, Ambiguous: false, Library: string owner })
                file.Note($"Metadata owner declaration · {owner}");
        }
        if (pe.Warning != null) node.Missing(pe.Warning);
        if (code == null)
        {
            file.Note("Native imports and executable behavior not inspected.");
            return;
        }
        file.Note($"{code.Identity ?? pe.Name} · Module {pe.ModuleName} · MVID {pe.Mvid}");
        if (code.GraphIssue != null) node.Missing(code.GraphIssue);
        if (code.ImportIssue != null) node.Missing(code.ImportIssue);
        if (code.HintIssue != null) node.Missing(code.HintIssue);
        if (code.GameApi != null)
        {
            file.Note("Declared CS1 API use · " + code.GameApi);
            node.Linked = true;
        }
        if (code.ApiCount > 0)
        {
            var api = code.Api[0];
            file.Note($"Owner API · {api.Source} {(api.Interface ? "implements" : "extends")} {api.Target} · " +
                $"{code.ApiCount} declarations · up to 256 shown in Inspect CRP.");
        }
        if (code.ApiIssue != null) node.Missing(code.ApiIssue);
        if (code.Incomplete) node.Missing(code.Summary);
        else file.Note(code.Summary);
        file.Note(code.Coverage);
        foreach (string hint in code.Hints)
            if (hint.StartsWith("ModuleRef ", StringComparison.Ordinal)) file.Note("Native or module declaration · " + hint);
    }

    internal void ResolveCode()
    {
        var identities = codeNodes.Where(n => n.PE.Code?.Identity != null).ToLookup(n => n.PE.Code.Identity);
        var names = codeNodes.ToLookup(n => n.PE.Name, StringComparer.OrdinalIgnoreCase);
        var positions = codeNodes.ToLookup(n => (n.File, n.Layer, n.Offset));
        foreach (var group in identities)
            if (group.Skip(1).Any())
                foreach (var n in group) n.Missing("Duplicate full assembly identity · " + group.Key);

        foreach (var d in declarations)
        {
            string evidence = $"#{d.Record} · {d.Type ?? "Metadata root"} · {d.Key}";
            var matches = identities[d.Key];
            if (!matches.Any() || matches.Skip(1).Any())
            {
                int comma = d.Key.IndexOf(',');
                var conflicts = comma < 0 ? null : names[d.Key.Substring(0, comma)];
                if (matches.Any() || conflicts?.Any() == true)
                {
                    d.File.Review(evidence + " · No unique local identity match.");
                    foreach (var candidate in matches.Any() ? matches : conflicts)
                    {
                        candidate.File.Link(d.File, null, false);
                        d.File.Note("Candidate · " + candidate.Label);
                        candidate.Missing($"Unresolved declaration from {d.File.Name} · {evidence}");
                    }
                }
                else d.File.Note(evidence + " · No unique full local match.");
                continue;
            }
            var n = matches.First();
            if (d.Type != null)
            {
                if (n.PE.Code.GraphIssue != null || !n.PE.Code.AiTypes.TryGetValue(d.Type, out int id) || id == 0)
                {
                    n.File.Link(d.File, null, false);
                    n.Missing($"No confirmed TypeDef for {d.File.Name} · {evidence}");
                    d.File.Review(evidence + " · Missing or ambiguous local AI type.");
                    continue;
                }
                evidence += $" · TypeDef #{id}";
            }
            n.Linked = true;
            n.Assets.Add(d.File);
            d.File.Note($"{evidence} → {n.Label}");
            n.File.Link(d.File, $"{n.Label} ← {d.File.Name} · {evidence}");
        }

        foreach (var n in codeNodes)
        {
            var code = n.PE.Code;
            if (code == null) continue;
            if (code.Dependencies != null)
                for (int i = 0; i < code.Dependencies.Length; i++)
                {
                    var r = code.Dependencies[i];
                    if (r.Key == null) break;
                    string evidence = $"AssemblyRef #{i + 1} · {r.Key}" + (r.Example == null ? "" : " · " + r.Example);
                    var matches = identities[r.Key];
                    if (matches.Skip(1).Any())
                    {
                        n.Missing(evidence + " · Ambiguous local target.");
                        foreach (var candidate in matches)
                        {
                            n.File.Link(candidate.File, "Candidate · " + candidate.Label, false);
                            candidate.File.Link(n.File, null, false);
                        }
                    }
                    else if (matches.Any()) n.Edge(matches.First(), evidence);
                    else
                    {
                        var conflicts = names[r.Key.Substring(0, r.Key.IndexOf(','))];
                        if (conflicts.Any())
                        {
                            n.Missing(evidence + " · Local identity mismatch.");
                            foreach (var target in conflicts)
                            {
                                n.File.Link(target.File, null, false);
                                target.File.Link(n.File, null, false);
                                if (target.Gap == null) target.Missing($"Incompatible declaration from {n.Label} · {evidence}");
                            }
                        }
                        else n.File.Note(evidence + " · No local target.");
                    }
                }
            foreach (var pair in code.Embedded)
            {
                var targets = positions[(n.File, n.Layer, pair.Key)];
                string evidence = $"ManifestResource {pair.Value.Name} @{pair.Key} · {pair.Value.Size} B";
                if (targets.Any() && !targets.Skip(1).Any() && targets.First().PE.Size == pair.Value.Size)
                    n.Edge(targets.First(), evidence);
                else n.File.Note(evidence + " · No exact PE boundary match.");
            }
            if (code.Hints.Count == 0) continue;
            foreach (var other in codeNodes)
            {
                string module = other.PE.ModuleName ?? other.File.Name.Substring(other.File.Name.LastIndexOf('/') + 1);
                if (other == n || module.IndexOfAny(new[] { '/', '\\', ':' }) >= 0) continue;
                string hint = code.Hints.Contains("ModuleRef " + module) ? "ModuleRef" :
                    code.Hints.Contains("#US " + module) ? "#US literal" : null;
                if (hint == null) continue;
                string text = $"{n.Label} · {hint} matches {module} in {other.Label} · Hint only, use not established.";
                n.File.Note(text);
                if (n.File != other.File) other.File.Note(text);
            }
        }

        ILookup<string, CodeNode> native = null;
        bool missingImports = false;
        var queue = new Queue<CodeNode>(codeNodes.Where(n => n.Linked));
        int work = 262144;
        while (queue.Count != 0)
        {
            var source = queue.Dequeue();
            if (source.PE.Code is CodeInspection code)
            {
                if (code.ImportIssue != null) missingImports = true;
                if (code.Imports != null)
                {
                    native ??= codeNodes.Where(n => n is { Layer: "file", Offset: 0, PE.Kind: "NATIVE_PE", PE.Dll: true })
                        .ToLookup(n => Path.GetFileName(n.File.Name), StringComparer.OrdinalIgnoreCase);
                    foreach (var pair in code.Imports)
                    {
                        if (--work < 0) throw new InvalidDataException("Native import work limit.");
                        var import = pair.Value;
                        string module = import.Module;
                        var matches = native[module];
                        if (module.IndexOf('.') < 0)
                            matches = matches.Concat(native[module + ".dll"]);
                        string symbol = import.Name == null ? "(path or symbol withheld)" : $"{module}!{import.Name}";
                        string evidence = $"MethodDef 0x06{pair.Key:X6} · P/Invoke {symbol}{import.Site}";
                        if (!matches.Any())
                        {
                            source.File.Note($"{source.Label} · {evidence} · No matching native DLL in the inspected entries.");
                            continue;
                        }
                        bool ambiguous = matches.Skip(1).Any();
                        foreach (var target in matches)
                        {
                            if (--work < 0) throw new InvalidDataException("Native candidate work limit.");
                            bool mismatch = false;
                            string issue = ambiguous ? "Multiple local native DLL candidates." :
                                incompleteIndex ? "Incomplete local DLL index." :
                                import.Name == null ? "Import path, ordinal or unsupported name unresolved." :
                                target.PE.MatchExport(source.PE, import.Name, import.Exact, out mismatch);
                            if (issue == null)
                                source.Edge(target, evidence + " · Exact named export in executable section.");
                            else
                            {
                                source.File.Note($"{source.Label} · {evidence} → {target.Label} · {issue}");
                                string reason = $"{source.Label} · {evidence} · {issue}";
                                if (mismatch) target.File.Note(reason);
                                else target.Missing(reason);
                            }
                        }
                    }
                    code.Imports = null;
                }
            }
            foreach (var n in source.Targets)
            {
                bool changed = !n.Linked;
                if (changed) n.File.Note($"{n.Label} · Declared chain via {source.Label}. Execution not established.");
                n.Linked = true;
                foreach (var asset in source.Assets)
                {
                    if (--work < 0) throw new InvalidDataException("Asset dependency propagation limit.");
                    if (!n.Assets.Add(asset)) continue;
                    n.File.Link(asset, $"{n.Label} ← {source.Label} ← {asset.Name} · declared dependency path.");
                    changed = true;
                }
                if (changed) queue.Enqueue(n);
            }
        }
        if (codeNodes.Any(n => n.PE.Kind != "NATIVE_PE" && n.PE.Code == null || n.PE.Code?.GraphIssue != null))
            codeGap ??= "Incomplete dependency tables. A consumer may be missing.";
        foreach (var n in codeNodes)
        {
            if (n.Linked && !n.File.IsCrp && n.File.CodeRole != true)
                n.File.CodeRole = n.Layer == "file" && n.Offset == 0;
            if (n.Linked || n.Gap != null) continue;
            if (n.PE.Kind != "DOTNET" && n is not { Offset: 0, Layer: "file", PE.Kind: "NATIVE_PE" }) continue;
            if (codeGap != null) n.Missing(codeGap);
            else if (missingImports && n.PE.Kind == "NATIVE_PE" && n.PE.Dll)
                n.Missing("A linked consumer has incomplete P/Invoke declarations.");
            else
            {
                n.Risk = "No CS1, mod or asset link established in the inspected local declarations. Execution unknown.";
                n.File.High(n.Label + " · " + n.Risk);
            }
        }
    }
}
