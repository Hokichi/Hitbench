using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;

namespace Hitbench.Services.FileSystem;

internal static class ProjectSampleRecovery
{
    private const string RecordFile = "pending.json";

    internal static string Root(string projectPath)
    {
        var root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(projectPath))!, ".workstation-history");
        SamplePaths.RejectLinkedPath(root);
        return root;
    }

    internal static async Task RecoverAsync(string projectPath, CancellationToken token)
    {
        var root = Root(projectPath);
        if (!Directory.Exists(root)) return;
        foreach (var storage in Directory.EnumerateDirectories(root))
        {
            token.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileName(storage), "N", out _)) continue;
            SamplePaths.RejectLinkedPath(storage);
            if (File.Exists(Path.Combine(storage, RecordFile)))
                await RecoverRecordAsync(projectPath, storage, token);
            Release(storage);
        }
    }

    internal static async Task<bool> RecoverRecordAsync(string projectPath, string storage, CancellationToken token)
    {
        var path = Path.Combine(storage, RecordFile);
        SamplePaths.RejectLinkedPath(path);
        var record = JsonConvert.DeserializeObject<ProjectSampleCommitRecord>(await File.ReadAllTextAsync(path, token))
            ?? throw new IOException("Invalid sample edit recovery record.");
        var actual = await DigestAsync(projectPath, token);
        if (actual != record.PriorJsonDigest && actual != record.CandidateJsonDigest)
            throw new IOException("Project changed outside the interrupted sample edit.");

        var committed = record.Committed || actual == record.CandidateJsonDigest && actual != record.PriorJsonDigest;
        if (committed && actual != record.CandidateJsonDigest)
            throw new IOException("Project save no longer matches the completed sample edit.");
        foreach (var change in record.Paths)
        {
            if (await MatchesAsync(projectPath, change.Name, change.Before, token) ||
                await MatchesAsync(projectPath, change.Name, change.After, token) ||
                Find(projectPath, change.Name) is null) continue;
            throw new IOException($"Cannot recover an externally changed sample: {change.Name}");
        }
        await ApplyAsync(projectPath, storage, record.Paths, committed ? record.Undo : !record.Undo, token);
        RemoveRecord(storage);
        return committed;
    }

    internal static string? Find(string projectPath, string name)
    {
        var path = Resolve(projectPath, name);
        var parent = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(parent)) return null;
        var matches = Directory.EnumerateFileSystemEntries(parent)
            .Where(entry => string.Equals(Path.GetFileName(entry), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length > 1) throw new IOException($"Sample path is ambiguous: {name}");
        var found = matches.FirstOrDefault();
        if (found is not null) SamplePaths.RejectLinkedPath(found);
        return found;
    }

    internal static string Resolve(string projectPath, string name)
    {
        name = name.Replace('\\', '/');
        var segments = name.Split('/');
        if (segments.Any(segment => SampleFileNames.GetStemError(segment) is not null &&
            SampleFileNames.GetStemError(Path.GetFileNameWithoutExtension(segment)) is not null))
            throw new ArgumentException("Invalid sample history path.", nameof(name));
        if (segments.Any(segment => segment is "" or "." or ".." || segment.Contains(':')))
            throw new ArgumentException("Invalid sample history path.", nameof(name));
        var root = SamplePaths.Root(projectPath);
        var path = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Sample history path is outside Samples.", nameof(name));
        SamplePaths.RejectLinkedPath(path);
        return path;
    }

    internal static async Task<ProjectSamplePathState?> CaptureAsync(string name, string source, string storage, CancellationToken token)
    {
        SamplePaths.RejectLinkedPath(source);
        var directory = Directory.Exists(source);
        if (!directory && !File.Exists(source)) return null;
        SamplePaths.RejectLinkedPath(storage);
        Directory.CreateDirectory(storage);
        var payload = Guid.NewGuid().ToString("N");
        var destination = Path.Combine(storage, payload);
        await CopyAsync(source, destination, directory, token);
        return new(name, directory, payload, await PathDigestAsync(destination, directory, token));
    }

    internal static async Task<bool> MatchesAsync(string projectPath, string name, ProjectSamplePathState? state, CancellationToken token)
    {
        var found = Find(projectPath, name);
        if (found is null || state is null) return found is null && state is null;
        var directory = Directory.Exists(found);
        return directory == state.IsDirectory && SamplePaths.Relative(projectPath, found) == state.Name &&
            (state.Payload.Length == 0 || await PathDigestAsync(found, directory, token) == state.Digest);
    }

    internal static async Task ApplyAsync(string projectPath, string storage, IReadOnlyList<ProjectSamplePathChange> paths,
        bool undo, CancellationToken token)
    {
        foreach (var change in paths.OrderBy(change =>
        {
            var desired = undo ? change.Before : change.After;
            var previous = undo ? change.After : change.Before;
            return desired is null ? previous?.IsDirectory == true ? 1 : 0 : desired.IsDirectory ? 2 : 3;
        }))
        {
            token.ThrowIfCancellationRequested();
            var state = undo ? change.Before : change.After;
            if (await MatchesAsync(projectPath, change.Name, state, token)) continue;
            var current = Find(projectPath, change.Name);
            if (state is not null && !string.Equals(state.Name, change.Name, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Sample recovery names do not match.");
            var target = state is null ? null : Resolve(projectPath, state.Name);
            var previous = undo ? change.After : change.Before;
            if (state is { IsDirectory: true, Payload.Length: 0 } && target is not null)
            {
                Directory.CreateDirectory(target);
                continue;
            }
            if (state is null && current is not null && previous is { IsDirectory: true, Payload.Length: 0 })
            {
                Directory.Delete(current);
                continue;
            }
            if (state is not null && (!Guid.TryParseExact(state.Payload, "N", out _) ||
                await PathDigestAsync(Path.Combine(storage, state.Payload), state.IsDirectory, token) != state.Digest))
                throw new IOException("Sample recovery data is unavailable or changed.");
            if (state is not null && target is not null && !state.IsDirectory && (current is null || current == target))
            {
                await ReplaceFileAsync(Path.Combine(storage, state.Payload), target, token);
                continue;
            }
            if (state is { IsDirectory: true } && target is not null)
            {
                var prepared = Path.Combine(storage, Guid.NewGuid().ToString("N"));
                try
                {
                    await CopyAsync(Path.Combine(storage, state.Payload), prepared, directory: true, token);
                    token.ThrowIfCancellationRequested();
                    if (current is not null) MoveOut(current, storage);
                    Directory.Move(prepared, target);
                }
                finally
                {
                    if (Directory.Exists(prepared)) DeleteSafe(prepared);
                }
                continue;
            }
            if (current is not null) MoveOut(current, storage);
            if (state is not null && target is not null)
                await ReplaceFileAsync(Path.Combine(storage, state.Payload), target, token);
        }
    }

    private static async Task ReplaceFileAsync(string source, string target, CancellationToken token)
    {
        var folder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, $".sample-edit-{Guid.NewGuid():N}.tmp");
        try
        {
            await CopyAsync(source, temporary, directory: false, token);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static async Task CopyAsync(string source, string target, bool directory, CancellationToken token)
    {
        SamplePaths.RejectLinkedPath(source);
        SamplePaths.RejectLinkedPath(target);
        if (directory)
        {
            Directory.CreateDirectory(target);
            foreach (var item in Directory.EnumerateFileSystemEntries(source))
                await CopyAsync(item, Path.Combine(target, Path.GetFileName(item)), Directory.Exists(item), token);
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
        await input.CopyToAsync(output, token);
    }

    private static async Task<string> PathDigestAsync(string path, bool directory, CancellationToken token)
    {
        if (!directory) return await DigestAsync(path, token);
        SamplePaths.RejectLinkedPath(path);
        var entries = new List<(string Name, bool Directory, string Digest)>();
        foreach (var item in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var childDirectory = Directory.Exists(item);
            entries.Add((Path.GetFileName(item), childDirectory, await PathDigestAsync(item, childDirectory, token)));
        }
        return Digest(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(entries)));
    }

    internal static async Task<string> DigestAsync(string path, CancellationToken token)
    {
        SamplePaths.RejectLinkedPath(path);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        return Convert.ToHexString(await SHA256.HashDataAsync(input, token));
    }

    internal static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static async Task WriteRecordAsync(string storage, ProjectSampleCommitRecord record, CancellationToken token)
    {
        var path = Path.Combine(storage, RecordFile);
        var temporary = path + ".tmp";
        SamplePaths.RejectLinkedPath(temporary);
        try
        {
            await File.WriteAllTextAsync(temporary, JsonConvert.SerializeObject(record), token);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal static bool HasRecord(string storage) => File.Exists(Path.Combine(storage, RecordFile));

    internal static void RemoveRecord(string storage)
    {
        File.Delete(Path.Combine(storage, RecordFile));
        var working = Path.Combine(storage, "working");
        try { if (Directory.Exists(working)) DeleteSafe(working); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { System.Diagnostics.Trace.TraceWarning("Retained sample recovery workspace at {0}: {1}", working, error.Message); }
    }

    internal static void Release(string storage)
    {
        if (File.Exists(Path.Combine(storage, RecordFile)) || !Directory.Exists(storage)) return;
        DeleteSafe(storage);
    }

    private static void MoveOut(string path, string storage)
    {
        SamplePaths.RejectLinkedPath(path);
        var working = Path.Combine(storage, "working");
        SamplePaths.RejectLinkedPath(working);
        Directory.CreateDirectory(working);
        var temporary = Path.Combine(working, Guid.NewGuid().ToString("N"));
        if (Directory.Exists(path)) Directory.Move(path, temporary);
        else File.Move(path, temporary);
    }

    private static void DeleteSafe(string path)
    {
        SamplePaths.RejectLinkedPath(path);
        if (!Directory.Exists(path)) { File.Delete(path); return; }
        foreach (var child in Directory.EnumerateFileSystemEntries(path)) DeleteSafe(child);
        Directory.Delete(path);
    }
}
