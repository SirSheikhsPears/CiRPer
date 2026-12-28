using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace CrpInspector;

internal sealed partial class Workshop
{
    private readonly List<(Item File, string Package, string Id, int? Index, List<string[]> Links)> vehicles = new();
    private readonly List<(Item File, XmlElement Root)> definitions = new();
    private long xmlBytes = 4 << 20;

    internal void VehicleAsset(Item file, Package package)
    {
        var components = package.Rows.Where(c => c.Kind == "COMPONENT" && c.Name == "VehicleInfo").ToLookup(c => c.Index);
        foreach (var meta in package.Records.Where(r => r.IsDescription && r.Value("assetType") is "Vehicle" or "Trailer"))
        {
            var go = meta.Prefab;
            var parts = components[go?.Index];
            if (go == null || meta.Error != null || meta.Warning != null || string.IsNullOrEmpty(package.Name) ||
                string.IsNullOrEmpty(go.Value("name")) || parts.Count() != 1 || parts.First().Info.ContainsKey("assetLinksPartial"))
            {
                file.Review($"Vehicle #{meta.Index}: incomplete prefab or effect references.");
                contentIncomplete = true;
                continue;
            }
            parts.First().Info.TryGetValue("assetLinks", out var links);
            vehicles.Add((file, package.Name, package.Name + "." + go.Value("name"), go.Index, links as List<string[]> ?? new()));
        }
    }

    private static string Audio(byte[] d)
    {
        int n = d.Length;
        uint Word(int p) => BitConverter.ToUInt32(d, p);
        if (n >= 12 && Word(0) == 0x46464952 && Word(8) == 0x45564157 && Word(4) == n - 8)
        {
            bool fmt = false, data = false;
            for (int p = 12; p < n;)
            {
                if (n - p < 8 || Word(p + 4) > n - p - 8) return null;
                int size = (int)Word(p + 4);
                if (Word(p) == 0x20746d66)
                    fmt = size >= 16 && BitConverter.ToUInt16(d, p + 10) != 0 && Word(p + 12) != 0;
                if (Word(p) == 0x61746164 && fmt && size > 0) data = true;
                p += 8 + size + (size & 1);
                if (p > n) return null;
            }
            if (fmt && data) return "WAVE";
        }
        if (n < 28 || Word(0) != 0x5367674f || d[5] != 2 || d[26] == 0) return null;
        int page = 0;
        bool continued = false;
        for (int p = 0; p < n;)
        {
            if (n - p < 27 || Word(p) != Word(0) || d[p + 4] != 0 || Word(p + 14) != Word(14) ||
                Word(p + 18) != page++ || d[p + 26] > n - p - 27) return null;
            int start = p + 27 + d[p + 26], end = start;
            for (int j = p + 27; j < start; j++) end += d[j];
            if (end > n || d[p + 5] != ((p == 0 ? 2 : 0) | (end == n ? 4 : 0) | (continued ? 1 : 0))) return null;
            if (start > p + 27) continued = d[start - 1] == 255;
            p = end;
        }
        if (continued) return null;
        int first = 27 + d[26];
        return d[27] == 30 && d[first] == 1 && Encoding.ASCII.GetString(d, first + 1, 6) == "vorbis" &&
            Word(first + 7) == 0 && d[first + 11] > 0 && Word(first + 12) > 0 && d[first + 29] == 1
            ? "Ogg Vorbis" : "Ogg container";
    }

    internal void Effects(Item file, byte[] data)
    {
        if (file.Kind is "DOTNET" or "NATIVE_PE" or "PE_CLI") return;
        if (Audio(data) is string format)
        {
            file.Kind = format;
            file.Note("Container framing only. Audio decoding and playback not verified.");
            return;
        }
        string name = Path.GetFileName(file.Name).ToLowerInvariant();
        if (file.Kind is "WAVE" or "OGG" || name.EndsWith(".ogg") || name.EndsWith(".wav"))
        {
            if (file.Kind is "WAVE" or "OGG") file.Kind = "Unresolved audio";
            file.Review("Audio framing not confirmed.");
        }
        if (!(name.EndsWith(".xml") || name.EndsWith(".xmp"))) return;
        try
        {
            if (data.Length > (1 << 20) || (xmlBytes -= data.Length) < 0) throw new XmlException("XML size limit.");
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
            using var stream = new MemoryStream(data, false);
            int nodes = 32768;
            using (var probe = XmlReader.Create(stream, settings))
                while (probe.Read())
                {
                    if (--nodes < 0 || probe.Depth > 32 || probe.AttributeCount > 64 || probe.Value.Length > 4096)
                        throw new XmlException("XML node or size limit.");
                    while (probe.MoveToNextAttribute())
                        if (probe.Value.Length > 4096) throw new XmlException("XML attribute limit.");
                }
            stream.Position = 0;
            using var reader = XmlReader.Create(stream, settings);
            var doc = new XmlDocument { XmlResolver = null };
            doc.Load(reader);
            var root = doc.DocumentElement;
            if (root.LocalName == "xmpmeta" && root.NamespaceURI == "adobe:ns:meta/")
            {
                file.Kind = "XMP";
                file.Note("Adobe metadata. A matching filename does not establish a sound reference.");
                return;
            }
            file.Kind = "XML";
            file.Note("Root: " + root.Name);
            string expected = name switch
            {
                "vehicleeffectsdefinition.xml" => "VehicleEffectsDefinition",
                "soundeffects.xml" => "SoundEffectsDefinition",
                _ => null
            };
            if (expected == null) return;
            if (root.Name != expected || root.NamespaceURI != "") throw new XmlException("Unexpected Vehicle Effects root.");
            file.Kind = "Vehicle Effects XML";
            file.Note("Declared references only. Configuration discovery, registry order and base effects unverified.");
            definitions.Add((file, root));
        }
        catch (XmlException ex)
        {
            file.Review("XML unresolved: " + ex.Message);
            contentIncomplete = true;
        }
    }

