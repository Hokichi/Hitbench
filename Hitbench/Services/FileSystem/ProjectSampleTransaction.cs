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
