using System.Globalization;
using System.IO;
using Hitbench.Core.Entities;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services.FileSystem;

internal static class OHsBeatmapImportStager
{
    internal static async Task<Track[]> StageAsync(ProjectSampleTransaction transaction, string beatmapPath,
        IReadOnlyList<OHsBeatmapImportTrack> selected, IReadOnlyCollection<string> existingNames, double durationMs,
        CancellationToken token)
    {
        if (!double.IsFinite(durationMs) || durationMs <= 0 || selected.Count == 0)
            throw new InvalidDataException("No beatmap tracks can be imported.");
        if (selected.Any(track => track.Timestamps.Count == 0 ||
            track.Timestamps.Any(time => time < 0 || time >= durationMs)))
            throw new InvalidDataException("A selected beatmap track has nodes outside the workstation audio.");

        var directory = Path.GetDirectoryName(Path.GetFullPath(beatmapPath))!;
        var names = existingNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new Track[selected.Count];
        for (var i = 0; i < selected.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var proposal = selected[i];
            var source = Path.Combine(directory, Path.Combine(OHsBeatmapImportReader.SamplePathParts(proposal.RelativePath)));
            var destination = await transaction.StageBeatmapSampleAsync(source, proposal.Digest, token);
            var stem = Path.GetFileNameWithoutExtension(source);
            var name = stem;
            for (var suffix = 1; !names.Add(name); suffix++)
                name = stem + " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")";
            result[i] = new Track
            {
                Name = name,
                SampleType = proposal.SampleType,
                Addition = proposal.Addition,
                UsesDefaultSample = false,
                SelectedSampleFileName = destination,
                Samples = proposal.Timestamps.Distinct().Order().Select(timestamp =>
                    new Sample { FileName = destination, Timestamp = timestamp }).ToList()
            };
        }
        return result;
    }
}
