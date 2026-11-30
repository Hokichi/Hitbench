using System.IO;
using System.Text.Json;
using Hitbench.Services.FileSystem;

namespace Hitbench.Services.ProjectHistory;

internal sealed class ProjectHistoryPayloadStore(string projectPath)
{
    private readonly string storage = Path.Combine(ProjectSampleRecovery.Root(projectPath), Guid.NewGuid().ToString("N"));

    internal async Task WriteNotesAsync(ProjectNoteHistoryPayload notes, CancellationToken token)
    {
        SamplePaths.RejectLinkedPath(storage);
        Directory.CreateDirectory(storage);
        await using var output = new FileStream(Path.Combine(storage, "notes.json"), FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 81920, useAsync: true);
        await JsonSerializer.SerializeAsync(output, notes, cancellationToken: token);
    }

    internal async Task<ProjectNoteHistoryPayload> LoadNotesAsync()
    {
        var path = Path.Combine(storage, "notes.json");
        SamplePaths.RejectLinkedPath(path);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return await JsonSerializer.DeserializeAsync<ProjectNoteHistoryPayload>(input) ??
            throw new IOException("Could not read the note history.");
    }

    internal void Release()
    {
        try { ProjectSampleRecovery.Release(storage); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { System.Diagnostics.Trace.TraceWarning("Retained note history at {0}: {1}", storage, error.Message); }
    }
}
