using System.IO;

namespace Hitbench.Services.FileSystem;

internal sealed class ProjectSampleTransaction : IDisposable
{
    private readonly string projectPath;
    private readonly string storage;
    private bool detached;
    private readonly Dictionary<string, ProjectSamplePathChange> paths = new(StringComparer.OrdinalIgnoreCase);

    internal ProjectSampleTransaction(string projectPath)
    {
        this.projectPath = Path.GetFullPath(projectPath);
        storage = Path.Combine(ProjectSampleRecovery.Root(projectPath), Guid.NewGuid().ToString("N"));
    }

    internal Task StageFileAsync(string relativePath, string? replacementPath, CancellationToken token) =>
        StageAsync(relativePath, replacementPath, directory: false, token);

    internal Task StageDirectoryAsync(string relativePath, string? replacementDirectory, CancellationToken token) =>
        StageAsync(relativePath, replacementDirectory, directory: true, token);

    internal async Task StageMoveAsync(string source, string destination, bool directory, CancellationToken token)
    {
        var before = await CaptureBeforeAsync(source, token);
        if (before is null || before.IsDirectory != directory)
            throw new IOException("The sample to move is unavailable.");
        var after = before with { Name = destination };
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            paths[source] = new(source, before, after);
            return;
        }

        if (await CaptureBeforeAsync(destination, token) is not null)
            throw new IOException("The sample destination already exists.");
        paths[source] = new(source, before, null);
        paths[destination] = new(destination, null, after);
    }

    internal ProjectFileChangeSet GetChanges()
    {
        detached = true;
        return new(projectPath, storage, paths.Values.Where(change =>
            change.Before?.Digest != change.After?.Digest || change.Before?.Name != change.After?.Name).ToArray());
    }

    public void Dispose()
    {
        if (!detached) ProjectSampleRecovery.Release(storage);
    }

    internal async Task<string> StageNamedKeySampleAsync(string destination, string source, bool allowReplace, CancellationToken token)
    {
        if (SampleFileNames.GetFileNameError(Path.GetFileName(source)) is { } error) throw new InvalidDataException(error);
        var target = SamplePaths.Resolve(projectPath, destination);
        source = Path.GetFullPath(source);
        var path = ProjectSampleRecovery.Find(projectPath, destination);
        var staged = paths.TryGetValue(destination, out var pending) ? pending.After : null;
        if (staged is { IsDirectory: true } || path is not null && Directory.Exists(path))
            throw new IOException("The key sample destination is a folder.");
        if (staged is null && path is not null && string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            return destination;

        if (path is not null || staged is not null)
        {
            var currentDigest = staged?.Digest ?? await ProjectSampleRecovery.DigestAsync(path!, token);
            var identical = currentDigest == await ProjectSampleRecovery.DigestAsync(source, token);
            if (identical && (staged is not null || !allowReplace || path == target)) return destination;
            if (!allowReplace || staged is not null)
                throw new IOException($"A different sample already uses '{Path.GetFileName(destination)}'.");
        }

        var before = await CaptureBeforeAsync(destination, token);
        var after = await ProjectSampleRecovery.CaptureAsync(destination, source, storage, token)
            ?? throw new FileNotFoundException("Sample no longer exists.", source);
        if (after.IsDirectory) throw new IOException("The replacement sample is a folder.");
        paths[destination] = new(destination, before, after);
        return destination;
    }

    internal Task StageFolderIfMissingAsync(string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!paths.ContainsKey(folder) && ProjectSampleRecovery.Find(projectPath, folder) is null)
            paths.Add(folder, new(folder, null, new(folder, true, "", "")));
        return Task.CompletedTask;
    }

    internal async Task<string> StageImportAsync(string sourcePath, CancellationToken token,
        string? folderName = null, bool skipExisting = false, bool overwriteExisting = false)
    {
        var name = Path.GetFileName(sourcePath);
        if (SampleFileNames.GetFileNameError(name) is { } error) throw new InvalidDataException(error);
        var folder = folderName is null ? SamplePaths.Root(projectPath) : SamplePaths.ResolveFolder(projectPath, folderName);
        var source = Path.GetFullPath(sourcePath);
        if (string.Equals(Path.GetDirectoryName(source), folder, StringComparison.OrdinalIgnoreCase) && File.Exists(source))
            return SamplePaths.Relative(projectPath, source);

        for (long suffix = 1; ; suffix = checked(suffix + 1))
        {
            token.ThrowIfCancellationRequested();
            var unique = SampleFileNames.GetUniqueCopyName(name, suffix);
            var relative = folderName is null ? unique : folderName + "/" + unique;
            var existing = paths.TryGetValue(relative, out var staged) ? staged.After?.Name :
                ProjectSampleRecovery.Find(projectPath, relative);
            if (existing is not null)
            {
                if (!skipExisting && !overwriteExisting) continue;
                if (Directory.Exists(Path.Combine(folder, unique)))
                    throw new IOException("Sample destination is a directory.");
                if (skipExisting) return relative;
            }

            var before = await CaptureBeforeAsync(relative, token);
            var after = await ProjectSampleRecovery.CaptureAsync(before?.Name ?? relative, source, storage, token)
                ?? throw new FileNotFoundException("Sample no longer exists.", source);
            if (after.IsDirectory) throw new IOException("Sample source is a directory.");
            paths[relative] = new(relative, before, after);
            if (folderName is not null) await StageFolderIfMissingAsync(folderName, CancellationToken.None);
            return after.Name;
        }
    }

    internal async Task<string> StageBeatmapSampleAsync(string source, string expectedDigest, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var name = Path.GetFileName(source);
        if (SampleFileNames.GetFileNameError(name) is { } error) throw new InvalidDataException(error);
        SamplePaths.RejectLinkedPath(source);
        if (!File.Exists(source) || await ProjectSampleRecovery.DigestAsync(source, token) != expectedDigest)
            throw new InvalidDataException($"The selected beatmap sample changed: {name}");

        const string folder = OHsMapsetSamples.FolderName;
        for (long suffix = 1; ; suffix = checked(suffix + 1))
        {
            token.ThrowIfCancellationRequested();
            var relative = folder + "/" + SampleFileNames.GetUniqueCopyName(name, suffix);
            if (paths.TryGetValue(relative, out var pending) && pending.After is { } staged)
            {
                if (!staged.IsDirectory && staged.Digest == expectedDigest) return staged.Name;
                continue;
            }

            var existing = ProjectSampleRecovery.Find(projectPath, relative);
            if (existing is not null)
            {
                if (!Directory.Exists(existing) && await ProjectSampleRecovery.DigestAsync(existing, token) == expectedDigest)
                    return SamplePaths.Relative(projectPath, existing);
                continue;
            }

            var after = await ProjectSampleRecovery.CaptureAsync(relative, source, storage, token);
            if (after is null || after.IsDirectory || after.Digest != expectedDigest)
                throw new InvalidDataException($"The selected beatmap sample changed: {name}");
            paths.Add(relative, new(relative, null, after));
            await StageFolderIfMissingAsync(folder, token);
            return after.Name;
        }
    }

    private async Task StageAsync(string name, string? replacement, bool directory, CancellationToken token)
    {
        name = name.Replace('\\', '/');
        var before = await CaptureBeforeAsync(name, token);
        if (before is not null && before.IsDirectory != directory)
            throw new IOException("The sample path has a different kind.");
        var after = replacement is null ? null :
            await ProjectSampleRecovery.CaptureAsync(name, replacement, storage, token);
        if (replacement is not null && (after is null || after.IsDirectory != directory))
            throw new IOException("The replacement sample is unavailable.");
        if (before is not null && after is not null) after = after with { Name = before.Name };
        paths[name] = new(name, before, after);
    }

    private async Task<ProjectSamplePathState?> CaptureBeforeAsync(string name, CancellationToken token)
    {
        if (paths.TryGetValue(name, out var change)) return change.Before;
        var path = ProjectSampleRecovery.Find(projectPath, name);
        return path is null ? null : await ProjectSampleRecovery.CaptureAsync(
            SamplePaths.Relative(projectPath, path), path, storage, token);
    }
}
