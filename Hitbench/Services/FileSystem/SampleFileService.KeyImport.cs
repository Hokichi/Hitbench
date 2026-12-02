using System.IO;
using Hitbench.Core.Constants;

namespace Hitbench.Services.FileSystem;

public sealed partial class SampleFileService
{
    public async Task<string> ImportKeyAsync(string projectPath, string sourcePath, string folderName, string key, CancellationToken token)
    {
        if (!InstrumentalKeys.TryGetIndex(key, out _)) throw new ArgumentException("Choose C1–B9.", nameof(key));
        _ = SamplePaths.ResolveFolder(projectPath, folderName);
        return await WriteKeySampleAsync(projectPath, sourcePath, folderName + "/" + key + Path.GetExtension(sourcePath), token).ConfigureAwait(false);
    }

    public async Task<string> ImportNamedKeySampleAsync(string projectPath, string sourcePath, string folderName, bool allowReplace, CancellationToken token)
    {
        _ = SamplePaths.ResolveFolder(projectPath, folderName);
        return await WriteKeySampleAsync(projectPath, sourcePath, folderName + "/" + Path.GetFileName(sourcePath), token, allowReplace).ConfigureAwait(false);
    }

    internal static bool IsTrackOwnedAudioPath(string? relativePath, string ownedFolder) =>
        relativePath is not null && ownedFolder.Length > 0 &&
        !string.Equals(ownedFolder, OHsDefaultSamples.FolderName, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(ownedFolder, OHsMapsetSamples.FolderName, StringComparison.OrdinalIgnoreCase) &&
        SamplePaths.GetRelativePathError(relativePath) is null &&
        string.Equals(Path.GetDirectoryName(relativePath), ownedFolder, StringComparison.OrdinalIgnoreCase);

    internal static bool IsSelectedKeyImportSource(string projectPath, string relativePath, IEnumerable<string> sources)
    {
        var destination = SamplePaths.Resolve(projectPath, relativePath);
        return sources.Any(source => string.Equals(Path.GetFullPath(source), destination, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string> WriteKeySampleAsync(string projectPath, string sourcePath, string relativePath, CancellationToken token, bool allowReplace = true)
    {
        if (SampleFileNames.GetFileNameError(Path.GetFileName(sourcePath)) is { } error) throw new InvalidDataException(error);
        var destination = SamplePaths.Resolve(projectPath, relativePath);
        var folder = Path.GetDirectoryName(destination)!;
        var source = Path.GetFullPath(sourcePath);
        SamplePaths.RejectLinkedPath(source);
        await mutations.WaitAsync(token).ConfigureAwait(false);
        string? staged = null, backup = null;
        try
        {
            token.ThrowIfCancellationRequested();
            Directory.CreateDirectory(folder);
            var existing = Directory.EnumerateFileSystemEntries(folder).FirstOrDefault(path => string.Equals(path, destination, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                SamplePaths.RejectLinkedPath(existing);
                if (Directory.Exists(existing)) throw new IOException("The key sample destination is a folder.");
                if (string.Equals(source, existing, StringComparison.OrdinalIgnoreCase)) return relativePath;
                if ((!allowReplace || existing == destination) &&
                    await ProjectSampleRecovery.DigestAsync(source, token).ConfigureAwait(false) ==
                    await ProjectSampleRecovery.DigestAsync(existing, token).ConfigureAwait(false))
                    return relativePath;
                if (!allowReplace) throw new IOException($"A different sample already uses '{Path.GetFileName(destination)}'.");
            }
            staged = Path.Combine(folder, $".sample-{Guid.NewGuid():N}.tmp");
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
            await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                await copyBytes(input, output, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            SamplePaths.RejectLinkedPath(folder);
            SamplePaths.RejectLinkedPath(destination);
            if (existing is not null)
            {
                SamplePaths.RejectLinkedPath(existing);
                backup = Path.Combine(folder, $".sample-backup-{Guid.NewGuid():N}.tmp");
                await Task.Run(() => File.Copy(existing, backup), token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            try
            {
                if (existing is not null) File.Delete(existing);
                finalizeReplacement(staged, destination);
            }
            catch (Exception failure)
            {
                if (backup is not null)
                {
                    try { File.Move(backup, existing!, true); }
                    catch (Exception restoreFailure)
                    {
                        var recovery = backup;
                        backup = null; // Keep recoverable old bytes when restoration cannot complete.
                        throw new IOException($"Could not restore the old sample. Recover it from '{recovery}'.", new AggregateException(failure, restoreFailure));
                    }
                }
                throw;
            }
            return SamplePaths.Relative(projectPath, destination);
        }
        finally
        {
            try { CleanupKeyImportFile(staged); CleanupKeyImportFile(backup); }
            finally { mutations.Release(); }
        }
    }

    private static void CleanupKeyImportFile(string? path)
    {
        if (path is null) return;
        try { SamplePaths.RejectLinkedPath(path); File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { System.Diagnostics.Trace.TraceWarning("Could not clean sample staging file {0}: {1}", path, error.Message); }
    }
}
