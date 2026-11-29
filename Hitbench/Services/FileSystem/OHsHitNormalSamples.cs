using System.IO;
using Hitbench.Resources.DataModels;

namespace Hitbench.Services.FileSystem;

public sealed class OHsHitNormalSamples(ISampleFileService files)
{
    public async Task<(IReadOnlyList<OHsHitNormalChoice> Choices, bool HasMapsetFolder)> ListAsync(
        string projectPath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var projectFiles = await files.ListAsync(projectPath, token, includeSubfolders: false);
        var mapsetDirectory = SamplePaths.ResolveFolder(projectPath, OHsMapsetSamples.FolderName);
        var (mapsetFiles, hasMapsetFolder) = await Task.Run(() =>
        {
            if (!Directory.Exists(mapsetDirectory)) return (Array.Empty<string>(), false);
            var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
            var paths = new List<string>();
            foreach (var file in Directory.EnumerateFiles(mapsetDirectory, "*", options))
            {
                token.ThrowIfCancellationRequested();
                if (SampleFileNames.GetFileNameError(Path.GetFileName(file)) is null) paths.Add(file);
            }
            return (paths.ToArray(), true);
        }, token);
        var skinDirectory = SamplePaths.ResolveFolder(projectPath, OHsDefaultSamples.FolderName);
        var skinFiles = Directory.Exists(skinDirectory) ? await OHsMapsetSamples.FindAsync(skinDirectory, token) : [];
        token.ThrowIfCancellationRequested();

        var choices = projectFiles.Where(p => SampleFileNames.GetFileNameError(p) is null)
            .Select(p => new OHsHitNormalChoice(p, "Samples/" + p))
            .Concat(skinFiles.Select(p => new OHsHitNormalChoice(SamplePaths.Relative(projectPath, p), p, OHsHitNormalSampleSource.Skin)))
            .Concat(mapsetFiles.Select(p => new OHsHitNormalChoice(SamplePaths.Relative(projectPath, p), p, OHsHitNormalSampleSource.Mapset)))
            .DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.DisplayName, StringComparer.Ordinal);
        return (Array.AsReadOnly(choices.Prepend(new OHsHitNormalChoice("", "Default")).ToArray()), hasMapsetFolder);
    }

    public static string? GetPathError(string path)
    {
        if (path.Length == 0) return null;
        if (Path.IsPathFullyQualified(path))
            return SampleFileNames.GetFileNameError(Path.GetFileName(path));
        if (IsSkinPath(path))
        {
            var parts = path.Replace('\\', '/').Split('/');
            if (parts.Length != 2 || !OHsMapsetSamples.IsMatchingFileName(parts[1]))
                return "Use a skin hitsound directly inside SkinDefault.";
        }
        return SamplePaths.GetRelativePathError(path);
    }

    private static bool IsSkinPath(string path) =>
        path.Replace('\\', '/').StartsWith(OHsDefaultSamples.FolderName + "/", StringComparison.OrdinalIgnoreCase);

    public static string Resolve(string projectPath, string mapsetDirectory, string path)
    {
        if (path.Length == 0 || GetPathError(path) is { }) throw new ArgumentException("Invalid hitnormal sample path.", nameof(path));
        if (!Path.IsPathFullyQualified(path)) return SamplePaths.Resolve(projectPath, path);
        var full = Path.GetFullPath(path);
        if (!string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(mapsetDirectory).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Hitnormal sample must belong to the current mapset.", nameof(path));
        SamplePaths.RejectLinkedPath(full);
        return full;
    }
}