    internal void ResolveEffects()
    {
        if (definitions.Count == 0 && vehicles.Count == 0) return;
        var files = Files.ToLookup(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var sounds = new Dictionary<string, (Item Source, Item Clip)>();
        foreach (var (file, root) in definitions)
        {
            if (root.Name != "SoundEffectsDefinition") continue;
            var entries = root.SelectNodes("Effects/SoundEffect");
            if (entries.Count == 0) file.Review("No SoundEffect declarations.");
            foreach (XmlElement e in entries)
            {
                string key = e.GetAttribute("name"), basis = e.GetAttribute("base"), path = e.GetAttribute("file").Replace('\\', '/');
                file.Note($"SoundEffect {key}, template {basis}, file {path}");
                var matches = files[DirectoryOf(file) + path];
                var clip = matches.Count() == 1 ? matches.First() : null;
                if (key.Length == 0) { file.Review("Missing sound name."); continue; }
                if (sounds.TryGetValue(key, out var other))
                {
                    foreach (var f in new[] { file, clip, other.Source, other.Clip })
                        if (f != null) { f.Ambiguous = true; f.Review("Conflicting sound name: " + key); }
                    sounds[key] = default;
                    continue;
                }
                sounds.Add(key, (file, null));
                if (basis.Length == 0 || !SafeName(path) || path.IndexOfAny(new[] { '#', '?', '%' }) >= 0 ||
                    e.Attributes["type"]?.Value is not (null or "SoundEffect" or "EngineSoundEffect") || clip == null)
                {
                    if (matches.Count() > 1) file.Ambiguous = true;
                    file.Review($"Unresolved definition or missing, ambiguous or external file: {key}");
                    continue;
                }
                clip.Note($"{file.Name}: {key} (template {basis})");
                if (clip.Kind is not ("WAVE" or "Ogg Vorbis"))
                {
                    clip.Review("SoundEffect path refers to unsupported or incomplete audio.");
                    file.Review("Audio not confirmed: " + path);
                    continue;
                }
                file.SoundPath = clip.SoundPath = true;
                sounds[key] = (file, clip);
            }
        }

        var ids = vehicles.ToLookup(v => v.Id);
        var packages = vehicles.ToLookup(v => DirectoryOf(v.File), v => v.Package, StringComparer.OrdinalIgnoreCase);
        foreach (var v in vehicles)
        {
            if (ids[v.Id].Count() > 1)
            {
                v.File.Ambiguous = true;
                v.File.Review("Duplicate VehicleInfo: " + v.Id);
            }
            foreach (var r in v.Links)
                v.File.Note($"#{v.Index} {v.Id} · {r[0]}: {r[1]}");
        }
        int work = 8192;
        foreach (var (file, root) in definitions)
        {
            if (root.Name != "VehicleEffectsDefinition") continue;
            var local = packages[DirectoryOf(file)].Distinct().Take(2).ToArray();
            var entries = root.SelectNodes("Vehicles/Vehicle");
            if (entries.Count == 0) file.Review("No Vehicle declarations.");
            foreach (XmlElement entry in entries)
            {
                string name = entry.GetAttribute("name"), only = entry.Attributes["applyToTrailersOnly"]?.Value ?? "false";
                var effects = entry.SelectNodes("Effects/Effect");
                if (name.Length == 0 || only is not ("false" or "true" or "0" or "1") || effects.Count == 0)
                {
                    file.Review("Invalid or empty Vehicle declaration: " + name);
                    continue;
                }
                string escaped = Regex.Replace(name, @"[.\x00-\x1f<>:""/\\|?*]", m => "%" + ((int)m.Value[0]).ToString("X4"));
                var names = new List<string> { name, name + "_Data", escaped + "_Data" };
                if (local.Length == 1)
                    names.AddRange(new[] { local[0] + "." + name + "_Data", local[0] + "." + escaped + "_Data" });
                var found = names.Distinct().SelectMany(k => ids[k]).Take(2).ToArray();
                if (found.Length != 1)
                {
                    if (found.Length > 1)
                    {
                        file.Ambiguous = true;
                        foreach (var candidate in names.Distinct().SelectMany(k => ids[k]).Take(128))
                            file.Link(candidate.File, $"Candidate · {candidate.File.Name} #{candidate.Index}", false);
                    }
                    file.Review($"External, missing or ambiguous VehicleInfo: {name}");
                    continue;
                }
                var source = found[0];
                bool trailers = only is "1" or "true";
                if ((work -= source.Links.Count + 1) < 0) throw new InvalidDataException("Vehicle Effects work limit.");
                var targets = trailers ? source.Links.Where(r => r[0] == "trailer" && r[1].Length > 0)
                    .Select(r => source.Package + "." + r[1]).Distinct().ToArray() : new[] { source.Id };
                if (targets.Length == 0) file.Review($"No direct trailers for {source.Id}");
                foreach (string id in targets)
                {
                    if (ids[id].Count() != 1)
                    {
                        if (ids[id].Count() > 1)
                        {
                            file.Ambiguous = true;
                            foreach (var candidate in ids[id].Take(128))
                            {
                                if (--work < 0) throw new InvalidDataException("Vehicle Effects work limit.");
                                file.Link(candidate.File, $"Candidate · {candidate.File.Name} #{candidate.Index}", false);
                            }
                        }
                        file.Review("Unresolved trailer: " + id);
                        continue;
                    }
                    var target = ids[id].First();
                    if ((work -= target.Links.Count + effects.Count) < 0) throw new InvalidDataException("Vehicle Effects work limit.");
                    string route = (trailers ? source.Id + " via m_trailers → " : "") + id + $" #{target.Index}";
                    file.Link(target.File, "Vehicle Effects: " + route);
                    target.File.Note(file.Name + " → " + route);
                    var original = new HashSet<string>(target.Links.Where(r => r[0] == "effect").Select(r => r[1]));
                    foreach (XmlElement effect in effects)
                    {
                        string old = effect.GetAttribute("name"), basis = effect.GetAttribute("base");
                        string replacement = effect.Attributes["replacement"]?.Value, fallback = effect.GetAttribute("fallback");
                        string key = replacement ?? old;
                        if (old.Length == 0 || key.Length == 0) { file.Review("Missing effect name or replacement."); continue; }
                        string required = effect["RequiredFlags"]?.FirstChild?.Value?.Trim() ?? "None";
                        string forbidden = effect["ForbiddenFlags"]?.FirstChild?.Value?.Trim() ?? "None";
                        string rule = $"{route}: {old}" + (replacement == null ? "" : $" → {replacement} (conditional)") +
                            $" · base={basis} · fallback={fallback} · required=Created | {required} · forbidden={forbidden}";
                        file.Note(rule);
                        if (replacement != null && !original.Contains(old))
                        {
                            file.Note($"No original {old} in m_effects. Earlier edits or other providers required.");
                            continue;
                        }
                        void Sound(string lookup, string mode, bool confirmed = false)
                        {
                            if (!sounds.TryGetValue(lookup, out var def))
                            {
                                file.Note($"{lookup}: game or external registry, availability unknown.");
                                return;
                            }
                            if (def.Clip == null) { file.Review("Unresolved or ambiguous sound: " + lookup); return; }
                            string link = $"{file.Name} · {mode} {lookup} · {rule}";
                            def.Source.Link(target.File, link, confirmed);
                            def.Clip.Link(target.File, link + " via " + def.Source.Name, confirmed);
                            target.File.Note(link + " → " + def.Clip.Name);
                            file.Note($"{lookup} → {def.Source.Name} → {def.Clip.Name}");
                        }
                        if (key is "Remove" or "None") continue;
                        string direct = basis.Length == 0 ? key : key + " - " + basis;
                        if (key.StartsWith("Vehicle Effect Wrapper", StringComparison.Ordinal) && !sounds.ContainsKey(direct))
                        {
                            if (basis.Length == 0) file.Review("Wrapper without base.");
                            else Sound(basis, "wrapper candidate");
                        }
                        else if (key.StartsWith("Vehicle Effect Multi", StringComparison.Ordinal))
                        {
                            file.Review("Nested multi-effect not resolved.");
                            contentIncomplete = true;
                        }
                        else Sound(direct, "declared", true);
                        if (fallback is not ("" or "None" or "Remove")) Sound(fallback, "conditional fallback");
                    }
                }
            }
        }
        definitions.Clear();
        vehicles.Clear();
    }
}
