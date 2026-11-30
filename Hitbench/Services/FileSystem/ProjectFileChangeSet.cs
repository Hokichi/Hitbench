using System.IO;
using System.Text;
using Hitbench.Services.ProjectFiles;

namespace Hitbench.Services.FileSystem;

internal sealed class ProjectFileChangeSet(string projectPath, string storage, ProjectSamplePathChange[] paths)
{
    internal bool HasChanges => paths.Length > 0;
    internal bool NeedsRecovery => ProjectSampleRecovery.HasRecord(storage);

    internal async Task CommitAsync(IProjectFileService files, string json, bool undo, CancellationToken token)
    {
        if (!HasChanges)
        {
            await files.SaveAsync(projectPath, json, token);
            return;
        }
        foreach (var change in paths)
            if (!await ProjectSampleRecovery.MatchesAsync(projectPath, change.Name, undo ? change.After : change.Before, token))
                throw new IOException($"Sample changed outside the project edit: {change.Name}");

        foreach (var change in paths)
        {
            var expected = undo ? change.After : change.Before;
            if (expected is not { IsDirectory: true, Payload.Length: 0 } || (undo ? change.Before : change.After) is not null) continue;
            var directory = ProjectSampleRecovery.Resolve(projectPath, expected.Name);
            if (Directory.EnumerateFileSystemEntries(directory).Any(path =>
                !paths.Any(item => string.Equals(item.Name, SamplePaths.Relative(projectPath, path), StringComparison.OrdinalIgnoreCase))))
                throw new IOException($"Sample folder has files outside the recorded edit: {expected.Name}");
        }

        Directory.CreateDirectory(storage);
        var prior = await ProjectSampleRecovery.DigestAsync(projectPath, token);
        var candidate = ProjectSampleRecovery.Digest(Encoding.UTF8.GetBytes(json));
        var record = new ProjectSampleCommitRecord(prior, candidate, undo, false, paths);
        await ProjectSampleRecovery.WriteRecordAsync(storage, record, token);
        try
        {
            await ProjectSampleRecovery.ApplyAsync(projectPath, storage,
                paths.Where(change => (undo ? change.Before : change.After) is not null).ToArray(), undo, token);
            await files.SaveAsync(projectPath, json, token);
            await ProjectSampleRecovery.WriteRecordAsync(storage, record with { Committed = true }, CancellationToken.None);
            await ProjectSampleRecovery.ApplyAsync(projectPath, storage,
                paths.Where(change => (undo ? change.Before : change.After) is null).ToArray(), undo, CancellationToken.None);
        }
        catch
        {
            var committed = await ProjectSampleRecovery.RecoverRecordAsync(projectPath, storage, CancellationToken.None);
            if (!committed) throw;
            return;
        }
        ProjectSampleRecovery.RemoveRecord(storage);
    }

    internal void Release()
    {
        try { ProjectSampleRecovery.Release(storage); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { System.Diagnostics.Trace.TraceWarning("Retained sample history at {0}: {1}", storage, error.Message); }
    }
}
