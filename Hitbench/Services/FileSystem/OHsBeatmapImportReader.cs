using System.Globalization;
using System.IO;
using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services.FileSystem;

public sealed partial class OHsBeatmapImportReader : IOHsBeatmapImportReader
{
    private static readonly string[] banks = ["None", "Normal", "Soft", "Drum"];
    private static readonly string[] extensions = [".wav", ".ogg", ".mp3"];

    public Task<IReadOnlyList<OHsBeatmapImportTrack>> ReadAsync(string path, CancellationToken token) =>
        Task.Run(() => ReadCoreAsync(path, token), token);

    private static async Task<IReadOnlyList<OHsBeatmapImportTrack>> ReadCoreAsync(string path, CancellationToken token)
    {
        path = Path.GetFullPath(path);
        SamplePaths.RejectLinkedPath(path);
        var directory = Path.GetDirectoryName(path)!;
        List<string> objects = [];
        List<string> timingRows = [];
        var section = "";
        var mode = 0;
        var defaultSet = 1;
        var multiplier = 1.4m;
        using var reader = File.OpenText(path);
        var header = (await reader.ReadLineAsync(token))?.Trim();
        if (header is null || !header.StartsWith("osu file format v", StringComparison.Ordinal) ||
            !int.TryParse(header.AsSpan("osu file format v".Length), NumberStyles.None, CultureInfo.InvariantCulture, out _))
            throw Invalid("file header");
        while (await reader.ReadLineAsync(token) is { } raw)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].ToUpperInvariant();
                continue;
            }
            switch (section)
            {
                case "GENERAL":
                case "DIFFICULTY":
                    var option = line.Split(':', 2, StringSplitOptions.TrimEntries);
                    if (option.Length != 2) break;
                    switch (section, option[0].ToUpperInvariant())
                    {
                        case ("GENERAL", "MODE"):
                            mode = Integer(option[1], "mode", 0, 3);
                            break;
                        case ("GENERAL", "SAMPLESET"):
                            defaultSet = Array.FindIndex(banks, name => name.Equals(option[1], StringComparison.OrdinalIgnoreCase));
                            if (defaultSet <= 0) defaultSet = 1;
                            break;
                        case ("DIFFICULTY", "SLIDERMULTIPLIER"):
                            multiplier = Number(option[1], "slider multiplier");
                            if (multiplier <= 0) throw Invalid("slider multiplier");
                            break;
                    }
                    break;
                case "TIMINGPOINTS":
                    timingRows.Add(line);
                    break;
                case "HITOBJECTS":
                    objects.Add(line);
                    break;
            }
        }

        var timing = ReadTiming(timingRows, defaultSet, token);
        var files = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var uses = new Dictionary<string, (HashSet<int> Times, SampleType Type, string Addition)>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in objects)
        {
            token.ThrowIfCancellationRequested();
            foreach (var hit in ReadEvents(row, timing, multiplier, token))
            {
                if (hit.FileName.Length != 0)
                {
                    if (ResolveFile(directory, hit.FileName, files, token) is { } named)
                        AddUse(named, hit.Timestamp, SampleType.Normal, "None");
                    continue;
                }

                var active = TimingAt(timing, hit.Timestamp + 5m);
                var index = hit.Index == 0 ? active?.Index ?? 0 : hit.Index;
                if (index == 0) continue;
                var normal = hit.NormalSet == 0 ? active?.Set ?? defaultSet : hit.NormalSet;
                var addition = hit.AdditionSet == 0 ? normal : hit.AdditionSet;
                var mask = hit.Flags & 15;
                if (mask == 0 || (mask & 1) != 0 || mode != 3)
                    AddBankUse(normal, SampleType.Normal);
                if ((mask & 2) != 0) AddBankUse(addition, SampleType.Whistle);
                if ((mask & 4) != 0) AddBankUse(addition, SampleType.Finish);
                if ((mask & 8) != 0) AddBankUse(addition, SampleType.Clap);

                void AddBankUse(int bank, SampleType type)
                {
                    var suffix = index == 1 ? "" : index.ToString(CultureInfo.InvariantCulture);
                    var stem = $"{banks[bank]}-hit{type}{suffix}".ToLowerInvariant();
                    foreach (var extension in extensions)
                    {
                        if (ResolveFile(directory, stem + extension, files, token) is not { } sample) continue;
                        AddUse(sample, hit.Timestamp, type, banks[bank]);
                        break;
                    }
                }
            }
        }

        var result = new List<OHsBeatmapImportTrack>(uses.Count);
        foreach (var (file, use) in uses.OrderBy(pair => pair.Value.Times.Min()).ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            var digest = await ProjectSampleRecovery.DigestAsync(file, token).ConfigureAwait(false);
            result.Add(new(relative, digest, use.Type, use.Addition, Array.AsReadOnly(use.Times.Order().ToArray())));
        }
        return result.AsReadOnly();

        void AddUse(string file, int timestamp, SampleType type, string bank)
        {
            if (!uses.TryGetValue(file, out var use))
                use = ([], type, bank);
            if (use.Type != type || use.Addition != bank)
                use = (use.Times, SampleType.Normal, "None");
            use.Times.Add(timestamp);
            uses[file] = use;
        }
    }

    private static OHsBeatmapTimingPoint[] ReadTiming(IEnumerable<string> rows, int defaultSet, CancellationToken token)
    {
        List<(decimal Time, string[] Fields)> parsed = [];
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            var fields = row.Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length < 2) throw Invalid("timing point");
            parsed.Add((Number(fields[0], "timing timestamp"), fields));
        }

        List<OHsBeatmapTimingPoint> points = [];
        var beatLength = 0m;
        foreach (var (time, fields) in parsed.OrderBy(p => p.Time))
        {
            token.ThrowIfCancellationRequested();
            var red = OptionalInteger(fields, 6, "timing point type", 0, 1, 1) == 1;
            var velocity = 1m;
            if (!red && fields[1].Equals("NaN", StringComparison.OrdinalIgnoreCase))
            {
                // NaN is used on inherited points to disable ticks, which have no import nodes.
            }
            else
            {
                var length = Number(fields[1], "beat length");
                if (red ? length <= 0 : length >= 0) throw Invalid("beat length");
                if (red) beatLength = length;
                else velocity = 100 / Math.Clamp(-length, 10, 1000);
            }

            var set = OptionalInteger(fields, 3, "timing sample set", 0, 3);
            var index = OptionalInteger(fields, 4, "timing sample index");
            points.Add(new(time, beatLength, velocity, set == 0 ? defaultSet : set, index));
        }
        return points.ToArray();
    }

    private static OHsBeatmapTimingPoint? TimingAt(IReadOnlyList<OHsBeatmapTimingPoint> timing, decimal time)
    {
        var left = 0;
        var right = timing.Count;
        while (left < right)
        {
            var middle = left + (right - left) / 2;
            if (timing[middle].Time <= time) left = middle + 1;
            else right = middle;
        }
        return left == 0 ? null : timing[left - 1];
    }

    private static string? ResolveFile(string root, string relative,
        Dictionary<string, Dictionary<string, string>> files, CancellationToken token)
    {
        var parts = SamplePathParts(relative);
        if (SampleFileNames.GetFileNameError(parts[^1]) is not null) return null;
        var directory = root;
        foreach (var part in parts[..^1])
        {
            var matching = Directory.EnumerateDirectories(directory)
                .Where(path => Path.GetFileName(path).Equals(part, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal).FirstOrDefault();
            if (matching is null) return null;
            directory = matching;
            SamplePaths.RejectLinkedPath(directory);
        }

        if (!files.TryGetValue(directory, out var names))
        {
            names = new(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                names.TryAdd(Path.GetFileName(file), file);
            }
            files.Add(directory, names);
        }
        if (!names.TryGetValue(parts[^1], out var source)) return null;
        SamplePaths.RejectLinkedPath(source);
        return source;
    }

    internal static string[] SamplePathParts(string relative)
    {
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Any(part => part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            part.EndsWith('.') || part.EndsWith(' ') || HasReservedStem(part)))
            throw Invalid("sample path");
        return parts;

        static bool HasReservedStem(string part)
        {
            var stem = part.Split('.', 2)[0];
            return stem.Length != 0 && SampleFileNames.GetStemError(stem) is not null;
        }
    }

    private static decimal Number(string value, string field) =>
        decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : throw Invalid(field);

    private static int Integer(string value, string field, int min = 0, int max = int.MaxValue) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= min && parsed <= max
            ? parsed : throw Invalid(field);

    private static int OptionalInteger(string[] fields, int index, string field, int min = 0, int max = int.MaxValue, int defaultValue = 0) =>
        index >= fields.Length || fields[index].Length == 0 ? defaultValue : Integer(fields[index], field, min, max);

    private static InvalidDataException Invalid(string field) => new($"Invalid beatmap {field}.");

}
