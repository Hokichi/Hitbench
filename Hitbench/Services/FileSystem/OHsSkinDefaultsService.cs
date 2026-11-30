using Hitbench.Core.Entities;
using Hitbench.Core.Enums;
using Hitbench.Resources.DataModels;
using System.IO;

namespace Hitbench.Services.FileSystem;

public sealed class OHsSkinDefaultsService(IAppSettingsService settings, string? userName = null,
    Func<Stream, Stream, CancellationToken, Task>? copyBytes = null, Action<string, string>? moveDirectory = null) : IOHsSkinDefaultsService
{
    private readonly SemaphoreSlim mutations = new(1, 1);
    private static readonly HashSet<string> Stems = ControlPoint.SamplesetOptions.SelectMany(set => Enum.GetValues<SampleType>()
        .Select(type => OHsDefaultSamples.GetStem(set, type))).ToHashSet(StringComparer.OrdinalIgnoreCase);
    private static bool IsHitsound(string file) => Stems.Contains(Path.GetFileNameWithoutExtension(file)) &&
        new[] { ".wav", ".ogg", ".mp3" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    public Task<OHsSkinDefaultsSnapshot> RefreshAsync(string projectPath, string currentSkin, bool allowDefaults, bool force, CancellationToken token) =>
        RefreshAsync(projectPath, currentSkin, allowDefaults, force, token, transaction: null);

    internal async Task<OHsSkinDefaultsSnapshot> RefreshAsync(string projectPath, string currentSkin, bool allowDefaults, bool force,
        CancellationToken token, ProjectSampleTransaction? transaction)
    {
        return await Task.Run(async () =>
        {
            await mutations.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var cache = SamplePaths.ResolveFolder(projectPath, OHsDefaultSamples.FolderName);
                IReadOnlyList<string> List() => Directory.Exists(cache) ? Directory.EnumerateFiles(cache).Where(IsHitsound)
                    .Select(path => SamplePaths.Relative(projectPath, path)).Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
                OHsSkinDefaultsSnapshot Unchanged()
                {
                    token.ThrowIfCancellationRequested();
                    return new OHsSkinDefaultsSnapshot(currentSkin, List(), false);
                }
                if (!allowDefaults) return Unchanged();
                var configuration = await settings.LoadAsync(token).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(configuration.OsuPath)) return Unchanged();
                string[] text;
                try
                {
                    text = await File.ReadAllLinesAsync(Path.Combine(configuration.OsuPath,
                        $"osu!.{userName ?? Environment.UserName}.cfg"), token).ConfigureAwait(false);
                }
                catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
                { return Unchanged(); }
                var skin = text.Select(line => line.Trim().TrimStart('\uFEFF')).Select(line => line.Split('=', 2))
                    .LastOrDefault(pair => pair.Length == 2 && pair[0].Trim() == "Skin")?[1].Trim()
                    ?? throw new InvalidDataException("The osu! configuration has no Skin setting.");
                if (!force && skin == currentSkin && Directory.Exists(cache)) return Unchanged();
                if (string.IsNullOrWhiteSpace(skin) || skin is "." or ".." || skin.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Invalid skin folder name.");
                var source = Path.Combine(Path.GetFullPath(configuration.OsuPath), "Skins", skin);
                SamplePaths.RejectLinkedPath(source);
                string[] files;
                try { files = Directory.GetFiles(source); }
                catch (DirectoryNotFoundException) { return Unchanged(); }
                var root = SamplePaths.Root(projectPath); Directory.CreateDirectory(root);
                var stagingRoot = transaction is null ? root : ProjectSampleRecovery.Root(projectPath);
                var stage = Path.Combine(stagingRoot, ".skin-stage-" + Guid.NewGuid().ToString("N"));
                var backup = Path.Combine(root, ".skin-backup-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stage);
                try
                {
                    foreach (var file in files.Where(IsHitsound))
                    {
                        token.ThrowIfCancellationRequested(); SamplePaths.RejectLinkedPath(file);
                        using var input = File.OpenRead(file);
                        using var output = File.Create(Path.Combine(stage, Path.GetFileName(file)));
                        await (copyBytes is null ? input.CopyToAsync(output, token) : copyBytes(input, output, token)).ConfigureAwait(false);
                    }
                    token.ThrowIfCancellationRequested();
                    if (transaction is not null)
                    {
                        await transaction.StageDirectoryAsync(OHsDefaultSamples.FolderName, stage, token).ConfigureAwait(false);
                        return new OHsSkinDefaultsSnapshot(skin, Directory.GetFiles(stage).Where(IsHitsound)
                            .Select(file => OHsDefaultSamples.FolderName + "/" + Path.GetFileName(file))
                            .Order(StringComparer.OrdinalIgnoreCase).ToArray(), true);
                    }
                    // No cancellation inside the directory exchange: either restore or publish one complete cache.
                    if (Directory.Exists(cache)) Directory.Move(cache, backup);
                    try { (moveDirectory ?? Directory.Move)(stage, cache); }
                    catch { if (Directory.Exists(backup)) Directory.Move(backup, cache); throw; }
                    if (Directory.Exists(backup))
                        try { Directory.Delete(backup, true); }
                        catch (IOException error) { System.Diagnostics.Trace.TraceWarning("Retired skin cache cleanup: {0}", error.Message); }
                    return new OHsSkinDefaultsSnapshot(skin, List(), true);
                }
                finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
            }
            finally { mutations.Release(); }
        }, token).ConfigureAwait(false);
    }
}
