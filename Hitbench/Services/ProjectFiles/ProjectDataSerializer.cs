using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Hitbench.Core.Entities;
using Hitbench.Core.Constants;
using Hitbench.Services.FileSystem;

namespace Hitbench.Services.ProjectFiles;

public static class ProjectDataSerializer
{
    public static ProjectData Deserialize(string json) => Deserialize(json, out _);

    public static ProjectData Deserialize(string json, out bool requiresTimingMigration)
    {
        requiresTimingMigration = false;
        JObject root;
        try { root = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error }); }
        catch (JsonException error) { throw new InvalidDataException("Project JSON is invalid.", error); }

        NormalizeMembers(root, nameof(ProjectData.ShouldInstTracksAutoPlay), nameof(ProjectData.IsPinned), nameof(ProjectData.IsMarkerStatic), nameof(ProjectData.LastChanged),
            nameof(ProjectData.WorkstationZoom), nameof(ProjectData.BeatmapPath), nameof(ProjectData.Tracks),
            nameof(ProjectData.ControlPoints), "Offsets", "BPMs", nameof(ProjectData.UninheritedPoints),
            "Samples", "IsCollapsed");
        foreach (var name in new[] { nameof(ProjectData.NormalHitNormalPath), nameof(ProjectData.SoftHitNormalPath), nameof(ProjectData.DrumHitNormalPath) })
        {
            var value = Member(root, name);
            if (value is null) continue;
            if (value.Type != JTokenType.String || OHsHitNormalSamples.GetPathError(value.Value<string>()!) is not null)
                throw new InvalidDataException($"Project {name} must be a valid sample path or empty string.");
            if (!Path.IsPathFullyQualified(value.Value<string>()!)) root[name] = value.Value<string>()!.Replace('\\', '/');
        }
        var allowDefaults = Member(root, nameof(ProjectData.AllowDefaults));
        if (allowDefaults is not null && allowDefaults.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project AllowDefaults must be a boolean.");
        var showOsuImportWarning = Member(root, nameof(ProjectData.ShowOsuImportWarning));
        if (showOsuImportWarning is not null && showOsuImportWarning.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project ShowOsuImportWarning must be a boolean.");
        var currentSkin = Member(root, nameof(ProjectData.CurrentSkin));
        if (currentSkin is not null && currentSkin.Type != JTokenType.String)
            throw new InvalidDataException("Project CurrentSkin must be a string.");
        var autoPlay = Member(root, nameof(ProjectData.ShouldInstTracksAutoPlay));
        if (autoPlay is not null && autoPlay.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project ShouldInstTracksAutoPlay must be a boolean.");
        var pinned = Member(root, nameof(ProjectData.IsPinned));
        var markerStatic = Member(root, nameof(ProjectData.IsMarkerStatic));
        if (markerStatic is not null && markerStatic.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project IsMarkerStatic must be a boolean.");
        if (pinned is not null && pinned.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project IsPinned must be a boolean.");
        var changed = Member(root, nameof(ProjectData.LastChanged));
        if (changed is not null)
        {
            DateTimeOffset instant;
            if (changed.Type == JTokenType.Date) instant = changed.ToObject<DateTimeOffset>();
            else if (changed.Type != JTokenType.String ||
                !DateTimeOffset.TryParse(changed.Value<string>(), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out instant))
                throw new InvalidDataException("Project LastChanged must be a timestamp.");
            root[nameof(ProjectData.LastChanged)] = instant.ToUniversalTime();
        }

        if (root["Tracks"] is not null && root["Tracks"] is not JArray)
            throw new InvalidDataException("Project Tracks must be an array.");
        if (root["Tracks"] is null && root["Samples"] is not null && root["Samples"] is not JArray)
            throw new InvalidDataException("Project Samples must be an array.");

        if (root["Tracks"] is null && root["Samples"] is JArray legacy)
        {
            var tracks = new JArray();
            foreach (var item in legacy)
            {
                if (item is not JObject sample) throw new InvalidDataException("Legacy Sample must be an object.");
                NormalizeMembers(sample, "FileName", "Path", "Timestamp", "Timestamps");
                if (sample["FileName"] is null && sample["Path"] is not null)
                    sample["FileName"] = sample["Path"]!.DeepClone();
                sample.Remove("Path");
                tracks.Add(new JObject { ["Volume"] = 100, ["Samples"] = new JArray(sample) });
            }
            root["Tracks"] = tracks;
        }
        root.Remove("Samples");
        var collapsed = Member(root, "IsCollapsed");
        if (collapsed is not null && collapsed.Type != JTokenType.Boolean)
            throw new InvalidDataException("Project IsCollapsed must be a boolean.");
        root.Remove("IsCollapsed");
        requiresTimingMigration = root["Offsets"] is not null || root["BPMs"] is not null;
        if (root["UninheritedPoints"] is null)
        {
            if (requiresTimingMigration)
            {
                if (root["Offsets"] is not JArray offsets || root["BPMs"] is not JArray bpms || offsets.Count != bpms.Count)
                    throw new InvalidDataException("Legacy timing arrays must have matching lengths.");
                root["UninheritedPoints"] = new JArray(offsets.Select((offset, i) => new JObject { ["Offset"] = offset.DeepClone(), ["BPM"] = bpms[i].DeepClone() }));
            }
            else root["UninheritedPoints"] = new JArray();
        }
        if (root["UninheritedPoints"] is not JArray points) throw new InvalidDataException("UninheritedPoints must be an array.");
        foreach (var item in points)
        {
            if (item is not JObject point) throw new InvalidDataException("Timing point must be an object.");
            foreach (var name in new[] { "Offset", "BPM" })
            {
                var value = Member(point, name);
                if (value?.Type != JTokenType.Integer || !int.TryParse(value.ToString(), out _))
                    throw new InvalidDataException("Timing values must be Int32 integers.");
            }
        }
        root.Remove("Offsets"); root.Remove("BPMs");
        NormalizeControlPoints(root);

        if (root["Tracks"] is JArray trackNodes)
        {
            foreach (var item in trackNodes)
            {
                if (item is not JObject track) throw new InvalidDataException("Track must be an object.");
                NormalizeMembers(track, nameof(Track.SampleType), nameof(Track.Addition), nameof(Track.Name),
                    nameof(Track.Color), nameof(Track.SelectedSampleFileName), nameof(Track.Samples),
                    nameof(Track.Volume), nameof(Track.IsCollapsed), nameof(Track.IsTrackMuted),
                    nameof(Track.IsTrackSoloed), "Kind");
                var color = Member(track, nameof(Track.Color));
                if (color is not null && color.Type != JTokenType.Null)
                {
                    if (color.Type != JTokenType.String || !RgbColor.TryParse(color.Value<string>(), out var rgb))
                        throw new InvalidDataException("Track Color must be #RRGGBB or null.");
                    foreach (var member in track.Properties().Where(p => string.Equals(p.Name, nameof(Track.Color), StringComparison.OrdinalIgnoreCase)).ToArray()) member.Remove();
                    track[nameof(Track.Color)] = rgb.ToHex();
                }
                var trackCollapsed = Member(track, nameof(Track.IsCollapsed));
                if (trackCollapsed is not null && trackCollapsed.Type != JTokenType.Boolean)
                    throw new InvalidDataException("Track IsCollapsed must be a boolean.");
                if (trackCollapsed is null) track[nameof(Track.IsCollapsed)] = collapsed?.Value<bool>() ?? false;
                var kind = Member(track, "Kind");
                if (kind is not null && (kind.Type != JTokenType.String || kind.Value<string>() is not ("Instrumental" or "Sample")))
                    throw new InvalidDataException("Track Kind must be Sample or Instrumental.");
                if (kind?.Value<string>() == "Instrumental") NormalizeInstrument(track);
                if (track["Name"] is { Type: not (JTokenType.String or JTokenType.Null) })
                    throw new InvalidDataException("Track Name must be a string or null.");
                if (track["Name"] is { Type: JTokenType.Null }) track["Name"] = string.Empty;
                if (track["SelectedSampleFileName"] is { Type: not (JTokenType.String or JTokenType.Null) })
                    throw new InvalidDataException("Track SelectedSampleFileName must be a string or null.");
                foreach (var member in track.Properties().Where(p => string.Equals(p.Name, nameof(Track.SampleType), StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    var value = member.Value;
                    if (value.Type == JTokenType.Null) member.Value = 0;
                    else if (value.Type == JTokenType.Integer && value.Value<long>() is >= 0 and <= 3) { }
                    else if (value.Type == JTokenType.String && Enum.GetNames<Hitbench.Core.Enums.SampleType>().Contains(value.Value<string>()))
                        member.Value = (int)Enum.Parse<Hitbench.Core.Enums.SampleType>(value.Value<string>()!);
                    else throw new InvalidDataException("Track SampleType must be Normal, Clap, Finish, or Whistle.");
                }
                NormalizeTrackOption(track, nameof(Track.Addition), "None", Track.AdditionOptions);
                foreach (var property in new[] { nameof(Track.IsTrackMuted), nameof(Track.IsTrackSoloed) })
                    if (track.Properties().Any(member => string.Equals(member.Name, property, StringComparison.OrdinalIgnoreCase) &&
                        member.Value.Type != JTokenType.Boolean))
                        throw new InvalidDataException($"Track {property} must be a boolean.");
                var usesDefault = Member(track, nameof(Track.UsesDefaultSample));
                if (usesDefault is not null && usesDefault.Type != JTokenType.Boolean)
                    throw new InvalidDataException("Track UsesDefaultSample must be a boolean.");
                if (usesDefault is null)
                    track[nameof(Track.UsesDefaultSample)] = kind?.Value<string>() != "Instrumental" &&
                        string.IsNullOrEmpty(track["SelectedSampleFileName"]?.Value<string>()) &&
                        !(track["Samples"] is JArray existingSamples && existingSamples.Count > 0);
                if (kind?.Value<string>() == "Instrumental") track[nameof(Track.UsesDefaultSample)] = false;
                if (track["Samples"] is null) continue;
                if (track["Samples"] is not JArray samples || samples.Any(sample => sample is not JObject))
                    throw new InvalidDataException("Track Samples must be an array of objects.");
                NormalizeSamples(track, samples);
            }
        }

        try
        {
            var nodes = (root["Tracks"] as JArray)?.ToArray() ?? [];
            root.Remove("Tracks");
            var result = root.ToObject<ProjectData>() ?? throw new InvalidDataException("Project JSON is empty.");
            result.Tracks = nodes.Select(node => ((JObject)node)["Kind"]?.Value<string>() == "Instrumental"
                ? (Track)node.ToObject<InstrumentalTrack>()! : node.ToObject<Track>()!).ToList();
            return result;
        }
        catch (JsonException error) { throw new InvalidDataException("Project data is invalid.", error); }
    }

    public static string Serialize(ProjectData project, DateTimeOffset? lastChanged = null)
    {
        var root=JObject.FromObject(project);
        root[nameof(ProjectData.LastChanged)] = (lastChanged ?? project.LastChanged).ToUniversalTime();
        var nodes=(JArray)root["Tracks"]!;
        for (var i=0;i<project.Tracks.Count;i++)
            if (project.Tracks[i] is InstrumentalTrack)
            { var node=(JObject)nodes[i]; node["Kind"]="Instrumental"; NormalizeInstrument(node); }
        return root.ToString(Formatting.Indented);
    }

    private static void NormalizeMembers(JObject node, params string[] names)
    {
        foreach (var name in names) Member(node, name);
    }

    private static JToken? Member(JObject node,string name)
    {
        var members=node.Properties().Where(p=>string.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (members.Length>1) throw new InvalidDataException($"Duplicate project field: {name}.");
        if (members.Length==0) return null;
        var value=members[0].Value;
        if (members[0].Name!=name) { members[0].Remove(); node[name]=value; }
        return value;
    }
    private static void NormalizeInstrument(JObject track)
    {
        var folder = Member(track, "FolderName");
        if (folder is null) track["FolderName"] = "";
        else if (folder.Type != JTokenType.String || folder.Value<string>() is { Length: > 0 } folderName && SamplePaths.GetFolderNameError(folderName) is not null)
            throw new InvalidDataException("Instrumental FolderName must be a safe single directory name.");
        foreach (var name in new[] { "Addition","SampleType","SelectedSampleFileName","Samples" }) Member(track,name);
        track["Addition"]="Soft"; track["SampleType"]=3; track["SelectedSampleFileName"]=null;
        if (track["Samples"] is JArray inherited && inherited.Count==0 || track["Samples"] is null) track["Samples"]=new JArray();
        else throw new InvalidDataException("Instrumental tracks cannot contain sample-grid nodes.");
        var keys=Member(track,"KeyFiles");
        if (keys is null) track["KeyFiles"]=keys=new JObject();
        if (keys is not JObject mappings) throw new InvalidDataException("Instrumental KeyFiles must be an object.");
        foreach (var pair in mappings.Properties())
        {
            if (!InstrumentalKeys.TryGetIndex(pair.Name,out _) || pair.Value.Type!=JTokenType.String ||
                SamplePaths.GetRelativePathError(pair.Value.Value<string>()!) is not null)
                throw new InvalidDataException($"Invalid instrumental key mapping: {pair.Name}.");
            pair.Value = pair.Value.Value<string>()!.Replace('\\', '/');
        }
        var notes=Member(track,"Notes");
        if (notes is null) track["Notes"]=notes=new JArray();
        if (notes is not JArray list) throw new InvalidDataException("Instrumental Notes must be an array.");
        var seen=new HashSet<(string,int)>();
        foreach (var item in list)
        {
            if (item is not JObject note) throw new InvalidDataException("Instrumental note must be an object.");
            var key = Member(note, "Key"); var time = Member(note, "Timestamp");
            var readOnly = Member(note, nameof(InstrumentalNote.IsReadOnly));
            if (readOnly is not null && readOnly.Type != JTokenType.Boolean)
                throw new InvalidDataException("Instrumental note IsReadOnly must be a boolean.");
            var locked = readOnly?.Value<bool>() == true;
            if (key?.Type!=JTokenType.String || !InstrumentalKeys.TryGetIndex(key.Value<string>()!,out _) ||
                time?.Type != JTokenType.Integer || !long.TryParse(time.ToString(Formatting.None), out var timestamp) ||
                timestamp < (locked ? int.MinValue : 0) || timestamp > int.MaxValue)
                throw new InvalidDataException("Instrumental note needs a valid key and integer timestamp.");
            if (!seen.Add((key.Value<string>()!,time!.Value<int>()))) throw new InvalidDataException("Duplicate instrumental note key/timestamp.");
        }
    }

    private static bool IsIntegerInRange(JToken? value,int maximum) =>
        value?.Type==JTokenType.Integer && long.TryParse(value.ToString(Formatting.None),
            System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out var number) &&
        number>=0 && number<=maximum;

    private static void NormalizeControlPoints(JObject root)
    {
        var value = Member(root, nameof(ProjectData.ControlPoints));
        if (value is null or { Type: JTokenType.Null })
        { root[nameof(ProjectData.ControlPoints)] = new JArray(); return; }
        if (value is not JArray points) throw new InvalidDataException("ControlPoints must be an array of objects.");
        foreach (var item in points)
        {
            if (item is not JObject point) throw new InvalidDataException("Control point must be an object.");
            var time = Member(point, nameof(ControlPoint.Timestamp));
            var volume = Member(point, nameof(ControlPoint.Volume));
            var sampleset = Member(point, nameof(ControlPoint.Sampleset));
            var disabled = Member(point, nameof(ControlPoint.IsDisabled));
            var ramp = Member(point, nameof(ControlPoint.IsRamp));
            if (ramp is not null && ramp.Type != JTokenType.Boolean)
                throw new InvalidDataException("Control point IsRamp must be a boolean.");
            if (disabled is not null && disabled.Type != JTokenType.Boolean)
                throw new InvalidDataException("Control point IsDisabled must be a boolean.");
            var isNegativeOffset = time?.Type == JTokenType.Integer && int.TryParse(time.ToString(Formatting.None),
                System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var timestamp) &&
                timestamp < 0 && root[nameof(ProjectData.UninheritedPoints)] is JArray { Count: > 0 } offsets && JToken.DeepEquals(time, offsets[0]!["Offset"]);
            if (!IsIntegerInRange(time, int.MaxValue) && !isNegativeOffset)
                throw new InvalidDataException("Control point Timestamp must be nonnegative or match the first timing offset.");
            if (volume is null) point[nameof(ControlPoint.Volume)] = 100;
            else if (!IsIntegerInRange(volume, 100)) throw new InvalidDataException("Control point Volume must be an integer from 0 to 100.");
            if (sampleset is null or { Type: JTokenType.Null }) point[nameof(ControlPoint.Sampleset)] = "Normal";
            else if (sampleset.Type != JTokenType.String || !ControlPoint.SamplesetOptions.Contains(sampleset.Value<string>()!))
                throw new InvalidDataException("Control point Sampleset must be Normal, Soft, or Drum.");
        }
    }

    private static void NormalizeTrackOption(JObject track, string property, string defaultValue, IReadOnlyList<string> options)
    {
        if (track[property] is null or { Type: JTokenType.Null }) track[property] = defaultValue;
        else if (track[property] is not { Type: JTokenType.String } value || !options.Contains(value.Value<string>()!))
            throw new InvalidDataException($"Track {property} must be one of: {string.Join(", ", options)}.");
    }

    private static void NormalizeSamples(JObject track, JArray samples)
    {
        var normalized = new JArray();
        foreach (var token in samples.Cast<JObject>())
        {
            NormalizeMembers(token, "FileName", "Path", "Timestamp", "Timestamps");
            if (track["SelectedSampleFileName"] is null && token["FileName"] is { Type: JTokenType.String } fileName)
                track["SelectedSampleFileName"] = fileName.DeepClone();
            if (token["Timestamp"] is not null)
            {
                normalized.Add(token);
                continue;
            }
            if (token["Timestamps"] is null)
            {
                normalized.Add(token);
                continue;
            }
            if (token["Timestamps"] is not JArray timestamps)
                throw new InvalidDataException("Sample Timestamps must be an array.");
            foreach (var timestamp in timestamps)
            {
                if (timestamp.Type != JTokenType.Integer)
                    throw new InvalidDataException("Sample Timestamps must contain integers.");
                var copy = (JObject)token.DeepClone();
                copy.Remove("Timestamps");
                copy["Timestamp"] = timestamp.DeepClone();
                normalized.Add(copy);
            }
        }
        track["Samples"] = normalized;
    }
}
